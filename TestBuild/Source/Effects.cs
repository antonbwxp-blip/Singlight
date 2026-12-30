using System;

namespace VoiceRoom {
 internal sealed class Effects {
    public Effects(){}
    // Preserve old slider amounts, but require opt-in for experimental processing.
    public bool EssentialsOn=true,HarmoniesOn=true,MicrophoneOn=true,DynamicsOn=true,SpaceOn=true;
    internal bool AnyGroup{get{return EssentialsOn||HarmoniesOn||MicrophoneOn||DynamicsOn||SpaceOn;}}
    public int Blend=0,Wet=100,Harmony,HarmonyMode;
    // The new rack has one parallel mix. Legacy per-insert blend values
    // must not silently attenuate effects after their controls disappear.
    public void GlobalMix(){
        BodyWet=ClarityWet=AirWet=CompWet=EssWet=DriveWet=WidthWet=ReverbWet=EchoWet=LevelWet=NoiseWet=100;
        Wet=Math.Max(0,Math.Min(100,Wet));
    }
    public int Bass,Mid,Treble,MatchEffects;
    public int AutoEq=65,SmartEq=50,Adapt=70,Declip=80;
    public int BodyWet=100,ClarityWet=100,AirWet=100,CompWet=100,EssWet=100,DriveWet=100,WidthWet=100,ReverbWet=100,EchoWet=100,LevelWet=100,NoiseWet=100;
    public int Breath=45,LearnedMaster=0;
    public int Body,Clarity,Air,Comp,Ess,Drive,Width,Reverb,Decay,Echo,Time,Level;
    public static readonly string[] Names={"Studio Lead","Rock Lead","Modern Pop","Intimate","Live Hall","Natural","Warm","Bright"};
    public static readonly string[] Descriptions={
        "An even, clear lead with a short, soft reverb.",
        "Stronger compression, warm harmonics and a short slapback.",
        "Airy top end, stereo doubling and a soft repeat.",
        "Close and warm, with little ambience and no echo.",
        "Longer reflections and a wide, spacious vocal.",
        "Light compression and minimal tonal changes.",
        "A fuller low register with softer highs.",
        "More presence and sparkle for a dark microphone."
    };
    public Effects Copy(){return (Effects)MemberwiseClone();}
    public static Effects Preset(int i){
        switch(i){
            // Body, presence and air in dB. Decay in hundredths of a second. Delay in ms.
            case 1:return new Effects(1,3,1,78,56,50,28,10,85,12,108,54);
            case 2:return new Effects(-1,2,3,65,64,22,36,15,135,13,290,50);
            case 3:return new Effects(2,0,1,38,48,20,0,6,70,0,170,32);
            case 4:return new Effects(0,1,2,46,46,10,17,28,245,8,380,28);
            case 5:return new Effects(0,0,0,25,30,0,0,7,75,0,210,18);
            case 6:return new Effects(2,0,-1,44,45,26,5,10,100,0,190,36);
            case 7:return new Effects(-1,2,3,46,56,10,10,12,105,0,210,35);
            default:return new Effects(0,2,1,54,50,16,10,12,110,0,240,40);
        }
    }
    Effects(int body,int clarity,int air,int comp,int ess,int drive,int width,int verb,int decay,int echo,int time,int level){
        Blend=36;Body=body;Clarity=clarity;Air=air;Comp=comp;Ess=ess;Drive=drive;Width=width;Reverb=verb;Decay=decay;Echo=echo;Time=time;Level=level;
    }
 }
 internal static class VocalProcessor {
    const int R=48000;
    static double Clamp(double a,double l,double h){return a<l?l:a>h?h:a;}
    static double Gain(double db){return Math.Pow(10,db/20);}
    // Bell and shelving filters with normalized biquad coefficients.
    internal struct Band {
        double b0,b1,b2,a1,a2,x,y;
        public Band(double hz,double db,double q,bool shelf=false,bool lowShelf=false){
            x=y=0;
            double a=Gain(db/2),w=2*Math.PI*hz/R,c=Math.Cos(w),alpha=Math.Sin(w)/(2*q),a0;
            if(lowShelf){
                double d=2*Math.Sqrt(a)*alpha;
                b0=a*((a+1)-(a-1)*c+d);b1=2*a*((a-1)-(a+1)*c);b2=a*((a+1)-(a-1)*c-d);
                a0=(a+1)+(a-1)*c+d;a1=-2*((a-1)+(a+1)*c);a2=(a+1)+(a-1)*c-d;
            }else if(shelf){
                double d=2*Math.Sqrt(a)*alpha;
                b0=a*((a+1)+(a-1)*c+d);b1=-2*a*((a-1)+(a+1)*c);b2=a*((a+1)+(a-1)*c-d);
                a0=(a+1)-(a-1)*c+d;a1=2*((a-1)-(a+1)*c);a2=(a+1)-(a-1)*c-d;
            }else{
                b0=1+alpha*a;b1=-2*c;b2=1-alpha*a;
                a0=1+alpha/a;a1=-2*c;a2=1-alpha/a;
            }
            b0/=a0;b1/=a0;b2/=a0;a1/=a0;a2/=a0;
        }
        public double Tick(double z){
            double v=z*b0+x;x=z*b1-v*a1+y;y=z*b2-v*a2;
            return v;
        }
    }
    internal static void ManualEq(float[] samples,Effects fx){
        if(!fx.MicrophoneOn)return;
        if(fx.Bass!=0)Filter(samples,new Band(200,Clamp(fx.Bass,-6,6),.7071,lowShelf:true));
        if(fx.Mid!=0)Filter(samples,new Band(1000,Clamp(fx.Mid,-6,6),.7));
        if(fx.Treble!=0)Filter(samples,new Band(5000,Clamp(fx.Treble,-6,6),.7071,true));
    }
    static void Filter(float[] samples,Band band){
        for(int i=0;i<samples.Length;i++)samples[i]=(float)band.Tick(samples[i]);
    }
    // A gentle two-sided phrase rider avoids boosting gaps and mouth noises.
    static double[] Ride(float[] input,double scale,int amount){
        const int step=2400;
        int count=(input.Length+step-1)/step;var values=new double[count+1];
        for(int k=0;k<count;k++){
            double energy=0;int from=k*step,to=Math.Min(input.Length,from+step);
            for(int i=from;i<to;i++)energy+=input[i]*input[i];
            double db=10*Math.Log10(1e-12+scale*scale*energy/(to-from));
            values[k]=Clamp((-19-db)*.34,-5,5)*Clamp((db+50)/15,0,1)*amount*.01;
        }
        for(int k=1;k<count;k++)values[k]=.82*values[k-1]+.18*values[k];
        for(int k=count-2;k>=0;k--)values[k]=.78*values[k+1]+.22*values[k];
        for(int k=0;k<count;k++)values[k]=Gain(values[k]);
        values[count]=values[count-1];return values;
    }
    internal static void Tone(float[] input,Effects fx,double scale){
        var body=new Band(175,fx.Body,.78);
        var box=new Band(365,-.55*fx.Comp/40,1.08);
        var clear=new Band(3100,fx.Clarity,.82);
        var air=new Band(8900,fx.Air,.7071,true);
        var split=new Band(6950,-12,.85);
        var ride=Ride(input,scale,fx.Level);
        double env=0,g=1,sibilance=0,broad=0,ess=0;
        // Leave space for syllable attacks and avoid riding every quiet vowel.
        double comp=fx.Comp*.01,knee=9,threshold=-13-comp*8,slope=1-1/(1+comp*2.4);
        double drive=fx.Drive*.01,driveGain=1.2+drive*5,wet=drive*.68*fx.DriveWet*.01;
        double aim=1;
        for(int i=0;i<input.Length;i++){
            int k=i/2400;double f=(i%2400)/2400.0;
            double s=input[i]*scale*(1+(ride[k]+(ride[k+1]-ride[k])*f-1)*fx.LevelWet*.01);
            s+=.01*fx.BodyWet*(body.Tick(s)-s);
            s+=.01*fx.CompWet*(box.Tick(s)-s);
            s+=.01*fx.ClarityWet*(clear.Tick(s)-s);
            s+=.01*fx.AirWet*(air.Tick(s)-s);
            double hf=s-split.Tick(s),p=hf*hf;
            sibilance+=(p-sibilance)*(p>sibilance?.014:.00054);
            broad+=(s*s-broad)*.0026;
            double target=Clamp((sibilance/(broad+.00004)-.055)*4.4,0,1)*Clamp(sibilance/.00045,0,1);
            ess+=(target-ess)*(target>ess?.024:.00034);
            s-=hf*ess*.0115*fx.Ess*fx.EssWet*.01;
            p=s*s;env+=(p-env)*(p>env?.002:.00032);
            if((i&15)==0){
                double over=10*Math.Log10(env+1e-12)-threshold;
                double reduction=over< -knee/2?0:over>knee/2?over:(over+knee/2)*(over+knee/2)/(2*knee);
                aim=Gain(-slope*reduction);
            }
            g+=(aim-g)*(aim<g?.0015:.00018);
            s*=1+(g-1)*fx.CompWet*.01;
            if(wet>0)s+=(Math.Tanh(s*driveGain)/driveGain-s)*wet;
            input[i]=(float)s;
        }
    }
    // Fractional, independently moving short delays create two quiet doubles.
    static double Tap(float[] a,double index){
        if(index<0||index>=a.Length-1)return 0;
        int j=(int)index;return a[j]+(index-j)*(a[j+1]-a[j]);
    }
    sealed class Diffuser {
        readonly double[] buffer;int head;
        public Diffuser(int length){buffer=new double[length];}
        public double Run(double s){
            double prev=buffer[head],z=prev-.58*s;
            buffer[head]=s+.58*z;
            if(++head==buffer.Length)head=0;return z;
        }
    }
    sealed class Ambience {
        readonly int[] length={1433,1613,1847,2101,2357,2621,2857,3181};
        readonly double[][] delays=new double[8][];
        readonly int[] pos=new int[8];
        readonly double[] damp=new double[8],feedback=new double[8];
        readonly Diffuser s1=new Diffuser(263),s2=new Diffuser(373),s3=new Diffuser(479),s4=new Diffuser(619);
        double low;
        public Ambience(double seconds){
            for(int i=0;i<8;i++)delays[i]=new double[length[i]];
            Decay(seconds);
        }
        public void Decay(double seconds){
            for(int i=0;i<8;i++)feedback[i]=Math.Pow(.001,length[i]/(R*seconds));
        }
        public void Run(double v,out double l,out double r){
            low+=.026*(v-low);
            double feed=s4.Run(s3.Run(s2.Run(s1.Run(v-low))));
            // Householder mixing maintains energy. Frequency-dependent loss softens the tail.
            double sum=0;
            for(int k=0;k<8;k++){
                double w=delays[k][pos[k]];
                damp[k]+=.61*(w-damp[k]);sum+=damp[k];
            }
            sum*=.25;
            for(int k=0;k<8;k++){
                delays[k][pos[k]]=feed*((k&1)==0?1:-1)+(damp[k]-sum)*feedback[k];
                if(++pos[k]>=length[k])pos[k]=0;
            }
            l=(damp[0]+damp[1]-damp[2]-damp[3]+damp[4]-damp[5]+damp[6]-damp[7])*.33;
            r=(damp[0]-damp[1]+damp[2]-damp[3]-damp[4]-damp[5]+damp[6]+damp[7])*.33;
        }
    }
    // Schedule each repeat at the source word. Changing the next word's
    // delay never retunes an existing tail or gates it halfway through.
    sealed class EchoBus {
        readonly double[] ring;
        int cursor;
        double low,high;
        internal EchoBus(int longest){ring=new double[longest*144+1];}
        void Send(double sample,int delay){
            if(delay<=0||sample==0)return;
            int step=delay*48;
            for(int j=1;j<=3;j++){
                ring[(cursor+j*step)%ring.Length]+=sample;
                sample*=.23;
            }
        }
        internal double Run(double s,VocalSpace track,int k,double phase){
            double value=ring[cursor];ring[cursor]=0;
            low+=.022*(s-low);high+=.46*(s-low-high);
            int next=Math.Min(track.Delay.Length-1,k+1);
            Send(high*(1-phase)*track.Echo[k],track.Delay[k]);
            Send(high*phase*track.Echo[next],track.Delay[next]);
            if(++cursor==ring.Length)cursor=0;
            return value;
        }
    }
    internal static float[] Space(float[] dry,Effects fx,out int channels,int clock=0,bool preview=false,ReferenceSound shape=null,int origin=0){
        fx=fx.Copy();fx.Width=fx.Width*fx.WidthWet/100;fx.Echo=fx.Echo*fx.EchoWet/100;fx.Reverb=fx.Reverb*fx.ReverbWet/100;
        var track=fx.EssentialsOn&&fx.MatchEffects>0&&shape!=null?shape.Space:null;
        double follow=track==null?0:Clamp(fx.MatchEffects*.01,0,1);
        bool followRoom=track!=null&&track.RoomMeasured;
        var bus=track!=null&&track.MaxDelay>0?new EchoBus(track.MaxDelay):null;
        bool stereo=track!=null&&track.Stereo;
        channels=fx.Reverb+fx.Width+fx.Echo+fx.Harmony==0&&!stereo&&!followRoom&&bus==null?1:2;
        if(channels==1)return dry;
        int tail=Math.Max(fx.Width>0?R/25:0,Math.Max(fx.Reverb>0?fx.Decay*480:0,fx.Echo>0?fx.Time*48*4:0));
        if(track!=null)tail=Math.Max(tail,Math.Max(stereo?R/25:0,Math.Max(followRoom?track.MaxDecay*480:0,track.MaxDelay*144)));
        int frames=dry.Length+(preview?0:tail);
        var output=new float[2*frames];
        var room=fx.Reverb>0||followRoom?new Ambience(Math.Max(.4,fx.Decay*.01)):null;
        var echo=new double[fx.Time*48];int cursor=0;
        double low=0,high=0,smoothed=0,duck=0,voice=0;
        // Keep small rooms subtle. Recover slowly between syllables so the tail
        // never jumps forward just as the singer releases a word.
        double roomEnvelope=0;
        double verb=fx.Reverb*(.005+.00014*fx.Reverb),send=fx.Echo*.012,wide=fx.Width*.0048,layer=.65,sustain=0;
        double widthTarget=wide,verbTarget=verb;
        send*=1-follow;
        int k=0,phase=0;
        for(int i=0;i<frames;i++){
            double s=i<dry.Length?dry[i]:0;
            double l=s,r=s;
            if(track!=null){
                int position=Math.Max(0,origin+i);
                phase=position%960;
                if(i==0||phase==0){
                    k=Math.Min(track.Width.Length-1,position/960);
                    widthTarget=.0048*((1-follow)*fx.Width+follow*track.Width[k]);
                    if(followRoom){
                        double v=(1-follow)*fx.Reverb+follow*track.Room[k];
                        verbTarget=v*(.005+.00014*v);
                        room.Decay(Math.Max(.4,((1-follow)*fx.Decay+follow*track.Decay[k])*.01));
                    }
                    if(i==0){wide=widthTarget;verb=verbTarget;}
                }
                wide+=.001*(widthTarget-wide);verb+=.001*(verbTarget-verb);
            }
            if(wide>1e-8){
                double a=Tap(dry,i-872-77*Math.Sin(.000083*(i+clock))-39*Math.Sin(.000174*(i+clock)));
                double b=Tap(dry,i-1247-91*Math.Sin(.000069*(i+clock)+1.7)-46*Math.Sin(.000199*(i+clock)));
                // Leave attacks centered. Open up on sustained vowels and
                // sections where the reference has strong layers.
                sustain+=.00027*(Math.Min(1,voice*10)-sustain);
                double target=shape==null?.72:shape.LayerAt(origin+i);
                layer+=.00018*(target-layer);
                double width=wide*(.38+.94*layer)*(.42+.68*sustain);
                l+=a*width;r+=b*width;
            }
            voice+=(Math.Abs(s)-voice)*(Math.Abs(s)>voice?.006:.00012);
            duck=1/(1+voice*10);
            if(send>0){
                double z=echo[cursor];
                low+=.022*(s-low);high+=.46*(s-low-high);smoothed+=.42*(z-smoothed);
                echo[cursor]=high+.28*smoothed;
                if(++cursor==echo.Length)cursor=0;
                double repeat=z*send*(.33+.67*duck);l+=repeat;r+=repeat;
            }
            if(bus!=null){
                double repeat=bus.Run(s,track,k,phase/960.0)*.012*follow*(.33+.67*duck);
                l+=repeat;r+=repeat;
            }
            if(room!=null){
                double a,b;int j=i-1104;
                double input=j>=0&&j<dry.Length?dry[j]:0;
                room.Run(followRoom?input*verb:input,out a,out b);
                roomEnvelope+=(voice-roomEnvelope)*(voice>roomEnvelope?.002:.00010);
                double mix=(followRoom?1:verb)*(.52+.48/(1+roomEnvelope*16));l+=a*mix;r+=b*mix;
            }
            output[2*i]=(float)l;output[2*i+1]=(float)r;
        }
        return output;
    }
 }
}
