using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Singlight {
 // Track credits before the display-lyrics cleaner discards section headings.
 public static partial class Lyrics {
    internal static string[] CreditSheets(Project p,CancellationToken token){
        return GatherCredits(p,token,(url,ct)=>FetchText(url,ct,4200));
    }
    internal static string[] GatherCredits(Project p,CancellationToken token,Func<string,CancellationToken,string> fetch,Action<string,string> evidence=null){
        token.ThrowIfCancellationRequested();
        bool received=false;
        var pages=VoiceRoom.SingerCredits.Cached(p);
        Action<string,string> add=(provider,text)=>{
            if(String.IsNullOrWhiteSpace(text)||text.Length>180000)return;
            bool labeled=VoiceRoom.SingerCredits.HasLabel(text);
            lock(pages){
                if(evidence!=null){evidence(provider,provider=="Video"?String.Join("\n",CleanSheet(text)):text);received=true;}
                if(labeled&&!pages.Contains(text))pages.Add(text);
            }
        };
        // Each source gets its own worker. Preserve replies even if a later request times out.
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
            limit.CancelAfter(17500);var ct=limit.Token;
            Action<Action> attempt=work=>{
                if(ct.IsCancellationRequested)return;
                try{work();}catch(Exception){token.ThrowIfCancellationRequested();}
            };
            var workers=new List<Action>();
            workers.Add(()=>attempt(()=>{var sheet=Profile(p);if(sheet!=null)add("Video",Description(fetch(sheet.Url,ct)));}));
            workers.Add(()=>attempt(()=>DeeperPage(p,false,ct,fetch,t=>add("Lirik",t))));
            if(evidence!=null){
                workers.Add(()=>attempt(()=>add("Lyrics.ovh",Plain(p,ct,fetch))));
                workers.Add(()=>attempt(()=>ExtraWords(p,ct,fetch,add,false)));
                workers.Add(()=>attempt(()=>ExtraWords(p,ct,fetch,add,true)));
                workers.Add(()=>attempt(()=>add("Nagnu",HebrewSource(p,ct,fetch))));
                workers.Add(()=>attempt(()=>add("Shironet",IsraelSource(p,ct,fetch))));
            }
            workers.Add(()=>{
                foreach(var q in Queries(p).Distinct().Take(6)){
                    if(ct.IsCancellationRequested)break;
                    attempt(()=>{
                        var hits=Studio.Json().Deserialize<Record[]>(fetch(q,ct));
                        foreach(var r in Candidates(p,hits).Take(5)){add("LRCLIB",r.plainLyrics);add("LRCLIB",r.syncedLyrics);}
                    });
                }
            });
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> page=url=>{
                lock(seen)if(seen.Count>=6||!seen.Add(url))return;
                attempt(()=>add("Genius",GeniusRaw(fetch(url,ct))));
            };
            string title=BaseTitle(p.Title),lead=Lead(p.Artist);
            workers.Add(()=>{
                foreach(var name in new[]{lead}.Concat(ArtistAliases(p.Artist??"")).Where(x=>!String.IsNullOrWhiteSpace(x)).Distinct().Take(3)){
                    attempt(()=>{
                        var json=fetch("https://genius.com/api/search/song?per_page=8&q="+Uri.EscapeDataString(name+" "+title),ct);
                        var data=Studio.Json().Deserialize<Identify.Envelope>(json).response;
                        var hits=(data.hits??new Identify.Hit[0]).Concat((data.sections??new Identify.Section[0]).Where(x=>x!=null&&x.hits!=null).SelectMany(x=>x.hits));
                        foreach(var h in hits.Take(12)){
                            var song=h==null?null:h.result;
                            if(song==null||!SharedArtist(p.Artist,song.primary_artist==null?song.artist_names:song.primary_artist.name)||
                               !Same(title,BaseTitle(song.title))||!Regex.IsMatch(song.path??"",@"^/[\p{L}\p{N}_%-]{1,240}-lyrics$"))continue;
                            page("https://genius.com"+song.path);
                        }
                    });
                }
            });
            workers.Add(()=>{
                foreach(var t in new[]{title.Replace(".",""),title}.Select(SearchSlug).Distinct()){
                    string artist=SearchSlug(lead);
                    if(artist.Length<2||artist=="unknown-artist"||t.Length==0||artist.Length+t.Length>165)continue;
                    page("https://genius.com/"+Char.ToUpperInvariant(artist[0])+artist.Substring(1)+"-"+t+"-lyrics");
                }
            });
            System.Threading.Tasks.Parallel.ForEach(workers,new System.Threading.Tasks.ParallelOptions{CancellationToken=token,MaxDegreeOfParallelism=8},worker=>attempt(worker));
            token.ThrowIfCancellationRequested();
            if(limit.IsCancellationRequested&&!received&&pages.Count==0)throw new OperationCanceledException();
        }
        return pages.OrderByDescending(VoiceRoom.SingerCredits.HasCredits).Take(24).ToArray();
    }
 }
}
namespace VoiceRoom {
 internal static partial class SingerCredits {
    static readonly Regex section=new Regex(@"^(?:pre[\s-]?chorus|post[\s-]?chorus|chorus|hook|verse|bridge|break(?:down)?|interlude|refrain|instrumental|guitar solo|solo|intro|outro|part|פזמון|בית|גשר|פתיחה|מעבר|סיום|куплет|припев|бридж|вступление|аутро|проигрыш)(?:\s*[\dIVX]+|\s+[א-ת])?(?:\s*[x×]\s*\d+)?$",RegexOptions.IgnoreCase);
    static readonly Regex time=new Regex(@"\[(?:\d{1,3}:){1,2}\d{1,2}(?:[.:]\d+)?\]|<\d+:\d+([.:]\d+)?>");
    static readonly Regex meta=new Regex(@"(?i)^(?:ar|ti|by|offset|re|ve|al|au|length|lang|tool|id|la|lyrics|written by|produced by|translated by|credits|music|words|מילים|לחן|תרגום)\s*[:：]|^(?:instrumental|music|repeat|spoken|ad[ -]?libs?|guitar|x\s*\d+|פזמון חוזר|пауза)$");
    static readonly Regex word=new Regex(@"[\p{L}\p{N}\p{M}]+(?:['’\-][\p{L}\p{M}]+)*");
    // Bounded in-process handoff from the ordinary lyrics lookup. Only
    // aligned credit labels are saved, never an extra transcript.
    static readonly List<KeyValuePair<string,string>> captured=new List<KeyValuePair<string,string>>();
    internal static void Capture(string artist,string title,string text){
        if(String.IsNullOrEmpty(text)||text.Length>180000||String.IsNullOrEmpty(title)||(!text.Contains("[")&&!text.Contains(":")))return;
        lock(captured){
            string key=Key(title);
            if(captured.Any(k=>k.Key==key&&k.Value==text))return;
            captured.Insert(0,new KeyValuePair<string,string>(key,text));
            if(captured.Count>10)captured.RemoveAt(captured.Count-1);
        }
    }
    internal static List<string> Cached(Singlight.Project p){
        lock(captured)return captured.Where(k=>k.Key==Key(p.Title)).Select(k=>k.Value).ToList();
    }
    internal static string CleanLine(string s){
        return Regex.Replace(s??"", @"\[[^\[\]]{1,100}\]", "").Trim();
    }
    public static string Key(string text){return Regex.Replace((text??"").Normalize(NormalizationForm.FormD).ToLowerInvariant(),@"[^\p{L}\p{N}]","");}
    public static string[] Names(string text){
        return Regex.Split(text??"", @"(?i)\s*(?:,|&|\+|/|\band\b|\bfeat\.?|\sи\s|\swith\s)\s*").Where(t=>t.Length>0).ToArray();
    }
    public static bool Shared(string name){
        return Names(name).Length>1||Regex.IsMatch(name??"",@"(?i)^(?:both|all|together|ensemble|כולם|שניהם|יחד|оба|все|вместе)$");
    }
    internal static bool Promo(string s){
        return s!=null&&Regex.IsMatch(s.Trim(),@"(?i)^(?:merch(?:andise)?(?: store)?|official store|live dates|tour dates|newsletter|follow us|follow me|socials|instagram|tiktok|facebook|twitter|subscribe)$");
    }
    public static string Name(string content){
        string s=content.Trim().TrimEnd(':','：').Trim();
        if(Promo(s)||s.Length==0||s.Length>100||meta.IsMatch(s)||section.IsMatch(s))return null;
        var pair=Regex.Split(s,@"\s*[:：]\s*|\s+[-–]\s+");
        if(pair.Length==2&&section.IsMatch(pair[0]))s=pair[1];
        else if(pair.Length==2&&section.IsMatch(pair[1]))s=pair[0];
        if(!Regex.IsMatch(s,@"\p{L}")||Regex.IsMatch(s,@"[\[\]{}<>=:：]")||section.IsMatch(s)||meta.IsMatch(s)||s.Split(' ').Length>12)return null;
        return Regex.Replace(s,@"\s+"," ").Trim();
    }
    sealed class Token{internal string Text,Raw,Who,Section;}
    static IEnumerable<string> ShortLines(string line){
        int start=0;
        while(line.Length-start>1024){
            int cut=line.LastIndexOf(' ',start+1023,1024);
            if(cut<=start)yield break;
            yield return line.Substring(start,cut-start);
            start=cut+1;
        }
        yield return line.Substring(start);
    }
    static List<Token> Parse(string body){
        var result=new List<Token>();
        if(String.IsNullOrWhiteSpace(body)||body.Length>180000)return result;
        var heading=Regex.Match(body,Singlight.Lyrics.LyricsHeader);
        if(heading.Success)body=body.Substring(heading.Index+heading.Length);
        string singer=null,part=null;
        foreach(string raw in body.Replace("\r","").Split('\n').SelectMany(ShortLines)){
            string line=time.Replace(raw,"").Trim();
            if(line.StartsWith("#")||line.StartsWith("https://"))continue;
            line=Regex.Replace(line,@"^\(([^()]{1,90}[:：][^()]{1,60})\)","[$1]");
            line=Regex.Replace(line,@"^\[([^\]]+)\]\s*[:：]\s*","[$1] ");
            if(line.Length==0||line.Length>1024)continue;
            var plain=Regex.Match(line,@"^([^:：\[\]]{1,60})[:：]\s*(.*)$");
            if(plain.Success&&!meta.IsMatch(line)){
                string left=plain.Groups[1].Value.Trim(),right=plain.Groups[2].Value.Trim();
                if(section.IsMatch(left)){part=left;singer=Name(right);continue;}
                if(left.Split(' ').Length<=4){singer=Name(left);line=right;}
            }
            if(section.IsMatch(line)){part=line;singer=null;continue;}
            foreach(Match piece in Regex.Matches(line,@"\[([^\[\]]{1,100})\]|[^\[\]]+")){
                if(piece.Groups[1].Success){
                    string label=piece.Groups[1].Value.Trim();
                    if(meta.IsMatch(label))continue;
                    var head=Regex.Split(label,@"\s*[:：]\s*|\s+[-–]\s+")[0];
                    if(section.IsMatch(head))part=head;
                    singer=Name(label);continue;
                }
                foreach(Match m in word.Matches(piece.Value)){
                    string key=Key(m.Value);if(key.Length>0)result.Add(new Token{Raw=m.Value,Text=key,Who=singer,Section=part});
                }
            }
        }
        return result;
    }
    internal static bool HasLabel(string text){return Parse(text).Any(t=>t.Who!=null);}
    internal static bool HasCredits(string sheet){
        return Parse(sheet).Where(t=>t.Who!=null).Select(t=>t.Who).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).Count()==2;
    }
    internal sealed class Mapping{
        internal string[] Names,Sections;internal int Named,Hits;
    }
    // Align in performance order so a repeated chorus retains its own singer.
    // Only transfer credits over matched words with nearby evidence.
    internal static Mapping Align(string[] target,string source){
        var text=Parse(source);
        int m=target.Length,n=text.Count;
        if(m==0||n==0||m>5500||n>5500||!text.Any(t=>t.Who!=null))return null;
        int hits;
        var index=Indices(target.Select(Key).ToArray(),text,CancellationToken.None,out hits);
        return MapCredits(text,index,hits);
    }
    static int[] Indices(string[] keys,List<Token> text,CancellationToken ct,out int hits){
        int m=keys.Length,n=text.Count;
        var trace=new byte[(m+1)*(n+1)];var scores=new int[n+1];
        for(int i=1;i<=m;i++){
            ct.ThrowIfCancellationRequested();
            int prev=0;
            for(int j=1;j<=n;j++){
                int up=scores[j],left=scores[j-1],k=i*(n+1)+j;
                int pair=keys[i-1]==text[j-1].Text?prev+4:-1;
                if(pair>Math.Max(up,left)){scores[j]=pair;trace[k]=1;}
                else if(up>=left){scores[j]=up;trace[k]=2;}else{scores[j]=left;trace[k]=3;}
                prev=up;
            }
        }
        var index=Enumerable.Repeat(-1,m).ToArray();hits=0;
        for(int i=m,j=n;i>0&&j>0;){
            byte step=trace[i*(n+1)+j];
            if(step==1){index[--i]=--j;hits++;}else if(step==2)i--;else j--;
        }
        return index;
    }
    static Mapping MapCredits(List<Token> text,int[] index,int hits){
        int m=index.Length,n=text.Count;
        if(hits<Math.Min(5,m)||hits<.52*m||hits<.38*n)return null;
        var answer=new Mapping{Names=new string[m],Sections=new string[m],Hits=hits};
        for(int i=0;i<m;i++){
            int j=index[i];
            if(j<0)continue;
            bool near=i>0&&index[i-1]>=0&&j-index[i-1]<=2||i+1<m&&index[i+1]>j&&index[i+1]-j<=2;
            if(!near&&m>2)continue;
            answer.Names[i]=text[j].Who;answer.Sections[i]=text[j].Section;
            if(text[j].Who!=null)answer.Named++;
        }
        return answer.Named>0?answer:null;
    }
    internal static Mapping Best(string[] target,IEnumerable<string> sheets){
        Mapping best=null;
        foreach(string sheet in sheets.Where(t=>!String.IsNullOrWhiteSpace(t)).Distinct().Take(24)){
            var match=Align(target,sheet);
            if(match==null)continue;
            bool duet=match.Names.Where(x=>x!=null&&!Shared(x)).Distinct(StringComparer.OrdinalIgnoreCase).Count()>1;
            bool prior=best!=null&&best.Names.Where(x=>x!=null&&!Shared(x)).Distinct(StringComparer.OrdinalIgnoreCase).Count()>1;
            if(best==null||duet&&!prior||duet==prior&&(match.Named>best.Named||match.Named==best.Named&&match.Hits>best.Hits))best=match;
        }
        return best;
    }
 }
}
