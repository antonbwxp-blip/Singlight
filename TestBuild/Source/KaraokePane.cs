using System;
using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Project=Singlight.Project;
using Player=Singlight.Player;
using Pipeline=Singlight.Studio;
using TrackLink=Singlight.TrackLink;

namespace VoiceRoom {
 internal sealed partial class KaraokePane:IDisposable,Forms.IWin32Window {
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    internal Action CompletedSound;
    internal KeyChoice videoKeys;
    Task<int> keyScan;
    async void ReadMusicalKey(string file,Project project){
        int detected=project==null?-1:MusicalKey.Valid(project.DetectedKey);
        int manual=project==null?-1:MusicalKey.Valid(project.OriginalKey);
        int shift=project==null?0:project.Transpose;
        videoKeys.Reset(detected,manual,shift,detected<0);
        var scan=keyScan=detected>=0?Task.FromResult(detected):Task.Run(()=>MusicalKey.FromFile(file));
        int guess=await scan;
        if(disposed||scan!=keyScan)return;
        videoKeys.Reset(guess,videoKeys.Manual,Choice("VideoKey").SelectedIndex-6);
    }
    readonly Window owner;
    readonly Func<Project,bool,Task> send;
    readonly string[] codes={"en","auto","he","es","fr","de","it","pt","ru","ar","ja","ko","zh","hi","uk","nl","pl","tr"};
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(550)};
    readonly Singlight.LinkHistory history=new Singlight.LinkHistory();
    readonly TextBox address;
    readonly CheckBox auto;
    readonly Button openProject;
    readonly string pref=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Singlight Studio","clipboard.off");
    readonly string note;
    public readonly Grid View;
    public IntPtr Handle{get{return new System.Windows.Interop.WindowInteropHelper(owner).Handle;}}
    public Project Song{get;private set;}
    public bool Busy{get{return task!=null;}}
    public bool CanSend{get{return Btn("Send").IsEnabled&&Btn("Send").Visibility==Visibility.Visible;}}
    CancellationTokenSource task;
    CancellationTokenSource recovery;
    string path,destination,lrc;
    bool stale,playing,exiting,disposed,rendered,dialog,reviewPending;
    uint? sequence;
    Singlight.Converter converter;
    TrackLink active;
    CancellationTokenSource direct;
    // Origin is assigned only on completion of our two in-app download paths.
    // Never trust a filename supplied by Song.singlight or a directory scan.
    internal sealed class ImportedDownload {
        internal readonly string FileName;
        readonly string root;
        readonly long length;
        readonly DateTime created,written;
        ImportedDownload(FileInfo info,string folder){
            FileName=info.FullName;root=folder;length=info.Length;
            created=info.CreationTimeUtc;written=info.LastWriteTimeUtc;
        }
        static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        static bool Regular(FileInfo f,string folder){
            if(!f.Exists||f.Length<=0||!Same(f.Extension,".mp3")||!Same(f.DirectoryName,folder)||
                (f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.ReadOnly))!=0)return false;
            for(var dir=f.Directory;dir!=null;dir=dir.Parent)
                if((dir.Attributes&FileAttributes.ReparsePoint)!=0)return false;
            return new DriveInfo(Path.GetPathRoot(folder)).DriveType==DriveType.Fixed;
        }
        internal static ImportedDownload Capture(string file,string folder){
            try{
                var f=new FileInfo(file);folder=Path.GetFullPath(folder);
                return Regular(f,folder)?new ImportedDownload(f,folder):null;
            }catch(Exception){return null;}
        }
        bool Unchanged(){
            var f=new FileInfo(FileName);
            return Regular(f,root)&&length==f.Length&&created==f.CreationTimeUtc&&written==f.LastWriteTimeUtc;
        }
        internal static string Original(Project p){
            return p.Dual?p.PathFor("Original.singlight.mp3"):p.KeepVocals?p.PathFor("Instrumental.mp3"):null;
        }
        // Run hashing off the UI thread, only after Render published every requested file.
        internal bool VerifiedDuplicate(Project p){
            try{
                if(p==null||p.Pending||Original(p)==null||String.IsNullOrEmpty(p.Hash)||!Unchanged())return false;
                string copy=Original(p);
                if(Same(p.Folder,root)||!Regular(new FileInfo(copy),p.Folder))return false;
                var saved=Project.Open(p.PathFor("Song.singlight"));
                if(saved.Pending||saved.Hash!=p.Hash||!Same(Original(saved),copy)||
                    !Same(saved.PathFor("Karaoke.mp4"),p.PathFor("Karaoke.mp4"))||
                    new FileInfo(saved.PathFor("Karaoke.mp4")).Length<2000)return false;
                if(p.Dual&&(!Same(saved.PathFor("WithVocals.mp4"),p.PathFor("WithVocals.mp4"))||
                    new FileInfo(saved.PathFor("WithVocals.mp4")).Length<2000))return false;
                return Pipeline.Hash(copy)==p.Hash&&Pipeline.Hash(FileName)==p.Hash&&Unchanged();
            }catch(Exception){return false;}
        }
        // Called after the final cancellation check. Keep the verified source
        // and its project copy open while checking their hashes. A download
        // that was edited, moved, or replaced is not a cleanup candidate.
        internal bool DeleteDuplicate(Project p,CancellationToken token){
            if(token.IsCancellationRequested||!VerifiedDuplicate(p))return false;
            try{
                using(var copy=File.Open(Original(p),FileMode.Open,FileAccess.Read,FileShare.Read))
                using(var source=File.Open(FileName,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                using(var sha=System.Security.Cryptography.SHA256.Create()){
                    if(BitConverter.ToString(sha.ComputeHash(copy)).Replace("-","")!=p.Hash||
                       BitConverter.ToString(sha.ComputeHash(source)).Replace("-","")!=p.Hash||!Unchanged())return false;
                    if(token.IsCancellationRequested)return false;
                    File.Delete(FileName);
                }
                return !File.Exists(FileName);
            }catch(Exception){return false;}
        }
    }
    ImportedDownload download;
    void ShowCleanup(){
        var option=Get<CheckBox>("DeleteMP3");
        Show("DeleteMP3",download!=null&&active==null&&Choice("VideoMode").SelectedIndex!=1);
        option.IsEnabled=!Busy&&!syncing;
    }
    string videoSheet;
    Singlight.Downloads outside;
    int ticks;
    T Get<T>(string n) where T:FrameworkElement{return (T)View.FindName(n);}
    Button Btn(string n){return Get<Button>(n);}
    TextBlock Label(string n){return Get<TextBlock>(n);}
    ComboBox Choice(string n){return Get<ComboBox>(n);}
    bool Yes(string n){return Get<CheckBox>(n).IsChecked==true;}
    void Show(string n,bool show){Get<FrameworkElement>(n).Visibility=show?Visibility.Visible:Visibility.Collapsed;}
    void Options(string n,string values){
        var c=Choice(n);c.ItemsSource=values.Split('|');c.SelectedIndex=0;
    }
    void Bind(string n,Action action){
        Btn(n).Click+=delegate{try{action();}catch(Exception ex){Warn(ex.Message);}};
    }
    public KaraokePane(Window window,Func<Project,bool,Task> transfer){
        owner=window;send=transfer;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Maker.xaml"))View=(Grid)XamlReader.Load(stream);
        ((ContentControl)owner.FindName("VideoMaker")).Content=View;
        openProject=(Button)owner.FindName("LoadProject");
        openProject.Click+=delegate{Open(Choose("Singlight projects|*.singlight"));};
        destination=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"Singlight");
        if(Directory.Exists(Preferences.Data.Destination))destination=Preferences.Data.Destination;
        Options("Language","English|Detect language|Hebrew|Spanish|French|German|Italian|Portuguese|Russian|Arabic|Japanese|Korean|Chinese|Hindi|Ukrainian|Dutch|Polish|Turkish");
        var chime=Get<CheckBox>("Chime");
        chime.IsChecked=!Preferences.Data.MuteCompletion;
        chime.Click+=delegate{Preferences.Data.MuteCompletion=!Yes("Chime");Preferences.Save();};
        Options("Quality","Standard|Enhanced (slower)");
        Choice("Quality").SelectedIndex=Preferences.Data.EnhancedRemoval?1:0;
        Choice("Quality").SelectionChanged+=delegate{
            var quality=Choice("Quality").SelectedIndex;
            if(Song!=null||quality<0)return;
            Preferences.Data.EnhancedRemoval=quality==1;
            if(!Preferences.Save())Say("Could not save vocal removal preferences for next time.");
        };
        Options("VideoMode","Both versions|Instrumental only|With vocals only");
        Choice("VideoMode").SelectedIndex=Math.Max(0,Math.Min(2,Preferences.Data.ExportMode));
        Choice("VideoMode").SelectionChanged+=delegate{
            ShowCleanup();
            if(Song==null&&Choice("VideoMode").SelectedIndex>=0){
                Preferences.Data.ExportMode=Choice("VideoMode").SelectedIndex;
                Preferences.Save();
            }
        };
        videoKeys=new KeyChoice(Choice("VideoOriginal"),Choice("VideoKey"));
        Options("Resolution","Full HD 1080p|HD 720p");Options("Theme","Aurora|Amber|Orchid");
        Bind("Choose",()=>Open(Choose("MP3 audio|*.mp3")));
        Bind("Preview",()=>Play(path));
        Bind("Lrc",()=>{lrc=lrc==null?Choose("Timed lyrics|*.lrc"):null;State();});
        Bind("Watch",()=>{
            if(Song!=null&&Song.Pending){
                if(Song.TranscriptPreview&&Yes("Web")&&recovery==null)Recover(Song);
                else Edit(true);
            }else PreviewSong();
        });
        Bind("Change",ChangeFolder);Bind("Edit",()=>Edit(Song!=null&&Song.Pending));
        Bind("Listen",()=>Play(Song.PathFor("Instrumental.mp3")));
        Bind("OpenFolder",()=>Launch(Song.Folder));Bind("Go",Start);
        Btn("Send").Click+=async delegate{if(CanSend){Stop();await send(Song,false);}};
        View.PreviewDragOver+=(o,e)=>{e.Effects=!Busy&&active==null&&e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
        View.Drop+=(o,e)=>{
            if(Busy||active!=null)return;
            var files=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(files!=null&&files.Length==1)Open(files[0]);else Say("Drop one MP3 or Singlight project here.");
        };
        address=Get<TextBox>("Address");auto=Get<CheckBox>("Auto");note=Label("LinkNote").Text;
        address.TextChanged+=delegate{UpdateLink();};
        address.KeyDown+=(o,e)=>{if(e.Key==Key.Enter&&!e.IsRepeat){e.Handled=true;Begin(TrackLink.Parse(address.Text),true);}};
        DataObject.AddPastingHandler(address,(o,e)=>{
            var value=e.DataObject.GetData(DataFormats.UnicodeText) as string;
            var link=TrackLink.Parse(value);
            if(link==null)return;
            e.CancelCommand();Paste(link);
        });
        Bind("Paste",()=>Paste(TrackLink.Parse(Clipboard.GetText())));
        Bind("Fetch",()=>{if(active!=null)Finish(null);else Begin(TrackLink.Parse(address.Text),true);});
        Bind("EnableDirect",Direct);
        Bind("HelpImport",()=>ImportDetails(true));
        Bind("HideImport",()=>ImportDetails(false));
        Bind("Home",()=>converter.Home());
        Bind("Copy",()=>{Clipboard.SetText(active.Source);LinkNote("Link copied. Paste it in the converter if needed.");});
        Bind("Outside",External);
#if !PREVIEW
        auto.IsChecked=!File.Exists(pref);
#endif
        auto.Click+=delegate{
            sequence=null;
            try{
                if(auto.IsChecked==true){if(File.Exists(pref))File.Delete(pref);}
                else{Directory.CreateDirectory(Path.GetDirectoryName(pref));File.WriteAllText(pref,"off");}
            }catch{Say("Clipboard preference changed for this session only.");}
            UpdateLink();Activate();
        };
        owner.ContentRendered+=delegate{rendered=true;Activate();};
        owner.Activated+=delegate{Activate();};
        motion.Tick+=delegate{MoveGlow();};timer.Tick+=delegate{
            if(playing&&Player.Status("mode")!="playing")Stop();
            if(active!=null&&active.Site!="YouTube"&&waiting.Elapsed.TotalSeconds>=12)Show("HelpImport",true);
            if(outside!=null&&++ticks%3==0&&View.IsVisible&&owner.IsActive)CheckExternal();
            Detect();
        };
        WireSync();timer.Start();State();
    }
    void Say(string text){Label("Status").ToolTip=Label("Status").Text=text;}
    public void RecordLater(){
        Say("Video ready. Your recording session is still open. Choose Record with Video when you're ready.");
    }
    void LinkNote(string text){Label("LinkNote").ToolTip=Label("LinkNote").Text=text;}
    void UpdateLink(){
        Show("Placeholder",address.Text.Length==0);
        bool ok=TrackLink.Parse(address.Text)!=null;
        Btn("Fetch").IsEnabled=!syncing&&!Busy&&(active!=null||ok);
        Btn("Fetch").Content=active!=null?"Cancel":"Get MP3";
        if(active==null)LinkNote(address.Text.Length!=0&&!ok?"Use a single Spotify track or YouTube video. Playlists and other links are ignored.":note);
    }
    public void Activate(){
        if(disposed||!rendered||!View.IsVisible||!owner.IsActive)return;
        owner.Dispatcher.BeginInvoke(DispatcherPriority.Background,(Action)(()=>{
            if(disposed||!View.IsVisible||!owner.IsActive)return;
            if(reviewPending){PreviewSong();return;}
            Detect();
        }));
    }
    bool MayDetect{get{return !syncing&&auto.IsChecked==true&&rendered&&!disposed&&!dialog&&owner.IsActive&&owner.WindowState!=WindowState.Minimized&&View.IsVisible&&!Busy&&active==null&&!playing;}}
    void ReadOnce(uint n,Func<string> read,Func<uint> current){
        if(sequence==n)return;
        try{
            var link=TrackLink.Parse(read());
            if(current()!=n)return;
            sequence=n;
            if(link!=null)Begin(link,false);
        }catch(ExternalException){} // Some clipboard owners briefly lock text while writing.
        catch(System.Runtime.InteropServices.InvalidComObjectException){sequence=n;}
        catch(ArgumentException){sequence=n;}
    }
    void Detect(){
#if !PREVIEW
        if(!MayDetect)return;
        ReadOnce(GetClipboardSequenceNumber(),()=>Clipboard.ContainsText()?Clipboard.GetText():null,GetClipboardSequenceNumber);
#endif
    }
    void Paste(TrackLink link){
        if(link==null){LinkNote("Copy a Spotify track or YouTube video link first.");return;}
        address.Text=link.Source;
        if(link.Site=="YouTube"||auto.IsChecked==true)Begin(link,true);
    }
    // Only an explicit import may set up the verified helpers for the first time.
    internal static bool ImportNow(bool manual,bool configured){return manual||configured;}
    readonly Stopwatch waiting=new Stopwatch();
    bool detailsShown;
    void ImportDetails(bool show){
        detailsShown=show;
        Get<Grid>("ImportDetails").Visibility=show?Visibility.Visible:Visibility.Hidden;
        Show("DirectPane",!show);
        if(active!=null)LinkNote(show?Label("BrowserMessage").Text:"Cancel to keep your previous song.");
    }
    void Loading(bool running){
        var bar=Get<ProgressBar>("ImportBar");
        bar.IsIndeterminate=running;
        bar.Visibility=running?Visibility.Visible:Visibility.Collapsed;
    }
    void Begin(TrackLink t,bool manual){
        if(syncing||Busy||active!=null||disposed||!history.Accept(t,manual))return;
        CancelRecovery();Stop();active=t;address.Text=t.Source;
        State();
        waiting.Restart();Show("HelpImport",false);Show("EnableDirect",false);
        ImportDetails(false);Loading(false);
        if(t.Site=="YouTube"){
            foreach(string name in new[]{"Home","Outside","BrowserMessage","BrowserSlot"})Show(name,false);
            Label("Domain").Text="YouTube";
            LinkNote("One video only. The MP3 will load here automatically.");
            Say(@"Downloads\Singlight   |   Only download audio you have permission to use.");
            Label("DirectTitle").Text="Import YouTube audio";
            Label("DirectInfo").Text="The first import downloads yt-dlp and Deno from GitHub and checks both files. Future YouTube links use these local tools. No browser sign-in or converter site.";
            Btn("EnableDirect").Content="Enable YouTube and import";Show("EnableDirect",true);
#if PREVIEW
            if(simulated)return;
#endif
            if(ImportNow(manual,Singlight.YouTube.Configured))Direct();
            return;
        }
        Label("Domain").Text=new Uri(t.Launch).Host;
        Label("BrowserMessage").Text="Opening "+t.Site+"...";
        LinkNote("Opening "+t.Site+" for one MP3. Cancel to return to your settings.");
        Say(@"Verified MP3 downloads will load automatically from Downloads\Singlight.");
#if PREVIEW
        if(fixture!=null){t.Home="https://singlight.test/";Label("Domain").Text="singlight.test";}
#endif
        OpenSite(t);
    }
    void StopDirect(){
        var pending=direct;direct=null;if(pending!=null)pending.Cancel();
    }
    async void Direct(){
        if(disposed||direct!=null||active==null||active.Site!="YouTube")return;
        var link=active;var cts=new CancellationTokenSource();direct=cts;
        cts.CancelAfter(TimeSpan.FromMinutes(15));
        Show("EnableDirect",false);Loading(true);
        Label("DirectTitle").Text="Preparing your MP3";
        Label("DirectInfo").Text="YouTube · Getting audio…";
        try{
            var file=await Task.Run(()=>Singlight.YouTube.Run(link,cts.Token,message=>owner.Dispatcher.BeginInvoke((Action)(()=>{
                if(!disposed&&direct==cts&&message.IndexOf("converting",StringComparison.OrdinalIgnoreCase)>=0)
                    Label("DirectInfo").Text="YouTube · Converting to MP3…";
            }))));
            if(!disposed&&direct==cts){direct=null;Finish(file,true);if(path==file)videoSheet=link.LyricsText;}
        }catch(Exception e){
            if(disposed||direct!=cts)return;
            direct=null;Loading(false);Label("DirectTitle").Text="YouTube import paused";
            Label("DirectInfo").Text=cts.IsCancellationRequested?"The download timed out. Retry or choose a local MP3.":e.Message;
            Show("EnableDirect",true);Btn("EnableDirect").Content="Retry import";
            LinkNote("Retry this video or choose Cancel to go back. Your previous song is unchanged.");
        }finally{cts.Dispose();}
    }
    async void OpenSite(TrackLink t){
        foreach(string name in new[]{"Home","Outside","BrowserMessage","BrowserSlot"})Show(name,true);
        Label("Domain").Text=new Uri(t.Launch).Host;
        Label("BrowserMessage").Text="Opening "+t.Site+"...";
        Label("DirectTitle").Text="Preparing your MP3";
        Label("DirectInfo").Text="Spotify · Getting audio…";
        Loading(true);LinkNote("Cancel to keep your previous song.");
#if PREVIEW
        if(simulated)return;
#endif
        try{
            Action<string> update=message=>{
                if(disposed||active!=t)return;
                Label("BrowserMessage").Text=message;
                if(detailsShown)LinkNote(message);
                if(System.Text.RegularExpressions.Regex.IsMatch(message??"",@"(?i)manual|click|captcha|try again|failed|blocked|could not|requires|timed out"))
                    Show("HelpImport",true);
            };
            var current=converter=new Singlight.Converter(t,Get<ContentControl>("BrowserSlot"),update,
                update,file=>{if(!disposed&&active==t)Finish(file,true);},host=>{if(active==t)Label("Domain").Text=host;});
#if PREVIEW
            converter.LocalFixture=fixture;
#endif
            await current.Open();
        }catch(Exception ex){if(!disposed&&active==t){Finish(null);Say(ex.Message);}}
    }
    void Launch(string file){Process.Start(new ProcessStartInfo(file){UseShellExecute=true});}
    void External(){
        if(outside!=null&&externalFile!=null){ImportExternal();return;}
        converter.Manual();
        outside=new Singlight.Downloads(Singlight.Downloads.Folder());
        Launch(active.Destination);
        LinkNote("Checking Downloads for a new MP3. Use Copy link if the page is blank.");
    }
    string externalFile;
    void CheckExternal(){
        var offered=outside.Ready();
        externalFile=offered.Count==1?offered[0]:null;
        Btn("Outside").Content=externalFile==null?"Use default browser":"Import new MP3";
        if(externalFile!=null)LinkNote("Found "+Path.GetFileName(externalFile)+". Choose Import new MP3 to use it.");
        else if(offered.Count>1)LinkNote("Several MP3s found. Cancel and use Choose MP3 to pick the correct song.");
    }
    async void ImportExternal(){
        var request=converter;string file=externalFile;
        bool valid=await Task.Run(()=>Singlight.BrowserRules.ValidMP3(file));
        if(request!=converter||disposed)return;
        if(valid)Finish(file);else LinkNote("That file failed the MP3 check. Choose another MP3.");
    }
    void Finish(string file,bool createdHere=false){
        waiting.Reset();Loading(false);ImportDetails(false);
        StopDirect();active=null;
        if(converter!=null)converter.Dispose();
        converter=null;active=null;outside=null;externalFile=null;
        Btn("Outside").Content="Use default browser";
        State();
        if(file!=null){
            Open(file);
            if(path==file&&Song==null){
                if(createdHere)download=ImportedDownload.Capture(file,Path.Combine(Singlight.Downloads.Folder(),"Singlight"));
                ShowCleanup();
                Say("MP3 ready. Preview the recording to check the version before making your video.");
            }
        }
        else Say("Import cancelled. Your previous song and settings are unchanged.");
    }
    void Progress(int percent,string text){Get<ProgressBar>("Progress").Value=percent;Say(text);}
    void Warn(string text){Say(text);if(View.IsVisible)MessageBox.Show(owner,text,"Singlight Studio",MessageBoxButton.OK,MessageBoxImage.Information);}
    public void Stop(){if(syncing)EndCue();if(playing)Player.Stop();playing=false;Btn("Preview").Content="Preview";Btn("Listen").Content=Song!=null&&Song.KeepVocals?"Full mix":"Backing MP3";}
    string playingPath;
    void Play(string file){
        if(playing&&playingPath==file){Stop();return;}
        Stop();Player.Play(file);playing=true;playingPath=file;
        Btn(file==path?"Preview":"Listen").Content="Stop";
    }
    static RadialGradientBrush Light(Color color,Point center,double rx,double ry,byte alpha){
        var b=new RadialGradientBrush{Center=center,GradientOrigin=center,RadiusX=rx,RadiusY=ry};
        color.A=alpha;b.GradientStops.Add(new GradientStop(color,0));
        color.A=(byte)(alpha*.58);b.GradientStops.Add(new GradientStop(color,.52));
        color.A=(byte)(alpha*.11);b.GradientStops.Add(new GradientStop(color,.8));
        color.A=0;b.GradientStops.Add(new GradientStop(color,1));return b;
    }
    readonly DispatcherTimer motion=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(33)};
    readonly Stopwatch lightTime=new Stopwatch();
    RadialGradientBrush wash,violet;
    readonly RotateTransform spin=new RotateTransform();
    readonly ScaleTransform pulse=new ScaleTransform();
    void MoveGlow(){
        if(!lightTime.IsRunning||disposed||!View.IsVisible)return;
        double t=lightTime.Elapsed.TotalSeconds*.57;
        wash.Center=wash.GradientOrigin=new Point(.19+.21*Math.Sin(.96*t),.44+.34*Math.Cos(1.23*t));
        violet.Center=violet.GradientOrigin=new Point(.84+.19*Math.Cos(1.08*t),.47+.39*Math.Sin(.93*t));
        var halo=Get<System.Windows.Shapes.Ellipse>("DiscLight");
        double beat=Math.Sin(t*2.55);
        pulse.ScaleX=pulse.ScaleY=1.15+.09*beat;
        halo.Opacity=.76+.24*beat;
        spin.Angle=(t*102)%360;
    }
    void RenderLight(bool active){
        var field=(Grid)owner.FindName("MakerLight");
        var halo=Get<System.Windows.Shapes.Ellipse>("DiscLight");
        var ring=Get<System.Windows.Shapes.Ellipse>("Orbit");
        motion.Stop();lightTime.Reset();
        field.Opacity=active?1:0;
        Show("DiscLight",active);Show("Orbit",active);
        if(!active)return;
        var accent=Singlight.Video.Accent((string)Choice("Theme").SelectedItem);
        var color=Color.FromRgb(accent.R,accent.G,accent.B);
        ((System.Windows.Shapes.Rectangle)owner.FindName("ThemeLight")).Fill=wash=Light(color,new Point(.14,.34),.78,.97,85);
        ((System.Windows.Shapes.Rectangle)field.Children[1]).Fill=violet=Light(Color.FromRgb(135,89,250),new Point(.82,.6),.81,.98,95);
        halo.Fill=Light(color,new Point(.5,.5),.5,.5,166);
        halo.RenderTransformOrigin=new Point(.5,.5);halo.RenderTransform=pulse;
        ring.Stroke=new SolidColorBrush(color);ring.RenderTransform=spin;
        lightTime.Start();MoveGlow();motion.Start();
    }
    void State(){
        bool has=Song!=null,web=active!=null,idle=!web&&!Busy;
        Show("SyncPanel",syncing);Show("Options",!web&&!syncing);Show("Sync",has&&Song.Lines.Count>0);Show("WebPane",web);Show("MakerFooter",!web);
        openProject.IsEnabled=address.IsEnabled=Btn("Paste").IsEnabled=idle&&!syncing;
        Get<Viewbox>("Options").IsEnabled=!Busy;
        Btn("Change").IsEnabled=idle&&!has;
        Btn("Preview").IsEnabled=path!=null;
        Btn("Choose").Content=has?"Change song":"Choose MP3";
        bool guided=has&&Song.Pending&&Song.TimingPreview!=null;
        bool transcript=guided&&Song.TranscriptPreview;
        Btn("Go").Content=Busy?"Cancel conversion":syncing?"Apply & render":transcript?"Preview draft":guided?"Preview timing":recovery!=null?"Cancel lookup":has&&Song.Pending?(Yes("Web")?"Retry lyrics":"Edit lyrics"):has?"Render Video":"Make karaoke video";
        Btn("Go").IsEnabled=!web&&path!=null;
        Choice("VideoMode").IsEnabled=!has;
        if(has)Choice("VideoMode").SelectedIndex=Song.Dual?0:Song.KeepVocals?2:1;
        Choice("Quality").IsEnabled=!has;Choice("Language").IsEnabled=!has&&lrc==null;
        Get<CheckBox>("Web").IsEnabled=lrc==null;
        foreach(var item in new[]{"Web","Duet","Lrc"})Show(item,!has);
        Show("Review",!has||Song.Pending&&!guided);
        Show("Summary",has);ShowCleanup();
        foreach(var item in new[]{"Edit","Watch","Listen","OpenFolder"}){Show(item,has&&!web&&!syncing);Btn(item).IsEnabled=idle;}
        bool held=has&&Song.Pending,canReview=held&&Song.Draft.Exists(Singlight.Editor.Reviewable);
        Btn("Watch").Content=transcript&&Yes("Web")&&recovery==null?"Check online":canReview?"Review draft":"Preview song";
        Btn("Watch").IsEnabled=idle&&has&&(!held||canReview);
        bool movie=has&&!Song.Pending&&File.Exists(Song.PathFor("Karaoke.mp4"))&&(!Song.Dual||File.Exists(Song.PathFor("WithVocals.mp4")))&&!stale;
        Btn("Go").Background=(Brush)new BrushConverter().ConvertFromString(movie?"#292B39":"#80DEB6");
        Btn("Go").Foreground=(Brush)new BrushConverter().ConvertFromString(movie?"#F4F4FA":"#122D26");
        Show("Send",movie&&!web&&!syncing);Btn("Send").IsEnabled=idle&&movie&&Song.Duration<=1197;
        Label("Destination").ToolTip=Label("Destination").Text=web?Path.Combine(Singlight.Downloads.Folder(),"Singlight"):has?Song.Folder:destination;
        Label("LyricTitle").Foreground=(Brush)new BrushConverter().ConvertFromString(held&&!Busy?"#FFCD77":"#F4F4FA");
        Label("LyricTitle").Text=held?(Busy||recovery!=null?"Checking lyrics...":transcript?(Song.PartialTranscript?"Partial draft available.":"Check the detected words."):guided?"Lyrics found. Check the timing.":"No video created. Lyrics unconfirmed."):has?Song.Lines.Count+" timed lines":lrc==null?"Automatic lyrics":Path.GetFileName(lrc);
        Btn("Lrc").Content=lrc==null?"Use LRC":"Clear LRC";
        if(has){
            Choice("Quality").SelectedIndex=Song.VocalMode==1?1:0;
            if(!playing)Btn("Listen").Content=Song.KeepVocals?"Full mix":"Backing MP3";
            Label("SongTitle").Text=Song.Title;Label("Details").Text=Song.Artist+"   ·   "+Pipeline.Clock(Song.Duration);
            Label("Source").Text=Song.KeepVocals?"With vocals":path==Song.Original?"Original":"Instrumental";
            Label("Summary").Text=recovery!=null?(transcript?"Checking online. Preview or edit the detected words now to stop the lookup.":"Comparing online lyrics with your saved vocal timing."):guided?Song.Report:held?
                (Busy?"Checking the lyrics against your saved timing.":(Song.Report??"Lyrics could not be verified.")+"\n"+
                    (canReview?"Review draft to correct the detected words, or import an LRC in Edit lyrics.":"Choose Edit lyrics to import a timed LRC or add the words manually.")):
                Song.Report??"Edit lyrics to check timing and choose the singer for each line.";
        }
        Label("SongTitle").ToolTip=Label("SongTitle").Text;UpdateLink();
    }

    void Cover(string file){
        var cover=Get<System.Windows.Shapes.Ellipse>("Cover");cover.Fill=null;
        if(!File.Exists(file))return;
        try{
            using(var f=File.OpenRead(file)){
                var art=new BitmapImage();art.BeginInit();art.CacheOption=BitmapCacheOption.OnLoad;
                art.StreamSource=f;art.DecodePixelWidth=300;art.EndInit();art.Freeze();
                cover.Fill=new ImageBrush(art){Stretch=Stretch.UniformToFill};
            }
        }catch{}
    }
    string Choose(string filter){
        var d=new Microsoft.Win32.OpenFileDialog{Filter=filter,CheckFileExists=true};
        return d.ShowDialog(owner)==true?d.FileName:null;
    }
    void ChangeFolder(){
        using(var d=new Forms.FolderBrowserDialog{Description="Choose a folder for new karaoke projects",SelectedPath=Directory.Exists(destination)?destination:Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)})
            if(d.ShowDialog(this)==Forms.DialogResult.OK){destination=d.SelectedPath;Preferences.Data.Destination=destination;Preferences.Save();State();}
    }
    public void Open(string file){
        if(file==null||Busy||syncing||active!=null)return;
        try{
            string full=Path.GetFullPath(file);var info=new FileInfo(full);
            bool project=info.Extension.Equals(".singlight",StringComparison.OrdinalIgnoreCase);
            if(!info.Exists||(!project&&!info.Extension.Equals(".mp3",StringComparison.OrdinalIgnoreCase)))throw new IOException("Choose an MP3 file or Song.singlight.");
            var song=project?Project.Open(full):null;
            Singlight.Lyrics.ReviewLegacy(song);
            CancelRecovery();Stop();videoSheet=null;download=null;Song=song;lrc=null;reviewPending=false;stale=false;
            sequence=GetClipboardSequenceNumber();
            if(project){
                path=Song.PathFor("Instrumental.mp3");
                if(Song.KeepVocals)Song.Original=path;else if(Song.Dual&&File.Exists(Song.Original))path=Song.Original;
                stale=(Song.Dual&&!File.Exists(Song.PathFor("WithVocals.mp4")))||info.LastWriteTimeUtc>File.GetLastWriteTimeUtc(Song.PathFor("Karaoke.mp4"));
                Choice("VideoKey").SelectedIndex=6+SongKey.Clamp(Song.Transpose);
                Choice("Resolution").SelectedIndex=Song.Height==720?1:0;
                Choice("Theme").SelectedIndex=Song.Theme=="Amber"?1:Song.Theme=="Orchid"?2:0;
                Singlight.Identify.Remember(Song);Cover(Song.PathFor("Cover.png"));
                Progress(0,Song.Pending?"Retry lyrics or use Edit lyrics to import an LRC.":"Project open. You can edit lyrics and render the video again.");
            }else{
                Choice("VideoMode").SelectedIndex=Math.Max(0,Math.Min(2,Preferences.Data.ExportMode));
                Choice("VideoKey").SelectedIndex=6;
                Choice("Quality").SelectedIndex=Preferences.Data.EnhancedRemoval?1:0;
                path=full;Cover(null);
                Label("SongTitle").Text=Path.GetFileNameWithoutExtension(path);
                Label("Details").Text="MP3   ·   "+(info.Length/1048576.0).ToString("0.0")+" MB";
                Label("Source").Text="MP3";
                Progress(0,"Preview the recording before making your video.");
            }
            ReadMusicalKey(path,song);
            if(song!=null&&song.Pending){
                bool available=Singlight.Lyrics.OfferTranscript(song);
                if(available)Progress(0,"Draft ready. Preview the words or open Edit lyrics.");
                else if(!Yes("Web"))Progress(0,"Online lookup is off. Edit the lyrics or import an LRC.");
                if(Yes("Web")&&!String.IsNullOrWhiteSpace(song.Title)&&(available||song.Duration>=15)&&
                   !song.Draft.Exists(l=>l!=null&&(l.Check=="Edited"||l.Check=="Restored")))Recover(song);
            }
            State();
        }catch(Exception ex){Warn(ex.Message);}
    }
    // Opening a saved draft is read-only. An explicit render or editor save
    // is the first point at which the project can change on disk.
    void CancelRecovery(){
        var old=recovery;recovery=null;
        if(old!=null)old.Cancel();
    }
    async void Recover(Project original){
        if(disposed||Busy||original!=Song||!original.Pending||recovery!=null||!Yes("Web"))return;
        var source=recovery=new CancellationTokenSource();
        var token=source.Token;
        var draft=original.Draft;
        Func<bool> current=()=>!disposed&&recovery==source&&!token.IsCancellationRequested&&
            original==Song&&original.Pending&&original.Draft==draft;
        try{
            Progress(0,"Checking saved vocals against online lyrics...");State();
            var work=new Project{Artist=original.Artist,Title=original.Title,Hash=original.Hash,
                Duration=original.Duration,PitchGuide=original.PitchGuide,Draft=draft};
            // Resolve clones the vocal lines for every comparison. Its result
            // belongs only to this open operation and cannot replace later edits.
            await Task.Run(()=>Singlight.Lyrics.Resolve(work,token,null,message=>
                owner.Dispatcher.BeginInvoke((Action)(()=>{if(current())Say(message);}))));
            if(!current())return;
            if(!work.Pending){
                Pipeline.Check(work);
                original.Lines=work.Lines;original.LyricSource=work.LyricSource;original.Draft=null;
                original.TimingPreview=null;original.TranscriptPreview=original.PartialTranscript=false;
                original.Report=work.Report;stale=true;
                Progress(0,"Lyrics recovered. Preview the song or render when ready.");
            }else{
                if(work.TimingPreview!=null){
                    original.TimingPreview=work.TimingPreview;original.TranscriptPreview=work.TranscriptPreview;
                    original.PartialTranscript=work.PartialTranscript;
                }
                original.Report=work.Report;
                Progress(0,original.TranscriptPreview?"Preview the draft or edit the detected words.":
                    original.TimingPreview!=null?"Preview the suggested timing before rendering.":"Draft retained. Edit lyrics or import an LRC.");
            }
        }catch(OperationCanceledException){}
        catch(Exception){if(current())Progress(0,"Lookup unavailable. Your saved draft is unchanged.");}
        finally{
            if(recovery==source){recovery=null;if(!disposed)State();}
            source.Dispose();
        }
    }
    void PreviewSong(){
        CancelRecovery();reviewPending=false;Stop();bool render=false;
        var ctx=SynchronizationContext.Current;dialog=true;
        bool guided=Song.Pending&&Song.TimingPreview!=null;
        try{
            using(var d=new Singlight.SongPreview(Song,guided?Song.TimingPreview:Song.Lines,true)){
                if(guided)d.Text=Song.TranscriptPreview?"Detected lyrics   /   Check the words before rendering":"Estimated studio timing   /   Check this version before rendering";
                render=d.ShowDialog(this)==Forms.DialogResult.OK;
            }
            if(!render&&guided)Progress(0,"Draft retained. Preview again or use Edit lyrics to correct the words.");
        }
        catch(Exception ex){Warn(ex.Message);}
        finally{dialog=false;SynchronizationContext.SetSynchronizationContext(ctx);}
        State();
        if(render)StartRendering(guided);
    }
    void Edit(bool draft){
        if(recovery!=null){CancelRecovery();Progress(0,"Lookup stopped. Your saved draft is unchanged.");State();}
        reviewPending=false;Stop();
        var ctx=SynchronizationContext.Current;
        dialog=true;
        try{
            using(var d=new Singlight.Editor(Song,draft)){
                if(d.ShowDialog(this)==Forms.DialogResult.OK){
                    stale=true;Progress(0,"Lyrics saved. Choose Render video to apply your changes.");State();
                }
            }
        }catch(Exception ex){Warn(ex.Message);}
        finally{dialog=false;SynchronizationContext.SetSynchronizationContext(ctx);}
    }
    public void Cancel(bool close){
        if(task==null)return;
        exiting|=close;task.Cancel();Btn("Go").IsEnabled=false;Say("Cancelling conversion...");
    }
    void Start(){StartRendering(false);}
    async void StartRendering(bool acceptPreview){
        if(Busy){Cancel(false);return;}
        if(path==null||active!=null)return;
        if(!acceptPreview&&Song!=null&&Song.Pending&&Song.TimingPreview!=null){PreviewSong();return;}
        if(recovery!=null){CancelRecovery();Progress(0,"Lookup stopped. Your draft is unchanged.");State();return;}
        if(!acceptPreview&&Song!=null&&Song.Pending&&!Yes("Web")){Edit(true);return;}
        try{
            if(!Singlight.Setup.Ready())return;
            if(Song!=null){
                string movie=Song.PathFor("Karaoke.mp4");
                if((File.Exists(movie)||(Song.Dual&&File.Exists(Song.PathFor("WithVocals.mp4"))))&&MessageBox.Show(owner,Song.Dual?"Replace the existing videos for this project?":"Replace "+Path.GetFileName(movie)+" with the new video?","Singlight",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
                if(syncing)ApplySync();
                if(acceptPreview){Singlight.Lyrics.AcceptTimingPreview(Song);stale=true;}
            }
        }catch(Exception ex){Warn(ex.Message);return;}
        Stop();
        bool analyze=Song==null,retry=!analyze&&Song.Pending,review=(analyze||retry)&&Yes("Review"),hq=Choice("Quality").SelectedIndex==1;
        string lang=codes[Choice("Language").SelectedIndex],theme=(string)Choice("Theme").SelectedItem;
        int height=Choice("Resolution").SelectedIndex==0?1080:720;
        task=new CancellationTokenSource();var token=task.Token;
        State();RenderLight(true);Progress(0,"Starting local processing...");
        string phase="Reading the MP3";
        var job=new Pipeline{Cancel=token,Song=Song,Report=(n,m)=>owner.Dispatcher.BeginInvoke((Action)(()=>{
            if(task!=null&&task.Token==token&&!token.IsCancellationRequested){phase=m;Progress(n,m);}
        }))};
        int exportMode=Choice("VideoMode").SelectedIndex,key=Choice("VideoKey").SelectedIndex-6;
        job.InstrumentalOnly=exportMode==1;
        job.VideoSheet=videoSheet;job.KeepVocals=exportMode==2;job.WebCheck=Yes("Web");job.Duets=Yes("Duet");
        var cleanup=Yes("DeleteMP3")&&exportMode!=1?download:null;
        bool success=false,offerPreview=false;
        try{
            job.OriginalKey=videoKeys.Manual;
            job.DetectedKey=keyScan==null?-1:await keyScan;
            token.ThrowIfCancellationRequested();
            if(job.Song!=null){job.Song.DetectedKey=job.DetectedKey;job.Song.OriginalKey=job.OriginalKey;}
            await Task.Run(()=>{
                if(analyze)job.Separate(path,destination,hq,lang,lrc,theme,height);
                else if(retry){
                    job.Report(60,"Checking online lyrics again...");
                    Singlight.Lyrics.Resolve(job.Song,token,videoSheet,message=>job.Report(60,message));
                    job.Song.Save();
                }
                if(job.Song.Pending)return;
                job.Song.Transpose=SongKey.Clamp(key);
                job.Song.Theme=theme;job.Song.Height=height;
                if(job.Song.Lines.Count==0)review=false;
                if(!review){
                    job.Render(job.Song,analyze?80:1);
                }
            });
            token.ThrowIfCancellationRequested();
            if(job.Song.Pending){
                stale=true;
                offerPreview=job.Song.TimingPreview!=null;
                if(offerPreview)Progress(0,job.Song.TranscriptPreview?"Check the detected words before rendering. Choose Back to edit.":"Preview the studio timing and choose Render if the words line up.");
                else Progress(0,(retry?"Retry finished. ":"")+"No video created. "+(job.Song.Draft.Exists(Singlight.Editor.Reviewable)?
                    "Choose Review draft to check the words.":"Choose Edit lyrics to import an LRC."));
            }else{
                success=true;stale=review;
                string cleanupNote="";
                if(!review){
                    download=null;
                    if(cleanup!=null){
                        if(await Task.Run(()=>cleanup.DeleteDuplicate(job.Song,token))){
                            string copy=ImportedDownload.Original(job.Song);
                            if(path==cleanup.FileName)path=copy;
                            if(job.Song.Original==cleanup.FileName)job.Song.Original=copy;
                            cleanupNote=" Duplicate download permanently deleted.";
                        }else cleanupNote=" MP3 download kept.";
                    }
                }
                Progress(100,(job.Song.SavedNote!=""?job.Song.SavedNote:review?"Preview ready.":job.Song.Duration>1197?"Video ready. This song exceeds the recording length limit.":job.Song.Dual?"Both videos ready.":"Video ready.")+cleanupNote);
            }
        }catch(OperationCanceledException){Progress(0,"Conversion cancelled. Your original MP3 is unchanged.");}
        catch(Exception ex){
            string folder=job.Song==null?destination:job.Song.Folder;
            Progress(0,"Conversion paused.");
            Warn(phase+"\n\n"+ex.Message+"\n\nProject folder\n"+folder);
        }
        finally{
            if(job.Song!=null&&job.Song.Lines!=null&&File.Exists(job.Song.PathFor("Instrumental.mp3"))){
                if(analyze&&job.Song.LyricSource==null&&!job.Song.Pending)
                    Singlight.Lyrics.Hold(job.Song,"Lyric matching was interrupted. Choose Retry lyrics.");
                Song=job.Song;if(Song.Dual&&File.Exists(Song.Original))path=Song.Original;Singlight.Identify.Remember(Song);Cover(Song.PathFor("Cover.png"));
                if(!File.Exists(Song.PathFor("Song.singlight")))Say("Your work is still in memory. Close the file using the project folder and choose Render video to retry.");
            }
            task.Dispose();task=null;RenderLight(false);State();
            if(success&&Song!=null&&Song.Lines.Count==0)Say("Videos saved without lyrics. Use Edit lyrics to import an LRC and render again.");
        }
        if(exiting){exiting=false;owner.Close();return;}
        if(disposed||(!success&&!offerPreview))return;
        if(review||offerPreview){if(View.IsVisible&&owner.IsActive)PreviewSong();else reviewPending=true;return;}
        // Only a completed render reaches this point. State() has checked the
        // actual output paths (including numbered copies) and recorder limit.
        if(Yes("Chime")&&CompletedSound!=null)CompletedSound();
        if(CanSend&&Song==job.Song)await send(Song,true);
    }
    public void Dispose(){
        disposed=true;CancelRecovery();motion.Stop();lightTime.Stop();timer.Stop();StopDirect();Stop();
        if(converter!=null)converter.Dispose();
    }
#if PREVIEW
    bool simulated;
    string fixture;
    internal async Task TestConversion(string mp3){
        destination=Environment.CurrentDirectory;
        Choice("Resolution").SelectedIndex=1;
        Get<CheckBox>("Web").IsChecked=false;
        Open(mp3);
        lrc=Path.GetFullPath("test.lrc");
        File.WriteAllText(lrc,"[00:00.65]A little light in the room\n[00:03.20]A little rhythm in my shoes\n[00:06.00]Sing along tonight\n[00:09.50]Take it from the top");
        Start();
        if(!Busy)throw new Exception("Conversion did not start");
        await Task.Delay(230);double angle=spin.Angle;var spot=wash.Center;
        CheckUI.Shot(owner,"glow-start.png");
        await Task.Delay(1150);
        if(angle==spin.Angle||spot==wash.Center||!motion.IsEnabled)throw new Exception("Static maker glow");
        if(!Get<FrameworkElement>("DiscLight").IsVisible)throw new Exception("Missing glow");
        CheckUI.Shot(owner,"glow.png");
        for(int i=0;i<2400&&Busy;i++)await Task.Delay(100);
        if(motion.IsEnabled||Get<FrameworkElement>("Orbit").Visibility!=Visibility.Collapsed||((Grid)owner.FindName("MakerLight")).Opacity!=0||Get<FrameworkElement>("DiscLight").Visibility!=Visibility.Collapsed)throw new Exception("Glow after completion");
        if(Busy||!CanSend||Song==null||Song.Lines.Count==0||!File.Exists(Song.PathFor("Karaoke.mp4")))
            throw new Exception("Failed conversion in maker. "+Label("Status").Text);
        Console.WriteLine("Maker converted an MP3 to a video with {0} timed lines",Song.Lines.Count);
    }
    internal async Task TestBrowser(){
        fixture=Path.Combine(Environment.CurrentDirectory,"BrowserCheck-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        File.Copy("check.mp3",Path.Combine(fixture,"sample.mp3"));
        File.WriteAllText(Path.Combine(fixture,"index.html"),"<html><body><a download='demo.mp3' href='sample.mp3'>MP3</a><script>document.querySelector('a').click()</script></body></html>");
        Begin(TrackLink.Parse("spotify:track:4uLU6hMCjMI75M1A2tKUQE"),true);
        for(int i=0;i<150&&active!=null;i++)await Task.Delay(100);
        if(active!=null){
            Console.WriteLine("Embedded browser status: "+Label("LinkNote").Text);
            CheckUI.Shot(owner,"browser.png");Finish(null);
            throw new Exception("Local browser download did not complete.");
        }
        if(Pipeline.Hash(path)!=Pipeline.Hash(Path.GetFullPath("check.mp3")))throw new Exception("Browser file mismatch");
        Console.WriteLine("Local WebView2 download passed");
    }
    internal void TestLinks(){
        if(auto.IsChecked!=true)throw new Exception("Auto option should default to on");
        if(TrackLink.Parse("https://youtu.be/abcdefghijk?si=tracking")==null)throw new Exception("YouTube shortcut missing");
        var spotify=TrackLink.Parse("spotify:track:4uLU6hMCjMI75M1A2tKUQC");
        if(spotify.Launch!=spotify.Home||!Singlight.BrowserRules.Site(spotify.Launch,spotify))throw new Exception("Invalid converter");
        if(!history.Accept(spotify,false)||history.Accept(TrackLink.Parse(spotify.Source),false)||!history.Accept(spotify,true))throw new Exception("Duplicate handling");
        auto.IsChecked=false;Paste(spotify);
        if(active!=null||!Btn("Fetch").IsEnabled||address.Text!=spotify.Source)throw new Exception("Manual paste");
        address.Text="https://example.com/hello";
        if(Btn("Fetch").IsEnabled||MayDetect)throw new Exception("Invalid clipboard");
        auto.IsChecked=true;address.Text="";
        simulated=true;
        ReadOnce(10,()=>"ordinary text",()=>10);
        ReadOnce(10,()=>{throw new Exception("Read unchanged clipboard twice");},()=>10);
        ReadOnce(11,()=>"spotify:track:4uLU6hMCjMI75M1A2tKUQE",()=>12);
        if(active!=null)throw new Exception("Unstable clipboard accepted");
        ReadOnce(12,()=>"https://youtu.be/ghijklmnopq",()=>12);
        if(active==null||active.Site!="YouTube"||!Get<StackPanel>("DirectPane").IsVisible||Get<ContentControl>("BrowserSlot").IsVisible)throw new Exception("Direct import routing");
        Finish(null);
        address.Text="";ReadOnce(121,()=>"https://music.youtube.com/watch?v=ghijklmnopq",()=>121);
        if(active!=null)throw new Exception("Duplicate YouTube link");
        ReadOnce(13,()=>"spotify:track:4uLU6hMCjMI75M1A2tKUQE",()=>13);
        if(active==null||Label("Domain").Text!="spotisaver.net"||!Get<Grid>("WebPane").IsVisible||address.Text!=active.Source||Btn("Paste").IsEnabled)throw new Exception("Spotify import failed");
        if(Get<ContentControl>("BrowserSlot").IsVisible||!Get<ProgressBar>("ImportBar").IsIndeterminate||!Get<StackPanel>("DirectPane").IsVisible)throw new Exception("Import UI");
        ImportDetails(true);if(!Get<ContentControl>("BrowserSlot").IsVisible)throw new Exception("Import fallback");
        ImportDetails(false);Finish(null);
        if(Get<ProgressBar>("ImportBar").IsIndeterminate)throw new Exception("Cancelled import animation");
        ReadOnce(14,()=>"https://open.spotify.com/track/4uLU6hMCjMI75M1A2tKUQE?si=abc",()=>14);
        if(active!=null)throw new Exception("Duplicate launched");
        ReadOnce(15,()=>"spotify:track:4uLU6hMCjMI75M1A2tKUQD",()=>15);
        if(active==null||active.Site!="SpotiSaver")throw new Exception("Spotify launch");
        string downloaded=Path.GetFullPath("check.mp3");
        if(!Singlight.BrowserRules.ValidMP3(downloaded))throw new Exception("Test audio missing");
        Finish(downloaded);
        if(path!=downloaded||!Btn("Go").IsEnabled||!Get<Viewbox>("Options").IsVisible)throw new Exception("Auto-load after download");
        address.Text="";simulated=false;
        Console.WriteLine("YouTube direct routing, Spotify clipboard, manual paste, MP3 loading and duplicate suppression passed.");
    }
#endif
 }
}
