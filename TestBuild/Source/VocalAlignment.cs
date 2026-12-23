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
        job.Report(78,"Downloading Hebrew word timing once   ·   355 MB");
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
                        job.Report(78,"Downloading Hebrew word timing   ·   "+percent+"%");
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
            job.Report(78,"Matching words to vocals");
            job.Run("Separate.exe",args,s=>{
                int frame;if(int.TryParse(s,out frame))job.Report(78,"Matching words to vocals   ·   "+Math.Min(100,(int)(frame*2/song.Duration))+"%");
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
    internal static int Align(string[] tokens,double[] times,Peak[] p,bool estimated){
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
            double at=p[first].Time-.095;
            if(sep>=0&&p[first].Time-p[sep].Time<.25)
                at=Math.Max(at,p[sep].Time-.025);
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
    internal static int Refine(double[] e,Peak[] peaks,string[] tokens,double[] times,bool estimated,out double[] ends){
        int changes=0;
        if(peaks!=null){
            var local=peaks.Where(x=>x.Time>=times[0]-.05&&x.Time<times[times.Length-1]+.04).ToArray();
            changes=Align(tokens,times,local,estimated);
        }
        ends=new double[tokens.Length];
        for(int i=0;i<ends.Length;i++){
            ends[i]=Release(e,times[i],times[i+1]);
            if(ends[i]<times[i+1])changes++;
        }
        return changes;
    }
    internal static int Apply(Project song,double[] levels,Peak[] peaks,CancellationToken cancel){
        int changed=0;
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
            double[] ends;
            if(Refine(levels,rebuilt?null:peaks,words,times,estimated,out ends)==0&&timed&&!rebuilt)continue;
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
    internal static void Create(Studio job,string lang){
        if(job.Song.Lines.All(l=>Protected(job.Song,l)))return;
        var peaks=Analyze(job,lang);
        var levels=VocalClock.RawLevels(job.W("speech.raw"),job.Cancel);
        int changed=Apply(job.Song,levels,peaks,job.Cancel);
        job.Song.Report+=" "+(peaks==null?"Acoustic timing":"Local speech and acoustic timing")+" checked. "+changed+" lines adjusted.";
    }
 }
}
