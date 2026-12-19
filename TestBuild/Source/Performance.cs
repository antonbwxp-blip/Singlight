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
 internal sealed class PhraseNote {
    public int Start,End;
    public string Tip;
    public bool Concern;
    public double Priority;
 }
 internal sealed class Performance {
    public readonly List<PhraseNote> Phrases=new List<PhraseNote>();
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
        int previous=-100;
        for(int i=0;i<n;){
            if(pitch[i]==0){i++;continue;}
            int first=i,last=i,count=0;
            for(;i<n&&i-last<=13&&i-first<600;i++)if(pitch[i]>0){last=i;count++;}
            if(count<12)continue;
            var errors=new List<double>();var volume=new List<double>();
            int matches=0;
            for(int j=first;j<=last;j++){
                if(pitch[j]==0)continue;
                volume.Add(20*Math.Log10(rms[j]));
                if(j<first+2||j>last-2)continue;
                double mean=0,lo=999,hi=0;
                for(int k=j-2;k<=j+2;k++){lo=Math.Min(lo,pitch[k]);hi=Math.Max(hi,pitch[k]);mean+=pitch[k]*.2;}
                if(hi-lo>.84)continue;
                double target=Math.Round(mean);
                if(song.Guided){
                    int t=j+offset/960;
                    if(t<0||t>=guide.Length||guide[t]==0)continue;
                    target=Note(guide[t]);target+=Math.Round((mean-target)/12)*12;
                    if(Math.Abs(mean-target)>3)continue;
                    matches++;
                }
                errors.Add(100*(mean-target));
            }
            double cents=Quantile(errors,.50),variation=Quantile(volume,.90)-Quantile(volume,.10);
            int at=first+offset/960,entry=Entry(guide,at);
            int ms=entry<0?0:20*(at-entry);
            bool timing=song.Guided&&entry>=0&&first>3&&first-previous>=13;
            double seconds=(last-first+1)/50.0;
            bool tight=first-previous<19&&seconds>4;
            var tips=new List<string>();
            if(errors.Count>=8&&Math.Abs(cents)>(song.Guided?36:29)){
                tips.Add((song.Guided?"Pitch":"Note centers")+" about "+Math.Round(Math.Abs(cents))+" cents "+(cents>0?"sharp":"flat")+(song.Guided?" vs guide.":" vs nearest notes."));
            }
            if(timing&&Math.Abs(ms)>=120)tips.Add("Entry about "+Math.Abs(ms)+" ms "+(ms>0?"late.":"early."));
            if(seconds>=7.5||tight)tips.Add("Try a breath "+(tight?"before the entry.":"mid-phrase."));
            if(variation>14)tips.Add("Level swings by "+Math.Round(variation)+" dB. Check mic distance.");
            double drift=errors.Count<8?0:(double)errors.Count(e=>Math.Abs(e)>(song.Guided?55:38))/errors.Count;
            if(errors.Count>=16&&drift>.40&&Math.Abs(cents)<25)tips.Add("Pitch varies across held notes. Listen for intentional slides or vibrato.");
            var note=new PhraseNote{Start=first*960,End=(last+1)*960,Concern=tips.Count>0};
            note.Priority=DirectorModel.Score(errors.Count<8?0:Math.Abs(cents)/50,timing?Math.Abs(ms)/220.0:0,seconds/9,tight?1:0,variation/18,drift,song.Guided?1:0);
            note.Tip=tips.Count>0?String.Join(" ",tips):song.Guided&&matches<8?"Little guide overlap. Listen back.":errors.Count<8?"Too few steady notes to judge pitch.":"Fairly even pitch and level.";
            song.Phrases.Add(note);previous=last;
        }
        return song;
    }
 }
}
