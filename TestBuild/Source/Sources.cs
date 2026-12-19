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
        if(!Regex.IsMatch(description,LyricsHeader))return null;
        return String.Join("\n",CleanSheet(description));
    }
    static string ReferenceText(string text,double duration){
        if(Regex.IsMatch(text,@"\[\d+:\d"))
            return String.Join("\n",Studio.ImportText(text,duration+8).Select(l=>l.Text));
        return String.Join("\n",CleanSheet(text));
    }
    internal static string GeniusSheet(string html){
        if(String.IsNullOrWhiteSpace(html))return null;
        var blocks=Regex.Matches(html,@"(?is)<div\b[^>]*\bdata-lyrics-container\s*=\s*['""]true['""][^>]*>(.*?)</div>",RegexOptions.None,TimeSpan.FromSeconds(1));
        var body=String.Join("\n",blocks.Cast<Match>().Select(x=>x.Groups[1].Value));
        body=Regex.Replace(body,@"(?i)<br\s*/?>","\n");
        body=WebUtility.HtmlDecode(Regex.Replace(body,"<[^>]*>",""));
        return String.Join("\n",CleanSheet(body));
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
            return GeniusSheet(fetch("https://genius.com"+song.path,ct));
        }
        return null;
    }
    // A provider may wrap the same text at different places. Restore the
    // publisher's breaks only after checking the complete digest.
    static string[] ProfileRows(CueSheet sheet,string[] rows){
        if(sheet!=null&&sheet.followAudio)return ArtistRows(sheet,rows);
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
    internal static string SelectSource(Project p,Project catalog,string label,string plain,string genius,string video,Action timingMismatch=null,string israel=null){
        if(IsHurricane(p))return CheckHurricane(p,new[]{label,video,catalog.Reference,genius,plain},timingMismatch);
        if(IsEverlastingAcoustic(p))return CheckAcoustic(p,label,catalog.Reference,genius,plain,video,timingMismatch);
        var sheet=Profile(p);
        if(sheet==null){
            string selected=CompareRecordings(p,catalog,label,israel,video,genius,plain);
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
            new {Name="Genius",Body=genius},new {Name="Video description",Body=video}};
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
    // One set of replies per conversion. A service that succeeds twice is still
    // just one source. Never combine different recordings or splice lyric lines.
    sealed class LyricReplies {
        public Project Catalog;
        public List<Line> PreviewClock;
        public string Label,PlainText,GeniusText,IsraelText;
        public bool TimingMismatch;
        public string Match(Project p,string video){
            return SelectSource(p,Catalog??new Project(),Label,PlainText,GeniusText,video,
                ()=>TimingMismatch=true,IsraelText);
        }
        public static void Keep(ref string slot,string body){
            if(!String.IsNullOrWhiteSpace(body)&&body.Length<=100000)slot=body;
        }
    }

    static string CheckOnce(Project p,CancellationToken cancel,string video,LyricReplies replies,int budget){
        cancel.ThrowIfCancellationRequested();
        p.LyricSource=null;
        if(String.IsNullOrWhiteSpace(p.Title))return "Enter the song title to check lyrics.";
        var sheet=Profile(p);
        bool acoustic=IsEverlastingAcoustic(p),hurricane=IsHurricane(p);
        if((acoustic||hurricane||sheet!=null&&sheet.followAudio)&&!String.IsNullOrWhiteSpace(video)){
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
            var catalog=CloneDraft(p);
            var label=TryRead(()=>hurricane?GetHurricaneReference(ct):acoustic?GetAcousticReference(ct):hebrew?HebrewSource(p,ct,FetchText):sheet==null?null:Publisher(sheet,ct));
            var israel=TryRead(()=>hebrew?IsraelSource(p,ct,FetchText):null);
            var search=TryRead(()=>hurricane?HurricaneCatalog(catalog,ct):hebrew?HebrewCatalog(catalog,ct,FetchLyrics):Lookup(catalog,ct,FetchLyrics));
            var plain=TryRead(()=>Plain(p,ct));
            var genius=TryRead(()=>Genius(p,ct,FetchText));
            var remaining=new List<Task<string>>{label,search,plain,genius,israel};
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
                        if(task==search&&task.Status==TaskStatus.RanToCompletion&&catalog.TimingPreview!=null)
                            replies.PreviewClock=catalog.TimingPreview;
                        if(String.IsNullOrWhiteSpace(body))continue;
                        if(task==search){
                            if(String.IsNullOrWhiteSpace(catalog.Reference))continue;
                            replies.Catalog=catalog;
                        }else if(task==label)LyricReplies.Keep(ref replies.Label,body);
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
            }finally{limit.Cancel();}
        }
    }
    public static string Check(Project p,CancellationToken cancel,string video=null){
        return CheckOnce(p,cancel,video,new LyricReplies(),24000);
    }

    internal static void Resolve(Project p,CancellationToken ct,string video,Action<string> progress=null){
        ResolveWithRetries(p,ct,video,progress,CheckOnce);
        ct.ThrowIfCancellationRequested();
        if(p.Pending&&p.TimingPreview==null)OfferTranscript(p);
    }
    static void ResolveWithRetries(Project p,CancellationToken ct,string video,Action<string> progress,
        Func<Project,CancellationToken,string,LyricReplies,int,string> lookup){
        ct.ThrowIfCancellationRequested();
        var timer=System.Diagnostics.Stopwatch.StartNew();
        var replies=new LyricReplies();
        int[] delay={0,800,2200};
        int[] timeout={24000,17000,11000};
        string report=null;
        for(int attempt=0;attempt<delay.Length;attempt++){
            ct.ThrowIfCancellationRequested();
            if(attempt>0){
                if(timer.ElapsedMilliseconds+delay[attempt]>=55000)break;
                if(progress!=null)progress("Checking lyrics again automatically ("+(attempt+1)+" of "+delay.Length+")...");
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
