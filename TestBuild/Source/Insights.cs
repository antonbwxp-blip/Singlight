using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace VoiceRoom {
 internal partial class Studio {
    TextBlock micNote;
    TakeAnalysis plotted;
    float ListeningVolume(){
        double gain=Recording?MonitorGain:PreviewGain;
        if(!Recording&&result!=null&&Get<CheckBox>("MatchLevel").IsChecked==true)
            gain*=selected==0?result.MatchDry:selected==1?result.MatchWet:1;
        return (float)gain;
    }
    void CompareVersion(int index){
        if(Locked||index==selected||Samples(index)==null)return;
        bool resume=play!=null,looping=SelectionLooping;
        double now=VideoPosition(resume?play.Seconds:position);
        double left=viewStart,span=viewSpan;
        int oldBase=WaveOffset();
        double from=markStart,to=markEnd;
        StopPlaying();selected=index;
        double time=now-VideoPosition(0);
        seconds=Samples(index).Length/(48000.0*Channels(index));
        position=time>=seconds?0:Math.Max(0,time);
        double delta=(oldBase-WaveOffset())/48000.0;
        waveVersion=index;viewSpan=span;viewStart=left+delta;
        if(from>=0&&Math.Min(from,to)+delta>=0&&Math.Max(from,to)+delta<=seconds){
            markStart=from+delta;markEnd=to+delta;
        }else markStart=markEnd=-1;
        Draw(Samples(index),Channels(index));
        if(looping)RestoreSelectionLoop(Math.Min(from,to)+oldBase/48000.0,Math.Max(from,to)+oldBase/48000.0);
        else Seek(position,resume);
    }
    void InitInsights(){
        var area=Get<Grid>("StudioArea");
        Action resize=()=>SizeWavePanel();
        InitWaveGrip();
        area.SizeChanged+=delegate{resize();};
        Get<Grid>("RecordTransport").SizeChanged+=delegate{resize();};
        Get<Canvas>("EqPlot").SizeChanged+=delegate{DrawEq();};
        Get<CheckBox>("MatchLevel").Click+=delegate{if(play!=null&&!Recording)play.Volume=ListeningVolume();};
        Get<Border>("AudioInsights").IsVisibleChanged+=delegate{
            resize();
            if(Get<Border>("AudioInsights").Visibility!=Visibility.Visible){
                Get<CheckBox>("MatchLevel").IsChecked=false;
                if(play!=null&&!Recording)play.Volume=ListeningVolume();
            }
        };
    }
    int adviceTick;
    void LiveAdvice(double peak){
        if(++adviceTick%6!=0&&peak<.985)return;
        double hi=points.Skip(Math.Max(0,points.Count-50)).Max();
        Label("EqState").Text=hi<.0001?"Listening":(20*Math.Log10(hi)).ToString("0.0")+" dBFS peak";
        string tip=hi>=.985?"Very hot input. Lower the gain or step back before the next loud note.":
            hi>.80?"Near the limit. Leave a little more room for high notes.":
            hi<.002?"Listening for your voice.":hi<.045?"Soft input. If you are singing at full volume, move a little closer.":
            "You have room for louder notes. Keep a consistent distance from the mic.";
        Label("EqSummary").Text=tip;
        if(micNote!=null)micNote.Text=tip;
    }
    void UpdateInsights(){
        var a=Recording||result==null?null:result.Analysis;
        var status=Label("EqState");var note=Label("EqSummary");
        Get<CheckBox>("MatchLevel").IsEnabled=!Locked&&a!=null;
        if(a!=plotted){plotted=a;DrawEq();}
        if(Recording){status.Text="Listening";note.Text="Checking the input level as you sing.";return;}
        status.Text=Have&&result==null?"Original":dirty?(play!=null&&play.Feed!=null?"Live preview":"Updating sound"):!Have?"Input check":result==null?"Waiting for audio":a==null?"Filters off":
           a.Estimated?"AI Auto EQ   /   dB":a.AutoOn?"Auto EQ skipped":"Auto EQ off";
        string detail;
        if(!Have)detail="Sing a few lines to check your input level. You’ll see EQ adjustments after the take.";
        else if(a==null)detail=result==null?"The original take is available.":"Vocal filters are off. You can still trim the take.";
        else if(result.Quiet)detail="No clear voice detected. Check your microphone or try moving closer.";
        else{
            var facts=new System.Collections.Generic.List<string>();
            if(fx.DynamicsOn&&fx.LearnedMaster>0&&!dirty){
                var m=result.Learned;
                facts.Add(m==null?"AI mastering needs more clear singing.":
                    m.Largest<.02&&m.Strength<.01?"AI mastering kept the original balance.":
                    "AI mastering   "+fx.LearnedMaster+"%"+(m.Strength>=.01?" · Strong notes softened":""));
            }
            if(a.LongClips>0)facts.Add("Sustained clipping. Lower the input gain and retake.");
            if(a.RepairCount>0)facts.Add("Peaks softened  "+a.RepairCount);
            if(a.Estimated){
                int j=Enumerable.Range(0,7).OrderByDescending(i=>Math.Abs(a.Gains[i])).First();
                if(Math.Abs(a.Gains[j])>=.05)facts.Add("Largest EQ change  "+a.Gains[j].ToString("+0.0;-0.0;0")+" dB at "+Smart.Hz[j]+" Hz");
            }else if(a.AutoOn)facts.Add("Auto EQ needs more clear singing.");
            if(a.PeakCut>.05)facts.Add("Smart EQ cut up to "+a.PeakCut.ToString("0.0")+" dB");
            if(a.Adjusted)facts.Add("Dynamics  "+a.Spread.ToString("0.0")+" dB");
            detail=facts.Count==0?"No microphone corrections applied.":String.Join("     /     ",facts);
        }
        note.ToolTip=note.Text=detail;
        if(micNote!=null){
            micNote.Text=!fx.MicrophoneOn?"Microphone & EQ is off.":a!=null&&a.Adjusted?"This take   /   Leveling "+a.Level+"%   ·   Compression "+a.Comp+"%\nDe-esser "+a.Ess+"%   ·   Noise reduction "+a.Noise+"%":
                Have?detail:"Adjusts automatically after recording.";
            if(fx.MicrophoneOn&&Get<Border>("AudioInsights").Visibility==Visibility.Collapsed&&a!=null)micNote.Text=detail+(a.Adjusted?"\n"+micNote.Text:"");
            micNote.ToolTip=detail;
        }
    }
    void DrawEq(){
        var c=Get<Canvas>("EqPlot");c.Children.Clear();
        double w=c.ActualWidth,h=c.ActualHeight;
        if(w<100||h<14)return;
        var a=plotted;bool show=a!=null&&a.Estimated;
        double step=w/7,center=h*.5,unit=Math.Max(1,(h-48)/10);
        var grid=BrushFor("Line");var dim=BrushFor("Subtle");
        Action<double,double,double,double,Brush,double> line=(x,y,x2,y2,brush,thickness)=>{
            c.Children.Add(new Line{X1=x,X2=x2,Y1=y,Y2=y2,Stroke=brush,StrokeThickness=thickness});
        };
        Action<int,double,string,Brush> caption=(i,y,text,brush)=>{
            var t=new TextBlock{Text=text,FontSize=h>170?13:12,Foreground=brush,Width=step,TextAlignment=TextAlignment.Center};
            Canvas.SetLeft(t,step*i);Canvas.SetTop(t,y);c.Children.Add(t);
        };
        if(h>=39)line(0,center,w,center,grid,1.4);
        if(h>135)foreach(int j in new[]{-4,-2,2,4})line(0,center+j*unit,w,center+j*unit,BrushFor("Line"),1);
        var labels=new[]{"140 Hz","300 Hz","600 Hz","1.2 kHz","2.6 kHz","5.1 kHz","9.5 kHz"};
        for(int i=0;i<7;i++){
            double gain=show?a.Gains[i]:0,x=step*(i+.5),y=center-unit*gain;
            var color=!show?dim:gain<0?lilac:mint;
            if(h<39){caption(i,(h-17)*.5,show?gain.ToString("+0.0;-0.0;0.0"):labels[i],color);continue;}
            if(h>=74){
                line(x,26,x,h-26,grid,1);
                line(x,center,x,y,color,5);
                if(show)caption(i,5,gain.ToString("+0.0;-0.0;0.0"),color);
                var dot=new Ellipse{Width=8,Height=8,Fill=color};
                Canvas.SetLeft(dot,x-4);Canvas.SetTop(dot,y-4);c.Children.Add(dot);
            }else if(show)caption(i,1,gain.ToString("+0.0;-0.0;0.0"),color);
            caption(i,h-23,labels[i],dim);
        }
    }
 }
}
