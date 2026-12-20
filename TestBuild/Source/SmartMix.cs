using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace VoiceRoom {
 // Music is interleaved stereo. A 20 ms energy envelope gives us a rough
 // pulse for the echo. Ambiguous rhythms use a short, quiet reflection.
 internal sealed class SongSound {
    internal double Density,Brightness;
    internal int EchoMs;
    internal static SongSound Measure(float[] music){
        const int step=1920;
        if(music==null||music.Length<step*25)return null;
        int n=music.Length/step;
        var energy=new double[n];var onsets=new double[n];
        double total=0,edge=0;
        for(int j=0;j<n;j++){
            double power=0;
            for(int k=j*step;k<(j+1)*step;k+=16){
                double a=music[k],b=music[k+1],x=a-music[k+2],y=b-music[k+3];
                power+=a*a+b*b;edge+=x*x+y*y;
            }
            total+=power;energy[j]=Math.Sqrt(power/240);
            if(j>0)onsets[j]=Math.Max(0,energy[j]-energy[j-1]);
        }
        var ranked=(double[])energy.Clone();Array.Sort(ranked);
        double top=ranked[(int)(n*.95)];
        if(top<.001)return null;
        var m=new SongSound();
        m.Density=Math.Min(1,ranked[n/2]/top);
        m.Brightness=Math.Min(1,Math.Sqrt(edge/total)*3.5);
        double best=.32;
        if(n>=300)for(int lag=17;lag<=43;lag++){
            double xx=0,yy=0,xy=0;
            for(int k=lag;k<n;k++){
                double x=onsets[k],y=onsets[k-lag];xx+=x*x;yy+=y*y;xy+=x*y;
            }
            double score=xy/Math.Sqrt(xx*yy+1e-12);
            if(score>best){best=score;m.EchoMs=lag*10;}
        }
        return m;
    }
 }
 internal static class MixAdvice {
    static int Round(double value){return (int)Math.Round(value);}
    // Count a timing problem only when two independent measurements agree.
    // An existing manual offset, source without a guide or uneven entries
    // cannot trigger an automatic shift.
    internal static int Timing(Performance p,int nudge,int manual){
        if(p==null||!p.Guided||!p.SteadyOffset||manual!=0||nudge==0)return 0;
        int ms=nudge/48;
        return Math.Abs(p.EntryMs+ms)<=60&&Math.Abs(ms)<=160?ms:0;
    }
    internal static string Correct(Snapshot s,Performance p,int nudge,bool music,bool clipped){
        var f=s.Fx;var actions=new List<string>();
        if(p==null||!s.Enabled)return "";
        bool audible=!f.EssentialsOn||f.Wet>0;
        if(p.PitchDrift&&f.EssentialsOn&&audible){
            s.Tune=p.Guided?58:36;
            if(p.Guided)s.Mode=0;
            // Fixer and Reconstruct impose lower bounds on tuning strength.
            f.Fix=Math.Min(f.Fix,s.Tune);f.Rebuild=Math.Min(f.Rebuild,s.Tune);
            actions.Add(p.Guided?"guide held notes toward the singer":"steady held notes");
        }
        if(p.Uneven&&f.DynamicsOn&&audible){
            f.Level=Round(Math.Min(80,55+(p.LevelRange-16)*2));f.Comp=52;
            actions.Add("even out quiet and loud words");
        }
        int shift=Timing(p,nudge,s.Delay);
        if(music&&f.EssentialsOn&&audible&&shift!=0){
            s.Delay=shift;
            actions.Add("move your voice "+Math.Abs(shift)+" ms "+(shift<0?"earlier":"later"));
        }
        if(clipped&&f.MicrophoneOn&&audible){
            f.Declip=90;actions.Add("soften short clipped peaks");
        }
        return String.Join(", ",actions);
    }
    internal static string Fit(Snapshot s,SongSound song,TakeAnalysis voice,Performance study,int nudge,bool clipped){
        bool singing=voice!=null&&voice.Measured&&study!=null&&study.Voiced>=40;
        if(!singing&&song==null)return null;
        double density=song==null?.44:song.Density;
        double bright=song==null?.4:song.Brightness;
        double spread=singing?voice.Dynamics:0,hiss=singing?voice.Hiss:0;
        var f=s.Fx;
        if(f.EssentialsOn){
            f.Wet=Round(83+10*density);f.Reverb=Round(19-13*density);
            f.Blend=song==null?0:Round(24+45*density);
            if(singing){
                s.Noise=Round(30+20*voice.Floor);
                s.Tune=study.EnoughPitch?Round(14+Math.Min(30,study.PitchError*.7)):12;
                if(study.Guided)s.Mode=0;
                f.Fix=Round(12+9*spread);f.Rebuild=study.PitchDrift?20:6;
            }
        }
        if(f.MicrophoneOn&&singing){
            f.AutoEq=voice.HasCurve?Round(50+Math.Min(30,voice.FullEq.Max(x=>Math.Abs(x))*9)):38;
            f.SmartEq=Round(44+14*hiss+9*spread);f.Adapt=Round(45+18*Math.Abs(spread));
            f.Declip=clipped?90:35;
        }
        if(f.DynamicsOn){
            f.Body=Round(1-2*density);f.Clarity=Round(1+2*density-1.5*bright);
            f.Air=Round(1.5-2*bright-1.4*hiss);
            f.Comp=Round(30+23*density+14*spread);
            f.Level=Round(36+12*density+19*spread);
            if(singing)f.Ess=Round(48+21*hiss);
        }
        if(f.SpaceOn){
            f.Drive=Round(6+16*density);f.Width=Round(24-17*density);
            f.Decay=Round(172-102*density);
            f.Time=song!=null&&song.EchoMs!=0?song.EchoMs:Round(145-40*density);
            f.Echo=Round((song!=null&&song.EchoMs!=0?10:6)*(1-.8*density));
        }
        // Do not add extra singers to a solo performance unless requested.
        if(f.HarmoniesOn&&f.Harmony>0)f.Harmony=Round(29-15*density);
        var notes=singing?Correct(s,study,nudge,song!=null,clipped):"";
        string based=singing?(song!=null?"Song and voice":"Voice only"):"Backing track";
        string detail=notes!=""?notes:song==null?"matched to your tone and volume":
            density>.62?"less echo to keep words clear":density<.35?"a little more space between phrases":"balanced for the backing";
        return based+" · "+detail+".";
    }
 }
 internal partial class Studio {
    Snapshot beforeSmart;
    bool analyzing,smartCalibrated;
    int smartRevision;
    void ClearSmart(){
        smartRevision++;beforeSmart=null;smartCalibrated=false;
        Get<DockPanel>("SmartResult").Visibility=Visibility.Collapsed;
    }
    void InitSmart(){
        Btn("SmartAI").Click+=async delegate{await AutoMix();};
        Btn("UseAdvice").Click+=delegate{
            if(!Btn("UseAdvice").IsEnabled||result==null)return;
            var next=CapturePreset();
            string edits=MixAdvice.Correct(next,result.Study,result.GuideNudge,HasTrack,result.Peak>=.9999);
            if(edits!="")CommitSmart(next,"Director · "+edits+".");
        };
        Btn("UndoSmart").Click+=delegate{
            if(beforeSmart==null||Locked)return;
            var prior=beforeSmart;ClearSmart();ShowPreset(prior);
            Say("Restored your previous vocal settings.");
        };
    }
    void RefreshSmart(bool idle,bool filters){
        bool active=filters&&fx.AnyGroup;
        bool useful=fx.EssentialsOn||fx.DynamicsOn||fx.SpaceOn||fx.HarmoniesOn&&fx.Harmony>0||Have&&fx.MicrophoneOn;
        var smart=Btn("SmartAI");
        smart.IsEnabled=idle&&!analyzing&&!smartCalibrated&&active&&useful&&(HasTrack||Have);
        smart.Content=analyzing?"Listening…":"Smart AI calibration";
        smart.Tag=smartCalibrated?"Calibrated":null;
        smart.ToolTip=smartCalibrated?"Already calibrated. Adjust a vocal setting, undo the changes or choose a new song or take to calibrate again.":
            !filters?"Turn on Vocal filters first.":!HasTrack&&!Have?"Add a backing track, import a vocal or record a take.":
            !active||!useful?"Enable a filter group or raise the harmony level.":"Analyze the song and your voice on this computer. Change enabled groups only. You can undo the result.";
        Btn("UndoSmart").IsEnabled=idle&&!analyzing;
        var apply=Btn("UseAdvice");var note=Label("AdviceNote");
        bool available=result!=null&&result.Study!=null&&result.ReferenceGuide==guide;
        var proposed=available?CapturePreset():null;
        string advice=available?MixAdvice.Correct(proposed,result.Study,result.GuideNudge,HasTrack,result.Peak>=.9999):"";
        bool applied=advice!=""&&proposed.Tune==(int)Slide("Tune").Value&&proposed.Mode==Pick("PitchMode").SelectedIndex&&
            proposed.Fx.Fix==fx.Fix&&proposed.Fx.Rebuild==fx.Rebuild&&proposed.Fx.Level==fx.Level&&
            proposed.Fx.Comp==fx.Comp&&proposed.Fx.Declip==fx.Declip&&proposed.Delay==(int)Slide("Shift").Value;
        apply.Visibility=advice.Length>0&&!applied?Visibility.Visible:Visibility.Collapsed;
        apply.IsEnabled=idle&&!analyzing&&!dirty&&available&&advice.Length>0&&!applied;
        note.Text=!available?"":applied?"These corrections are set. Switch between Original and Mastered to hear the difference.":!active?"Turn on Vocal filters and the groups you want to use.":advice!=""?"I can "+advice+".":
            (result.Study.PitchDrift||result.Study.Uneven||result.Peak>=.9999)?"Enable the relevant filters and raise Dry / Wet to use my suggestions.":"";
        note.Visibility=note.Text==""?Visibility.Collapsed:Visibility.Visible;
    }
    void CommitSmart(Snapshot next,string summary){
        var old=CapturePreset();
        if(Singlight.Studio.Json().Serialize(next)==Singlight.Studio.Json().Serialize(old)){
            Say("The enabled controls already match these suggestions.");return;
        }
        ShowPreset(next);
        beforeSmart=old;Label("SmartSummary").Text=summary;
        Get<DockPanel>("SmartResult").Visibility=Visibility.Visible;
        if(Have&&(result==null||HasTrack&&ReplaceSinger&&stripped==null))Apply();
        else{
            if(Have&&selected==0&&result!=null)CompareVersion(HasTrack&&result.Mix!=null?2:1);
            Say("Settings updated. Use Undo to go back or Save preset to keep a copy.");
        }
    }
    internal async Task AutoMix(){
        if(!Btn("SmartAI").IsEnabled||Locked||analyzing)return;
        analyzing=true;Refresh();
        var next=CapturePreset();int version=smartRevision;
        var raw=source;var music=ReplaceSinger&&stripped!=null?stripped:back;var melody=guide;
        int guideStart=HasTrack?-takeDelay:0;
        var baseline=result!=null&&result.ReferenceGuide==guide?result:null;
        try{
            var summary=await Task.Run(()=>{
                var song=SongSound.Measure(music);
                TakeAnalysis analysis=null;Performance study=null;int nudge=0;bool clipped=false;
                if(raw!=null){
                    analysis=new TakeAnalysis();
                    Smart.Inspect(raw,0,raw.Length,new Effects(),0,analysis);
                    if(analysis.Measured){
                        study=baseline!=null?baseline.Study:Performance.Listen(raw,melody,guideStart);
                        if(melody!=null&&music!=null&&study!=null&&study.SteadyOffset)nudge=Master.GuideShift(raw,melody,guideStart);
                        clipped=baseline!=null?baseline.Peak>=.9999:raw.Any(x=>Math.Abs(x)>=.9999);
                    }
                }
                return MixAdvice.Fit(next,song,analysis,study,nudge,clipped);
            });
            if(Locked||ToolsOpen||version!=smartRevision||source!=raw||guide!=melody||!OnRecord)return;
            if(summary==null){Say("I couldn’t hear enough music or singing. Add a track or record a few clear lines.");return;}
            // ShowPreset raises Change. Mark success afterwards, including a
            // successful analysis that found the current settings already fit.
            CommitSmart(next,summary);
            smartCalibrated=true;
        }catch(Exception ex){Say("Could not analyze this song. "+ex.Message);}
        finally{analyzing=false;Refresh();}
    }
 }
}
