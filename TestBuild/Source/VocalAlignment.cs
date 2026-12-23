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
        return Resolve(job,Path.Combine(root,"Singlight Studio","Models"),!VoiceRoom.Preferences.Data.DisableHebrewDownload,Download);
    }
    internal static string Resolve(Studio job,string folder,bool allow,Action<Studio,string> fetch){
        job.Cancel.ThrowIfCancellationRequested();
        string bundled=Studio.Engine("words-he.onnx");
        if(Valid(bundled))return bundled;
        string cached=Path.Combine(folder,"words-he-"+Digest.Substring(0,12)+".onnx");
        gate.Wait(job.Cancel);
        try{
            if(Valid(cached))return cached;
            if(!allow)return null;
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
    static string Language(Project song,string lang){
        string text=String.Join(" ",song.Lines.Select(l=>l.Text));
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
    internal static Peak[] Analyze(Studio job,string lang){
        var song=job.Song;
        string code=Language(song,lang);
        if(code==null||song.Duration>1200||song.Lines.All(l=>Protected(song,l)))return null;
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
            job.Measured(78,"Matching words to vocals",0);
            job.Run("Separate.exe",args,s=>{
                int frame;if(int.TryParse(s,out frame)){
                    int percent=Math.Min(100,(int)(frame*2/song.Duration));
                    job.Measured(78,"Matching words to vocals   ·   "+percent+"%",percent);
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
    internal static int Align(string[] tokens,double[] times,Peak[] p,bool estimated,bool automatic=false){
        var keys=tokens.Select(s=>VoiceRoom.SingerCredits.Key(s).ToUpperInvariant()).ToArray();
        string text=String.Join("|",keys);
        var guess=new List<double>();
        for(int j=0;j<keys.Length;j++){
            if(j>0)guess.Add(times[j]);
            // The old interval can include a long decay or rest. Keep the
            // predicted attack close to the onset even for a long interval.
            double span=Math.Min(times[j+1]-times[j],.21*keys[j].Length);
            for(int k=0;k<keys[j].Length;k++)guess.Add(times[j]+span*(k+.5)/keys[j].Length);
        }
        var hits=Match(text,guess.ToArray(),p,estimated);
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
            if(Refine(levels,rebuilt?null:peaks,words,times,estimated,out ends,automatic)==0&&timed&&!rebuilt&&attacks==0)continue;
            l.B=previousEnd=ends.Last();
            l.Marks=times.Take(words.Length).Select(v=>(v-l.A)/(l.B-l.A)).ToArray();
            l.Releases=ends.Where((v,i)=>i+1<ends.Length&&v<times[i+1]).Any()?ends.Select(v=>(v-l.A)/(l.B-l.A)).ToArray():null;
            l.EstimatedMarks=estimated;changed++;
        }
        return changed;
    }
    // The explicit calibration command uses the same model on the currently
    // loaded stems. Only the caller's detached copy can receive edits.
    internal static Peak[] ForTrack(Project song,VoiceRoom.PartAudio audio,CancellationToken cancel,Action<string> progress=null){
        if(Language(song,"auto")==null||song.Duration>1200||song.Lines.All(l=>Protected(song,l)))return null;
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
            return Analyze(job,"auto");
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
    internal static void Create(Studio job,string lang,List<Line> heard,string continuous){
        if(job.Song.Lines.All(l=>Protected(job.Song,l)))return;
        var peaks=Analyze(job,lang);
        var levels=VocalClock.RawLevels(job.W("speech.raw"),job.Cancel);
        Finish(job,levels,peaks,continuous,heard);
    }
    internal static void Finish(Studio job,double[] levels,Peak[] peaks,string continuous,List<Line> heard){
        int split=Lyrics.SplitJoinedWords(job.Song,continuous,job.Cancel);
        if(split>0)job.Song.Report+=" Separated joined words for review ("+split+(split==1?" extra word).":" extra words).");
        int recovered=ClockRepeats(job.Song,heard)+ClockLoops(job.Song,peaks);
        if(recovered>0)job.Song.Report+=" Timed "+recovered+" repeated lines from vocals.";
        int changed=Apply(job.Song,levels,peaks,job.Cancel);
        job.Song.Report+=" "+(peaks==null?"Acoustic timing":"Local speech and acoustic timing")+" checked. "+changed+" lines adjusted.";
    }
 }
}
