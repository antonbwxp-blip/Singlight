using System;
using System.IO;

namespace VoiceRoom {
 // Immutable song-frame windows shared by full renders and live preview pages.
 internal sealed class LyricGate {
    const int Ms=Audio.Rate/1000,Attack=180*Ms,Release=300*Ms;
    const int LeadIn=450*Ms,Hang=600*Ms,MinSilence=100*Ms;
    // Keep the outer ramps clear of the phrase fade, even after timing correction.
    internal const int TailMargin=Release,AnalysisMargin=160*Ms+TailMargin;
    readonly int[] windows;
    LyricGate(int[] pairs){windows=pairs;}
    internal static LyricGate Create(Arrangement score,int mode){
        if(score==null||score.Words==null||score.Words.Length==0)return null;
        var pairs=new System.Collections.Generic.List<int>();
        bool duet;
        foreach(var word in LyricStage.ShownLyrics(score,mode,out duet).Words){
            if(!(word.Start>=0&&word.End>word.Start&&word.End<=(int.MaxValue/Audio.Rate)-1))continue;
            // Preserve soft consonants, natural releases and quick breaths.
            int first=(int)Math.Round(word.Start*Audio.Rate)-LeadIn;
            int last=(int)Math.Round(word.End*Audio.Rate)+Hang;
            int n=pairs.Count;
            if(n>0&&first<=pairs[n-1]+MinSilence)pairs[n-1]=Math.Max(pairs[n-1],last);
            else{pairs.Add(first);pairs.Add(last);}
        }
        return pairs.Count==0?null:new LyricGate(pairs.ToArray());
    }
    // Extend only an already voiced phrase. Never open a closed window for a
    // separate sound during a rest. Work on the take, not the shared score.
    internal LyricGate FollowReleases(float[] mic,int origin){
        const int hop=20*Ms;
        var low=new float[280];
        var pairs=(int[])windows.Clone();
        for(int k=1;k<pairs.Length;k+=2){
            int end=windows[k]-Hang-origin;
            int limit=Math.Min(end+2500*Ms,mic.Length-low.Length*6);
            if(k+1<pairs.Length)limit=Math.Min(limit,windows[k+1]-origin);
            if(end<0||limit<=end)continue;
            int last=end,hits=0;
            double floor=.0009;
            for(int at=Math.Max(0,end-120*Ms);at<=limit;at+=hop){
                double mean=0,power=0;
                for(int i=0,j=at;i<low.Length;i++,j+=6){
                    float v=(mic[j]+mic[j+1]+mic[j+2]+mic[j+3]+mic[j+4]+mic[j+5])/6;
                    low[i]=v;mean+=v;
                }
                mean/=low.Length;
                for(int i=0;i<low.Length;i++){
                    low[i]-=(float)mean;power+=low[i]*low[i];
                }
                double rms=Math.Sqrt(power/low.Length);
                if(rms>floor&&BreathFilter.Periodic(low,0,.36)){
                    if(at<=end+60*Ms)hits++;
                    last=at+hop;floor=Math.Max(floor,rms*.09);
                }
                if((at>=end+60*Ms&&hits<2)||at-last>100*Ms)break;
            }
            if(hits<2||last<=end)continue;
            int stop=last+origin+Hang;
            if(k+1<pairs.Length&&stop+MinSilence>=windows[k+1])stop=windows[k+1];
            pairs[k]=Math.Max(pairs[k],stop);
        }
        return new LyricGate(pairs);
    }
    static void Ramp(float[] audio,int channels,int first,int length,bool up){
        int end=Math.Min(audio.Length/channels,first+length);
        for(int i=Math.Max(0,first);i<end;i++){
            float t=(float)(i-first)/length;
            if(!up)t=1-t;
            float gain=t*t*(3-2*t);
            for(int c=0;c<channels;c++)audio[i*channels+c]*=gain;
        }
    }
    internal void Apply(float[] audio,int channels,int origin,int margin=0){
        int count=audio.Length/channels,cursor=0;
        for(int k=0;k<windows.Length;k+=2){
            int first=windows[k]-origin-margin,last=windows[k+1]-origin+margin;
            if(first>=count)break;
            // Merge padded windows before clipping to a preview page.
            while(k+2<windows.Length&&windows[k+2]-origin-margin<=last){
                k+=2;last=windows[k+1]-origin+margin;
            }
            if(last<=0)continue;
            if(first>cursor)Array.Clear(audio,cursor*channels,(first-cursor)*channels);
            Ramp(audio,channels,first,Attack,true);
            Ramp(audio,channels,last-Release,Release,false);
            cursor=Math.Min(count,last);
            if(cursor==count)break;
        }
        if(cursor<count)Array.Clear(audio,cursor*channels,(count-cursor)*channels);
    }
 }

 internal class Settings {
    internal Arrangement BreathCues,ChoirCues;
    internal LyricGate Lyrics;
    public bool Trim=true,TrimMusic,AutoTiming;
    public int CutIn=-1,CutOut=-1;
    public bool Bypass,MasterMix;
    public Performance Study;
    public SingerProfile Personal;
    internal ReferenceSound Shape;
    internal PartPlan Parts;

    public byte[] SongGuide;

    public int GuideOffset;
    internal int[] SingerEntries,BackingOverlaps;
    internal int SongOrigin;
    // Round-trip delay in 48 kHz frames for this take. Delay is the
    // independent manual adjustment, in milliseconds.
    public int MicDelay;
    // Song frame at microphone start. Keep the raw take short and retain
    // the whole accompaniment for export, even after a late punch-in.
    internal int TakeStart;
    internal int CaptureOrigin{get{return TakeStart-MicDelay;}}
    public Effects Fx=Effects.Preset(0);
    public Settings Copy(){var s=(Settings)MemberwiseClone();s.Fx=Fx.Copy();return s;}
    // Keep the preset intact. The preview and final render consume the
    // same effective settings, including effects with automatic defaults.
    public Settings ForPlayback(){
        var s=Copy();var f=s.Fx;
        if(!f.AnyGroup)s.Bypass=true;
        if(!f.EssentialsOn){
            f.Wet=100;f.Reverb=f.Blend=s.Reduction=0;
        }
        if(!f.HarmoniesOn)f.Harmony=0;
        if(!f.MicrophoneOn){f.Bass=f.Mid=f.Treble=f.AutoEq=f.SmartEq=f.Adapt=f.Declip=0;s.Personal=null;}
        if(!f.DynamicsOn)f.Body=f.Clarity=f.Air=f.Comp=f.Ess=f.Breath=f.Level=f.LearnedMaster=0;
        if(!f.SpaceOn){f.Drive=f.Width=f.Echo=0;f.Decay=110;f.Time=240;}
        // Keep the manual settings intact. Match once, in song time, at the
        // effect sends so a streaming page and a full render follow the same curve.
        if(!f.EssentialsOn||s.Bypass||s.Shape==null||s.Shape.Space==null)f.MatchEffects=0;
        return s;
    }
    public int Voice=100;
    public int Reduction=68,Music=65,Delay=0;
 }
 internal class Result {
    // A changed input invalidates analysis even if the guide did not change.
    internal WeakReference Input;
    // From/To bound the microphone contribution to Mix only. Vocal starts
    // at sample zero of the take, even when the backing is cropped.
    public int From,To,MixFrom,Shift,VocalChannels=1,DetectedFrom,DetectedTo;
    public double Peak;
    public bool Quiet;
    internal LyricGate Lyrics,ResolvedGate;
    internal int LyricDelay,FirstVoice;
    public byte[] ReferenceGuide;
    public TakeAnalysis Analysis;
    public Performance Study;
    public double MatchDry=1,MatchWet=1;
    internal double BreathLevel;
    internal double[] PhraseBalance;
    internal VocalMaster.Plan Learned;
    public double InputGain=1,OutputGain=1,MixVocalGain=1,MusicGain=1;
    public int GuideNudge,AutoShift;
    public TakeAnalysis Profile;
    public VoiceMask.Profile NoiseProfile=new VoiceMask.Profile();
    public float[] Vocal,Mix;
 }
 // Linked 5 ms energy measurements. Look ahead in the existing buffers,
 // never shift a note or delay the instrumental relative to the voice.
 internal static class VocalBalance {
    const int Hop=Audio.Rate/200;
    static double Bound(double v,double lo,double hi){return Math.Max(lo,Math.Min(v,hi));}
    static double[] Power(float[] samples,int channels,int origin,int frames,int limit){
        var sum=new double[(frames+Hop-1)/Hop+1];
        for(int k=1;k<sum.Length;k++){
            int a=Math.Max(0,origin+(k-1)*Hop),b=Math.Min(limit,origin+Math.Min(frames,k*Hop));
            double p=0;
            for(int i=a*channels;i<b*channels;i++)p+=samples[i]*samples[i];
            sum[k]=sum[k-1]+p/(Hop*channels);
        }
        return sum;
    }
    static double Mean(double[] p,int a,int b){
        a=Math.Max(0,a);b=Math.Min(p.Length-1,b);
        return b<=a?0:(p[b]-p[a])/(b-a);
    }
    static void Apply(float[] samples,int channels,double[] gain){
        for(int k=0;k<gain.Length-1;k++){
            double a=gain[k],b=gain[k+1];
            if(a==1&&b==1)continue;
            int end=Math.Min(samples.Length,(k+1)*Hop*channels);
            for(int i=k*Hop*channels,j=0;i<end;i+=channels,j++){
                float scale=(float)(a+(b-a)*j/Hop);
                samples[i]*=scale;
                if(channels==2)samples[i+1]*=scale;
            }
        }
    }
    // Find a clear first attack above the room noise in the trimmed microphone.
    // Use the singer's own level. A quiet, sustained start or a swell opts out.
    internal static int FindFirstVoice(float[] x,double level){
        int size=Hop*2,n=Math.Min(x.Length/size,500);
        double threshold=Math.Max(.0015,level*.12);
        int run=0;
        for(int j=0;j<n;j++){
            double p=0;
            for(int i=j*size;i<(j+1)*size;i++)p+=x[i]*x[i];
            run=p>threshold*threshold*size?run+1:0;
            if(run<5)continue;
            int at=(j+1-run)*size;
            if(at<16*size)return 0;
            double before=0,after=0;
            for(int i=at-14*size;i<at-size;i++)before+=x[i]*x[i];
            for(int i=at;i<at+5*size;i++)after+=x[i]*x[i];
            if(after*13<before*5*12)return 0;
            // Protect a soft pitched pickup below the level threshold.
            var small=new float[at/6];var corr=new double[114];
            for(int i=0;i<small.Length;i++)
                for(int k=0;k<6;k++)small[i]+=x[i*6+k]/6;
            for(int i=240;i<small.Length-240;i+=160)
                if(Pitch.Detect(small,i,corr)>0)return 0;
            return at;
        }
        return 0;
    }
    internal static void EaseLeadIn(float[] x,int at,int clock,double strength){
        if(at<=0||strength<=0)return;
        // Noise reduction only. Ease back to unity 40 ms ahead of the pickup.
        double floor=Math.Pow(10,-Math.Min(15,50*strength)/20);
        int end=at-8*Hop-clock;
        int count=Math.Min(end,x.Length);
        if(count<=0)return;
        // A brief click before the breath can be much louder than the room.
        // Limit only isolated peaks, with a short ramp on each side.
        var peaks=new double[(count+Hop-1)/Hop];
        for(int i=0;i<count;i++)peaks[i/Hop]=Math.Max(peaks[i/Hop],Math.Abs(x[i]));
        var gain=new double[peaks.Length+1];
        for(int k=0;k<gain.Length;k++)gain[k]=1;
        for(int k=3;k+3<peaks.Length;k++){
            double side=Math.Max(.005,Math.Max(peaks[k-3],peaks[k+3]));
            if(peaks[k]>.03&&peaks[k]>4*side)gain[k]=gain[k+1]=floor;
        }
        for(int i=0;i<count;i++){
            int k=i/Hop;
            double t=Math.Min(1,(end-i)/(32.0*Hop)),d=(i%Hop)/(double)Hop;
            double scale=1-(1-floor)*t*t*(3-2*t);
            x[i]*=(float)(scale*(gain[k]+(gain[k+1]-gain[k])*d*d*(3-2*d)));
        }
    }
    internal static void Soften(float[] vocal,int channels,double strength){
        if(strength<=0||vocal.Length==0)return;
        int frames=vocal.Length/channels;
        var power=Power(vocal,channels,0,frames,frames);
        var gain=new double[power.Length];
        for(int i=0;i<gain.Length;i++)gain[i]=1;
        for(int k=0;k<gain.Length-1;k++){
            double hit=Mean(power,k,k+3);
            if(hit<.004)continue;
            double before=Mean(power,k-14,k-2);
            if(hit<3.16*(before+.0004))continue;
            // A loud, abrupt start and a brief overshoot matter more than
            // a normal breath-to-vowel transition or a slow crescendo.
            double after=Mean(power,k+10,k+30);
            double rise=10*Math.Log10(hit/(before+.0004));
            double excess=10*Math.Log10(hit/.012);
            double overshoot=10*Math.Log10(hit/Math.Max(.012,after));
            double cut=Math.Min(5.5,Math.Min((rise-5)*.47,excess*.56+Math.Max(0,overshoot)*.40));
            // A moderate note can also jump out of a very quiet lead-in.
            // Only ease sustained, abrupt rises. Do not chase normal syllables.
            if(k>=12&&after>.004&&rise>10)
                cut=Math.Max(cut,Math.Min(3,(rise-10)*.68));
            if(cut<.35)continue;
            double depth=1-Math.Pow(10,-cut*strength/20);
            // Start 15 ms early, hold for 20 ms, release over 100 ms.
            // Take the deepest envelope, never stack adjacent detections.
            for(int j=Math.Max(0,k-3);j<=k+24&&j<gain.Length;j++){
                double d=j<k?(k-j)/3.0:Math.Max(0,j-k-4)/20.0;
                gain[j]=Math.Min(gain[j],1-depth*(1-d*d*(3-2*d)));
            }
        }
        Apply(vocal,channels,gain);
    }
    // Follow phrases separately from the quick, cut-only entrance control.
    // Compare the two tracks before their faders. A bass drop or a cymbal hit
    // should matter less than sound competing with the singer in the midrange.
    const int Block=Audio.Rate/20;
    static double[] BandPower(float[] x,int channels,int start,int frames,int limit){
        var p=new double[(frames+Block-1)/Block];
        for(int c=0;c<channels;c++){
            double bass=0,top=0;
            for(int k=0;k<p.Length;k++){
                int a=Math.Max(0,start+k*Block),b=Math.Min(limit,start+Math.Min(frames,(k+1)*Block));
                double sum=0;
                for(int j=a*channels+c;j<b*channels;j+=channels){
                    double s=x[j];
                    bass+=.017*(s-bass);top+=.48*(s-top);
                    double mid=top-bass;
                    sum+=mid*mid+.08*s*s;
                }
                if(b>a)p[k]+=sum/((b-a)*channels);
            }
        }
        return p;
    }
    internal static double[] Phrases(float[] vocal,int channels,float[] backing,int at,int musicFrames){
        int frames=vocal.Length/channels;
        if(frames<2*Audio.Rate)return null;
        var v=BandPower(vocal,channels,0,frames,frames);
        var m=BandPower(backing,2,at,frames,musicFrames);
        var ratios=new double[v.Length];var active=new double[v.Length];
        int count=0;
        for(int i=0;i<v.Length;i++){
            if(v[i]<.025*.025||m[i]<.004*.004)continue;
            ratios[count]=m[i]/v[i];active[count++]=v[i];
        }
        if(count<30)return null;
        Array.Sort(ratios,0,count);Array.Sort(active,0,count);
        // The take's usual balance is neutral. Limit the influence of weak
        // syllables, and skip quiet gaps when measuring a phrase.
        int lo=(count-1)/2,hi=count/2;
        double center=Math.Sqrt(ratios[lo]*ratios[hi]),usual=Math.Sqrt(active[lo]*active[hi]);
        var db=new double[v.Length];
        for(int i=0;i<v.Length;i++){
            double voice=0,music=0;int n=0;
            for(int j=Math.Max(0,i-7);j<=Math.Min(v.Length-1,i+7);j++){
                if(v[j]<usual*.08||m[j]<.004*.004)continue;
                // Average block RMS to keep a single drum hit from steering a line.
                voice+=Math.Sqrt(v[j]);music+=Math.Sqrt(m[j]);n++;
            }
            if(n<3)continue;
            voice/=n;music/=n;
            double error=10*Math.Log10(music*music/(center*Math.Max(voice*voice,usual*.5)));
            double correction=Math.Sign(error)*Math.Max(0,Math.Abs(error)-.65);
            db[i]=Bound(.88*correction,-7,6)*Bound((voice*voice/usual-.08)/.25,0,1);
        }
        // Zero-phase smoothing across short pauses, with a bounded slew rate.
        for(int i=db.Length-2;i>=0;i--)db[i]=db[i+1]+Bound(.25*(db[i]-db[i+1]),-.8,.8);
        for(int i=1;i<db.Length;i++)db[i]=db[i-1]+Bound(.25*(db[i]-db[i-1]),-.8,.8);
        // Return to unity in rests. Limit both sides of each return so a
        // very short gap or a sharp cutoff cannot cause a gain step.
        for(int i=0;i<db.Length;i++){
            double song=0,sung=0;
            for(int j=Math.Max(0,i-2);j<=Math.Min(v.Length-1,i+2);j++){
                song+=m[j];sung+=v[j];
            }
            if(song<5*.003*.003||db[i]>0&&sung<5*.012*.012)db[i]=0;
        }
        for(int i=db.Length-2;i>=0;i--)db[i]=Bound(db[i],db[i+1]-1,db[i+1]+1);
        for(int i=1;i<db.Length;i++)db[i]=Bound(db[i],db[i-1]-1,db[i-1]+1);
        return db;
    }
    static double PhraseDb(double[] db,int frame){
        if(db==null||frame<0)return 0;
        int pos=Math.Max(0,frame-Block/2),k=pos/Block;
        if(k>=db.Length)return 0;
        return k+1==db.Length?db[k]:db[k]+(db[k+1]-db[k])*(pos%Block)/Block;
    }
    // Return a gain curve for the mix bus only. Measure before the user's
    // vocal fader, so raising the fader never fights a gain controller.
    internal static double[] Ride(float[] vocal,int channels,float[] backing,int at,int musicFrames,double musicGain,double blend,double[] phrases=null,int offset=0){
        if(blend<=0||musicGain<=0)return null;
        int frames=vocal.Length/channels;
        var v=Power(vocal,channels,0,frames,frames);
        var m=Power(backing,2,at,frames,musicFrames);
        var level=new double[v.Length];
        for(int k=0;k<level.Length;k++){
            // A quiet lead-in can hide a loud entrance in the longer average.
            // Also measure the next 100 ms, with a little extra headroom.
            double voice=Math.Sqrt(Math.Max(Mean(v,k-26,k+20),.71*Mean(v,k,k+20)));
            double bed=musicGain*Math.Sqrt(Mean(m,k-38,k+26));
            // Allow some space for an exposed vocal over very sparse music.
            // Don't boost a gap, lower the backing, or ride an a cappella.
            double target=.084+.09*Math.Min(.24,bed);
            double density=Bound((bed-.055)/.085,0,1);
            double cut=Bound(20*Math.Log10(Math.Max(1,voice/target))*.78+
                1.15*density*Bound((voice-.045)/.055,0,1),0,5);
            level[k]=cut*Bound(bed/.02,0,1);
        }
        // Smooth in dB in both directions. Start easing before the next
        // syllable, with a slower release across short breaks.
        for(int i=level.Length-2;i>=0;i--)level[i]=Math.Max(level[i],level[i+1]*.93);
        for(int i=1;i<level.Length;i++)level[i]=Math.Max(level[i],level[i-1]*.973);
        double follow=1-(1-blend)*(1-blend);
        for(int i=0;i<level.Length;i++){
            double change=PhraseDb(phrases,offset+i*Hop);
            if(change!=0){
                // Ease back to unity through rests, including effects tails.
                double song=Mean(m,i-32,i+32),sung=Mean(v,i-32,i+32);
                change*=Bound(song/.000025,0,1);
                if(change>0)change*=Bound((sung-.000225)/.000675,0,1);
            }
            level[i]=Math.Pow(10,(change*follow-level[i]*blend)/20);
        }
        return level;
    }
    internal static double Gain(double[] ride,int frame){
        if(ride==null||frame<0)return 1;
        int k=frame/Hop;
        return k+1>=ride.Length?1:ride[k]+(ride[k+1]-ride[k])*(frame%Hop)/Hop;
    }
 }
 // Detect on the mono vocal before compression and apply the envelope after
 // leveling. The original samples, backing track and effect tails stay separate.
 internal static class BreathFilter {
    const int Hop=480; // 10 ms at 48 kHz
    internal static bool Periodic(float[] x,int at,double threshold=.22){
        // A stable period in the 8 kHz signal protects quiet sung notes.
        const int width=160;
        if(at<0||at+width+114>x.Length)return false;
        double a=0;
        for(int i=0;i<width;i++)a+=x[at+i]*x[at+i];
        double b=a;
        for(int lag=1;lag<=114;lag++){
            b+=x[at+width+lag-1]*x[at+width+lag-1]-x[at+lag-1]*x[at+lag-1];
            if(lag<7)continue;
            double dot=0;
            for(int i=0;i<width;i++)dot+=x[at+i]*x[at+i+lag];
            if(dot>0&&dot*dot>threshold*a*Math.Max(1e-14,b))return true;
        }
        return false;
    }
    internal static double[] Detect(float[] samples,double level){
        int frames=samples.Length/Hop;
        var gain=new double[frames+1];
        if(frames<12||level<.0001)return gain;
        var low=new float[frames*80];
        for(int k=0,i=0;k<low.Length;k++,i+=6)
            low[k]=(samples[i]+samples[i+1]+samples[i+2]+samples[i+3]+samples[i+4]+samples[i+5])/6;
        double last=0;
        for(int f=0;f<frames;f++){
            double power=0,rough=0,mid=0;
            for(int i=f*Hop,end=i+Hop;i<end;i++){
                double v=samples[i],d=v-last;last=v;
                power+=v*v;rough+=d*d;
            }
            // Exclude silence, full-volume words, rumble and bright sibilants.
            double ratio=Math.Sqrt(power/Hop)/level;
            if(ratio<.009||ratio>.52||rough<.009*power||rough>1.25*power)continue;
            for(int i=f*80+1,end=i+79;i<end;i++){
                double d=low[i]-low[i-1];mid+=d*d;
            }
            if(mid*6<.11*power||Periodic(low,f*80-96))continue;
            gain[f]=Math.Min(1,(.52-ratio)/.19);
        }
        // Allow a single irregular frame within an inhale. Require 120 ms
        // and feather both edges so a consonant or pickup stays articulate.
        for(int i=1;i<frames-1;i++)
            if(gain[i]==0)gain[i]=Math.Min(gain[i-1],gain[i+1]);
        for(int i=0;i<frames;){
            if(gain[i]==0){i++;continue;}
            int start=i;double confidence=0;
            while(i<frames&&gain[i]>0)confidence+=gain[i++];
            int length=i-start;
            confidence=length<12?0:confidence/length;
            for(int k=start;k<i;k++)
                gain[k]=confidence*Math.Min(1,Math.Min((k-start)/4.0,(i-k-1)/5.0));
        }
        return gain;
    }
    // A deep inhale can resonate at a stable pitch. Look for a patch of
    // turbulent air before a phrase, then follow it through short resonances.
    // Analyze the mic before noise reduction and automatic EQ narrow the noise.
    internal static void BeforePhrases(float[] raw,int from,int length,int origin,Arrangement score,double level,double[] gain){
        if(score==null||level<=.0001)return;
        int last=-1,row=-1;double end=-1,startOfLast=-1;
        var low=new float[360];var delta=new float[360];
        foreach(var word in score.Words){
            double gap=word.Start-end;
            bool pause=gap>.30;
            bool entry=pause||row!=word.Row||word.BreakBefore;
            double previous=pause?end:startOfLast+.20;
            end=word.End;row=word.Row;startOfLast=word.Start;
            if(!entry)continue;
            int cue=(int)Math.Round((word.Start*Audio.Rate-origin)/Hop);
            int first=Math.Max(0,Math.Max(cue-58,(int)Math.Ceiling((previous*Audio.Rate-origin)/Hop)+6));
            int stop=Math.Min(length/Hop,cue-2);
            first=Math.Max(first,last+1);
            if(stop-first<12)continue;
            var airy=new bool[stop-first];
            var safe=new bool[stop-first];
            for(int f=first;f<stop;f++){
                int offset=from+f*Hop;
                double power=0,rough=0,prior=raw[offset];
                for(int i=offset;i<offset+Hop;i++){
                    double v=raw[i],diff=v-prior;
                    prior=v;power+=v*v;rough+=diff*diff;
                }
                double rms=Math.Sqrt(power/Hop)/level;
                if(rms<.012||rms>.82||rough>.095*power||rough<.00046*power)continue;
                // Protect sustained vowels using both pitch coherence and
                // high-frequency coherence. Airflow can fool just the first.
                int at=offset-720;
                if(at<0||at+360*6>raw.Length)continue;
                for(int i=0;i<low.Length;i++,at+=6){
                    low[i]=(raw[at]+raw[at+1]+raw[at+2]+raw[at+3]+raw[at+4]+raw[at+5])/6;
                    if(i!=0)delta[i]=low[i]-low[i-1];
                }
                bool tone=Periodic(low,40,.68)&&Periodic(delta,40,.42);
                safe[f-first]=!tone&&rms<.76;
                airy[f-first]=!tone&&rough>.0013*power&&rms<.70&&!Periodic(delta,40,.30);
            }
            // Pick the strongest run, allowing a few uneven frames in the
            // middle but never masking a sustained voiced attack.
            int left=0,right=-1,best=0,begin=-1,hits=0,seeds=0,miss=0;
            for(int k=0;k<safe.Length;k++){
                if(!safe[k]){
                    if(++miss>=4){begin=-1;seeds=hits=0;}
                    continue;
                }
                if(begin<0)begin=k;
                miss=0;hits++;
                if(airy[k])seeds++;
                if(seeds<(gap>1?4:pause?5:8)||hits<11||k-begin<11||hits+seeds<=best)continue;
                left=begin;right=k;best=hits+seeds;
            }
            if(right<0)continue;
            // After a long rest, a brief pitched sound (often bleed from the
            // backing) can interrupt the inhale. Continue only if another
            // noisy stretch follows it, and release before the lyric starts.
            if(gap>1){
                int more=0,air=0,skipped=0;
                for(int k=right+1;k<safe.Length;k++){
                    if(!safe[k]){
                        if(++skipped>12)break;
                        continue;
                    }
                    more++;
                    if(airy[k])air++;
                    if(more>=6&&air>0)right=k;
                }
            }
            int start=first+Math.Max(0,left-2),finish=first+right;
            for(int f=start;f<=finish;f++)
                gain[f]=Math.Max(gain[f],Math.Min(1,Math.Min((f-start)/3.0,(finish-f)/4.0)));
            last=finish;
        }
    }
    internal static void Apply(float[] samples,double[] detected,int amount){
        double db=.14*Math.Min(100,Math.Max(0,amount))+.18*Math.Max(0,Math.Min(100,amount)-45);
        double depth=1-Math.Pow(10,-db/20);
        for(int f=0;f+1<detected.Length;f++){
            if(detected[f]==0&&detected[f+1]==0)continue;
            double g=1-depth*detected[f],step=depth*(detected[f]-detected[f+1])/Hop;
            for(int i=f*Hop,end=i+Hop;i<end;i++,g+=step)samples[i]*=(float)g;
        }
    }
 }
 internal static class Master {
    const int R=Audio.Rate,B=480;
    static double Limit(double a,double min,double max){return Math.Min(max,Math.Max(min,a));}
    static double[] Levels(float[] v,int step){
        var rms=new double[(v.Length+step-1)/step];for(int j=0;j<rms.Length;j++){
            double sum=0;int end=Math.Min(v.Length,(j+1)*step);
            for(int i=j*step;i<end;i++)sum+=v[i]*v[i];
            rms[j]=Math.Sqrt(sum/step);
        }
        return rms;
    }
    internal static double RefLevel(float[] v){
        var levels=Levels(v,2400);Array.Sort(levels);int above=Array.BinarySearch(levels,levels[levels.Length-1]*.035);
        if(above<0)above=~above;
        return Math.Max(.00001,levels[Math.Min(levels.Length-1,above+(int)((levels.Length-above)*.76))]);
    }
    // A run of energy is required at either boundary. A stray impulse is insufficient.
    static int FindEdge(double[] a,double gate,bool reverse){
        int n=a.Length;
        for(int i=0;i<n;i++){
            if(a[reverse?n-1-i:i]<gate)continue;
            int on=0;for(int j=i;j<Math.Min(n,i+14);j++)if(a[reverse?n-1-j:j]>=gate)on++;
            if(on>=8){
                int start=i;
                for(int j=i-1;j>=Math.Max(0,i-28);j--){
                    if(a[reverse?n-1-j:j]<gate*.52)break;start=j;
                }
                // Protect breaths, soft attacks and the last syllable. Still stop at
                // an isolated loud click instead of pulling it into the vocal.
                int pad=reverse?50:30;
                for(int j=start-1;j>=Math.Max(0,start-pad);j--){
                    if(a[reverse?n-1-j:j]>gate*1.5)return j+1;
                }
                return Math.Max(0,start-pad);
            }
        }
        return -1;
    }
    internal static Result Bounds(float[] v,bool trim){
        var r=new Result{To=v.Length};
        var a=Levels(v,B);var ranked=(double[])a.Clone();Array.Sort(ranked);
        foreach(float s in v)r.Peak=Math.Max(r.Peak,Math.Abs(s));
        double top=ranked[Math.Max(0,Math.Min(a.Length-1,(int)(a.Length*.985)))];
        double background=ranked[a.Length/8];
        double gate=Math.Max(.00065,Math.Max(top*.028,Math.Min(background*2.4,top*.63)));
        if(top<.001&&ranked[a.Length-1]>.001)gate=Math.Max(.00065,ranked[a.Length-1]*.02);
        int left=FindEdge(a,gate,false),right=FindEdge(a,gate,true);
        r.Quiet=left<0||right<0||r.Peak<.002;
        if(!r.Quiet&&trim&&v.Length-(left+right)*B>R*.10){
            r.From=left*B;r.To=v.Length-right*B;
        }
        return r;
    }
    static void Fade(float[] x,int channels){
        int n=x.Length/channels,l=Math.Min(n/2,720),r=Math.Min(n/2,1920);
        for(int i=0;i<l;i++)for(int k=0;k<channels;k++)x[i*channels+k]*=(float)(.5-.5*Math.Cos(Math.PI*i/l));
        for(int i=0;i<r;i++)for(int k=0;k<channels;k++)x[(n-i-1)*channels+k]*=(float)(.5-.5*Math.Cos(Math.PI*i/r));
    }
    // Look ahead in 5 ms blocks and keep a smooth release. Linked channels preserve the stereo image.
    // Final stereo pass. Both channels share detection and gain; no sample
    // delay is introduced, so the mix and live preview keep the song clock.
    internal static void MasterMix(float[] x){
        const int block=240;
        int frames=x.Length/2;
        if(frames==0)return;
        var bodyL=new VocalProcessor.Band(310,0.99,.78);
        var bodyR=bodyL;
        var airL=new VocalProcessor.Band(7400,1,.707,true);
        var airR=airL;
        double power=0,body=0,air=0,gain=.91,cut=0,shelf=0;
        double lastGain=gain,lastCut=cut,lastShelf=shelf;
        for(int first=0;first<frames;first+=block){
            int end=Math.Min(frames,first+block);
            double energy=0,mid=0,top=0;
            double dg=(gain-lastGain)/block,dc=(cut-lastCut)/block,ds=(shelf-lastShelf)/block;
            for(int j=first*2;j<end*2;j+=2){
                double l=x[j],r=x[j+1];
                double ml=bodyL.Tick(l)-l,mr=bodyR.Tick(r)-r;
                double hl=airL.Tick(l)-l,hr=airR.Tick(r)-r;
                energy+=l*l+r*r;mid+=ml*ml+mr*mr;top+=hl*hl+hr*hr;
                x[j]=(float)((l-lastCut*ml+lastShelf*hl)*lastGain);
                x[j+1]=(float)((r-lastCut*mr+lastShelf*hr)*lastGain);
                lastGain+=dg;lastCut+=dc;lastShelf+=ds;
            }
            // Use a soft knee around -18 dB RMS and cap compression at 2 dB.
            double scale=.5/(end-first);
            energy*=scale;
            power+=(energy-power)*(energy>power?.19:.035);
            double over=10*Math.Log10(power+1e-12)+18;
            double knee=over<=-4?0:over>=4?over:(over+4)*(over+4)/16;
            double desired=.91*Math.Pow(10,-Math.Min(2,knee*.20)/20);
            gain+=(desired-gain)*(desired<gain?.28:.085);
            // Broad, slow spectral balance. Avoid brightening rests and hiss.
            body+=.035*(mid*scale-body);air+=.035*(top*scale-air);
            double weight=power/(power+.001);
            cut+=.025*(weight*Limit((body/(power+1e-9)-.002)*240,0,.86)-cut);
            shelf+=.025*(weight*Limit((.00052-air/(power+1e-9))*1450,-.66,.54)-shelf);
        }
        // Find sample peaks and estimate peaks halfway between samples.
        // Back-fill a 5 ms attack, then recover slowly after each transient.
        const int hop=48;
        var ceiling=new double[(frames+hop-1)/hop+1];
        ceiling[ceiling.Length-1]=1;
        for(int b=ceiling.Length-2;b>=0;b--){
            double peak=.875;
            for(int j=b*hop*2,end=Math.Min(x.Length,j+hop*2);j<end;j++){
                peak=Math.Max(peak,Math.Abs(x[j]));
                if(j>=2&&j+4<x.Length)
                    peak=Math.Max(peak,Math.Abs((9.0*(x[j]+x[j+2])-x[j-2]-x[j+4])/16));
            }
            ceiling[b]=.875/peak;
        }
        double current=1;
        for(int b=0;b<ceiling.Length-1;b++){
            double limit=ceiling[b];
            for(int ahead=1;ahead<=5&&b+ahead<ceiling.Length;ahead++)
                limit=Math.Min(limit,1-(1-ceiling[b+ahead])*(6-ahead)/5);
            double next=Math.Min(limit,current+.012*(1-current));
            current=Math.Min(current,ceiling[b]);
            for(int i=0;i<hop&&b*hop+i<frames;i++){
                int j=(b*hop+i)*2;
                float value=(float)(current+(next-current)*i/hop);
                x[j]*=value;x[j+1]*=value;
            }
            current=next;
        }
        Fade(x,2);
    }
    static void Finish(float[] x,int ch,double gain){
        int step=240*ch;double[] peaks=new double[(x.Length+step-1)/step+1];
        for(int b=0;b<peaks.Length-1;b++){
            double p=0;for(int i=b*step;i<Math.Min(x.Length,(b+1)*step);i++)p=Math.Max(p,Math.Abs(x[i]));peaks[b]=p;
        }
        double g=Math.Min(gain,.875/(peaks[0]+1e-9));
        for(int j=0;j<peaks.Length-1;j++){
            double desired=Math.Min(gain,.875/(Math.Max(peaks[j],peaks[j+1])+1e-9));
            double to=desired<g?desired:g+.048*(desired-g);
            for(int i=0;i<step&&j*step+i<x.Length;i++)x[j*step+i]*=(float)(g+(to-g)*(i/ ch+1)/(step/ch));
            g=to;
        }
        Fade(x,ch);
    }
    // The guide has one pitch sample per 20 ms, including the video count-in.
    // Estimate consistent lead/lag only, never stretch an individual syllable.
    internal static int GuideShift(float[] input,byte[] guide,int delay){
        if(guide==null||input.Length<3*R)return 0;
        var energy=Levels(input,960);
        double gate=Math.Max(.001,RefLevel(input)*.22);
        int best=0,blocks=(int)Math.Round(delay/960.0);double peak=0,baseline=0;
        for(int shift=-8;shift<=8;shift++){
            double common=0,v=0,g=0;int starts=0;
            for(int k=2;k<energy.Length;k++){
                int t=k+shift+blocks;
                if(t<2||t>=guide.Length)continue;
                bool sung=energy[k]>gate,reference=guide[t]!=0;
                if(sung)v++;if(reference)g++;
                if(sung&&reference)common++;
                if(reference&&guide[t-1]==0&&guide[t-2]==0)starts++;
            }
            if(starts<4||Math.Min(g,v)<60)continue;
            double score=2*common/(v+g);
            if(shift==0)baseline=score;
            if(score>peak){peak=score;best=shift;}
        }
        return peak>.55&&peak-baseline>.035?best*960:0;
    }
    static void BlendDry(float[] wet,float[] dry,double ratio){
        for(int i=0;i<wet.Length;i++)wet[i]=(float)(dry[i]+ratio*(wet[i]-dry[i]));
    }
    static float[] FinishVoice(float[] part,float[] raw,int start,Settings settings,Result r,Result reference,LyricGate gate,int songAt,int clock,double wet,bool mixing){
        var fx=settings.Fx;
        Fade(part,1);
        var voice=VocalProcessor.Space(part,fx,out r.VocalChannels,clock+start,reference!=null,settings.Shape,songAt);
        if(fx.Harmony>0&&r.Study!=null)Pitch.Harmonize(part,voice,fx.HarmonyMode,r.Study.Key,fx.Harmony);
        double gain=reference==null?Limit(.149/RefLevel(voice),.12,4):
            mixing?reference.MixVocalGain:reference.OutputGain;
        if(mixing)r.MixVocalGain=gain;else r.OutputGain=gain;
        Finish(voice,r.VocalChannels,gain);
        if(fx.DynamicsOn&&fx.Comp>0)
            VocalBalance.Soften(voice,r.VocalChannels,Math.Min(1,fx.Comp/55.0)*fx.CompWet*.01);
        if(wet<1){
            for(int i=0;i<voice.Length;i++){
                int t=i/r.VocalChannels;
                double original=t<part.Length?raw[start+t]:0;
                voice[i]=(float)(original*(1-wet)+wet*voice[i]);
            }
        }
        if(gate!=null)gate.Apply(voice,r.VocalChannels,songAt,LyricGate.TailMargin);
        return voice;
    }
    public static Result Render(float[] raw,float[] backing,Settings settings,Action<int> progress,Result reference=null,int clock=0){
        bool preview=reference!=null;
        var input=preview?null:new WeakReference(raw);
        settings=settings.ForPlayback();
        settings.GuideOffset+=settings.CaptureOrigin;
        double wet=settings.Bypass?0:Limit(settings.Fx.Wet*.01,0,1);
        bool dryOnly=wet==0;
        if(raw.Length<R/6)throw new Exception("This take is too short. Record for at least a second.");
        var fx=settings.Fx;var analysis=new TakeAnalysis();
        // GuideOffset already includes the aligned page start during streaming.
        int lyricOrigin=settings.GuideOffset+settings.Delay*48;
        var mic=raw; // Keep the full inhale available even when the lyric gate opens late.
        var gate=settings.Lyrics;
        // Resolve once so live preview pages use the same release as the full take.
        if(gate!=null)gate=preview&&reference.Lyrics==gate&&reference.ResolvedGate!=null?
            reference.ResolvedGate:gate.FollowReleases(raw,lyricOrigin);
        bool pendingShift=gate!=null&&settings.AutoTiming&&!preview&&settings.Delay==0;
        if(gate!=null){
            raw=(float[])raw.Clone();
            // Keep room for the automatic timing correction before it is known.
            // Remove waiting noise before trim, voice analysis and effects.
            gate.Apply(raw,1,lyricOrigin,pendingShift?LyricGate.AnalysisMargin:0);
        }
        var filtered=dryOnly?raw:(float[])raw.Clone();
        if(!dryOnly)Smart.Repair(filtered,fx.Declip,analysis);double lp=0,lp2=0;
        if(!dryOnly&&fx.MicrophoneOn)for(int i=0;i<raw.Length;i++){
            lp+=.0072*(filtered[i]-lp);double s=filtered[i]-lp;lp2+=.0072*(s-lp2);filtered[i]=(float)(s-lp2);
        }
        var r=Bounds(filtered,true);r.Input=input;r.Lyrics=settings.Lyrics;r.ResolvedGate=gate;r.LyricDelay=settings.Delay;r.Peak=0;
        r.DetectedFrom=r.From;r.DetectedTo=r.To;
        bool manualRange=settings.Trim&&settings.CutIn>=0&&settings.CutOut>settings.CutIn&&settings.CutOut<=raw.Length;
        if(!settings.Trim||backing==null){r.From=0;r.To=raw.Length;}
        else if(manualRange){
            r.From=settings.CutIn;r.To=settings.CutOut;
        }
        foreach(var s in raw)r.Peak=Math.Max(r.Peak,Math.Abs(s));
        progress(8);
        r.Analysis=dryOnly?null:analysis;r.Profile=analysis;
        int reduction=preview?Smart.ApplyProfile(reference.Profile,fx,settings.Reduction,analysis):
            r.Quiet?settings.Reduction:Smart.Inspect(filtered,0,filtered.Length,fx,settings.Reduction,analysis);
        if(!dryOnly&&settings.Personal!=null)settings.Personal.Apply(fx,analysis);
        double strength=reduction*.01;
        double wetNoise=settings.Reduction==0?0:fx.NoiseWet*.01;
        float[] cleaned=!dryOnly&&strength>0&&wetNoise>0?new VoiceMask().Clean(filtered,strength,progress,preview&&reference.NoiseProfile.Low!=null?reference.NoiseProfile:r.NoiseProfile):filtered;
        if(cleaned!=filtered&&wetNoise<1)BlendDry(cleaned,filtered,wetNoise);
        r.ReferenceGuide=settings.SongGuide;
        r.Study=preview?reference.Study:settings.Study??Performance.Listen(raw,settings.SongGuide,settings.GuideOffset);
        // Correct only a steady lead/lag supported independently by voice
        // onsets and the melody guide. Never transfer a prior take's offset.
        if(!preview&&backing!=null&&r.ReferenceGuide!=null){
            r.GuideNudge=GuideShift(filtered,r.ReferenceGuide,settings.GuideOffset);
            r.AutoShift=48*MixAdvice.Timing(r.Study,r.GuideNudge,0);
        }
        int nudge=settings.AutoTiming&&settings.Delay==0?r.AutoShift:0;
        // Master the full take once. Only branch before time-based effects
        // when the mix needs a cut, so excluded audio cannot echo into it.
        var part=dryOnly?(float[])cleaned.Clone():cleaned;
        bool split=backing!=null&&(r.From!=0||r.To!=raw.Length);
        float[] mixVocal=null;
        lyricOrigin+=nudge;
        if(pendingShift){
            gate.Apply(part,1,lyricOrigin);
            // Align the untrimmed dry copy too, for parallel mixing and level matching.
            if(!dryOnly)gate.Apply(raw,1,lyricOrigin);
        }
        progress(76);
        if(dryOnly){r.Vocal=part;if(!preview)r.InputGain=Limit(.13/RefLevel(part),.06,15);}
        else{
            if(preview?!reference.Quiet:!r.Quiet)Smart.Equalize(part,fx,analysis);
            double[] breaths=null;
            if(fx.Breath>0){
                r.BreathLevel=preview&&reference.BreathLevel>0?reference.BreathLevel:RefLevel(part);
                breaths=BreathFilter.Detect(part,r.BreathLevel);
                if(settings.BreathCues!=null)BreathFilter.BeforePhrases(mic,0,part.Length,lyricOrigin,settings.BreathCues,RefLevel(mic),breaths);
            }
            r.InputGain=preview?reference.InputGain:Limit(.13/RefLevel(part),.06,15);
            r.FirstVoice=preview?reference.FirstVoice:VocalBalance.FindFirstVoice(part,.13/r.InputGain);
            VocalProcessor.Tone(part,fx,r.InputGain);
            VocalBalance.EaseLeadIn(part,r.FirstVoice,clock,strength*wetNoise);
            if(breaths!=null)BreathFilter.Apply(part,breaths,fx.Breath);
            // Analyze the actual processed voice before ambience and stereo
            // effects. Use the same settings throughout a streaming preview.
            if(fx.LearnedMaster>0){
                r.Learned=preview?reference.Learned:VocalMaster.Estimate(
                    VocalMaster.Measure(part,0,part.Length),VocalMasterWeights.Learned);
                VocalMaster.Apply(part,r.Learned,fx.LearnedMaster,1-.007*fx.Comp);
            }
            // Manual tone choices follow automatic corrections, before ambience and output gain.
            VocalProcessor.ManualEq(part,fx);
            progress(81);
        }
        if(split){
            var range=new float[r.To-r.From];Array.Copy(part,r.From,range,0,range.Length);
            mixVocal=dryOnly?range:FinishVoice(range,raw,r.From,settings,r,reference,gate,lyricOrigin+r.From,clock,wet,true);
        }
        if(!dryOnly)r.Vocal=FinishVoice(part,raw,0,settings,r,reference,gate,lyricOrigin,clock,wet,preview&&backing!=null);
        if(!split){mixVocal=r.Vocal;r.MixVocalGain=r.OutputGain;}
        // Preview matching can only turn the louder signal down.
        // Match Original and Mastered over the same full microphone timeline.
        if(!preview&&!dryOnly&&!r.Quiet){
            double dry=0,wetPower=0;
            for(int i=0;i<raw.Length;i++){
                dry+=raw[i]*raw[i];
                for(int c=0;c<r.VocalChannels;c++){
                    double sample=r.Vocal[i*r.VocalChannels+c];wetPower+=sample*sample/r.VocalChannels;
                }
            }
            if(dry>1e-6&&wetPower>1e-6){
                r.MatchDry=Math.Min(1,Math.Sqrt(wetPower/dry));r.MatchWet=Math.Min(1,Math.Sqrt(dry/wetPower));
            }
        }
        progress(89);
        if(backing!=null){
            int shift=(int)(settings.Delay*(R/1000.0))+nudge+settings.CaptureOrigin;
            int at=r.From+shift;
            // A short microphone take only limits the vocal. Keep the backing on
            // its own clock, including quiet fades, until explicitly cropped.
            int musicFrames=backing.Length/2;
            int voiceFrames=mixVocal.Length/r.VocalChannels;
            int begin=0,frames=Math.Max(musicFrames,voiceFrames+at);
            if(manualRange&&settings.TrimMusic){
                begin=Math.Max(0,at);frames=Math.Max(begin+1,r.To+shift);
            }
            r.MixFrom=begin;r.Shift=shift;
            frames=Math.Max(frames,begin+1);r.Mix=new float[(frames-begin)*2];
            r.MusicGain=preview?reference.MusicGain:Limit(.14/RefLevel(backing),.14,4);
            double mg=r.MusicGain*settings.Music/80.0;
            double blend=wet*fx.Blend*.01,musicPower=0;
            // Live pages share the whole take's reference and timeline. A new
            // target on every page would reset the balance in mid-phrase.
            if(blend>0&&mg>0&&settings.Voice>0)
                r.PhraseBalance=preview?reference.PhraseBalance:VocalBalance.Phrases(mixVocal,r.VocalChannels,backing,at,musicFrames);
            var ride=VocalBalance.Ride(mixVocal,r.VocalChannels,backing,at,musicFrames,mg,blend,
                r.PhraseBalance,preview?clock-reference.From:0);
            double[] bass=new double[2],roomL=new double[1397],roomR=new double[1699];
            // Only the mixed vocal gets this correction. Keep the original
            // take, the separate mastered vocal and the instrumental intact.
            var attacks=SingerAttack.ForTake(mixVocal,r.VocalChannels,settings.SingerEntries,settings.SongOrigin+at,settings.BackingOverlaps,
                settings.Music>0&&!dryOnly?settings.ChoirCues:null,(float)wet);
            int entry=0;
            for(int j=begin;j<frames;j++){
                float switchGain=SingerAttack.TakeGain(attacks,ref entry,j-at);
                double adapt=VocalBalance.Gain(ride,j-at);
                for(int ch=0;ch<2;ch++){
                    double voice=j>=at&&j-at<voiceFrames?mixVocal[(j-at)*r.VocalChannels+(r.VocalChannels==1?0:ch)]:0;
                    double music=j<musicFrames?mg*backing[2*j+ch]:0;
                    if(blend>0){
                        voice*=adapt;
                        musicPower+=.000053*(music*music-musicPower);
                        bass[ch]+=.033*(voice-bass[ch]);
                        double[] room=ch==0?roomL:roomR;int k=j%room.Length;
                        double reflection=room[k];room[k]=(voice-bass[ch])+.24*reflection;
                        double amount=Math.Min(1,musicPower*62);
                        voice+=blend*(-.145*amount*bass[ch]+.085*reflection);
                    }
                    r.Mix[(j-begin)*2+ch]=(float)(voice*switchGain*settings.Voice*.01+music);
                }
            }
            if(blend>0&&settings.Shape!=null&&settings.Music>0&&settings.Voice>0)
                settings.Shape.Match(r.Mix,begin+settings.SongOrigin,blend);
            if(settings.MasterMix)MasterMix(r.Mix);
            else Finish(r.Mix,2,.91);
        }
        progress(96);return r;
    }
 }
}
