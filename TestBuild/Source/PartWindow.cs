using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Project=Singlight.Project;

namespace VoiceRoom {
 // Static, offline artwork. The QR matrix encodes the public Singlight site
 // (version 4, error correction Q, rows MSB first, quiet zone drawn below).
 internal static class VideoBrand {
    internal const int HoldSeconds=7,FadeFrames=24;
    internal static int FadeFramesAt(int fps){return FadeFrames*fps/30;}
    internal static double Fade(int frame,int count=FadeFrames){
        double t=frame/(double)(count+1);
        return t*t*(3-2*t);
    }
    internal const string Site="antonbwxp-blip.github.io/Singlight/";
    const string Matrix="/t8dP8ET1VBunGHLt0/2dduqmNLsFx2FB/qqqv4AcXoAfy9zmKwJfZvFjLGK3h3NqeA0+T3OjAcpPvvXqew5w73c/5sz2IQlzZtk4tk+zT/+z/g88inWADyJhkiRkG1qShuvjjai/IBb/8V/suLq0FhB8duu0a/d1S3iduoeFNkFZ0vc/gzx8QA=";
    static SolidColorBrush Ink(string hex){
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }
    static void Text(DrawingContext dc,string label,double x,double y,double size,FontWeight weight,Brush color){
        var type=new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,weight,FontStretches.Normal);
        dc.DrawText(new FormattedText(label,System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,type,size,color),new Point(x,y));
    }
    static void Logo(DrawingContext dc,double x,double y,double size){
        dc.PushTransform(new TranslateTransform(x,y));
        dc.PushTransform(new ScaleTransform(size/40,size/40));
        dc.DrawRoundedRectangle(Ink(StudioColors.LogoTile),null,new Rect(0,0,40,40),12,12);
        var pen=new Pen(Ink(StudioColors.LogoWave),3){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
        int k=0;
        foreach(double h in new[]{2.5,7.5,11.5,5.5,2.5}){
            dc.DrawLine(pen,new Point(10+k*5,20-h),new Point(10+k*5,20+h));k++;
        }
        dc.Pop();dc.Pop();
    }
    internal static FrameworkElement Badge(double scale=1){
        var drawing=new DrawingGroup();
        using(var dc=drawing.Open()){
            dc.DrawRoundedRectangle(Ink("#B218101B"),null,new Rect(0,0,181,52),16,16);
            Logo(dc,8,8,36);
            Text(dc,"Singlight",54,5,29,FontWeights.SemiBold,Brushes.White);
        }
        drawing.Freeze();
        return new Image{Source=new DrawingImage(drawing),Width=181*scale,Height=52*scale,Stretch=Stretch.Uniform,
            HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,
            Margin=new Thickness(0,30*scale,36*scale,0),Opacity=.86,IsHitTestVisible=false};
    }
    internal static DrawingVisual Card(int width,int height,int density){
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){
            double scale=height/(1080.0*density);
            dc.PushTransform(new ScaleTransform(scale,scale));
            var bg=new LinearGradientBrush(Ink("#27162E").Color,Ink("#100C1A").Color,32);
            dc.DrawRectangle(bg,null,new Rect(0,0,1920,1080));
            var glow=new RadialGradientBrush(Ink("#5BA43D55").Color,Colors.Transparent);
            dc.DrawEllipse(glow,null,new Point(1530,480),800,800);
            // A low ribbon of sound leaves the text and QR quiet zone clear.
            for(int j=0;j<14;j++){
                var curve=new StreamGeometry();
                using(var path=curve.Open()){
                    path.BeginFigure(new Point(0,862+j*11),false,false);
                    path.BezierTo(new Point(470,640+j*13),new Point(665,1190-j*6),new Point(1150,942+j*7),true,false);
                    path.BezierTo(new Point(1450,767+j*9),new Point(1720,1110+j*8),new Point(1920,780+j*14),true,false);
                }
                dc.DrawGeometry(null,new Pen(new LinearGradientBrush(Ink("#66FF896F").Color,Ink("#457E74ED").Color,0),2),curve);
            }
            Logo(dc,164,306,119);
            Text(dc,"Singlight Studio",319,292,101,FontWeights.Bold,Brushes.White);
            Text(dc,"Make karaoke. Record your voice.",166,483,53,FontWeights.SemiBold,Ink("#FFE7DE"));
            Text(dc,"Scan to get the free Windows app",168,604,40,FontWeights.SemiBold,Ink("#FFAB96"));
            Text(dc,Site,169,675,32,FontWeights.Normal,Ink("#DDCEDF"));
            dc.Pop();
            // Integer module sizes at 720p, 1080p and 4K survive 4:2:0 encoding.
            const int modules=33;
            double unit=Math.Round(height/90.0)/density;
            double x=Math.Round(width*.785)/density-modules*unit/2;
            double y=Math.Round(height*.48)/density-modules*unit/2;
            dc.DrawRoundedRectangle(Brushes.White,null,new Rect(x-5*unit,y-5*unit,43*unit,43*unit),3*unit,3*unit);
            byte[] bits=Convert.FromBase64String(Matrix);
            for(int i=0;i<modules*modules;i++)if((bits[i/8]&(128>>(i%8)))!=0)
                dc.DrawRectangle(Brushes.Black,null,new Rect(x+(i%modules)*unit,y+(i/modules)*unit,unit,unit));
        }
        return visual;
    }
 }
 internal sealed partial class LiveLyricsPane {
    internal readonly Window Win;
    internal readonly Grid View;
    readonly Action<bool> expand;
    bool shown;
    int revision;
    internal Task Ready=Task.FromResult(0);
    readonly List<string> files=new List<string>(),titles=new List<string>(),songNames=new List<string>();
    readonly Brush playing=StudioColors.Get("Control");
    readonly List<ThemePicker.LyricWord> chips=new List<ThemePicker.LyricWord>();
    readonly List<Arrangement> undo=new List<Arrangement>(),redo=new List<Arrangement>();
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
    readonly DispatcherTimer saveLater=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(450)};
    bool online;
    Project project;
    PartBook book;
    Arrangement A{get{return book.Active;}}
    internal PartAudio audio;
    PartPipe pipe;Device speaker;
    internal bool IsPlaying{get{return speaker!=null;}}
    internal Device PreviewDevice{get{return speaker;}}
    internal double PreviewOrigin{get{return playbackOffset;}}
    internal double AudioTime{get{return speaker==null?now:speaker.Seconds+playbackOffset;}}
    internal Action BeforePlayback,PauseRecord;
    internal Action<int> FollowMode;
    bool followingRecord;
    internal void PauseAudio(){if(speaker!=null||preparingPreview)Pause();}
    internal bool PlayingTrack{get{return speaker!=null&&!reviewing;}}
    internal bool SkipHarmony{get{return project.SkipHarmonies;}}
    internal Func<string,int> KeyForPreview=file=>Preferences.Data.SingingKey(file)??0;
    internal Func<int,int,float[]> RecordBuffer;
    int previewTicket,playingKey,preparedKey;
    bool preparingPreview;
    PartRequest prepared;
    Task<float[]> preparedAudio;

    // Keep the source stems unshifted for timing, editing, recording and export.
    // Cache just the last complete stereo monitor mix, including its key.
    internal Task<float[]> PreparedMonitor(PartRequest request,int key){
        return request!=null&&IsPrepared(request.Audio,request.Mode,request.Revision,key)?preparedAudio:null;
    }
    bool IsPrepared(PartAudio source,int mode,int version,int key){
        return prepared!=null&&prepared.Audio==source&&prepared.Mode==mode&&
            (mode!=0||prepared.Revision==version)&&preparedKey==key&&
            !preparedAudio.IsFaulted&&!preparedAudio.IsCanceled;
    }
    Task<float[]> ShiftedMonitor(int key){
        int mode=EditorMode;
        if(IsPrepared(audio,mode,revision,key))return preparedAudio;
        var buffer=RecordBuffer==null?null:RecordBuffer(mode,key);
        var request=new PartRequest{Audio=audio,Score=A.Copy(),Revision=revision,Mode=mode};
        prepared=request;preparedKey=key;
        if(buffer==null)buffer=request.Reuse(mode==1?0:key);
        return preparedAudio=buffer!=null&&buffer.Length==audio.Music.Length?
            Task.FromResult(buffer):Task.Run(()=>request.Preview(key));
    }
    internal void FollowPreview(double? time){
        if(!shown||book==null||loading||inTake||speaker!=null||scrub||dragging)return;
        if(!time.HasValue){
            if(followingRecord){followingRecord=false;B("Play").Content="Preview";StopFollowing();}
            return;
        }
        bool start=!followingRecord;followingRecord=true;reviewing=false;
        if(start){ClearSelection();B("Play").Content="Pause";}
        now=Math.Max(0,Math.Min(project.Duration,time.Value));Paint();
        if(start&&current>=0&&AutoFollow)Reveal(current,true);
    }
    void ReleasePreview(){if(followingRecord){followingRecord=false;B("Play").Content="Preview";PauseRecord();}}
    internal string CurrentFile{get{return index>=0?files[index]:null;}}
    bool updating,dirty,ended,full,dragging,scrub,scrubPlay,loading;
    int anchor=-1,tip=-1,current=-1,index=-1;
    int L{get{return Math.Min(anchor,tip);}}int R{get{return Math.Max(anchor,tip);}}
    double now,from;
    CancellationTokenSource load,lookup,calibrating;
    T UI<T>(string id) where T:FrameworkElement{return (T)View.FindName(id);}
    Button B(string id){return UI<Button>(id);}
    ComboBox Pick(string id){return UI<ComboBox>(id);}
    Slider Slide(string id){return UI<Slider>(id);}
    void Info(string id,string text){var t=UI<TextBlock>(id);t.Text=text;t.ToolTip=text;}
    void Status(string text){Info("Status",text);}
    static string Clock(double time){return String.Format("{0}:{1:00}",(int)time/60,(int)time%60);}
    static string Fine(double time){return String.Format("{0}:{1:00.00}",(int)time/60,time%60);}
    void ActionOn(string name,Action action){
        B(name).Click+=delegate{try{action();}catch(Exception e){Status(e.Message);}};
    }
    internal LiveLyricsPane(Window owner,Action<bool> makeFull,Action record){
        Win=owner;expand=makeFull;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Parts.xaml"))View=(Grid)XamlReader.Load(stream);
        View.SizeChanged+=delegate{Resize();};
        timer.Tick+=delegate{PlaybackTick();};saveLater.Tick+=delegate{saveLater.Stop();Save();};

        Pick("Songs").ItemsSource=titles;
        Pick("Songs").SelectionChanged+=delegate{if(!updating&&Pick("Songs").SelectedIndex>=0)SelectSong(Pick("Songs").SelectedIndex);};
        Pick("Mode").ItemsSource=Pick("FinalMode").ItemsSource=PartRequest.LiveModes;
        RestoreModes();
        Pick("Mode").SelectionChanged+=delegate{
            if(updating||book==null)return;
            RememberModes();
            if(!reviewing){
                if(followingRecord&&FollowMode!=null)FollowMode(EditorMode);
                Plan();Paint();
            }
        };
        Pick("FinalMode").SelectionChanged+=delegate{
            if(updating||book==null)return;
            RememberModes();
            if(!reviewing)return;
            bool resume=speaker!=null;
            if(resume)Pause();
            Paint();
            if(resume)Play(now);
        };
        ActionOn("Undo",()=>History(undo,redo));ActionOn("Redo",()=>History(redo,undo));
        var menu=UI<Border>("CorrectionMenu");
        var gear=B("Corrections");
        ActionOn("Corrections",()=>{
            if(menu.IsVisible){menu.Visibility=Visibility.Collapsed;return;}
            menu.Visibility=Visibility.Visible;
            menu.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        });
        foreach(string id in new[]{"Recognize","CheckCredits","CalibrateTiming","KeepSecond"})
            B(id).Click+=delegate{menu.Visibility=Visibility.Collapsed;gear.Focus();};
        Win.PreviewMouseDown+=OnWindowMouseDown;
        Win.Deactivated+=delegate{menu.Visibility=Visibility.Collapsed;};
        gear.IsVisibleChanged+=delegate{if(!gear.IsVisible)menu.Visibility=Visibility.Collapsed;};
        ActionOn("Recognize",Recognize);
        ActionOn("KeepSecond",KeepSecondSinger);
        ActionOn("CalibrateTiming",CalibrateTiming);
        InitDrag();
        var editorScroll=UI<ScrollViewer>("Scroll");
        // Balance the scrollbar gutter so the text stays on the sheet's centerline.
        editorScroll.ScrollChanged+=(sender,e)=>{
            if(e.ViewportWidthChange==0)return;
            double gutter=Math.Max(0,editorScroll.ActualWidth-editorScroll.ViewportWidth);
            UI<StackPanel>("Rows").Margin=new Thickness(gutter,0,0,0);
        };
        editorScroll.PreviewMouseDown+=delegate{StopFollowing();};
        editorScroll.PreviewMouseWheel+=delegate{StopFollowing();manualScroll.Restart();};
        editorScroll.Unloaded+=delegate{StopFollowing();};
        InitEditor(record);
        ActionOn("Me",()=>Assign(PartRole.Me));
        ActionOn("CheckCredits",()=>{
            if(lookup!=null){lookup.Cancel();lookup=null;State();Status("Online lookup canceled.");}
            else Search(true);
        });
        ActionOn("Backing",()=>Assign(PartRole.Backing));
        ActionOn("Swap",()=>{
            bool range=(Keyboard.Modifiers&ModifierKeys.Shift)!=0;
            if(range&&L<0){Status("Select words to swap singers.");return;}
            CrashReports.Note(CrashReports.Step.Swap,range?R-L+1:A.Words.Length);
            Remember();A.Swap(range?L:0,range?R:A.Words.Length-1);
            RefreshRoles(range?"Singers swapped for the selection.":"Singers swapped for the whole song.",range?L:0,range?R:A.Words.Length-1);
        });
        ActionOn("Play",()=>{if(reviewing){Pause();reviewing=false;Seek(now,true);}else Toggle();});
        var first=UI<System.Windows.Controls.Primitives.ToggleButton>("First");
        first.Click+=delegate{
            if(first.IsChecked==true&&book!=null){reviewing=false;Seek(A.FirstLineCue,true);}
        };
        UI<Grid>("SheetTools").SizeChanged+=delegate{ArrangeSheetTools();};
        Slide("Volume").ValueChanged+=delegate{if(speaker!=null)speaker.Volume=Gain;};
        var timeline=Slide("Timeline");
        timeline.PreviewMouseLeftButtonDown+=(s,e)=>{if(audio==null)return;scrub=true;scrubPlay=speaker!=null||followingRecord;ReleasePreview();Pause();};
        timeline.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent,new MouseButtonEventHandler((s,e)=>EndSeek()),true);
        timeline.LostMouseCapture+=delegate{if(scrub)Win.Dispatcher.BeginInvoke(new Action(EndSeek));};
        timeline.ValueChanged+=delegate{
            if(!updating&&book!=null){if(scrub){now=timeline.Value;Paint();}else Seek(timeline.Value,speaker!=null||followingRecord);}
        };
        Win.PreviewKeyDown+=Keys;
        Win.Deactivated+=delegate{EndDrag();};
        State();
    }
    internal void Enter(IEnumerable<string> paths,string preferred,bool useWeb){
        RestoreModes();
        if(book!=null)Paint();
        online=useWeb;shown=true;State();CrashReports.Mark(Activity.LiveLyrics);
        int count=files.Count;
        foreach(var path in paths)AddSong(path);
        if(files.Count!=count)Pick("Songs").Items.Refresh();
        int desired=preferred==null?-1:files.FindIndex(f=>SongKey.SameFile(f,preferred));
        if(desired<0&&index<0&&files.Count>0)desired=0;
        if(desired>=0&&desired!=index)Pick("Songs").SelectedIndex=desired;
        else if(index<0){State();Status("Press Ctrl+O to open a project, or make a song in Create karaoke.");}
        else if(audio==null&&book!=null&&load==null)ReloadAudio();
        Resize();
        if(speaker!=null&&current>=0)Reveal(current,true);
    }
    internal void ReloadHarmony(string file,bool skip){
        if(book==null||project==null||!SongKey.SameFile(file,CurrentFile))return;
        project.SkipHarmonies=skip;
        revision++;ReloadAudio();
    }
    async void ReloadAudio(){Ready=LoadAudio();await Ready;}
    void OnWindowMouseDown(object sender,MouseButtonEventArgs e){
        var menu=UI<Border>("CorrectionMenu");
        if(menu.IsVisible&&!menu.IsMouseOver&&!B("Corrections").IsMouseOver)
            menu.Visibility=Visibility.Collapsed;
        if(!shown||book==null||L<0||e.ChangedButton!=MouseButton.Left)return;
        var source=e.OriginalSource as Visual;
        if(source!=null){
            foreach(var control in new FrameworkElement[]{UI<StackPanel>("Rows"),Pick("SheetFont"),B("Me"),B("Backing"),B("Swap")})
                if(source==control||control.IsAncestorOf(source))return;
        }
        ClearSelection();
    }
    internal void Leave(){
        UI<Border>("CorrectionMenu").Visibility=Visibility.Collapsed;
        EndDrag();StopRecognition();StopCalibration();if(lookup!=null){lookup.Cancel();lookup=null;}shown=false;scrub=scrubPlay=false;
        StopFollowing();followingRecord=false;
        if(speaker==null){Pause();reviewing=false;}
        Save();
        if(full)Expand();
    }
    internal void ThemeChanged(){
        if(book==null)return;
        ApplySheetType();
        FillWord(-1,now);
        if(L>=0)Select(anchor,tip);
        Paint();
    }
    internal bool Close(){
        if(!Save()&&MessageBox.Show(Win,"Close without saving recent changes?","Live lyrics",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return false;
        ended=true;EndDrag();Cancel();Pause();timer.Stop();saveLater.Stop();Win.PreviewKeyDown-=Keys;Win.PreviewMouseDown-=OnWindowMouseDown;return true;
    }
    void Resize(){
        var grid=UI<Grid>("Layout");var fit=View;
        double width=Math.Max(1,fit.ActualWidth),height=Math.Max(1,fit.ActualHeight);
        if(width<100||height<100){width=Win.ActualWidth-16;height=Win.ActualHeight-40;}
        double factor=Math.Max(1,Math.Max(1080/width,753/height));
        grid.Width=Math.Max(1036,width*factor-36);grid.Height=Math.Max(729,height*factor-16);
        // The editor card has 16 units of padding and a one-unit border on each side.
        UI<Grid>("Player").Width=Math.Max(1322,grid.Width-34);
    }
    void Keys(object sender,KeyEventArgs e){
        if(!shown||ended||!View.IsEnabled||e.Handled||e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase)return;
        var menu=UI<Border>("CorrectionMenu");
        if(menu.IsVisible){
            if(e.Key==Key.Escape){
                menu.Visibility=Visibility.Collapsed;B("Corrections").Focus();e.Handled=true;
            }
            return;
        }
        if(e.Key==Key.Space&&B("Corrections").IsKeyboardFocused)return;
        if(!inTake&&Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.O){Open();e.Handled=true;return;}
        if(new[]{"Songs","Mode","FinalMode","SheetFont"}.Any(id=>Pick(id).IsDropDownOpen))return;
        if(e.Key==Key.Escape&&full||e.Key==Key.F11){Expand();e.Handled=true;return;}
        if(book==null||loading)return;
        bool ctrl=Keyboard.Modifiers==ModifierKeys.Control;
        if(ctrl&&e.Key==Key.R){
            if(!e.IsRepeat&&B("RecordHere").IsEnabled)recordAction();
        }
        else if(ctrl&&(e.Key==Key.OemPlus||e.Key==Key.Add))WordSize(wordSize+1,true);
        else if(ctrl&&(e.Key==Key.OemMinus||e.Key==Key.Subtract))WordSize(wordSize-1,true);
        else if(ctrl&&(e.Key==Key.D0||e.Key==Key.NumPad0))WordSize(17,true);
        else if(inTake)return;
        else if(ctrl&&e.Key==Key.Z)History(undo,redo);
        else if(ctrl&&e.Key==Key.Y)History(redo,undo);
        else if(ctrl&&e.Key==Key.A)Select(0,A.Words.Length-1);
        else if(ctrl&&e.Key==Key.S)Save();
        else if(e.Key==Key.Space){if(!e.IsRepeat)Toggle();}
        else if(e.Key==Key.F2&&L==R)Edit();
        else if(!ctrl&&(e.Key==Key.D1||e.Key==Key.NumPad1))Assign(PartRole.Me);
        else if(!ctrl&&(e.Key==Key.D2||e.Key==Key.NumPad2))Assign(PartRole.Backing);
        else if(!ctrl&&UI<StackPanel>("Rows").IsKeyboardFocusWithin&&(e.Key==Key.Return||e.Key==Key.Back)){
            if(!e.IsRepeat&&L>0&&A.Words[L].BreakBefore==(e.Key==Key.Back))ToggleParagraph();
        }
        else return;
        e.Handled=true;
    }
    void ArrangeSheetTools(){
        var fonts=UI<StackPanel>("FontTools");
        // Keep the pickers together above the singer row when the project title would be squeezed.
        var singers=UI<StackPanel>("SingerTools");
        var picker=Pick("Songs");
        double rightInset=B("Corrections").Width+12;
        double fixedWidth=fonts.ActualWidth-picker.ActualWidth;
        double room=UI<Grid>("SheetTools").ActualWidth-singers.Margin.Left-singers.ActualWidth-rightInset-fixedWidth-20;
        bool above=full||room<190;
        picker.Width=above?360:Math.Min(360,room);
        Grid.SetRow(fonts,above?0:1);
        fonts.VerticalAlignment=above?VerticalAlignment.Center:VerticalAlignment.Bottom;
        fonts.Margin=above?new Thickness(0):new Thickness(0,0,rightInset,10);
    }
    void Expand(){
        full=!full;
        UI<Grid>("SheetTools").Visibility=full?Visibility.Collapsed:Visibility.Visible;
        UI<Border>("CorrectionMenu").Visibility=Visibility.Collapsed;
        ArrangeSheetTools();
        UI<TextBlock>("SheetHeading").Text=full?"Live lyrics":"Who sings?";
        expand(full);Resize();Reveal(current);
        if(speaker==null&&!inTake)CrashReports.Mark(Activity.LiveLyrics,now,-1,0,full);
    }
    void State(){
        bool ready=book!=null&&!loading;
        UI<TextBlock>("Empty").Visibility=book==null?Visibility.Visible:Visibility.Collapsed;
        UI<Border>("EditPanel").IsEnabled=ready;
        Pick("Songs").IsEnabled=!inTake;
        foreach(string name in new[]{"PartsBar","Mode","FinalMode","Corrections"})UI<FrameworkElement>(name).IsEnabled=ready&&!inTake;
        if(!ready||inTake)UI<Border>("CorrectionMenu").Visibility=Visibility.Collapsed;
        B("CalibrateTiming").IsEnabled=ready&&audio!=null&&!inTake&&lookup==null&&recognizing==null&&calibrating==null;
        B("KeepSecond").IsEnabled=B("CalibrateTiming").IsEnabled;
        B("CheckCredits").IsEnabled=ready&&!inTake&&recognizing==null&&calibrating==null;
        B("CheckCredits").Content=lookup==null?"Correct lyrics online":"Cancel lookup";
        UI<StackPanel>("Rows").IsHitTestVisible=!inTake;
        foreach(string name in new[]{"Play","First","LiveBreaks","Timeline"})UI<FrameworkElement>(name).IsEnabled=ready&&audio!=null&&!inTake;
        B("Recognize").IsEnabled=calibrating==null&&ready&&audio!=null&&!inTake;
        B("Recognize").Content=recognizing==null?"Auto recognize singers":"Cancel recognition";
        B("Recognize").ToolTip=recognizing!=null?"Stop analyzing this song.":ready&&A.Words.All(w=>w.Manual)?
            "Review suggestions from the voices and lyric patterns before replacing your manual choices.":
            "Use the voices and lyric patterns to assign parts on this PC. Keeps your manual choices.";
        B("Undo").IsEnabled=undo.Count>0&&!inTake;B("Redo").IsEnabled=redo.Count>0&&!inTake;
        B("PreviewTake").Visibility=inTake?Visibility.Collapsed:Visibility.Visible;
        B("PreviewTake").IsEnabled=ready&&!inTake&&HasTakeForSong();
        B("RecordHere").IsEnabled=inTake?tracking:ready&&audio!=null;
    }

 }
 internal partial class Studio {
    void LayoutTakeControls(){
        var grid=Get<Grid>("TakeControls");
        var exports=Get<Viewbox>("TakeExports");
        var transport=Get<Viewbox>("TakeTransport");
        double width=grid.ActualWidth;
        bool stacked=width<940;
        Grid.SetRow(Get<CheckBox>("BestTake"),stacked?1:0);
        Grid.SetColumn(transport,stacked?0:1);
        Grid.SetColumnSpan(transport,stacked?3:1);
        Grid.SetColumn(exports,stacked?1:2);
        Grid.SetColumnSpan(exports,stacked?2:1);
        Grid.SetRow(exports,stacked?1:0);
        exports.Margin=stacked?new Thickness(0,5,0,0):new Thickness(0);
    }
    internal const int RecordedMode=4;
    internal sealed class VideoResolution {
        internal static readonly VideoResolution HD=new VideoResolution("HD 720p",720);
        internal static readonly VideoResolution FullHD=new VideoResolution("Full HD 1080p",1080);
        internal static readonly VideoResolution UHD=new VideoResolution("4K UHD",2160);
        internal readonly string Name;
        internal readonly int Width,Height;
        VideoResolution(string name,int height){Name=name;Height=height;Width=height*16/9;}
        public override string ToString(){return Name+"  ·  "+Width+" × "+Height;}
    }
    internal static ComboBox VideoResolutionPicker(StackPanel body,int height=1080){
        var row=new DockPanel{Margin=new Thickness(0,14,0,0)};
        row.Children.Add(new TextBlock{Text="Resolution",VerticalAlignment=VerticalAlignment.Center,
            FontWeight=FontWeights.SemiBold,Width=104});
        var picker=new ComboBox{ItemsSource=new[]{VideoResolution.HD,VideoResolution.FullHD,VideoResolution.UHD},
            SelectedItem=height==720?VideoResolution.HD:height==2160?VideoResolution.UHD:VideoResolution.FullHD,Height=35,
            ToolTip="720p is fastest. 4K takes longer and usually creates a larger file."};
        System.Windows.Automation.AutomationProperties.SetName(picker,"Resolution");
        row.Children.Add(picker);body.Children.Add(row);
        return picker;
    }
    internal static ComboBox VideoRatePicker(StackPanel body,int fps=30){
        var row=new DockPanel{Margin=new Thickness(0,14,0,0)};
        row.Children.Add(new TextBlock{Text="Frame rate",VerticalAlignment=VerticalAlignment.Center,
            FontWeight=FontWeights.SemiBold,Width=104});
        var picker=new ComboBox{ItemsSource=new[]{"30 fps","60 fps"},SelectedIndex=fps==60?1:0,Height=35,
            ToolTip="60 fps makes motion smoother. It renders twice as many frames and can take longer, especially at 4K."};
        System.Windows.Automation.AutomationProperties.SetName(picker,"Frame rate");
        row.Children.Add(picker);body.Children.Add(row);
        return picker;
    }
    static string AudioLabel(int mode){
        return mode==RecordedMode?"Recorded mix":PartRequest.LiveModes[mode];
    }
    internal static readonly string[] VideoStyles={"Karaoke video","Lyrics video","No lyrics"};
    internal static ComboBox VideoStylePicker(StackPanel body,int style=0){
        var row=new DockPanel();
        row.Children.Add(new TextBlock{Text="Video style",VerticalAlignment=VerticalAlignment.Center,
            FontWeight=FontWeights.SemiBold,Width=104});
        var picker=new ComboBox{ItemsSource=VideoStyles,SelectedIndex=style>=0&&style<VideoStyles.Length?style:0,Height=35};
        System.Windows.Automation.AutomationProperties.SetName(picker,"Video style");
        row.Children.Add(picker);body.Children.Add(row);
        var hint=new TextBlock{Foreground=StudioColors.Get("UiSubtle"),FontSize=13,TextWrapping=TextWrapping.Wrap,
            Margin=new Thickness(0,6,0,14)};
        var hints=new[]{"Timed word fills and cues follow your karaoke settings.",
            "One centered phrase at a time, with a steady text size and no karaoke cues.",
            "Just the animated record, spectrum and background."};
        hint.Text=hints[picker.SelectedIndex];
        picker.SelectionChanged+=delegate{if(picker.SelectedIndex>=0)hint.Text=hints[picker.SelectedIndex];};
        body.Children.Add(hint);
        return picker;
    }
    internal static CheckBox VideoBrandingPicker(StackPanel body){
        var option=new CheckBox{Content="Singlight logo and "+VideoBrand.HoldSeconds+"-second QR outro",Margin=new Thickness(0,14,0,0),
            IsChecked=!Preferences.Data.HideVideoBranding,VerticalContentAlignment=VerticalAlignment.Center,
            ToolTip="Show a small corner logo during the song. After the music ends, fade into a QR code for Singlight Studio and hold it for seven seconds. Clear this to export without either."};
        body.Children.Add(option);
        return option;
    }
    // Live stems are in the original key. The existing movie and recorded
    // mix buffers have already been transposed once by the Record player.
    internal static int VideoShift(int target,int current,bool movie,int mode){
        return movie||mode==RecordedMode?target-current:target;
    }
    internal static float[] VideoExcerpt(PartRequest request,int mode,Result take,int shift){
        float[] ready=mode==RecordedMode?(take==null?null:take.Mix):
            mode==3&&request.Audio.Lead==null?request.Audio.Music:null;
        if(mode==RecordedMode&&ready==null)throw new InvalidOperationException("This mix is no longer available.");
        int frames=ready==null?request.Audio.Frames:ready.Length/2;
        if(frames==0)throw new InvalidOperationException("No audio available.");
        int origin=mode==RecordedMode?take.MixFrom:0;
        int count=Math.Min(frames,12*Audio.Rate);
        var word=request.Score.Words.FirstOrDefault(w=>w.End*Audio.Rate>origin);
        int first=word==null?0:(int)(word.Start*Audio.Rate)-origin-Audio.Rate;
        int start=Math.Max(0,Math.Min(frames-count,first));
        var samples=new float[count*2];
        if(ready!=null)Array.Copy(ready,start*2,samples,0,samples.Length);
        else{
            var audio=request.Audio;
            audio.Mix(start,samples,count,new PartPlan(request.Score,mode,audio.Shared,audio));
        }
        samples=PartRequest.Shift(samples,shift);
        for(int i=0;i<Math.Min(count/2,2400);i++){
            float gain=i/2400f;
            int end=2*(count-1-i);
            samples[2*i]*=gain;samples[2*i+1]*=gain;
            samples[end]*=gain;samples[end+1]*=gain;
        }
        return samples;
    }
    sealed class VideoKeyPreview:IDisposable {
        readonly Studio owner;
        readonly PartRequest request;
        readonly bool movie;
        readonly int current;
        readonly ComboBox keys;
        readonly Button listen;
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};
        Device speaker;
        int generation,mode;
        bool active;
        internal int Target{get{return KeyChoice.ShiftAt(keys.SelectedIndex);}}
        Task<Result> rendering;
        internal bool Rendering{get{return rendering!=null&&!rendering.IsCompleted;}}
        internal VideoKeyPreview(Studio studio,PartRequest source,bool existing,int initial,StackPanel body){
            owner=studio;request=source;movie=existing;current=studio.sessionKey;mode=initial;
            var row=new DockPanel{Margin=new Thickness(0,14,0,0)};
            row.Children.Add(new TextBlock{Text="Singing key",FontWeight=FontWeights.SemiBold,
                VerticalAlignment=VerticalAlignment.Center,Width=104});
            listen=new Button{Content="Preview",Width=100,Height=35,Margin=new Thickness(8,0,0,0),
                ToolTip="Listen to 12 seconds of the selected soundtrack at this key."};
            DockPanel.SetDock(listen,Dock.Right);row.Children.Add(listen);
            keys=new ComboBox{ItemsSource=KeyChoice.Options(studio.recordKeys.Original),
                Height=35,SelectedIndex=KeyChoice.IndexFor(Preferences.Data.VideoKey(source.Song.Folder,SongKey.Clamp(current))),
                ToolTip="Remember this video key for this song. The Record key stays the same."};
            System.Windows.Automation.AutomationProperties.SetName(keys,"Video singing key");
            row.Children.Add(keys);body.Children.Add(row);
            timer.Tick+=delegate{if(speaker!=null&&speaker.Ended)Stop();};
            listen.Click+=delegate{if(active)Stop();else Start();};
            keys.SelectionChanged+=delegate{if(active)Start();};
        }
        internal void Choose(int next){mode=next;if(active)Start();}
        void Stop(){
            generation++;active=false;timer.Stop();
            if(speaker!=null){speaker.Dispose();speaker=null;}
            listen.Content="Preview";
        }
        public void Dispose(){Stop();}
        async void Start(){
            Stop();active=true;
            int ticket=generation;
            listen.Content="Cancel";
            try{
                await Task.Delay(160);
                if(ticket!=generation)return;
                int selected=mode,shift=VideoShift(Target,current,movie,selected);
                Result take=null;
                if(selected==RecordedMode){
                    if(movie)take=owner.result;
                    else{
                        if(!Rendering)rendering=owner.VideoRecording();
                        take=await rendering;
                    }
                    if(ticket!=generation)return;
                }
                var samples=await Task.Run(()=>VideoExcerpt(request,selected,take,shift));
                if(ticket!=generation)return;
                speaker=Device.Playback(samples,2,0,owner.PreviewGain);
                speaker.Start();listen.Content="Stop";timer.Start();
            }catch(Exception ex){
                if(ticket!=generation)return;
                Stop();MessageBox.Show(Window.GetWindow(keys),ex.Message,"Video preview");
            }
        }
    }
    internal static int VideoSound(int saved,bool movie,bool available,int fallback){
        if(saved==RecordedMode&&available)return saved;
        if(saved==3||(!movie&&saved>=0&&saved<3))return saved;
        return available?RecordedMode:movie?3:fallback;
    }
    bool ShowVideoOptions(Action<StackPanel> build,Func<string> validate){
        var dialog=new Window();
        var frame=StudioDialog(dialog,Win,"Create video",498);
        var heading=DialogHeader(dialog,frame);
        heading.Children.Add(new TextBlock{Text=dialog.Title,VerticalAlignment=VerticalAlignment.Center,
            FontSize=20,FontWeight=FontWeights.SemiBold});
        var content=new StackPanel{Margin=new Thickness(0,0,4,0)};
        frame.Children.Add(new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=Math.Max(130,SystemParameters.WorkArea.Height-225)});
        build(content);
        var error=new TextBlock{Foreground=StudioColors.Get("Danger"),TextWrapping=TextWrapping.Wrap};
        frame.Children.Add(error);
        var actions=new StackPanel{HorizontalAlignment=HorizontalAlignment.Right,Orientation=Orientation.Horizontal,Margin=new Thickness(0,18,0,0)};
        actions.Children.Add(new Button{Content="Cancel",IsCancel=true,Width=96,Height=35});
        var next=new Button{Content="Next",IsDefault=true,Width=96,Height=35,Margin=new Thickness(9,0,0,0)};
        next.Click+=delegate{
            try{error.Text=validate();if(String.IsNullOrEmpty(error.Text))dialog.DialogResult=true;}
            catch(Exception ex){error.Text=ex.Message;}
        };
        actions.Children.Add(next);frame.Children.Add(actions);
        return dialog.ShowDialog()==true;
    }
    int ChooseVideoAudio(PartRequest request,out VideoResolution resolution,out VideoStyle style,out bool branded,out int key,out int fps,bool movie=false){
        bool available=movie?Have&&!dirty&&result!=null&&result.Mix!=null:CanUseVideoRecording();
        var prefs=Preferences.Data;
        int choice=VideoSound(movie?prefs.ExportMovieSound:prefs.ExportVideoSound,movie,available,request.FinalMode);
        ComboBox picker=null,size=null,rate=null;
        CheckBox branding=null;
        VideoKeyPreview preview=null;
        bool ok=ShowVideoOptions(body=>{
            picker=VideoStylePicker(body,prefs.ExportVideoStyle);
            body.Children.Add(new TextBlock{Text="Soundtrack",FontWeight=FontWeights.SemiBold});
            var descriptions=new[]{
                "Use the parts assigned in Who sings.",
                "Music with the original singers.",
                "Isolated vocals without the instruments.",
                "Music with vocals removed.",
                available?"Use your current mix, including its length and trim.":"Record a take for this song to use your mix."
            };
            if(movie)descriptions[3]="Use the soundtrack from this karaoke project.";
            var tracks=new StackPanel();
            body.Children.Add(tracks);
            foreach(int option in movie?new[]{RecordedMode,3}:new[]{1,RecordedMode,3,2,0}){
                int id=option;
                bool enabled=id!=RecordedMode||available;
                var name=movie&&id==3?"Karaoke audio":AudioLabel(id);
                var caption=new StackPanel{Margin=new Thickness(9,0,0,0)};
                caption.Children.Add(new TextBlock{Text=name,FontWeight=FontWeights.SemiBold,
                    Foreground=StudioColors.Get("UiText"),FontSize=15});
                caption.Children.Add(new TextBlock{Text=descriptions[id],FontSize=13,
                    Foreground=StudioColors.Get("UiSubtle"),TextWrapping=TextWrapping.Wrap,MaxWidth=360});
                var radio=new RadioButton{Content=caption,VerticalContentAlignment=VerticalAlignment.Center,
                    Template=(ControlTemplate)Win.FindResource("VideoSoundtrack"),
                    IsEnabled=enabled,Opacity=enabled?1:.6,IsChecked=id==choice,Tag=id,
                    Margin=new Thickness(0,7,0,0),Cursor=enabled?Cursors.Hand:Cursors.Arrow};
                System.Windows.Automation.AutomationProperties.SetName(radio,name);
                radio.Checked+=delegate{choice=id;if(preview!=null)preview.Choose(id);};
                if(id==choice)radio.Loaded+=delegate{radio.BringIntoView();};
                tracks.Children.Add(radio);
            }
            preview=new VideoKeyPreview(this,request,movie,choice,body);
            size=VideoResolutionPicker(body,prefs.ExportVideoHeight);
            rate=VideoRatePicker(body,prefs.ExportVideoFps);
            branding=VideoBrandingPicker(body);
        },()=>preview.Rendering?"Finishing the recorded mix…":choice==RecordedMode&&!(movie?available:CanUseVideoRecording())?"This recording is no longer available. Choose another track.":null);
        preview.Dispose();key=preview.Target;
        style=(VideoStyle)Math.Max(0,picker.SelectedIndex);
        resolution=(VideoResolution)size.SelectedItem;
        fps=rate.SelectedIndex==1?60:30;
        branded=branding.IsChecked==true;
        if(ok){
            prefs.ExportVideoStyle=(int)style;prefs.ExportVideoHeight=resolution.Height;prefs.ExportVideoFps=fps;
            if(movie)prefs.ExportMovieSound=choice;else prefs.ExportVideoSound=choice;
            prefs.HideVideoBranding=!branded;
            prefs.RememberVideoKey(request.Song.Folder,key,sessionKey);
            Preferences.Save();
        }
        return ok?choice:-1;
    }
    internal sealed class ExportEstimate {
        double lastTime,lastFraction,rate;
        string label="Estimating time…";
        internal string Update(double fraction,double seconds){
            if(fraction>=1)return "";
            // Skip encoder startup. Sample at most once per second, using real
            // elapsed time so slow frames and uneven batches carry their weight.
            if(fraction<=0)return label;
            if(lastFraction==0){lastTime=seconds;lastFraction=fraction;return label;}
            double dt=seconds-lastTime;
            if(dt<(rate==0?3:1)||fraction<=lastFraction)return label;
            double sample=(fraction-lastFraction)/dt;
            rate=rate==0?sample:rate+(sample-rate)*(1-Math.Exp(-dt/15));
            lastTime=seconds;lastFraction=fraction;
            int left=Math.Max(1,(int)Math.Round((1-fraction)/rate));
            return label="About "+(left>=3600?left/3600+"h "+left/60%60+"m":
                left>=60?left/60+"m "+left%60+"s":left+"s")+" left";
        }
    }
    internal sealed class ExportProgress:Window {
        readonly TextBlock remaining;
        readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
        ExportEstimate estimate=new ExportEstimate();
        readonly TextBlock status,percent;
        readonly ProgressBar bar;
        internal readonly Button CancelButton;
        internal ExportProgress(Window owner,string details){
            var body=StudioDialog(this,owner,"Create video",498);
            var heading=new DockPanel{Background=Brushes.Transparent};
            heading.MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==System.Windows.Input.MouseButtonState.Pressed)DragMove();};
            percent=new TextBlock{FontSize=18,FontWeight=FontWeights.SemiBold,Foreground=StudioColors.Get("UiAccentText"),Margin=new Thickness(10,0,0,0)};
            DockPanel.SetDock(percent,Dock.Right);heading.Children.Add(percent);
            status=new TextBlock{Text="Preparing audio…",FontSize=19,FontWeight=FontWeights.SemiBold,Foreground=Foreground,TextWrapping=TextWrapping.Wrap};
            heading.Children.Add(status);body.Children.Add(heading);
            LiveLyricsPane.Caption(body,details);
            bar=new ProgressBar{Height=8,Maximum=1,Margin=new Thickness(0,12,0,20),
                Template=(ControlTemplate)owner.FindResource("VideoExportBar")};
            System.Windows.Automation.AutomationProperties.SetName(bar,"Video export progress");
            body.Children.Add(bar);
            CancelButton=new Button{Content="Cancel",HorizontalAlignment=HorizontalAlignment.Right,Width=96,Height=35};
            var footer=new DockPanel();
            DockPanel.SetDock(CancelButton,Dock.Right);
            footer.Children.Add(CancelButton);
            remaining=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Foreground=Foreground,FontSize=14};
            footer.Children.Add(remaining);
            body.Children.Add(footer);
            PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;Close();}};
        }
        internal void Cancelling(){
            CancelButton.IsEnabled=false;status.Text="Cancelling…";percent.Text=remaining.Text="";
        }
        string Encoder="";
        internal void StartEncoder(string name){
            Encoder=name;estimate=new ExportEstimate();
        }
        internal void Report(double value){
            if(!CancelButton.IsEnabled)return;
            bar.Value=value;percent.Text=(int)(bar.Value*100)+"%";
            remaining.Text=estimate.Update(value,clock.Elapsed.TotalSeconds);
            status.Text=value>=1?"Finishing video…":"Creating video"+(Encoder==""?"":" · "+Encoder);
        }
    }
    void CreateVideo(bool movie=false){
        if(!OnRecord||Locked||ToolsOpen)return;
        if(movie?(songProject==null||back==null):(recordParts==null||recordDisplay==null))return;
        StopPlaying();Refresh();
        var request=recordParts;
        var project=movie?songProject:request.Song;
        int zoom=movie?Preferences.Data.RecordLyricPercent:recordDisplay.DisplayPercent;
        int exportKey;
        if(movie){
            // Singlight karaoke MP4s include three seconds of preroll before song time zero.
            var score=Arrangement.Create(project);
            foreach(var word in score.Words){word.Start+=3;word.End+=3;}
            request=new PartRequest{Song=project,Score=score,Audio=new PartAudio{Music=back},FinalMode=3};
        }
        VideoResolution resolution;VideoStyle style;bool branded;int fps;
        int mode=ChooseVideoAudio(request,out resolution,out style,out branded,out exportKey,out fps,movie);
        if(mode<0||project!=songProject||(!movie&&request!=recordParts))return;
        string soundtrack=movie&&mode==3?"Karaoke audio":AudioLabel(mode);
        int shift=VideoShift(exportKey,sessionKey,movie,mode);
        if(exportKey!=0)soundtrack+=" ("+SongKey.Label(exportKey)+")";
        string visual=VideoStyles[(int)style];
        string quality=resolution.Name;
        string name=project.Title+(string.IsNullOrWhiteSpace(project.Artist)?"":" - "+project.Artist);
        foreach(char c in Path.GetInvalidFileNameChars())name=name.Replace(c,'_');
        var picker=new SaveFileDialog{Title=visual+" · "+soundtrack+" · "+quality,
            Filter="MP4 video (*.mp4)|*.mp4",DefaultExt=".mp4",OverwritePrompt=true,
            FileName=name+" ("+visual+" - "+soundtrack+").mp4",InitialDirectory=Preferences.Data.VideoDestination(project.Folder)};
        if(picker.ShowDialog(Win)!=true)return;
        string path=picker.FileName;
        if(!String.Equals(Path.GetExtension(path),".mp4",StringComparison.OrdinalIgnoreCase)){
            Say("Choose an MP4 filename.");return;
        }
        bool replace=File.Exists(path);
        var dialog=new ExportProgress(Win,visual+" · "+soundtrack+" · "+quality+" · "+fps+" fps");
        using(var stop=new CancellationTokenSource()){
            bool done=false;
            dialog.CancelButton.Click+=delegate{dialog.Close();};
            dialog.Closing+=(s,e)=>{if(!done){e.Cancel=true;dialog.Cancelling();stop.Cancel();}};
            dialog.ContentRendered+=async delegate{
                try{
                    var take=mode==RecordedMode?(movie?result:await VideoRecording()):null;
                    stop.Token.ThrowIfCancellationRequested();
                    await LiveLyricsPane.ExportLive(project,request.Score.Copy(),request.Audio,mode,zoom,path,replace,stop.Token,
                        dialog.Report,take,mode==RecordedMode?request.FinalMode:mode,resolution,style,branded,dialog.StartEncoder,keyShift:shift,fps:fps);
                    Preferences.Data.VideoFolder=Path.GetDirectoryName(path);
                    Preferences.Save();
                    Say("Video saved to "+path);
                    FinishTone.Play(true);
                }catch(OperationCanceledException){Say("Video cancelled.");}
                catch(Exception ex){Say("Video could not be saved.");MessageBox.Show(dialog,ex.Message,"Create video");}
                finally{done=true;dialog.Close();}
            };
            dialog.ShowDialog();
        }
    }

 }
 internal sealed partial class LiveLyricsPane {
    // A listed codec can still have no device, no free session or no UHD
    // support. Ask the bundled FFmpeg to encode at the actual output size.
    internal static string[] HardwareChoices(int height,int fps=30){
        int mbps=(height>=2160?45:height>=1080?16:8)*fps/30;
        string rate=mbps+"M",buffer=(2*mbps)+"M";
        return new[]{
            "h264_nvenc -preset p5 -tune hq -rc vbr -cq 17 -b:v 0 -maxrate "+rate+" -bufsize "+buffer,
            "h264_qsv -preset medium -global_quality 17",
            "h264_amf -quality quality -rc cqp -qp_i 17 -qp_p 18"
        };
    }
    internal static string ProbeVideo(int width,int height,CancellationToken token,int fps=30){
        foreach(var codec in HardwareChoices(height,fps)){
            token.ThrowIfCancellationRequested();
            var args="-hide_banner -nostdin -v error -f lavfi -i color=black:s="+width+"x"+height+
                ":r="+fps+",format=bgra -frames:v 2 -c:v "+codec+" -pix_fmt yuv420p -f null -";
            var info=new System.Diagnostics.ProcessStartInfo(Audio.Ffmpeg,args){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
            try{
                using(var p=System.Diagnostics.Process.Start(info)){
                    p.BeginErrorReadLine();
                    try{
                        for(int ticks=0;ticks<45;ticks++){
                            if(p.WaitForExit(100)){if(p.ExitCode==0)return codec;break;}
                            token.ThrowIfCancellationRequested();
                        }
                    }finally{
                        if(!p.HasExited)try{p.Kill();}catch(InvalidOperationException){}
                        p.WaitForExit();
                    }
                }
            }catch(System.ComponentModel.Win32Exception){break;}
        }
        return null;
    }
    internal static string CodecName(string codec){
        if(codec==null)return "CPU";
        return codec.StartsWith("h264_nvenc")?"NVIDIA GPU":codec.StartsWith("h264_qsv")?"Intel GPU":"AMD GPU";
    }
    // Render a separate stage on the WPF dispatcher. Frame time comes from the
    // audio sample index, so a slow encoder cannot drop frames or shift lyrics.
    // Each STA owns its WPF visual tree, GL context and one transfer buffer.
    // Advance every clock tick, but rasterize only this worker's frames.
    sealed class MovieStage {
        readonly LyricStage screen;
        readonly FrameworkElement composition;
        readonly OutputWindow spectrum;
        readonly byte[] samples;
        readonly int origin;
        internal readonly int Dpi;
        internal MovieStage(Project song,Arrangement score,int mode,int zoom,VideoStyle style,bool branded,int density,Rect rect,int origin,int step,ReferenceSound guide=null){
            this.origin=origin;
            samples=new byte[step*4];
            Dpi=96*density;
            spectrum=new OutputWindow(2,origin*2);
            screen=new LyricStage{LiveControls=true,VocalGuide=guide,CornerRadius=new CornerRadius(0)};
            screen.PrepareExport(style,density);screen.Artwork(song,640*density);screen.SetScale(zoom);screen.Reset(score,mode);
            composition=screen;
            if(branded){
                var layers=new Grid();
                layers.Children.Add(screen);layers.Children.Add(VideoBrand.Badge(style==VideoStyle.Lyrics?.68*rect.Width/1920:1));
                composition=layers;
            }
            composition.Measure(rect.Size);composition.Arrange(rect);composition.UpdateLayout();
        }
        internal void Advance(Stream pcm,int pos,System.Windows.Media.Imaging.RenderTargetBitmap frame){
            int count=pcm.Read(samples,0,samples.Length);
            spectrum.Write(samples,count);
            screen.Paint((origin+pos)/(double)Audio.Rate,null,spectrum);
            if(frame==null)return;
            screen.UpdateLayout();
            frame.Clear();frame.Render(composition);
        }
    }
    sealed class MovieWorker {
        internal readonly AutoResetEvent Ready=new AutoResetEvent(false),Free=new AutoResetEvent(false);
        internal Thread Thread;
        internal byte[] Pixels;
        internal Exception Error;
    }
    sealed class MovieWorkerFailure:Exception {
        internal MovieWorkerFailure(Exception cause):base("Parallel rendering failed",cause){}
    }
    static byte[] RenderMovie(Func<MovieStage> create,int workers,string raw,int frames,int width,int height,
        Stream output,CancellationToken token,Action<int> progress,int step){
        var pool=new List<MovieWorker>();
        bool stopping=false;
        try{
            for(int i=0;i<workers;i++){
                int lane=i;
                var w=new MovieWorker();
                w.Thread=new Thread(()=>{
                    try{
                        StudioColors.RenderingMovie=true;
                        var stage=create();
                        var frame=new System.Windows.Media.Imaging.RenderTargetBitmap(width,height,stage.Dpi,stage.Dpi,PixelFormats.Pbgra32);
                        w.Pixels=new byte[width*height*4];
                        using(var pcm=File.OpenRead(raw)){
                            for(int pos=0;pos<frames;pos+=step){
                                if(Volatile.Read(ref stopping)||token.IsCancellationRequested)return;
                                bool draw=(pos/step)%workers==lane;
                                stage.Advance(pcm,pos,draw?frame:null);
                                if(!draw)continue;
                                frame.CopyPixels(w.Pixels,width*4,0);
                                w.Ready.Set();
                                w.Free.WaitOne();
                            }
                        }
                    }catch(Exception e){w.Error=e;}
                    finally{
                        w.Ready.Set();
                        Dispatcher.CurrentDispatcher.InvokeShutdown();
                    }
                }){IsBackground=true,Name="Singlight video "+lane};
                w.Thread.SetApartmentState(ApartmentState.STA);
                w.Thread.Start();pool.Add(w);
            }
            byte[] last=null;
            for(int pos=0;pos<frames;pos+=step){
                var w=pool[(pos/step)%workers];
                w.Ready.WaitOne();
                token.ThrowIfCancellationRequested();
                if(w.Error!=null)throw new MovieWorkerFailure(w.Error);
                last=w.Pixels;
                output.Write(last,0,last.Length);
                w.Free.Set();
                if(pos%(step*6)==0)progress(pos/step);
            }
            return last;
        }finally{
            Volatile.Write(ref stopping,true);
            foreach(var w in pool)w.Free.Set();
            foreach(var w in pool){
                w.Thread.Join();w.Ready.Dispose();w.Free.Dispose();
            }
        }
    }
    static int MovieWorkers(int frameCount,bool hardware){
        if(!Environment.Is64BitProcess||frameCount<12)return 1;
        int cores=Environment.ProcessorCount;
        int normal=Math.Max(1,Math.Min(4,cores/2));
        // Hardware encoding leaves more CPU time for WPF. Allow for the additional
        // full-resolution buffers, effects and visual trees before adding workers.
        if(hardware&&cores>=8&&frameCount>=60&&Preferences.Data.RoomShow){
            try{
                using(var reserve=new System.Runtime.MemoryFailPoint(2048))return 6;
            }catch(InsufficientMemoryException){}
        }
        return normal;
    }
    internal static async Task ExportLive(Project song,Arrangement score,PartAudio source,int mode,int zoom,
        string path,bool replace,CancellationToken token,Action<double> progress,Result take=null,int? visualMode=null,Studio.VideoResolution resolution=null,VideoStyle style=VideoStyle.Karaoke,bool branded=false,Action<string> encoderChanged=null,
        Func<int,int,CancellationToken,string> probe=null,int keyShift=0,int fps=30){
        const int RecordedMode=Studio.RecordedMode;
        if(fps!=30&&fps!=60)throw new ArgumentOutOfRangeException("fps");
        int step=Audio.Rate/fps,fadeFrames=VideoBrand.FadeFramesAt(fps);
        resolution=resolution??Studio.VideoResolution.FullHD;
        int width=resolution.Width,height=resolution.Height;
        // Rasterize the same 1080p composition at double density for UHD.
        // This keeps line breaks, margins and cue positions identical.
        int density=resolution==Studio.VideoResolution.UHD?2:1;
        // The mastered mix already contains its backing, key and trim. Use the
        // exact stereo buffer and advance the lyric and spectrum clocks together.
        float[] recorded=mode==RecordedMode&&take!=null?take.Mix:null;
        if(mode==RecordedMode&&(recorded==null||recorded.Length<2||recorded.Length%2!=0||take.MixFrom<0))
            throw new InvalidOperationException("No recorded mix is ready for this song. Record a take and try again.");
        int origin=recorded==null?0:take.MixFrom;
        // An existing movie already has a complete stereo bed, with no isolated vocal stems.
        if(mode==3&&source.Lead==null)recorded=source.Music;
        int frames=recorded==null?source.Frames:recorded.Length/2;
        // Preview and export use the same shift relative to this soundtrack.
        string filter=SongKey.Filter(keyShift);
        if(filter.Length!=0)filter+="apad=whole_len="+frames+",atrim=end_sample="+frames+",";
        if(branded)filter+="apad=pad_len="+(Audio.Rate*VideoBrand.HoldSeconds+step*fadeFrames)+",";
        string audioArgs=filter.Length==0?"":" -af "+Singlight.Studio.Q(filter.TrimEnd(','));
        string raw=Path.GetTempFileName();
        string video=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+".mp4");
        try{
            await Task.Run(()=>{
                token.ThrowIfCancellationRequested();
                var pipe=recorded==null?new PartPipe(source,new PartPlan(score,mode,source.Shared,source),frames):null;
                byte[] block=new byte[8192];
                using(var file=File.Create(raw)){
                    for(int pos=0;pos<frames;){
                        token.ThrowIfCancellationRequested();
                        int n=recorded==null?pipe.Read(pos,block,1):Audio.Pack(recorded,pos*2,block);
                        if(n<=0)throw new IOException("Incomplete audio mix.");
                        file.Write(block,0,n);pos+=n/4;
                    }
                }
            },token);
            token.ThrowIfCancellationRequested();
            string hardware=await Task.Run(()=>probe==null?ProbeVideo(width,height,token,fps):probe(width,height,token),token);
            var cpu="libx264 -preset veryfast -crf 17"+(density==2?" -threads:v "+Math.Min(8,Environment.ProcessorCount):"");
            double highest=0;
            Action<double> report=value=>progress(highest=Math.Max(highest,value));
            // Bound GPU contexts and memory, and leave cores available to the encoder.
            int workers=MovieWorkers(frames/step,hardware!=null);
            for(;;){
              token.ThrowIfCancellationRequested();
              if(encoderChanged!=null){highest=0;encoderChanged(CodecName(hardware));}
              report(0);
              bool encoderFailed=false;
              try{
                var rect=new Rect(0,0,width/density,height/density);
                Func<MovieStage> create=()=>new MovieStage(song,score,visualMode??(recorded==null?mode:0),zoom,style,branded,density,rect,origin,step,source.Shape);
                var stage=workers>1?null:create();
                var frame=workers>1&&!branded?null:new System.Windows.Media.Imaging.RenderTargetBitmap(width,height,96*density,96*density,PixelFormats.Pbgra32);
                byte[] pixels=workers>1?null:new byte[width*height*4];
                string args="-nostdin -hide_banner -loglevel error -f rawvideo -pix_fmt bgra -s "+width+"x"+height+" -framerate "+fps+" -i pipe:0 "+
                    "-f s16le -ar 48000 -ac 2 -i "+Singlight.Studio.Q(raw)+
                    (branded?" -vf tpad=stop_mode=clone:stop="+(fps*VideoBrand.HoldSeconds-1):"")+audioArgs+
                    " -c:v "+(hardware??cpu)+
                    " -pix_fmt yuv420p -c:a aac -b:a 256k -movflags +faststart -n "+Singlight.Studio.Q(video);
                var start=new System.Diagnostics.ProcessStartInfo(Audio.Ffmpeg,args){
                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true};
                using(var pcm=workers>1?null:File.OpenRead(raw))
                using(var enc=System.Diagnostics.Process.Start(start)){
                    var errors=enc.StandardError.ReadToEndAsync();
                    Task writing=null;
                    using(token.Register(()=>{try{if(!enc.HasExited)enc.Kill();}catch(InvalidOperationException){}})){
                        try{
                            var output=enc.StandardInput.BaseStream;
                            double totalFrames=Math.Ceiling(frames/(double)step)+(branded?fadeFrames+1:0);
                            if(workers>1){
                                IProgress<int> updates=new Progress<int>(index=>report(index/totalFrames));
                                pixels=await Task.Run(()=>RenderMovie(create,workers,raw,frames,width,height,output,token,updates.Report,step),token);
                            }else for(int pos=0;pos<frames;pos+=step){
                                token.ThrowIfCancellationRequested();
                                stage.Advance(pcm,pos,frame);
                                // Only CopyPixels overwrites the shared transfer buffer.
                                if(writing!=null)await writing;
                                token.ThrowIfCancellationRequested();
                                frame.CopyPixels(pixels,width*4,0);
                                if(density==2)writing=Task.Run(()=>output.Write(pixels,0,pixels.Length),token);
                                else await output.WriteAsync(pixels,0,pixels.Length,token);
                                if(pos%(step*6)==0){
                                    report((pos/step)/totalFrames);
                                    await Dispatcher.Yield(DispatcherPriority.Background);
                                }
                            }
                            if(writing!=null)await writing;
                            // Only the silent tail dissolves. Retain the last song frame
                            // and let FFmpeg repeat the final crisp QR frame for the hold.
                            if(branded){
                                token.ThrowIfCancellationRequested();
                                var last=System.Windows.Media.Imaging.BitmapSource.Create(width,height,96*density,96*density,PixelFormats.Pbgra32,null,pixels,width*4);
                                var card=VideoBrand.Card(width,height,density);
                                var art=card.Drawing;
                                var blend=new DrawingVisual();
                                var midnight=new SolidColorBrush(Color.FromRgb(29,17,37));
                                for(int i=1;i<=fadeFrames;i++){
                                    token.ThrowIfCancellationRequested();
                                    using(var dc=blend.RenderOpen()){
                                        // Dip through the card's background color so the two
                                        // sets of text never compete with one another.
                                        dc.DrawRectangle(midnight,null,rect);
                                        if(i<=fadeFrames/2){
                                            dc.PushOpacity(1-VideoBrand.Fade(i*2,fadeFrames));dc.DrawImage(last,rect);dc.Pop();
                                        }else{
                                            dc.PushOpacity(VideoBrand.Fade(i*2-fadeFrames,fadeFrames));dc.DrawDrawing(art);dc.Pop();
                                        }
                                    }
                                    frame.Clear();frame.Render(blend);frame.CopyPixels(pixels,width*4,0);
                                    await output.WriteAsync(pixels,0,pixels.Length,token);
                                    report((totalFrames-fadeFrames-1+i)/totalFrames);
                                    await Dispatcher.Yield(DispatcherPriority.Background);
                                }
                                token.ThrowIfCancellationRequested();
                                frame.Clear();frame.Render(card);
                                frame.CopyPixels(pixels,width*4,0);
                                await output.WriteAsync(pixels,0,pixels.Length,token);
                            }
                            enc.StandardInput.Close();
                            await Task.Run(()=>enc.WaitForExit());
                            token.ThrowIfCancellationRequested();
                            string error=await errors;
                            if(enc.ExitCode!=0||!File.Exists(video)||new FileInfo(video).Length==0){
                                encoderFailed=true;
                                throw new IOException(String.IsNullOrWhiteSpace(error)?"Video encoding failed.":error);
                            }
                        }catch(IOException){
                            // Broken pipe if the graphics driver drops the session.
                            encoderFailed=encoderFailed||enc.WaitForExit(500);
                            throw;
                        }finally{
                            // Cancellation can already have requested Kill. Wait for the
                            // file handles to be closed even if HasExited just changed.
                            if(!enc.HasExited)try{enc.Kill();}catch(InvalidOperationException){}
                            enc.WaitForExit();
                            // A render error can leave one pipe write pending. Drain it after
                            // shutdown without masking the original exception.
                            if(writing!=null)try{writing.Wait();}catch(AggregateException){}
                        }
                    }
                }
                break;
              }catch(MovieWorkerFailure ex){
                token.ThrowIfCancellationRequested();
                System.Diagnostics.Trace.WriteLine(ex);
                workers=1;
                File.Delete(video);
              }catch(IOException){
                token.ThrowIfCancellationRequested();
                if(!encoderFailed||hardware==null)throw;
                // Keep the original PCM, restart the visual clock from frame
                // zero, and never touch the destination until encoding succeeds.
                File.Delete(video);
                hardware=null;
                if(workers>1)workers=MovieWorkers(frames/step,false);
              }
            }
            token.ThrowIfCancellationRequested();
            if(replace)File.Replace(video,path,null);else File.Move(video,path);
            progress(1);
        }catch(Exception){token.ThrowIfCancellationRequested();throw;}
        finally{
            try{Singlight.SafeFiles.Retry("Removing temporary audio",raw,()=>{File.Delete(raw);return true;});}
            finally{Singlight.SafeFiles.Retry("Removing temporary video",video,()=>{File.Delete(video);return true;});}
        }
    }
    void AddSong(string path,bool explicitOpen=false){
        if(files.Any(f=>SongKey.SameFile(f,path))||!File.Exists(path))return;
        try{
            if(new FileInfo(path).Length>32000000)return;
            var p=Project.Open(path);if(p.VideoOnly&&!explicitOpen)return;
            AppendSong(path,p.DisplayName+"   /   "+p.Artist);
        }catch(Exception){}
    }
    internal HashSet<string> KnownSongs(){return new HashSet<string>(files,StringComparer.OrdinalIgnoreCase);}
    internal void ProjectRenamed(string path,Project saved){
        int id=files.FindIndex(f=>SongKey.SameFile(f,path));
        if(id<0)return;
        if(id==index&&project!=null)project.ProjectName=saved.ProjectName;
        string old=songNames[id],name=saved.DisplayName+"   /   "+saved.Artist;
        songNames[id]=name;
        var compare=StringComparer.OrdinalIgnoreCase;
        foreach(var group in Enumerable.Range(0,files.Count).Where(i=>compare.Equals(songNames[i],old)||
            compare.Equals(songNames[i],name)).GroupBy(i=>songNames[i],compare)){
            bool versions=group.Count()>1;
            foreach(int i in group)titles[i]=songNames[i]+(versions?"   /   "+SongKey.VersionName(files[i],File.GetLastWriteTimeUtc(files[i])):"");
        }
        var picker=Pick("Songs");bool prior=updating;
        updating=true;
        try{picker.Items.Refresh();picker.SelectedIndex=index;}
        finally{updating=prior;}
    }
    internal void FinishSongList(){
        Pick("Songs").Items.Refresh();
        if(shown&&index<0&&files.Count>0)Pick("Songs").SelectedIndex=0;
    }
    internal void AppendSong(string path,string name){
            if(files.Any(f=>String.Equals(f,path,StringComparison.OrdinalIgnoreCase)))return;
            int first=songNames.FindIndex(n=>String.Equals(n,name,StringComparison.OrdinalIgnoreCase));
            string label=name;
            if(first>=0){
                string original=songNames[first]+"   /   "+SongKey.VersionName(files[first],File.GetLastWriteTimeUtc(files[first]));
                label+="   /   "+SongKey.VersionName(path,File.GetLastWriteTimeUtc(path));
                titles[first]=original;
            }
            files.Add(path);songNames.Add(name);titles.Add(label);
    }
    void Open(){
        var d=new OpenFileDialog{Title="Open a song in Live lyrics",Filter="Singlight project|*.singlight",InitialDirectory=Preferences.Data.Destination??""};
        if(d.ShowDialog(Win)!=true)return;
        AddSong(d.FileName,true);int id=files.FindIndex(f=>SongKey.SameFile(f,d.FileName));
        if(id<0){Status("Choose a Singlight project with an instrumental MP3.");return;}
        Pick("Songs").Items.Refresh();Pick("Songs").SelectedIndex=id;
    }
    void Cancel(){
        EndDrag();StopRecognition();StopCalibration();
        if(lookup!=null){lookup.Cancel();lookup=null;}
        if(load!=null){load.Cancel();load=null;}
    }
    async void SelectSong(int id){
        if(id==index)return;
        if(!Save()){updating=true;Pick("Songs").SelectedIndex=index;updating=false;return;}
        ReleasePreview();Pause();reviewing=false;B("PreviewTake").Content="Play mastered mix";Cancel();revision++;now=0;index=id;audio=null;book=null;dirty=false;Info("Saved","");
        undo.Clear();redo.Clear();loading=true;State();
        UI<StackPanel>("Rows").Children.Clear();manualScroll.Reset();
        try{
            creditMessage=false;var p=Project.Open(files[id]);project=p;
            book=PartBook.Read(project,files[id]);
            if(ArtworkChanged!=null)ArtworkChanged();
            updating=true;Slide("Timeline").Maximum=p.Duration;Slide("Timeline").Value=0;updating=false;
            Info("Length",Clock(p.Duration));ResetArrangement();
            loading=false;State();Status("Preparing synchronized audio on this computer...");
            if(online&&!book.LoadedFromDisk&&!book.LookedUp&&A.Words.Any(w=>!w.Manual)&&A.Words.All(w=>w.Voice==null))Search();
            if(!book.LoadedFromDisk&&A.Words.Any(w=>w.Voice!=null||w.BreakBefore))Change();
            Ready=LoadAudio();await Ready;
        }catch(Exception e){loading=false;Status(e.Message);State();}
    }
    async Task LoadAudio(){
        if(load!=null)load.Cancel();
        var job=load=new CancellationTokenSource();var p=project;var local=book;
        Pause();prepared=null;preparedAudio=null;audio=null;State();
        if(shown)CrashReports.Mark(Activity.LoadingSong);
        try{
            var baseline=local.Active;
            var sample=!p.LeadLyricsOnly&&!local.LoadedFromDisk&&SingerCredits.Names(p.Artist).Length==2&&baseline.Rows().Take(12).Count()==12?baseline.Copy():null;
            SoundParts detected=null;
            var ready=await Task.Run(()=>{
                var input=PartAudio.Load(p,local,0,job.Token);
                if(sample!=null&&input.Shared){
                    try{detected=SoundParts.Analyze(input,sample,job.Token,true);}
                    catch(OperationCanceledException){throw;}
                    catch(Exception ex){CrashReports.Log("Verse comparison failed",ex);}
                }
                return input;
            });
            if(ended||job!=load)return;
            audio=ready;
            bool stops=ready.ApplyStops(local);
            bool revised=detected!=null&&local==book&&baseline==A&&detected.ApplyVerses(A);
            if(stops||revised)RefreshParts();
            if(revised)Change();
            if(lookup==null&&!creditMessage){
                int guesses=A.Words.Count(w=>w.Guessed&&!w.TextEdited);
                Status(guesses==0?(p.VocalReview?"Estimated lyric timing. Check the timing as you listen.":""):guesses+" unverified "+(guesses==1?"word":"words")+" marked with amber dots. Double-click to review.");
            }
        }catch(Exception e){if(job==load)Status(e.Message);}
        finally{if(job==load){load=null;State();if(shown)CrashReports.Mark(Activity.LiveLyrics);}job.Dispose();}
    }
    void ResetArrangement(){
        undo.Clear();redo.Clear();anchor=tip=-1;
        RestoreModes();
        RefreshParts();State();Plan();
    }
    void RefreshParts(){
        updating=true;
        try{
            BuildRows();Paint();
        }finally{updating=false;}
    }
    bool creditMessage;
    internal Func<Project,CancellationToken,string[]> ReadCredits;
    internal Func<Project,CancellationToken,Action<string,string>,string[]> ReadSheets=Singlight.Lyrics.CheckSheets;
    internal static bool CanRestore(Project p,Arrangement current,Arrangement original){
        if(p.LyricSource!="Automatic transcription"||current.Words.Length!=original.Words.Length||
           current.Lead!=null||p.Lines.Any(l=>l.Check=="Edited"))return false;
        for(int i=0;i<current.Words.Length;i++){
            var w=current.Words[i];var first=original.Words[i];
            if(w.Manual||w.TimingEdited||w.TextEdited||w.BreakEdited||w.Sound||w.Role!=PartRole.Me||w.Cast!=null||
               w.Text!=first.Text||w.Row!=first.Row||w.Start!=first.Start||w.End!=first.End)return false;
        }
        return true;
    }
    internal static Arrangement Restored(Arrangement current,Project recovery){
        var copy=current.Copy();
        copy.Words=Arrangement.Create(recovery).Words;
        foreach(var w in copy.Words)w.Role=PartRole.Me;
        // Preserve paragraph cues imported with the project when the online
        // edition starts the same line a little earlier or later.
        var starts=copy.Words.Where((w,i)=>i>0&&w.Row!=copy.Words[i-1].Row).ToArray();
        int next=0;
        foreach(var cue in current.Words.Where(w=>w.BreakBefore)){
            while(next+1<starts.Length&&Math.Abs(starts[next+1].Start-cue.Start)<Math.Abs(starts[next].Start-cue.Start))next++;
            if(next<starts.Length&&Math.Abs(starts[next].Start-cue.Start)<=.8)starts[next].BreakBefore=true;
        }
        return copy;
    }
    async void Search(bool deep=false){
        if(book==null||lookup!=null||inTake||recognizing!=null)return;
        var job=lookup=new CancellationTokenSource();job.CancelAfter(24000);
        var p=project;var target=A;string[] words=target.Words.Select(w=>w.Text).ToArray();
        State();Status(deep?"Checking words, paragraphs, singers and chorus timing...":"Checking online lyrics for paragraphs and singer credits...");
        try{
            var revised=(string[])words.Clone();
            var baseline=deep?Arrangement.Create(p):null;
            var protect=deep?SingerCredits.Protected(target,baseline):null;
            var timed=deep?target.Copy():null;var track=audio;
            bool restore=deep&&CanRestore(p,target,baseline);
            Project recovery=null;Arrangement replacement=null;
            int repaired=0;
            int[] paragraphs=null;
            var report=await Task.Run(()=>{
                var data=new SingerCredits.Evidence();
                string[] sheets;
                if(deep)repaired=ChorusTiming.Repair(timed,baseline,track,job.Token);
                try{sheets=ReadCredits!=null?ReadCredits(p,job.Token):deep?ReadSheets(p,job.Token,data.Add):Singlight.Lyrics.CreditSheets(p,job.Token);}
                catch(Exception ex){
                    job.Token.ThrowIfCancellationRequested();
                    if(repaired==0||!(ex is OperationCanceledException||ex is System.Net.WebException||ex is IOException))throw;
                    sheets=new string[0];
                }
                if(restore){
                    recovery=data.Recover(p,job.Token);
                    if(recovery!=null){
                        replacement=Restored(timed,recovery);
                        revised=replacement.Words.Select(w=>w.Text).ToArray();
                    }
                }
                var check=deep&&replacement==null?data.Compare(revised,protect,job.Token):new SingerCredits.Review();
                job.Token.ThrowIfCancellationRequested();
                paragraphs=SingerCredits.Paragraphs(revised,sheets.Concat(data.Bodies),job.Token);
                check.Credits=SingerCredits.Best(revised,sheets);
                return check;
            });
            var map=report.Credits;
            job.Token.ThrowIfCancellationRequested();
            if(ended||!shown||inTake||lookup!=job||book==null||target!=A)return;
            creditMessage=true;
            if(!words.SequenceEqual(A.Words.Select(w=>w.Text))){Status("Lyrics changed. Run Correct lyrics online again to match the new words.");return;}
            if(replacement!=null){
                if(!CanRestore(p,A,baseline)||IsPlaying||dragging){
                    Status("Playback or edits in progress. Check again when paused.");return;
                }
                var restored=Restored(A,recovery);
                restored.AddParagraphs(paragraphs);
                if(map!=null)restored.Credits(map);
                if(!p.LeadLyricsOnly)ReplyWords.Suggest(restored);
                Remember();book.Active=restored;book.LookedUp=map!=null;
                anchor=tip=current=-1;RefreshParts();Change(true);
                if(!dirty)Status(recovery.Report+" Undo to revert.");
                return;
            }
            var copy=A.Copy();
            if(map!=null)copy.Credits(map);
            int added=copy.AddParagraphs(paragraphs);
            for(int i=0;i<words.Length;i++){
                var word=copy.Words[i];
                word.Text=revised[i];
                if(repaired>0){
                    word.Start=timed.Words[i].Start;word.End=timed.Words[i].End;
                    word.Estimate=timed.Words[i].Estimate;
                }
            }
            int changes=copy.Words.Where((w,i)=>w.Role!=A.Words[i].Role).Count();
            if(added>0||repaired>0||report.Changed!=0||changes!=0||(map!=null&&!book.LookedUp)||copy.Words.Where((w,i)=>w.Voice!=A.Words[i].Voice||w.Section!=A.Words[i].Section).Any()){
                Remember();book.Active=copy;if(map!=null)book.LookedUp=true;RefreshParts();Change(true);
            }
            if(!dirty)Status((added>0?added+(added==1?" paragraph break added. ":" paragraph breaks added. "):"")+(repaired>0?"Repaired timing on "+repaired+" lines from repeated vocals. Undo to revert. ":"")+(deep?report.Summary()+" ":"")+(map==null?"No matching singer credits.":map.Named+" words with credits. "+changes+" assignments changed."));
        }catch(OperationCanceledException){if(job==lookup)Status("Online lookup timed out. Your choices are unchanged.");}
        catch(Exception){if(job==lookup)Status("Couldn't check online lyrics. Your choices are unchanged.");}
        finally{if(lookup==job){lookup=null;State();}job.Dispose();}
    }
    void StopCalibration(){
        if(calibrating!=null){calibrating.Cancel();calibrating=null;}
    }
    async void CalibrateTiming(){
        if(book==null||audio==null||inTake||loading||calibrating!=null||recognizing!=null||lookup!=null)return;
        var job=calibrating=new CancellationTokenSource();
        var target=A;var copy=A.Copy();var p=project;var track=audio;int before=revision;
        State();Status("Checking word timing against the isolated vocals…");
        try{
            IProgress<string> progress=new Progress<string>(message=>{
                if(!ended&&shown&&job==calibrating&&!job.IsCancellationRequested)Status(message);
            });
            int changed=await Task.Run(()=>Singlight.VocalClock.Calibrate(copy,p,track,job.Token,progress.Report));
            if(ended||!shown||job!=calibrating||book==null||inTake||track!=audio)return;
            if(target!=A||revision!=before||dragging){
                Status("The arrangement changed. Run timing calibration again when ready.");return;
            }
            if(changed==0){Status("No clear timing changes found. Your arrangement is unchanged.");return;}
            var updated=A.Copy();
            for(int i=0;i<updated.Words.Length;i++){
                updated.Words[i].Start=copy.Words[i].Start;
                updated.Words[i].End=copy.Words[i].End;
                updated.Words[i].Estimate=copy.Words[i].Estimate;
            }
            Remember();book.Active=updated;RefreshParts();Change(true);
            if(!dirty)Status("Adjusted timing in "+changed+(changed==1?" line.":" lines.")+" Undo to revert.");
        }catch(OperationCanceledException){}
        catch(Exception e){
            if(job==calibrating){CrashReports.Log("Timing calibration failed",e);Status("Couldn’t finish timing calibration. Check the vocal track.");}
        }finally{if(calibrating==job){calibrating=null;State();}job.Dispose();}
    }
    void Remember(){undo.Add(A.Copy());if(undo.Count>50)undo.RemoveAt(0);redo.Clear();State();}
    void History(List<Arrangement> source,List<Arrangement> dest){
        if(source.Count==0)return;
        dest.Add(A);book.Active=source.Last();source.RemoveAt(source.Count-1);
        anchor=Math.Min(anchor,A.Words.Length-1);tip=Math.Min(tip,A.Words.Length-1);
        RefreshParts();Change(true);State();
    }
    int FinalMode{get{return Math.Max(0,Pick("FinalMode").SelectedIndex);}}
    void RememberModes(){
        if(!PartRequest.RememberModes(EditorMode,FinalMode))Status("Could not save your backing choices for next time.");
    }
    void RestoreModes(){
        bool prior=updating;
        updating=true;
        try{
            Pick("Mode").SelectedIndex=PartRequest.ValidMode(Preferences.Data.LiveMonitorMode);
            Pick("FinalMode").SelectedIndex=PartRequest.ValidMode(Preferences.Data.LiveFinalMode);
        }finally{updating=prior;}
    }
    void Change(bool immediate=false){
        if(recognizing!=null){StopRecognition();State();}
        dirty=true;Info("Saved","Saving...");saveLater.Stop();Plan();
        if(immediate)Save();else saveLater.Start();
    }
    bool Save(){
        if(!dirty||book==null)return true;
        int before=Environment.TickCount;
        CrashReports.Note(CrashReports.Step.SaveStart);
        try{book.Save();CrashReports.Note(CrashReports.Step.SaveDone,unchecked(Environment.TickCount-before));dirty=false;saveLater.Stop();Info("Saved","Saved");return true;}
        catch(Exception e){CrashReports.Note(CrashReports.Step.SaveFailed,unchecked(Environment.TickCount-before));CrashReports.Log("Arrangement save failed",e);Info("Saved","Unsaved. Press Ctrl+S to retry.");Status(e.Message);return false;}
    }

    static string WordHint(PartWord word){
        return word.Guessed&&!word.TextEdited?"Unverified word · Double-click to review or correct it.":RoleName(word.Role);
    }
    void BuildRows(){
        StopFollowing();EndDrag();
        var editorFace=SheetFace;
        var padding=WordPadding(editorFace);
        var stack=UI<StackPanel>("Rows");stack.Children.Clear();chips.Clear();current=-1;completedWords=0;
        int count=0;
        foreach(var line in A.Rows()){
            var start=line.First();
            var direction=LyricStage.Flow(String.Join(" ",line.Select(w=>w.Text)));
            bool paragraph=count>0&&start.BreakBefore;
            var wrap=new WrapPanel{FlowDirection=direction,Tag=paragraph,Margin=LineMargin(paragraph)};
            foreach(var w in line){
                int id=count++;
                var chip=new ThemePicker.LyricWord{Guessed=w.Guessed&&!w.TextEdited,InkRole=SheetInk(w.Role),Background=Brushes.Transparent,Child=new TextBlock{Text=w.Text,FontFamily=editorFace,FontWeight=sheetFont.At(wordSize),FontSize=SheetSize},
                    Margin=new Thickness(0,1,1,1),Padding=padding,Cursor=Cursors.Hand,CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(0,0,0,2),
                    ToolTip=WordHint(w)};
                ((TextBlock)chip.Child).SetResourceReference(TextBlock.ForegroundProperty,"Sl"+chip.InkRole);
                ((TextBlock)chip.Child).SizeChanged+=WordResized;
                chip.Tag=id;chip.MouseRightButtonUp+=WordMenu;
                chips.Add(chip);wrap.Children.Add(chip);
            }
            stack.Children.Add(wrap);
        }
        Select(anchor,tip);
    }
    static string SheetInk(PartRole role){
        return Arrangement.RoleFor(role)==PartRole.Me?"SheetMe":"SheetSecond";
    }
    // Share the played color across lines. Only the current word needs a moving brush.
    readonly LinearGradientBrush wordFill=new LinearGradientBrush(Colors.Black,Colors.White,0);
    int completedWords;
    static Color SelectionInk(){return StudioColors.Get("SheetSelection").Color;}
    void SizeWordFill(TextBlock text){
        // WPF can split a single word into separate glyphs for punctuation.
        // Use the full TextBlock width even when shaping produces many runs.
        bool rtl=LyricStage.Flow(text.Text)==FlowDirection.RightToLeft;
        double width=text.ActualWidth;
        wordFill.MappingMode=width>0?BrushMappingMode.Absolute:BrushMappingMode.RelativeToBoundingBox;
        if(width<=0)width=1;
        wordFill.StartPoint=new Point(rtl?width:0,0);
        wordFill.EndPoint=new Point(rtl?0:width,0);
    }
    void WordResized(object sender,SizeChangedEventArgs e){
        var text=(TextBlock)sender;
        if(text.Foreground==wordFill)SizeWordFill(text);
    }
    internal string PickSheetInk(UIElement root,Point point){
        if(book==null||chips.Count==0||!View.IsVisible||!root.IsAncestorOf(View))return null;
        var menu=UI<Border>("CorrectionMenu");
        if(menu.IsVisible&&new Rect(menu.RenderSize).Contains(root.TranslatePoint(point,menu)))return null;
        var scroll=UI<ScrollViewer>("Scroll");
        if(!scroll.IsVisible||!new Rect(scroll.RenderSize).Contains(root.TranslatePoint(point,scroll)))return null;
        var rows=UI<StackPanel>("Rows");
        var p=root.TranslatePoint(point,rows);
        if(!new Rect(rows.RenderSize).Contains(p))return null;
        // Other lines can still be waiting for layout while this line is visible.
        foreach(WrapPanel line in rows.Children){
            var local=rows.TranslatePoint(p,line);
            if(local.Y<0||local.Y>line.ActualHeight)continue;
            foreach(ThemePicker.LyricWord word in line.Children){
                var box=new Rect(word.RenderSize);
                box.Inflate(1,1);
                if(box.Contains(line.TranslatePoint(local,word)))return word.PickInk(root,point);
            }
        }
        return null;
    }
    internal void RefreshWordInk(){
        // The active gradient holds color values, unlike the other words' live brushes.
        if(current>=0)PaintChip(current);
    }
    void PaintChip(int i){
        if(i<0||i>=chips.Count||book==null||i>=A.Words.Length)return;
        var chip=chips[i];
        chip.InkRole=SheetInk(A.Words[i].Role);
        if(i!=current)chip.Played=i<completedWords?1:0;
        bool selected=L<=i&&i<=R;
        var text=(TextBlock)chip.Child;
        chip.Selected=selected;
        if(selected)text.Foreground=StudioColors.Get("SheetSelection");
        else if(i==current){
            SizeWordFill(text);
            wordFill.GradientStops[0].Color=StudioColors.Get("PlayedInk").Color;
            wordFill.GradientStops[1].Color=StudioColors.Get(chip.InkRole).Color;
            text.Foreground=wordFill;
        }else if(i<completedWords)
            text.Foreground=StudioColors.Get("PlayedInk");
        else text.SetResourceReference(TextBlock.ForegroundProperty,"Sl"+chip.InkRole);
    }
    // A.At returns the first word that hasn't ended, including in rests.
    // Repaint only the span crossed since the last frame or seek.
    void FillWord(int idx,double time){
        int count=idx<0?0:time>=A.Words[idx].End?idx+1:idx;
        int active=idx>=0&&count==idx&&time>=A.Words[idx].Start?idx:-1;
        if(current!=active||completedWords!=count){
            int first=Math.Min(completedWords,count);
            int last=Math.Max(completedWords-1,count-1);
            last=Math.Max(last,Math.Max(current,active));
            completedWords=count;current=active;
            for(int i=first;i<=last;i++)PaintChip(i);
        }
        if(active<0)return;
        var word=A.Words[idx];
        double part=Math.Max(0,Math.Min(1,(time-word.Start)/Math.Max(.000001,word.End-word.Start)));
        chips[idx].Played=part;
        wordFill.GradientStops[0].Offset=part-.035;
        wordFill.GradientStops[1].Offset=part+.035;
    }
    void ClearSelection(){
        if(L>=0)Select(-1,-1);
    }
    void Select(int a,int b){
        int x=L,y=R;anchor=a;tip=b;
        int first=x<0?L:L<0?x:Math.Min(x,L);
        for(int i=Math.Max(0,first);i<=Math.Max(y,R);i++)PaintChip(i);
    }
    void ToggleParagraph(){
        if(book==null||inTake||L<=0||L>=A.Words.Length)return;
        int first=L;
        Remember();
        var word=A.Words[first];word.BreakBefore=!word.BreakBefore;word.BreakEdited=true;
        RefreshParts();Change(true);
        UI<StackPanel>("Rows").Focus();
        Reveal(first);
        Status(word.BreakBefore?"Paragraph added. Word timing is unchanged.":"Paragraph break removed.");
    }
    static string RoleName(PartRole role){return Arrangement.RoleFor(role)==PartRole.Me?"Me":"Second singer";}
    void Assign(PartRole role){
        if(L<0){Status("Select words to assign a singer.");return;}
        CrashReports.Note(role==PartRole.Me?CrashReports.Step.AssignMe:CrashReports.Step.AssignSecond,R-L+1);
        Remember();int n=A.Assign(L,R,role);
        RefreshRoles(n+(n==1?" word":" words")+" assigned to "+RoleName(role)+".",L,R);
    }
    void RefreshRoles(string message,int first,int last){
        Change(true);
        for(int i=first;i<=last;i++){
            var w=A.Words[i];chips[i].ToolTip=WordHint(w);PaintChip(i);
        }
        try{Paint();}
        catch(Exception e){PlaybackFault(e);return;}
        if(!dirty)Status(message);
    }
    float Gain{get{return (float)(Slide("Volume").Value*.01);}}
    int EditorMode{get{return Math.Max(0,Pick("Mode").SelectedIndex);}}
    PartPlan NewPlan(){
        return new PartPlan(A,EditorMode,audio!=null&&audio.Shared,audio);
    }
    bool planning,planPending;
    void Plan(){
        revision++;
        if(pipe==null||audio==null)return;
        planPending=true;
        if(!planning)UpdatePlayback();
    }
    // Serialize requests and skip superseded edits. The audio callback keeps
    // rendering the previous immutable plan until a complete replacement exists.
    async void UpdatePlayback(){
        planning=true;
        try{
            while(planPending&&pipe!=null&&audio!=null&&!ended){
                planPending=false;
                var target=pipe;var source=audio;int version=revision;
                var snapshot=A.Copy();int mode=EditorMode;
                try{
                    int before=Environment.TickCount;
                    CrashReports.Note(CrashReports.Step.PlanStarted);
                    int key=playingKey;
                    var stereo=key==0?null:await ShiftedMonitor(key);
                    var next=key!=0?null:await Task.Run(()=>new PartPlan(snapshot,mode,source.Shared,source));
                    bool fresh=!ended&&target==pipe&&source==audio&&version==revision;
                    if(fresh){
                        if(stereo!=null)target.Stereo=stereo;
                        else target.Plan=next;
                    }
                    CrashReports.Note(fresh?CrashReports.Step.PlanReady:CrashReports.Step.PlanSkipped,unchecked(Environment.TickCount-before));
                }catch(Exception error){
                    if(!ended&&target==pipe&&source==audio&&version==revision)PlaybackFault(error);
                }
            }
        }finally{planning=false;}
    }
    internal Func<Result> TakeForSong=()=>null;
    internal Func<bool> HasTakeForSong=()=>false;
    internal Func<double> TakeCue=()=>0;
    internal Func<int,int,Task<bool>> PrepareReview;
    bool reviewing;
    double playbackOffset;
    void PreviewTake(){
        if(!HasTakeForSong()||inTake)return;
        if(reviewing&&speaker!=null){Pause();return;}
        bool resume=reviewing;Pause();reviewing=true;
        Seek(resume?now:TakeCue(),true);
    }
    void Toggle(){if(preparingPreview){Pause();return;}if(followingRecord){ReleasePreview();return;}if(speaker==null){
            double at=now>=project.Duration-.01?0:now;
            Seek(at==0&&!reviewing&&Preferences.Data.SkipLongIntros?A.FirstLineCue:at,true);
        }else Pause();}
    void EndSeek(){if(!scrub)return;scrub=false;Seek(Slide("Timeline").Value,scrubPlay);}
    void Seek(double time,bool play){
        if(book==null)return;
        ReleasePreview();
        var target=Math.Max(0,Math.Min(project.Duration,time));
        if(play){Play(target);return;}
        Pause();now=target;
        try{RestoreStage();Paint();Reveal(A.At(now));}
        catch(Exception ex){PlaybackFault(ex);}
    }
    void Pause(){
        previewTicket++;
        if(preparingPreview){preparingPreview=false;Status("");}
        StopFollowing();manualScroll.Reset();
        var output=speaker;speaker=null;pipe=null;planPending=false;
        if(!dragging)timer.Stop();
        if(output!=null){
            CrashReports.Note(CrashReports.Step.Pause);now=output.Seconds+playbackOffset;output.Dispose();
            if(shown&&!redrawFailed&&book!=null)Paint();
        }
        B("Play").Content="Preview";B("PreviewTake").Content="Play mastered mix";
        if(shown&&!inTake)CrashReports.Mark(Activity.LiveLyrics,now,-1,0,full);
    }
    async void Play(double start,bool repeat=false){
        ClearSelection();
        if(audio==null||(!shown&&!repeat)||!View.IsEnabled)return;Pause();
        int ticket=previewTicket;
        if(BeforePlayback!=null)BeforePlayback();
        try{
            if((shown||!repeat)&&reviewing&&HasTakeForSong()&&PrepareReview!=null){
                int mode=FinalMode;
                var ready=PrepareReview(mode,revision);
                if(!ready.IsCompleted){View.IsEnabled=false;Status("Updating your mix…");}
                bool ok;
                try{ok=await ready;}finally{View.IsEnabled=true;State();}
                if(ended||!shown||!reviewing)return;
                if(!ok||mode!=FinalMode||TakeForSong()==null){
                    Status("Could not prepare this mix. Your recorded vocal is still available in Record.");return;
                }
                Status("Playing your take with "+PartRequest.LiveModes[mode]+".");
            }
            CrashReports.Note(CrashReports.Step.Play);
            if(followingRecord)ReleasePreview();
            now=from=start;
            RestoreStage();
            CrashReports.Mark(Activity.PlayingLyrics,start,A.At(start),A.Words.Length,full);
            playbackOffset=0;
            var take=reviewing?TakeForSong():null;
            if(take!=null){
                playbackOffset=take.MixFrom/(double)Audio.Rate;
                if(start>=playbackOffset+take.Mix.Length/(2.0*Audio.Rate)-.01)start=TakeCue();
                now=from=Math.Max(start,playbackOffset);
                speaker=Device.Playback(take.Mix,2,now-playbackOffset,Gain,visualize:true);
                speaker.Start();timer.Start();B("PreviewTake").Content="Pause mix";Paint();return;
            }
            reviewing=false;B("PreviewTake").Content="Play mastered mix";
            int key=KeyForPreview(CurrentFile);
            float[] stereo=null;
            while(key!=0){
                int version=revision;
                var task=ShiftedMonitor(key);
                if(!task.IsCompleted){
                    preparingPreview=true;B("Play").Content="Cancel";
                    Status("Preparing preview in "+SongKey.Label(key)+"…");
                }
                stereo=await task;
                if(ended||ticket!=previewTicket)return;
                if(preparingPreview){preparingPreview=false;Status("");}
                if(version==revision&&key==KeyForPreview(CurrentFile))break;
                key=KeyForPreview(CurrentFile);stereo=null;
            }
            playingKey=key;
            var gaps=InstrumentalSkips.ForPreview(A,project,audio.Frames/(double)Audio.Rate,start);
            pipe=stereo==null?new PartPipe(audio,NewPlan(),audio.Frames){Preview=gaps}:new PartPipe(stereo,gaps);
            speaker=Device.Playback(stereo??audio.Music,2,start,Gain,null,pipe,visualize:true);speaker.Start();timer.Start();B("Play").Content="Pause";Paint();
        }catch(Exception e){if(ticket==previewTicket&&!ended)PlaybackFault(e);}
    }
    void Paint(Device playback=null){
        if(book==null)return;
        bool old=updating;updating=true;
        try{Slide("Timeline").Value=now;}finally{updating=old;}
        int idx=A.At(now);
        if(shown&&(speaker!=null||tracking))CrashReports.Mark(tracking?Activity.RecordingLyrics:Activity.PlayingLyrics,now,
            now<A.Words[idx].Start||now>=A.Words[idx].End?-1:idx,A.Words.Length,full);
        string clock=Clock(now);if(UI<TextBlock>("Now").Text!=clock)Info("Now",clock);
        int previous=current;
        FillWord(idx,now);
        if(previous!=current){
            if((speaker!=null||tracking||followingRecord)&&current>=0&&!dragging&&AutoFollow)Reveal(current,true);
        }
    }
    // Defer scrolling until WPF has measured the row. A queued request may
    // belong to a different song or a row replaced by a timing/paragraph edit.
    // Hovering over the sheet must not stop tracking while singing.
    readonly System.Diagnostics.Stopwatch manualScroll=new System.Diagnostics.Stopwatch();
    bool AutoFollow{get{return tracking||!manualScroll.IsRunning||manualScroll.ElapsedMilliseconds>=2200;}}
    ScrollViewer following;
    TranslateTransform sheetMotion;
    double followTo;
    void StopFollowing(){
        var view=following;
        if(view==null)return;
        // Commit exactly the distance shown, even if the user grabs the sheet mid-glide.
        double offset=view.VerticalOffset-sheetMotion.Y;
        following=null;
        sheetMotion.BeginAnimation(TranslateTransform.YProperty,null);
        sheetMotion=null;
        view.ScrollToVerticalOffset(offset);
        if(view.IsVisible)view.UpdateLayout();
    }
    void FollowRow(ScrollViewer view,double top,double height){
        double h=view.ViewportHeight;
        if(top>=0&&top<=.61*h&&top+height<=h)return;
        double visible=view.VerticalOffset-(following==view?sheetMotion.Y:0);
        double target=Math.Min(view.ScrollableHeight,Math.Max(0,visible+top-Math.Min(.56*h,Math.Max(0,h-height))));
        if(following==view&&Math.Abs(followTo-target)<1)return;
        StopFollowing();
        double delta=Math.Abs(view.VerticalOffset-target);
        if(delta<1)return;
        // Long seeks should land immediately. For nearby rows move the visual
        // between layout passes, so layout rounding cannot quantize each frame.
        if(top<0||top>=h||delta>.55*h){view.ScrollToVerticalOffset(target);return;}
        var motion=new TranslateTransform();
        ((StackPanel)view.Content).RenderTransform=motion;
        following=view;followTo=target;sheetMotion=motion;
        var glide=new System.Windows.Media.Animation.DoubleAnimation(0,view.VerticalOffset-target,TimeSpan.FromSeconds(.72)){
            AccelerationRatio=.32,DecelerationRatio=.32
        };
        glide.Completed+=delegate{if(sheetMotion==motion)StopFollowing();};
        motion.BeginAnimation(TranslateTransform.YProperty,glide);
    }
    void Reveal(int id,bool automatic=false){
        if(id<0||id>=chips.Count||!shown)return;
        var chip=chips[id];
        Win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
            if(!shown||ended||dragging||id>=chips.Count||chips[id]!=chip||!chip.IsLoaded||!chip.IsVisible)return;
            var scroll=UI<ScrollViewer>("Scroll");
            if(!scroll.IsAncestorOf(chip)||!chip.IsArrangeValid||scroll.ViewportHeight<=0)return;
            try{
                double top=chip.TranslatePoint(new Point(),scroll).Y;
                if(automatic){
                    if(current==id&&(speaker!=null||tracking||followingRecord)&&AutoFollow)
                        FollowRow(scroll,top,chip.ActualHeight);
                    return;
                }
                StopFollowing();
                if(top<0||top+chip.ActualHeight>scroll.ViewportHeight)
                    scroll.ScrollToVerticalOffset(Math.Max(0,scroll.VerticalOffset+top-.29*scroll.ViewportHeight));
            }catch(InvalidOperationException ex){CrashReports.Log("Lyric scroll skipped",ex);}
        }));
    }
    bool redrawFailed;
    void RestoreStage(){
        if(!redrawFailed)return;
        redrawFailed=false;
        FillWord(-1,now);
    }
    void PlaybackFault(Exception ex){
        if(ex is OutOfMemoryException||ex is AccessViolationException)throw ex;
        bool logged=CrashReports.Log("Live playback stopped",ex);
        redrawFailed=true;Pause();Save();
        Status("Playback paused at "+Clock(now)+". Press Play to retry."+(logged?" A local report is in Settings.":""));
    }
    void PlaybackTick(){
        if(ended||speaker==null)return;
        try{Tick();}
        catch(Exception ex){PlaybackFault(ex);}
    }
    void Tick(){
        if(speaker==null)return;
        if(speaker.Ended){
            string error=speaker.Error;Pause();
            if(error!=null){Save();Status("Playback paused. "+error+" Press Play to retry.");return;}
            if(!inTake&&!scrub&&audio!=null&&View.IsEnabled&&
                UI<System.Windows.Controls.Primitives.ToggleButton>("LiveLoop").IsChecked==true){
                Play(!reviewing&&Preferences.Data.SkipLongIntros?A.FirstLineCue:0,true);return;
            }
            now=reviewing?Math.Min(now,project.Duration):project.Duration;
            reviewing=false;B("PreviewTake").Content="Play mastered mix";
        }else now=speaker.Seconds+playbackOffset;
        if(shown)Paint();
    }
    internal bool MatchesRecord(PartRequest current){
        return current!=null&&book!=null&&SongKey.SameFile(current.File,CurrentFile)&&current.Song.SkipHarmonies==project.SkipHarmonies&&
            (current.Revision==revision||current.MatchesScore(A));
    }
    internal PartRequest Request(PartRequest current,bool force){
        if(audio==null||book==null||loading||!Save()||!File.Exists(CurrentFile))return null;
        if(!force&&MatchesRecord(current)&&current.Mode==EditorMode&&current.FinalMode==FinalMode)return null;
        return new PartRequest{Song=project,File=CurrentFile,Mode=EditorMode,FinalMode=FinalMode,Score=A.Copy(),Audio=audio,Revision=revision};
    }
 }
}
