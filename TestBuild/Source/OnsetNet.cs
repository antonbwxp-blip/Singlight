using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Singlight {
 // One local onset scorer. One frame is 20 ms. No PCM, text, paths or
 // singer information in the replay buffer, only short log-energy windows.
 internal static class OnsetNet {
    internal const int Hidden=12;
    const int R=10,H=Hidden,D=R*2+1,Center=R+12,Width=2*Center+1,N=H*(D+2)+1;
    internal sealed class Track {
        public string Id;
        public byte[] Frames;
        public bool Manual;
    }
    internal sealed class State {
        public double[] Weights;
        public List<Track> Songs=new List<Track>();
        public int Updates;
    }
    internal static int Split(string id){
        return Convert.ToInt32(id.Substring(0,2),16)%5!=0?0:1+Convert.ToInt32(id.Substring(2,2),16)%2;
    }
    internal static byte[] Encode(double[] energy){
        return energy.Select(e=>(byte)Math.Min(255,Math.Max(0,Math.Round(32*Math.Log(1+e*1000))))).ToArray();
    }
    internal static Track Extract(Project p,double[] levels,IEnumerable<double> times,bool manual=false){
        if(p.Hash==null||p.Hash.Length!=64||!p.Hash.All(Uri.IsHexDigit))return null;
        var x=Encode(levels);
        var data=new List<byte>();
        foreach(int i in times.Select(t=>(int)Math.Round(t*50)).Distinct()){
            if(i<Center||i+Center>=x.Length)continue;
            int min=255,max=0;
            for(int j=i-R;j<=i+R;j++){min=Math.Min(min,x[j]);max=Math.Max(max,x[j]);}
            if(max<78||max-min<23)continue;
            for(int j=i-Center;j<=i+Center;j++)data.Add(x[j]);
            if(data.Count>=Width*320)break;
        }
        if(data.Count<(manual?1:12)*Width)return null;
        return new Track{Id=p.Hash.ToUpperInvariant(),Frames=data.ToArray(),Manual=manual};
    }
    // One hidden layer with tanh activation, signed timing offset. The local
    // mean is removed so gain doesn't become a proxy for word position.
    static double Score(double[] w,byte[] x,int at,double[] h,double rate=0,int label=0){
        int begin=at-R;
        double avg=0;
        for(int k=0;k<D;k++)avg+=x[begin+k];
        avg/=D;
        double logit=w[N-1];
        for(int j=0;j<H;j++){
            int offset=j*(D+2);
            double z=w[offset+D];
            for(int k=0;k<D;k++)z+=w[offset+k]*(x[begin+k]-avg)/40;
            h[j]=Math.Tanh(z);
            logit+=h[j]*w[offset+D+1];
        }
        if(rate!=0){
            double step=rate*Math.Max(-1,Math.Min(1,label/6.0-logit));
            w[N-1]+=step;
            for(int j=0;j<H;j++){
                int offset=j*(D+2);
                double grad=step*w[offset+D+1]*(1-h[j]*h[j]);
                for(int k=0;k<D;k++)w[offset+k]+=grad*(x[begin+k]-avg)/40;
                w[offset+D]+=grad;w[offset+D+1]+=step*h[j];
            }
        }
        return logit;
    }
    internal static double[] Fit(List<Track> tracks,double[] prior){
        var train=tracks.Where(t=>Split(t.Id)==0).ToArray();
        if(train.Select(t=>t.Id).Distinct().Count()<3)return null;
        var rnd=new Random(902);
        var w=prior==null?Enumerable.Range(0,N).Select(k=>(rnd.NextDouble()-.5)*.42).ToArray():(double[])prior.Clone();
        var h=new double[H];
        int total=prior==null?36000:4200;
        for(int n=0;n<total;n++){
            // Keep a single edit from dominating the replay batch.
            var t=prior!=null&&n%4==0&&train.Last().Frames.Length>=Width*12?train.Last():train[rnd.Next(train.Length)];
            int at=rnd.Next(t.Frames.Length/Width)*Width+Center;
            int label=rnd.Next(2);
            int delta=label==1?0:rnd.Next(-6,7);
            double rate=(prior==null?.008:.001)*(1-.85*n/total);
            Score(w,t.Frames,at+delta,h,rate,-delta);
        }
        return w;
    }
    internal static int Predict(double[] w,byte[] x,int at,double[] h){
        if(at<R+6||at+R+6>=x.Length)return 0;
        double shift=Score(w,x,at,h)*6;
        if(Math.Abs(shift)<1.2)return 0;
        return Math.Max(-4,Math.Min(4,(int)Math.Round(shift)));
    }
    internal static double Loss(double[] w,Track t,out int moves){
        moves=0;double error=0;int count=0;
        var h=new double[H];
        foreach(int displacement in new[]{-6,-4,-2,0,0,0,0,2,4,6}){
            for(int j=Center;j<t.Frames.Length;j+=Width){
                int shift=w==null?0:Predict(w,t.Frames,j+displacement,h);
                if(shift!=0)moves++;
                count++;error+=Math.Abs(displacement+shift)*20;
            }
        }
        return error/count;
    }
    internal static bool Improves(State state,double[] candidate){
        if(candidate==null||!Valid(candidate))return false;
        var test=state.Songs.Where(t=>Split(t.Id)==1).ToArray();
        if(test.Select(t=>t.Id).Distinct().Count()<2)return false;
        double gain=0;
        foreach(var t in test){
            int n;double delta=Loss(state.Weights,t,out n)-Loss(candidate,t,out n);
            if(delta<-.35)return false;
            gain+=delta;
        }
        if(gain/test.Length<=(state.Weights==null?.25:.015))return false;
        var audit=state.Songs.Where(t=>Split(t.Id)==2).ToArray();
        if(audit.Length==0)return true;
        int ignored;
        return audit.Sum(t=>Loss(candidate,t,out ignored)-Loss(state.Weights,t,out ignored))<=0;
    }
    static bool Valid(double[] w){return w!=null&&w.Length==N&&w.All(v=>Math.Abs(v)<50);}
    // A portable installation may keep its learning data with its arrangements.
    // Only opt in when the file is already present. Keep existing profiles as-is.
    internal static string LearningPath(string home,string profile){
        const string name="onsets-v1.json";
        string portable=Path.Combine(home,"Arrangements",name);
        return File.Exists(portable)?portable:Path.Combine(profile,"Singlight Studio",name);
    }
    internal static string FileName=LearningPath(AppDomain.CurrentDomain.BaseDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    static readonly object gate=new object();
    static State Read(){
        string file=SafeFiles.SettingsInput(FileName);
        if(!File.Exists(file))return new State();
        if(new FileInfo(file).Length>10000000)throw new InvalidDataException();
        var state=Studio.Json().Deserialize<State>(File.ReadAllText(file));
        if(state==null||state.Songs==null||state.Songs.Count>96||state.Weights!=null&&!Valid(state.Weights)||
           state.Songs.Any(t=>t==null||t.Id==null||t.Id.Length!=64||!t.Id.All(Uri.IsHexDigit)||
             t.Frames==null||t.Frames.Length==0||t.Frames.Length%Width!=0||t.Frames.Length>Width*320))throw new InvalidDataException();
        return state;
    }
    internal static double[] Current(){
        try{return Read().Weights;}catch(Exception e){System.Diagnostics.Trace.WriteLine(e.Message);return null;}
    }
    internal static void Update(Track t){
        if(t==null)return;
        lock(gate){
            var s=Read();
            var old=s.Songs.FirstOrDefault(v=>v.Id==t.Id&&t.Manual==v.Manual);
            if(old!=null){
                if(!t.Manual||t.Frames.SequenceEqual(old.Frames))return;
                var combined=old.Frames.Concat(t.Frames).ToArray();
                t.Frames=combined.Skip(Math.Max(0,combined.Length-Width*80)).ToArray();
                s.Songs.Remove(old);
            }
            if(s.Songs.Count>=96){
                int oldest=s.Songs.FindIndex(v=>!v.Manual);
                s.Songs.RemoveAt(Math.Max(0,oldest));
            }
            s.Songs.Add(t);
            // Whole songs, including all their edits, stay in one partition.
            if(Split(t.Id)==0||s.Weights==null){
                var w=Fit(s.Songs,s.Weights);
                if(Improves(s,w)){s.Weights=w;s.Updates++;}
            }
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            SafeFiles.WriteSettings(FileName,Studio.Json().Serialize(s));
        }
    }
    internal static void Enqueue(Track t){
        if(t==null)return;
        Task.Run(()=>{try{Update(t);}catch(Exception e){System.Diagnostics.Trace.WriteLine(e.Message);}});
    }
    // WordLane only sends explicitly moved starts. Debounce edits, including
    // undo, so dragging a boundary repeatedly doesn't retrain on every step.
    static int revision;
    internal static void Edited(Project p,VoiceRoom.PartAudio audio,VoiceRoom.Arrangement score,VoiceRoom.Arrangement prior){
        if(audio==null||p==null||String.IsNullOrEmpty(p.Hash)||score.Words.Length!=prior.Words.Length)return;
        if(!score.Words.Where((w,i)=>Math.Abs(w.Start-prior.Words[i].Start)>.001).Any())return;
        int ticket=Interlocked.Increment(ref revision);
        var starts=score.Words.Where((w,i)=>w.TimingEdited&&!w.Sound&&Math.Abs(w.Start-prior.Words[i].Start)>.001&&
            (i==0||w.Start>score.Words[i-1].Start+.1)).Select(w=>w.Start).ToArray();
        if(starts.Length==0)return;
        Task.Run(async ()=>{
            try{
                await Task.Delay(4000).ConfigureAwait(false);
                if(ticket!=Volatile.Read(ref revision))return;
                var t=Extract(p,VocalClock.Energy(audio,CancellationToken.None),starts,true);
                if(ticket==Volatile.Read(ref revision))Update(t);
            }catch(Exception e){System.Diagnostics.Trace.WriteLine(e.Message);}
        });
    }

 }
}
