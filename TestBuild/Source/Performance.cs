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
    public string Summary="Sing a little longer for useful feedback.";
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
        int last=-100,longest=0,run=0;
        for(int j=0;j<n;j++){
            if(pitch[j]==0)continue;
            if(j-last>13){
                run=0;
                if(song.Guided&&j>3){
                    int at=j+offset/960,entry=Entry(guide,at);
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
                int t=j+offset/960;
                if(t<0||t>=guide.Length||guide[t]==0)continue;
                target=Note(guide[t]);target+=Math.Round((mean-target)/12)*12;
                if(Math.Abs(mean-target)>3)continue;
            }
            errors.Add(100*(mean-target));
        }
        var tips=new List<string>();
        double cents=Quantile(errors,.5),delay=Quantile(starts,.5);
        bool enough=errors.Count>=Math.Max(40,song.Voiced/6);
        if(enough&&song.Guided&&Math.Abs(cents)>35)
            tips.Add(cents>0?"Pitch tends high. Match a guide note softly before singing.":"Pitch tends low. Hum along with the guide before singing.");
        else if(enough&&errors.Count(x=>Math.Abs(x)>(song.Guided?55:38))>errors.Count*.45)
            tips.Add("Try holding a steady pitch before adding vibrato.");
        if(starts.Count>=5&&Math.Abs(delay)>=120)
            tips.Add("Entries sound "+(delay>0?"late":"early")+" against the guide. Check recording sync first.");
        if(Quantile(levelsDb,.9)-Quantile(levelsDb,.1)>16)
            tips.Add("Volume varies widely. Keep your mic distance steady.");
        if(longest>=450)tips.Add("Plan a quick breath before long stretches of singing.");
        if(tips.Count==0)tips.Add(enough?"No major pitch or volume issues stood out.":"Hold notes a little longer for clearer pitch feedback.");
        song.Summary=String.Join("\n\n",tips.Take(3));
        return song;
    }
 }
}
