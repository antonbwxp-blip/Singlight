using System;
using System.Threading;

namespace VoiceRoom {
 // A 20 ms control track in original song time. No reference audio is
 // retained or sent to the take. All units match the manual effect knobs.
 internal sealed class VocalSpace {
    internal readonly float[] Width,Room,Decay,Echo;
    internal readonly int[] Delay;
    internal int MaxDelay,MaxDecay;
    internal bool Stereo,RoomMeasured;
    VocalSpace(int n){
        Width=new float[n];Room=new float[n];Decay=new float[n];
        Echo=new float[n];Delay=new int[n];
    }
    static double Bound(double x,double top){return Math.Max(0,Math.Min(top,x));}
    static void Smooth(float[] values,int radius){
        var copy=(float[])values.Clone();
        for(int i=0;i<values.Length;i++){
            double sum=0,n=0;
            for(int j=Math.Max(0,i-radius);j<=Math.Min(i+radius,values.Length-1);j++){
                int w=radius+1-Math.Abs(i-j);
                sum+=w*copy[j];n+=w;
            }
            values[i]=(float)(sum/n);
        }
    }
    internal static VocalSpace Estimate(float[] lead,float[] level,float[] side,double typical,CancellationToken token,Singlight.Project song){
        int n=level.Length;
        if(n<150)return null;
        var track=new VocalSpace(n);
        double gate=Math.Max(.003,typical*.3);
        int active=0;
        for(int i=0;i<n;i++){
            if(level[i]>=gate)active++;
            // Local mid/side energy. Ignore gaps and suppress unusually wide
            // backing entries before smoothing across neighbouring syllables.
            double total=0,sum=0;
            for(int j=Math.Max(0,i-16);j<=Math.Min(n-1,i+16);j++){
                if(level[j]<gate)continue;
                double weight=(17-Math.Abs(i-j))*Math.Min(1,level[j]/typical);
                total+=weight;sum+=weight*Bound((side[j]/level[j]-.01)*165,42);
            }
            track.Width[i]=(float)(sum/Math.Max(6,total));
            if(track.Width[i]>=1)track.Stereo=true;
        }
        if(active<60)return null;
        Smooth(track.Width,9);
        track.FindEcho(lead,level,gate,token);
        track.FindRooms(level,gate,song);
        return track;
    }
    void FindRooms(float[] level,double gate,Singlight.Project song){
        int n=level.Length;
        var releases=new int[n];int count=0;
        // Measure the early and late tail at clean releases. A gap with
        // another attack is missing evidence, not evidence for a dry room.
        for(int i=2;i+17<n;i++){
            if(level[i]<gate||level[i+3]>level[i]*.32)continue;
            double early=0,late=0;bool clean=true;
            for(int j=4;j<=17;j++){
                double x=level[i+j]/level[i];
                if(x>.38){clean=false;break;}
                if(j<=7)early+=x*.25;
                if(j>=14)late+=x*.25;
            }
            if(!clean||late>early*1.12)continue;
            // Don't infer diffuse reverb from the discrete repeat.
            bool repeat=false;
            for(int j=Math.Max(0,i-32);j<=i;j++){
                int arrival=j+Delay[j]/20;
                if(Delay[j]>0&&arrival>=i+1&&arrival<=i+19){repeat=true;break;}
            }
            if(repeat)continue;
            releases[count++]=i;
            Room[i]=(float)Bound((early-.005)*180,24);
            Decay[i]=early>.008&&late<early*.85?
                (float)Math.Max(45,Bound(120/Math.Log10(early/Math.Max(.0001,late)),215)):105;
            i+=17;
        }
        if(count==0)return;
        RoomMeasured=true;
        var amount=(float[])Room.Clone();var length=(float[])Decay.Clone();
        int k=0;
        for(int i=0;i<n;i++){
            // In untimed material, assign each release to the preceding phrase.
            while(k+1<count&&i>releases[k]+10)k++;
            int at=releases[k];
            if(Math.Abs(i-at)>300){Room[i]=0;Decay[i]=105;continue;}
            Room[i]=amount[at];Decay[i]=length[at];
        }
        if(song!=null&&song.Lines!=null){
            // Prefer the actual line end over breaths in the middle of a line.
            foreach(var line in song.Lines){
                if(line==null||!(line.B>line.A))continue;
                int start=Math.Max(0,(int)Math.Round(line.A*50));
                int end=Math.Min(n,(int)Math.Round(line.B*50));
                if(end<=start)continue;
                int j=Array.BinarySearch(releases,0,count,end);
                if(j<0)j=~j;
                if(j==count||j>0&&end-releases[j-1]<releases[j]-end)j--;
                int at=releases[j];
                if(at<start||Math.Abs(at-end)>20)continue;
                for(int t=start;t<end;t++){Room[t]=amount[at];Decay[t]=length[at];}
            }
        }
        Smooth(Room,8);Smooth(Decay,10);
        for(int i=0;i<n;i++)if(Room[i]>.01)MaxDecay=Math.Max(MaxDecay,(int)Math.Ceiling(Decay[i]));
    }
    // An overlapping real cepstrum proposes a delay. Verify a distinct,
    // attenuated copy of each short source segment in the original stem.
    // A sustained pitch or the music's beat alone must not trigger a repeat.
    void FindEcho(float[] lead,float[] level,double gate,CancellationToken token){
        const int n=2048,step=64; // stereo 48 kHz -> mono 1500 Hz
        var fft=new VoiceMask();var re=new double[n];var im=new double[n];
        var diff=new double[n*4]; // higher-resolution 6 kHz verification
        var confidence=new double[level.Length];
        for(int frame=0;frame<level.Length;frame+=10){
            token.ThrowIfCancellationRequested();
            int pos=Math.Min(frame*1920,lead.Length-n*step);
            if(pos<0)break;
            int start=pos/1920,active=0;
            for(int j=start;j<(pos+n*step)/1920;j++)if(level[j]>gate)active++;
            if(active<4)continue;
            double prev=0;
            for(int j=0;j<n;j++){
                double sum=0;
                for(int b=0;b<4;b++){
                    double v=0;for(int k=0;k<16;k++)v+=lead[pos++];
                    diff[j*4+b]=v-prev;prev=v;sum+=v;
                }
                re[j]=sum*Math.Min(1,Math.Min(j,n-1-j)/64.0);im[j]=0;
            }
            fft.Fft(re,im,false);
            double avg=0;
            for(int j=0;j<n;j++){re[j]=re[j]*re[j]+im[j]*im[j];avg+=re[j];im[j]=0;}
            for(int j=0;j<n;j++)re[j]=.5*Math.Log(re[j]+avg/n*.0001+1e-12);
            fft.Fft(re,im,true);
            int best=98;double energy=0;
            for(int j=98;j<=975;j++){
                energy+=re[j]*re[j];if(re[j]>re[best])best=j;
            }
            double threshold=Math.Max(n*.019,3.15*Math.Sqrt(energy/878));
            // A short throw can be weaker than the main repeated delay.
            for(int pass=0;pass<2&&re[best]>=threshold;pass++){
                VerifyEcho(diff,best*4,start,level,gate,confidence);
                if(pass==1)break;
                for(int j=best-2;j<=best+2;j++)re[j]=0;
                best=98;
                for(int j=99;j<=975;j++)if(re[j]>re[best])best=j;
            }
            if(pos==lead.Length)break;
        }
        var hits=(int[])Delay.Clone();
        for(int i=0;i<hits.Length;i++){
            if(hits[i]==0)continue;
            int support=0;
            for(int j=Math.Max(0,i-4);j<=Math.Min(i+4,hits.Length-1);j++)
                if(hits[j]==hits[i])support++;
            if(support<4&&confidence[i]<.68){Delay[i]=0;Echo[i]=0;continue;}
            MaxDelay=Math.Max(MaxDelay,hits[i]);
        }
        if(MaxDelay==0)return;
        Array.Copy(Delay,hits,hits.Length);
        Smooth(Echo,3);
        for(int i=0;i<Delay.Length;i++)if(Echo[i]>0&&Delay[i]==0){
            for(int j=1;j<=3;j++){
                if(i>=j&&hits[i-j]!=0){Delay[i]=hits[i-j];break;}
                if(i+j<hits.Length&&hits[i+j]!=0){Delay[i]=hits[i+j];break;}
            }
        }
    }
    void VerifyEcho(double[] x,int lag,int start,float[] level,double gate,double[] confidence){
        const int span=480; // 80 ms, centred every 40 ms
        for(int a=0;a+span+lag+6<x.Length;a+=240){
            int frame=start+a/120+2;
            if(level[frame]<gate*.55)continue;
            double sum=0;
            for(int i=a;i<a+span;i++)sum+=x[i]*x[i];
            if(sum<1e-9)continue;
            double peak=0,ratio=0,mean=0;int delay=0;
            for(int d=lag-6;d<=lag+6;d++){
                double yy=0,xy=0;
                for(int i=a;i<a+span;i++){double y=x[i+d];yy+=y*y;xy+=x[i]*y;}
                double corr=xy/Math.Sqrt(sum*yy+1e-20);
                mean+=corr*corr;
                if(corr>peak){peak=corr;delay=d;ratio=Math.Sqrt(yy/sum);}
            }
            if(peak<.28||peak*peak<mean*.39||ratio<.04||ratio>1.05||delay<390||delay>3900)continue;
            int ms=(int)Math.Round(delay/6.0);
            for(int j=frame-1;j<=frame+1;j++){
                if(peak<=confidence[j])continue;
                confidence[j]=peak;Delay[j]=ms;Echo[j]=(float)Bound(peak*ratio*82,20);
            }
        }
    }
    internal string Description(){
        return "Follows the vocal"+(Stereo?" · Width":"")+(MaxDecay>0?" · Reverb":"")+(MaxDelay>0?" · Echo":"");
    }
 }
 // Compact 20 ms descriptors for the current song. There is no path from a
 // reference sample into the recorded vocal. The render reads only numbers.
 internal sealed class ReferenceSound {
    const int Hop=960;
    internal readonly float[] Level,Layers,Side,Room;
    internal readonly VocalSpace Space;
    readonly float[] lows,highs,full,delivery,texture;
    readonly double typical;
    static double Clip(double x,double a,double b){return Math.Max(a,Math.Min(x,b));}
    static double Typical(float[] a){
        var tmp=(float[])a.Clone();Array.Sort(tmp);
        int i=0;while(i<tmp.Length&&tmp[i]<.0015)i++;
        return i==tmp.Length?.05:Math.Max(.003,tmp[i+(tmp.Length-i)*3/4]);
    }
    internal ReferenceSound(PartAudio src,CancellationToken cancel,Singlight.Project song=null){
        int count=(src.Frames+Hop-1)/Hop;
        Level=new float[count];Layers=new float[count];Side=new float[count];Room=new float[count];
        lows=new float[count];highs=new float[count];full=new float[count];
        double low=0,bright=0,space=0;
        double body=0,detail=0;
        var edges=new float[count];var leadSide=new float[count];
        delivery=new float[count];
        texture=new float[count];
        for(int k=0;k<count;k++){
            if((k&127)==0)cancel.ThrowIfCancellationRequested();
            double center=0,side=0,width=0,m=0,b=0,h=0,presence=0;
            int stop=Math.Min(src.Frames,(k+1)*Hop);
            for(int i=k*Hop;i<stop;i++){
                int p=i*2;
                double v=src.Lead[p],r=src.Lead[p+1],l=v+src.Backing[p],right=r+src.Backing[p+1];
                double voice=(v+r)*.5,s=(l-right)*.5;
                center+=voice*voice;side+=s*s;width+=(v-r)*(v-r)*.25;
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
            leadSide[k]=(float)Math.Sqrt(width/Hop);
            space+=.06*(Clip(Side[k]/(Level[k]+.009),0,1)-space);
            Room[k]=(float)space;
            full[k]=(float)(m/Hop);lows[k]=(float)(b/Hop);highs[k]=(float)(h/Hop);
        }
        typical=Typical(Level);
        Space=VocalSpace.Estimate(src.Lead,Level,leadSide,typical,cancel,song);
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
        var belt=new float[Level.Length];
        var samples=new double[CueWindow+2*CueMargin];
        for(int k=0;k<Level.Length;k++){
            if((k&127)==0)cancel.ThrowIfCancellationRequested();
            if(Level[k]<Math.Max(.0015,typical*.13))continue;
            double bright=Clip((edges[k]/Level[k]-Math.Max(.35,baseline+.025))/.10,0,1);
            if(bright<=0)continue;
            double noise=Irregularity(lead,k*Hop,samples);
            rough[k]=(float)(bright*noise);
            // Sustained, ringing vowels can be intense even with regular cycles.
            // Require both strong lead energy and upper mids above the singer's norm.
            double ring=EaseCue((edges[k]/Level[k]-Math.Max(.375,baseline+.04))/.08);
            belt[k]=(float)(ring*EaseCue((Level[k]/typical-.42)/.35)*(1-noise));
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
        // sounds rough. Give clean belts their own slower, capped response.
        int active=0,raspy=0;
        for(int k=0;k<Level.Length;k++){
            if(Level[k]<Math.Max(.0015,typical*.13))continue;
            active++;
            if(raspLevel[k]>.40)raspy++;
        }
        double character=EaseCue((raspy/(double)Math.Max(50,active)-.06)/.09);
        // Blend phrase-level evidence with sustained local rasp. Use the song
        // clock for both ramps, so scrubbing and parallel exports agree.
        // A distorted vocal can resolve into a very regular, loud vowel.
        // Its fundamental masks the grit for a few cycles. Only carry an
        // established rasp across a continuous, strong note, never a rest.
        var carry=new float[Level.Length];
        double history=0,held=0;
        int sinceRasp=0;
        for(int k=0;k<Level.Length;k++){
            double level=Level[k]/typical;
            double bite=edges[k]/Math.Max(.001,Level[k]);
            double support=EaseCue((level-.21)/.40)*EaseCue((bite-.29)/.15);
            double roughTail=EaseCue((level-.19)/.28)*rough[k];
            double sustain=Math.Max(support,roughTail);
            history+=(raspLevel[k]-history)*.083;
            if(level<.11)history*=.45;
            sinceRasp=raspLevel[k]>.4||roughTail>.45?0:sinceRasp+1;
            // A pitched continuation can bridge at most half a second
            // before release, even if the following clean note is loud.
            if(sinceRasp>25)sustain=0;
            held=Math.Max(EaseCue((history-.43)/.32),held*(.885+.111*sustain));
            carry[k]=(float)(held*.96);
        }
        var phrase=rough;
        Array.Copy(raspLevel,phrase,phrase.Length);
        SmoothCue(phrase,edges,88);
        SmoothCue(power,edges,50);
        SmoothCue(belt,edges,95);
        SmoothCue(raspLevel,edges,40);
        for(int k=0;k<texture.Length;k++){
            double local=EaseCue((raspLevel[k]-.20)/.37);
            double context=EaseCue((phrase[k]-.115)/.18);
            double strength=power[k]*(.8*context+.60*character*(1-context));
            // A single bright accent (even one second) cannot establish a belt.
            double sustained=.72*EaseCue((belt[k]-.47)/.29);
            texture[k]=(float)Math.Max(carry[k],Math.Max(sustained,Math.Max(strength,.96*local)));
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
