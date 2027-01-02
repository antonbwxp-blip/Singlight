using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;

namespace Singlight {
 // Per-user cache shared across portable builds and automatic updates.
 // Triggered only after VocalAlignment has identified an eligible Hebrew song.
 internal static class HebrewTiming {
    const string Url="https://huggingface.co/XDcobra/wav2vec2-large-xlsr-53-hebrew-ONNX/resolve/9a38de310285ce9e4352178bb56bd0c6fc282c85/onnx/model_int8.onnx";
    const string Digest="00A7BFC25BD1EA164554CC7DC59FFC688AEF6A3CF5460E0CCC127461CDD180D7";
    const int Bytes=355005929;
    static readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
    static bool Valid(string path){
        try{
            return File.Exists(path)&&new FileInfo(path).Length==Bytes&&Studio.Hash(path)==Digest;
        }catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }
    internal static string Resolve(Studio job){
        var root=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Resolve(job,Path.Combine(root,"Singlight Studio","Models"),Download);
    }
    internal static string Resolve(Studio job,string folder,Action<Studio,string> fetch){
        job.Cancel.ThrowIfCancellationRequested();
        string bundled=Studio.Engine("words-he.onnx");
        if(Valid(bundled))return bundled;
        string cached=Path.Combine(folder,"words-he-"+Digest.Substring(0,12)+".onnx");
        gate.Wait(job.Cancel);
        try{
            if(Valid(cached))return cached;
            Directory.CreateDirectory(folder);
            var temp=cached+"."+Guid.NewGuid().ToString("N")+".part";
            try{
                fetch(job,temp);
                job.Cancel.ThrowIfCancellationRequested();
                if(!Valid(temp))throw new InvalidDataException("Hebrew timing model verification failed.");
                job.Cancel.ThrowIfCancellationRequested();
                // Commit only a verified file. Another instance may have finished first.
                try{
                    if(File.Exists(cached))File.Replace(temp,cached,null);
                    else File.Move(temp,cached);
                }catch(IOException){if(!Valid(cached))throw;}
                return cached;
            }finally{
                try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }finally{gate.Release();}
    }
    static void Download(Studio job,string path){
        job.Measured(78,"Downloading Hebrew word timing once   ·   355 MB",0,true);
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var req=(HttpWebRequest)WebRequest.Create(Url);
        req.UserAgent="Singlight-Studio";
        req.Timeout=20000;req.ReadWriteTimeout=30000;
        req.MaximumAutomaticRedirections=5;
        using(job.Cancel.Register(req.Abort))
        using(var response=(HttpWebResponse)req.GetResponse()){
            if(response.StatusCode!=HttpStatusCode.OK||response.ResponseUri.Scheme!="https"||
                response.ContentLength>=0&&response.ContentLength!=Bytes)throw new InvalidDataException();
            using(var input=response.GetResponseStream())
            using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                var buffer=new byte[131072];
                int count,total=0,percent=0;
                while((count=input.Read(buffer,0,buffer.Length))>0){
                    job.Cancel.ThrowIfCancellationRequested();
                    if(count>Bytes-total)throw new InvalidDataException();
                    output.Write(buffer,0,count);total+=count;
                    int next=(int)(100L*total/Bytes);
                    if(next!=percent){
                        percent=next;
                        job.Measured(78,"Downloading Hebrew word timing   ·   "+percent+"%",percent,true);
                    }
                }
                if(total!=Bytes)throw new EndOfStreamException();
            }
        }
    }
 }

 // Align the supplied spelling to letter peaks on the isolated vocal track.
 // A skipped letter costs nothing: an uncertain transcription must never
 // force a run of guessed timestamps over an existing good line.
 internal static class VocalAlignment {
    const string English="----|ETAONIHSRDLUMWCFGYPBVK'XJQZ";
    static string Alphabet(bool he){return he?"תטעךקצפכיח'זףגרהדשמאבץסןנםו|ל?-":English;}
    internal sealed class Peak {
        internal char Letter;
        internal double Time,Confidence;
    }
    static bool Protected(Project p,Line l){
        return p.LyricSource=="Editor"||l.Check=="Edited"||l.Check=="Restored"||l.Check=="Publisher"||
            (p.LyricSource=="Imported LRC"&&l.Marks!=null&&!l.EstimatedMarks);
    }
    static string Language(List<Line> lines,string lang){
        string text=String.Join(" ",lines.Select(l=>l.Text));
        int letters=text.Count(Char.IsLetter);
        if(letters<3)return null;
        if(text.Count(c=>c>='א'&&c<='ת')>.65*letters)return "he";
        if(text.Count(c=>c>='A'&&c<='Z'||c>='a'&&c<='z')<.85*letters)return null;
        if(lang=="en"||Regex.Matches(text,@"(?i)\b(the|and|you|is|my|your|to|that|i|this|with|it|me|for|we|in|of)\b").Count>=Math.Max(2,letters/85))return "en";
        return null;
    }
    internal static Peak[] Read(string file,bool he,double duration){
        string alphabet=Alphabet(he);
        int width=alphabet.Length,blank=he?30:0;
        var peaks=new List<Peak>();
        using(var reader=new BinaryReader(File.OpenRead(file))){
            long bytes=reader.BaseStream.Length;
            if(bytes%(width*4)!=0||Math.Abs(bytes/(width*4)*.02-duration)>.18)throw new InvalidDataException();
            int prev=-1;
            var frame=new float[width];
            for(int i=0;i<bytes/(width*4);i++){
                int best=0;
                for(int k=0;k<width;k++){
                    frame[k]=reader.ReadSingle();
                    if(float.IsNaN(frame[k])||float.IsInfinity(frame[k]))throw new InvalidDataException();
                    if(frame[k]>frame[best])best=k;
                }
                if(best!=blank&&best!=prev&&alphabet[best]!='-'&&alphabet[best]!='?'){
                    double sum=0;
                    for(int k=0;k<width;k++)sum+=Math.Exp(frame[k]-frame[best]);
                    peaks.Add(new Peak{Letter=alphabet[best],Time=i*.02+.0125,Confidence=1/sum});
                }
                prev=best;
            }
        }
        return peaks.ToArray();
    }
    internal static Peak[] Analyze(Studio job,string lang,List<Line> reference=null){
        var song=job.Song;
        var rows=reference??song.Lines;
        string code=Language(rows,lang);
        if(code==null||song.Duration>1200||rows.All(l=>Protected(song,l)))return null;
        bool he=code=="he";
        try{
            string args="--words";
            if(he){
                string model=HebrewTiming.Resolve(job);
                if(model==null)return null;
                args="--words-he "+Studio.Q(model);
            }else{
                string model=Studio.Engine("words.onnx");
                if(!File.Exists(model)||Studio.Hash(model)!="CD5040C147381580ED73258143DD8E0C28E800A09E74EE42EE2B3E8CB4D760A3")return null;
            }
            int stage=reference==null?78:58;
            job.Measured(stage,"Matching words to vocals",0);
            job.Run("Separate.exe",args,s=>{
                int frame;if(int.TryParse(s,out frame)){
                    int percent=Math.Min(100,(int)(frame*2/song.Duration));
                    job.Measured(stage,"Matching words to vocals   ·   "+percent+"%",percent);
                }
            });
            return Read(job.W("words.f32"),he,song.Duration);
        }catch(Exception e){
            job.Cancel.ThrowIfCancellationRequested();
            if(e is OutOfMemoryException)throw;
            if(he)job.Report(78,"Hebrew word timing unavailable. Using acoustic timing.");
            return null; // Older ONNX providers can still use the acoustic pass.
        }
    }
    // Monotone sequence alignment. Match each acoustic peak at most once,
    // favor adjacent matching letters, and discourage jumps to a repeated hook.
    static int[] Match(string text,double[] guess,Peak[] p,bool estimated){
        int n=text.Length,m=p.Length;
        int[] hits=Enumerable.Repeat(-1,n).ToArray();
        if(n==0||m==0||n>240||m>1200)return hits;
        var cost=new double[n+1,m+1];
        var step=new byte[n+1,m+1];
        double radius=estimated?1.45:.72;
        for(int i=1;i<=n;i++)for(int j=1;j<=m;j++){
            double best=cost[i-1,j];byte op=1;
            if(cost[i,j-1]>best){best=cost[i,j-1];op=2;}
            double d=Math.Abs(guess[i-1]-p[j-1].Time);
            if(text[i-1]==p[j-1].Letter&&d<radius){
                double weight=text[i-1]=='|'?.46:1;
                double score=cost[i-1,j-1]+weight*(.64+.55*p[j-1].Confidence-.77*d/radius+(step[i-1,j-1]==3?.25:0));
                if(score>best){best=score;op=3;}
            }
            cost[i,j]=best;step[i,j]=op;
        }
        while(n>0&&m>0){
            byte op=step[n,m];
            if(op==3)hits[--n]=--m;
            else if(op==1)n--;else m--;
        }
        return hits;
    }
    static int[] WordHits(string[] keys,double[] times,Peak[] p,bool estimated){
        var guess=new List<double>();
        for(int j=0;j<keys.Length;j++){
            if(j>0)guess.Add(times[j]);
            // The old interval can include a long decay or rest. Keep the
            // predicted attack close to the onset even for a long interval.
            double span=Math.Min(times[j+1]-times[j],.21*keys[j].Length);
            for(int k=0;k<keys[j].Length;k++)guess.Add(times[j]+span*(k+.5)/keys[j].Length);
        }
        return Match(String.Join("|",keys),guess.ToArray(),p,estimated);
    }
    internal static int Align(string[] tokens,double[] times,Peak[] p,bool estimated,bool automatic=false){
        var keys=tokens.Select(s=>VoiceRoom.SingerCredits.Key(s).ToUpperInvariant()).ToArray();
        string text=String.Join("|",keys);
        var hits=WordHits(keys,times,p,estimated);
        int total=keys.Sum(k=>k.Length),good=0;
        for(int i=0;i<hits.Length;i++)if(hits[i]>=0&&text[i]!='|')good++;
        if(good<Math.Max(3,total*.42))return 0;
        var old=(double[])times.Clone();
        int offset=0,used=0;
        for(int j=0;j<keys.Length;j++){
            if(j>0)offset+=keys[j-1].Length+1;
            int count=keys[j].Length;
            if(count==0)continue;
            int first=hits[offset],sep=offset>0?hits[offset-1]:-1;
            int matched=0;
            for(int k=0;k<count;k++)if(hits[offset+k]>=0)matched++;
            if(first<0||matched<count*.45||count==1&&sep<0||matched==1&&sep<0)continue;
            // A decoded initial letter follows the consonant onset. For
            // automatic lyrics leave a short lead, bounded by the separator.
            double at=p[first].Time-(automatic?.045:.095);
            if(sep>=0&&p[first].Time-p[sep].Time<.25)
                at=Math.Max(at,p[sep].Time+(automatic?.015:-.025));
            if(j==0)continue; // Preserve the line entrance.
            double delta=at-old[j];
            if(Math.Abs(delta)>(estimated?.96:.46)||Math.Abs(delta)<.034)continue;
            if(sep<0&&matched<3&&Math.Abs(delta)>.17)continue;
            double candidate=old[j]+delta*(estimated?.95:sep>=0?.86:.70);
            if(candidate<times[j-1]+.065||candidate>old[j+1]-.065)continue;
            times[j]=candidate;used++;
        }
        return used;
    }
    // A sustained quiet tail is a rest. Leave room for fricatives and
    // decays, and avoid trimming short words or low-level held notes.
    internal static double Release(double[] e,double start,double stop){
        int lo=Math.Max(0,(int)Math.Ceiling(start*50)),hi=Math.Min(e.Length,(int)Math.Floor(stop*50));
        if(hi-lo<14||hi-lo>1500||stop>e.Length*.02+.05)return stop;
        double high=0;
        for(int i=lo+1;i<hi-1;i++)high=Math.Max(high,Math.Min(e[i-1],Math.Min(e[i],e[i+1])));
        if(high<.012)return stop;
        double quiet=Math.Max(.0015,Math.Min(.022,high*.105));
        int tail=hi;
        // A pickup from the next line can leak into the last 240 ms.
        // Only exclude it when a sustained rest precedes it.
        if(hi-lo>=50){
            int gap=hi-12;
            while(gap>lo+4&&e[gap-1]<quiet)gap--;
            if(hi-12-gap>=30)tail=hi-12;
        }
        while(tail>lo+2&&Math.Min(e[tail-1],e[tail-2])<quiet)tail--;
        if(hi-tail<10||tail-lo<4)return stop;
        int soft=0;
        for(int k=tail;k<hi;k++)if(e[k]>quiet*.6)soft++;
        if(soft>(hi-tail)*.42)return stop;
        return Math.Min(stop,tail*.02+.075);
    }
    // A perfectly even grid on a disputed line is a placeholder. Measure the
    // whole phrase first so a rest cannot become the last word's time slot.
    internal static bool Grid(double[] times){
        int n=times.Length-1;
        if(n<3)return false;
        double step=(times[n]-times[0])/n;
        for(int i=1;i<n;i++)if(Math.Abs(times[i]-times[0]-step*i)>.002)return false;
        return true;
    }
    internal static double[] Recover(double[] e,Peak[] peaks,string[] text,double[] old){
        int n=text.Length;
        double stop=Release(e,old[0],old[n]);
        if(stop-old[0]<Math.Max(.5,n*.12))return null;
        var t=VocalClock.Estimate(e,old[0],stop,text);
        if(t==null){
            if(stop>=old[n]-.12)return null;
            t=Enumerable.Range(0,n+1).Select(j=>old[0]+(stop-old[0])*j/n).ToArray();
        }
        t[n]=stop;
        if(peaks==null)return t;
        var local=peaks.Where(p=>p.Time>=t[0]-.18&&p.Time<stop).ToArray();
        var anchors=new SortedDictionary<int,double>{{0,t[0]},{n,t[n]}};
        // Use consonants after recognized word breaks even if the model
        // misheard the rest of the word. Require several independent hits.
        int last=-1;
        for(int j=1;j<n;j++){
            string key=VoiceRoom.SingerCredits.Key(text[j]).ToUpperInvariant();
            if(key.Length<2)continue;
            int best=-1;double dist=Math.Min(.92,(stop-t[0])/n);
            for(int k=Math.Max(1,last+1);k<local.Length;k++){
                if(local[k].Letter!=key[0]||local[k-1].Letter!='|'||local[k].Confidence<.30)continue;
                double d=Math.Abs(local[k].Time-.08-t[j]);
                if(d<dist){dist=d;best=k;}
            }
            if(best<0)continue;
            double at=Math.Max(local[best].Time-.085,local[best-1].Time-.06);
            var prior=anchors.ElementAt(anchors.Count-2);
            if(at-prior.Value<.065*(j-prior.Key)||t[n]-at<.065*(n-j))continue;
            anchors.Add(j,at);last=best;
        }
        if(anchors.Count-2<Math.Max(2,(n-1)*.55))return t;
        var result=(double[])t.Clone();
        int left=0;
        foreach(int right in anchors.Keys.Skip(1)){
            for(int i=left+1;i<=right;i++){
                result[i]=anchors[left]+(anchors[right]-anchors[left])*(t[i]-t[left])/(t[right]-t[left]);
                if(result[i]-result[i-1]<.055)return t;
            }
            left=right;
        }
        return result;
    }
    internal static int Refine(double[] e,Peak[] peaks,string[] tokens,double[] times,bool estimated,out double[] ends,bool automatic=false){
        int changes=0;
        if(peaks!=null){
            var local=peaks.Where(x=>x.Time>=times[0]-.05&&x.Time<times[times.Length-1]+.04).ToArray();
            changes=Align(tokens,times,local,estimated,automatic);
        }
        ends=new double[tokens.Length];
        for(int i=0;i<ends.Length;i++){
            ends[i]=Release(e,times[i],times[i+1]);
            if(ends[i]<times[i+1])changes++;
        }
        return changes;
    }
    // Learn the short-word pace from the faster quarter of measured gaps.
    // A long held syllable can put the next short word on the wrong vowel.
    static double ShortPace(Project song){
        var gaps=new List<double>();
        foreach(var l in song.Lines){
            if(Protected(song,l)||l.EstimatedMarks||l.Marks==null)continue;
            var words=Regex.Split(l.Text.Trim(),@"\s+");
            if(!Timing.Valid(l,words.Length))continue;
            for(int i=1;i+1<words.Length;i++){
                if(!ShortWord(words[i]))continue;
                double gap=(l.Marks[i+1]-l.Marks[i])*(l.B-l.A);
                if(gap>=.08)gaps.Add(gap);
            }
        }
        if(gaps.Count<12)return 0;
        gaps.Sort();
        double pace=gaps[gaps.Count/4];
        return pace<=.24?Math.Max(.11,pace):0;
    }
    static bool ShortWord(string word){
        var key=VoiceRoom.SingerCredits.Key(word);
        return key.Length>=1&&key.Length<=3&&key.All(c=>c>='a'&&c<='z');
    }
    internal static int RefineAttacks(double[] e,string[] words,double[] times,double pace){
        int changed=0;
        for(int j=0;j<words.Length;j++){
            double start=times[j],span=times[j+1]-start;
            if(span<.16)continue;
            int lo=Math.Max(0,(int)Math.Round(start*50));
            int hi=Math.Min(e.Length-4,(int)Math.Floor((start+Math.Min(.50,span-.08))*50));
            if(hi<=lo+2)continue;
            // An estimate in a rest can advance to the first sustained
            // attack. Stop searching as soon as the old cue has voice.
            double at=start;
            for(int i=lo;i<=hi;i++){
                if(i>=lo+3&&VocalClock.Boundary(e,i,false)&&e[i+1]>.005&&e[i+2]>.005){
                    at=i*.02;break;
                }
                if(e[i]>.005&&e[i+1]>.005)break;
            }
            if(at==start&&pace>0&&j>0&&j+1<words.Length&&ShortWord(words[j])&&span<=.72){
                // Search near the next measured peak for a dip followed by
                // a sustained rise. No evidence means no change.
                double target=times[j+1]-pace;
                double best=.28;
                for(int i=lo+2;i<=hi;i++){
                    double d=Math.Abs(i*.02-target);
                    if(d>pace*.85)continue;
                    double before=(e[i-1]+e[i-2])*.5;
                    double after=(e[i]+e[i+1]+e[i+2]) / 3;
                    if(after<.009||e[i+1]<after*.5||e[i+2]<after*.5||e[i-1]>=e[i])continue;
                    double score=1-before/after-.32*d/pace;
                    if(score>best){at=i*.02;best=score;}
                }
            }
            if(at>start&&at<=times[j+1]-.075){times[j]=at;changed++;}
        }
        return changed;
    }
    internal static int Apply(Project song,double[] levels,Peak[] peaks,CancellationToken cancel){
        int changed=0;
        bool automatic=song.LyricSource=="Automatic transcription";
        double pace=automatic&&peaks==null?ShortPace(song):0;
        double previousEnd=0;
        foreach(var l in song.Lines){
            cancel.ThrowIfCancellationRequested();
            double floor=previousEnd;previousEnd=l.B;
            if(Protected(song,l)||l.B<=l.A||String.IsNullOrWhiteSpace(l.Text))continue;
            string[] words=Regex.Split(VoiceRoom.SingerCredits.CleanLine(l.Text),@"\s+");
            if(words.Length>100)continue;
            bool timed=Timing.Valid(l,words.Length);
            bool estimated=!timed||l.EstimatedMarks;
            double[] times=timed?l.Marks.Select(v=>l.A+v*(l.B-l.A)).Concat(new[]{l.B}).ToArray():
                words.Length==1?new[]{l.A,l.B}:VocalClock.Estimate(levels,l.A,l.B,words);
            if(times==null)continue;
            bool rebuilt=false;
            if(timed&&l.Check=="Review"&&Grid(times)){
                // A short pickup can precede the catalog timestamp. Only
                // restore it when the initial letter and a clean attack agree.
                if(peaks!=null&&l.A-floor>.25){
                    string key=VoiceRoom.SingerCredits.Key(words[0]).ToUpperInvariant();
                    var hit=peaks.FirstOrDefault(x=>x.Time>=l.A-.14&&x.Time<l.A&&key.Length>0&&x.Letter==key[0]&&x.Confidence>.5);
                    if(hit!=null){
                        int at=(int)Math.Round(hit.Time*50);
                        for(int k=Math.Max(4,at-5);k<=at&&k+1<levels.Length;k++)
                            if(levels[k]>.025&&levels[k+1]>.025&&levels[k-1]<.015&&levels[k-2]<.015){
                                times[0]=k*.02;break;
                            }
                    }
                }
                var recovered=Recover(levels,peaks,words,times);
                if(recovered!=null){times=recovered;l.A=times[0];rebuilt=estimated=true;}
                else times[0]=l.A;
            }
            int attacks=automatic&&timed&&!estimated?RefineAttacks(levels,words,times,pace):0;
            if(attacks>0)l.A=times[0];
            double[] ends;
            if(Refine(levels,rebuilt||Lyrics.NonLexical(l.Text)?null:peaks,words,times,estimated,out ends,automatic)==0&&timed&&!rebuilt&&attacks==0)continue;
            l.B=previousEnd=ends.Last();
            l.Marks=times.Take(words.Length).Select(v=>(v-l.A)/(l.B-l.A)).ToArray();
            l.Releases=ends.Where((v,i)=>i+1<ends.Length&&v<times[i+1]).Any()?ends.Select(v=>(v-l.A)/(l.B-l.A)).ToArray():null;
            l.EstimatedMarks=estimated;changed++;
        }
        return changed;
    }
    // The explicit calibration command uses the same model on the currently
    // loaded stems. Only the caller's detached copy can receive edits.
    internal static Peak[] ForTrack(Project song,VoiceRoom.PartAudio audio,CancellationToken cancel,Action<string> progress,double[] levels,Dictionary<double,Line> phrases){
        if(Language(song.Lines,"auto")==null||song.Duration>1200||song.Lines.All(l=>Protected(song,l)))return null;
        var job=new Studio{Song=song,Cancel=cancel};
        if(progress!=null)job.Report=(i,s)=>progress(s);
        try{
            job.Work=Studio.Temp();
            using(var writer=new BinaryWriter(File.Create(job.W("speech.raw")))){
                int length=Math.Min(audio.Lead.Length,audio.Backing.Length);
                for(int i=0;i+5<length;i+=6){
                    if(i%96000==0)cancel.ThrowIfCancellationRequested();
                    double sum=0;
                    for(int j=i;j<i+6;j++)sum+=audio.Lead[j]+audio.Backing[j];
                    writer.Write((short)Math.Max(-32768,Math.Min(32767,sum*(32767.0/6))));
                }
            }
            var peaks=Analyze(job,"auto");
            if(peaks!=null)TimePhrases(song,"auto",job.W("words.f32"),levels,cancel,phrases);
            return peaks;
        }catch(IOException){cancel.ThrowIfCancellationRequested();return null;}
        catch(UnauthorizedAccessException){cancel.ThrowIfCancellationRequested();return null;}
        finally{Studio.Cleanup(job.Work);}
    }
    sealed class RepeatCue {
        internal Line Line,Prior;
        internal double[] At;
        internal double End;
    }
    // A printed line with no word anchors can drift into the next rest.
    // Use only the clock of a repeated vocal. Keep the published wording.
    internal static int ClockRepeats(Project song,List<Line> heard){
        if(heard==null||heard.Count<4||song.LyricSource==null||
           !song.LyricSource.EndsWith(" + recorded vocals",StringComparison.Ordinal))return 0;
        var groups=new Dictionary<string,List<RepeatCue>>();
        int h=1;
        for(int i=1;i<song.Lines.Count;i++){
            var l=song.Lines[i];var prior=song.Lines[i-1];
            if(l.Check!="Review"||prior.Check!="Aligned"||prior.Releases!=null||l.Releases!=null)continue;
            var printed=Regex.Split(l.Text.Trim(),@"\s+");
            int n=printed.Length;
            if(n<4||!Timing.Valid(l,n)||!Timing.Valid(prior,Regex.Split(prior.Text.Trim(),@"\s+").Length))continue;
            // Only an interpolated grid, never individual word anchors.
            if(l.Marks.Where((v,j)=>Math.Abs(v-j*l.Marks[1])*(l.B-l.A)>.003).Any())continue;
            while(h<heard.Count&&heard[h-1].A<prior.A-.08)h++;
            if(h==heard.Count)break;
            var anchor=heard[h-1];var phrase=heard[h];
            if(Math.Abs(anchor.A-prior.A)>.08||Math.Abs(anchor.B-phrase.A)>.4||
               phrase.A>l.A-.25||l.A-phrase.A>7||phrase.A<=prior.A+prior.Marks.Last()*(prior.B-prior.A)+.06)continue;
            var words=Regex.Split(phrase.Text.Trim(),@"\s+");
            if(words.Length<4||!Timing.Valid(phrase,words.Length)||phrase.EstimatedMarks||
               VoiceRoom.SingerCredits.Key(anchor.Text.Split(' ').Last())!=VoiceRoom.SingerCredits.Key(prior.Text.Split(' ').Last()))continue;
            var at=phrase.Marks.Select(v=>phrase.A+v*(phrase.B-phrase.A)).ToList();
            string key=String.Join(" ",words.Select(VoiceRoom.SingerCredits.Key));
            double end=phrase.B;
            // The recognizer sometimes splits off a held final word.
            if(h+1<heard.Count&&Math.Abs(heard[h+1].A-end)<.09&&
               VoiceRoom.SingerCredits.Key(heard[h+1].Text)==VoiceRoom.SingerCredits.Key(printed.Last())){
                at.Add(heard[h+1].A);end=heard[h+1].B;key+=" "+VoiceRoom.SingerCredits.Key(printed.Last());
            }
            if(Math.Abs(at.Count-n)>1||end>l.B+.005||end-phrase.A<.6||end>song.Duration)continue;
            key=VoiceRoom.SingerCredits.Key(l.Text)+"|"+key;
            List<RepeatCue> group;
            if(!groups.TryGetValue(key,out group))groups[key]=group=new List<RepeatCue>();
            group.Add(new RepeatCue{Line=l,Prior=prior,At=at.ToArray(),End=end});
        }
        int count=0;
        foreach(var group in groups.Values)foreach(var cue in group){
            if(!group.Any(other=>Math.Abs(other.At[0]-cue.At[0])>6&&other.At.Length==cue.At.Length&&
                cue.At.Select((v,j)=>Math.Abs((v-cue.At[0])-(other.At[j]-other.At[0]))).Max()<.32))continue;
            var prior=cue.Prior;var l=cue.Line;
            double a=cue.At[0];
            if(prior.B>a){
                prior.Marks=prior.Marks.Select(v=>v*(prior.B-prior.A)/(a-prior.A)).ToArray();
                prior.B=a;
            }
            // Preserve both ends when the two readings differ by one word.
            for(int j=0;j<l.Marks.Length;j++){
                double u=j*(cue.At.Length-1.0)/(l.Marks.Length-1);
                int k=Math.Min((int)u,cue.At.Length-2);
                double t=cue.At[k]+(u-k)*(cue.At[k+1]-cue.At[k]);
                l.Marks[j]=(t-a)/(cue.End-a);
            }
            l.A=a;l.B=cue.End;l.EstimatedMarks=true;count++;
        }
        return count;
    }
    // Consecutive copies of a hook can collapse into one decoding window.
    // Only move them if the independent letter model hears every copy in
    // order, with the same word boundaries and consistent spacing.
    internal static int ClockLoops(Project song,Peak[] peaks){
        if(peaks==null||peaks.Length==0||song.LyricSource==null||
           !(song.LyricSource=="Automatic transcription"||song.LyricSource.EndsWith(" + recorded vocals",StringComparison.Ordinal)))return 0;
        var heard=new List<string>();var times=new List<double>();
        bool first=true;
        foreach(var p in peaks){
            if(p.Letter=='|'){first=true;continue;}
            if(p.Letter<'A'||p.Letter>'Z')continue;
            if(first){heard.Add("");times.Add(p.Time-.045);first=false;}
            if(heard.Last().Length<36)heard[heard.Count-1]+=Char.ToLowerInvariant(p.Letter);
        }
        if(times.Count<9)return 0;
        int changed=0;
        for(int i=0;i<song.Lines.Count;i++){
            var line=song.Lines[i];
            if(Protected(song,line)||line.Releases!=null)continue;
            var tokens=Regex.Split(line.Text.Trim(),@"\s+").Select(VoiceRoom.SingerCredits.Key).ToArray();
            if(!Timing.Valid(line,tokens.Length)||tokens.Length>48)continue;
            int n=3;
            while(n<=Math.Min(12,tokens.Length)&&(tokens.Length%n!=0||tokens.Where((w,j)=>w!=tokens[j%n]).Any()))n++;
            if(n>Math.Min(12,tokens.Length)||tokens.Take(n).Distinct().Count()<3)continue;
            int stop=i+1;
            while(stop<song.Lines.Count){
                var l=song.Lines[stop];
                var keys=Regex.Split(l.Text.Trim(),@"\s+").Select(VoiceRoom.SingerCredits.Key).ToArray();
                if(Protected(song,l)||l.Releases!=null||keys.Length%n!=0||!Timing.Valid(l,keys.Length)||
                   keys.Where((w,j)=>w!=tokens[j%n]).Any())break;
                stop++;
            }
            var lines=song.Lines.GetRange(i,stop-i);
            int count=lines.Sum(l=>l.Marks.Length)/n;
            if(count<3||count>20)continue;
            var old=lines.SelectMany(l=>l.Marks.Select(v=>l.A+v*(l.B-l.A))).ToArray();
            var gaps=Enumerable.Range(1,count-1).Select(j=>old[j*n]-old[(j-1)*n]).ToArray();
            if(gaps.Min()>.60*gaps.Max()+.001)continue;
            double end=lines.Last().B;
            var matches=new List<int>();
            int begin=times.BinarySearch(line.A-4);
            for(int k=begin<0?~begin:begin;k+n<=times.Count&&times[k+n-1]<end;k++){
                int exact=0,ok=0;
                for(int j=0;j<n;j++){
                    if(heard[k+j]==tokens[j]){exact++;ok++;}
                    else if(Lyrics.NearbyWord(heard[k+j],tokens[j]))ok++;
                }
                if(ok==n&&exact>=n*.6){matches.Add(k);k+=n-1;}
            }
            if(matches.Count!=count)continue;
            var at=matches.SelectMany(k=>times.GetRange(k,n)).ToArray();
            var beats=Enumerable.Range(1,count-1).Select(j=>at[j*n]-at[(j-1)*n]).ToArray();
            if(beats.Min()<.85*beats.Max()||beats.Min()<.7||at[0]<0||at.Last()>end-.08||
               at.Where((t,j)=>j>0&&t-at[j-1]<.065).Any())continue;
            if(i>0&&song.Lines[i-1].B>at[0]){
                var prior=song.Lines[i-1];
                if(Protected(song,prior)||prior.Releases!=null||prior.Marks==null||
                   !Timing.Valid(prior,prior.Marks.Length)||at[0]-prior.A<(prior.B-prior.A)*.68)continue;
                // Keep the early anchors, compress only the overlapping tail.
                double cut=(at[0]-prior.A)/(prior.B-prior.A);
                double pivot=prior.Marks.Last(v=>v<cut-.22);
                double[] revised=prior.Marks.Select(v=>(v<=pivot?v:pivot+(v-pivot)*(cut-pivot)/(1-pivot))/cut).ToArray();
                if(revised.Where((v,j)=>j>0&&(v-revised[j-1])*(at[0]-prior.A)<.04).Any())continue;
                prior.Marks=revised;prior.B=at[0];
            }
            int offset=0;
            foreach(var l in lines){
                int next=offset+l.Marks.Length;
                l.A=at[offset];l.B=next==at.Length?end:at[next];
                l.Marks=at.Skip(offset).Take(next-offset).Select(t=>(t-l.A)/(l.B-l.A)).ToArray();
                offset=next;changed++;
            }
            i=stop-1;
        }
        return changed;
    }
    static bool CompressedTail(Line line){
        int n=line.Marks==null?0:line.Marks.Length;
        double span=line.B-line.A;
        return n>=3&&(1-line.Marks[n-2])*span<.21&&(1-line.Marks[n-3])*span<.37;
    }
    // Use distinct neighboring lines as anchors. A repeated hook alone
    // cannot identify which occurrence we are hearing.
    static double? StanzaShift(List<Line> lines,string[][] words,string[] keys,int i,int j){
        var offsets=new List<double>();
        var context=new HashSet<string>();
        for(int dir=-1;dir<=1;dir+=2)for(int k=1;k<=Math.Min(3,Math.Abs(i-j)-1);k++){
            int u=i+dir*k,v=j+dir*k;
            if(Math.Min(u,v)<0||Math.Max(u,v)>=lines.Count||keys[u]!=keys[v])break;
            if(keys[u]==keys[i]||words[u].Length<3||lines[u].EstimatedMarks||lines[v].EstimatedMarks||
               CompressedTail(lines[u])||CompressedTail(lines[v])||!context.Add(keys[u]))continue;
            offsets.Add(lines[u].A-lines[v].A);
        }
        if(offsets.Count<2)return null;
        if(offsets.Count==3&&offsets.Max()-offsets.Min()>.40){
            offsets.Sort();
            if(offsets[1]-offsets[0]<.20)offsets.RemoveAt(2);
            else if(offsets[2]-offsets[1]<.20)offsets.RemoveAt(0);
        }
        if(offsets.Max()-offsets.Min()>.40)return null;
        return offsets.Average();
    }
    // A catalog can place a disputed line in the intro or squeeze its last
    // words into a few frames. Require a matching stanza, two independent
    // clocks and local speech evidence before borrowing another take's pace.
    internal static int RepairStanzas(Project song,Peak[] peaks,double[] levels,CancellationToken cancel){
        if(levels==null||peaks==null||peaks.Length==0||song.LyricSource==null||
           !song.LyricSource.EndsWith(" + recorded vocals",StringComparison.Ordinal))return 0;
        var lines=song.Lines;
        var words=lines.Select(l=>Regex.Split((l.Text??"").Trim(),@"\s+")).ToArray();
        var keys=words.Select(row=>String.Join(" ",row.Select(VoiceRoom.SingerCredits.Key))).ToArray();
        var repeats=Enumerable.Range(0,lines.Count).ToLookup(i=>keys[i]);
        int changed=0;
        for(int i=0;i<lines.Count;i++){
            cancel.ThrowIfCancellationRequested();
            var line=lines[i];int n=words[i].Length;
            if((line.Check!="Review"&&line.Check!="Aligned")||Protected(song,line)||line.Releases!=null||n<4||n>40||
                !Timing.Valid(line,n)||line.B<=line.A||repeats[keys[i]].Count()>16)continue;
            double length=line.B-line.A;
            bool squeezed=CompressedTail(line);
            if(!squeezed&&(!line.EstimatedMarks||line.Check!="Review"))continue;
            var previous=i==0?null:lines[i-1];
            double limit=i+1<lines.Count?lines[i+1].A:song.Duration;
            foreach(int j in repeats[keys[i]]){
                var guide=lines[j];double span=guide.B-guide.A;
                if(Math.Abs(i-j)<3||guide.Check!="Aligned"||guide.EstimatedMarks||guide.Releases!=null||
                   !Timing.Valid(guide,n)||CompressedTail(guide)||span<.15*n||span>12)continue;
                var shift=StanzaShift(lines,words,keys,i,j);
                if(!shift.HasValue)continue;
                double start=guide.A+shift.Value;
                if(start<0||start>limit-.15*n)continue;
                bool move=Math.Abs(line.A-start)>1.5;
                if(!move&&(!squeezed||Math.Abs(line.A-start)>.5||span<length+.5))continue;
                if(move&&(!line.EstimatedMarks||line.Check!="Review"))continue;
                if(!move)start=line.A;
                var local=peaks.Where(p=>p.Time>=start-.32&&p.Time<Math.Min(start+span,limit)&&p.Confidence>=.32).ToArray();
                int heard=local.Count(p=>Char.IsLetter(p.Letter));
                if(heard<6||local.Count(p=>p.Letter=='|')<2)continue;
                if(move){
                    var first=peaks.First(p=>p.Time>=start-.32&&p.Confidence>=.20&&Char.IsLetter(p.Letter));
                    if(Math.Abs(first.Time-start)>.35)continue;
                    start=Math.Max(0,first.Time-.07);
                    if(peaks.Count(p=>p.Time>=line.A&&p.Time<line.B&&Char.IsLetter(p.Letter)&&p.Confidence>=.32)>=heard*.55)continue;
                }else if(local.Count(p=>p.Time>line.B&&Char.IsLetter(p.Letter))<3)continue;
                double end=Math.Min(limit,start+span);
                if(end-start<span*.82)continue;
                var times=guide.Marks.Select(v=>start+v*span).Concat(new[]{end}).ToArray();
                if(times[n-1]>end-.09)continue;
                var tokens=words[i].Select(w=>VoiceRoom.SingerCredits.Key(w).ToUpperInvariant()).ToArray();
                string text=String.Join("|",tokens);
                var hits=WordHits(tokens,times,local,false);
                int letters=0,boundaries=0;
                for(int b=0;b<hits.Length;b++)if(hits[b]>=0){
                    if(text[b]=='|')boundaries++;
                    else letters++;
                }
                // Distorted vocals may retain the rhythm and word breaks but few clear consonants.
                if(letters<Math.Max(5,(text.Length-n+1)*.28)&&!(move&&n>=6&&boundaries>=.70*(n-1)&&letters>=4))continue;
                if(!move&&!hits.Any(h=>h>=0&&local[h].Time>line.B&&Char.IsLetter(local[h].Letter)))continue;
                Align(words[i],times,local,false);
                if(previous!=null&&previous.B>start){
                    // Only shorten a trailing rest. Preserve every absolute onset.
                    if(Protected(song,previous)||previous.Releases!=null||!Timing.Valid(previous,words[i-1].Length))continue;
                    double last=previous.A+previous.Marks.Last()*(previous.B-previous.A);
                    if(last>start-.15)continue;
                    double cut=Release(levels,last,start);
                    previous.Marks=previous.Marks.Select(t=>t*(previous.B-previous.A)/(cut-previous.A)).ToArray();
                    previous.B=cut;
                }
                if(song.ParagraphTimes!=null)for(int b=0;b<song.ParagraphTimes.Length;b++)
                    if(Math.Abs(song.ParagraphTimes[b]-line.A)<.00001)song.ParagraphTimes[b]=Math.Round(start,5);
                line.A=start;line.B=end;
                line.Marks=times.Take(n).Select(t=>(t-start)/(end-start)).ToArray();
                line.EstimatedMarks=true;
                changed++;break;
            }
        }
        return changed;
    }
    // A line timestamp tells us very little about the distribution of syllables.
    // Match the supplied spelling against ALL model frames. Blank frames can
    // absorb sustained vowels without stretching the rest of the phrase.
    // For untimed publisher text, constrain the path to the supplied letters.
    // With no independent line clock, only use a path supported throughout.
    // Compare the same words aligned without the catalog timestamps. A different
    // intro should move the entire sheet only if the offset persists throughout.
    internal static double ClockOffset(List<Line> rows,List<Line> aligned,double fit){
        if(fit<.40||aligned==null||rows.Count<12||aligned.Count!=rows.Count)return 0;
        var shifts=aligned.Select((l,i)=>l.A-rows[i].A).ToArray();
        double shift=shifts.OrderBy(t=>t).ElementAt(shifts.Length/2);
        if(Math.Abs(shift)<1.6||Math.Abs(shift)>40)return 0;
        for(int section=0;section<3;section++){
            int a=shifts.Length*section/3,b=shifts.Length*(section+1)/3;
            if(shifts.Skip(a).Take(b-a).Count(t=>Math.Abs(t-shift)<.75)<.70*(b-a))return 0;
        }
        return Math.Round(shift,3);
    }
    internal static List<Line> FollowText(Project song,string body,string path,CancellationToken cancel,out double support,string peer=null,bool supplied=false){
        var lines=ForceSheet(song,body,path,cancel,out support,supplied);
        if(lines==null||support<.38||lines.Count<16||peer==null)return lines;
        var hook=Lyrics.Reprise(lines,peer);
        if(hook==null)return lines;
        var extended=String.Join("\n",lines.Select(l=>l.Text).Concat(hook));
        double fit;
        var longer=ForceSheet(song,extended,path,cancel,out fit);
        if(longer==null||longer.Count!=lines.Count+hook.Length)return lines;
        int count=lines.Sum(l=>l.Text.Count(Char.IsLetter)),extra=hook.Sum(l=>l.Count(Char.IsLetter));
        // A longer text alone is not evidence. Require additional letter
        // peaks on the vocal and plausible spacing for the repeated lines.
        var repeated=longer.Skip(lines.Count).ToArray();
        if(fit*(count+extra)-support*count<.23*extra||repeated[0].A<song.Duration*.60||
           repeated.Count(l=>l.Check=="Aligned")<.55*hook.Length||
           repeated.Any(l=>l.B-l.A<.1*l.Marks.Length))return lines;
        support=fit;
        return longer;
    }
    // Speech recognition sometimes invents an intro. If the actual opening
    // words match a later group exactly, keep the alignment out of the gap.
    internal static int SheetIntro(List<Line> heard,string[] keys){
        if(heard==null||keys.Length<8||keys.Take(8).Any(k=>k=="|"))return 0;
        string opening=String.Join(" ",keys.Take(8));
        if(opening.Length<26)return 0;
        for(int i=0;i<Math.Min(5,heard.Count);i++){
            var row=heard[i];
            if(row.A>60||row.A<0)return 0;
            var sample=heard.Skip(i).TakeWhile(l=>l.A<row.A+12).Take(8)
                .SelectMany(l=>Regex.Split((l.Text??"").ToUpperInvariant(),@"\s+"))
                .Select(t=>Regex.Replace(t,"[^A-Z]","")).Where(t=>t.Length>0).Take(8);
            if(String.Join(" ",sample)!=opening)continue;
            if(i==0||row.A-heard[i-1].B<2||row.A<6)return 0;
            return (int)((row.A-1.2)*50);
        }
        return 0;
    }
    static List<Line> ForceSheet(Project song,string body,string path,CancellationToken cancel,out double support,bool supplied=false){
        support=0;
        if(String.IsNullOrWhiteSpace(body)||body.Length>60000||!File.Exists(path)||song.Duration>480)return null;
        var rows=Lyrics.CleanSheet(body).Select(VoiceRoom.SingerCredits.CleanLine)
            .Where(x=>!String.IsNullOrWhiteSpace(x)&&!Regex.IsMatch(x,@"(?i)^[- ]*(?:intro|outro|verse|bridge|hook|refrain|(?:pre[ -]?|post[ -]?)?chorus)[ :\d-]*$"))
            .SelectMany(x=>Regex.IsMatch(x,@"(?i)\s\(x2\)$")?Enumerable.Repeat(x.Substring(0,x.Length-4).Trim(),2):new[]{x}).ToArray();
        if(rows.Length<5||rows.Length>500||rows.Any(x=>x.Length>180))return null;
        var words=rows.Select(r=>Regex.Split(r.Trim(),@"\s+")).ToArray();
        var keys=words.SelectMany(x=>x).Select(x=>Regex.Replace(x.ToUpperInvariant(),"[^A-Z]","")).ToArray();
        if(keys.Length>1600||keys.Count(x=>x.Length==0)>keys.Length*.04)return null;
        // A masked or numeric token occupies time but cannot provide a letter anchor.
        for(int i=0;i<keys.Length;i++)if(keys[i].Length==0)keys[i]="|";
        var spelling=String.Join("|",keys);
        int width=English.Length;
        var length=new FileInfo(path).Length;
        if(Math.Abs(length/(4*width)*.02-song.Duration)>.18||length%(4*width)!=0)return null;
        var scores=new float[length/4];
        using(var reader=new BinaryReader(File.OpenRead(path))){
            for(int i=0;i<scores.Length;i+=width){
                double top=double.NegativeInfinity,sum=0;
                for(int j=i;j<i+width;j++)top=Math.Max(top,scores[j]=reader.ReadSingle());
                for(int j=i;j<i+width;j++)sum+=Math.Exp(scores[j]-top);
                double norm=top+Math.Log(sum);
                if(double.IsNaN(norm)||double.IsInfinity(norm))return null;
                for(int j=i;j<i+width;j++)scores[j]-=(float)norm;
            }
        }
        int[] at;bool[] strong;
        int first=supplied?SheetIntro(song.Lines,keys):0;
        if(!PhrasePath(scores,first,scores.Length/width-first,spelling,out at,out strong,true,cancel))return null;
        var lines=new List<Line>();int k=0,w=0,total=0;
        foreach(var row in words){
            var offsets=new double[row.Length];int hits=0;
            for(int i=0;i<row.Length;i++,w++){
                offsets[i]=Math.Max(0,at[k]*.02-.07);
                for(int j=0;j<keys[w].Length;j++,k++)if(strong[k])hits++;
                k++;
            }
            total+=hits;
            double start=offsets[0],end=k<at.Length?at[k]*.02-.07:song.Duration;
            end=Math.Min(end,offsets.Last()+2.2);
            if(end-start<.05||end<=offsets.Last()||offsets.Where((t,i)=>i>0&&t<=offsets[i-1]).Any())return null;
            lines.Add(new Line(start,end,String.Join(" ",row)){Marks=offsets.Select(v=>(v-start)/(end-start)).ToArray(),
                EstimatedMarks=true,Check=hits>=row.Length?"Aligned":"Review"});
        }
        support=(double)total/keys.Sum(x=>x.Length);
        return lines;
    }
    static bool PhrasePath(float[] scores,int first,int frames,string spelling,out int[] at,out bool[] strong,bool whole=false,CancellationToken cancel=default(CancellationToken),bool he=false){
        string alphabet=Alphabet(he);
        int count=spelling.Length,states=2*count+1,width=alphabet.Length,blankId=he?30:0;
        at=new int[count];strong=new bool[count];
        if(frames<count||(whole?(long)frames*states>90000000:frames>1550||count>220))return false;
        var label=new int[states];
        for(int i=0;i<=count;i++){
            label[2*i]=blankId;
            if(i<count){
                int code=alphabet.IndexOf(spelling[i]);
                if(code<0||code==blankId)return false;
                label[2*i+1]=code;
            }
        }
        var back=new byte[frames,states];
        var prev=Enumerable.Repeat(double.NegativeInfinity,states).ToArray();
        var next=new double[states];
        prev[0]=0;
        for(int t=0;t<frames;t++){
            if((t&127)==0)cancel.ThrowIfCancellationRequested();
            int offset=(t+first)*width;
            double blank=Math.Max(-4,scores[offset+blankId]+.15);
            for(int j=0;j<states;j++){
                // A repeated letter requires an intervening blank.
                double best=prev[j];byte step=0;
                if(j>0&&prev[j-1]>best){best=prev[j-1];step=1;}
                if(j>1&&label[j]!=label[j-2]&&prev[j-2]>best){best=prev[j-2];step=2;}
                back[t,j]=step;
                next[j]=best+(label[j]==blankId?blank:Math.Max(-7,scores[offset+label[j]]));
            }
            var swap=prev;prev=next;next=swap;
        }
        int state=states-1;
        if(prev[state-1]>prev[state])state--;
        if(double.IsNegativeInfinity(prev[state]))return false;
        for(int t=frames-1;t>=0;t--){
            if(label[state]!=blankId){
                int k=state/2;
                at[k]=t+first;
                if(scores[(t+first)*width+label[state]]> -1.3863)strong[k]=true;
            }
            state-=back[t,state];
        }
        return true;
    }
    // One example per occurrence. Retain the measured anchors separately
    // from any inferred times so a guess cannot teach another occurrence.
    sealed class Phrase {
        internal Line Row;
        internal string Key;
        internal double[] Times;
        internal bool[] Anchors;
        internal bool Reliable;
        internal double First;
    }
    static Phrase TimePhrase(Line line,float[] scores){
        double span=line.B-line.A;
        string[] words=Regex.Split(VoiceRoom.SingerCredits.CleanLine(line.Text),@"\s+")
            .Select(w=>Regex.Replace(w.ToUpperInvariant(),"[^A-Z]","")).ToArray();
        int n=words.Length;
        if(n<3||n>40||span<.09*n||span>30||!Timing.Valid(line,n)||words.Any(w=>w.Length==0))return null;
        int first=Math.Max(0,(int)Math.Round((line.A-.32)*50));
        int stop=Math.Min(scores.Length/English.Length,(int)Math.Round((line.B+.32)*50));
        int[] at;bool[] strong;
        string spelling=String.Join("|",words);
        if(!PhrasePath(scores,first,stop-first,spelling,out at,out strong))return null;
        int letters=0,supported=0;
        double[] onset=new double[n];
        bool[] hit=new bool[n],anchor=new bool[n];
        var last=new int[n];
        for(int i=0,k=0;i<n;i++){
            onset[i]=at[k]*.02-.07;
            int start=at[k],early=0;
            for(int j=0;j<words[i].Length;j++,k++)if(strong[k]){
                letters++;hit[i]=true;last[i]=at[k];
                if(at[k]-start<=11&&(++early>=2||j==0))anchor[i]=true;
            }
            if(hit[i])supported++;
            k++;
        }
        var times=line.Marks.Select(m=>line.A+m*span).ToArray();
        var sample=new Phrase{Row=line,Key=spelling,Times=times,Anchors=anchor};
        if(letters<Math.Max(4,.30*(spelling.Length-n+1))||supported<.48*n)return sample;
        sample.Reliable=true;sample.First=onset[0];
        // Weak matches are useful between close neighbors. A trailing vowel
        // alone, however, may be seconds after the word began. In that case
        // prefer a boundary immediately after the preceding measured word.
        for(int i=1;i<n;i++){
            double candidate=onset[i],gap=candidate-onset[i-1];
            if(!anchor[i]&&gap>.75&&candidate<line.B&&last[i-1]>0&&(!hit[i]||i==n-1||gap>1.25)){
                for(int t=last[i-1]+1;t<=Math.Min(stop-1,last[i-1]+12);t++){
                    if(scores[t*English.Length+4]<-1.0)continue;
                    candidate=t*.02;gap=candidate-onset[i-1];anchor[i]=hit[i];break;
                }
            }
            if(candidate<line.A+.08*i||candidate>line.B-.10*(n-i)){anchor[i]=false;continue;}
            bool nearby=gap<=.64&&(hit[i-1]||i>1&&hit[i-2]&&candidate-onset[i-2]<.75);
            if(!hit[i]&&!nearby&&!(gap<.9&&i+1<n&&hit[i-1]&&hit[i+1])&&!(i+1<n&&hit[i+1]&&onset[i+1]-candidate<.52&&gap<.72))continue;
            if(!anchor[i]&&gap>.85&&candidate>times[i]+.25&&!(hit[i]&&i+1<n&&onset[i+1]-candidate<.52))continue;
            times[i]=candidate;
        }
        return sample;
    }
    // Nearest-neighbor model local to this song. Align the vocal envelopes
    // independently of the letter model. Require agreement in BOTH halves
    // of the same printed phrase before transferring any word boundaries.
    static double Similarity(double[] e,int a,int b,int n){
        double x=0,y=0,xx=0,yy=0,xy=0;
        for(int i=0;i<n;i++){
            double u=e[a+i],v=e[b+i];
            x+=u;y+=v;xx+=u*u;yy+=v*v;xy+=u*v;
        }
        xx-=x*x/n;yy-=y*y/n;
        if(Math.Min(xx,yy)<n*.03)return 0;
        return (xy-x*y/n)/Math.Sqrt(xx*yy);
    }
    static bool LearnRepeat(Phrase target,Phrase[] examples,double[] envelope,double[] times){
        int a=(int)Math.Round(target.Row.A*50);
        double best=.73;int delay=0;Phrase guide=null;
        foreach(var other in examples){
            if(other==target||!other.Reliable)continue;
            int b=(int)Math.Round(other.Row.A*50);
            int half=(int)(25*Math.Min(target.Row.B-target.Row.A,other.Row.B-other.Row.A));
            if(half<42||a<0||a+2*half>envelope.Length||Math.Abs(a-b)<2*half)continue;
            for(int j=b-26;j<=b+26;j++){
                int trim=Math.Max(0,-j),end=Math.Min(2*half,envelope.Length-j);
                int length=(end-trim)/2;
                if(length<.85*half)continue;
                double left=Similarity(envelope,a+trim,j+trim,length);
                if(left<.52)continue;
                double right=Similarity(envelope,a+trim+length,j+trim+length,length);
                if(right<.52||(left+right)/2<=best)continue;
                best=(left+right)/2;delay=a-j;guide=other;
            }
        }
        if(guide==null)return false;
        bool used=false;
        for(int i=1;i<times.Length;i++){
            if(target.Reliable&&target.Anchors[i])continue;
            if(!guide.Anchors[i]&&(i+1==times.Length||!guide.Anchors[i-1]||!guide.Anchors[i+1]))continue;
            double t=guide.Times[i]+delay*.02;
            if(t<target.Row.A+.08*i||t>target.Row.B-.10*(times.Length-i))continue;
            times[i]=t;used=true;
        }
        return used;
    }
    // A catalog cue can precede the singer. Trim only a quiet lead-in
    // followed by a sustained attack near the predicted first consonant.
    static double Entrance(double[] e,double start,double guess){
        if(guess-start<.11||guess-start>.5)return start;
        int a=Math.Max(0,(int)Math.Round(start*50)),b=(int)Math.Round(guess*50);
        double peak=0;
        for(int i=a;i<=b+3&&i+4<e.Length;i++){
            double attack=Math.Min(e[i],Math.Min(e[i+1],e[i+2]));
            if(i>=a+5&&i>=b-5&&attack>.015&&peak<attack*.45&&e[i+3]>attack*.4)return i*.02;
            peak=Math.Max(peak,e[i]);
        }
        return start;
    }
    static bool StorePhrase(Line line,double[] times,double[] levels,double[] paragraphs){
        int n=times.Length;
        double span=line.B-line.A;
        for(int i=n-2;i>0;i--)times[i]=Math.Min(times[i],times[i+1]-.08);
        for(int i=1;i<n;i++)times[i]=Math.Max(times[i],times[i-1]+.08);
        if(times[n-1]>line.B-.075||!times.Where((t,i)=>Math.Abs(t-line.A-line.Marks[i]*span)>.07).Any())return false;
        if(paragraphs!=null)for(int k=0;k<paragraphs.Length;k++)
            for(int j=0;j<n;j++)if(Math.Abs(paragraphs[k]-line.A-line.Marks[j]*span)<.00001){
                paragraphs[k]=Math.Round(times[j],5);break;
            }
        line.A=times[0];span=line.B-line.A;
        line.Marks=times.Select(t=>(t-line.A)/span).ToArray();
        var ends=new double[n];bool gaps=false; // Respect rests between words.
        for(int i=0;i<n;i++){
            double end=i+1<n?times[i+1]:line.B;
            double release=Release(levels,times[i],end);
            ends[i]=(release-line.A)/span;
            if(release<end)gaps=true;
        }
        line.Releases=gaps?ends:null;
        return true;
    }
    // When several renditions agree on the rhythm, check for an isolated
    // late syllable. Never propagate one uncertain performance into another.
    static int RegularRepeats(List<Phrase> samples,double[] levels,double[] paragraphs){
        int changes=0;
        foreach(var group in samples.Where(x=>x.Row.Check=="Synced").GroupBy(x=>x.Key)){
            var rows=group.Select(x=>x.Row).ToArray();
            if(rows.Length<5||rows.Length>24)continue;
            int n=rows[0].Marks.Length;
            var spans=rows.Select(l=>l.Marks.Select(m=>m*(l.B-l.A)).ToArray()).ToArray();
            var beat=new double[n];var stable=new bool[n];
            for(int i=0;i<n;i++){
                double m=spans.Select(v=>v[i]).OrderBy(v=>v).ElementAt(rows.Length/2);
                beat[i]=m;
                stable[i]=spans.Count(v=>Math.Abs(v[i]-m)<.15)>=rows.Length*.65;
            }
            for(int j=0;j<rows.Length;j++){
                var at=(double[])spans[j].Clone();
                var l=rows[j];bool corrected=false;
                for(int i=2;i<n;i++){
                    if(!stable[i]||!stable[i-1]||!stable[i-2]||Math.Abs(at[i-1]-beat[i-1])>.15||Math.Abs(at[i-2]-beat[i-2])>.15)continue;
                    double next=i+1<n?at[i+1]:l.B-l.A;
                    if(at[i]-beat[i]>.34&&at[i]-beat[i]<.85&&next>beat[i]+.12&&beat[i]>at[i-1]+.12){
                        at[i]=beat[i];corrected=true;
                    }
                }
                if(corrected&&StorePhrase(l,at.Select(t=>t+l.A).ToArray(),levels,paragraphs))changes++;
            }
        }
        return changes;
    }
    // The narrow per-line path can pin a singer to an early catalog boundary.
    // Revisit each phrase with the preceding and following words in the same
    // path. A weak consonant alone must never drag a whole phrase along.
    sealed class CueEvidence {
        internal Line Line;
        internal string[] Keys;
        internal double[] Old,Starts;
        internal bool CanMove;
    }
    static CueEvidence Observe(Project song,Line line,bool he){
        var tokens=Regex.Split(VoiceRoom.SingerCredits.CleanLine(line.Text),@"\s+");
        if(tokens.Length>40||!Timing.Valid(line,tokens.Length))return null;
        var alpha=Alphabet(he);
        var keys=tokens.Select(t=>new string(VoiceRoom.SingerCredits.Key(t).ToUpperInvariant()
            .Where(c=>Char.IsLetter(c)&&alpha.Contains(c)).ToArray())).ToArray();
        if(keys.Any(t=>t.Length==0))return null;
        var old=line.Marks.Select(m=>line.A+m*(line.B-line.A)).ToArray();
        return new CueEvidence{Line=line,Keys=keys,Old=old,Starts=(double[])old.Clone(),
            CanMove=old[0]==line.A&&!Protected(song,line)&&(line.EstimatedMarks||song.LyricSource=="Automatic transcription")};
    }
    static void ContextPath(CueEvidence[] cues,int index,float[] scores,bool he,bool review,CancellationToken ct){
        var cue=cues[index];int n=cue.Keys.Length;
        if(n<2||cue.Keys.Distinct().Count()==1)return;
        var before=index>0?cues[index-1]:null;
        var after=index+1<cues.Length?cues[index+1]:null;
        if(before!=null&&cue.Line.A-before.Line.B>4)before=null;
        if(after!=null&&after.Line.A-cue.Line.B>4)after=null;
        var lead=before!=null&&index>=2?cues[index-2]:null;
        var tail=after!=null&&index+2<cues.Length?cues[index+2]:null;
        var parts=new[]{lead,before,cue,after,tail}.Where(c=>c!=null).ToArray();
        var spelling=String.Join("|",parts.SelectMany(c=>c.Keys));
        int width=Alphabet(he).Length;
        int start=Math.Max(0,(int)((parts.First().Line.A-1.25)*50));
        double padding=after==null?4.0:1.6;
        int stop=Math.Min(scores.Length/width,(int)((parts.Last().Line.B+padding)*50));
        if(stop-start>3200||spelling.Length>600)return;
        int[] at;bool[] hit;
        if(!PhrasePath(scores,start,stop-start,spelling,out at,out hit,true,ct,he))return;
        int offset=parts.TakeWhile(c=>c!=cue).Sum(r=>r.Keys.Sum(t=>t.Length+1));
        var onset=new double[n];var solid=new bool[n];var edge=new bool[n];
        int letters=0;
        for(int i=0;i<n;i++){
            int k=offset;
            onset[i]=at[k]*.02-.07;
            int good=0;
            for(int j=0;j<cue.Keys[i].Length;j++,offset++){
                if(!hit[offset])continue;
                letters++;
                if(at[offset]-at[k]<=11)good++;
            }
            bool sep=k>0&&hit[k-1]&&at[k]-at[k-1]<=12;
            edge[i]=sep||good>0;
            solid[i]=good>=2||good>0&&sep;
            offset++;
        }
        int anchors=solid.Count(t=>t);
        if(anchors<2||letters<Math.Max(3,.22*cue.Keys.Sum(t=>t.Length)))return;
        int consistent=Enumerable.Range(0,n).Count(j=>edge[j]&&Math.Abs(onset[j]-cue.Old[j])>.18);
        bool grouped=anchors>=3&&consistent>=3;
        bool stretch=grouped&&Enumerable.Range(0,n).Count(j=>solid[j]&&onset[j]-cue.Old[j]>.75)>=3;
        for(int i=0;i<n;i++){
            double v=onset[i],delta=v-cue.Old[i],gap=Math.Abs(delta);
            // A tiny pickup after a held opening can be too short for two
            // clear letters. Require separation and two following attacks.
            if(review&&i==1&&n>=4&&cue.Keys[i].Length<=2&&
               (cue.Keys[0].Length>=5||Lyrics.NonLexical(cue.Keys[0]))&&v-cue.Old[0]>2.6&&
               delta>1&&delta<5&&solid[2]&&solid[3]&&onset[2]-v>.08&&onset[2]-v<.35&&
               onset[3]-onset[2]<.85&&(edge[i]||n>4&&solid[4])){
                cue.Starts[i]=v;continue;
            }
            if(v<0||gap<.095||gap>(review?3.7:.55))continue;
            bool nearLeft=i>0&&solid[i-1]&&v-onset[i-1]<.85;
            bool nearRight=i+1<n&&solid[i+1]&&onset[i+1]-v<.85;
            if(!solid[i]&&!(edge[i]&&(nearLeft||nearRight)||nearLeft&&nearRight||
               grouped&&i>0&&edge[i]&&onset[i]-onset[i-1]<1.1))continue;
            if(!solid[i]&&i==0&&(!nearRight||gap>.75))continue;
            // Require support from a cluster for a large displacement. Otherwise
            // a backing vocal or the end of a held word can look like a new onset.
            if(gap>.55){
                int agree=0;
                for(int j=0;j<n;j++)if(solid[j]&&Math.Abs(j-i)<=4&&
                    Math.Sign(onset[j]-cue.Old[j])==Math.Sign(delta)&&Math.Abs(onset[j]-cue.Old[j])>.19)agree++;
                bool held=i>0&&onset[i]-onset[i-1]>2.5&&solid[i]&&agree>=2&&grouped;
                if(agree<(gap>1.15?3:2)&&!held&&!(stretch&&solid[i]&&delta>0&&agree>=2)&&!(n==2&&solid[i]&&gap<.7)&&!(i==0&&gap<1&&solid[i]&&anchors>=3&&onset[1]-v<.85))continue;
            }
            if(i>0&&v-onset[i-1]>1.7&&!solid[i]&&anchors<3)continue;
            cue.Starts[i]=v;
        }
        // Complete short runs of weak letters trapped between supported
        // words. In particular, a sustained first vowel can put the rest
        // of the phrase seconds later than its original uniform grid.
        if(!review||!grouped)return;
        for(int i=1;i<n-1;i++){
            double a=cue.Starts[i-1],b=cue.Starts[i+1];
            if(cue.Starts[i]!=cue.Old[i]||onset[i]<a+.08||onset[i]>b-.08)continue;
            if(!(a!=cue.Old[i-1]&&b!=cue.Old[i+1]&&b-a<1.6||
                stretch&&b!=cue.Old[i+1]&&b-onset[i]<.65&&edge[i]&&onset[i]-a>2))continue;
            if(Math.Abs(onset[i]-cue.Old[i])<3.75)cue.Starts[i]=onset[i];
        }
    }
    // An instrumental break can absorb the start of a repeated verse in
    // forced alignment. Estimate its position from matching words in two
    // different lines that follow it, then compare two prior performances.
    internal static int RepeatRepair(Project song,double[] levels,bool he=false){
        var cues=song.Lines.Select(l=>Observe(song,l,he)).ToArray();
        int repaired=0;
        double[] envelope=null;
        for(int i=0;i+2<cues.Length;i++){
            var c=cues[i];
            if(c==null||!c.CanMove||c.Line.Check!="Review"||c.Keys.Length<3||
               c.Line.B-c.Line.A<8||cues[i+1]==null||cues[i+2]==null)continue;
            var examples=new List<double[]>();
            for(int j=0;j+2<cues.Length;j++){
                var other=cues[j];
                if(Math.Abs(j-i)<3||other==null||!other.CanMove||!other.Keys.SequenceEqual(c.Keys)||
                   other.Line.B-other.Line.A>(c.Line.B-c.Line.A)*.60)continue;
                var shifts=new List<double>();
                for(int r=1;r<=3&&Math.Max(i,j)+r<cues.Length;r++){
                    var a=cues[i+r];var b=cues[j+r];
                    if(a==null||b==null||!a.Keys.SequenceEqual(b.Keys))break;
                    for(int k=0;k<a.Keys.Length;k++)shifts.Add(a.Old[k]-b.Old[k]);
                }
                if(shifts.Count<7)continue;
                shifts.Sort();double shift=shifts[shifts.Count/2];
                if(shifts.Count(t=>Math.Abs(t-shift)<.16)<.73*shifts.Count)continue;
                // Check both halves of the actual vocal envelope too. This
                // prevents borrowing the rhythm of an altered final chorus.
                if(envelope==null)envelope=levels.Select(t=>Math.Log(.005+t)).ToArray();
                int x=(int)Math.Round(other.Line.A*50),y=(int)Math.Round((other.Line.A+shift)*50);
                int half=(int)((other.Line.B-other.Line.A)*25);
                if(half<35||x<0||x+2*half>levels.Length)continue;
                double best=.60;int position=-1;
                for(int t=Math.Max(y-6,0);t<=y+6&&t+2*half<=levels.Length;t++){
                    double fit=Math.Min(Similarity(envelope,x,t,half),Similarity(envelope,x+half,t+half,half));
                    if(fit>best){position=t;best=fit;}
                }
                if(position<0)continue;
                examples.Add(other.Old.Select(t=>t+(position-x)*.02).ToArray());
            }
            if(examples.Count<2)continue;
            var target=c.Old.Select((t,k)=>examples.Select(v=>v[k]).OrderBy(v=>v).ElementAt(examples.Count/2)).ToArray();
            if(target[0]<c.Line.A+2||target.Last()>c.Line.B-.1||
               examples.Count(row=>Math.Abs(row[0]-target[0])<.25&&Math.Abs(row.Last()-target.Last())<.25)<2)continue;
            if(StorePhrase(c.Line,target,levels,song.ParagraphTimes))repaired++;
        }
        return repaired;
    }
    // Establish a chorus entrance using two matching lead-ins. A shared
    // timestamp error isn't enough: check the vocal envelope at the new cue.
    static int ChorusEntrances(CueEvidence[] rows,int[] ids,Project song,double[] levels,double[] energy,HashSet<Line> learned){
        int changes=0;
        foreach(int i in ids){
            if(i<2||rows[i].Old.Last()-rows[i].Old[0]<3)continue;
            var prior=rows[i-1];var lead=rows[i-2];
            if(prior==null||lead==null||!prior.CanMove||!lead.CanMove)continue;
            var peers=ids.Where(j=>j>=2&&Math.Abs(j-i)>2&&rows[j-1]!=null&&rows[j-2]!=null&&
                rows[j-1].Keys.SequenceEqual(prior.Keys)&&rows[j-2].Keys.SequenceEqual(lead.Keys)).ToArray();
            if(peers.Length<2)continue;
            var shifts=peers.Select(j=>rows[j].Line.A-rows[j-2].Line.A).OrderBy(t=>t).ToArray();
            double interval=shifts[0];
            if(shifts.Last()-interval>.5||interval>12||interval<2)continue;
            double expected=lead.Line.A+interval;
            if(expected>rows[i].Line.A-.6||expected<rows[i].Line.A-3)continue;
            double best=.54,start=0;int match=-1;
            foreach(int j in peers)for(int d=-10;d<=10;d++){
                double t=expected+d*.02;
                double fit=HookFit(energy,rows[j].Line.A,t);
                if(fit>best){best=fit;start=t;match=j;}
            }
            if(match<0)continue;
            double offset=lead.Line.A-rows[match-2].Line.A;
            double middle=rows[match-1].Line.A+offset;
            if(middle<lead.Line.A+.2||middle>start-.3||
               peers.Any(j=>Math.Abs(rows[j-1].Line.A-rows[j-2].Line.A+lead.Line.A-middle)>.18))continue;
            if(middle<lead.Old.Last()+.1||middle+prior.Old.Last()-prior.Old[0]>start-.1){
                // Rebuild a drifted lead-in only with agreement on every word.
                bool safe=true;
                for(int k=1;k<=2;k++){
                    var source=rows[match-k];
                    for(int w=0;w<source.Old.Length;w++){
                        double rel=source.Old[w]-rows[match-2].Line.A;
                        if(peers.Any(j=>Math.Abs(rows[j-k].Old[w]-rows[j-2].Line.A-rel)>.16))safe=false;
                    }
                }
                if(!safe||rows[match-1].Old.Last()+offset>start-.12)continue;
                SetHook(song,lead,rows[match-2],lead.Line.A,middle,levels);
                SetHook(song,prior,rows[match-1],middle,start,levels);
                learned.Add(lead.Line);
            }else SetHook(song,prior,prior,prior.Line.A,start,levels);
            learned.Add(prior.Line);
            var target=rows[i];
            if(song.ParagraphTimes!=null)for(int k=0;k<song.ParagraphTimes.Length;k++)
                if(song.ParagraphTimes[k]==Math.Round(target.Line.A,5))song.ParagraphTimes[k]=Math.Round(start,5);
            target.Line.A=start;
            target.Old[0]=start;
            target.Line.Marks=target.Old.Select(t=>(t-start)/(target.Line.B-start)).ToArray();
            if(target.Line.Releases!=null)target.Line.Releases=null;
            changes++;
        }
        return changes;
    }
    // When the aligner catches only the release of a long final vowel,
    // estimate its attack from the short preceding words in matching takes.
    static int HeldEnding(int[] ids,CueEvidence[] rows,Project song,double[] levels,double[] energy,HashSet<Line> learned){
        var first=rows[ids[0]];int n=first.Keys.Length;
        if(n<4||first.Keys[n-2].Length>3||first.Keys[n-3].Length>3||
           !"AEIOU".Contains(first.Keys[n-1][0]))return 0;
        var late=ids.Where(i=>{
            var c=rows[i];var t=c.Old;
            double beat=t[n-2]-t[n-3];
            return beat>=.12&&beat<=.32&&t[n-1]-t[n-2]>2&&c.Line.B-t[n-1]<.55&&
                c.Line.B-t[0]<6&&Release(levels,t[n-2],t[n-1])==t[n-1];
        }).ToArray();
        if(late.Length<3)return 0;
        int changes=0;
        foreach(int i in late){
            var cue=rows[i];var t=cue.Old;
            var agree=late.Where(j=>Math.Abs(rows[j].Old[n-2]-rows[j].Old[0]-t[n-2]+t[0])<.12&&
                HookFit(energy,t[0],rows[j].Old[0])>.78).ToArray();
            if(agree.Length<3)continue;
            double step=agree.Select(j=>rows[j].Old[n-2]-rows[j].Old[n-3]).OrderBy(d=>d).ElementAt(agree.Length/2);
            var times=(double[])t.Clone();times[n-1]=times[n-2]+step;
            if(StorePhrase(cue.Line,times,levels,song.ParagraphTimes)){learned.Add(cue.Line);changes++;}
        }
        return changes;
    }
    // Fit a song-local nearest-neighbour model. Only repeated text is a
    // candidate. Compare the actual vocal attack, including its lead-in.
    internal static int LearnHooks(Project song,double[] levels,bool he,CancellationToken ct,HashSet<Line> learned=null){
        if(levels==null||song.Lines.Count>700||song.LyricSource=="Imported LRC")return 0;
        if(learned==null)learned=new HashSet<Line>();
        var rows=song.Lines.Select(l=>Observe(song,l,he)).ToArray();
        var energy=levels.Select(v=>Math.Log(.005+v)).ToArray();
        int changed=0;
        foreach(var group in Enumerable.Range(0,rows.Length).Where(i=>rows[i]!=null&&rows[i].CanMove&&
            rows[i].Keys.Length>=3&&rows[i].Keys.Length<=8).GroupBy(i=>String.Join(" ",rows[i].Keys))){
            var ids=group.ToArray();
            if(ids.Length<3||ids.Length>32)continue;
            ct.ThrowIfCancellationRequested();
            // Learn word spacing from compact, uncompressed renditions.
            var candidates=ids.Where(i=>{
                var v=rows[i].Old;
                return v.Last()-v[0]<2.4&&rows[i].Line.B-v.Last()>.32&&
                    v.Skip(1).Select((t,k)=>t-v[k]).All(d=>d>=.055&&d<=1.2);
            }).ToArray();
            if(candidates.Length==0){
                changed+=HeldEnding(ids,rows,song,levels,energy,learned);
                continue;
            }
            changed+=ChorusEntrances(rows,ids,song,levels,energy,learned);
            var fixedRows=new HashSet<int>();
            // A missed repetition shifts every later line by one cycle.
            // Infer the cycle from surviving anchors, then require a vocal
            // match at every proposed slot, including the missing entrance.
            for(int a=0;a<ids.Length;){
                int b=a+1;
                while(b<ids.Length&&ids[b]==ids[b-1]+1)b++;
                int first=ids[a],count=b-a;a=b;
                if(count<4||count>16)continue;
                var starts=Enumerable.Range(first,count).Select(i=>rows[i].Line.A).ToArray();
                var gaps=starts.Skip(1).Select((v,k)=>v-starts[k]).ToArray();
                double cycle=gaps.OrderByDescending(d=>gaps.Count(g=>Math.Abs(g-d)<.3)).First();
                cycle=gaps.Where(g=>Math.Abs(g-cycle)<.30).OrderBy(g=>g).ElementAt((gaps.Count(g=>Math.Abs(g-cycle)<.30)-1)/2);
                if(cycle<2.5||cycle>12||gaps.Count(g=>Math.Abs(g-cycle)<.22)<2||
                    !gaps.Any(g=>Math.Abs(g-2*cycle)<.75))continue;
                var anchors=starts.Where(t=>Math.Abs((t-starts[0])/cycle-Math.Round((t-starts[0])/cycle))<.065).ToArray();
                if(Math.Abs(gaps[0]-cycle)>.30||anchors.Length<2||Enumerable.Range(-7,15).Max(d=>HookFit(energy,starts[0],starts[1]+d*.02))<.62)continue;
                var proposal=new double[count];
                for(int k=0;k<count;k++){
                    double expected=starts[0]+cycle*k;
                    var near=anchors.OrderBy(t=>Math.Abs(t-expected)).First();
                    if(Math.Abs(near-expected)<.35)expected=near;
                    if(k<2){proposal[k]=starts[k];continue;}
                    double best=.55;
                    for(int d=-15;d<=15;d++){
                        double t=expected+d*.02;
                        var fits=anchors.Where(u=>Math.Abs(t-u)>1).Select(u=>HookFit(energy,u,t)).OrderByDescending(x=>x).ToArray();
                        if(fits.Length<2)continue;
                        double score=fits[1]-.002*Math.Abs(d);
                        if(score>best){best=score;proposal[k]=t;}
                    }
                    if(Math.Abs(expected-near)<.001&&Math.Abs(proposal[k]-near)<.12)proposal[k]=near;
                }
                var guides=candidates.Where(i=>i>=first&&i<first+count&&anchors.Contains(starts[i-first])).ToArray();
                if(proposal.Any(t=>t<=0)||guides.Length==0||proposal.Last()+cycle*.6>rows[first+count-1].Line.B)continue;
                var guide=rows[guides.OrderByDescending(j=>rows[j].Old.Last()-rows[j].Old[0]).First()];
                double span=Math.Min(cycle*.74,Enumerable.Range(first,count).Select(j=>rows[j].Line.B-rows[j].Line.A).OrderBy(v=>v).ElementAt((count-1)/2));
                if(proposal[0]<starts[0]||proposal.Skip(1).Where((t,k)=>t-proposal[k]<span).Any())continue;
                if(span<guide.Old.Last()-guide.Old[0]+.25||proposal.Last()+span>rows[first+count-1].Line.B)continue;
                if(Enumerable.Range(0,count-1).Any(k=>candidates.Contains(first+k)&&
                    Math.Abs(starts[k]-proposal[k])<.1&&rows[first+k].Line.B>proposal[k+1]))continue;
                for(int k=0;k<count;k++){
                    int i=first+k;
                    if(Math.Abs(starts[k]-proposal[k])<.1&&candidates.Contains(i))continue;
                    double stop=proposal[k]+span;
                    SetHook(song,rows[i],guide,proposal[k],stop,levels);
                    learned.Add(rows[i].Line);
                    fixedRows.Add(i);changed++;
                }
            }
            foreach(int i in ids.Reverse()){
                if(fixedRows.Contains(i)||candidates.Contains(i)||ids.Contains(i-1)||ids.Contains(i+1))continue;
                var c=rows[i];double start=c.Line.A,stop=c.Line.B;
                if(c.Old.Last()-start<2.5)continue;
                int source=candidates.Where(j=>!fixedRows.Contains(j)).DefaultIfEmpty(candidates[0]).OrderByDescending(j=>HookFit(energy,rows[j].Line.A,start)).First();
                var guide=rows[source];
                bool direct=HookFit(energy,guide.Line.A,start)>.78;
                bool consensus=fixedRows.Count>=2||ids.Count(j=>Math.Abs(rows[j].Old.Last()-rows[j].Old[0]-(guide.Old.Last()-guide.Old[0]))<.25)>=2;
                if(!direct&&(!consensus||!ids.Any(j=>j!=i&&HookFit(energy,rows[j].Line.A,start)>.53)))continue;
                if(!direct&&stop-start>6)stop=Math.Min(stop,start+guide.Line.B-guide.Line.A);
                if(stop-start<guide.Old.Last()-guide.Old[0]+.15)continue;
                SetHook(song,c,guide,start,stop,levels);learned.Add(c.Line);changed++;
            }
        }
        return changed;
    }
    static double HookFit(double[] energy,double a,double b){
        int x=(int)Math.Round(a*50)-12,y=(int)Math.Round(b*50)-12;
        if(x<0||y<0||Math.Max(x,y)+87>energy.Length)return 0;
        return Similarity(energy,x,y,87);
    }
    static void SetHook(Project song,CueEvidence cue,CueEvidence guide,double start,double stop,double[] levels){
        var line=cue.Line;
        var times=guide.Old.Select(t=>start+(t-guide.Old[0])).ToArray();
        if(song.ParagraphTimes!=null)for(int j=0;j<cue.Old.Length;j++){
            int k=Array.IndexOf(song.ParagraphTimes,Math.Round(cue.Old[j],5));
            if(k>=0)song.ParagraphTimes[k]=Math.Round(times[j],5);
        }
        line.A=start;line.B=stop;
        line.Marks=times.Select(t=>(t-start)/(stop-start)).ToArray();
        line.Releases=times.Select((t,k)=>(Release(levels,t,k+1<times.Length?times[k+1]:stop)-start)/(stop-start)).ToArray();
    }
    // A provisional Hebrew line can land on an instrumental swell, beyond
    // the normal local correction window. Never search through another line.
    static void CheckHebrewRest(CueEvidence[] cues,int index,double previous,double next,float[] scores,CancellationToken ct){
        var c=cues[index];
        int n=c.Keys.Length;
        if(n<3||c.Line.Check!="Review"||c.Old[0]!=c.Line.A)return;
        bool compressed=n>=5&&c.Old[n-1]-c.Old[0]<.34*(n-1)&&c.Line.A-previous>=2;
        if(!compressed&&(!c.CanMove||next-c.Line.B<1.2))return;
        int first=(int)Math.Ceiling(50*Math.Max(previous,c.Line.A-(compressed?6:.45)));
        int end=Math.Min(scores.Length/Alphabet(true).Length,(int)(50*Math.Min(next,c.Line.B+(compressed?.35:10))));
        if(first<0||end<=first||end-first>1400)return;
        int[] frames;bool[] hit;
        if(!PhrasePath(scores,first,end-first,String.Join("|",c.Keys),out frames,out hit,false,ct,true))return;
        var times=new double[n];var evidence=new int[n];
        int k=0;
        for(int i=0;i<n;i++){
            times[i]=frames[k]*.02-.07;
            evidence[i]=hit.Skip(k).Take(c.Keys[i].Length).Count(b=>b);
            if(times[i]<previous||i>0&&times[i]-times[i-1]<.09)return;
            k+=c.Keys[i].Length+1;
        }
        if(evidence[0]<2||evidence[n-1]<2||evidence.Count(v=>v>=2)<3)return;
        if(compressed){
            if(times[0]>c.Old[0]-1.5||Math.Abs(times[n-1]-c.Old[n-1])>.35||
                !Enumerable.Range(1,n-2).Any(i=>evidence[i]>=2&&times[i]<c.Old[i]-1))return;
            // A repeated line provides better placement for a short word
            // whose consonants were completely masked in this performance.
            var repeat=cues.FirstOrDefault(other=>other!=null&&other!=c&&other.Keys.SequenceEqual(c.Keys)&&
                Math.Abs((other.Old.Last()-other.Old[0])-(times.Last()-times[0]))<.35&&
                Enumerable.Range(1,n-2).Any(j=>evidence[j]>=2&&Math.Abs(other.Old[j]-other.Old[0]-times[j]+times[0])<.25));
            if(repeat==null)return;
            for(int i=1;i<n-1;i++)if(evidence[i]==0){
                if(c.Keys[i].Length>2)return;
                times[i]=times[0]+repeat.Old[i]-repeat.Old[0];
                if(times[i]-times[i-1]<.09||times[i+1]-times[i]<.09)return;
            }
        }else if(times[0]>c.Line.B&&evidence.All(v=>v>=2)){
            if(times[n-1]-times[0]>3*(c.Line.B-c.Line.A))return;
        }else{
            if(evidence[n-1]>=3&&times[n-1]>c.Line.B+.6&&times[n-1]-times[n-2]<4&&
                evidence[n-2]>=2&&Math.Abs(times[n-2]-c.Old[n-2])<.2&&Math.Abs(times[0]-c.Old[0])<.2)
                c.Starts[n-1]=times[n-1];
            return;
        }
        c.CanMove=true;c.Starts=times;
    }
    internal static int ReviewTiming(Project song,float[] scores,double[] levels,bool he,CancellationToken ct,HashSet<Line> learned=null){
        if(scores==null||levels==null||song.Lines.Count<3||song.Lines.Count>700||song.LyricSource=="Imported LRC"||song.LyricSource=="Editor")return 0;
        int changes=RepeatRepair(song,levels,he);
        var breaks=song.ParagraphTimes==null?null:(double[])song.ParagraphTimes.Clone();
        var cues=song.Lines.Select(l=>Observe(song,l,he)).ToArray();
        for(int i=0;i<cues.Length;i++){
            ct.ThrowIfCancellationRequested();
            if(cues[i]!=null&&cues[i].CanMove&&(learned==null||!learned.Contains(cues[i].Line)))ContextPath(cues,i,scores,he,song.VocalReview||cues[i].Line.Check=="Review",ct);
            if(he&&cues[i]!=null&&(song.LyricSource=="Suno lyrics"||song.LyricSource=="Pasted lyrics"))
                CheckHebrewRest(cues,i,i==0?0:song.Lines[i-1].B,i+1<cues.Length?song.Lines[i+1].A:song.Duration,scores,ct);
        }
        // Drop conflicting proposals instead of compressing neighboring words.
        // A reverted word can itself block the next change.
        bool again;
        do{
            again=false;
            for(int i=0;i<cues.Length;i++){
                var c=cues[i];if(c==null||!c.CanMove)continue;
                for(int j=0;j<c.Starts.Length;j++){
                    double v=c.Starts[j];if(v==c.Old[j])continue;
                    double lo=j>0?c.Starts[j-1]:i==0?-.1:cues[i-1]!=null&&cues[i-1].CanMove?
                        cues[i-1].Starts.Last():song.Lines[i-1].B;
                    double hi=j+1<c.Starts.Length?c.Starts[j+1]:i+1==cues.Length?song.Duration:
                        cues[i+1]!=null?cues[i+1].Starts[0]:song.Lines[i+1].A;
                    if(v-lo<.07999||hi-v<.07999){c.Starts[j]=c.Old[j];again=true;}
                }
            }
        }while(again);
        for(int i=0;i<cues.Length;i++){
            var c=cues[i];if(c==null||!c.CanMove)continue;
            var l=c.Line;
            double next=i+1>=cues.Length?song.Duration:cues[i+1]!=null?cues[i+1].Starts[0]:song.Lines[i+1].A;
            if(c.Starts.SequenceEqual(c.Old)&&next>=l.B)continue;
            double stop=Math.Min(next,Math.Max(l.B,c.Starts.Last()+.17));
            if(c.Starts.Last()>l.B-.08)stop=Release(levels,c.Starts.Last(),Math.Min(next,c.Starts.Last()+Math.Max(.4,l.B-c.Old.Last())));
            stop=Math.Min(next,Math.Max(c.Starts.Last()+.07,stop));
            if(stop<=c.Starts.Last())continue;
            for(int j=0;j<c.Old.Length;j++)if(song.ParagraphTimes!=null){
                int pos=Array.IndexOf(breaks,Math.Round(c.Old[j],5));
                if(pos>=0)song.ParagraphTimes[pos]=Math.Round(c.Starts[j],5);
            }
            l.A=c.Starts[0];l.B=stop;
            l.Marks=c.Starts.Select(t=>(t-l.A)/(l.B-l.A)).ToArray();
            l.Releases=c.Starts.Select((t,j)=>(Release(levels,t,j+1<c.Starts.Length?c.Starts[j+1]:stop)-l.A)/(stop-l.A)).ToArray();
            changes++;
        }
        return changes;
    }
    internal static float[] ReadScores(Project song,string path,bool he,CancellationToken cancel){
        int width=Alphabet(he).Length;
        float[] scores;
        try{
            using(var file=File.OpenRead(path)){
                if(file.Length%(4*width)!=0||Math.Abs(file.Length/(4*width)*.02-song.Duration)>.18)return null;
                scores=new float[file.Length/4];
                using(var reader=new BinaryReader(file)){
                    for(int i=0;i<scores.Length;i+=width){
                        if(i%4096==0)cancel.ThrowIfCancellationRequested();
                        double top=double.NegativeInfinity,sum=0;
                        for(int j=i;j<i+width;j++){
                            scores[j]=reader.ReadSingle();
                            top=Math.Max(top,scores[j]);
                        }
                        for(int j=i;j<i+width;j++)sum+=Math.Exp(scores[j]-top);
                        double norm=top+Math.Log(sum);
                        if(double.IsNaN(norm)||double.IsInfinity(norm))return null;
                        for(int j=i;j<i+width;j++)scores[j]-=(float)norm;
                    }
                }
            }
        }catch(IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
        return scores;
    }
    internal static int TimePhrases(Project song,string lang,string path,double[] levels,CancellationToken cancel,Dictionary<double,Line> detached=null,Peak[] peaks=null){
        string code=Language(song.Lines,lang);
        if(song.Duration>1200||code==null||!File.Exists(path))return 0;
        bool he=code=="he";
        if(he&&detached!=null)return 0;
        var scores=ReadScores(song,path,he,cancel);
        if(scores==null)return 0;
        if(he)return ReviewTiming(song,scores,levels,true,cancel);
        var learnedRows=new HashSet<Line>();
        int hookCount=detached==null?LearnHooks(song,levels,false,cancel,learnedRows):0;
        var samples=new List<Phrase>();
        foreach(var line in song.Lines){
            cancel.ThrowIfCancellationRequested();
            if(learnedRows.Contains(line)||!line.EstimatedMarks||Protected(song,line)||String.IsNullOrWhiteSpace(line.Text))continue;
            var sample=TimePhrase(line,scores);
            if(sample!=null)samples.Add(sample);
        }
        int changed=hookCount;
        var envelope=levels.Select(v=>Math.Log(.005+v)).ToArray();
        var updates=new Dictionary<Line,double[]>();
        foreach(var group in samples.GroupBy(s=>s.Key)){
            var examples=group.ToArray();
            foreach(var sample in examples){
                cancel.ThrowIfCancellationRequested();
                var times=(double[])sample.Times.Clone();
                bool learned=examples.Length>1&&examples.Length<=16&&LearnRepeat(sample,examples,envelope,times);
                if(!sample.Reliable&&!learned)continue;
                var row=sample.Row;
                if(detached!=null){
                    // Calibration works on a snapshot and checks for user edits before committing.
                    row=new Line(row.A,row.B,row.Text){Marks=row.Marks,Releases=row.Releases};
                    detached[row.A]=row;
                }
                if(sample.Reliable&&song.LyricSource!="Imported LRC"&&row.Check=="Synced"){
                    double start=Entrance(levels,row.A,sample.First);
                    if(start+.10<times[1])times[0]=start;
                }
                updates.Add(row,times);
            }
        }
        foreach(var update in updates)
            if(StorePhrase(update.Key,update.Value,levels,detached==null?song.ParagraphTimes:null))changed++;
        if(detached==null)changed+=RegularRepeats(samples,levels,song.ParagraphTimes);
        if(detached==null){
            int corrected=ReviewTiming(song,scores,levels,false,cancel,learnedRows);
            if(corrected>0)song.Report+=" Rechecked "+corrected+" lines against neighboring vocals.";
            changed+=corrected;
        }
        if(detached==null&&changed>0)song.Report+=" Matched word timing to the vocal in "+changed+" phrases.";
        if(detached==null&&peaks!=null){
            int repaired=RepairEarlyStarts(song,levels,peaks,scores);
            if(repaired>0)song.Report+=" Corrected early starts in "+repaired+" phrases.";
            changed+=repaired;
        }
        return changed;
    }
    // A previous alignment can have stored a release for every word, even
    // when each release is simply the next onset. Protect actual rests only.
    static bool HasRests(Line l){
        if(l.Releases==null)return false;
        if(l.Releases.Length!=l.Marks.Length)return true;
        for(int i=0;i<l.Marks.Length;i++)
            if(l.Releases[i]<(i+1<l.Marks.Length?l.Marks[i+1]:1)-.00001)return true;
        return false;
    }
    // Compare log vocal envelopes independently of the speech recognizer.
    // Allow a few frames of residual jitter between different performances.
    static double RepeatFit(double[] energy,double first,double second,double duration){
        int x=(int)Math.Round(first*50),y=(int)Math.Round(second*50),n=(int)Math.Round(duration*50);
        if(n<40||n>300||x<0||x+n>energy.Length)return 0;
        double best=0;
        for(int j=y-4;j<=y+4;j++)if(j>=0&&j+n<=energy.Length)
            best=Math.Max(best,Similarity(energy,x,j,n));
        return best;
    }
    // The recognizer can repeat the same error twice. Prefer an unsqueezed
    // example with matching anchors on both sides and a local vocal attack.
    static bool ExpandPair(CueEvidence row,CueEvidence[] copies,Peak[] local,double[] energy,double[] times){
        int n=times.Length;
        if(n<5||copies.Length<2||copies.Length>24)return false;
        for(int i=2;i+1<n;i++){
            if(row.Keys[i].Length<3||times[i+1]-times[i]>.12||times[i]-times[i-1]<.26)continue;
            foreach(var other in copies){
                if(other==row)continue;
                double shift=times[0]-other.Old[0];
                var peer=other.Old.Select(v=>v+shift).ToArray();
                if(Math.Abs(peer[1]-times[1])>.085||Math.Abs(peer[i+1]-times[i+1])>.085||
                   Math.Abs(other.Line.B+shift-row.Line.B)>.15||peer[i+1]-peer[i]<.32||
                   peer[i]<times[i]-.85||peer[i]>times[i]-.20||
                   peer[i]-peer[i-1]<.095||peer[i-1]<times[i-2]+.095||Math.Abs(peer[i-1]-times[i-1])>.5)continue;
                var hit=local.OrderBy(p=>Math.Abs(p.Time-.08-peer[i])).FirstOrDefault();
                if(hit==null||Math.Abs(hit.Time-.08-peer[i])>.085||
                   local.Any(p=>p.Letter==row.Keys[i][0]&&Math.Abs(p.Time-.08-times[i])<.065)||
                   RepeatFit(energy,other.Line.A,row.Line.A,row.Line.B-row.Line.A)<.66)continue;
                double attack=Math.Round(hit.Time-.08,2);
                if(attack<peer[i-1]+.085||attack>times[i+1]-.18)continue;
                times[i-1]=peer[i-1];times[i]=attack;
                return true;
            }
        }
        return false;
    }
    // When the previous line swallowed a pickup, two separate renditions
    // must agree on the boundary and on the surrounding vocal rhythm.
    static int RestorePickups(Project song,double[] levels,double[] energy,Peak[] peaks,CancellationToken cancel){
        var rows=song.Lines.Select(l=>Observe(song,l,false)).ToArray();
        var groups=Enumerable.Range(1,Math.Max(0,rows.Length-1)).Where(i=>rows[i]!=null&&rows[i-1]!=null&&
            rows[i].CanMove&&rows[i-1].CanMove&&rows[i].Line.EstimatedMarks&&rows[i-1].Line.EstimatedMarks&&
            !HasRests(rows[i].Line)&&!HasRests(rows[i-1].Line)&&Math.Abs(rows[i-1].Line.B-rows[i].Line.A)<.005&&
            rows[i].Keys.Length>=3&&rows[i-1].Keys.Length>=2)
            .GroupBy(i=>String.Join(" ",rows[i-1].Keys)+"|"+String.Join(" ",rows[i].Keys));
        int changes=0;
        foreach(var group in groups){
            var ids=group.ToArray();if(ids.Length<3||ids.Length>24)continue;
            foreach(int i in ids){
                cancel.ThrowIfCancellationRequested();
                var c=rows[i];var prev=rows[i-1];var l=c.Line;
                if(prev.Line.B-prev.Old.Last()<.62||c.Old[1]-l.A>.23||
                   peaks.Any(p=>p.Letter==c.Keys[0][0]&&p.Confidence>.55&&Math.Abs(p.Time-.08-l.A)<.07))continue;
                var votes=new List<double>();
                foreach(int j in ids){
                    var other=rows[j];double delta=l.B-other.Line.B,start=other.Line.A+delta;
                    if(j==i||l.A-start<.28||l.A-start>.8||start-prev.Old.Last()<.2||
                       Math.Abs(rows[j-1].Old.Last()+delta-prev.Old.Last())>.09||
                       Math.Abs(other.Old.Last()+delta-c.Old.Last())>.09||
                       RepeatFit(energy,other.Line.A,start,l.B-start)<.54)continue;
                    votes.Add(start);
                }
                if(votes.Count<2||votes.Max()-votes.Min()>.12)continue;
                var times=(double[])c.Old.Clone();times[0]=votes.Average();
                if(!StorePhrase(l,times,levels,song.ParagraphTimes))continue;
                var prior=prev.Line;
                prior.Marks=prev.Old.Select(t=>(t-prior.A)/(l.A-prior.A)).ToArray();
                prior.B=l.A;prior.Releases=null;
                changes++;
            }
        }
        return changes;
    }

    // A noisy return from an instrumental can split the opening syllables
    // into separate recognition tokens. Keep every later word anchored.
    static int RestoreAfterBreaks(Project song,double[] levels,Peak[] peaks,CancellationToken cancel){
        int changed=0;
        for(int i=1;i<song.Lines.Count;i++){
            var line=song.Lines[i];
            if(line.A-song.Lines[i-1].B<1||!line.EstimatedMarks)continue;
            cancel.ThrowIfCancellationRequested();
            var row=Observe(song,line,false);
            if(row==null||!row.CanMove||row.Keys.Length<3||HasRests(line))continue;
            string first=row.Keys[0];
            double second=row.Old[1];
            if(first.Length<4||second-line.A>.52||first[0]==first[1])continue;
            var local=peaks.Where(p=>p.Time>=line.A-.70&&p.Time<=second+.16).ToArray();
            if(local.Any(p=>p.Letter==first[0]&&p.Confidence>=.4&&Math.Abs(p.Time-line.A-.06)<.14)||
               !local.Any(p=>p.Letter==first.Last()&&p.Confidence>=.55&&p.Time>line.A&&p.Time<second+.02)||
               !local.Any(p=>p.Letter==row.Keys[1][0]&&p.Confidence>=.30&&Math.Abs(p.Time-second-.07)<.08))continue;
            for(int j=local.Length-2;j>=0;j--){
                var a=local[j];var b=local[j+1];
                if(a.Letter!=first[0]||b.Letter!=first[1]||a.Confidence<.55||b.Confidence<.5||
                    b.Time-a.Time>.16||b.Time>line.A-.12||second-a.Time>1.05)continue;
                // Find a sustained attack close to the consonant pair. A
                // beat by itself, a breath or a constant bed cannot trigger it.
                int frame=(int)Math.Floor(a.Time*50),end=(int)Math.Ceiling(second*50);
                if(frame<6||end>levels.Length)continue;
                for(int k=frame-3;k<=frame+1&&k+3<end;k++){
                    double floor=Math.Max(levels[k-2],levels[k-1]);
                    double attack=Math.Min(levels[k],Math.Min(levels[k+1],levels[k+2]));
                    if(attack<.012||attack<floor*1.55||levels[k+3]<attack*.5)continue;
                    if(levels.Skip(k).Take(end-k).Count(v=>v>attack*.25)<.75*(end-k))continue;
                    MoveOpening(row,k*.02,second,song.ParagraphTimes);
                    changed++;
                    break;
                }
                break;
            }
        }
        return changed;
    }

    // Echoes before a refrain can get counted as part of its first word.
    // Match the opening even when the next line break differs between verses.
    static int TrimFalseStarts(CueEvidence[] rows,double[] levels,Peak[] peaks,double[] paragraphs,CancellationToken cancel){
        int changed=0;
        foreach(var group in rows.GroupBy(r=>String.Join(" ",r.Keys.Take(3)))){
            var repeats=group.ToArray();
            if(repeats.Length<3||repeats.Length>24)continue;
            foreach(var row in repeats){
                cancel.ThrowIfCancellationRequested();
                double first=row.Old[0],second=row.Old[1],length=second-first;
                string word=row.Keys[0];
                if(length<1.1||length>3||word.Length<2||word.Length>6)continue;
                // Use only original short renditions as witnesses. Anchor the
                // estimate on words two and three, never on the suspect cue.
                var votes=repeats.Where(r=>r!=row&&r.Old[1]-r.Old[0]>=.14&&r.Old[1]-r.Old[0]<=.55&&
                    Math.Abs((r.Old[2]-r.Old[1])-(row.Old[2]-second))<=.13)
                    .Select(r=>second-(r.Old[1]-r.Old[0])).ToArray();
                if(votes.Length<2||votes.Max()-votes.Min()>.15)continue;
                double target=votes.Average();
                if(target-first<.65)continue;
                var local=peaks.Where(p=>p.Time>=first-.06&&p.Time<=second+.11&&p.Confidence>=.35).ToArray();
                if(local.Any(p=>p.Letter==word[0]&&p.Time<target-.15)||
                   !local.Any(p=>p.Letter==word.Last()&&p.Time>target+.05&&p.Time<=second+.06)||
                   !local.Any(p=>p.Letter=='|'&&Math.Abs(p.Time-second)<.11))continue;
                // Demand a distinct new attack after at least two low frames.
                // This protects genuinely sustained first notes.
                int center=(int)Math.Round(target*50),best=-1;
                for(int k=Math.Max(2,center-6);k<=center+6&&k+3<levels.Length;k++){
                    if(k*.02>second-.12)break;
                    double floor=Math.Max(levels[k-2],levels[k-1]);
                    double attack=Math.Min(levels[k],Math.Min(levels[k+1],levels[k+2]));
                    if(attack<.012||attack<floor*2.25||levels[k+3]<attack*.45)continue;
                    if(best<0||Math.Abs(k-center)<Math.Abs(best-center))best=k;
                }
                if(best<0)continue;
                MoveOpening(row,best*.02,second,paragraphs);
                changed++;
            }
        }
        return changed;
    }

    // A short pickup can be merged with the next word by the recognizer,
    // leaving a single syllable stretched over a nearly silent introduction.
    static bool QuietIntro(Project song,double[] levels,Peak[] peaks){
        if(song.Lines.Count==0)return false;
        var row=Observe(song,song.Lines[0],false);
        if(row==null||!row.CanMove||!row.Line.EstimatedMarks||HasRests(row.Line)||
           row.Keys.Length<4||row.Keys[0].Length>6)return false;
        var t=row.Old;
        if(t[1]-t[0]<3||t[2]-t[1]>.45)return false;
        int first=(int)Math.Floor(t[0]*50),second=(int)Math.Round(t[1]*50);
        if(first<0||second+10>levels.Length)return false;
        double high=levels.Skip(second).Take(10).Max();
        if(high<.025)return false;
        int attack=second-20;
        while(attack<second&&levels[attack]<high*.04)attack++;
        if(second-attack<5||second-attack>16||levels.Skip(first).Take(attack-first).Max()>high*.04||
           levels.Skip(attack).Take(second-attack+1).Count(v=>v>=high*.18)<3)return false;
        // Require letter evidence for the next word and another independent
        // anchor. A quiet solo or a long sung note must not be cut.
        var hits=peaks.Where(p=>p.Confidence>=.35&&Char.IsLetter(p.Letter)&&p.Time>=t[0]&&p.Time<t[3]+.28).ToArray();
        if(hits.Any(p=>p.Time<attack*.02-.08&&p.Confidence>=.65)||
           !hits.Any(p=>p.Letter==row.Keys[1][0]&&Math.Abs(p.Time-t[1]-.07)<.10)||
           !hits.Any(p=>p.Letter==row.Keys[3][0]&&Math.Abs(p.Time-t[3]-.07)<.10))return false;
        MoveOpening(row,attack*.02,t[1],song.ParagraphTimes);
        return true;
    }
    // If a short word has stolen most of the last syllable, look for two
    // local word breaks agreeing with a separately timed repeat.
    static void RestoreLastPair(CueEvidence row,CueEvidence[] copies,Peak[] peaks,double[] times){
        int last=times.Length-1;
        if(last<3||copies.Length<2||copies.Length>24||row.Line.B-times[last]>.46||
           times[last]-times[last-1]<.75||row.Keys[last].Length<4)return;
        foreach(var other in copies){
            if(other==row||other.Line.B-other.Old[last]<.85)continue;
            double shift=times[0]-other.Old[0];
            if(Math.Abs(row.Line.B-other.Line.B-shift)>.15||
               Enumerable.Range(1,last-2).Any(i=>Math.Abs(times[i]-other.Old[i]-shift)>.1))continue;
            double a=other.Old[last-1]+shift,b=other.Old[last]+shift;
            if(a<=times[last-2]+.12||b-a<.14||b-a>.55||Math.Abs(times[last-1]-b)>.12||
               a>=times[last-1]-.15||b>=times[last]-.4)continue;
            var breaks=peaks.Where(p=>p.Letter=='|'&&p.Confidence>.45&&p.Time>a-.1&&p.Time<b+.1).ToArray();
            if(breaks.Length!=2||Math.Abs(breaks[0].Time-a)>.1||Math.Abs(breaks[1].Time-b)>.1||
               breaks[0].Time<times[last-2]+.12||breaks[1].Time-breaks[0].Time<.14)continue;
            times[last-1]=breaks[0].Time-.0125;times[last]=breaks[1].Time-.0125;
            return;
        }
    }
    // Correct isolated timing outliers only if the local vocal supports the
    // rhythm of another rendition. Do not copy a chorus's entire timing.
    internal static int CheckVocalEdges(Project song,double[] levels,Peak[] peaks,CancellationToken cancel){
        if(levels==null||peaks==null||peaks.Length==0||song.LyricSource=="Imported LRC"||
            Language(song.Lines,"auto")!="en"||song.Lines.Count>700)return 0;
        var energy=levels.Select(v=>Math.Log(.005+v)).ToArray();
        int pickups=QuietIntro(song,levels,peaks)?1:0;
        pickups+=RestorePickups(song,levels,energy,peaks,cancel);
        pickups+=RestoreAfterBreaks(song,levels,peaks,cancel);
        var rows=song.Lines.Select(l=>Observe(song,l,false)).Where(c=>c!=null&&c.CanMove&&
            c.Line.EstimatedMarks&&c.Keys.Length>=3&&!HasRests(c.Line)).ToArray();
        int trimmed=TrimFalseStarts(rows,levels,peaks,song.ParagraphTimes,cancel);
        if(trimmed>0)foreach(var row in rows)row.Old[0]=row.Line.A;
        var starts=peaks.Where((p,i)=>char.IsLetter(p.Letter)&&p.Confidence>=.30&&
            (i==0||peaks[i-1].Letter=='|'||p.Time-peaks[i-1].Time>.32)).ToArray();
        int changed=0;
        foreach(var group in rows.GroupBy(r=>String.Join(" ",r.Keys))){
            var copies=group.Take(25).ToArray();
            foreach(var row in group){
                cancel.ThrowIfCancellationRequested();
                var t=row.Old;var l=row.Line;
                int n=t.Length;
                var local=starts.Where(p=>p.Time>=l.A-.04&&p.Time<l.B).ToArray();
                var offsets=new List<double[]>();
                if(copies.Length>=2&&copies.Length<=24&&n>=4)foreach(var other in copies){
                    if(other==row)continue;
                    var shifts=t.Select((x,i)=>x-other.Old[i]).OrderBy(x=>x).ToArray();
                    double shift=shifts[n/2];
                    if(shifts.Count(x=>Math.Abs(x-shift)<.075)>=Math.Max(3,n*.65))
                        offsets.Add(other.Old.Select(x=>x+shift).ToArray());
                }
                var times=(double[])t.Clone();
                for(int i=0;i<n;i++){
                    var votes=offsets.Select(o=>o[i]).OrderBy(x=>x).ToArray();
                    if(votes.Length==0)continue;
                    double target=votes[votes.Length/2];
                    if(Math.Abs(target-t[i])<.14||Math.Abs(target-t[i])>.55||
                       votes.Count(v=>Math.Abs(v-target)<.075)*2<=votes.Length)continue;
                    // A consonant already at the cue outweighs the repeated rhythm.
                    if(local.Any(p=>p.Letter==row.Keys[i][0]&&Math.Abs(p.Time-.08-t[i])<.07))continue;
                    var hit=local.OrderBy(p=>Math.Abs(p.Time-.08-target)).FirstOrDefault();
                    if(hit==null||Math.Abs(hit.Time-.08-target)>(votes.Length>=4?.13:.085)||
                       (hit.Letter!=row.Keys[i][0]&&votes.Length<2))continue;
                    double at=Math.Round(hit.Time-.08,2);
                    if(at<(i==0?l.A:times[i-1]+.10)||at>(i+1<n?t[i+1]:l.B)-.10)continue;
                    times[i]=at;
                }
                // Two short connector words can be squeezed into the previous
                // syllable. Require consecutive matching vocal boundaries.
                for(int j=2;j+2<n;j++){
                    if(t[j+1]-t[j]>.105||t[j+2]-t[j+1]<.58||row.Keys[j].Length>3||row.Keys[j+1].Length>3)continue;
                    int h=Array.FindIndex(local,p=>p.Time>=t[j]+.19&&p.Time<t[j]+.45&&p.Letter==row.Keys[j][0]);
                    if(h<0||h+1>=local.Length||
                        local[h+1].Time-local[h].Time<.16||local[h+1].Time-local[h].Time>.36||
                        local[h+1].Time>times[j+2]-.08||local[h].Time<times[j-1]+.18)continue;
                    // An unstressed vowel is ambiguous. Require the closing
                    // consonant as well when accepting a different vowel.
                    var key=row.Keys[j+1];
                    if(local[h+1].Letter!=key[0]&&!(key.Length==2&&"AEIOU".Contains(key[0])&&
                        "AEIOU".Contains(local[h+1].Letter)&&!"AEIOU".Contains(key[1])&&
                        peaks.Any(p=>p.Time>local[h+1].Time&&p.Time<local[h+1].Time+.14&&
                            p.Letter==key[1]&&p.Confidence>=.45)))continue;
                    times[j]=Math.Round(local[h].Time-.08,2);
                    times[j+1]=Math.Round(local[h+1].Time-.08,2);
                }
                ExpandPair(row,copies,local,energy,times);
                RestoreLastPair(row,copies,peaks,times);
                bool moved=!times.SequenceEqual(t)&&StorePhrase(l,times,levels,song.ParagraphTimes);
                // A sustained low residual after the last phoneme can be
                // louder than the usual silence gate on separated vocals.
                int a=(int)Math.Ceiling(times[n-1]*50),b=(int)Math.Floor(l.B*50);
                if(a>=0&&b<=levels.Length&&b-a>=42&&b-a<=180&&!HasRests(l)){
                    double high=0;
                    for(int j=a;j+4<b;j++){
                        double sustained=levels[j];
                        for(int f=1;f<5;f++)sustained=Math.Min(sustained,levels[j+f]);
                        high=Math.Max(high,sustained);
                    }
                    int k=b;
                    while(k>a&&levels[k-1]<Math.Min(.05,high*.25))k--;
                    if(high>.05&&b-k>=19&&k>=a+10&&
                        levels.Skip(k).Take(b-k).Average()<high*.16&&
                        peaks.Any(p=>char.IsLetter(p.Letter)&&p.Time>=times[n-1]&&p.Time<k*.02)&&
                        !peaks.Any(p=>char.IsLetter(p.Letter)&&p.Time>k*.02+.10&&p.Time<l.B)){
                        double end=k*.02+.10;
                        l.Marks=l.Marks.Select(m=>m*(l.B-l.A)/(end-l.A)).ToArray();
                        l.B=end;l.Releases=null;moved=true;
                    }
                }
                if(moved)changed++;
            }
        }
        return changed+pickups+trimmed+HeldEntrances(song,levels,peaks);
    }
    // The recognizer can miss a vowel already sounding at the start of a file,
    // or attach a long introductory vowel to the short word that follows it.
    static int HeldEntrances(Project song,double[] levels,Peak[] peaks){
        int count=0;
        foreach(var line in song.Lines){
            if(!line.EstimatedMarks||line.Marks==null||line.Marks.Length<3)continue;
            var row=Observe(song,line,false);
            if(row==null||!row.CanMove)continue;
            var t=row.Old;
            if(line==song.Lines[0]&&t[0]>=.35&&t[0]<=1.2&&t[1]-t[0]>=2&&levels.Length>=90){
                int end=(int)Math.Round(t[0]*50);
                double gate=Math.Max(.025,levels.Skip(end).Take(25).Average()*.36);
                int onset=Array.FindIndex(levels,0,8,v=>v>=gate);
                if(onset>=0&&levels.Skip(onset).Take(end-onset+10).Count(v=>v<gate)<=2&&
                    !peaks.Any(p=>p.Time<t[0]&&p.Letter=='|'&&p.Confidence>.6))
                    t[0]=Math.Max(0,onset-2)*.02;
            }
            if((row.Keys[0]=="OH"||row.Keys[0]=="OOH"||row.Keys[0]=="AH")&&
                row.Keys[1].Length<=3&&t[1]-t[0]<1&&t[2]-t[1]>2.5&&t[2]-t[0]<8){
                // Demand a late vowel followed by an explicit word boundary,
                // then evidence for the next attack near the third cue.
                var boundary=peaks.FirstOrDefault(p=>p.Letter=='|'&&p.Confidence>.65&&
                    p.Time>=t[2]-.85&&p.Time<=t[2]-.2);
                if(boundary!=null&&peaks.Any(p=>p.Time>boundary.Time-.62&&p.Time<boundary.Time&&
                    p.Confidence>.4&&p.Letter==row.Keys[0][0])&&
                    peaks.Any(p=>Math.Abs(p.Time-t[2])<.18&&char.IsLetter(p.Letter)&&p.Confidence>.35))
                    t[1]=Math.Round(boundary.Time+.04,2);
            }
            if((line.A!=t[0]||t[1]!=row.Starts[1])&&StorePhrase(line,t,levels,song.ParagraphTimes))count++;
        }
        return count;
    }
    // Learn only from independent anchors before the network touches the
    // timing. Keep the first cue, edited lyrics and reliable consonants fixed.
    internal static int NeuralTiming(Project p,double[] levels,Peak[] peaks,double[] weights,out OnsetNet.Track examples){
        examples=null;
        if(levels==null||levels.Length==0||peaks==null||peaks.Length==0||p.LyricSource=="Editor")return 0;
        var anchors=new List<double>();
        var evidence=peaks.Where(v=>v.Confidence>=.72&&Char.IsLetter(v.Letter)).ToLookup(v=>(int)(v.Time*10));
        var x=OnsetNet.Encode(levels);
        var hidden=new double[OnsetNet.Hidden];
        int changed=0;
        foreach(var l in p.Lines){
            if(l.Marks==null||l.Marks.Length<2||String.IsNullOrWhiteSpace(l.Text)||Lyrics.NonLexical(l.Text))continue;
            var words=Regex.Split(VoiceRoom.SingerCredits.CleanLine(l.Text),@"\s+");
            if(!Timing.Valid(l,words.Length))continue;
            var ts=l.Marks.Select(m=>l.A+m*(l.B-l.A)).ToArray();
            bool moved=false;
            for(int i=0;i<ts.Length;i++){
                double t=ts[i];
                string key=VoiceRoom.SingerCredits.Key(words[i]).ToUpperInvariant();
                if(key.Length==0)continue;
                int bin=(int)(t*10);
                if(Enumerable.Range(bin-1,4).Any(j=>evidence[j].Any(v=>v.Letter==key[0]&&Math.Abs(v.Time-t-.055)<.075))){
                    anchors.Add(t);continue;
                }
                if(weights==null||i==0||!l.EstimatedMarks||Protected(p,l)||p.LyricSource=="Imported LRC")continue;
                int at=(int)Math.Round(t*50);
                int d=OnsetNet.Predict(weights,x,at,hidden);
                double next=i+1<ts.Length?ts[i+1]:l.B;
                if(d==0||t+d*.02<ts[i-1]+.12||t+d*.02>next-.12)continue;
                double adjusted=t+d*.02;
                if(l.Releases!=null){
                    if(l.Releases.Length!=ts.Length||Math.Abs(l.Releases[i-1]-l.Marks[i])>.001||
                        l.A+l.Releases[i]*(l.B-l.A)<adjusted+.09)continue;
                    l.Releases[i-1]=(adjusted-l.A)/(l.B-l.A);
                }
                if(p.ParagraphTimes!=null){
                    int index=Array.IndexOf(p.ParagraphTimes,Math.Round(t,5));
                    if(index>=0)p.ParagraphTimes[index]=Math.Round(adjusted,5);
                }
                ts[i]=adjusted;
                l.Marks[i]=(adjusted-l.A)/(l.B-l.A);
                moved=true;
            }
            if(moved)changed++;
        }
        examples=OnsetNet.Extract(p,levels,anchors);
        return changed;
    }
    // Keep all later cues and releases at their exact positions, including rests.
    static void MoveOpening(CueEvidence row,double start,double second,double[] paragraphs){
        var line=row.Line;
        double oldStart=line.A,oldSpan=line.B-oldStart,span=line.B-start;
        if(paragraphs!=null)for(int i=0;i<paragraphs.Length;i++){
            if(Math.Abs(paragraphs[i]-oldStart)<.00001)paragraphs[i]=Math.Round(start,5);
            else if(Math.Abs(paragraphs[i]-row.Old[1])<.00001)paragraphs[i]=Math.Round(second,5);
        }
        line.A=start;
        line.Marks=row.Old.Select((t,i)=>i==0?0:((i==1?second:t)-start)/span).ToArray();
        if(line.Releases!=null)line.Releases=line.Releases.Select((r,i)=>
            i<2?line.Marks[i+1]:Math.Min(1,(oldStart+r*oldSpan-start)/span)).ToArray();
    }
    // A short first word can get stretched across a rest, leaving the second
    // cue on the actual vocal attack. Require a later, independent word
    // boundary and two matching letters before moving either cue.
    internal static int RepairEarlyStarts(Project song,double[] levels,Peak[] peaks,float[] scores=null){
        if(peaks==null||levels==null||(song.LyricSource!="Suno lyrics"&&song.LyricSource!="Pasted lyrics"))return 0;
        var rows=song.Lines.Select(l=>Observe(song,l,false)).Where(c=>c!=null&&c.CanMove&&
            c.Keys.Length>=4&&c.Keys[0].Length<=5&&c.Keys[1].Length>=2&&c.Old[1]-c.Old[0]>=3).ToList();
        int changed=0;
        foreach(var row in rows){
            var t=row.Old;
            if(t[1]-row.Line.A<3||t[2]-t[1]<.32||t[2]-t[1]>1.8)continue;
            int at=(int)Math.Round(t[1]*50);
            if(at<36||at+12>=levels.Length)continue;
            double high=levels.Skip(at).Take(12).Max();
            if(high<.012||levels.Skip(at-36).Take(28).Max()>high*.18)continue;
            if(scores!=null&&QuietPickup(row,levels,peaks,scores,at,song.ParagraphTimes)){
                changed++;
                continue;
            }
            if(t[2]-t[1]<.65)continue;
            int attack=at-8;
            while(attack<=at+5&&levels[attack]<high*.24)attack++;
            if(attack>at+5)continue;
            double start=attack*.02;
            var hits=peaks.Where(p=>p.Time>=start&&p.Time<t[2]&&p.Confidence>=.35).ToArray();
            int k=Array.FindIndex(hits,p=>p.Letter=='|'&&p.Time>=start+.18&&p.Time<t[2]-.12);
            if(k<1||k+2>=hits.Length||hits[k+1].Letter!=row.Keys[1][0]||hits[k+2].Letter!=row.Keys[1][1]||
                hits[k+2].Time-hits[k].Time>.25)continue;
            var vowel=hits.Take(k).LastOrDefault(p=>row.Keys[0].Contains(p.Letter)&&"AEIOUY".Contains(p.Letter));
            if(vowel==null)continue;
            double second=hits[k].Time;
            MoveOpening(row,start,second,song.ParagraphTimes);
            changed++;
            // A repeat can have harmonies filling the rest. Only transfer the
            // correction if its later words and the opening vowel agree.
            foreach(var copy in rows){
                if(copy==row||copy.Keys.Length<7||!copy.Keys.SequenceEqual(row.Keys)||copy.Line.A!=copy.Old[0])continue;
                var offsets=copy.Old.Skip(2).Select((time,i)=>time-t[i+2]).OrderBy(x=>x).ToArray();
                double delta=offsets[offsets.Length/2];
                if(offsets.Count(x=>Math.Abs(x-delta)<.16)<offsets.Length*.8||
                    start+delta<copy.Old[1]-.12||start+delta<copy.Line.A+2||
                    second+delta>copy.Old[2]-.1||
                    !peaks.Any(p=>p.Letter==vowel.Letter&&p.Confidence>=.35&&Math.Abs(p.Time-vowel.Time-delta)<.12))continue;
                MoveOpening(copy,start+delta,second+delta,song.ParagraphTimes);
                changed++;
            }
        }
        return changed;
    }
    // A brief pickup can lose every frame to CTC blank. Accept secondary
    // letter scores only between a fresh attack and a confirmed next word.
    static bool QuietPickup(CueEvidence row,double[] levels,Peak[] peaks,float[] scores,int at,double[] paragraphs){
        var first=row.Keys[0];var next=row.Keys[1];
        if(first.Length<2)return false;
        var hits=peaks.Where(p=>p.Time>=row.Old[1]-.08&&p.Time<Math.Min(row.Old[1]+.32,row.Old[2])&&
            p.Confidence>=.35&&Char.IsLetter(p.Letter)).Take(2).ToArray();
        if(hits.Length!=2||hits[0].Letter!=next[0]||hits[1].Letter!=next[1]||hits[1].Time-hits[0].Time>.22)return false;
        int end=(int)Math.Floor(hits[0].Time*50),width=English.Length;
        if(end>=scores.Length/width||end>=levels.Length||end<=at-4)return false;
        double crest=levels.Skip(at-8).Take(end-at+8).Max();
        if(crest<.012||levels.Skip(at-36).Take(28).Max()>crest*.16)return false;
        int onset=at-8;
        while(onset<end&&levels[onset]<crest*.12)onset++;
        if(end-onset<5||end-onset>15)return false;
        int boundary=end-1;
        for(int i=Math.Max(onset+4,end-5);i<end;i++)
            if(scores[i*width+English.IndexOf('|')]>scores[boundary*width+English.IndexOf('|')])boundary=i;
        if(scores[boundary*width+English.IndexOf('|')]<-3.0)return false;
        int frame=onset,matched=0;bool vowel=false;
        foreach(char c in first){
            int index=English.IndexOf(c),i=frame;
            while(i<boundary&&scores[i*width+index]<-3.2)i++;
            if(i==boundary){if(matched==0)return false;continue;}
            matched++;frame=i+1;
            vowel|="AEIOU".Contains(c);
        }
        if(!vowel||matched<Math.Max(2,first.Length-1))return false;
        MoveOpening(row,onset*.02,boundary*.02+.0125,paragraphs);
        return true;
    }
    // A high intro can be decoded as the initial consonant, well before
    // the lead enters. Check for a new low register at the first vowel.
    // 40 ms Hann windows at 16 kHz, bins 4..9 cover 100..225 Hz.
    static double LowRegister(byte[] pcm,int offset){
        double total=0,low=0;
        var frame=new double[640];
        for(int i=0;i<frame.Length;i++){
            double v=BitConverter.ToInt16(pcm,offset+2*i)*(.5-.5*Math.Cos(2*Math.PI*i/639));
            frame[i]=v;total+=v*v;
        }
        if(total<240*Math.Pow(32768*.005,2))return -1;
        for(int bin=4;bin<=9;bin++){
            double k=2*Math.Cos(2*Math.PI*bin/640),a=0,b=0;
            foreach(double sample in frame){double v=sample+k*a-b;b=a;a=v;}
            low+=a*a+b*b-k*a*b;
        }
        return low/(320*total);
    }
    static bool RegisterChange(string raw,double vowel){
        if(!File.Exists(raw)||vowel<.4)return false;
        try{
            using(var file=File.OpenRead(raw)){
                file.Position=2*((long)Math.Round(vowel*16000)-5440);
                var pcm=new BinaryReader(file).ReadBytes(12*1280);
                if(pcm.Length!=12*1280)return false;
                for(int i=0;i<7;i++){
                    double before=LowRegister(pcm,i*1280);
                    if(before<0||before>.006)return false;
                }
                return Enumerable.Range(8,4).Count(i=>LowRegister(pcm,i*1280)>.035)>=3;
            }
        }catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }
    static bool DelayedLead(CueEvidence row,Peak[] peaks,string raw,double[] paragraphs){
        var t=row.Old;
        if(t.Length<3||t[1]-t[0]<.95||t[1]-t[0]>2.5||row.Keys[0].Length<3)return false;
        var hits=peaks.Where(p=>p.Time>=t[0]-.1&&p.Time<=t[1]+.17&&p.Letter!='|'&&p.Confidence>=.45).ToArray();
        const string vowels="AEIOU";
        if(hits.Length<4||hits[0].Letter!=row.Keys[0][0]||vowels.Contains(hits[0].Letter)||
            Math.Abs(hits[0].Time-t[0])>.16||hits[1].Time-hits[0].Time<.4||
            !vowels.Contains(hits[1].Letter)||hits[1].Confidence<.7||t[1]-hits[1].Time<.3||
            !hits.Any(h=>h.Letter==row.Keys[1][0]&&Math.Abs(h.Time-t[1])<.16)||
            !RegisterChange(raw,hits[1].Time))return false;
        MoveOpening(row,Math.Round(hits[1].Time-.05,2),t[1],paragraphs);
        return true;
    }
    // A spoken initial can steal the article before it. Require both
    // the nasal after the preceding word and a separate letter name.
    static bool BeforeInitials(CueEvidence row,Peak[] peaks,double[] paragraphs){
        var t=row.Old;
        if(t.Length!=3||row.Keys[1]!="AN"||t[1]-t[0]<.42||t[2]-t[1]>.24)return false;
        string last=Regex.Split(VoiceRoom.SingerCredits.CleanLine(row.Line.Text),@"\s+")[2];
        if(!Regex.IsMatch(last,@"^[FLMNSX][A-Z]{1,4}\b"))return false;
        var h=peaks.Where(p=>p.Time>t[0]&&p.Time<t[2]+.2&&p.Letter!='|'&&p.Confidence>.4).ToArray();
        for(int i=0;i+2<h.Length;i++){
            if(h[i].Letter!=row.Keys[0].TrimEnd('E').LastOrDefault()||!"AEI".Contains(h[i+1].Letter)||
               h[i+2].Letter!='N'||h[i+2].Time-h[i].Time>.18||h[i+2].Time>t[1]-.12)continue;
            int k=Array.FindIndex(h,i+3,p=>Math.Abs(p.Time-t[1]-.08)<.09&&"AE".Contains(p.Letter));
            if(k<0||k+1>=h.Length||h[k+1].Letter!=last[0]||h[k+1].Time-h[k].Time>.12)continue;
            double article=Math.Round(h[i+1].Time-.06,2);
            if(article<t[0]+.14||article>t[1]-.14)continue;
            if(paragraphs!=null)for(int j=0;j<paragraphs.Length;j++){
                if(Math.Abs(paragraphs[j]-t[1])<.00001)paragraphs[j]=article;
                else if(Math.Abs(paragraphs[j]-t[2])<.00001)paragraphs[j]=Math.Round(t[1],5);
            }
            row.Line.Marks[2]=row.Line.Marks[1];
            row.Line.Marks[1]=(article-t[0])/(row.Line.B-t[0]);
            row.Line.Releases=null;
            return true;
        }
        return false;
    }
    // Copied word templates miss tempo differences between a clean hook
    // and a faster, shouted version. Match a local trough to a decoded
    // boundary before a long word, with agreement across performances.
    static int ReviewArticles(Project song,Peak[] peaks,double[] levels){
        if(levels==null||song.Lines.Count>700)return 0;
        int changed=0;
        foreach(var group in song.Lines.Where(l=>l.Marks!=null&&l.Marks.Length==3&&l.EstimatedMarks)
            .GroupBy(l=>l.Text).Where(g=>g.Count()>=3)){
            var candidates=new Dictionary<CueEvidence,double>();
            foreach(var l in group){
                var row=Observe(song,l,false);
                if(row==null||!row.CanMove||HasRests(l)||row.Keys[1]!="A"||row.Keys[2].Length<5||
                    row.Old[1]-l.A<.48||row.Old[2]-l.A>1.45||l.B-row.Old[2]<.85)continue;
                int lo=Math.Max(3,(int)Math.Ceiling((l.A+.38)*50));
                int hi=Math.Min(levels.Length-4,(int)Math.Floor((row.Old[2]-.13)*50));
                if(hi<lo)continue;
                var gaps=peaks.Where(p=>p.Letter=='|'&&p.Confidence>.48&&p.Time>l.A+.35&&p.Time<row.Old[2]-.1).ToArray();
                int best=-1;double ratio=.67;
                for(int k=lo;k<=hi;k++){
                    if(!gaps.Any(p=>Math.Abs(p.Time-k*.02-.01)<.075))continue;
                    double r=levels[k]/(.00001+Math.Min(levels[k-3],levels[k+3]));
                    if(r<ratio){best=k;ratio=r;}
                }
                if(best>=0)candidates[row]=Math.Round(best*.02+.03,2);
            }
            if(candidates.Count<3)continue;
            foreach(var pair in candidates){
                var row=pair.Key;var l=row.Line;
                double article=Math.Round(l.A+.59*(pair.Value-l.A),2);
                if(song.ParagraphTimes!=null&&row.Old.Skip(1).Any(t=>song.ParagraphTimes.Any(b=>Math.Abs(b-t)<.001)))continue;
                l.Marks[1]=(article-l.A)/(l.B-l.A);
                l.Marks[2]=(pair.Value-l.A)/(l.B-l.A);
                l.Releases=null;changed++;
            }
        }
        return changed;
    }
    // A repeated vocal sample can be embedded in a longer line. When the
    // decoder stretches a short word into the following held note, borrow
    // the ending only if three successive waveform blocks match, including
    // polarity-inverted copies. A shared rhythm alone is not sufficient.
    static double SampleMatch(short[] pcm,int x,int y){
        const int size=12800;
        if(x<0||y<0||x+3*size>pcm.Length||y+3*size>pcm.Length)return 0;
        double weakest=1,sign=0;
        for(int k=0;k<3;k++,x+=size,y+=size){
            double xx=0,yy=0,xy=0;
            for(int j=0;j<size;j+=8){
                double a=pcm[x+j],b=pcm[y+j];xx+=a*a;yy+=b*b;xy+=a*b;
            }
            if(Math.Min(xx,yy)<1600*300*300)return 0;
            if(k==0)sign=Math.Sign(xy);
            weakest=Math.Min(weakest,sign*xy/Math.Sqrt(xx*yy));
            if(weakest<.45)return 0;
        }
        return weakest;
    }
    internal static int ReviewHeldSamples(Project song,double[] levels,string raw){
        if(levels==null||song.Lines.Count>700||song.LyricSource=="Imported LRC"||!File.Exists(raw))return 0;
        var rows=song.Lines.Select(l=>Observe(song,l,false)).Where(c=>c!=null&&c.CanMove&&
            c.Keys.Length>=5&&c.Line.B-c.Old[c.Keys.Length-5]>=2.5&&!HasRests(c.Line)).ToArray();
        int count=0;
        short[] pcm=null;
        foreach(var group in rows.GroupBy(c=>String.Join(" ",c.Keys.Skip(c.Keys.Length-5)))){
            var guides=group.Where(c=>{
                int j=c.Keys.Length-5;
                return c.Line.B-c.Old[j+4]>=1.1&&Enumerable.Range(j,4).All(i=>
                    c.Old[i+1]-c.Old[i]>=.18&&c.Old[i+1]-c.Old[i]<=.7);
            }).Take(8).ToArray();
            if(guides.Length==0)continue;
            foreach(var row in group){
                var t=row.Old;int j=t.Length-5;
                if(t[j+4]-t[j]<2.65||!Enumerable.Range(j,4).Any(i=>row.Keys[i].Length<=3&&t[i+1]-t[i]>1.3))continue;
                if(pcm==null){
                    try{
                        var info=new FileInfo(raw);
                        if(info.Length>16000L*2*1200||info.Length%2!=0)return 0;
                        var data=File.ReadAllBytes(raw);
                        pcm=new short[data.Length/2];Buffer.BlockCopy(data,0,pcm,0,pcm.Length*2);
                    }catch(IOException){return 0;}catch(UnauthorizedAccessException){return 0;}
                }
                double best=.48;double[] result=null;
                foreach(var guide in guides){
                    int k=guide.Keys.Length-5;
                    if(Math.Abs(guide.Old[k]-t[j])<2.5)continue;
                    for(int d=-16;d<=16;d++){
                        double start=t[j]+d*.01;
                        if(start<0||start+2.4>row.Line.B)continue;
                        double fit=SampleMatch(pcm,(int)Math.Round(start*16000),(int)Math.Round(guide.Old[k]*16000));
                        if(fit<=best||Math.Abs(t[j+1]-start-guide.Old[k+1]+guide.Old[k])>.16)continue;
                        best=fit;result=(double[])t.Clone();
                        for(int u=2;u<5;u++)result[j+u]=start+guide.Old[k+u]-guide.Old[k];
                    }
                }
                if(result!=null&&result[j+2]>t[j+1]+.08&&result[j+4]<row.Line.B-1&&
                   StorePhrase(row.Line,result,levels,song.ParagraphTimes))count++;
            }
        }
        return count;
    }
    // A repeated final word can latch onto the next line's first consonant.
    // Require two matching performances, local phonetic evidence and a real rest.
    internal static int ReviewChorusEnds(Project song,Peak[] peaks,double[] levels){
        if(levels==null||levels.Length==0||song.Lines.Count>700||song.LyricSource=="Imported LRC")return 0;
        var rows=song.Lines.Select(l=>Observe(song,l,false)).Where(c=>c!=null&&c.CanMove&&
            c.Line.EstimatedMarks&&c.Keys.Length>=4&&!HasRests(c.Line)).ToArray();
        int count=0;
        foreach(var group in rows.GroupBy(c=>String.Join(" ",c.Keys)).Where(g=>g.Count()>=3)){
            foreach(var row in group){
                var l=row.Line;var t=row.Old;int n=t.Length-1;string word=row.Keys[n];
                if(word.Length<3||l.B-t[n]>.32||t[n]-t[n-1]<1.2||l.B>levels.Length*.02)continue;
                var guides=group.Where(c=>Math.Abs(c.Line.A-l.A)>5&&c.Line.B-c.Old[n]>=.4&&
                    c.Old[n]-c.Old[n-1]<.95&&Enumerable.Range(1,n-1).All(k=>
                        Math.Abs((c.Old[k]-c.Line.A)-(t[k]-l.A))<.2)).ToArray();
                if(guides.Length<2)continue;
                var offsets=guides.Select(c=>c.Old[n]-c.Line.A).ToArray();
                if(offsets.Max()-offsets.Min()>.18)continue;
                double predicted=l.A+offsets.Average();
                var attack=peaks.FirstOrDefault(p=>p.Letter==word[0]&&p.Confidence>.65&&Math.Abs(p.Time-.08-predicted)<.16);
                if(attack==null||!peaks.Any(p=>p.Time>attack.Time&&p.Time<attack.Time+.5&&p.Letter==word[1]&&p.Confidence>.4))continue;
                double start=attack.Time-.08;
                if(start<t[n-1]+.12||t[n]-start<1.25)continue;
                int first=(int)(start*50),last=(int)((t[n]-.30)*50);
                double body=levels.Skip(first).Take(16).Average();
                if(body<.04)continue;
                int tail=last;
                while(tail>first&&levels[tail-1]<body*.16)tail--;
                if(last-tail<18)continue;
                double stop=tail*.02+.05;
                if(stop<start+.35||stop>t[n]-.65||stop-start>1.65||
                    (song.ParagraphTimes!=null&&song.ParagraphTimes.Any(v=>v>stop&&v<l.B)))continue;
                var times=(double[])t.Clone();times[n]=start;
                l.B=stop;l.Marks=times.Select(v=>(v-l.A)/(stop-l.A)).ToArray();l.Releases=null;
                count++;
            }
        }
        // Long sustained refrains can outlive their estimated end. Require a
        // continuous strong vocal followed by a quiet gap before the next line.
        foreach(var group in rows.Where(c=>c.Line.B-c.Old.Last()>=2.5)
            .GroupBy(c=>String.Join(" ",c.Keys.Skip(c.Keys.Length-3))).Where(g=>g.Count()>=2)){
            foreach(var row in group){
                var l=row.Line;int index=song.Lines.IndexOf(l);
                double limit=index+1<song.Lines.Count?song.Lines[index+1].A:song.Duration;
                int from=(int)Math.Round(l.B*50),until=Math.Min(levels.Length,(int)(Math.Min(limit,l.B+4.5)*50));
                if(from<25||until-from<45)continue;
                double reference=levels.Skip(from-25).Take(25).Average();
                if(reference<.045)continue;
                double floor=Math.Max(.025,reference*.22);
                int k=from;
                while(k<until&&levels[k]>floor)k++;
                if(k-from<30||k+12>until||Enumerable.Range(k,12).Average(i=>levels[i])>floor*.8||
                    Enumerable.Range(k,12).Any(i=>levels[i]>floor*1.7))continue;
                double end=k*.02+.05;
                if(peaks.Any(p=>p.Time>l.B&&p.Time<end&&Char.IsLetter(p.Letter)&&!"AEIOUYH".Contains(p.Letter)&&p.Confidence>.55))continue;
                l.B=end;l.Marks=row.Old.Select(v=>(v-l.A)/(end-l.A)).ToArray();l.Releases=null;
                count++;
            }
        }
        return count;
    }
    internal static int ReviewLead(Project song,Peak[] peaks,string raw,double[] levels=null){
        if(peaks==null||peaks.Length==0||Language(song.Lines,"auto")!="en")return 0;
        int count=ReviewArticles(song,peaks,levels)+ReviewHeldSamples(song,levels,raw)
            +ReviewChorusEnds(song,peaks,levels);
        foreach(var line in song.Lines){
            if(line!=song.Lines[0]&&(line.Marks==null||line.Marks.Length!=3))continue;
            var row=Observe(song,line,false);
            if(row==null||!row.CanMove||HasRests(line))continue;
            if((line==song.Lines[0]&&DelayedLead(row,peaks,raw,song.ParagraphTimes))||
                BeforeInitials(row,peaks,song.ParagraphTimes))count++;
        }
        return count;
    }
    // A loop can stay loud after a sustained pitch disappears. Require
    // independent evidence on three matching suffixes, even when the
    // lead-in words differ. A pitch dropout alone cannot identify an effect.
    sealed class ReleaseCandidate {
        internal Line Row;
        internal string Suffix;
        internal double Last,Previous,Stop;
        internal int Pitch;
    }
    internal static int RepeatedReleases(Project song,double[] levels){
        if(levels==null||song.Lines.Count<3||song.Lines.Count>700||song.LyricSource=="Imported LRC")return 0;
        var guide=song.Guide();
        if(guide==null||Math.Abs(guide.Length-150-levels.Length)>55)return 0;
        var candidates=new List<ReleaseCandidate>();
        foreach(var l in song.Lines){
            if(!l.EstimatedMarks||Protected(song,l)||l.Marks==null||l.Marks.Length<3||
                l.B-l.A>12||l.A<0||l.B<=l.A||String.IsNullOrWhiteSpace(l.Text)||Lyrics.NonLexical(l.Text))continue;
            var words=Regex.Split(VoiceRoom.SingerCredits.CleanLine(l.Text).Trim(),@"\s+");
            int n=words.Length;
            if(!Timing.Valid(l,n)||(l.Releases!=null&&(l.Releases.Length!=n||l.Releases[n-1]<.99999)))continue;
            double span=l.B-l.A,last=l.A+l.Marks[n-1]*span;
            if(l.B-last<1.2||l.B-last>4.5)continue;
            string suffix=String.Join(" ",words.Skip(n-3).Select(w=>Regex.Replace(w,@"[^\p{L}\p{N}]","").ToLowerInvariant()));
            if(suffix.Length<7||song.Lines.Any(r=>r!=l&&r.A<l.B&&r.B>last))continue;
            int limit=Math.Min(Math.Min(guide.Length-150,levels.Length)-16,(int)((l.B-.22)*50));
            // Pitch frames contain a three-second count-in. Energy starts at zero.
            for(int k=(int)Math.Ceiling((last+1)*50);k<=limit;k++){
                int g=k+150,pitch=guide[g-1];
                if(pitch==0||guide[g]!=0||l.B-k*.02>2.2)continue;
                int held=0,blank=0,resumed=0;
                double before=0,after=0;
                for(int i=0;i<16;i++){
                    if(Math.Abs(guide[g-1-i]-pitch)<=4)held++;
                    if(i<8&&guide[g+i]==0)blank++;
                    if(Math.Abs(guide[g+i]-pitch)<=4)resumed++;
                    before+=levels[k-1-i];after+=levels[k+i];
                }
                if(held<14||blank<7||resumed>5||before<.32||after<.40*before)continue;
                candidates.Add(new ReleaseCandidate{Row=l,Suffix=suffix,Last=last,Previous=l.A+l.Marks[n-2]*span,
                    Stop=k*.02+.06,Pitch=pitch});
                break;
            }
        }
        int changed=0;
        foreach(var a in candidates){
            int votes=candidates.Count(b=>a.Suffix==b.Suffix&&Math.Abs(a.Pitch-b.Pitch)<=4&&
                Math.Abs((a.Stop-a.Last)-(b.Stop-b.Last))<=.09&&
                Math.Abs((a.Last-a.Previous)-(b.Last-b.Previous))<=.09);
            if(votes<3)continue;
            // Change the word fill only. Preserve the original line clock,
            // existing rests, singer roles and backing when vocals overlap FX.
            var line=a.Row;
            if(line.Releases==null)line.Releases=line.Marks.Skip(1).Concat(new[]{1.0}).ToArray();
            line.Releases[line.Marks.Length-1]=(a.Stop-line.A)/(line.B-line.A);
            changed++;
        }
        return changed;
    }
    // Gated repeats after a held word: three equal-spaced cuts followed
    // by a decay. Require the same pattern in a second performance.
    static int GatedEnd(double[] e,double from,double until){
        int end=Math.Min(e.Length-9,(int)Math.Round(until*50));
        Func<int,bool> notch=i=>e[i]<=e[i-1]&&e[i]<e[i+1]&&
            e[i]<.39*Math.Min(e[i-4]+e[i-3],e[i+2]+e[i+3])*.5&&e[i+3]>.016;
        for(int k=Math.Max(5,(int)Math.Round(from*50)+30);k+22<end;k++){
            if(!notch(k))continue;
            for(int step=7;step<=15&&k+3*step<=end+2;step++){
                int finish=k+3*step;
                if(finish+8>=e.Length||end-finish>12||!notch(k+step)||!notch(k+step*2))continue;
                double burst=Math.Min(e[k+3],Math.Min(e[k+step+3],e[k+step*2+3]));
                if(Enumerable.Range(finish+4,5).All(i=>e[i]<.3*burst))return k;
            }
        }
        return -1;
    }
    internal static List<Tuple<double,double>> ReviewTails(Project song,double[] levels){
        var edits=new List<Tuple<double,double>>();
        if(levels==null||song.Lines.Count>700)return edits;
        var rows=song.Lines.Where(l=>l.EstimatedMarks&&l.Marks!=null&&l.Marks.Length>=3&&
            l.B-l.A>=1.5&&l.B-l.A<=12&&!Protected(song,l)&&Timing.Valid(l,l.Marks.Length)&&
            (l.Releases==null||(l.Releases.Length==l.Marks.Length&&l.Releases.Last()>=.99999)));
        foreach(var group in rows.GroupBy(l=>l.Text)){
            var lines=group.ToArray();
            if(lines.Length<2)continue;
            var cuts=new Dictionary<Line,double>();
            foreach(var l in lines){
                double last=l.A+l.Marks.Last()*(l.B-l.A);
                int k=GatedEnd(levels,last,l.B);
                if(k>=0&&!song.Lines.Any(other=>other!=l&&other.A<l.B&&other.B>k*.02))
                    cuts[l]=k*.02+.01;
            }
            if(cuts.Count<2)continue;
            var copied=lines.Where(l=>lines.Any(other=>other!=l&&Math.Abs(other.B-other.A-(l.B-l.A))<.002&&
                other.Marks.Length==l.Marks.Length&&other.Marks.Zip(l.Marks,(a,b)=>Math.Abs(a-b)).Max()<.00001)).ToArray();
            foreach(var l in lines){
                double span=l.B-l.A;
                var anchors=cuts.Where(pair=>
                    pair.Key.Marks.Length==l.Marks.Length&&
                    pair.Key.Marks.Zip(l.Marks,(m,n)=>Math.Abs(m*(pair.Key.B-pair.Key.A)-n*span)).Max()<.09)
                    .Select(pair=>pair.Value-pair.Key.A).OrderBy(t=>t).ToArray();
                if(anchors.Length<2||anchors.Last()-anchors.First()>.09)continue;
                double stop;
                if(!cuts.TryGetValue(l,out stop)){
                    // Only undo a long copied tail on a matching template.
                    stop=Math.Round(l.A+anchors[anchors.Length/2],3);
                    if(lines.Length<4||l.B-stop<.85||l.B-stop>2.5||
                        !copied.Contains(l))continue;
                }
                double length=stop-l.A;
                if(length<span*l.Marks.Last()+.45||length>=span||
                    (l.Releases!=null&&l.Releases.Take(l.Marks.Length-1).Any(r=>r*span>length))||
                    (song.ParagraphTimes!=null&&song.ParagraphTimes.Any(p=>p>stop&&p<l.B)))continue;
                if(cuts.ContainsKey(l))edits.Add(Tuple.Create(stop,l.B));
                l.Marks=l.Marks.Select(v=>v*span/length).ToArray();
                if(l.Releases!=null)l.Releases=l.Releases.Select(v=>Math.Min(1,v*span/length)).ToArray();
                l.B=stop;
            }
        }
        return edits;
    }
    internal static List<Tuple<double,double>> Create(Studio job,string lang,List<Line> heard,string continuous,Peak[] measured=null){
        if(job.Song.Lines.All(l=>Protected(job.Song,l)))return new List<Tuple<double,double>>();
        var peaks=measured??Analyze(job,lang);
        var levels=VocalClock.RawLevels(job.W("speech.raw"),job.Cancel);
        Finish(job,levels,peaks,continuous,heard);
        if(peaks!=null){
            TimePhrases(job.Song,lang,job.W("words.f32"),levels,job.Cancel,peaks:peaks);
            job.Cancel.ThrowIfCancellationRequested();
            OnsetNet.Track examples;
            int count=NeuralTiming(job.Song,levels,peaks,OnsetNet.Current(),out examples);
            if(count>0)job.Song.Report+=" Refined vocal entrances in "+count+" lines.";
            int edges=CheckVocalEdges(job.Song,levels,peaks,job.Cancel);
            var gates=ReviewTails(job.Song,levels);
            edges+=ReviewLead(job.Song,peaks,job.W("speech.raw"),levels);
            if(edges>0)job.Song.Report+=" Refined vocal timing in "+edges+" lines.";
            OnsetNet.Enqueue(examples);
            return gates;
        }
        return ReviewTails(job.Song,levels);
    }
    internal static void Finish(Studio job,double[] levels,Peak[] peaks,string continuous,List<Line> heard){
        int split=Lyrics.SplitJoinedWords(job.Song,continuous,job.Cancel);
        if(split>0)job.Song.Report+=" Separated joined words for review ("+split+(split==1?" extra word).":" extra words).");
        int recovered=ClockRepeats(job.Song,heard)+ClockLoops(job.Song,peaks);
        if(recovered>0)job.Song.Report+=" Timed "+recovered+" repeated lines from vocals.";
        int changed=Apply(job.Song,levels,peaks,job.Cancel);
        int stanzas=RepairStanzas(job.Song,peaks,levels,job.Cancel);
        if(stanzas>0)job.Song.Report+=" Corrected timing in "+stanzas+" repeated lines.";
        job.Song.Report+=" "+(peaks==null?"Acoustic timing":"Local speech and acoustic timing")+" checked. "+changed+" lines adjusted.";
    }
 }
}
