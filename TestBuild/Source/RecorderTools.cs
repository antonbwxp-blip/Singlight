using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading;
using System.Threading.Tasks;
using Engine=Singlight.Studio;
using Line=System.Windows.Shapes.Line;
using Rectangle=System.Windows.Shapes.Rectangle;

namespace VoiceRoom {
 internal static class Instrumental {
    // Only the reference track ever enters the separation worker.
    internal static float[] Extract(float[] song,CancellationToken token,Action<int> progress){
        token.ThrowIfCancellationRequested();
        if(song==null||song.Length<2*Audio.Rate)throw new InvalidDataException("The backing song must be at least one second long.");
        var job=new Engine{Work=Engine.Temp(),Cancel=token};
        try{
            Audio.Save(job.W("reference.wav"),song,2);
            job.FF("-i reference.wav -ar 44100 -ac 2 -f s16le mix.pcm");
            job.Run("Separate.exe",Engine.Q(job.Work),s=>{int n;if(int.TryParse(s,out n))progress(Math.Max(0,Math.Min(100,n)));});
            if(new FileInfo(job.W("mix.pcm")).Length!=new FileInfo(job.W("back.pcm")).Length)
                throw new IOException("The instrumental length changed during separation. Your original take is intact.");
            job.FF("-f s16le -ar 44100 -ac 2 -i back.pcm -ar 48000 -ac 2 -f s16le music.raw");
            token.ThrowIfCancellationRequested();
            using(var stream=File.OpenRead(job.W("music.raw"))){
                if(Math.Abs(stream.Length-song.Length*2L)>32)throw new IOException("Instrumental timing check failed.");
                float[] output=new float[song.Length];int offset=0;
                using(var reader=new BinaryReader(stream)){
                    while(offset<output.Length&&stream.Position<stream.Length){
                        token.ThrowIfCancellationRequested();
                        var block=reader.ReadBytes(65536);
                        for(int j=0;j+1<block.Length&&offset<output.Length;j+=2)
                            output[offset++]=(short)(block[j]|block[j+1]<<8)/32768f;
                    }
                }
                return output;
            }
        }finally{Engine.Cleanup(job.Work);}
    }
 }
 internal partial class Studio {
    const int Hz=Audio.Rate;
    int cutIn=-1,cutOut=-1;
    bool trimMusic,adjusting;
    Device toolPlayer;
    int first,last;
    Rectangle keep;
    Line playMarker;
    int playingFrom;
    float[] stripped;
    CancellationTokenSource separating;
    bool ReplaceSinger{get{return Get<CheckBox>("ReplaceSinger").IsChecked==true;}}
    bool Cutting{get{return Get<Grid>("TrimView").Visibility==Visibility.Visible;}}
    bool Finding{get{return Get<Grid>("HumView").Visibility==Visibility.Visible;}}
    bool ToolsOpen{get{return Cutting||Finding;}}
    void ClearBackingCache(){stripped=null;songProject=null;backingPath=null;cachedProject=false;sessionKey=0;Get<CheckBox>("ReplaceSinger").IsChecked=false;}
    void RecoverTake(){
        if(result==null){selected=0;position=0;Draw(source,1);}
        else if(selected==2)Choose(1);
        dirty=true;
    }
    async Task<float[]> RemoveSinger(){
        var job=new CancellationTokenSource();separating=job;
        var reference=back;
        State("Separating",lilac);Say("Removing the original singer locally. Your mic stays separate.");Refresh();
        try{
            return await Task.Run(()=>Instrumental.Extract(reference,job.Token,n=>Win.Dispatcher.BeginInvoke(new Action(()=>{
                if(separating!=job||job.IsCancellationRequested)return;
                Get<ProgressBar>("Progress").Value=n;Say("Removing the original singer   "+n+"%   •   Your take is in memory.");
            }))));
        }finally{separating=null;job.Dispose();Refresh();}
    }
    void RefreshTools(bool idle){
        Btn("Cut").IsEnabled=idle&&Have;
        Get<CheckBox>("ReplaceSinger").IsEnabled=idle||(Recording&&cachedProject);
        Btn("Melody").Foreground=AutoHum?mint:lilac;
        Btn("Melody").Content=AutoHum?"Auto melody on":"Find melody";
    }
    void InitTools(){
        InitHum();
        Get<CheckBox>("ReplaceSinger").Click+=delegate{
            if(cachedProject&&stripped==back){Say("You are already using the instrumental.");return;}
            if(Recording&&cachedProject){
                Say(ReplaceSinger?"Keep singing with the guide. Your mix will use the existing instrumental.":"The mix will include the guide singer.");return;
            }
            if(HasTrack&&Have){Change();Apply();}
            else if(ReplaceSinger&&cachedProject)Say("Keep the singer in your headphones. The mix will use the existing instrumental.");
            else Say(ReplaceSinger?"Use headphones. The original will play while you sing. Mix will use the instrumental.":"Mix will use the backing track as loaded.");
        };
        Btn("Cut").Click+=delegate{OpenCut();};
        Btn("CloseCut").Click+=delegate{CloseTools();};
        Btn("FullCut").Click+=delegate{SetRange(0,source.Length);};
        Btn("DetectCut").Click+=delegate{SetRange(result==null?0:result.DetectedFrom,result==null?source.Length:result.DetectedTo);};
        Btn("CommitCut").Click+=delegate{CommitEdges();Apply();};
        Btn("HearCut").Click+=delegate{if(toolPlayer!=null)StopToolPlayer();else Audition(first,last);};
        Btn("HearStart").Click+=delegate{Audition(first,Math.Min(last,first+3*Hz));};
        Btn("HearEnd").Click+=delegate{Audition(Math.Max(first,last-3*Hz),last);};
        foreach(string name in new[]{"Start","End"}){
            var slider=Slide("Edge"+name);
            slider.ValueChanged+=delegate{
                if(adjusting||!Cutting||!Have)return;
                int sample=(int)Math.Round(slider.Value*Hz);
                if(name=="Start")SetRange(Math.Min(last-Hz/6,sample),last);
                else SetRange(first,Math.Max(first+Hz/6,sample));
            };
            Btn("Earlier"+name).Click+=delegate{slider.Value-=.05;};
            Btn("Later"+name).Click+=delegate{slider.Value+=.05;};
        }
        var board=Get<Canvas>("CutWave");
        board.MouseLeftButtonDown+=(s,e)=>{
            int at=(int)(e.GetPosition(board).X/Math.Max(1,board.ActualWidth)*source.Length);
            at=Math.Max(0,Math.Min(at,source.Length-1));
            Audition(at,at<last?last:source.Length);
        };
        Win.PreviewKeyDown+=(s,e)=>{
            if(e.Key==System.Windows.Input.Key.Escape&&ToolsOpen){e.Handled=true;CloseTools();}
        };
    }
    void ShowTools(string panel){
        StopPlaying();if(stage!=null)stage.ReturnToStudio();
        if(identifying!=null)ForgetRecognition();
        Get<Border>("TopBar").IsEnabled=false;
        Get<Grid>("TakeView").Visibility=Visibility.Collapsed;
        var view=Get<Grid>(panel);view.Visibility=Visibility.Visible;
        Win.UpdateLayout();
    }
    void CloseTools(){
        if(!ToolsOpen)return;
        StopToolPlayer();EndWeb();
        Get<Grid>("TrimView").Visibility=Get<Grid>("HumView").Visibility=Visibility.Collapsed;
        Get<Border>("TopBar").IsEnabled=true;Get<Grid>("TakeView").Visibility=Visibility.Visible;if(stage!=null)stage.Show();
        Win.UpdateLayout();Refresh();
    }
    void StopToolPlayer(){
        if(toolPlayer!=null){toolPlayer.Dispose();toolPlayer=null;}
        if(playMarker!=null)playMarker.Visibility=Visibility.Collapsed;
        Btn("HearCut").Content="Play selection";Btn("PlayHum").Content="Preview clip";
    }
    void Audition(int a,int b){
        StopToolPlayer();
        if(!Have||a<0||b<=a||b>source.Length)return;
        try{
            var samples=new float[b-a];Array.Copy(source,a,samples,0,samples.Length);
            playingFrom=a;toolPlayer=Device.Playback(samples,1,0,(float)(Slide("Monitor").Value/100));toolPlayer.Start();
            Btn(Cutting?"HearCut":"PlayHum").Content="Stop";
        }catch(Exception e){StopToolPlayer();Alert(e);}
    }
    void ToolTick(){
        if(toolPlayer==null)return;
        if(toolPlayer.Ended){StopToolPlayer();return;}
        if(!Cutting)return;
        var board=Get<Canvas>("CutWave");
        playMarker.Visibility=Visibility.Visible;
        playMarker.X1=playMarker.X2=(playingFrom+Hz*toolPlayer.Seconds)*board.ActualWidth/source.Length;
    }
    static string ClockStamp(int frame){
        int cs=(int)Math.Round(frame*100.0/Hz);
        return String.Format("{0:00}:{1:00}.{2:00}",cs/6000,cs/100%60,cs%100);
    }
    void OpenCut(){
        if(!Have||Locked||ToolsOpen)return;
        ShowTools("TrimView");
        var board=Get<Canvas>("CutWave");board.Children.Clear();
        double w=board.ActualWidth,h=board.ActualHeight;
        keep=new Rectangle{Height=h,Fill=BrushFor("SecondWash")};board.Children.Add(keep);
        var shape=new StreamGeometry();
        using(var ctx=shape.Open()){
            for(int k=0;k<410;k++){
                int a=(int)((long)k*source.Length/410),b=(int)((long)(k+1)*source.Length/410);
                double v=0;for(int j=a;j<b;j++)v=Math.Max(v,Math.Abs(source[j]));
                double d=Math.Max(.7,Math.Pow(v,.55)*h*.48),x=(k+.5)*w/410;
                ctx.BeginFigure(new Point(x,h/2-d),false,false);ctx.LineTo(new Point(x,h/2+d),true,false);
            }
        }
        shape.Freeze();board.Children.Add(new System.Windows.Shapes.Path{Data=shape,Stroke=lilac,StrokeThickness=1.2});
        playMarker=new Line{Y1=0,Y2=h,Stroke=coral,StrokeThickness=2};board.Children.Add(playMarker);
        Get<CheckBox>("CropMusic").Visibility=HasTrack?Visibility.Visible:Visibility.Collapsed;
        Get<CheckBox>("CropMusic").IsChecked=trimMusic;
        Label("CutHint").Visibility=HasTrack?Visibility.Collapsed:Visibility.Visible;
        bool active=Get<CheckBox>("Trim").IsChecked==true;
        SetRange(!active?0:cutIn>=0?cutIn:result!=null?result.DetectedFrom:0,
                 !active?source.Length:cutOut>=0?cutOut:result!=null?result.DetectedTo:source.Length);
    }
    void SetRange(int a,int b){
        StopToolPlayer();
        first=Math.Max(0,Math.Min(a,source.Length-Hz/6));last=Math.Min(source.Length,Math.Max(first+Hz/6,b));
        adjusting=true;
        foreach(var k in new[]{"Start","End"}){
            var s=Slide("Edge"+k);s.Maximum=source.Length/(double)Hz;
            int x=k=="Start"?first:last;s.Value=x/(double)Hz;Label("Stamp"+k).Text=ClockStamp(x);
        }
        adjusting=false;
        Label("CutLength").Text=ClockStamp(last-first)+" kept";
        var canvas=Get<Canvas>("CutWave");double step=canvas.ActualWidth/source.Length;
        Canvas.SetLeft(keep,first*step);keep.Width=(last-first)*step;
    }
    void CommitEdges(){
        cutIn=first;cutOut=last;trimMusic=HasTrack&&Get<CheckBox>("CropMusic").IsChecked==true;
        Get<CheckBox>("Trim").IsChecked=true;dirty=true;CloseTools();
    }
 }
}


