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
                if(timed.Count!=trial.Lines.Count||next!=words.Length||SkipsVocals(p,timed))continue;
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
    // A source can match both choruses and still omit a verse. When a
    // fallback alignment leaves a long gap, check both the local pitch
    // and the presence of distinct vocal phrases inside the gap.
    internal static bool SkipsVocals(Project recording,List<Line> candidate){
        var heard=recording.Draft??recording.Lines;
        if(heard==null||heard.Count<3||candidate.Count<2)return false;
        var notes=recording.Guide();
        if(notes==null||Math.Abs(notes.Length-150-recording.Duration*50)>55)return false;
        for(int i=0;i<=candidate.Count;i++){
            double a=i==0?0:candidate[i-1].B,b=i==candidate.Count?recording.Duration:candidate[i].A;
            if(b-a<10)continue;
            int frames=0;
            for(int j=150+(int)((a+.5)*50);j<Math.Min(notes.Length,150+(int)((b-.5)*50));j++)
                if(notes[j]!=0&&++frames>=200)break;
            if(frames<200)continue;
            int phrases=0;double end=a+.5;
            foreach(var line in heard){
                if(line==null||line.A<end||line.A>b-1||line.B-line.A<.2||line.B>b+.4)continue;
                if(++phrases>=3)return true;
                end=line.A+.65;
            }
        }
        return false;
    }
    // Catalog words are authoritative only for a matching edition. The pitch
    // guide checks the timing independently of the speech recognizer.
    // A held note or a guitar leaking into the vocal can look like a
    // missing verse. Use only the density of speech sounds for this test.
    internal static bool SparseSounds(VocalAlignment.Peak[] peaks,double a,double b){
        if(peaks==null||peaks.Length<40||b-a<.3)return false;
        int sounds=0,breaks=0;
        foreach(var x in peaks){
            if(x.Time<a)continue;
            if(x.Time>=b)break;
            if(x.Confidence<.25)continue;
            if(x.Letter=='|')breaks++;else sounds++;
        }
        // Normalize sparse boundary detections for longer sustained tones.
        double seconds=b-a;
        return sounds<=Math.Min(8,Math.Max(1,seconds))&&breaks<=Math.Min(4,Math.Max(1,seconds*.5));
    }
    internal static bool UnsupportedExtra(List<Line> longer,List<Line> shorter,VocalAlignment.Peak[] peaks){
        if(peaks==null||peaks.Length<longer.Count*5)return false;
        var a=WordSequence(String.Join(" ",longer.Select(l=>l.Text))).Split(' ');
        var b=WordSequence(String.Join(" ",shorter.Select(l=>l.Text))).Split(' ');
        if(a.Length<=b.Length||b.Length<a.Length*.94)return false;
        int j=0;
        foreach(var word in a)if(j<b.Length&&word==b[j])j++;
        if(j!=b.Length)return false;
        // Only penalize a cue unique to this edition. A shared scream or
        // backing passage with unclear articulation should not decide a tie.
        return longer.Any(l=>Words(l.Text,0).Count()>=5&&l.B-l.A>=2&&
            !shorter.Any(x=>x.A<l.B-.6&&x.B>l.A+.6)&&SparseSounds(peaks,l.A+.08,l.B-.12));
    }
    // Some synced editions spell a short backing response differently.
    // Compare only for selection. Keep the winning sheet, including its
    // original responses and timestamps, intact.
    static readonly Regex BackingCue=new Regex(
        @"\(\s*(?:oh+|ah+|ooh+|yeah|yes)(?:[\s,-]+(?:oh+|ah+|ooh+)){0,2}[!.,]?\s*\)",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static bool SameLead(List<Line> a,List<Line> b){
        if(a.Count!=b.Count||a.Count<5)return false;
        int differences=0;
        var offsets=new List<double>();
        for(int i=0;i<a.Count;i++){
            double offset=Math.Abs(a[i].A-b[i].A);
            if(offset>1.25)return false;
            offsets.Add(offset);
            if(WordSequence(a[i].Text)==WordSequence(b[i].Text))continue;
            if(++differences>Math.Min(4,Math.Max(1,a.Count/10)))return false;
            string x=BackingCue.Replace(a[i].Text," "),y=BackingCue.Replace(b[i].Text," ");
            if(Words(x,0).Count()<3||WordSequence(x)!=WordSequence(y))return false;
        }
        offsets.Sort();
        return differences>0&&offsets[offsets.Count/2]<=.65;
    }
    internal static Project ExactClock(Project p,Record[] hits,Func<List<Line>,VocalAlignment.Peak[]> measure=null){
        if(String.IsNullOrWhiteSpace(p.Artist)||String.IsNullOrWhiteSpace(p.Title)||
           p.Duration<15||Profile(p)!=null||IsHurricane(p)||IsEverlastingAcoustic(p)||
           (p.Draft??p.Lines).Any(l=>l!=null&&(l.Check=="Edited"||l.Check=="Restored")))return null;
        var notes=p.Guide();
        if(notes==null||Math.Abs(notes.Length-150-p.Duration*50)>55)return null;
        var voiced=new int[notes.Length+1];
        for(int i=150;i<notes.Length;i++)voiced[i+1]=voiced[i]+(notes[i]==0?0:1);
        Func<double,int> at=t=>voiced[Math.Min(notes.Length,Math.Max(150,150+(int)Math.Round(t*50)))];
        int total=voiced.Last();
        if(total<100)return null;
        Project best=null;
        bool tried=false;
        VocalAlignment.Peak[] peaks=null;
        Action<List<Line>> check=rows=>{
            if(tried||measure==null)return;
            tried=true;peaks=measure(rows);
        };
        foreach(var r in Candidates(p,hits).Where(x=>SameCredit(x.artistName,p.Artist)&&
            Same(CatalogTitle(x.artistName,x.trackName),CatalogTitle(p.Artist,p.Title))&&
            Math.Abs(x.duration.Value-p.Duration)<=2.1&&!String.IsNullOrWhiteSpace(x.syncedLyrics)&&
            x.syncedLyrics.Length<=100000).Take(8)){
            List<Line> rows;
            try{
                rows=Studio.ImportText(r.syncedLyrics,p.Duration+1);
                if(rows.Count<5||rows.Count>700||rows[0].A>p.Duration*.35||rows.Last().A<p.Duration*.55||
                   rows.Any(l=>l.A>=p.Duration-.1||l.Text.Length>180||Filler(l.Text)||SectionCue(l.Text)||
                      !Words(l.Text,0).Any()||Words(l.Text,0).Count()>=Math.Max(5,9*(l.B-l.A))))continue;
                foreach(var l in rows){l.B=Math.Min(l.B,p.Duration);l.Check="Synced";}
                Studio.Check(new Project{Duration=p.Duration,Lines=rows});
            }catch(Exception ex){if(ex is OutOfMemoryException||ex is OperationCanceledException)throw;continue;}
            // Check entries in every third, and reject sheets that skip a
            // substantial stretch of the vocal even if the chorus lines fit.
            int present=0,uncovered=0;
            var thirds=new int[3];
            double end=0;bool missing=false;
            for(int i=0;i<rows.Count;i++){
                var l=rows[i];
                double start=Math.Max(0,l.A-.45);
                if(start>end){
                    int gap=at(start)-at(end);
                    if(gap>200){
                        check(rows);
                        if(!SparseSounds(peaks,end,start))missing=true;
                    }
                    uncovered+=gap;
                }
                end=Math.Min(l.A+7.5,i+1<rows.Count?rows[i+1].A:p.Duration);
                if(at(Math.Min(end,l.A+1.5))-at(start)>=5){present++;thirds[3*i/rows.Count]++;}
            }
            int tail=total-at(end);
            if(missing||tail>200||uncovered+tail>total*.12||present<rows.Count*.70||thirds.Any(n=>n==0))continue;
            var body=String.Join("\n",rows.Select(l=>l.Text));
            if(best!=null){
                if(WordSequence(body)==WordSequence(best.Reference)||SameLead(best.Lines,rows))continue;
                check(rows);
                // Never merge editions, count duplicate catalog IDs as votes,
                // or fill a disputed passage with recognition output.
                bool oldWeak=UnsupportedExtra(best.Lines,rows,peaks),newWeak=UnsupportedExtra(rows,best.Lines,peaks);
                if(oldWeak==newWeak)return null;
                if(newWeak)continue;
            }
            best=new Project{Duration=p.Duration,Lines=rows,Reference=body,LyricSource="LRCLIB #"+r.id,
                Report="Synced lyrics matched by artist, title, duration and vocal timing."};
        }
        return best;
    }
    // Several releases can carry the same words but disagree on where a
    // repeated verse belongs. Compare whole sheets against the isolated singer.
    // Letter evidence ranks clocks only. It never supplies display text.
    internal static Project RecordedClock(Project song,Record[] hits,VocalAlignment.Peak[] peaks,bool preview=false,string path=null,CancellationToken cancel=default(CancellationToken)){
        if(peaks==null||peaks.Length<60||hits==null||song.Duration>1200||String.IsNullOrWhiteSpace(song.Artist)||
            song.Lines.Count!=0||song.Draft!=null||Profile(song)!=null||HebrewTitle(song)||IsEverlastingAcoustic(song)||IsHurricane(song))return null;
        var choices=Candidates(song,hits).Where(r=>Math.Abs(r.duration.Value-song.Duration)<=2.1&&
            !String.IsNullOrWhiteSpace(r.syncedLyrics)&&r.syncedLyrics.Length<100000)
            .GroupBy(r=>r.syncedLyrics).Select(g=>g.First()).Take(10).ToArray();
        double best=0;Project result=null;int attempts=0;
        foreach(var r in choices){
            List<Line> rows;
            try{
                rows=Studio.ImportText(r.syncedLyrics,song.Duration+.05);
                if(rows.Count<5||rows.Count>700||rows.Any(l=>l.Text.Length>180||l.A>=song.Duration-.05||Filler(l.Text)||SectionCue(l.Text)))continue;
                foreach(var row in rows){row.B=Math.Min(row.B,song.Duration);row.Check="Synced";}
                Studio.Check(new Project{Lines=rows,Duration=song.Duration});
            }catch(Exception ex){if(ex is OutOfMemoryException)throw;continue;}
            double shift=0;
            if(path!=null&&rows.Count>=12&&SameCredit(song.Artist,r.artistName)&&attempts++<2){
                double fit;
                var aligned=VocalAlignment.FollowText(song,String.Join("\n",rows.Select(l=>l.Text)),path,cancel,out fit);
                shift=VocalAlignment.ClockOffset(rows,aligned,fit);
                if(shift!=0){
                    try{rows=Timing.Shift(rows,shift,song.Duration);}
                    catch(ArgumentException){shift=0;}
                }
            }
            int count=0,matched=0,letters=0,covered=0;
            double delay=0;var thirds=new int[3];
            int cursor=0;
            for(int i=0;i<rows.Count;i++){
                var line=rows[i];string key=Regex.Replace(line.Text.ToUpperInvariant(),"[^A-Z]","");
                if(key.Length<4||NonLexical(line.Text))continue;
                count++;letters+=key.Length;
                while(cursor<peaks.Length&&peaks[cursor].Time<line.A-.25)cursor++;
                var dp=new int[key.Length+1];double first=-1;
                for(int j=cursor;j<peaks.Length&&peaks[j].Time<line.B+.18;j++){
                    var peak=peaks[j];
                    if(peak.Letter=='|'||peak.Confidence<.22)continue;
                    if(first<0)first=peak.Time;
                    for(int k=key.Length;k>=1;k--)if(key[k-1]==peak.Letter)dp[k]=Math.Max(dp[k],dp[k-1]+1);
                    for(int k=1;k<=key.Length;k++)dp[k]=Math.Max(dp[k],dp[k-1]);
                }
                int agree=dp[key.Length];matched+=agree;
                delay+=first<0?1:Math.Min(1,Math.Abs(first-line.A-.08));
                if(agree>=Math.Max(3,key.Length*.38)){
                    covered++;thirds[i*3/rows.Count]++;
                }
            }
            if(count<5||letters==0)continue;
            double ratio=(double)matched/letters,coverage=(double)covered/count;
            double score=ratio+.35*coverage-.18*delay/count;
            if(score<=best)continue;
            bool missed=false;
            for(int i=0;i<=rows.Count;i++){
                double from=i==0?0:rows[i-1].B,until=i==rows.Count?song.Duration:rows[i].A;
                if(until-from>6&&peaks.Count(t=>t.Letter!='|'&&t.Time>from+.5&&t.Time<until-.5&&t.Confidence>.4)>13){missed=true;break;}
            }
            bool strong=!missed&&SameCredit(song.Artist,r.artistName)&&ratio>=.55&&coverage>=.74&&thirds.Min()>0&&
                rows.First().A<song.Duration*.35&&rows.Last().A>song.Duration*.55;
            if(!strong&&!preview)continue;
            best=score;result=new Project{Lines=rows,Duration=song.Duration,LyricSource="LRCLIB #"+r.id,
                Reference=String.Join("\n",rows.Select(l=>l.Text)),VocalReview=!strong,
                Report=(shift==0?"":"Adjusted the release offset by "+shift.ToString("0.00")+" s. ")+String.Format("Vocal evidence on {0}/{1} lyric lines. Letter agreement {2:P0}.",covered,count,ratio)};
        }
        return result;
    }
    internal static bool NonLexical(string s){
        return Regex.IsMatch(s,@"(?i)^[(),.!?\s\u2010-\u2014aoeuh-]+$");
    }
    static void UseSheet(Project p,Project sheet){
        p.Lines=sheet.Lines;p.LyricSource=sheet.LyricSource;p.Report=sheet.Report;
        p.Draft=p.TimingPreview=null;p.TranscriptPreview=p.PartialTranscript=p.VocalReview=false;
        p.VerificationIssue=null;
    }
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
                try{
                    try{return FetchLyrics(url,ct);}
                    catch(WebException ex){
                        // Retry only transient transport errors. Leave refusals
                        // and rate limits to the existing provider policy.
                        if(ex.Status!=WebExceptionStatus.Timeout&&ex.Status!=WebExceptionStatus.ConnectFailure&&
                           ex.Status!=WebExceptionStatus.ConnectionClosed&&ex.Status!=WebExceptionStatus.ReceiveFailure)throw;
                        if(ct.WaitHandle.WaitOne(900))ct.ThrowIfCancellationRequested();
                        return FetchLyrics(url,ct);
                    }
                }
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
        internal bool TryTimed(Project song,CancellationToken ct,Func<List<Line>,VocalAlignment.Peak[]> measure,string path){
            if(!first.Wait(3500,ct)||error!=null||first.Result==null)return false;
            VocalAlignment.Peak[] observed=null;bool attempted=false;
            Func<List<Line>,VocalAlignment.Peak[]> once=rows=>{
                if(!attempted&&measure!=null){attempted=true;observed=measure(rows);}
                return observed;
            };
            var edition=ExactClock(song,first.Result,once);
            if(edition==null&&measure!=null&&first.Result!=null){
                var hit=Candidates(song,first.Result).FirstOrDefault(r=>SameCredit(song.Artist,r.artistName)&&
                    Math.Abs(song.Duration-r.duration.Value)<=2.1&&!String.IsNullOrEmpty(r.syncedLyrics)&&r.syncedLyrics.Length<100000);
                if(hit!=null){
                    List<Line> rows=null;
                    try{rows=Studio.ImportText(hit.syncedLyrics,song.Duration);}catch(Exception ex){if(ex is OutOfMemoryException)throw;}
                    if(rows!=null&&rows.Count>=5)edition=RecordedClock(song,first.Result,once(rows),false,path,ct);
                }
            }
            var plain=Done(PlainText);var genius=Done(GeniusText);
            if(edition==null&&measure!=null){
                // Score the available sheets against a single acoustic pass before
                // asking the slower transcriber to supply any missing words.
                var sheets=new[]{ExactSheet(song,first.Result),plain,genius};
                var seed=sheets.FirstOrDefault(t=>!String.IsNullOrWhiteSpace(t)&&t.Length<=60000);
                if(seed!=null){
                    var outline=once(CleanSheet(seed).Select(t=>new Line(0,1,t)).ToList());
                    if(outline!=null){
                        var text=OutlineChoice(sheets,outline,ct);
                        string peer=sheets.FirstOrDefault(t=>t!=text&&!String.IsNullOrWhiteSpace(t));
                        double support;var rows=VocalAlignment.FollowText(song,text,path,ct,out support,peer);
                        if(rows!=null&&support>=.56&&rows.Count(l=>l.Check=="Aligned")>=.80*rows.Count&&
                            peer!=null&&WordSequence(String.Join("\n",CleanSheet(peer)))==WordSequence(String.Join("\n",CleanSheet(text)))){
                            edition=new Project{Lines=rows,LyricSource="Matching online sheets",Report="Two lyric sources agree. Timed to the isolated vocal."};
                        }
                    }
                }
            }
            if(edition==null)return false;
            UseSheet(song,edition);
            // The normal requests were started during separation. Ask another
            // provider only when these disagree or neither returned a sheet.
            string extra=null;
            if(new[]{plain,genius}.All(t=>String.IsNullOrWhiteSpace(t))||
               new[]{plain,genius}.Any(t=>!String.IsNullOrWhiteSpace(t)&&!FullText(song,t))){
                using(var more=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                    more.CancelAfter(3000);
                    try{extra=DeeperPage(song,false,more.Token,FetchText);}
                    catch(Exception ex){ct.ThrowIfCancellationRequested();if(ex is OutOfMemoryException)throw;}
                }
            }
            CombineSheets(song,new[]{plain,genius,extra});
            return true;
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
        public bool TimingMismatch,ReverseChecked;
        public Record[] Editions;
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
            string raw=null;Project exact=null;
            var editions=new List<Record>();
            var search=TryRead(()=>hurricane?HurricaneCatalog(catalog,ct):hebrew?HebrewCatalog(catalog,ct,FetchLyrics):Lookup(catalog,ct,(url,token)=>{
                var hits=early==null?FetchLyrics(url,token):early.Read(url,token);
                if(hits!=null)editions.AddRange(hits.Where(r=>r!=null&&SameCredit(p.Artist,r.artistName)&&Same(BaseTitle(p.Title),BaseTitle(r.trackName))).Take(6));
                if(sheet==null&&exact==null)exact=ExactClock(catalog,hits);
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
                        if(task==search&&!hebrew&&task.Status==TaskStatus.RanToCompletion&&(editions.Count>0||replies.Editions==null))
                            replies.Editions=editions.GroupBy(r=>r.id).Select(g=>g.First()).ToArray();
                        if(task==search&&exact!=null){
                            UseSheet(p,exact);return p.Report;
                        }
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
    // A preview is not evidence of a match. Retain the reason across project
    // saves, even when the in-memory preview is rebuilt from the draft.
    internal static void RequireVerification(Project p,bool found){
        if(!p.Pending)return;
        p.VocalReview=true;
        p.VerificationIssue=found?"Lyrics found, but the words or timing could not be verified against this recording.":
            "No matching lyrics yet. Retry the lookup or import a timed LRC.";
        p.Report=p.VerificationIssue;
    }
    // Only expand an abbreviated ending if the second source prints an
    // earlier section again and agrees with the sheet up to that boundary.
    internal static string[] Reprise(List<Line> lines,string peer){
        if(String.IsNullOrWhiteSpace(peer)||peer.Length>60000)return null;
        var first=lines.SelectMany(l=>Words(l.Text,0)).ToList();
        var rows=CleanSheet(peer).Select(VoiceRoom.SingerCredits.CleanLine).Where(x=>!String.IsNullOrWhiteSpace(x)).ToArray();
        var words=rows.SelectMany(l=>Words(l,0)).ToArray();
        if(first.Count<60||first.Count>1500||words.Length<first.Count+10||words.Length>first.Count*1.35)return null;
        int end=words.Length,best=0;string[] result=null;
        for(int i=rows.Length-1;i>=1;i--){
            end-=Words(rows[i],0).Count();
            int extra=words.Length-end;
            if(extra<12||end>first.Count*1.08)continue;
            if(end<first.Count*.90||extra>110)break;
            if(!lines.Any(l=>Key(l.Text)==Key(rows[i])))continue;
            var map=AnchorMap(first,words.Take(end).ToArray());
            int matches=map.Count(k=>k>=0);
            if(matches<.88*Math.Max(first.Count,end)||map[end-1]<first.Count-3)continue;
            var repeat=AnchorMap(first,words.Skip(end).ToArray());
            if(repeat.Count(k=>k>=0)<.90*extra)continue;
            int score=2*matches-end;
            if(score>best){best=score;result=rows.Skip(i).ToArray();}
        }
        return result;
    }
    // Use the vocal model's rough letter peaks as a local outline. Compare
    // sheets in order, allowing gaps for pauses, screams and backing vocals.
    // No recognized text is submitted to the search providers.
    internal static string OutlineChoice(IEnumerable<string> sheets,VocalAlignment.Peak[] peaks,CancellationToken ct){
        var options=sheets.Where(s=>!String.IsNullOrWhiteSpace(s)&&s.Length<=60000).Distinct().Take(6).ToArray();
        if(options.Length<2||peaks==null)return options.FirstOrDefault();
        var trace=peaks.Where(t=>t.Confidence>=.30&&t.Letter>='A'&&t.Letter<='Z').Take(4500).ToArray();
        if(trace.Length<55)return options.FirstOrDefault();
        double best=0;string choice=null;
        foreach(var sheet in options){
            var key=Regex.Replace(String.Join("",CleanSheet(sheet)).ToUpperInvariant(),"[^A-Z]","");
            if(key.Length<60||key.Length>5200)continue;
            var row=new int[key.Length+1];
            for(int i=0;i<trace.Length;i++){
                if(i%128==0)ct.ThrowIfCancellationRequested();
                int diagonal=0;
                for(int j=1;j<=key.Length;j++){
                    int above=row[j];
                    row[j]=trace[i].Letter==key[j-1]?diagonal+1:Math.Max(row[j-1],above);
                    diagonal=above;
                }
            }
            double fit=2.0*row[key.Length]/(key.Length+trace.Length);
            if(fit>best+.01){best=fit;choice=sheet;}
        }
        return choice??options.FirstOrDefault();
    }
    // Anchor both sides of a substitution. Never splice a different verse
    // into a release, or let copies of one catalog entry outvote an artist.
    internal static int CombineSheets(Project song,IEnumerable<string> peers){
        if(peers==null||song.Lines.Count==0||song.LyricSource=="Editor"||song.LyricSource=="Imported LRC")return 0;
        var selected=song.Lines.SelectMany(l=>Words(l.Text,0)).ToArray();
        int n=selected.Length;
        if(n<12||n>1800)return 0;
        bool draft=song.LyricSource=="Automatic transcription";
        bool official=(song.LyricSource??"").StartsWith("Artist / label");
        var votes=Enumerable.Range(0,n).Select(index=>new List<Word>()).ToArray();
        foreach(var peer in peers.Where(t=>!String.IsNullOrWhiteSpace(t)&&t.Length<=60000).Take(8)){
            var alt=Words(String.Join(" ",CleanSheet(peer)),0).ToList();
            if(alt.Count<n*.85||alt.Count>n*1.16)continue;
            var map=AnchorMap(alt,selected);
            if(map.Count(k=>k>=0)<(draft ? .64 : .88)*Math.Max(alt.Count,n))continue;
            for(int k=0;k<n;k++){
                if(map[k]>=0){votes[k].Add(alt[map[k]]);continue;}
                if(k<2||k+2>=n||map[k-1]<1||map[k+1]!=map[k-1]+2||
                    map[k-2]!=map[k-1]-1||map[k+2]!=map[k+1]+1)continue;
                votes[k].Add(alt[map[k-1]+1]);
            }
        }
        int i=0,changed=0;
        foreach(var line in song.Lines){
            var tokens=Regex.Split(line.Text.Trim(),@"\s+");
            bool edited=false;
            var uncertain=new HashSet<int>(line.UncertainWords??new int[0]);
            for(int j=0;j<tokens.Length;j++){
                if(!Words(tokens[j],0).Any())continue;
                int k=i++;
                if(line.Check=="Edited"||line.Check=="Restored"||line.Check=="Publisher")continue;
                var ranked=votes[k].GroupBy(w=>w.Key).OrderByDescending(g=>g.Count()).ToArray();
                if(ranked.Length==0){if(draft)uncertain.Add(j);continue;}
                var winner=ranked[0];
                bool agreed=winner.Count()>=2&&(ranked.Length==1||winner.Count()>ranked[1].Count());
                if(winner.Key==selected[k].Key&&agreed){uncertain.Remove(j);continue;}
                if(!official&&agreed&&winner.Key!=selected[k].Key&&
                    (draft||!votes[k].Any(w=>w.Key==selected[k].Key))){
                    var word=winner.First().Raw.Trim('.',',','?','!','"',':',';','(',')');
                    if(Regex.IsMatch(word,@"^[\p{L}\p{M}'’\-]{1,35}$")&&tokens.Sum(t=>t.Length)+tokens.Length-1-tokens[j].Length+word.Length<=180){
                        var core=Regex.Matches(tokens[j],@"[\p{L}\p{M}\p{N}'’\-]+");
                        if(core.Count!=1){uncertain.Add(j);continue;}
                        tokens[j]=tokens[j].Remove(core[0].Index,core[0].Length).Insert(core[0].Index,word);
                        uncertain.Remove(j);changed++;edited=true;continue;
                    }
                }
                if(draft||!official&&ranked.Any(g=>g.Key!=selected[k].Key))uncertain.Add(j);
            }
            if(edited)line.Text=String.Join(" ",tokens);
            line.UncertainWords=uncertain.Count==0&&!draft?null:uncertain.OrderBy(x=>x).ToArray();
        }
        if(changed>0)song.Report+=" Cross-checked "+changed+" word changes with multiple lyric sources.";
        return changed;
    }
    internal static bool KeepDraft(Project p){
        if(!p.Pending)return false;
        if(p.TimingPreview==null&&!OfferTranscript(p))return false;
        bool transcript=p.TranscriptPreview;
        p.VerificationIssue=null;
        AcceptTimingPreview(p);
        if(!transcript){
            p.LyricSource="Estimated online timing";p.VocalReview=true;p.Report="Estimated lyric timing. Review the result in Live lyrics.";
            return true;
        }
        p.VocalReview=true;p.LyricSource="Automatic transcription";
        p.Report="Unverified lyrics. Amber dots mark detected words in Live lyrics.";
        return true;
    }
    internal static bool PrepareAutomatic(Project p,bool review){
        if(review||!p.Pending)return false;
        if(p.VerificationIssue!=null){p.VocalReview=true;p.Report=p.VerificationIssue;return false;}
        if(p.TimingPreview==null&&!OfferTranscript(p))return false;
        if(p.TranscriptPreview){
            p.VocalReview=true;
            p.Report=p.VerificationIssue??"Lyrics unavailable. Retry the lookup or import a timed LRC.";
            return false;
        }
        Studio.Check(new Project{Duration=p.Duration,Lines=p.TimingPreview});
        p.Lines=p.TimingPreview;p.TimingPreview=null;p.Draft=null;
        p.VocalReview=false;p.LyricSource="Automatic studio timing";
        p.Report="Automatic lyrics with estimated timing.";
        p.TranscriptPreview=p.PartialTranscript=false;
        return true;
    }
    // A shorter edit can omit a repeated passage. Never stretch the whole clock
    // or cut by duration alone. Require the same ordered words on both sides.
    internal static Project ShortEdition(Project p,Record hit){
        if(hit==null||hit.instrumental||!hit.duration.HasValue||!SameCredit(p.Artist,hit.artistName)||
           !Same(BaseTitle(p.Title),BaseTitle(hit.trackName))||String.IsNullOrWhiteSpace(hit.syncedLyrics)||
           hit.syncedLyrics.Length>100000||p.Lines.Count<8)return null;
        double delta=hit.duration.Value-p.Duration;
        if(!(delta>2.1&&delta<=20))return null;
        var rows=Studio.ImportText(hit.syncedLyrics,hit.duration.Value);
        if(rows.Count<16||rows.Count>350)return null;
        var keys=rows.Select(l=>WordSequence(l.Text)).ToArray();
        Project winner=null;
        int attempts=0;
        for(int i=4;i<rows.Count-7;i++)for(int n=2;n<=8&&i+n+6<rows.Count;n++){
            int j=i+n;
            double skip=rows[j].A-rows[i].A;
            if(Math.Abs(skip-delta)>1.6||keys[i]!=keys[j]||keys[i+1]!=keys[j+1]||
               Words(rows[i].Text+" "+rows[i+1].Text,0).Count()<6)continue;
            if(++attempts>6)return null;
            // Retain the first rendition of the repeated pair.
            int cut=i+2;
            double shift=rows[j+2].A-rows[cut].A;
            if(Math.Abs(shift-delta)>1.6)continue;
            var lines=rows.Take(cut).Select(l=>new Line(l.A,l.B,l.Text)).ToList();
            lines.AddRange(rows.Skip(j+2).Select(l=>new Line(l.A-shift,Math.Min(p.Duration,l.B-shift),l.Text)));
            if(lines.Any(l=>l.A<0||l.B<=l.A||l.B>p.Duration))continue;
            foreach(var cue in lines)cue.Check="Synced";
            var candidate=ReadCandidate(p,new Project{Lines=lines},"LRCLIB",String.Join("\n",lines.Select(l=>l.Text)),false,true);
            if(candidate==null||!candidate.Clock||candidate.Rows.Length!=lines.Count||
               candidate.Matches<.60*candidate.Tokens.Length)continue;
            // Test the original timestamps against independent speech anchors,
            // including the local transition and the end of the recording.
            var close=new bool[lines.Count];
            for(int k=0;k<lines.Count;k++){
                for(int t=candidate.Starts[k];t<candidate.Starts[k+1];t++){
                    int a=candidate.OnRecording[t];
                    if(a<0)continue;
                    double time=candidate.Heard[a].Time;
                    if(time>=lines[k].A-.65&&time<=lines[k].B+.65){close[k]=true;break;}
                }
            }
            if(close.Take(cut).Count(v=>v)<cut*.68||close.Skip(cut).Count(v=>v)<(lines.Count-cut)*.68||
               close.Skip(cut-4).Take(4).Count(v=>v)<3||close.Skip(cut).Take(4).Count(v=>v)<3||
               close.Reverse().Take(5).Count(v=>v)<3)continue;
            if(winner!=null){
                if(WordSequence(String.Join(" ",winner.Lines.Select(l=>l.Text)))!=WordSequence(String.Join(" ",candidate.Rows)))return null;
                continue;
            }
            winner=new Project{Lines=candidate.Lines,Duration=p.Duration,LyricSource="LRCLIB #"+hit.id+" (short edit)",
                Report="Shorter recording verified against vocals before and after a missing repeat."};
        }
        return winner;
    }
    // Look for a different edition only after the normal match failed.
    // Never commit a filename guess until independent vocal timing agrees.
    internal static bool RecoverEdition(Project song,CancellationToken token,bool reverse,Record[] hits){
        var draft=song.Draft??song.Lines;
        if(hits==null||draft==null||draft.Count<8||draft.Any(l=>l==null||l.Check=="Edited"||l.Check=="Restored")||
           String.IsNullOrWhiteSpace(song.Title)||String.IsNullOrWhiteSpace(song.Artist))return false;
        var trial=CloneDraft(new Project{Artist=reverse?song.Title:song.Artist,Title=reverse?song.Artist:song.Title,
            Lines=draft,Duration=song.Duration,PitchGuide=song.PitchGuide,Hash=song.Hash});
        if(Profile(trial)!=null||IsHurricane(trial)||IsEverlastingAcoustic(trial))return false;
        Project winner=null;
        foreach(var hit in hits.Where(r=>r!=null&&!r.instrumental&&r.duration.HasValue&&
            SameCredit(trial.Artist,r.artistName)&&Same(BaseTitle(trial.Title),BaseTitle(r.trackName))&&
            !String.IsNullOrWhiteSpace(r.syncedLyrics)&&r.syncedLyrics.Length<=100000).Take(6)){
            token.ThrowIfCancellationRequested();
            Project match;
            try{
                if(reverse&&Math.Abs(trial.Duration-hit.duration.Value)<=2.1){
                    var cues=Studio.ImportText(hit.syncedLyrics,trial.Duration);
                    foreach(var cue in cues)cue.Check="Synced";
                    var candidate=ReadCandidate(trial,new Project{Lines=cues},"LRCLIB",
                        String.Join("\n",cues.Select(l=>l.Text)),false,true);
                    if(candidate==null||!candidate.Clock||candidate.Matches<.60*candidate.Tokens.Length)continue;
                    match=new Project{Duration=trial.Duration,Lines=candidate.Lines,LyricSource="LRCLIB #"+hit.id,
                        Report="Reversed title and artist confirmed against recorded vocals."};
                }else match=ShortEdition(trial,hit);
                if(match==null)continue;
                Studio.Check(match);
            }catch(Exception ex){if(ex is OutOfMemoryException||ex is OperationCanceledException)throw;continue;}
            if(winner==null)winner=match;
            else if(WordSequence(String.Join(" ",winner.Lines.Select(l=>l.Text)))!=
                    WordSequence(String.Join(" ",match.Lines.Select(l=>l.Text))))return false;
        }
        token.ThrowIfCancellationRequested();
        if(winner==null)return false;
        UseSheet(song,winner);
        if(reverse){song.Artist=trial.Artist;song.Title=trial.Title;}
        return true;
    }
    static bool AlternateLookup(Project p,LyricReplies replies,CancellationToken ct){
        if(replies.TimingMismatch||Profile(p)!=null||IsHurricane(p)||IsEverlastingAcoustic(p)||
           String.IsNullOrWhiteSpace(p.Title)||String.IsNullOrWhiteSpace(p.Artist)||
           p.Lines.Count<8||p.Lines.Any(l=>l.Check=="Edited"||l.Check=="Restored"))return false;
        if(RecoverEdition(p,ct,false,replies.Editions))return true;
        // Request the other credit order once, only after a completed catalog
        // lookup. Don't retry a failed or rate-limited provider here.
        if(replies.ReverseChecked||replies.Editions==null||Same(p.Title,p.Artist))return false;
        replies.ReverseChecked=true;
        var flipped=new Project{Artist=p.Title,Title=p.Artist};
        Record[] other;
        try{other=FetchLyrics(Queries(flipped).First(),ct);}
        catch(Exception){ct.ThrowIfCancellationRequested();return false;}
        return RecoverEdition(p,ct,true,other);
    }
    internal static void Resolve(Project p,CancellationToken ct,string video,Action<string> progress=null,EarlyLookup early=null){
        p.WordAgreement=null;p.OnlineSheets=null;p.VerificationIssue=null;
        var replies=new LyricReplies{Early=early};
        ResolveWithRetries(p,ct,video,progress,CheckOnce,replies);
        ct.ThrowIfCancellationRequested();
        bool extraFound=false;
        if(p.Pending&&!replies.TimingMismatch&&
           Profile(p)==null&&!IsHurricane(p)&&!IsEverlastingAcoustic(p)){
            // Retry with the editor's other sources. Never publish a vocal draft.
            if(!HebrewTitle(p)&&p.Draft!=null&&p.Draft.Count>=4&&!String.IsNullOrWhiteSpace(p.Artist)&&!String.IsNullOrWhiteSpace(p.Title)){
                using(var extra=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                    extra.CancelAfter(9500);
                    try{
                        var data=new VoiceRoom.SingerCredits.Evidence();
                        CheckSheets(p,extra.Token,data.Add);
                        extraFound=data.Bodies.Any();
                        var recovered=data.Recover(new Project{Title=p.Title,Artist=p.Artist,Hash=p.Hash,
                            Duration=p.Duration,PitchGuide=p.PitchGuide,Lines=p.Draft},extra.Token);
                        ct.ThrowIfCancellationRequested();
                        if(recovered!=null){
                            UseSheet(p,recovered);
                            return;
                        }
                    }catch(Exception){ct.ThrowIfCancellationRequested();}
                }
            }
            ct.ThrowIfCancellationRequested();
        }
        p.OnlineSheets=new[]{replies.Label??video,replies.CatalogText,replies.GeniusText,replies.PlainText,replies.Extra,replies.IsraelText}
            .Where(t=>!String.IsNullOrWhiteSpace(t)&&t.Length<=60000).ToArray();
        if(p.Pending){
            bool found=extraFound||replies.TimingMismatch||replies.PreviewClock!=null||replies.Catalog!=null||
                (p.TimingPreview!=null&&!p.TranscriptPreview)||new[]{replies.Extra,replies.GeniusText,replies.PlainText,
                replies.CatalogText,replies.Label,replies.IsraelText,video}.Any(t=>!String.IsNullOrWhiteSpace(t));
            RequireVerification(p,found);
            if(!replies.TimingMismatch&&!HebrewTitle(p)&&Profile(p)==null&&!IsHurricane(p)&&!IsEverlastingAcoustic(p))
                p.WordAgreement=p.OnlineSheets.FirstOrDefault();
        }else{
            p.VocalReview=false;
            CombineSheets(p,p.OnlineSheets);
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
            if(AlternateLookup(work,replies,ct)){
                UseSheet(p,work);p.Artist=work.Artist;p.Title=work.Title;return;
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
