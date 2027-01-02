using System;
using System.Collections.Generic;
using System.Linq;

namespace VoiceRoom {
 // Only aggregate measurements from explicitly chosen examples leave memory.
 internal sealed class SingerProfile {
    public int Count;
    public double[] Curve=new double[7];
    public double Center,Spread,Highs,LowNote,HighNote;
    public bool Usable(){return Count>0&&Curve!=null&&Curve.Length==7&&Curve.All(x=>Math.Abs(x)<6);}
    internal SingerProfile LearnTake(float[] raw,out string issue){
        issue="Use at least three seconds of clear, varied solo singing.";
        if(raw==null||raw.Length<3*Audio.Rate)return null;
        foreach(float sample in raw){
            if(!(Math.Abs(sample)<.9999)){
                issue="The recording clipped. Try another take with less mic gain.";
                return null;
            }
        }
        var analysis=new TakeAnalysis();
        Smart.Inspect(raw,0,raw.Length,Effects.Preset(0),0,analysis);
        if(!analysis.HasCurve)return null;
        var study=Performance.Listen(raw,null,0);
        if(study.Voiced<150)return null;
        issue=null;
        return Learn(analysis,study);
    }
    public SingerProfile Learn(TakeAnalysis a,Performance study){
        var next=new SingerProfile();
        double weight=1.0/(Math.Min(11,Count)+1);
        next.Count=Count+1;
        for(int j=0;j<7;j++)next.Curve[j]=Curve[j]+(a.FullEq[j]-Curve[j])*weight;
        next.Center=Center+(study.Center-Center)*weight;
        double rangeWeight=LowNote>0&&HighNote>=LowNote?weight:1.0;
        next.LowNote=LowNote+(study.LowNote-LowNote)*rangeWeight;
        next.HighNote=HighNote+(study.HighNote-HighNote)*rangeWeight;
        next.Spread=Spread+(a.Spread-Spread)*weight;
        next.Highs=Highs+(a.Hiss-Highs)*weight;
        return next;
    }
    public void Apply(Effects fx,TakeAnalysis a){
        // Shrink uncertain single-take estimates toward the user's typical
        // microphone response. Never change the intended notes of a song.
        double w=Math.Min(.55,.18*Count);
        if(a.Estimated)for(int j=0;j<7;j++)a.Gains[j]+=w*(Curve[j]*fx.AutoEq*.01-a.Gains[j]);
        if(a.Adjusted){
            double amount=w*fx.Adapt*.01;
            fx.Level=a.Level=(int)Math.Round(Math.Min(100,fx.Level*(1+amount*Math.Max(-.35,Math.Min(.35,(Spread-10)/22)))));
            fx.Ess=a.Ess=(int)Math.Round(Math.Min(100,fx.Ess*(1+amount*Highs*.3)));
        }
    }
 }
 internal sealed class Performance {
    public string Summary="I need a few more clear notes. Sing one line on your own, then hold the last word for two seconds so I can check the pitch.";
    public bool PitchDrift,Uneven,SteadyOffset,EnoughPitch;
    public double PitchError,LevelRange,EntryMs;
    public int Key,Voiced;
    public double Center,LowNote,HighNote;
    public bool Guided;
    static readonly int[] Scale={0,2,4,5,7,9,11};
    static double Note(byte b){return b==0?0:28+b*.25;}
    static int Mod(int n){return (n%12+12)%12;}
    internal static int Third(int note,int key,bool below){
        int d=Mod(note-key),best=0;
        for(int j=1;j<7;j++)if(Math.Abs(d-Scale[j])<Math.Abs(d-Scale[best]))best=j;
        int diff=Scale[(best+(below?5:2))%7]-Scale[best];
        return below?Mod(diff)-12:Mod(diff);
    }
    static int KeyOf(IEnumerable<double> tune){
        double[] hist=new double[12];
        foreach(double note in tune)if(note>0)hist[Mod((int)Math.Round(note))]++;
        double top=-1;int key=0;
        for(int k=0;k<12;k++){
            double score=0;
            foreach(int i in Scale)score+=hist[(k+i)%12];
            score+=.08*(hist[k]+hist[(k+7)%12]+hist[(k+9)%12]);
            if(score>top){key=k;top=score;}
        }
        return key;
    }
    static double Quantile(List<double> values,double pct){
        if(values.Count==0)return 0;
        values.Sort();return values[(int)(pct*(values.Count-1))];
    }
    static int Entry(byte[] guide,int at){
        if(guide==null)return -1;
        int match=-1;
        for(int j=Math.Max(0,at-19);j<Math.Min(guide.Length-2,at+20);j++){
            if(guide[j]==0||guide[j+1]==0||guide[j+2]==0)continue;
            bool gap=true;for(int k=Math.Max(0,j-6);k<j;k++)if(guide[k]!=0)gap=false;
            if(gap&&(match<0||Math.Abs(at-j)<Math.Abs(at-match)))match=j;
        }
        return match;
    }
    // Sample uncorrected pitch and level at 20 ms intervals. Phrase timing is
    // only compared with matching starts in the song's own melody guide.
    internal static Performance Listen(float[] audio,byte[] guide,int offset){
        var song=new Performance();int n=audio.Length/960;
        var pitch=new double[n];var rms=new double[n];
        var down=new float[audio.Length/6];var corr=new double[114];
        for(int j=0;j<down.Length;j++){
            double s=0;for(int i=0;i<6;i++)s+=audio[6*j+i];down[j]=(float)(s/6);
        }
        for(int i=0;i<n;i++){
            double e=0;for(int j=i*960;j<i*960+960;j++)e+=audio[j]*audio[j];
            rms[i]=Math.Sqrt(e/960);
        }
        var levels=(double[])rms.Clone();Array.Sort(levels);
        double gate=n==0?1:Math.Max(.003,levels[(int)(.95*n)]*.055);
        var voiced=new List<double>();
        for(int i=0;i<n;i++){
            if(rms[i]<gate)continue;
            double hz=Pitch.Detect(down,i*160+80,corr);
            if(hz<75||hz>800)continue;
            pitch[i]=69+12*Math.Log(hz/440,2);voiced.Add(pitch[i]);
        }
        song.Voiced=voiced.Count;song.Center=Quantile(voiced,.5);song.LowNote=Quantile(voiced,.10);song.HighNote=Quantile(voiced,.90);
        song.Guided=guide!=null&&guide.Count(b=>b>0)>=20;
        song.Key=KeyOf(song.Guided?guide.Select(b=>Note(b)):voiced.AsEnumerable());
        if(song.Voiced<100)return song;
        var errors=new List<double>();
        var levelsDb=new List<double>();
        var starts=new List<double>();
        int last=-100,longest=0,run=0,blocks=(int)Math.Round(offset/960.0);
        for(int j=0;j<n;j++){
            if(pitch[j]==0)continue;
            if(j-last>13){
                run=0;
                if(song.Guided&&j>3){
                    int at=j+blocks,entry=Entry(guide,at);
                    if(entry>=0)starts.Add(20*(at-entry));
                }
            }
            last=j;longest=Math.Max(longest,++run);
            levelsDb.Add(20*Math.Log10(rms[j]));
            if(j<2||j>=n-2)continue;
            double mean=0,lo=999,hi=0;
            for(int k=j-2;k<=j+2;k++){lo=Math.Min(lo,pitch[k]);hi=Math.Max(hi,pitch[k]);mean+=pitch[k]*.2;}
            if(hi-lo>.84)continue;
            double target=Math.Round(mean);
            if(song.Guided){
                int t=j+blocks;
                if(t<0||t>=guide.Length||guide[t]==0)continue;
                target=Note(guide[t]);target+=Math.Round((mean-target)/12)*12;
                if(Math.Abs(mean-target)>3)continue;
            }
            errors.Add(100*(mean-target));
        }
        var tips=new List<string>();
        double cents=Quantile(errors,.5),delay=Quantile(starts,.5);
        song.EnoughPitch=errors.Count>=Math.Max(40,song.Voiced/6);
        song.PitchError=Quantile(errors.Select(x=>Math.Abs(x)).ToList(),.5);
        song.LevelRange=Quantile(levelsDb,.9)-Quantile(levelsDb,.1);
        song.EntryMs=delay;
        if(song.EnoughPitch&&song.Guided&&Math.Abs(cents)>35){
            song.PitchDrift=true;
            tips.Add("Your held notes often sit a little "+(cents>0?"higher":"lower")+" than the singer’s. Play the first note of a line, hum it back, then sing the words at that same height.");
        }else if(song.EnoughPitch&&errors.Count(x=>Math.Abs(x)>(song.Guided?55:38))>errors.Count*.45){
            song.PitchDrift=true;
            tips.Add(song.Guided?
                "Some notes land between the notes in the song. Slow down one line and sing it on “ah” first. Once it feels steady, add the words.":
                "Some long notes sit between piano keys. That can be a style choice. Try singing one clear “ah” for a few seconds before adding a wobble.");
        }
        if(starts.Count>=5&&Math.Abs(delay)>=120){
            song.SteadyOffset=starts.Count(x=>Math.Abs(x-delay)<=60)>=starts.Count*.7;
            tips.Add("Your voice comes in "+(delay>0?"after":"before")+" the guide on several lines. Headphones can add a delay. Tap along to the beat, then try just the first word of each line.");
        }
        if(song.LevelRange>16){
            song.Uneven=true;
            tips.Add("Some words are much quieter than others. Keep the mic about a hand’s width away. Move back a little for the loudest notes so the soft words stay easy to hear.");
        }
        if(longest>=450)tips.Add("You sang a long stretch in one go. Pick a gap between words for a quick breath so the end of the line feels as easy as the start.");
        if(tips.Count==0)tips.Add(song.EnoughPitch?
            (song.Guided?"Your held notes are close to the guide and the volume is fairly even.":"Your notes sound steady and the volume is fairly even. I don’t have the original melody to compare.")+
            " Play the quietest line once. Can you hear the last word as clearly as the first?":
            "I heard your voice, but few notes lasted long enough to check. Try holding the last vowel of each line for two beats.");
        song.Summary=String.Join("\n\n",tips.Take(3));
        return song;
    }
 }
}
