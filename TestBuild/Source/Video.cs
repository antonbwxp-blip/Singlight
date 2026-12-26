using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Reflection;
using Path=System.IO.Path;

namespace VoiceRoom {
 // Decode picture only. The sound card's played sample count determines which frame is shown.
 internal sealed class Frames : IDisposable {
    public const int Width=1280,Height=720,Fps=25,Bytes=Width*Height*4;
    readonly object gate=new object();
    readonly Queue<byte[]> available=new Queue<byte[]>(),ready=new Queue<byte[]>();
    readonly TaskCompletionSource<bool> opened=new TaskCompletionSource<bool>();
    readonly string file;
    readonly int first;
    Process decoder;
    bool stopping;
    int next;
    public volatile string Error;
    public int Current{get;private set;}
#if PREVIEW
    public int Buffered{get{lock(gate)return ready.Count;}}
#endif
    public Task<bool> Opened{get{return opened.Task;}}
    public Frames(string path,int index){
        file=path;first=next=index;Current=-1;
        var worker=new Thread(Decode){IsBackground=true,Name="Karaoke video"};
        worker.Start();
    }
    void Decode(){
        try{
            string seek=first==0?"":" -ss "+(first/(double)Fps).ToString("F3",CultureInfo.InvariantCulture);
            string filter="fps=25:start_time=0,scale=1280:720:force_original_aspect_ratio=decrease:force_divisible_by=2,pad=1280:720:(ow-iw)/2:(oh-ih)/2:black,setsar=1";
            string args="-nostdin -loglevel error -threads 3 -filter_threads 2 -protocol_whitelist file,pipe"+seek+
                " -i \""+file+"\" -map 0:V:0 -an -sn -dn -vf \""+filter+"\" -pix_fmt bgra -threads 1 -f rawvideo pipe:1";
            var psi=new ProcessStartInfo(Audio.Ffmpeg,args){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var p=new Process{StartInfo=psi}){
                lock(gate){
                    if(stopping)return;
                    p.Start();decoder=p;
                }
                try{
                    p.ErrorDataReceived+=delegate(object sender,DataReceivedEventArgs e){if(!String.IsNullOrEmpty(e.Data))Error=e.Data;};
                    p.BeginErrorReadLine();
                    var output=p.StandardOutput.BaseStream;
                    for(int j=0;j<6;j++)lock(gate)available.Enqueue(new byte[Bytes]);
                    while(true){
                        byte[] buffer;
                        lock(gate){
                            while(!stopping&&available.Count==0)Monitor.Wait(gate);
                            if(stopping)return;
                            buffer=available.Dequeue();
                        }
                        int offset=0;
                        while(offset<Bytes){
                            int got=output.Read(buffer,offset,Bytes-offset);
                            if(got==0)return;
                            offset+=got;
                        }
                        lock(gate){if(stopping)return;ready.Enqueue(buffer);}
                        opened.TrySetResult(true);
                    }
                }finally{
                    lock(gate){decoder=null;}
                    try{if(!p.HasExited)p.Kill();}catch{}
                    p.WaitForExit(1000);
                }
            }
        }catch(Exception e){Error=e.Message;}
        finally{opened.TrySetResult(false);}
    }
    public bool Paint(int target,WriteableBitmap image){
        if(target<next||!image.TryLock(new Duration(TimeSpan.Zero)))return false;
        try{
        byte[] candidate=null;
        lock(gate){
            while(next<=target&&ready.Count!=0){
                if(candidate!=null)available.Enqueue(candidate);
                candidate=ready.Dequeue();Current=next++;
            }
            Monitor.Pulse(gate);
        }
        if(candidate==null)return false;
        try{
            System.Runtime.InteropServices.Marshal.Copy(candidate,0,image.BackBuffer,Bytes);
            image.AddDirtyRect(new Int32Rect(0,0,Width,Height));
        }
        finally{lock(gate){available.Enqueue(candidate);Monitor.Pulse(gate);}}
        return true;
        }finally{image.Unlock();}
    }
    public void Dispose(){
        lock(gate){
            if(stopping)return;stopping=true;
            Monitor.PulseAll(gate);
            try{if(decoder!=null&&!decoder.HasExited)decoder.Kill();}catch{}
        }
    }
 }

 internal sealed class VideoStage:IDisposable {
    readonly Window owner;
    readonly string movie;
    readonly float[] audio;
    readonly Image surface;
    readonly WriteableBitmap[] bitmaps=new WriteableBitmap[7];
    int nextImage;
    readonly Action toggle;
    readonly Action<string> report;
    readonly Func<bool> active,toggleTake;
    readonly Func<double?> clock;
    readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
    readonly UserControl view;
    readonly ContentControl dock;
    readonly TextBlock time,status;
    readonly Button preview,record,full;
    readonly Border elapsed;
    readonly Grid timeline;
    readonly double duration;
    Device audition;
    readonly Slider monitor,volume;
    readonly Button mute;
    double lastMonitor=85,lastPreview=68;
    Slider ActiveVolume{get{return recording?monitor:volume;}}
    void LevelChanged(){
        if(monitor.Value>0)lastMonitor=monitor.Value;
        if(volume.Value>0)lastPreview=volume.Value;
        if(audition!=null)audition.Volume=(float)(volume.Value/100);
        mute.Content=ActiveVolume.Value>0?"Mute":"Unmute";
        mute.ToolTip=(ActiveVolume.Value>0?"Mute ":"Unmute ")+(recording?"monitor":"preview");
    }
    Frames frames;
    bool fullscreen,disposed,locked,recording;
    double position;
    int origin;
    WindowState oldState;
    Window floating;
    bool returnOnExit;
    void ArrangeDock(bool embedded){
        dock.Visibility=embedded?Visibility.Visible:Visibility.Collapsed;
        var card=(Border)owner.FindName("TimelineCard");
        ((Border)owner.FindName("AudioInsights")).Visibility=embedded?Visibility.Collapsed:Visibility.Visible;
        
        card.Margin=new Thickness(0,embedded?6:0,0,0);
    }
    void Detach(){
        if(floating!=null){Redock();return;}
        dock.Content=null;ArrangeDock(false);
        var w=new Window{Title="Singlight Studio  |  Karaoke",Icon=owner.Icon,Owner=owner,Width=960,Height=660,MinWidth=540,MinHeight=350,Background=Studio.BrushFor("Canvas"),Content=view,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        floating=w;record.Visibility=Visibility.Visible;w.PreviewKeyDown+=Keys;
        w.SourceInitialized+=delegate{Studio.ThemeCaption(w);};
        ((Button)view.FindName("HideVideo")).Content="Dock";
        w.Closed+=delegate{
            floating=null;record.Visibility=Visibility.Collapsed;w.Content=null;fullscreen=false;full.Content="Full screen";
            ((Button)view.FindName("HideVideo")).Content="Detach";
            dock.Content=view;ArrangeDock(!disposed);
        };
        w.Show();
    }
    void Redock(){if(floating!=null)floating.Close();}
    public bool Previewing{get{return audition!=null;}}
    internal double PreviewTime{get{return audition==null?position:audition.Seconds;}}
    public bool Visible{get{return floating!=null||dock.Visibility==Visibility.Visible;}}
    public static bool Candidate(string file){
        return !new List<string>{".mp3",".wav",".flac",".aac",".wma",".m4a",".opus",".aif",".aiff"}.Contains(Path.GetExtension(file).ToLowerInvariant());
    }
    public VideoStage(Window main,string media,float[] waveFile,double length,Frames initial,Action toggleRecording,
        Func<bool> inPlayback,Func<double?> getClock,Action<string> note,Action<double> seekTake,Func<bool> mixReady,Func<bool> takeShortcut){
        owner=main;movie=media;audio=waveFile;duration=length;frames=initial;toggle=toggleRecording;
        active=inPlayback;clock=getClock;report=note;toggleTake=takeShortcut;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Video.xaml"))view=(UserControl)XamlReader.Load(stream);
        dock=(ContentControl)owner.FindName("VideoDock");
        dock.Content=view;
        monitor=(Slider)view.FindName("VideoMonitor");
        volume=(Slider)view.FindName("VideoVolume");
        monitor.Style=volume.Style=(Style)owner.FindResource("VolumeSlider");
        Studio.LinkVolume(monitor,(Slider)owner.FindName("Monitor"));
        Studio.LinkVolume(volume,(Slider)owner.FindName("PreviewVolume"));
        mute=(Button)view.FindName("Mute");
        monitor.ValueChanged+=delegate{LevelChanged();};
        volume.ValueChanged+=delegate{LevelChanged();};
        mute.Click+=delegate{
            var slider=ActiveVolume;
            slider.SetCurrentValue(Slider.ValueProperty,slider.Value>0?0.0:recording?lastMonitor:lastPreview);
        };
        ((Button)view.FindName("HideVideo")).Click+=delegate{Detach();};
        ((TextBlock)view.FindName("TitleText")).Text=Path.GetFileNameWithoutExtension(movie);
        surface=(Image)view.FindName("Picture");
        preview=(Button)view.FindName("Audition");record=(Button)view.FindName("Capture");full=(Button)view.FindName("Full");
        time=(TextBlock)view.FindName("Time");status=(TextBlock)view.FindName("VideoState");
        elapsed=(Border)view.FindName("Elapsed");timeline=(Grid)view.FindName("Timeline");
        preview.Click+=delegate{Preview();};record.Click+=delegate{if(!locked)toggle();};
        full.Click+=delegate{Full(!fullscreen);};
        surface.MouseLeftButtonDown+=(s,e)=>{if(e.ClickCount==2)Full(!fullscreen);};
        PointerBars.Scrub(timeline,()=>!locked&&!recording&&duration>0,part=>{
            elapsed.Width=timeline.ActualWidth*part;
            time.Text=Stamp(part*duration)+"  /  "+Stamp(duration);
        },part=>{
            double at=Math.Max(0,Math.Min(duration-.06,part*duration));
            if(active()||(!Previewing&&mixReady()))seekTake(at);else PlayFrom(at);
        });
        timeline.PreviewMouseWheel+=(sender,e)=>{
            if(locked||recording||duration<=0||timeline.IsMouseCaptured)return;
            e.Handled=true;
            int steps=PointerBars.WheelSteps(timeline,e.Delta);
            if(steps==0)return;
            double at=Math.Max(0,Math.Min(duration-.06,PreviewTime+steps));
            if(active()||(!Previewing&&mixReady()))seekTake(at);
            else if(Previewing)PlayFrom(at);
            else ShowFrame(at);
        };
        owner.PreviewKeyDown+=Keys;
        timer.Tick+=delegate{Update();};
        Controls(false,false);
    }
    void Keys(object sender,KeyEventArgs e){
        if(!Visible||e.Handled||e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase||e.OriginalSource is ComboBox)return;
        if(e.Key==Key.Escape){if(fullscreen)Full(false);else if(floating!=null)Redock();else return;e.Handled=true;}
        else if(e.Key==Key.F11){if(!e.IsRepeat)Full(!fullscreen);e.Handled=true;}
        else if(e.Key==Key.Space&&!mute.IsKeyboardFocused&&Keyboard.Modifiers==ModifierKeys.None){
            e.Handled=true;
            if(!e.IsRepeat&&!locked&&!recording&&(Previewing||!toggleTake()))Preview();
        }
    }
    public void Show(){
        if(disposed)return;
        if(floating==null)ArrangeDock(true);else floating.Activate();
        timer.Start();Update();
    }
    void Full(bool value){
        if(fullscreen==value)return;
        if(value){returnOnExit=floating==null;if(returnOnExit)Detach();oldState=floating.WindowState;}
        fullscreen=value;
        floating.WindowState=WindowState.Normal;
        floating.WindowStyle=value?WindowStyle.None:WindowStyle.SingleBorderWindow;
        floating.ResizeMode=value?ResizeMode.NoResize:ResizeMode.CanResize;
        floating.WindowState=value?WindowState.Maximized:oldState;
        if(!value&&returnOnExit)Redock();
        full.Content=value?"Exit full screen":"Full screen";
    }
    internal Action BeforePlayback;
    public void ReturnToStudio(bool keepAudio=false){
        Redock();if(!keepAudio)StopPreview();if(!Previewing)timer.Stop();
        ArrangeDock(false);CloseFrames();
    }
    public void Controls(bool busy,bool live){
        locked=busy;recording=live;LevelChanged();
        record.Visibility=floating==null?Visibility.Collapsed:Visibility.Visible;
        record.Tag=live?"Recording":null;
        record.Content=live?"Recording":"Record";
        record.IsEnabled=!busy;preview.IsEnabled=!busy&&!live&&!active();
        preview.Content=Previewing?"Ⅱ   Pause":"▶   Preview";
        status.Text=live?"RECORDING":busy?"WORKING":Previewing?"PREVIEW":active()?"PLAYING":"VIDEO";
        status.Foreground=live?Studio.BrushFor("Coral"):Studio.BrushFor("UiSecond");
        timeline.Cursor=!busy&&!live?Cursors.Hand:Cursors.Arrow;
    }
    internal void PlayFrom(double at){
        if(locked||recording||active())return;
        StopPreview();ShowFrame(at);Preview();
    }
    void Preview(){
        if(locked||recording||active())return;
        if(Previewing){StopPreview();return;}
        try{
            if(position>=duration-.04)ShowFrame(0);
            if(BeforePlayback!=null)BeforePlayback();
            audition=Device.Playback(audio,2,position,(float)(volume.Value/100));audition.Start();
            Controls(false,false);
        }catch(Exception ex){StopPreview();report(ex.Message);}
    }
    public void StopPreview(){
        if(audition==null)return;
        position=audition.Seconds;audition.Dispose();audition=null;Controls(locked,recording);
    }
    void CloseFrames(){if(frames!=null){frames.Dispose();frames=null;}}
    void ResetFrames(int index){CloseFrames();origin=index;frames=new Frames(movie,index);}
    public async Task Cue(double seconds=0){
        StopPreview();
        Show();
        ShowFrame(seconds);
        var f=frames;
        if(f==null)return;
        await Task.WhenAny(f.Opened,Task.Delay(4000));
        if(frames==f&&Visible){
            if(!f.Opened.IsCompleted||!f.Opened.Result)throw new InvalidOperationException("Cannot start this video. Check that the original file is still available, or remove the track.");
            ShowFrame(seconds);
        }
    }
    static string Stamp(double sec){return string.Format("{0:00}:{1:00}",(int)(sec/60),(int)sec%60);}
    public void ShowFrame(double sec){
        position=Math.Min(duration,Math.Max(0,sec));
        if(!Visible)return;
        int index=Math.Max(0,(int)(Math.Min(position,Math.Max(0,duration-.04))*Frames.Fps));
        if(frames==null||index<origin||index<frames.Current||index-Math.Max(frames.Current,origin)>Frames.Fps*2&&Math.Abs(position-lastTime)>.50)
            ResetFrames(index);
        lastTime=position;
        // Rotate through buffers while WPF is still presenting an earlier frame.
        if(index!=frames.Current){
            if(bitmaps[nextImage]==null)bitmaps[nextImage]=new WriteableBitmap(Frames.Width,Frames.Height,96,96,PixelFormats.Bgr32,null);
            if(frames.Paint(index,bitmaps[nextImage])){
                surface.Source=bitmaps[nextImage];nextImage=(nextImage+1)%bitmaps.Length;
            }
        }
        if(timeline.IsMouseCaptured)return;
        string stamp=Stamp(position)+"  /  "+Stamp(duration);
        if(time.Text!=stamp)time.Text=stamp;
        double fill=Math.Max(0,timeline.ActualWidth*position/Math.Max(.01,duration));
        if(double.IsNaN(elapsed.Width)||Math.Abs(fill-elapsed.Width)>=1)elapsed.Width=fill;
    }
    double lastTime;
    void Update(){
        if(audition!=null){
            position=audition.Seconds;
            if(audition.Ended){string err=audition.Error;StopPreview();if(err!=null)report(err);position=0;}
        }
        if(!Visible){if(!Previewing)timer.Stop();return;}
        double? now=clock();
        ShowFrame(now??position);
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;owner.PreviewKeyDown-=Keys;ReturnToStudio();dock.Content=null;
    }
#if PREVIEW
    public double PlayTime{get{return audition==null?position:audition.Seconds;}}
    public string DebugTime{get{return String.Format("last tick {0:0.000}s, {1} queued",lastTime,frames.Buffered);}}
    public int Index{get{return frames==null?-1:frames.Current;}}
    public double TestLevel{get{return ActiveVolume.Value;}set{ActiveVolume.SetCurrentValue(Slider.ValueProperty,value);}}
    public float TestOutput{get{return audition==null?-1:audition.Volume;}}
    public void TestMute(){mute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    public void TestPreview(){Preview();}
    public void TestFull(bool value){Full(value);}
#endif
 }
}
