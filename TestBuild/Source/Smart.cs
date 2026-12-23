using System;
using System.IO;
using System.Reflection;

namespace VoiceRoom {
 // Per-take measurements. No audio, spectra or recommendations are persisted.
 internal sealed class TakeAnalysis {
    public readonly double[] Gains=new double[7],FullEq=new double[7];
    internal bool Measured,HasCurve;
    internal double Dynamics,Hiss,Floor;
    public double Spread,PeakCut;
    public int RepairCount,LongClips,Level,Noise,Ess,Comp;
    public bool Estimated,Adjusted,AutoOn;
 }
 internal static class Smart {
    const int N=2048,I=16,H=22,O=7;
    public static readonly double[] Hz={140,300,600,1200,2600,5100,9500};
    static double Limit(double v,double a,double b){return Math.Max(a,Math.Min(b,v));}
    static double Amount(int v){return Limit(v*.01,0,1);}
    // Estimate the missing tops of isolated PCM plateaus from adjacent slopes.
    // Leave long or ambiguous overloads untouched. Only operates on a work buffer.
    internal static void Repair(float[] v,int amount,TakeAnalysis stats){
        double wet=Amount(amount);
        for(int i=0;i<v.Length;i++){
            if(Math.Abs(v[i])<.9999)continue;
            int a=i,sign=v[i]>0?1:-1;
            while(i+1<v.Length&&v[i+1]*sign>=.9999)i++;
            int count=i-a+1;
            if(count>40){stats.LongClips++;continue;}
            if(wet<=0||count<2||a<2||i+2>=v.Length)continue;
            double left=(v[a-1]-v[a-2])*sign,right=(v[i+1]-v[i+2])*sign;
            if(left<=0||right<=0||Math.Max(left,right)>6*Math.Min(left,right))continue;
            double slope=Math.Min(left,right),span=count+1;
            double rise=Math.Min(.14,slope*span*.25);
            double start=sign*v[a-1],end=sign*v[i+1];
            if((start+end)*.5+rise<=1)continue;
            for(int k=a;k<=i;k++){
                double t=(k-a+1)/span;
                double crest=start*(1-t)+end*t+rise*4*t*(1-t);
                v[k]+=(float)(sign*wet*Math.Max(0,crest-sign*v[k]));
            }
            stats.RepairCount++;
        }
    }
    // 16 third-octave log energies -> tanh layer -> 7 inverse filter gains.
    // See TrainEq.js for training distribution, objective and validation.
    static double[] Predict(double[] x){
        var y=new double[O];var h=new double[H];
        using(var r=new BinaryReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("MicEq.bin"))){
            for(int i=0;i<I;i++)x[i]-=r.ReadSingle();
            for(int i=0;i<I;i++)x[i]=Limit(x[i]/r.ReadSingle(),-3,3);
            for(int i=0;i<=I;i++)for(int j=0;j<H;j++)h[j]+=(i<I?x[i]:1)*r.ReadSingle();
            for(int j=0;j<H;j++)h[j]=Math.Tanh(h[j]);
            for(int j=0;j<=H;j++)for(int o=0;o<O;o++)y[o]+=(j<H?h[j]:1)*r.ReadSingle()*5;
        }
        return y;
    }
    static int Adjust(int value,double factor,int max){
        return (int)Math.Round(Limit(value*factor,0,max));
    }
    internal static int Inspect(float[] v,int from,int to,Effects fx,int noise,TakeAnalysis a){
        a.AutoOn=fx.AutoEq>0;
        if(to-from<24000)return noise;
        // Sample across the entire selected region with a bounded analysis cost.
        int n=Math.Min(900,(to-from)/N);
        var pos=new int[n];var levels=new double[n];
        for(int j=0;j<n;j++){
            int l=pos[j]=from+(int)((long)(to-from-N)*j/(n-1));
            double e=0;for(int k=0;k<N;k++)e+=v[l+k]*v[l+k];
            levels[j]=Math.Sqrt(e/N);
        }
        var ranked=(double[])levels.Clone();Array.Sort(ranked);
        double top=ranked[(int)(.95*n)],floor=ranked[n/10];
        if(top<.003)return noise;
        double gate=Math.Max(.001,top*.066);
        int first=0;while(first<n&&ranked[first]<gate)first++;
        int active=n-first;
        if(active<10)return noise;
        a.Spread=20*Math.Log10(ranked[first+(int)(active*.92)]/ranked[first+active/8]);
        var fft=new VoiceMask();var re=new double[N];var im=new double[N];
        var bands=new double[I];var frame=new double[I];
        var bin=new int[640];var frac=new double[640];
        for(int k=5;k<640;k++){
            double x=3*Math.Log(k*48000.0/N/125,2);
            bin[k]=(int)Math.Floor(x);frac[k]=x-bin[k];
        }
        double treble=0;int voiced=0;
        for(int j=0;j<n;j++){
            if(levels[j]<gate)continue;
            fft.Analyze(v,pos[j],re,im);
            Array.Clear(frame,0,I);double total=0,above=0,high=0,low=0;
            for(int k=5;k<640;k++){
                int b=bin[k];if(b>=I)break;
                double e=re[k]*re[k]+im[k]*im[k];total+=e;
                if(k>195)high+=e;
                if(k<52)low+=e;
                if(k>34)above+=e;
                if(b>=0)frame[b]+=e*(1-frac[k]);
                if(b+1<I)frame[b+1]+=e*frac[k];
            }
            if(total<1e-9)continue;
            treble+=high/total;
            // Avoid fitting sibilants, near-pure tones, hiss and silent gaps.
            if(low<total*.10||above<total*.0008||high>total*.38)continue;
            for(int i=0;i<I;i++)bands[i]+=frame[i]/total;
            voiced++;
        }
        if(voiced>=20){
            double avg=0;int covered=0;double highs=0;
            for(int i=0;i<I;i++){
                double power=bands[i]/voiced;
                if(power>1e-5)covered++;
                if(i>11)highs+=power;
                bands[i]=10*Math.Log10(1e-10+power);avg+=bands[i]/I;
            }
            if(covered>=10&&highs>.00002){
                for(int i=0;i<I;i++)bands[i]-=avg;
                var prediction=Predict(bands);
                double confidence=Math.Min(1,voiced/65.0)*Math.Min(1,covered/14.0);
                for(int i=0;i<O;i++){
                    double gain=Limit(prediction[i],-4.5,3);
                    // Do not try to boost missing octaves or a prominent noise floor.
                    if(gain>0&&(bands[Math.Min(I-1,2*i+1)]< -20||(floor>gate&&i>4)))gain=0;
                    a.FullEq[i]=gain*confidence;
                }
                a.HasCurve=true;
            }
        }
        a.Measured=true;
        a.Dynamics=Limit((a.Spread-10)/10,-1,1);
        a.Hiss=Limit((treble/active-.023)/.05,-1,1);
        a.Floor=floor<top*.25?Limit((floor/top-.026)/.045,-1,1):0;
        return ApplyProfile(a,fx,noise,a);
    }
    internal static int ApplyProfile(TakeAnalysis profile,Effects fx,int noise,TakeAnalysis a){
        a.AutoOn=fx.AutoEq>0;
        if(profile==null||!profile.Measured)return noise;
        a.Estimated=a.AutoOn&&profile.HasCurve;
        for(int i=0;i<O;i++)a.Gains[i]=profile.FullEq[i]*Amount(fx.AutoEq);
        double adapt=Amount(fx.Adapt);
        if(adapt>0){
            double dyn=profile.Dynamics,hiss=profile.Hiss,background=profile.Floor;
            fx.Level=Adjust(fx.Level,1+.60*dyn*adapt,100);
            fx.Comp=Adjust(fx.Comp,1+.38*dyn*adapt,100);
            fx.Ess=Adjust(fx.Ess,1+.50*hiss*adapt,100);
            noise=Adjust(noise,1+.38*background*adapt,90);
            a.Adjusted=true;a.Level=fx.Level;a.Comp=fx.Comp;a.Ess=fx.Ess;a.Noise=noise;
        }
        return noise;
    }
    // Dynamic cuts follow the relative energy rejected by each bell.
    // The power detector has ~12 ms integration, the gain a slower release.
    struct Dynamic {
        VocalProcessor.Band bell;
        double threshold,energy,mix;
        public Dynamic(double hz,double q,double trigger){
            bell=new VocalProcessor.Band(hz,-5.5,q);
            threshold=trigger;energy=mix=0;
        }
        public double Tick(double s,double power,double wet,TakeAnalysis report){
            double diff=s-bell.Tick(s);
            energy+=.00172*(diff*diff-energy);
            double want=Limit((energy/(power+1e-7)-threshold)/threshold,0,1);
            mix+=(want>mix?.0030:.00016)*(want-mix);
            double w=wet*mix;
            report.PeakCut=Math.Max(report.PeakCut,w);
            return s-w*diff;
        }
    }
    internal static void Equalize(float[] v,Effects fx,TakeAnalysis report){
        if(report.Estimated)for(int j=0;j<O;j++){
            if(Math.Abs(report.Gains[j])<.001)continue;
            var bell=new VocalProcessor.Band(Hz[j],report.Gains[j],1.1);
            for(int k=0;k<v.Length;k++)v[k]=(float)bell.Tick(v[k]);
        }
        double smart=Amount(fx.SmartEq);if(smart==0)return;
        var bass=new Dynamic(188,1.08,.110);
        var bite=new Dynamic(3180,1.35,.039);
        var ess=new Dynamic(7190,1.2,.026);
        double power=0;
        for(int i=0;i<v.Length;i++){
            double s=v[i];power+=.00172*(s*s-power);
            s=bass.Tick(s,power,smart,report);
            s=bite.Tick(s,power,smart,report);
            v[i]=(float)ess.Tick(s,power,smart,report);
        }
        report.PeakCut=-20*Math.Log10(1-.4691*report.PeakCut);
    }
 }
}
