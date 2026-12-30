using System;
using System.Threading;

namespace VoiceRoom {
 // Compact 20 ms descriptors for the current song. There is no path from a
 // reference sample into the recorded vocal. The render reads only numbers.
 internal sealed class ReferenceSound {
    const int Hop=960;
    internal readonly float[] Level,Layers,Side,Room;
    readonly float[] lows,highs,full,delivery,texture;
    readonly double typical;
    static double Clip(double x,double a,double b){return Math.Max(a,Math.Min(x,b));}
    static double Typical(float[] a){
        var tmp=(float[])a.Clone();Array.Sort(tmp);
        int i=0;while(i<tmp.Length&&tmp[i]<.0015)i++;
        return i==tmp.Length?.05:Math.Max(.003,tmp[i+(tmp.Length-i)*3/4]);
    }
    internal ReferenceSound(PartAudio src,CancellationToken cancel){
        int count=(src.Frames+Hop-1)/Hop;
        Level=new float[count];Layers=new float[count];Side=new float[count];Room=new float[count];
        lows=new float[count];highs=new float[count];full=new float[count];
        double low=0,bright=0,space=0;
        double body=0,detail=0;
        var edges=new float[count];
        delivery=new float[count];
        texture=new float[count];
        for(int k=0;k<count;k++){
            if((k&127)==0)cancel.ThrowIfCancellationRequested();
            double center=0,side=0,m=0,b=0,h=0,presence=0;
            int stop=Math.Min(src.Frames,(k+1)*Hop);
            for(int i=k*Hop;i<stop;i++){
                int p=i*2;
                double v=src.Lead[p],r=src.Lead[p+1],l=v+src.Backing[p],right=r+src.Backing[p+1];
                double voice=(v+r)*.5,s=(l-right)*.5;
                center+=voice*voice;side+=s*s;
                // Broad upper midrange of the lead alone, independent of the backing and mic.
                body+=.13*(voice-body);detail+=.47*(voice-detail);
                double edge=detail-body;presence+=edge*edge;
                double mix=src.Original==null?(src.Music[p]+src.Music[p+1]+l+right)*.5:(src.Original[p]+src.Original[p+1])*.5;
                low+=.029*(mix-low);bright+=.44*(mix-bright);
                m+=mix*mix;b+=low*low;h+=(mix-bright)*(mix-bright);
            }
            Level[k]=(float)Math.Sqrt(center/Hop);
            edges[k]=(float)Math.Sqrt(presence/Hop);
            Side[k]=(float)Math.Sqrt(side/Hop);
            space+=.06*(Clip(Side[k]/(Level[k]+.009),0,1)-space);
            Room[k]=(float)space;
            full[k]=(float)(m/Hop);lows[k]=(float)(b/Hop);highs[k]=(float)(h/Hop);
        }
        typical=Typical(Level);
        BuildDelivery(edges,src.Lead,cancel);
        for(int k=0;k<count;k++){
            double energy=0,width=0;int n=0;
            for(int j=Math.Max(0,k-15);j<=Math.Min(count-1,k+15);j++){energy+=Level[j];width+=Room[j];n++;}
            Layers[k]=(float)Clip((energy/(n*typical)-.38)*.92+width/n*1.15,0,1);
        }
    }
    // Compare cycles on a short 6 kHz copy of the lead. A steady vowel
    // repeats even as it fades. A raspy one has more energy between cycles.
    // Reuse one buffer per song and skip frames without enough upper mids.
    const int CueWindow=Hop/8,CueMargin=41;
    static double Irregularity(float[] lead,int start,double[] x){
        int pos=(start-CueMargin*8)*2;
        if(pos<0||pos+x.Length*16>lead.Length)return 0;
        for(int i=0;i<x.Length;i++){
            double sum=0;
            for(int j=0;j<16;j++)sum+=lead[pos++];
            x[i]=sum;
        }
        double best=0;
        for(int lag=7;lag<=2*CueMargin;lag++){
            double aa=0,bb=0,ab=0;
            int a=CueMargin-lag/2,b=a+lag;
            for(int j=0;j<CueWindow;j++){
                double u=x[a+j],v=x[b+j];
                aa+=u*u;bb+=v*v;ab+=u*v;
            }
            best=Math.Max(best,ab/Math.Sqrt(aa*bb+1e-20));
            if(best>=.88)return 0;
        }
        return Clip((.88-best)/.32,0,1);
    }
    // Signed expression envelope. Symmetric smoothing keeps the cue aligned on
    // seeks and across movie workers. Limit individual attacks and breaths.
    void BuildDelivery(float[] edges,float[] lead,CancellationToken cancel){
        double sum=0,total=0;
        for(int k=0;k<Level.Length;k++){
            if(Level[k]<typical*.35)continue;
            double weight=Math.Min(typical,Level[k]);
            sum+=weight*Clip(edges[k]/Level[k],0,.52);
            total+=weight;
        }
        double baseline=Clip(sum/Math.Max(.001,total),.15,.35);
        var rough=new float[Level.Length];
        var power=new float[Level.Length];
        var raspLevel=new float[Level.Length];
        var samples=new double[CueWindow+2*CueMargin];
        for(int k=0;k<Level.Length;k++){
            if((k&127)==0)cancel.ThrowIfCancellationRequested();
            if(Level[k]<Math.Max(.0015,typical*.13))continue;
            double bright=Clip((edges[k]/Level[k]-Math.Max(.35,baseline+.025))/.10,0,1);
            if(bright>0)rough[k]=(float)(bright*Irregularity(lead,k*Hop,samples));
        }
        for(int k=0;k<Level.Length;k++){
            double level=0,edge=0,n=0,voiced=0,rasp=0;
            for(int j=Math.Max(0,k-9);j<=Math.Min(Level.Length-1,k+9);j++){
                double w=10-Math.Abs(j-k);
                n+=w;
                if(Level[j]<Math.Max(.001,typical*.055))continue;
                voiced+=w;
                rasp+=w*rough[j];
                double l=w*Math.Min(2.5,Level[j]/typical);
                level+=l;edge+=l*Math.Min(.52,edges[j]/Level[j]);
            }
            if(voiced<n*.28)continue;
            double db=20*Math.Log10(level/voiced);
            double bite=Clip((edge/level-baseline)*5,-.58,.7);
            double confidence=Clip((voiced/n-.28)/.45,0,1);
            delivery[k]=(float)(Clip((db+1.6)/7+bite,-1,1)*confidence);
            // A bright, sustained vowel can acquire an edge before it gets loud.
            // Let this introduce strands independently of the height of the bounce.
            double grit=Clip((edge/level-baseline-.015)*6,0,.58)*Clip((db+10)/6,0,1);
            double force=Clip((delivery[k]-.02)/.8,0,1);
            power[k]=(float)((.60*force+.40*grit/.58)*confidence);
            raspLevel[k]=(float)(Clip((rasp/n-.24)/.75,0,1)*confidence);
        }
        // Calibrate the contribution of power to how often the lead actually
        // sounds rough. A loud clean chorus alone should only lift the bounce.
        int active=0,raspy=0;
        for(int k=0;k<Level.Length;k++){
            if(Level[k]<Math.Max(.0015,typical*.13))continue;
            active++;
            if(raspLevel[k]>.40)raspy++;
        }
        double character=EaseCue((raspy/(double)Math.Max(50,active)-.06)/.09);
        // Blend phrase-level evidence with sustained local rasp. Use the song
        // clock for both ramps, so scrubbing and parallel exports agree.
        var phrase=rough;
        Array.Copy(raspLevel,phrase,phrase.Length);
        SmoothCue(phrase,edges,88);
        SmoothCue(power,edges,50);
        SmoothCue(raspLevel,edges,40);
        for(int k=0;k<texture.Length;k++){
            double local=EaseCue((raspLevel[k]-.20)/.37);
            double context=EaseCue((phrase[k]-.115)/.18);
            double strength=power[k]*(.8*context+.60*character*(1-context));
            texture[k]=(float)Math.Max(strength,.96*local);
        }
        SmoothCue(texture,edges,28);
        SmoothCue(delivery,edges,12);
    }
    static double EaseCue(double x){
        x=Clip(x,0,1);return x*x*(3-2*x);
    }
    static void SmoothCue(float[] values,float[] scratch,int radius){
        for(int k=0;k<values.Length;k++){
            double sum=0,weight=0;
            for(int j=Math.Max(0,k-radius);j<=Math.Min(values.Length-1,k+radius);j++){
                double w=radius+1-Math.Abs(j-k);
                sum+=w*values[j];weight+=w;
            }
            scratch[k]=(float)(sum/weight);
        }
        Array.Copy(scratch,values,values.Length);
    }
    internal double VocalIntensity(double seconds){return CueAt(delivery,seconds);}
    internal double VocalTexture(double seconds){return CueAt(texture,seconds);}
    static double CueAt(float[] values,double seconds){
        double frame=seconds*Audio.Rate/Hop;
        if(!(frame>=0&&frame<values.Length))return 0;
        double p=Math.Max(0,frame-.5);int i=(int)p;
        return values[i]+(values[Math.Min(i+1,values.Length-1)]-values[i])*(p-i);
    }
    internal bool Wide(int frame){
        int k=frame/Hop,ok=0;
        for(int j=Math.Max(0,k-3);j<=Math.Min(Level.Length-1,k+3);j++)
            if(Level[j]>.006&&Side[j]>.005&&Side[j]>Level[j]*.28)ok++;
        return ok>=4;
    }
    internal double LayerAt(int frame){
        if(frame<0||frame/Hop>=Layers.Length)return .45;
        return Layers[frame/Hop];
    }
    // Compare the mix against the same part of the song. A slow, linked
    // correction preserves the stereo image and never chases individual hits.
    internal void Match(float[] stereo,int origin,double amount){
        if(amount<=0)return;
        double lb=0,rb=0,lh=0,rh=0,low=0,high=0,vol=0;
        double pm=0,pb=0,ph=0,rm=0,rbass=0,rhigh=0;
        for(int i=0;i<stereo.Length;i+=2){
            double l=stereo[i],r=stereo[i+1];
            lb+=.029*(l-lb);rb+=.029*(r-rb);lh+=.44*(l-lh);rh+=.44*(r-rh);
            double m=(l+r)*.5,b=(lb+rb)*.5,h=m-(lh+rh)*.5;
            int t=origin+i/2,k=t/Hop;
            if(t>=0&&k<full.Length){
                const double s=.000046;
                pm+=s*(m*m-pm);pb+=s*(b*b-pb);ph+=s*(h*h-ph);
                rm+=s*(full[k]-rm);rbass+=s*(lows[k]-rbass);rhigh+=s*(highs[k]-rhigh);
            }
            if(i%960==0){
                bool valid=t>=0&&k<full.Length&&rm>.00016&&pm>.00016;
                double ratio=valid?pm/rm:1;
                low+=.024*((valid?Clip(.31*Math.Log((rbass*ratio+1e-6)/(pb+1e-6)),-.14,.14):0)-low);
                high+=.024*((valid?Clip(.28*Math.Log((rhigh*ratio+1e-6)/(ph+1e-6)),-.15,.15):0)-high);
                vol+=.019*((valid?Clip(-.24*Math.Log(ratio),-.10,.10):0)-vol);
            }
            stereo[i]=(float)(l+amount*(low*lb+high*(l-lh)+vol*l));
            stereo[i+1]=(float)(r+amount*(low*rb+high*(r-rh)+vol*r));
        }
    }
 }
}
