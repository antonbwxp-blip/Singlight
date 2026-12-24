using System;
using System.Collections.Generic;
using System.Linq;

namespace VoiceRoom {
 // Look for a recording of the guide coming back through the mic. A correct
 // note alone is never evidence. Require matching waveforms at a repeatable
 // acoustic delay across several independent windows.
 internal sealed class PlaybackCheck {
    const int R=Audio.Rate,Dec=6,N=2048,Window=1024,Pad=(N-Window)/2;
    internal struct Range {
        internal int From,To;
    }
    readonly List<Range> ranges=new List<Range>();
    internal IEnumerable<Range> Ranges{get{return ranges;}}
    internal bool Found{get{return ranges.Count!=0;}}
    internal bool Overlaps(int a,int b){
        foreach(var r in ranges)if(a<r.To&&b>r.From)return true;
        return false;
    }
    internal float[] Protect(float[] raw){
        if(!Found)return raw;
        var copy=(float[])raw.Clone();
        foreach(var r in ranges){
            Array.Clear(copy,r.From,r.To-r.From);
            const int fade=R/50;
            for(int j=0;j<fade;j++){
                float gain=SingerAttack.Ease(j/(float)fade);
                if(r.From>j)copy[r.From-1-j]*=gain;
                if(r.To+j<copy.Length)copy[r.To+j]*=gain;
            }
        }
        return copy;
    }
    internal sealed class Reference {
        internal readonly float[] Wave;
        internal Reference(PartAudio audio,int key){
            var lead=audio.Original??audio.Lead;var second=audio.Original==null?audio.Backing:null;
            if(key!=0){
                var voice=audio.Original??audio.Reference(2);
                lead=PartRequest.Shift(voice,key);second=null;
            }
            Wave=new float[lead.Length/(2*Dec)];
            double last=0;
            for(int i=0;i<Wave.Length;i++){
                double sum=0;
                for(int j=2*Dec*i;j<2*Dec*(i+1);j++)sum+=lead[j]+(second==null?0:second[j]);
                Wave[i]=(float)((sum-.93*last)/(2*Dec));last=sum;
            }
        }
    }
    // Reuse the 2048-point transform to search ±64 ms after mic calibration.
    sealed class Matcher {
        readonly VoiceMask fft=new VoiceMask();
        readonly double[] x=new double[N],xi=new double[N],y=new double[N],yi=new double[N],power=new double[N+1];
        internal int Lag(float[] samples,int start,float[] reference,int at,bool speakers){
            double energy=0,last=0,level=0;
            for(int i=0;i<Window;i++){
                double sum=0;
                for(int j=0;j<Dec;j++)sum+=samples[start+Dec*i+j];
                level+=sum*sum;double v=(sum-.93*last)/Dec;last=sum;
                x[i]=i==0?0:v;energy+=x[i]*x[i];
            }
            if(level<Window*Dec*Dec*.0018*.0018||energy<Window*1e-8)return -1;
            for(int i=0;i<N;i++){
                int k=at-Pad+i;
                double v=k<0||k>=reference.Length?0:reference[k];
                y[i]=v;power[i+1]=power[i]+v*v;
            }
            if(power[N]<Window*1e-7)return -1;
            Array.Clear(x,Window,N-Window);Array.Clear(xi,0,N);Array.Clear(yi,0,N);
            fft.Fft(x,xi,false);fft.Fft(y,yi,false);
            for(int i=0;i<N;i++){
                double re=x[i]*y[i]+xi[i]*yi[i];
                xi[i]=x[i]*yi[i]-xi[i]*y[i];x[i]=re;
            }
            fft.Fft(x,xi,true);
            // With speakers a little of the song is expected in every mic frame.
            // Only consider near-copies, where the reference explains over 85%
            // of the waveform energy. Never subtract the reference from the mic.
            double best=speakers?.925:.32,floor=0;int lag=-1;
            for(int i=0;i<=2*Pad;i++){
                double p=power[i+Window]-power[i];
                if(p<Window*1e-7)continue;
                double match=Math.Abs(x[i])/(N*Math.Sqrt(energy*p));
                floor+=match*match;if(match>best){best=match;lag=i;}
            }
            return best*best*(2*Pad+1)>7*floor?lag:-1;
        }
    }
    internal static PlaybackCheck Scan(float[] samples,int origin,Reference reference,bool speakers=false){
        var found=new PlaybackCheck();
        if(reference==null)return found;
        var match=new Matcher();
        const int step=Window*Dec;
        int history=speakers?3:9,margin=speakers?0:R/15;
        var lag=Enumerable.Repeat(-1,history).ToArray();
        for(int k=0,t=0;t+Window*Dec<=samples.Length;t+=step,k++){
            int offset=match.Lag(samples,t,reference.Wave,(origin+t)/Dec,speakers);
            lag[k%history]=offset;
            if(offset<0)continue;
            int first=k,hits=1;
            for(int i=k-1;i>=Math.Max(0,k-history+1);i--){
                int old=lag[i%history];
                if(old>=0&&Math.Abs(offset-old)<=8){first=i;hits++;}
            }
            if(hits<3)continue;
            int start=Math.Max(0,first*step-margin);
            int stop=Math.Min(samples.Length,t+Window*Dec+margin);
            // Never bridge a sung interval or extend a detection to the end
            // of a take when the singer is monitoring on speakers.
            if(!speakers&&samples.Length-stop<R)stop=samples.Length;
            var list=found.ranges;
            if(list.Count>0&&list[list.Count-1].To+(speakers?0:2*R)>=start){
                start=Math.Min(start,list[list.Count-1].From);
                list.RemoveAt(list.Count-1);
            }
            list.Add(new Range{From=start,To=stop});
        }
        return found;
    }
 }
}
