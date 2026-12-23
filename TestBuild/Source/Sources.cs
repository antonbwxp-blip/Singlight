using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Linq;
using System.Collections.Generic;

namespace Singlight {
 public static partial class Lyrics {
    // The digest covers the artist's words in order, irrespective of line breaks.
    // No song text is bundled with the timing profiles.
    internal static string Digest(IEnumerable<string> rows){
        using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Key(String.Join("",rows))))).Replace("-","");
    }
    internal static string VideoSheet(string description){
        if(String.IsNullOrWhiteSpace(description)||description.Length>50000)return null;
        var verified=HurricaneRows(description);
        if(verified!=null)return String.Join("\n",verified);
        if(!Regex.IsMatch(description,LyricsHeader))return VerifiedBlock(description);
        return String.Join("\n",CleanSheet(description));
    }
    // Some artist descriptions have no lyrics heading. Only accept a block
    // when its whole normalized text matches a reference in the package.
    static string VerifiedBlock(string description){
        if(String.IsNullOrEmpty(description)||description.Length>50000)return null;
        var rows=description.Replace("\r","").Split('\n').Select(x=>x.Trim()).ToArray();
        if(rows.Length>600)return null;
        foreach(var sheet in Sheets.Value.Where(s=>s.sourceOffsets!=null)){
            int length=sheet.sourceOffsets.Zip(sheet.counts,(a,n)=>a+n).Max();
            for(int i=0;i<rows.Length;i++){
                if(rows[i].Length==0||i>0&&rows[i-1].Length>0)continue;
                var block=new List<string>();int words=0;
                for(int j=i;j<rows.Length&&words<length;j++){
                    if(rows[j].Length==0)continue;
                    words+=Words(rows[j],0).Count();block.Add(rows[j]);
                }
                if(words==length&&Digest(block)==sheet.sourceKey)return String.Join("\n",block);
            }
        }
        return null;
    }
    static string ReferenceText(string text,double duration){
        if(Regex.IsMatch(text,@"\[\d+:\d"))
            return String.Join("\n",Studio.ImportText(text,duration+8).Select(l=>l.Text));
        return String.Join("\n",CleanSheet(text));
    }
    internal static string GeniusSheet(string html){
        string raw=GeniusRaw(html);
        return raw==null?null:String.Join("\n",CleanSheet(raw));
    }
    internal static string GeniusRaw(string html){
        if(String.IsNullOrWhiteSpace(html))return null;
        var blocks=Regex.Matches(html,@"(?is)<div\b[^>]*\bdata-lyrics-container\s*=\s*['""]true['""][^>]*>(.*?)</div>",RegexOptions.None,TimeSpan.FromSeconds(1));
        var body=String.Join("\n",blocks.Cast<Match>().Select(x=>x.Groups[1].Value));
        body=Regex.Replace(body,@"(?i)</p\s*>","\n\n");
        body=Regex.Replace(body,@"(?i)<br\s*/?>","\n");
        body=WebUtility.HtmlDecode(Regex.Replace(body,"<[^>]*>",""));
        return body;
    }
    internal static string Genius(Project p,CancellationToken ct,Func<string,CancellationToken,string> fetch){
        if(String.IsNullOrWhiteSpace(p.Artist))return null;
        foreach(var artist in new[]{Lead(p.Artist)}.Concat(ArtistAliases(p.Artist)).Distinct().Take(3)){
            ct.ThrowIfCancellationRequested();
            string body=GeniusForArtist(p,artist,ct,fetch);
            if(!String.IsNullOrWhiteSpace(body))return body;
        }
        return null;
    }
    static string GeniusForArtist(Project p,string artist,CancellationToken ct,Func<string,CancellationToken,string> fetch){
        var json=fetch("https://genius.com/api/search/song?per_page=8&q="+Uri.EscapeDataString(artist+" "+BaseTitle(p.Title)),ct);
        var data=Studio.Json().Deserialize<Identify.Envelope>(json).response;
        var hits=(data.hits??new Identify.Hit[0]).Concat((data.sections??new Identify.Section[0]).Where(x=>x!=null&&x.hits!=null).SelectMany(x=>x.hits));
        foreach(var hit in hits.Take(12)){
            var song=hit==null?null:hit.result;
            if(song==null||!Same(BaseTitle(p.Title),BaseTitle(song.title))||
                !SharedArtist(p.Artist,song.primary_artist==null?song.artist_names:song.primary_artist.name)||
                !Regex.IsMatch(song.path??"",@"^/[\p{L}\p{N}_%-]{1,240}-lyrics$"))continue;
            var html=fetch("https://genius.com"+song.path,ct);
            VoiceRoom.SingerCredits.Capture(p.Artist,p.Title,GeniusRaw(html));
            return GeniusSheet(html);
        }
        return null;
    }
    // A provider may wrap the same text at different places. Restore the
    // publisher's breaks only after checking the complete digest.
    static string[] ProfileRows(CueSheet sheet,string[] rows){
        if(sheet!=null&&sheet.followAudio)return ArtistRows(sheet,rows);
        if(sheet!=null&&sheet.sourceOffsets!=null&&Digest(rows)==sheet.sourceKey){
            var written=Words(String.Join(" ",rows),0).Select(w=>w.Raw).ToArray();
            rows=sheet.sourceOffsets.Select((offset,i)=>String.Join(" ",written.Skip(offset).Take(sheet.counts[i]))).ToArray();
        }
        if(sheet==null||sheet.digest==null||Digest(rows)!=sheet.digest)return rows;
        if(rows.Length==sheet.counts.Length&&rows.Select((r,i)=>Words(r,0).Count()==sheet.counts[i]).All(b=>b))return rows;
        var words=Words(String.Join(" ",rows),0).Select(w=>w.Raw).ToArray();
        if(words.Length!=sheet.counts.Sum())return rows;
        int start=0;
        return sheet.counts.Select(count=>{string row=String.Join(" ",words,start,count);start+=count;return row;}).ToArray();
    }
    // Older PROTOTYPE projects can contain automatic guesses. Keep these
    // for timing only. Opening the file never rewrites the original.
    internal static void ReviewLegacy(Project p){
        if(p==null||p.LyricSource!=null||p.Pending||p.Lines.Any(l=>l.Check=="Edited"))return;
        var sheet=Profile(p);
        if(sheet==null||sheet.digest==null||Digest(p.Lines.Select(l=>l.Text))==sheet.digest)return;
        Hold(p,"Older wording differs from the artist's lyrics. Retry lyrics to check the original.");
    }
    internal static void Hold(Project p,string message){
        p.Draft=p.Draft??p.Lines??new List<Line>();
        p.Lines=new List<Line>();p.LyricSource=null;p.Report=message;
    }
    static bool Guided(Project p,CueSheet sheet,string body){
        if(sheet==null||String.IsNullOrWhiteSpace(body))return false;
        string[] rows=ProfileRows(sheet,CleanSheet(body));
        if(!Fits(sheet,rows))return false;
        if(sheet.followAudio){
            if(!FollowRecording(p,sheet,rows))return false;
        }else if(sheet.digest==null){
            var copy=CloneDraft(p);
            try{Compare(copy,body,"Publisher",false,true);Studio.Check(copy);}
            catch{return false;}
            if(!Same(String.Join("",copy.Lines.Select(l=>l.Text)),String.Join("",rows)))return false;
            p.Lines=copy.Lines;
        }else{
            var lines=new List<Line>();
            for(int i=0;i<rows.Length;i++){
                var a=sheet.starts[i];var b=sheet.stops[i];
                if(b>p.Duration||Words(rows[i],0).Count()!=sheet.onsets[i].Length)return false;
                var line=new Line(a,b,rows[i]){Marks=sheet.onsets[i].Select(t=>(t-a)/(b-a)).ToArray(),Check="Publisher"};
                if(!Timing.Valid(line,sheet.onsets[i].Length))return false;
                lines.Add(line);
            }
            Studio.Check(new Project{Duration=p.Duration,Lines=lines});
            p.Lines=lines;
        }
        p.LyricSource="Artist / label video "+sheet.video;
        return true;
    }
    static string WordSequence(string text){
        return String.Join(" ",Words(text,0).Select(w=>w.Key));
    }
    static bool FullText(Project p,string body){
        return !String.IsNullOrWhiteSpace(body)&&p.Lines.Count>=4&&
            p.Lines.All(l=>!Filler(l.Text))&&WordSequence(String.Join(" ",p.Lines.Select(l=>l.Text)))==WordSequence(body);
    }
    // Publisher fingerprints take precedence over flexible recording comparisons.
    internal static string SelectSource(Project p,Project catalog,string label,string plain,string genius,string video,Action timingMismatch=null,string israel=null,string extra=null,bool expanded=false){
        if(IsHurricane(p))return CheckHurricane(p,new[]{label,video,catalog.Reference,genius,plain},timingMismatch);
        if(IsEverlastingAcoustic(p))return CheckAcoustic(p,label,catalog.Reference,genius,plain,video,timingMismatch);
        var sheet=Profile(p);
        if(sheet==null){
            string selected=CompareRecordings(p,catalog,label,israel,video,genius,plain,extra,expanded);
            if(selected!=null)return selected;
        }
        if(sheet==null&&HebrewTitle(p)){
            string message=MatchHebrew(p,catalog,label,video,genius,plain,israel);
            if(message!=null)return message;
        }
        if(sheet!=null&&sheet.followAudio){
            foreach(var sourceText in new[]{label,video,catalog.Reference,genius,plain}){
                if(String.IsNullOrWhiteSpace(sourceText)||sourceText.Length>100000)continue;
                var confirmed=ArtistRows(sheet,CleanSheet(sourceText));
                if(confirmed.Length==0)continue;
                if(Guided(p,sheet,String.Join("\n",confirmed))){
                    int estimates=p.Lines.Count(l=>l.Check=="Review");
                    return "Artist text verified. "+p.Lines.Count+" lines timed to the recording, with "+estimates+" estimated starts.";
                }
                if(timingMismatch!=null)timingMismatch();
                return "Artist text found. Too few matching words across this recording to confirm the timing. Try the full song or a timed LRC.";
            }
            return "Could not confirm the original words. Retry lyrics or use Edit lyrics > Open source and copy the artist description.";
        }
        if(Guided(p,sheet,label)||sheet!=null&&sheet.digest!=null&&Guided(p,sheet,video))
            return p.LyricSource+" | "+p.Lines.Count+" lines. Timing follows the recording guide.";
        var sources=new[]{
            new {Name="LRCLIB",Body=catalog.Reference},new {Name="Lyrics.ovh",Body=plain},
            new {Name="Genius",Body=genius},new {Name="Video description",Body=video},new {Name="Lirik",Body=extra}};
        // A known publisher text must never be replaced by a different transcription.
        foreach(var group in sources.Where(x=>!String.IsNullOrWhiteSpace(x.Body)&&x.Body.Length<=100000)
                .Select(x=>new {x.Name,Rows=CleanSheet(x.Body)}).Where(x=>x.Rows.Length>=4&&!x.Rows.Any(SectionCue))
                .GroupBy(x=>WordSequence(String.Join(" ",x.Rows))).OrderByDescending(x=>x.Count())){
            if(sheet!=null&&sheet.digest!=null){
                if(Digest(group.First().Rows)!=sheet.digest)continue;
                foreach(var src in group){
                    if(Guided(p,sheet,String.Join("\n",src.Rows)))return p.LyricSource+" | Original wording matched via "+src.Name+".";
                }
            }
            if(group.Count()<2||p.Lines.Sum(l=>Words(l.Text,0).Count())<12)continue;
            foreach(var src in group){
                string body=String.Join("\n",src.Rows);
                var trial=src.Name=="LRCLIB"&&FullText(catalog,body)?catalog:CloneDraft(p);
                if(trial!=catalog){
                    try{Compare(trial,body,src.Name,true);Studio.Check(trial);}catch{continue;}
                }
                int anchored=trial.Lines.Count(l=>l.Check=="Synced"||l.Check=="Aligned"||l.Check=="Match"||l.Check=="Updated");
                if(!FullText(trial,body)||anchored<Math.Max(4,trial.Lines.Count*.43))continue;
                // Take even spelling and punctuation from the reference.
                // The transcript only supplies the alignment and boundaries.
                var words=Words(body,0).Select(w=>w.Raw).ToArray();int next=0;
                var timed=new List<Line>();
                foreach(var l in trial.Lines){
                    int n=Words(l.Text,0).Count();
                    if(n==0)break;
                    timed.Add(new Line(l.A,l.B,String.Join(" ",words,next,n)){Marks=l.Marks,Singer=l.Singer,Check=l.Check});
                    next+=n;
                }
                if(timed.Count!=trial.Lines.Count||next!=words.Length)continue;
                try{Studio.Check(new Project{Duration=p.Duration,Lines=timed});}catch{continue;}
                p.Lines=timed;
                p.LyricSource=String.Join(" + ",group.Select(x=>x.Name));
                return p.LyricSource+" agree on the words. "+p.Lines.Count+" lines aligned to audio.";
            }
        }
        return "No complete lyrics confirmed. Check the title and artist or retry. No automatic guesses were used.";
    }
    static Task<string> TryRead(Func<string> read){
        return Task.Run(()=>{try{return read();}catch(Exception){return null;}});
    }
    static string Done(Task<string> t){return t.Status==TaskStatus.RanToCompletion?t.Result:null;}
    // Only the ordinary first requests depend on metadata alone. Keep this
    // work per conversion: no disk cache, audio, draft or mutable project.
    internal sealed class EarlyLookup:IDisposable {
        readonly CancellationTokenSource limit;
        readonly string firstUrl;
        readonly Task<Record[]> first;
        internal readonly Task<string> PlainText,GeniusText;
        Exception error;
        EarlyLookup(Project tags,string url,CancellationToken cancel){
            limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            var ct=limit.Token;
            firstUrl=url;
            first=Task.Run(()=>{
                try{return FetchLyrics(url,ct);}
                catch(Exception e){error=e;return null;}
            });
            PlainText=TryRead(()=>Plain(tags,ct));
            GeniusText=TryRead(()=>Genius(tags,ct,FetchText));
        }
        internal static EarlyLookup Start(Project song,CancellationToken cancel){
            cancel.ThrowIfCancellationRequested();
            // Special editions may be resolved locally or use different
            // providers. Keep their original ordering and eligibility checks.
            if(String.IsNullOrWhiteSpace(song.Title)||Profile(song)!=null||IsHurricane(song)||
               IsEverlastingAcoustic(song)||HebrewTitle(song))return null;
            var tags=new Project{Artist=song.Artist,Title=song.Title};
            string url=Queries(tags).FirstOrDefault();
            return url==null?null:new EarlyLookup(tags,url,cancel);
        }
        internal Record[] Read(string url,CancellationToken ct){
            if(url!=firstUrl)return FetchLyrics(url,ct);
            first.Wait(ct);
            if(error!=null)throw error; // Preserve rate-limit and retry handling.
            return first.Result;
        }
        internal void Stop(){limit.Cancel();}
        public void Dispose(){Stop();limit.Dispose();}
    }
    // One set of replies per conversion. A service that succeeds twice is still
    // just one source. Never combine different recordings or splice lyric lines.
    sealed class LyricReplies {
        public EarlyLookup Early;
        public Project Catalog;
        public List<Line> PreviewClock;
        public string Label,PlainText,GeniusText,IsraelText,Extra,CatalogText;
        public int Round;
        public bool TimingMismatch;
        public string Match(Project p,string video){
            return SelectSource(p,Catalog??new Project(),Label,PlainText,GeniusText,video,
                ()=>TimingMismatch=true,IsraelText,Extra,Round>=2);
        }
        public static void Keep(ref string slot,string body){
            if(!String.IsNullOrWhiteSpace(body)&&body.Length<=100000)slot=body;
        }
    }

    // No upload of audio, transcript or local paths. Fixed HTTPS hosts only.
    static string SearchSlug(string s){
        return Regex.Replace(Fold(s??"").ToLowerInvariant().Replace("'","").Replace("\u2019",""),"[^a-z0-9]+","-").Trim('-');
    }
    internal static string DeeperPage(Project p,bool genius,CancellationToken ct,Func<string,CancellationToken,string> fetch,Action<string> credits=null){
        string artist=SearchSlug(Lead(p.Artist??"")),title=SearchSlug(BaseTitle(p.Title??""));
        if(artist.Length<2||title.Length<1||artist.Length+title.Length>165||artist=="unknown-artist")return null;
        string slug=artist+"-"+title;
        if(genius){
            var htmlText=fetch("https://genius.com/"+Char.ToUpperInvariant(slug[0])+slug.Substring(1)+"-lyrics",ct);
            VoiceRoom.SingerCredits.Capture(p.Artist,p.Title,GeniusRaw(htmlText));
            return GeniusSheet(htmlText);
        }
        var html=fetch("https://lirik.web.id/"+artist[0]+"/"+artist+"/lirik-lagu-"+slug+"/",ct);
        ct.ThrowIfCancellationRequested();
        if(String.IsNullOrEmpty(html)||html.Length>3000000)return null;
        var timeout=TimeSpan.FromMilliseconds(800);
        string part=Regex.Replace(html,@"(?is)<(script|style|noscript|aside|nav|footer|form)\b[^>]*>.*?</\1\s*>"," ",RegexOptions.None,timeout);
        var heading=Regex.Match(part,@"(?is)<h[12]\b[^>]*>([^<]*lirik\s+lagu[^<]*)</h[12]\s*>",RegexOptions.None,timeout);
        if(!heading.Success)heading=Regex.Match(part,@"(?is)<h1\b[^>]*>(.*?)</h1\s*>",RegexOptions.None,timeout);
        if(!heading.Success)return null;
        string name=WebUtility.HtmlDecode(Regex.Replace(heading.Groups[1].Value,"<[^>]*>",""));
        if(SearchSlug(name)!="lirik-lagu-"+slug)return null;
        part=part.Substring(heading.Index+heading.Length);
        part=Regex.Split(part,@"(?is)</article\s*>|<h[123]\b|<div[^>]{0,300}(?:entry-footer|related-post|post-footer|sharedaddy|comments-area)",RegexOptions.None,timeout)[0];
        part=Regex.Replace(part,@"(?is)<a\b[^>]*>.*?</a\s*>","",RegexOptions.None,timeout);
        part=Regex.Replace(part,@"(?i)</p\s*>","\n\n");
        part=Regex.Replace(part,@"(?i)<(?:br\s*/?|/div|/li)\s*>","\n");
        string body=WebUtility.HtmlDecode(Regex.Replace(part,"<[^>]*>","",RegexOptions.None,timeout));
        var blocks=body.Replace("\r","").Split('\n').Select(t=>t.Trim()).ToArray();
        int start=Array.FindIndex(blocks,t=>Regex.IsMatch(t,@"(?i)^\[(intro|verse|chorus|pre-chorus|refrain)\b"));
        var annotated=String.Join("\n",blocks.Skip(Math.Max(0,start))
            .TakeWhile(t=>!Regex.IsMatch(t,@"(?i)^(lirik lagu |lyrics by |share\b|posted by |related\b|tags:|baca juga|lihat juga|copyright|advertisement)")));
        if(credits!=null)credits(annotated);
        else VoiceRoom.SingerCredits.Capture(p.Artist,p.Title,annotated);
        var rows=CleanSheet(annotated);
        return rows.Length>=4&&rows.Length<=700?String.Join("\n",rows):null;
    }

    // Learn a small bidirectional n-gram model for this track. A phrase can
    // provide local evidence even when a partial sheet fails full alignment.
    sealed class ContextVote {
        public string Text;
        public HashSet<int> Sources=new HashSet<int>();
        public int Repeats;
    }
    static string Neighbours(Word[] w,int i){
        return w[i-2].Key+" "+w[i-1].Key+" | "+w[i+1].Key+" "+w[i+2].Key;
    }
    internal static bool NearbyWord(string a,string b){
        if(a.Length<3||b.Length<3||a.Length>35||b.Length>35||Math.Abs(a.Length-b.Length)>2)return false;
        int[] cost=Enumerable.Range(0,b.Length+1).ToArray();
        for(int i=1;i<=a.Length;i++){
            int diag=cost[0];cost[0]=i;
            for(int j=1;j<=b.Length;j++){
                int prior=cost[j];
                cost[j]=Math.Min(Math.Min(cost[j]+1,cost[j-1]+1),diag+(a[i-1]==b[j-1]?0:1));
                diag=prior;
            }
        }
        return cost[b.Length]<=(Math.Min(a.Length,b.Length)>=6?2:1);
    }
    // The phrase decoder can fuse a short run of words into a single cue.
    // Require two matching neighbours on each side and another occurrence
    // of the longer reading. Only subdivide the original word's time slot.
    internal static int SplitJoinedWords(Project song,string continuous,CancellationToken cancel){
        if(song.LyricSource!="Automatic transcription"||String.IsNullOrWhiteSpace(continuous)||continuous.Length>100000)return 0;
        var lines=song.Lines.Select(l=>Words(l.Text,l.A).ToArray()).ToArray();
        var heard=lines.SelectMany(row=>row).ToList();
        var full=Words(continuous,0).ToArray();
        if(heard.Count<12||full.Length<12||heard.Count>6000||full.Length>6000||(long)heard.Count*full.Length>8000000)return 0;
        cancel.ThrowIfCancellationRequested();
        var map=AnchorMap(heard,full);
        var split=new Dictionary<int,Word[]>();
        for(int left=1;left+4<map.Length;left++){
            int at=map[left];
            if(at<1||map[left-1]!=at-1||map[left+1]>=0||map[left+2]>=0)continue;
            int right=left+3;
            if(map[right]<0)right++;
            if(right+1>=map.Length||map[right]!=at+2||map[right+1]!=at+3)continue;
            var phrase=full.Skip(left+1).Take(right-left-1).ToArray();
            if(phrase.Any(w=>!Regex.IsMatch(w.Raw,@"^[\p{L}\p{M}'’\-]{1,24}$")))continue;
            int size=phrase.Sum(w=>w.Key.Length);
            if(size>heard[at+1].Key.Length*2||size*2<heard[at+1].Key.Length)continue;
            // Count the whole phrase with its immediate left and right word,
            // not a common two-word expression elsewhere in the recording.
            int votes=0;
            for(int j=0;j+phrase.Length+1<full.Length;j++){
                if(full[j].Key!=full[left].Key||full[j+phrase.Length+1].Key!=full[right].Key)continue;
                if(phrase.Where((w,k)=>w.Key!=full[j+k+1].Key).Any())continue;
                votes++;j+=phrase.Length;
            }
            if(votes<2)continue;
            int contrary=0;
            for(int j=1;j+1<heard.Count;j++)
                if(heard[j].Key==heard[at+1].Key&&heard[j-1].Key==full[left].Key&&heard[j+1].Key==full[right].Key)contrary++;
            if(votes>contrary)split[at+1]=phrase;
        }
        int offset=0,count=0;
        for(int row=0;row<lines.Length;row++){
            cancel.ThrowIfCancellationRequested();
            var l=song.Lines[row];var words=lines[row];
            int index=offset;offset+=words.Length;
            if(l.Check!="Review"||l.EstimatedMarks||l.Releases!=null||!Timing.Valid(l,words.Length)||
               Regex.Split(l.Text.Trim(),@"\s+").Length!=words.Length)continue;
            var text=new List<string>();var marks=new List<double>();
            for(int j=0;j<words.Length;j++){
                Word[] parts;
                double from=l.Marks[j],to=j+1==words.Length?1:l.Marks[j+1];
                double span=(to-from)*(l.B-l.A);
                if(!split.TryGetValue(index+j,out parts)||span<.13*parts.Length||span>1.6){
                    text.Add(words[j].Raw);marks.Add(from);continue;
                }
                double weight=parts.Sum(w=>Weight(w.Raw)),used=0;
                foreach(var part in parts){
                    marks.Add(from+(to-from)*used/weight);used+=Weight(part.Raw);text.Add(part.Raw);
                }
            }
            if(text.Count==words.Length)continue;
            string replacement=String.Join(" ",text);
            if(replacement.Length>180||Filler(replacement))continue;
            if(String.IsNullOrEmpty(l.Detected))l.Detected=l.Text;
            l.Text=replacement;l.Marks=marks.ToArray();count+=text.Count-words.Length;
        }
        return count;
    }
    internal static int RefineDraft(Project p,CancellationToken ct,params string[] sheets){
        var lines=p.TimingPreview;
        if(!p.TranscriptPreview||lines==null||lines.Count==0)return 0;
        var heard=lines.SelectMany(l=>Words(l.Text,0)).ToArray();
        if(heard.Length<12||heard.Length>6000)return 0;
        var model=new Dictionary<string,Dictionary<string,ContextVote>>();
        var gaps=new Dictionary<int,Dictionary<string,List<string>>>();
        int source=0;
        foreach(var body in sheets.Concat(new string[]{null})){
            ct.ThrowIfCancellationRequested();
            int id=source++;
            bool local=id==sheets.Length;
            if(!local&&(String.IsNullOrWhiteSpace(body)||body.Length>100000))continue;
            var w=local?heard:Words(String.Join(" ",CleanSheet(body).Where(t=>!SectionCue(t)&&!Filler(t))),0).ToArray();
            if(!local){
                if(w.Length<12||w.Length>5000||(long)w.Length*heard.Length>8000000)continue;
                var anchors=AnchorMap(heard.ToList(),w);
                var hits=anchors.Where(x=>x>=0).ToArray();
                if(hits.Length<Math.Max(10,Math.Min(w.Length,heard.Length)*.32)||hits.Last()-hits.First()<10||
                   hits.Select(i=>heard[i].Key).Distinct().Count()<7)continue;
                // Missing words need two agreeing readings, with adjacent anchors
                // on each side. Never move a word across a vocal line boundary.
                for(int a=1;a+4<w.Length;a++){
                    int at=anchors[a];
                    if(at<1||anchors[a-1]!=at-1||anchors[a+1]>=0)continue;
                    int b=a+2;
                    while(b<w.Length&&anchors[b]<0)b++;
                    if(b-a>4||b+1>=w.Length||anchors[b]!=at+1||anchors[b+1]!=at+2)continue;
                    string missing=String.Join(" ",w.Skip(a+1).Take(b-a-1).Select(x=>x.Raw));
                    if(!Regex.IsMatch(missing,@"^[\p{L}\p{M}'’\- ]{1,40}$"))continue;
                    Dictionary<string,List<string>> choices;
                    if(!gaps.TryGetValue(at,out choices))gaps[at]=choices=new Dictionary<string,List<string>>();
                    string missingKey=String.Join(" ",Words(missing,0).Select(x=>x.Key));
                    if(!choices.ContainsKey(missingKey))choices[missingKey]=new List<string>();
                    choices[missingKey].Add(missing);
                }
            }
            for(int i=2;i+2<w.Length;i++){
                string key=Neighbours(w,i);
                Dictionary<string,ContextVote> options;
                if(!model.TryGetValue(key,out options))model[key]=options=new Dictionary<string,ContextVote>();
                ContextVote vote;
                if(!options.TryGetValue(w[i].Key,out vote))options[w[i].Key]=vote=new ContextVote{Text=w[i].Raw};
                if(local)vote.Repeats++;else vote.Sources.Add(id);
            }
        }
        int offset=0,changed=0;
        var result=new List<Line>();
        foreach(var line in lines){
            ct.ThrowIfCancellationRequested();
            var tokens=Words(line.Text,0).ToArray();
            var output=tokens.Select(t=>t.Raw).ToArray();
            bool edited=false;
            for(int j=0;j<tokens.Length;j++){
                int i=offset+j;
                if(i<2||i+2>=heard.Length||tokens.Length<2||line.Check=="Edited")continue;
                var votes=model[Neighbours(heard,i)];
                var current=votes[heard[i].Key];
                if(current.Sources.Count>0||current.Repeats>1)continue;
                var options=votes.Where(v=>v.Key!=heard[i].Key&&(v.Value.Sources.Count>0||v.Value.Repeats>=2)).ToArray();
                if(options.Length!=1)continue;
                var alt=options[0];
                if(alt.Value.Sources.Count<2&&alt.Value.Repeats<2&&!NearbyWord(heard[i].Key,alt.Key))continue;
                if(!Regex.IsMatch(alt.Value.Text,@"^[\p{L}\p{M}'’\-]{1,35}[\.,!?]?$"))continue;
                output[j]=alt.Value.Text;edited=true;changed++;
            }
            bool inserted=false;
            for(int j=0;j+1<tokens.Length&&line.Check!="Edited";j++){
                Dictionary<string,List<string>> choices;
                if(!gaps.TryGetValue(offset+j,out choices)||choices.Count!=1)continue;
                var additions=choices.Values.First();
                if(additions.Count<2)continue;
                output[j]+=" "+additions[0];changed++;edited=inserted=true;
            }
            offset+=tokens.Length;
            string text=edited?String.Join(" ",output):line.Text;
            if(text.Length>180)return 0;
            result.Add(new Line(line.A,line.B,text){Marks=inserted?null:line.Marks,Singer=line.Singer,Check="Review",Detected=line.Text});
        }
        if(changed==0)return 0;
        Studio.Check(new Project{Duration=p.Duration,Lines=result});
        p.TimingPreview=result;
        p.Report=changed+" contextual corrections in the preview. Check uncertain words before rendering."+(p.PartialTranscript?" Some sections may be missing.":"");
        return changed;
    }
    static string ExactSheet(Project p,Record[] hits){
        if(String.IsNullOrWhiteSpace(p.Artist))return null;
        foreach(var r in Candidates(p,hits)){
            if(!Same(CatalogTitle(p.Artist,p.Title),CatalogTitle(r.artistName,r.trackName))||!SharedArtist(p.Artist,r.artistName)||
               Math.Abs(p.Duration-r.duration.Value)>2.1||String.IsNullOrWhiteSpace(r.plainLyrics)||r.plainLyrics.Length>100000)continue;
            var rows=CleanSheet(r.plainLyrics);
            if(rows.Length>=4&&rows.Length<=700&&!rows.Any(x=>x.Length>180||Filler(x)))return String.Join("\n",rows);
        }
        return null;
    }
    static string CheckOnce(Project p,CancellationToken cancel,string video,LyricReplies replies,int budget){
        cancel.ThrowIfCancellationRequested();
        p.LyricSource=null;
        if(String.IsNullOrWhiteSpace(p.Title))return "Enter the song title to check lyrics.";
        var sheet=Profile(p);
        bool acoustic=IsEverlastingAcoustic(p),hurricane=IsHurricane(p);
        if((acoustic||hurricane||sheet!=null&&(sheet.followAudio||sheet.sourceOffsets!=null))&&!String.IsNullOrWhiteSpace(video)){
            string local=replies.Match(p,video);
            if(p.LyricSource!=null||replies.TimingMismatch)return local;
        }
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
            var timer=System.Diagnostics.Stopwatch.StartNew();
            limit.CancelAfter(budget);
            var ct=limit.Token;
            // Each worker owns its result. A late catalog response can never
            // write to a later attempt or to the active project's timeline.
            bool hebrew=sheet==null&&!hurricane&&!acoustic&&HebrewTitle(p);
            var early=replies.Round==0?replies.Early:null;
            var catalog=CloneDraft(p);
            var label=TryRead(()=>hurricane?GetHurricaneReference(ct):acoustic?GetAcousticReference(ct):hebrew?HebrewSource(p,ct,FetchText):sheet==null?null:Publisher(sheet,ct));
            var israel=TryRead(()=>hebrew?IsraelSource(p,ct,FetchText):null);
            string raw=null;
            var search=TryRead(()=>hurricane?HurricaneCatalog(catalog,ct):hebrew?HebrewCatalog(catalog,ct,FetchLyrics):Lookup(catalog,ct,(url,token)=>{
                var hits=early==null?FetchLyrics(url,token):early.Read(url,token);
                if(raw==null&&sheet==null)raw=ExactSheet(catalog,hits);
                foreach(var hit in Candidates(p,hits).Take(2)){
                    VoiceRoom.SingerCredits.Capture(p.Artist,p.Title,hit.plainLyrics);
                    VoiceRoom.SingerCredits.Capture(p.Artist,p.Title,hit.syncedLyrics);
                }
                return hits;
            }));
            var plain=early==null?TryRead(()=>Plain(p,ct)):early.PlainText;
            bool deeper=replies.Round++>0&&sheet==null&&!hurricane&&!acoustic;
            var genius=early==null?TryRead(()=>deeper&&replies.GeniusText==null?DeeperPage(p,true,ct,FetchText):Genius(p,ct,FetchText)):early.GeniusText;
            var extra=TryRead(()=>deeper&&replies.Extra==null?DeeperPage(p,false,ct,FetchText):null);
            var remaining=new List<Task<string>>{label,search,plain,genius,israel,extra};
            string report=null;
            try{
                // Don't wait for a slow service after another source has
                // verified the entire recording or a pair of sources agrees.
                while(remaining.Count>0){
                    int left=Math.Max(0,budget-(int)timer.ElapsedMilliseconds);
                    int index=Task.WaitAny(remaining.ToArray(),left,cancel);
                    if(index<0)break;
                    bool changed=false;
                    foreach(var task in remaining.Where(t=>t.IsCompleted).ToArray()){
                        remaining.Remove(task);
                        string body=Done(task);
                        if(task==search&&raw!=null){
                            LyricReplies.Keep(ref replies.CatalogText,raw);
                            if(String.IsNullOrWhiteSpace(catalog.Reference))catalog.Reference=raw;
                        }
                        if(task==search&&task.Status==TaskStatus.RanToCompletion&&catalog.TimingPreview!=null)
                            replies.PreviewClock=catalog.TimingPreview;
                        if(String.IsNullOrWhiteSpace(body))continue;
                        if(task!=search)VoiceRoom.SingerCredits.Capture(p.Artist,p.Title,body);
                        if(task==search){
                            if(String.IsNullOrWhiteSpace(catalog.Reference))continue;
                            replies.Catalog=catalog;
                        }else if(task==label)LyricReplies.Keep(ref replies.Label,body);
                        else if(task==extra)LyricReplies.Keep(ref replies.Extra,body);
                        else if(task==israel)LyricReplies.Keep(ref replies.IsraelText,body);
                        else if(task==plain)LyricReplies.Keep(ref replies.PlainText,body);
                        else LyricReplies.Keep(ref replies.GeniusText,body);
                        changed=true;
                    }
                    cancel.ThrowIfCancellationRequested();
                    if(!changed)continue;
                    if(hebrew&&(remaining.Contains(search)||
                       (replies.Label==null&&replies.IsraelText==null&&(remaining.Contains(label)||remaining.Contains(israel)))))continue;
                    // Give the timed catalog a chance to disambiguate a missing
                    // verse before accepting two text-only replies.
                    if(sheet==null&&!acoustic&&!hurricane&&remaining.Contains(search))continue;
                    report=replies.Match(p,video);
                    if(p.LyricSource!=null||replies.TimingMismatch)return report;
                }
                cancel.ThrowIfCancellationRequested();
                return replies.Match(p,video);
            }finally{limit.Cancel();if(early!=null)early.Stop();}
        }
    }
    public static string Check(Project p,CancellationToken cancel,string video=null){
        return CheckOnce(p,cancel,video,new LyricReplies(),24000);
    }

    // Keep the vocal clock. Compare whole word sequences so a different
    // edition cannot silently replace a repeated verse or chorus.
    internal static string CompareReading(Project p,params string[] references){
        if(!p.TranscriptPreview||p.TimingPreview==null)return null;
        var tokens=p.TimingPreview.SelectMany(l=>Words(l.Text,0)).Select(w=>w.Key).ToArray();
        if(tokens.Length<12||tokens.Length>6000)return null;
        foreach(var body in references){
            if(String.IsNullOrWhiteSpace(body)||body.Length>100000)continue;
            var rows=CleanSheet(body).Where(t=>!SectionCue(t)&&!Filler(t));
            if(tokens.SequenceEqual(Words(String.Join(" ",rows),0).Select(w=>w.Key)))
                return "All "+tokens.Length+" words match a lyric source in order.";
        }
        return null;
    }
    internal static bool PrepareAutomatic(Project p,bool review){
        if(review||!p.Pending)return false;
        if(p.TimingPreview==null&&!OfferTranscript(p))return false;
        bool audio=p.TranscriptPreview,partial=p.PartialTranscript;
        string comparison=p.WordAgreement;
        Studio.Check(new Project{Duration=p.Duration,Lines=p.TimingPreview});
        p.Lines=p.TimingPreview;p.TimingPreview=null;p.Draft=null;
        p.LyricSource=audio?"Automatic transcription":"Automatic studio timing";
        p.Report=audio?(comparison!=null?comparison:
            "Automatic transcription. Some words may be inaccurate."):"Automatic lyrics with estimated timing.";
        if(partial)p.Report+=" Some sections may be missing.";
        p.TranscriptPreview=p.PartialTranscript=false;
        return true;
    }
    internal static void Resolve(Project p,CancellationToken ct,string video,Action<string> progress=null,Func<string> listenAgain=null,EarlyLookup early=null){
        p.WordAgreement=null;
        var replies=new LyricReplies{Early=early};
        ResolveWithRetries(p,ct,video,progress,CheckOnce,replies);
        ct.ThrowIfCancellationRequested();
        if(p.Pending&&p.TimingPreview==null&&OfferTranscript(p)&&!replies.TimingMismatch&&
           Profile(p)==null&&!IsHurricane(p)&&!IsEverlastingAcoustic(p)){
            // Try the editor's additional sources before releasing unverified speech.
            if(!HebrewTitle(p)&&p.Draft!=null&&p.Draft.Count>=4&&!String.IsNullOrWhiteSpace(p.Artist)&&!String.IsNullOrWhiteSpace(p.Title)){
                using(var extra=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                    extra.CancelAfter(9500);
                    try{
                        var data=new VoiceRoom.SingerCredits.Evidence();
                        CheckSheets(p,extra.Token,data.Add);
                        var recovered=data.Recover(new Project{Title=p.Title,Artist=p.Artist,Hash=p.Hash,
                            Duration=p.Duration,PitchGuide=p.PitchGuide,Lines=p.Draft},extra.Token);
                        ct.ThrowIfCancellationRequested();
                        if(recovered!=null){
                            p.Lines=recovered.Lines;p.LyricSource=recovered.LyricSource;p.Report=recovered.Report;
                            p.Draft=p.TimingPreview=null;p.TranscriptPreview=p.PartialTranscript=false;
                            return;
                        }
                    }catch(Exception){ct.ThrowIfCancellationRequested();}
                }
            }
            string second=null;
            if(listenAgain!=null){
                ct.ThrowIfCancellationRequested();
                try{second=listenAgain();}catch(Exception){ct.ThrowIfCancellationRequested();}
            }
            ct.ThrowIfCancellationRequested();
            try{RefineDraft(p,ct,replies.Extra,replies.GeniusText,replies.PlainText,video,
                replies.CatalogText??(replies.Catalog==null?null:replies.Catalog.Reference),replies.Label,replies.IsraelText,second);
                var match=CompareReading(p,replies.Extra,replies.GeniusText,replies.PlainText,video,
                    replies.CatalogText,replies.Label,replies.IsraelText);
                p.WordAgreement=match;
                if(match!=null)p.Report=match;
            }
            catch(OperationCanceledException){throw;}
            catch(Exception){ct.ThrowIfCancellationRequested();}
        }
    }
    static void ResolveWithRetries(Project p,CancellationToken ct,string video,Action<string> progress,
        Func<Project,CancellationToken,string,LyricReplies,int,string> lookup,LyricReplies collected=null){
        ct.ThrowIfCancellationRequested();
        var timer=System.Diagnostics.Stopwatch.StartNew();
        var replies=collected??new LyricReplies();
        int[] delay={0,800,2200};
        int[] timeout={24000,17000,11000};
        string report=null;
        for(int attempt=0;attempt<delay.Length;attempt++){
            ct.ThrowIfCancellationRequested();
            if(attempt>0){
                if(timer.ElapsedMilliseconds+delay[attempt]>=55000)break;
                if(progress!=null)progress("Searching additional lyric sources ("+(attempt+1)+" of "+delay.Length+")...");
                if(ct.WaitHandle.WaitOne(delay[attempt]))ct.ThrowIfCancellationRequested();
            }
            int budget=Math.Min(timeout[attempt],55000-(int)timer.ElapsedMilliseconds);
            if(budget<=0)break;
            // Start every comparison from the original vocal timing. No audio
            // processing, saving, rendering or project state changes on a miss.
            var work=CloneDraft(new Project{Title=p.Title,Artist=p.Artist,Hash=p.Hash,
                Duration=p.Duration,PitchGuide=p.PitchGuide,Lines=p.Draft??p.Lines});
            report=lookup(work,ct,video,replies,budget);
            ct.ThrowIfCancellationRequested();
            if(work.LyricSource!=null){
                Studio.Check(work);
                p.Lines=work.Lines;p.LyricSource=work.LyricSource;p.Draft=null;p.Report=report;
                p.TimingPreview=null;p.TranscriptPreview=false;
                return;
            }
            if(work.TimingPreview!=null){
                Hold(p,report);p.TimingPreview=work.TimingPreview;return;
            }
            if(replies.TimingMismatch||String.IsNullOrWhiteSpace(p.Title))break;
        }
        ct.ThrowIfCancellationRequested();
        Hold(p,report??"Lyrics unavailable. Your vocal timing is saved for another attempt.");
        if(replies.PreviewClock!=null&&!replies.TimingMismatch&&Profile(p)==null&&!IsHurricane(p)&&!IsEverlastingAcoustic(p)){
            p.TimingPreview=replies.PreviewClock;p.TranscriptPreview=p.PartialTranscript=false;
            p.Report="Matching catalog edition found. Too few words were heard to verify it. Check the words and timing before rendering.";
        }
    }
 }
}
