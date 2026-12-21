using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Singlight {
 public static partial class Lyrics {
    // Use the primary artist for collaborative releases. Restrict links to
    // fixed hosts and pass plain text through the same song-wide alignment.
    static void ExtraWords(Project p,CancellationToken ct,Func<string,CancellationToken,string> fetch,Action<string,string> add,bool translate){
        string artist=SearchSlug(Lead(p.Artist)),title=SearchSlug(BaseTitle(p.Title));
        if(artist.Length<2||artist=="unknown-artist"||title.Length==0||artist.Length+title.Length>160)return;
        if(translate)artist=Regex.Replace(artist,@"-the-","-");
        string url=translate?"https://lyricstranslate.com/en/"+artist+"-"+title+"-lyrics":
            "https://www.lyricsbull.com/"+title+"-lyrics-"+artist+"/";
        string html=fetch(url,ct);
        ct.ThrowIfCancellationRequested();
        if(String.IsNullOrWhiteSpace(html)||html.Length>3000000)return;
        var limit=TimeSpan.FromMilliseconds(600);
        var part=Regex.Replace(html,@"(?is)<(script|style|nav|aside|noscript|footer|form)\b[^>]*>.*?</\1\s*>"," ",RegexOptions.None,limit);
        var header=Regex.Match(part,@"(?is)<h1\b[^>]*>(.*?)</h1\s*>",RegexOptions.None,limit);
        if(!header.Success||!SearchSlug(System.Net.WebUtility.HtmlDecode(Regex.Replace(header.Groups[1].Value,"<[^>]*>",""))).Contains(title))return;
        part=part.Substring(header.Index+header.Length);
        var marker=Regex.Match(part,translate?@"(?i)<div\b[^>]{0,500}\b(?:song-node-text|lyrics|ltf|par)\b[^>]*>":@"(?i)\[(?:verse|pre-chorus|intro|chorus|refrain|hook)\b",RegexOptions.None,limit);
        var sub=translate?Regex.Matches(part,@"(?is)<h2\b[^>]*>(.{1,500}?)</h2\s*>",RegexOptions.None,limit).Cast<Match>()
            .FirstOrDefault(h=>SearchSlug(System.Net.WebUtility.HtmlDecode(Regex.Replace(h.Groups[1].Value,"<[^>]*>","")))==title):null;
        if(sub!=null)part=part.Substring(sub.Index+sub.Length);
        else if(marker.Success)part=part.Substring(marker.Index);
        var stop=Regex.Match(part,@"(?i)<(?:iframe|footer|/article|h[234])\b|(?:class|id)=['""](?:song-footer|comments|song-node-info|translation-info)\b",RegexOptions.None,limit);
        if(stop.Success)part=part.Substring(0,stop.Index);
        part=Regex.Replace(part,@"(?i)</p\s*>","\n\n",RegexOptions.None,limit);
        part=Regex.Replace(part,@"(?i)<(?:br\b[^>]*|/div|/li)>","\n",RegexOptions.None,limit);
        var text=System.Net.WebUtility.HtmlDecode(Regex.Replace(part,"<[^>]*>","",RegexOptions.None,limit));
        if(text.Length>180000)return;
        add(translate?"LyricsTranslate":"LyricsBull",text.Trim());
    }
    internal static string[] CheckSheets(Project p,CancellationToken ct,Action<string,string> collect){
        return GatherCredits(p,ct,(url,t)=>FetchText(url,t,4200),collect);
    }
 }
}
namespace VoiceRoom {
 internal static partial class SingerCredits {
    internal sealed class Review {
        internal Mapping Credits;
        internal int Sources,Confirmed,Changed,Total;
        internal string Summary(){
            if(Sources==0)return "No matching online text. Words unchanged.";
            if(Sources==1)return "Only one matching site. Words unchanged.";
            return Sources+" matching sites · "+Changed+" corrected · "+Confirmed+"/"+Total+" words supported by two or more sites.";
        }
    }
    // One vote per site, even for multiple editions or synced and plain text.
    // A split decision needs a clear majority and the same evidence in a repeated phrase.
    internal sealed class Evidence {
        readonly Dictionary<string,HashSet<string>> sheets=new Dictionary<string,HashSet<string>>();
        internal IEnumerable<string> Bodies{get{return sheets.Values.SelectMany(set=>set);}}
        internal Singlight.Project Recover(Singlight.Project p,CancellationToken token){
            return Singlight.Lyrics.RecoverTranscript(p,sheets,token);
        }
        internal void Add(string site,string body){
            if(String.IsNullOrWhiteSpace(body)||body.Length>180000)return;
            HashSet<string> set;
            if(!sheets.TryGetValue(site,out set))sheets.Add(site,set=new HashSet<string>());
            if(set.Count<12)set.Add(body);
        }
        internal Review Compare(string[] words,bool[] protect,CancellationToken ct){
            var result=new Review{Total=words.Length};
            var keys=words.Select(Key).ToArray();
            int m=keys.Length;
            var votes=keys.Select(k=>new Dictionary<string,string>()).ToArray();
            foreach(var site in sheets){
                bool matched=false;
                foreach(string body in site.Value){
                    ct.ThrowIfCancellationRequested();
                    var text=Parse(body);
                    int n=text.Count,hits;
                    if(m<8||n<8||(long)m*n>12000000||n<m*.65||m<n*.65)continue;
                    var positions=Indices(keys,text,ct,out hits);
                    if(hits<Math.Max(7,.68*Math.Max(m,n))||keys.Where((k,i)=>positions[i]>=0).Distinct().Count()<5)continue;
                    matched=true;
                    for(int i=0;i<m;i++){
                        int j=positions[i];
                        if(j>=0){Vote(votes[i],site.Key,text[j].Raw);continue;}
                        int first=i;
                        while(i+1<m&&positions[i+1]<0)i++;
                        int count=i-first+1;
                        // Reject gaps, inserted ad libs and ambiguous boundaries.
                        if(first<2||i+2>=m||count>2)continue;
                        int left=positions[first-1],right=positions[i+1];
                        if(left<1||positions[first-2]!=left-1||right!=left+count+1||positions[i+2]!=right+1)continue;
                        for(int k=0;k<count;k++){
                            string raw=text[left+1+k].Raw;
                            if(raw.Length<=40&&Regex.IsMatch(raw,@"^\p{L}[\p{L}\p{M}'’\-]*$"))Vote(votes[first+k],site.Key,raw);
                        }
                    }
                }
                if(matched)result.Sources++;
            }
            for(int i=0;i<m;i++){
                var v=votes[i];
                if(v.Count<2||v.Values.Contains(""))continue;
                var ranked=v.Values.GroupBy(Key).OrderByDescending(g=>g.Count()).ToArray();
                var winner=ranked[0];
                if(winner.Count()<2||winner.Count()*2<=v.Count)continue;
                string raw=winner.First();
                if(winner.Key==keys[i]){
                    result.Confirmed++;
                    // Key strips punctuation. Restore an omitted apostrophe only
                    // for unambiguous contractions with two matching spellings.
                    if(!Regex.IsMatch(keys[i],@"^(theres|youre|theyre|dont|doesnt|didnt|isnt|arent|wasnt|werent|couldnt|shouldnt|wouldnt|havent|hasnt|hadnt|youve|weve|theyve|ive|youll|theyll|im)$")||
                        words[i].IndexOfAny(new[]{'\'','’'})>=0)continue;
                    var form=winner.Select(s=>s.Replace('’','\'')).Where(s=>s.Contains("'")).GroupBy(s=>s,StringComparer.OrdinalIgnoreCase).FirstOrDefault(g=>g.Count()>=2);
                    if(form==null)continue;
                    raw=form.Key.Replace('\'','’');
                }else if(ranked.Length>1){
                    if(i<2||i+2>=m||winner.Count()*3<2*v.Count)continue;
                    bool repeated=false;
                    for(int k=2;k+2<m&&!repeated;k++){
                        if(Math.Abs(k-i)<5||keys[k]!=keys[i]||keys[k-1]!=keys[i-1]||keys[k-2]!=keys[i-2]||keys[k+1]!=keys[i+1]||keys[k+2]!=keys[i+2])continue;
                        var other=votes[k];
                        repeated=other.Count>=2&&!other.Values.Contains("")&&other.Values.Count(x=>Key(x)==winner.Key)*3>=2*other.Count;
                    }
                    if(!repeated)continue;
                }
                if(protect[i]||!Regex.IsMatch(words[i],@"^[^\p{L}\p{N}]*\p{L}[\p{L}\p{M}'’\-]*[^\p{L}\p{N}]*$"))continue;
                words[i]=Regex.Replace(words[i],@"\p{L}[\p{L}\p{M}'’\-]*",match=>{
                    if(Char.IsUpper(match.Value[0]))return Char.ToUpperInvariant(raw[0])+raw.Substring(1);
                    return raw;
                });
                result.Changed++;if(winner.Key!=keys[i])result.Confirmed++;
            }
            return result;
        }
        static void Vote(Dictionary<string,string> votes,string site,string raw){
            string prior;
            if(!votes.TryGetValue(site,out prior))votes[site]=raw;
            else if(Key(prior)!=Key(raw))votes[site]="";
        }
    }
    internal static bool[] Protected(Arrangement current,Arrangement original){
        var known=new HashSet<Tuple<double,int,string>>(original.Words.Select(w=>Tuple.Create(w.Start,w.Row,w.Text)));
        return current.Words.Select((w,i)=>w.TextEdited||(!known.Contains(Tuple.Create(w.Start,w.Row,w.Text))&&
            !(current.Words.Length==original.Words.Length&&original.Words[i].Row==w.Row&&original.Words[i].Text==w.Text))).ToArray();
    }
 }
}
