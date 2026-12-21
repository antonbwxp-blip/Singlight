using System;
using System.IO;
using Microsoft.Win32.SafeHandles;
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
    internal Action<string> LiveOpen;
    internal bool OnlineParts{get{return onlineLyrics&&detectDuets;}}
    Task<int> keyScan;
    static readonly int[] videoMasks={0,1,2,4,7,3,5,6};
    int VideoMask{get{int i=Choice("VideoVersions").SelectedIndex;return i<0?0:videoMasks[i];}}
    bool CreatingLive{get{return Yes("CreateLive");}}
    bool OutputChange{get{return Song!=null&&(VideoMask!=Song.Versions||CreatingLive!=Song.LiveAudio);}}
    bool configuring;
    void ShowVersions(Project p){
        configuring=true;
        try{
            Choice("VideoVersions").SelectedIndex=p==null?0:Math.Max(0,Array.IndexOf(videoMasks,p.Versions));
            Get<CheckBox>("CreateLive").IsChecked=p==null||p.LiveAudio;
        }finally{configuring=false;}
    }
    void OutputChanged(){
        if(configuring)return;
        State();
        if(VideoMask==0&&!CreatingLive)Say("Choose a video or check Create live lyrics.");
        else if(OutputChange)Say("New outputs will be saved in a separate project. Your existing files will stay unchanged.");
        else if(VideoMask==0)Say(Song==null?"Live lyrics with three audio tracks. No videos will be rendered.":"Open this song in Live lyrics.");
        else Say(CreatingLive?"Create live lyrics and the selected videos.":"Export the selected videos without a live arrangement.");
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
    // Only a specific file selected or downloaded in this app can be removed.
    // The saved project is never an authority for paths outside its own folder.
    internal sealed class ImportedDownload {
        internal readonly string FileName;
        readonly string root,identity;
        readonly long length,created,written;
        internal bool Locked {get;private set;}
        ImportedDownload(FileInfo info,string folder,string id){
            FileName=info.FullName;root=folder;length=info.Length;identity=id;
            created=info.CreationTimeUtc.Ticks;written=info.LastWriteTimeUtc.Ticks;
        }
        static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        static bool Regular(FileInfo f,string folder){
            if(!f.Exists||f.Length<=0||!Same(f.Extension,".mp3")||!Same(f.DirectoryName,folder)||
                f.Name.IndexOf(':')>=0||(f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.ReadOnly))!=0)return false;
            for(var dir=f.Directory;dir!=null;dir=dir.Parent)
                if((dir.Attributes&FileAttributes.ReparsePoint)!=0)return false;
            return new DriveInfo(Path.GetPathRoot(folder)).DriveType==DriveType.Fixed;
        }
        static bool ProjectMedia(FileInfo f){
            if(f.Name.EndsWith(".singlight.mp3",StringComparison.OrdinalIgnoreCase)||
                File.Exists(Path.Combine(f.DirectoryName,"Wave.dat")))return true;
            foreach(var file in Directory.EnumerateFiles(f.DirectoryName,"*.singlight"))return true;
            return false;
        }
        // Compare Windows file IDs as well as dates and hashes. Request DELETE
        // only on the final handle so a path swap cannot remove a replacement.
        [StructLayout(LayoutKind.Sequential)]
        struct FileInfoNative {
            public uint Attributes,CreatedLow,CreatedHigh,ReadLow,ReadHigh,WriteLow,WriteHigh,
                        Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string name,uint access,FileShare share,IntPtr sec,uint mode,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle h,out FileInfoNative info);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle h,int kind,ref byte value,uint size);
        static SafeFileHandle OpenSource(string path,bool deleting){
            const uint openExisting=3,openReparsePoint=0x00200000,readAndDelete=0x80010000;
            var h=CreateFile(path,deleting?readAndDelete:0u,deleting?FileShare.Read:FileShare.ReadWrite|FileShare.Delete,
                IntPtr.Zero,openExisting,openReparsePoint,IntPtr.Zero);
            if(h.IsInvalid){
                int error=Marshal.GetLastWin32Error();h.Dispose();throw new System.ComponentModel.Win32Exception(error);
            }
            return h;
        }
        static string Identity(SafeFileHandle h){
            FileInfoNative i;
            if(!GetFileInformationByHandle(h,out i))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            if(i.Links!=1||(i.Attributes&(uint)(FileAttributes.Directory|FileAttributes.ReadOnly|FileAttributes.ReparsePoint))!=0)return null;
            return i.Volume.ToString("X8")+i.IndexHigh.ToString("X8")+i.IndexLow.ToString("X8");
        }
        internal static ImportedDownload Capture(string file,string folder){
            try{
                var f=new FileInfo(file);folder=Path.GetFullPath(folder);
                if(!Regular(f,folder)||ProjectMedia(f))return null;
                using(var h=OpenSource(f.FullName,false)){
                    string id=Identity(h);return id==null?null:new ImportedDownload(f,folder,id);
                }
            }catch(Exception){return null;}
        }
        internal static ImportedDownload ForSelection(string file){
            return Find(file,null);
        }
        bool Unchanged(){
            var f=new FileInfo(FileName);
            return Regular(f,root)&&length==f.Length&&created==f.CreationTimeUtc.Ticks&&written==f.LastWriteTimeUtc.Ticks&&!ProjectMedia(f);
        }
        internal static string Original(Project p){
            return p.Dual||p.StoredOriginal?p.PathFor("Original.singlight.mp3"):p.KeepVocals?p.PathFor("Instrumental.mp3"):null;
        }
        // Only successful in-app imports can create a local download record.
        // A manual open may resume that exact file but cannot register a new one.
        internal static string DownloadFolder{
            get{
#if PREVIEW || VERIFYAUDIO
                return Path.Combine(Environment.CurrentDirectory,"Handoff");
#else
                return Singlight.Downloads.Imports();
#endif
            }
        }
        internal static void Remember(Project p,ImportedDownload input){
            if(input==null){if(p!=null)PendingInput.ForgetFolder(p.Folder);return;}
            if(!Same(input.root,DownloadFolder))return;
            if(p!=null&&(Original(p)==null||String.IsNullOrEmpty(p.Hash)))return;
            var list=new System.Collections.Generic.List<PendingInput>();
            list.Add(new PendingInput{Folder=p==null?null:p.Folder,Hash=p==null?null:p.Hash,Source=input.FileName,
                Id=input.identity,Bytes=input.length,Written=input.written,Created=input.created});
            foreach(var item in PendingInput.Read()){
                if(item==null||Same(input.FileName,item.Source)||(p!=null&&Same(item.Folder,p.Folder)))continue;
                list.Add(item);
            }
            PendingInput.Save(list);
        }
        internal static ImportedDownload Find(string source,Project project){
            try{
                string root=DownloadFolder;
                if(source!=null&&!Same(Path.GetDirectoryName(source),root))return null;
                foreach(var item in PendingInput.Read()){
                    if(item==null||String.IsNullOrEmpty(item.Source))continue;
                    if(project!=null){
                        if(!Same(project.Folder,item.Folder)||project.Hash!=item.Hash)continue;
                    }else if(!Same(source,item.Source))continue;
                    var t=Capture(item.Source,root);
                    if(t!=null&&t.identity==item.Id&&t.length==item.Bytes&&t.created==item.Created&&t.written==item.Written)return t;
                }
            }catch(Exception){}
            return null;
        }
        internal static ImportedDownload Restore(Project p){
            return p==null||Original(p)==null||String.IsNullOrEmpty(p.Hash)?null:Find(null,p);
        }
        bool OutputsReady(Project p){
            if(p==null||p.Pending||Original(p)==null||String.IsNullOrEmpty(p.Hash)||!Unchanged())return false;
            string copy=Original(p);
            if(Same(p.Folder,root)||!Regular(new FileInfo(copy),p.Folder))return false;
            var saved=Project.Open(p.PathFor("Song.singlight"));
            if(saved.Pending||saved.Hash!=p.Hash||saved.Versions!=p.Versions||
                !Same(Original(saved),copy)||!Same(saved.PathFor("Karaoke.mp4"),p.PathFor("Karaoke.mp4"))||
                new FileInfo(saved.PathFor("Karaoke.mp4")).Length<2000)return false;
            if(p.ACappella&&(!Same(saved.PathFor("ACappella.mp4"),p.PathFor("ACappella.mp4"))||
                new FileInfo(saved.PathFor("ACappella.mp4")).Length<2000||new FileInfo(saved.PathFor("ACappella.mp3")).Length<1000))return false;
            if(p.Dual&&(!Same(saved.PathFor("WithVocals.mp4"),p.PathFor("WithVocals.mp4"))||
                new FileInfo(saved.PathFor("WithVocals.mp4")).Length<2000))return false;
            return true;
        }
        internal bool VerifiedDuplicate(Project p){
            try{
                using(var h=OpenSource(FileName,false))return identity==Identity(h)&&OutputsReady(p)&&
                    Pipeline.Hash(Original(p))==p.Hash&&Pipeline.Hash(FileName)==p.Hash&&Unchanged();
            }catch(Exception){return false;}
        }
        internal bool DeleteDuplicate(Project p,CancellationToken token){
            Locked=false;
            try{
                return Singlight.SafeFiles.Retry("Removing the converted MP3",FileName,()=>{
                    // Retry sharing violations only. Every attempt must check the
                    // file identity, project, videos, both hashes and cancellation.
                    if(!OutputsReady(p))return false;
                    using(var copy=File.Open(Original(p),FileMode.Open,FileAccess.Read,FileShare.Read))
                    using(var h=OpenSource(FileName,true))
                    using(var source=new FileStream(h,FileAccess.Read))
                    using(var sha=System.Security.Cryptography.SHA256.Create()){
                        if(Identity(h)!=identity||BitConverter.ToString(sha.ComputeHash(copy)).Replace("-","")!=p.Hash||
                           BitConverter.ToString(sha.ComputeHash(source)).Replace("-","")!=p.Hash||!Unchanged())return false;
                        token.ThrowIfCancellationRequested();
                        byte remove=1;
                        if(!SetFileInformationByHandle(h,4,ref remove,1))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                    }
                    return !File.Exists(FileName);
                },token);
            }catch(Exception ex){Locked=Singlight.SafeFiles.Locked(ex);return false;}
        }
    }
    ImportedDownload download;
    void ShowCleanup(){
        var option=Get<CheckBox>("DeleteMP3");
        Show("DeleteMP3",download!=null&&active==null&&VideoMask!=0&&!OutputChange&&(Song==null||ImportedDownload.Original(Song)!=null));
        if(download!=null)option.ToolTip="Permanently remove this Singlight download after all videos are saved and an identical copy is verified in the project.\n"+download.FileName;
        option.IsEnabled=!Busy;
    }
    void ReleaseInput(Project completed){
        // Leave the completed project ready for editing and the Record tab.
        // No player, cue, preview path or import control should still use the input.
        Stop();playingPath=null;videoSheet=null;lrc=null;
        address.Clear();sequence=GetClipboardSequenceNumber();
        string copy=ImportedDownload.Original(completed);
        if(copy!=null&&File.Exists(copy))path=completed.Original=copy;
        else path=completed.PathFor("Instrumental.mp3");
    }
    async Task<string> FinishInput(Project completed,ImportedDownload cleanup,CancellationToken token){
        ReleaseInput(completed);
        if(cleanup==null){if(download!=null)PendingInput.ForgetFile(download.FileName);download=null;ImportedDownload.Remember(completed,null);return "";}
        Progress(100,"Video saved. Checking the project copy before removing the input MP3...");
        bool removed=await Task.Run(()=>cleanup.DeleteDuplicate(completed,token));
        if(removed||!cleanup.Locked){
            download=null;ImportedDownload.Remember(completed,null);
        }
        if(removed)return " Input MP3 removed. Project copy verified.";
        if(token.IsCancellationRequested)return " MP3 cleanup cancelled.";
        if(cleanup.Locked)return " Input MP3 still in use. Kept for the next export.";
        return " Input MP3 kept. The file or the saved copy could not be verified.";
    }
    string videoSheet;
    Singlight.Downloads outside;
    int ticks;
    T Get<T>(string n) where T:FrameworkElement{return (T)View.FindName(n);}
    Button Btn(string n){return Get<Button>(n);}
    TextBlock Label(string n){return Get<TextBlock>(n);}
    ComboBox Choice(string n){return Get<ComboBox>(n);}
    bool onlineLyrics=true,detectDuets=true;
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
        var readySound=(CheckBox)window.FindName("ReadySound");
        readySound.IsChecked=!Preferences.Data.MuteCompletion;
        readySound.Click+=delegate{
            Preferences.Data.MuteCompletion=readySound.IsChecked!=true;
            if(Preferences.Data.MuteCompletion)FinishTone.Stop();
            if(!Preferences.Save())Say("Ready sound changed for this session only.");
        };
        Options("Quality","Standard|Enhanced (slower)|Ultra (slowest)");
        Choice("Quality").SelectedIndex=Preferences.Data.UltraRemoval?2:Preferences.Data.EnhancedRemoval?1:0;
        Choice("Quality").ToolTip="Standard is fastest. Enhanced repairs the instrumental after two passes. Ultra checks four passes for residual vocals and preserves stereo detail. Results vary by song.";
        Choice("Quality").SelectionChanged+=delegate{
            var quality=Choice("Quality").SelectedIndex;
            if(Song!=null||quality<0)return;
            Preferences.Data.EnhancedRemoval=quality>=1;
            Preferences.Data.UltraRemoval=quality==2;
            if(!Preferences.Save())Say("Could not save vocal removal preferences for next time.");
        };

        Get<CheckBox>("DeleteMP3").Click+=delegate{
            if(Busy||download==null)return;
            if(Yes("DeleteMP3"))ImportedDownload.Remember(Song,download);
            else PendingInput.ForgetFile(download.FileName);
        };
        Options("VideoVersions","None|Instrumental|With vocals|A cappella|All three|Instrumental + with vocals|Instrumental + a cappella|With vocals + a cappella");
        ShowVersions(null);
        Choice("VideoVersions").SelectionChanged+=delegate{OutputChanged();};
        Get<CheckBox>("CreateLive").Click+=delegate{OutputChanged();};
        Options("Resolution","Full HD 1080p|HD 720p");InitVideoColors();
        Bind("Choose",()=>Open(Choose("MP3 audio|*.mp3")));
        Bind("Preview",()=>Play(path));
        Bind("Lrc",()=>{lrc=lrc==null?Choose("Timed lyrics|*.lrc"):null;State();});
        Bind("Watch",()=>{
            if(Song!=null&&Song.Pending){
                if(Song.TranscriptPreview&&onlineLyrics&&recovery==null)Recover(Song);
                else Edit(true);
            }else PreviewSong();
        });
        Bind("Change",ChangeFolder);Bind("Edit",()=>Edit(Song!=null&&Song.Pending));
        Bind("Listen",()=>Play(Song.PathFor(Song.ACappella?"ACappella.mp3":"Instrumental.mp3")));
        Bind("OpenFolder",()=>Launch(Song.Folder));Bind("Go",Start);
        Btn("Send").Click+=async delegate{if(CanSend){Stop();await send(Song,false);}};
        View.PreviewDragOver+=(o,e)=>{e.Effects=!Busy&&active==null&&e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
        View.Drop+=(o,e)=>{
            if(Busy||active!=null)return;
            var files=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(files!=null&&files.Length==1)Open(files[0]);else Say("Drop one MP3 or Singlight project here.");
        };
        address=Get<TextBox>("Address");auto=Get<CheckBox>("Auto");note=Label("LinkNote").Text;
        InitSearch();
        DataObject.AddPastingHandler(address,(o,e)=>{
            var value=e.DataObject.GetData(DataFormats.UnicodeText) as string;
            var link=TrackLink.Parse(value);
            if(link==null)return;
            e.CancelCommand();Paste(link);
        });
        Bind("Paste",()=>{
            string raw=Clipboard.GetText().Trim();var link=TrackLink.Parse(raw);
            if(link==null&&Singlight.SongSearch.Allowed(raw)){address.Focus();address.Text=raw;address.CaretIndex=raw.Length;}
            else Paste(link);
        });
        Bind("Fetch",()=>{if(active!=null)Finish(null);else SubmitSearch();});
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
        Bind("GlowPreview",()=>{if(!Busy)RenderLight(!lightTime.IsRunning);});
        motion.Tick+=delegate{MoveGlow();};timer.Tick+=delegate{
            UpdateEstimate();
            if(playing&&Player.Status("mode")!="playing")Stop();
            if(active!=null&&active.Site!="YouTube"&&waiting.Elapsed.TotalSeconds>=12){
                if(TrackLink.Backup(active)==null)Show("HelpImport",true);
                if(waiting.Elapsed.TotalSeconds>=55&&converter!=null&&converter.MaySwitch&&!detailsShown&&outside==null)
                    Unavailable(active,"The converter timed out.");
            }
            if(outside!=null&&++ticks%3==0&&View.IsVisible&&owner.IsActive)CheckExternal();
            Detect();
        };
        timer.Start();State();
    }
    void Say(string text){Label("Status").ToolTip=Label("Status").Text=text;}
    public void RecordLater(){
        Say("Video ready. Your recording session is still open. Choose Record with Video when you're ready.");
    }
    void LinkNote(string text){Label("LinkNote").ToolTip=Label("LinkNote").Text=text;}
    void UpdateLink(){
        Show("Placeholder",address.Text.Length==0);
        bool ok=TrackLink.Parse(address.Text)!=null;
        Btn("Fetch").IsEnabled=!Busy&&(active!=null||ok||Searching);
        Btn("Fetch").Content=active!=null?"Cancel":Searching?"Search":"Get MP3";
        if(active==null&&!Searching)LinkNote(address.Text.Length!=0&&!ok?"Use a single Spotify track or YouTube video. Playlists and other links are ignored.":note);
    }
    public void Activate(){
        if(disposed||!rendered||!View.IsVisible||!owner.IsActive)return;
        owner.Dispatcher.BeginInvoke(DispatcherPriority.Background,(Action)(()=>{
            if(disposed||!View.IsVisible||!owner.IsActive)return;
            if(reviewPending){PreviewSong();return;}
            Detect();
        }));
    }
    bool MayDetect{get{return auto.IsChecked==true&&rendered&&!disposed&&!dialog&&owner.IsActive&&owner.WindowState!=WindowState.Minimized&&View.IsVisible&&View.IsEnabled&&!Busy&&active==null&&!playing;}}
    void ReadOnce(uint n,Func<string> read,Func<uint> current){
        if(sequence==n)return;
        try{
            var link=TrackLink.Parse(read());
            if(current()!=n)return;
            sequence=n;
            if(link!=null)Begin(link,false);
        }catch(ExternalException){} // Some clipboard owners briefly lock text while writing.
        catch(UnauthorizedAccessException){sequence=n;} // The clipboard is optional, including on restricted desktops.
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
        if(Busy||active!=null||disposed||!history.Accept(t,manual))return;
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
        LinkNote("Getting audio… Cancel to return to your settings.");
        Say(@"Verified MP3 downloads will load automatically from Downloads\Singlight.");
#if PREVIEW
        if(fixture!=null){Unavailable(t,"Simulated primary outage");if(active==t)throw new Exception("No automatic failover");return;}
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
                else if(!disposed&&direct==cts&&message.StartsWith("Checking matching"))Label("DirectInfo").Text=message;
            }))));
            if(!disposed&&direct==cts){direct=null;Finish(file,true);if(path==file)videoSheet=link.LyricsText;}
        }catch(Exception e){
            if(disposed||direct!=cts)return;
            direct=null;
            if((cts.IsCancellationRequested||e is System.Net.WebException||e.Message.StartsWith("YouTube could not supply the audio."))&&NextProvider(link))return;
            Loading(false);Label("DirectTitle").Text="YouTube import paused";
            Label("DirectInfo").Text=cts.IsCancellationRequested?"The download timed out. Retry or choose a local MP3.":e.Message;
            Show("EnableDirect",true);Btn("EnableDirect").Content="Retry import";
            LinkNote("Retry this video or choose Cancel to go back. Your previous song is unchanged.");
        }finally{cts.Dispose();}
    }
    bool NextProvider(TrackLink failed){
        if(disposed||active!=failed||failed==null||detailsShown||outside!=null||
           direct!=null||converter!=null&&converter.InTransfer)return false;
        var next=TrackLink.Backup(failed);
#if PREVIEW
        if(fixture!=null && failed.Site=="SpotiSaver")
            next=new TrackLink{Source=failed.Source,Site="Fixture",Home="https://singlight.test/"};
#endif
        if(next==null)return false;
        active=next;waiting.Restart();
        Show("HelpImport",false);Label("DirectInfo").Text="Getting audio…";
        // Queue disposal outside the WebView2 event that reported failure.
        owner.Dispatcher.BeginInvoke((Action)(()=>{
            if(disposed||active!=next)return;
            if(converter!=null)converter.Dispose();
            converter=null;
            Show("EnableDirect",false);Show("HelpImport",false);
            OpenSite(next);
        }));
        return true;
    }
    void Unavailable(TrackLink failed,string reason){
        if(active!=failed||disposed||NextProvider(failed))return;
        Loading(false);waiting.Reset();
        Show("HelpImport",converter!=null);
        Label("DirectTitle").Text="Import paused";
        Label("DirectInfo").Text=reason+" Cancel to return to your song or choose a local MP3.";
        LinkNote(reason);
    }
    async void OpenSite(TrackLink t){
        foreach(string name in new[]{"Home","Outside","BrowserMessage","BrowserSlot"})Show(name,true);
        Label("Domain").Text=new Uri(t.Launch).Host;
        Label("BrowserMessage").Text="Opening "+t.Site+"...";
        Label("DirectTitle").Text="Preparing your MP3";
        Label("DirectInfo").Text="Getting audio…";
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
                message=>Unavailable(t,message),file=>{if(!disposed&&active==t)FinishConverted(t,file);},host=>{if(active==t)Label("Domain").Text=host;});
#if PREVIEW
            converter.LocalFixture=fixture;
#endif
            await current.Open();
        }catch(Exception ex){Unavailable(t,ex.Message);}
    }
    void Launch(string file){Process.Start(new ProcessStartInfo(file){UseShellExecute=true});}
    void External(){
        if(outside!=null&&externalFile!=null){ImportExternal();return;}
        if(converter==null||active==null)return;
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
    async void FinishConverted(TrackLink t,string file){
        if(t.Site!="SpotiSaver"||!Singlight.YouTube.Configured){Finish(file,true);return;}
        if(direct!=null)return;
        var cts=direct=new CancellationTokenSource();
        try{
            waiting.Reset();Label("DirectInfo").Text="Comparing audio quality…";
            var path=await Task.Run(()=>Singlight.YouTube.CompareImport(file,t,null,cts.Token,delegate{}));
            if(!disposed&&active==t&&direct==cts){direct=null;Finish(path,true);}
        }catch(OperationCanceledException){}
        catch(Exception){if(!disposed&&active==t&&direct==cts){direct=null;Finish(file,true);}}
        finally{cts.Dispose();}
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
            if(Song==null&&SongKey.SameFile(path,file)){
                if(createdHere){
                    download=ImportedDownload.Capture(file,ImportedDownload.DownloadFolder);
                    Get<CheckBox>("DeleteMP3").IsChecked=download!=null;
                    if(download!=null)ImportedDownload.Remember(null,download);
                }
                ShowCleanup();
        Say(VideoMask==0?"MP3 ready. Choose live lyrics or a video to export.":"MP3 ready. Preview the recording to check the version before making your video.");
            }
        }
        else Say("Import cancelled. Your previous song and settings are unchanged.");
    }
    // The pipeline reserves 80 points for preparation on a new song. Once
    // encoding starts, estimate from the encoder's own clock and progress.
    sealed class CreationEstimate {
        readonly bool fresh,video;
        bool rendering,finishing;
        int last,baseline;
        double started,updated,secondsLeft=-1;
        public CreationEstimate(bool analyze,bool export){fresh=analyze;video=export;}
        public void Report(int value,bool encoding,double now){
            if(encoding&&!rendering){
                rendering=true;last=baseline=0;
            }
            finishing=value>=99||(!video&&value>=79);
            if(value<=last||finishing||(!rendering&&!fresh))return;
            last=value;
            // Loading a model and designing the first frame are one-off
            // costs. Measure speed between actual progress samples.
            if(!rendering&&value<=3)return;
            if(baseline==0){baseline=value;started=now;return;}
            double elapsed=now-started;
            if(elapsed<1.5||value-baseline<2)return;
            // Before the first encoded frame, allow roughly half of a new
            // video job for export. Live lyrics finish after preparation.
            double total=rendering?99:80.0/(video ? .55 : 1);
            secondsLeft=elapsed*(total-value)/(value-baseline);updated=now;
        }
        public string TimeLeft(double now){
            if(finishing)return "Finishing up…";
            if(secondsLeft<0)return "Estimating time…";
            double age=now-updated;
            if(age>Math.Min(40,Math.Max(8,secondsLeft)))return "Updating estimate…";
            double left=Math.Max(5,secondsLeft-age);
            if(left>=90)return "About "+Math.Floor(left/60+.5)+" min left";
            if(left>=55)return "About 1 min left";
            return "About "+(5*Math.Ceiling(left/5))+" sec left";
        }
        public string Message(){
            if(finishing||(rendering&&(last>=85||(last>=60&&secondsLeft>0&&secondsLeft<=10))))return "Almost there. It’ll be ready soon.";
            if(rendering)return last<50?"Your video is taking shape.":"You’re past the halfway mark!";
            if(last>=58)return "Getting your lyrics ready to sing.";
            if(last>=3)return "Bringing out the music in your song.";
            return "Getting your song ready…";
        }
    }
    CreationEstimate estimate;
    void UpdateEstimate(){
        if(estimate==null||!Busy||task.IsCancellationRequested)return;
        Label("TimeLeft").Text=estimate.TimeLeft(lightTime.Elapsed.TotalSeconds);
    }
    void CreationProgress(int value,string message,bool encoding){
        estimate.Report(value,encoding,lightTime.Elapsed.TotalSeconds);
        Label("Encouragement").Text=estimate.Message();
        UpdateEstimate();
        int start=encoding&&Song==null?80:0;
        Progress(encoding?start+(100-start)*value/100:value,message);
    }
    void Progress(int percent,string text){Get<ProgressBar>("Progress").Value=percent;Say(text);}
    void Warn(string text){Say(text);if(View.IsVisible)MessageBox.Show(owner,text,"Singlight Studio",MessageBoxButton.OK,MessageBoxImage.Information);}
    public void Stop(){CloseColorPreview();if(playing)Player.Stop();playing=false;Btn("Preview").Content="Preview";Btn("Listen").Content=Song!=null&&Song.ACappella?"A cappella":Song!=null&&Song.KeepVocals?"Full mix":"Backing MP3";}
    string playingPath;
    void Play(string file){
        if(playing&&playingPath==file){Stop();return;}
        Stop();Player.Play(file);playing=true;playingPath=file;
        Btn(file==path?"Preview":"Listen").Content="Stop";
    }

    // The halo overflows the disc. Store only premultiplied light so the
    // current panel shows through, including when the theme changes mid-spin.
    static ImageBrush DiscBloom(Color c){
        const int n=474;
        int[] pix=new int[n*n];
        var rng=new Random(912);
        for(int y=0;y<n;y++)for(int x=0;x<n;x++){
            double dx=(x+.5)/1.5-158,dy=(y+.5)/1.5-158;
            double distance=Math.Sqrt(dx*dx+dy*dy);
            double u=Math.Min(1,Math.Max(0,(distance-79)/75));
            double w=1-u*u*u*(10+u*(-15+6*u));
            double a=.285*w*Math.Exp(-Math.Max(0,distance-90)/34);
            int alpha=(int)(a*c.A+rng.NextDouble());
            int r=(c.R*alpha+127)/255;
            int g=(c.G*alpha+127)/255;
            int b=(c.B*alpha+127)/255;
            pix[y*n+x]=(alpha<<24)|(r<<16)|(g<<8)|b;
        }
        var bitmap=BitmapSource.Create(n,n,96,96,PixelFormats.Pbgra32,null,pix,n*4);
        bitmap.Freeze();
        var brush=new ImageBrush(bitmap);brush.Freeze();return brush;
    }
    // Composite the two lights before quantization. A fixed stratified
    // dither preserves fractional shades as the lights move.

    int GW,GH;
    int[] shades;
    readonly int[] grain=new int[256*256];
    Grid skyField;
    int pendingW,pendingH,stable;
    WriteableBitmap sky;
    Point spotCenter;
    Color tint,skyGlow;

    static double Ramp(double value){
        double x=value-.5; double t=.5+.5*x/Math.Sqrt(.16+x*x);
        return t*t*(3-2*t);
    }
    internal void PaintSky(double t){
        // Open diagonal washes with no circular boundary.
        double shift=.19*Math.Sin(t*.87),tilt=.34*Math.Cos(t*.73);
        spotCenter=new Point(shift,tilt);
        double left=.44+.075*Math.Cos(t),right=.46+.08*Math.Sin(.92*t);
        var ground=StudioColors.Get("Canvas").Color;
        for(int y=0;y<GH;y++){
            double h=y/(double)GH, offset=shift+(h-.5)*tilt;
            double a=left*Ramp(1.1-.94*h+.11*Math.Sin(t*.8));
            double b=right*Ramp(.88-.62*h+.12*Math.Cos(t*.75));
            double p=a*Ramp(1+offset),q=b*Ramp(-.12-offset);
            int r=(int)(65536*(ground.R+p*(tint.R-ground.R)+q*(skyGlow.R-ground.R)));
            int g=(int)(65536*(ground.G+p*(tint.G-ground.G)+q*(skyGlow.G-ground.G)));
            int blue=(int)(65536*(ground.B+p*(tint.B-ground.B)+q*(skyGlow.B-ground.B)));
            for(int x=0;x<GW;x+=16){
                double u=(x+16.0)/GW;
                p=a*Ramp(1+offset-u*1.17);q=b*Ramp(u*1.16-.12-offset);
                int nr=(int)(65536*(ground.R+p*(tint.R-ground.R)+q*(skyGlow.R-ground.R)));
                int ng=(int)(65536*(ground.G+p*(tint.G-ground.G)+q*(skyGlow.G-ground.G)));
                int nb=(int)(65536*(ground.B+p*(tint.B-ground.B)+q*(skyGlow.B-ground.B)));
                int dr=(nr-r)>>4,dg=(ng-g)>>4,db=(nb-blue)>>4;
                int row=y*GW,baseIndex=(y&255)<<8;
                for(int i=x,end=Math.Min(x+16,GW);i<end;i++){
                    int d=grain[baseIndex+(i&255)];
                    shades[row+i]=((r+d)&0xff0000)|(((g+((d+21845)&65535))>>8)&0xff00)|((blue+((d+43691)&65535))>>16);
                    r+=dr;g+=dg;blue+=db;
                }
                r=nr;g=ng;blue=nb;
            }
        }
        sky.WritePixels(new Int32Rect(0,0,GW,GH),shades,GW*4,0);
    }
    void InitSky(Grid field,Color color){

        tint=color;skyField=field;
        if(sky==null){
            // Stratify each 4x4 tile, with a fixed random permutation.
            // Only the fractional part of each channel is dithered.
            var rng=new Random(909);
            int[] order=new int[16];
            for(int y=0;y<256;y+=4)for(int x=0;x<256;x+=4){
                for(int j=0;j<16;j++){
                    int k=rng.Next(j+1);order[j]=order[k];order[k]=j;
                }
                for(int j=0;j<16;j++)
                    grain[(y+(j>>2))*256+x+(j&3)]=order[j]*4096+rng.Next(4096);
            }
        }
        SizeSky(true);
    }
    void SizeSky(bool force){
        var field=skyField;
        var src=PresentationSource.FromVisual(field);
        var m=src==null?Matrix.Identity:src.CompositionTarget.TransformToDevice;
        int w=Math.Max(1,(int)Math.Round(field.ActualWidth*m.M11));
        int h=Math.Max(1,(int)Math.Round(field.ActualHeight*m.M22));
        // The background is a smooth wash. During conversion scale only
        // this layer, keeping the record, controls and video full resolution.
        double scale=Math.Min(1,Math.Sqrt((Busy?360000.0:4200000.0)/w/h));
        w=Math.Max(1,(int)(w*scale));h=Math.Max(1,(int)(h*scale));
        if(w!=pendingW||h!=pendingH){stable=0;pendingW=w;pendingH=h;}
        if((w==GW&&h==GH)||(!force&&stable++<4))return;
        GW=w;GH=h;shades=new int[w*h];
        sky=new WriteableBitmap(GW,GH,96,96,PixelFormats.Bgr32,null);
        field.Background=new ImageBrush(sky){Stretch=Stretch.Fill};
        foreach(UIElement layer in field.Children)layer.Visibility=Visibility.Collapsed;
    }
    readonly DispatcherTimer motion=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(33)};
    readonly Stopwatch lightTime=new Stopwatch();

    readonly RotateTransform spin=new RotateTransform();

    void MoveGlow(){
        if(!lightTime.IsRunning||disposed||!View.IsVisible||owner.WindowState==WindowState.Minimized)return;
        double t=lightTime.Elapsed.TotalSeconds*.78;
        SizeSky(false);PaintSky(t*1.65);
        spin.Angle=(t*102)%360;
        Get<FrameworkElement>("DiscLight").Opacity=.84+.16*Math.Cos(spin.Angle*Math.PI/90);
    }
    void RenderLight(bool active){
        var field=(Grid)owner.FindName("MakerLight");
        var halo=Get<System.Windows.Shapes.Rectangle>("DiscLight");
        var ring=Get<System.Windows.Shapes.Ellipse>("Orbit");
        motion.Stop();lightTime.Reset();
        bool creating=active&&Busy;
        Show("GlowPreview",!creating);Show("TimeLeft",creating);
        Show("Details",!creating);Show("Encouragement",creating);
        if(!creating)estimate=null;
        Btn("GlowPreview").Content=active&&!Busy?"Stop glow":"Preview glow";
        field.Opacity=active?1:0;
        Show("DiscLight",active);Show("Orbit",active);
        if(!active)return;
        var palette=Singlight.Video.Palette(SelectedVideoColors);
        skyGlow=MediaColor(palette.Glow);
        var accent=palette.Accent;
        var color=Color.FromRgb(accent.R,accent.G,accent.B);
        InitSky(field,color);
        halo.Fill=DiscBloom(color);
        ring.Stroke=new SolidColorBrush(color);ring.RenderTransform=spin;
        motion.Interval=TimeSpan.FromMilliseconds(Busy?42:33);
        lightTime.Start();MoveGlow();motion.Start();
    }
    void State(){
        bool has=Song!=null,web=active!=null,idle=!web&&!Busy;
        if(Busy||web){DismissSearch();CloseColorPreview();}
        Show("Options",!web&&!showingColors);Show("WebPane",web);Show("MakerFooter",!web);

        openProject.IsEnabled=address.IsEnabled=Btn("Paste").IsEnabled=idle;
        Get<Viewbox>("Options").IsEnabled=!Busy;
        Btn("Change").IsEnabled=idle&&!has;
        Btn("Preview").IsEnabled=path!=null&&idle;
        Btn("Choose").Content=has?"Change song":"Choose MP3";
        bool guided=has&&Song.Pending&&Song.TimingPreview!=null;
        bool transcript=guided&&Song.TranscriptPreview;
        bool video=VideoMask!=0,live=CreatingLive;
        bool opening=has&&!Song.Pending&&!video&&live&&!OutputChange;
        Btn("Go").Content=Busy?"Cancel conversion":recovery!=null?"Cancel lookup":
            !live&&!video?"Select an output":opening?"Open live lyrics":
            has&&Song.Pending&&!guided?(onlineLyrics?"Retry lyrics":"Edit lyrics"):
            !video?"Create live lyrics":live?"Create lyrics + video":has?"Render video":"Make karaoke video";
        Btn("Go").IsEnabled=!web&&path!=null&&(Busy||recovery!=null||live||video);
        var settings=Get<Grid>("VideoSettings");
        settings.IsEnabled=video;settings.Opacity=video?1:.42;


        Choice("VideoVersions").IsEnabled=Get<CheckBox>("CreateLive").IsEnabled=recovery==null;
        Choice("Quality").IsEnabled=!has;Choice("Language").IsEnabled=!has&&lrc==null;
        Get<Grid>("SetupCard").Height=has?451:370;
        Show("Lrc",!has);Show("LyricTitle",has||lrc!=null);
        Btn("Lrc").HorizontalAlignment=lrc==null?HorizontalAlignment.Stretch:HorizontalAlignment.Right;
        Show("Summary",has);ShowCleanup();
        foreach(var item in new[]{"Edit","Watch","Listen","OpenFolder"}){Show(item,has&&!web);Btn(item).IsEnabled=idle;}
        bool held=has&&Song.Pending,canReview=held&&Song.Draft.Exists(Singlight.Editor.Reviewable);
        Btn("Watch").Content=transcript&&onlineLyrics&&recovery==null?"Check online":canReview?"Review draft":"Preview song";
        Btn("Watch").IsEnabled=idle&&has&&(!held||canReview);
        bool movie=has&&video&&!OutputChange&&!Song.Pending&&Song.HasVideos&&!stale;
        Btn("Go").Background=Studio.BrushFor(movie?"Tray":"Accent");
        Btn("Go").Foreground=Studio.BrushFor(movie?"Text":"OnAccent");
        Show("Send",movie&&!web);Btn("Send").IsEnabled=idle&&movie&&Song.Duration<=1197;
        Label("Destination").ToolTip=Label("Destination").Text=web?Singlight.Downloads.Imports():has?Song.Folder:destination;
        Label("LyricTitle").Foreground=Studio.BrushFor(held&&!Busy?"Danger":"Text");
        Label("LyricTitle").Text=held?(Busy||recovery!=null?"Checking lyrics...":transcript?(Song.PartialTranscript?"Partial draft available.":"Detected words ready."):guided?"Estimated timing ready.":"No video created. Lyrics unconfirmed."):has?Song.Lines.Count+" timed lines":lrc==null?"":Path.GetFileName(lrc);
        Btn("Lrc").Content=lrc==null?"Use LRC":"Clear LRC";
        if(has){
            Choice("Quality").SelectedIndex=Song.UsingUltra?2:Song.EnhancedRemoval||Song.VocalMode==1?1:0;
            if(!playing)Btn("Listen").Content=Song.ACappella?"A cappella":Song.KeepVocals?"Full mix":"Backing MP3";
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
        if(file==null||Busy||active!=null)return;
        try{
            string full=Path.GetFullPath(file);var info=new FileInfo(full);
            bool project=info.Extension.Equals(".singlight",StringComparison.OrdinalIgnoreCase);
            if(!info.Exists||(!project&&!info.Extension.Equals(".mp3",StringComparison.OrdinalIgnoreCase)))throw new IOException("Choose an MP3 file or Song.singlight.");
            bool previousProject=Song!=null;
            var song=project?Project.Open(full):null;
            Singlight.Lyrics.ReviewLegacy(song);
            CancelRecovery();Stop();videoSheet=null;download=null;Song=song;lrc=null;reviewPending=false;stale=false;
            sequence=GetClipboardSequenceNumber();
            download=project?ImportedDownload.Restore(song):ImportedDownload.ForSelection(full);
            Get<CheckBox>("DeleteMP3").IsChecked=download!=null;
            if(project){
                ShowVersions(Song);
                path=Song.PathFor("Instrumental.mp3");
                if(Song.KeepVocals)Song.Original=path;else if((Song.Dual||Song.StoredOriginal)&&File.Exists(Song.Original))path=Song.Original;
                stale=!Song.HasVideos||info.LastWriteTimeUtc>File.GetLastWriteTimeUtc(Song.PathFor("Karaoke.mp4"));
                Choice("Resolution").SelectedIndex=Song.Height==720?1:0;
                RestorePalette(Song.Theme);
                Singlight.Identify.Remember(Song);Cover(Song.PathFor("Cover.png"));
                Progress(0,Song.Pending?"Retry lyrics or use Edit lyrics to import an LRC.":Song.NoVideo?"Live lyrics ready. Choose a video to export one too.":"Project open. You can edit lyrics and render the video again.");
            }else{
                RestorePalette(Preferences.Data.VideoColors);
                if(previousProject)ShowVersions(null);
                Choice("Quality").SelectedIndex=Preferences.Data.UltraRemoval?2:Preferences.Data.EnhancedRemoval?1:0;
                path=full;Cover(null);
                Label("SongTitle").Text=Path.GetFileNameWithoutExtension(path);
                Label("Details").Text="MP3   ·   "+(info.Length/1048576.0).ToString("0.0")+" MB";
                Label("Source").Text="MP3";
                Progress(0,VideoMask==0?(CreatingLive?"Create live lyrics with three audio tracks, or select a video to export.":"Choose a video or check Create live lyrics."):"Preview the recording before making your video.");
            }
            int detected=song==null?-1:MusicalKey.Valid(song.DetectedKey);
            string keySource=path;
            keyScan=detected>=0?Task.FromResult(detected):Task.Run(()=>MusicalKey.FromFile(keySource));
            if(song!=null&&song.Pending){
                bool available=Singlight.Lyrics.OfferTranscript(song);
                if(available)Progress(0,"Draft ready. Preview the words or open Edit lyrics.");
                else if(!onlineLyrics)Progress(0,"Online lookup is off. Edit the lyrics or import an LRC.");
                if(onlineLyrics&&!String.IsNullOrWhiteSpace(song.Title)&&(available||song.Duration>=15)&&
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
        if(disposed||Busy||original!=Song||!original.Pending||recovery!=null||!onlineLyrics)return;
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
                    original.PartialTranscript=work.PartialTranscript;original.WordAgreement=work.WordAgreement;
                }
                original.Report=work.Report;
                Progress(0,original.TranscriptPreview?"Ready to render with detected words.":
                    original.TimingPreview!=null?"Ready to render with estimated timing.":"Draft retained. Edit lyrics or import an LRC.");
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
            using(var d=new Singlight.SongPreview(Song,guided?Song.TimingPreview:Song.Lines,VideoMask!=0)){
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
                    stale=true;Progress(0,VideoMask==0?"Lyrics saved. Open Live lyrics to sing.":"Lyrics saved. Choose Render video to apply your changes.");State();
                }
            }
        }catch(Exception ex){Warn(ex.Message);}
        finally{dialog=false;SynchronizationContext.SetSynchronizationContext(ctx);}
    }
    public void Cancel(bool close){
        if(task==null)return;
        exiting|=close;task.Cancel();Btn("Go").IsEnabled=false;Say("Cancelling conversion...");
        Label("TimeLeft").Text="Cancelling…";Label("Encouragement").Text="";
    }
    void Start(){StartRendering(false);}
    async void StartRendering(bool acceptPreview){
        if(Busy){Cancel(false);return;}
        if(path==null||active!=null)return;
        int videos=VideoMask;bool live=CreatingLive,liveOnly=videos==0;
        if(liveOnly&&!live&&recovery==null){OutputChanged();return;}
        if(liveOnly&&Song!=null&&!Song.Pending&&!OutputChange&&Song.Lines.Count>0){
            Stop();if(LiveOpen!=null)LiveOpen(Song.PathFor("Song.singlight"));return;
        }
        bool repackage=OutputChange;
        bool readyDraft=!acceptPreview&&Song!=null&&Song.Pending&&Song.TimingPreview!=null;
        if(recovery!=null){CancelRecovery();Progress(0,"Lookup stopped. Your draft is unchanged.");State();return;}
        if(!acceptPreview&&!readyDraft&&Song!=null&&Song.Pending&&!onlineLyrics){Edit(true);return;}
        try{
            if(!Singlight.Setup.Ready())return;
            if(Song!=null){
                string movie=Song.PathFor("Karaoke.mp4");
                if(!liveOnly&&!repackage&&(File.Exists(movie)||(Song.Dual&&File.Exists(Song.PathFor("WithVocals.mp4")))||(Song.ACappella&&File.Exists(Song.PathFor("ACappella.mp4"))))&&MessageBox.Show(owner,Song.Multiple?"Replace the existing videos for this project?":"Replace "+Path.GetFileName(movie)+" with the new video?","Singlight",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
                if(acceptPreview){Singlight.Lyrics.AcceptTimingPreview(Song);stale=true;}
                else if(readyDraft){if(Singlight.Lyrics.PrepareAutomatic(Song,false))Singlight.AutoSync.Align(Song);stale=true;}
            }
        }catch(Exception ex){Warn(ex.Message);return;}
        Stop();
        bool analyze=Song==null,retry=!analyze&&Song.Pending,review=false,hq=Choice("Quality").SelectedIndex>=1;
        bool ultra=Choice("Quality").SelectedIndex==2;
        string lang=codes[Choice("Language").SelectedIndex],theme=SelectedVideoColors;
        int height=Choice("Resolution").SelectedIndex==0?1080:720;
        task=new CancellationTokenSource();var token=task.Token;
        estimate=new CreationEstimate(analyze,!liveOnly);
        State();RenderLight(true);CreationProgress(0,"Starting local processing...",false);
        string phase="Reading the MP3";
        Action<int,string,bool> report=(n,m,encoding)=>owner.Dispatcher.BeginInvoke((Action)(()=>{
            if(task!=null&&task.Token==token&&!token.IsCancellationRequested){phase=m;CreationProgress(n,m,encoding);}
        }));
        var job=new Pipeline{Cancel=token,Song=Song,Report=(n,m)=>report(n,m,false)};
        if(liveOnly)review=false;
        job.CreateLive=live;
        job.SelectVersions((videos&1)!=0,(videos&2)!=0,(videos&4)!=0);
        job.VideoSheet=videoSheet;job.WebCheck=onlineLyrics;job.Duets=detectDuets;
        var cleanup=!liveOnly&&!repackage&&Yes("DeleteMP3")?download:null;
        job.KeepInputCopy=cleanup!=null;
        bool success=false,offerPreview=false;
        try{
            job.OriginalKey=Song==null?-1:MusicalKey.Valid(Song.OriginalKey);
            job.DetectedKey=keyScan==null?-1:await keyScan;
            token.ThrowIfCancellationRequested();
            if(job.Song!=null){job.Song.DetectedKey=job.DetectedKey;job.Song.OriginalKey=job.OriginalKey;}
            if(analyze){
                await Task.Run(()=>job.Separate(path,destination,hq,lang,lrc,theme,height,ultra));
                ImportedDownload.Remember(job.Song,cleanup);
            }
            token.ThrowIfCancellationRequested();
            await Task.Run(()=>{
                if(retry){
                    job.Report(60,"Checking online lyrics again...");
                    Singlight.Lyrics.Resolve(job.Song,token,videoSheet,message=>job.Report(60,message));
                    job.Song.Save();
                }
                token.ThrowIfCancellationRequested();
                if(job.Song.Pending&&Singlight.Lyrics.PrepareAutomatic(job.Song,review))Singlight.AutoSync.Align(job.Song);
                if(repackage&&!job.Song.Pending){
                    token.ThrowIfCancellationRequested();
                    job.Report(1,"Preparing the selected outputs in a separate project");
                    job.CopyOutputs(job.Song,destination,hq,lang,theme,height,ultra);
                }
                if(liveOnly){
                    job.Song.Save();return;
                }
                if(job.Song.Pending)return;
                job.Song.Transpose=analyze?0:SongKey.Clamp(job.Song.Transpose);
                job.Song.Theme=theme;job.Song.Height=height;
                if(job.Song.Lines.Count==0)review=false;
                if(!review){
                    // Keep the full encoder range for the estimate, even when
                    // the overall progress bar already shows 80 percent.
                    job.Report=(n,m)=>report(n,m,true);
                    job.Render(job.Song,0);
                }
            });
            token.ThrowIfCancellationRequested();
            if(liveOnly&&job.Song.Lines.Count==0&&(job.Song.Draft==null||job.Song.Draft.Count==0)){
                stale=true;Progress(100,"Audio saved. Use Edit lyrics to add a timed LRC before opening Live lyrics.");
            }else if(liveOnly){
                success=true;stale=true;Progress(100,"Live project ready. Open Live lyrics to sing or change parts.");
            }else if(job.Song.Pending){
                stale=true;
                offerPreview=job.Song.TimingPreview!=null;
                if(offerPreview)Progress(0,job.Song.TranscriptPreview?"Check the detected words before rendering. Choose Back to edit.":"Preview the studio timing and choose Render if the words line up.");
                else Progress(0,(retry?"Retry finished. ":"")+"No video created. "+(job.Song.Draft.Exists(Singlight.Editor.Reviewable)?
                    "Choose Review draft to check the words.":"Choose Edit lyrics to import an LRC."));
            }else{
                success=true;stale=review;
                string cleanupNote=review?"":await FinishInput(job.Song,cleanup,token);
                Progress(100,(job.Song.SavedNote!=""?job.Song.SavedNote:review?"Preview ready.":job.Song.Duration>1197?"Video ready. This song exceeds the recording length limit.":job.Song.CompletedMessage)+cleanupNote);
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
                if(Song!=job.Song&&repackage){download=null;path=job.Song.PathFor("Instrumental.mp3");}
                Song=job.Song;if((Song.Dual||Song.StoredOriginal)&&File.Exists(Song.Original))path=Song.Original;Singlight.Identify.Remember(Song);Cover(Song.PathFor("Cover.png"));
                if(!File.Exists(Song.PathFor("Song.singlight")))Say("Your work is still in memory. Close the file using the project folder and choose Render video to retry.");
            }
            task.Dispose();task=null;RenderLight(false);State();
            if(success&&!liveOnly&&Song!=null&&Song.Lines.Count==0)Say("Videos saved without lyrics. Use Edit lyrics to import an LRC and render again.");
        }
        if(exiting){exiting=false;owner.Close();return;}
        if(disposed||(!success&&!offerPreview))return;
        if(live&&success&&!review){
            if(!Preferences.Data.MuteCompletion&&CompletedSound!=null)CompletedSound();
            var file=job.Song.PathFor("Song.singlight");
            Preferences.Data.RecentVideos=SongKey.Remember(Preferences.Data.RecentVideos,file);Preferences.Save();
            if(LiveOpen!=null)LiveOpen(file);return;
        }
        if(review||offerPreview){if(View.IsVisible&&owner.IsActive)PreviewSong();else reviewPending=true;return;}
        // Only a completed render reaches this point. State() has checked the
        // actual output paths (including numbered copies) and recorder limit.
        if(!Preferences.Data.MuteCompletion&&CompletedSound!=null)CompletedSound();
        if(CanSend&&Song==job.Song)await send(Song,true);
    }
    public void Dispose(){
        disposed=true;DismissSearch();CancelRecovery();motion.Stop();lightTime.Stop();timer.Stop();StopDirect();Stop();
        if(converter!=null)converter.Dispose();
    }
#if PREVIEW
    bool simulated;
    string fixture;
    internal async Task TestConversion(string mp3){

        Choice("VideoVersions").SelectedIndex=1;Get<CheckBox>("CreateLive").IsChecked=false;
        destination=Environment.CurrentDirectory;
        Choice("Resolution").SelectedIndex=1;
        onlineLyrics=false;
        Open(mp3);
        lrc=Path.GetFullPath("test.lrc");
        File.WriteAllText(lrc,"[00:00.65]A little light in the room\n[00:03.20]A little rhythm in my shoes\n[00:06.00]Sing along tonight\n[00:09.50]Take it from the top");
        Start();
        if(!Busy)throw new Exception("Conversion did not start");
        if(!Label("TimeLeft").IsVisible||!Label("Encouragement").IsVisible||Btn("GlowPreview").IsVisible)
            throw new Exception("Missing conversion estimate or encouragement");
        var timing=new CreationEstimate(true,true);
        timing.Report(4,false,3);timing.Report(22,false,30);
        if(timing.TimeLeft(30)!="About 3 min left"||timing.TimeLeft(80)!="Updating estimate…")throw new Exception("Preparation estimate");
        timing.Report(0,true,125);timing.Report(1,true,130);timing.Report(50,true,160);
        if(timing.TimeLeft(160)!="About 30 sec left")throw new Exception("Encoding estimate");
        timing.Report(92,true,185);
        if(!timing.Message().Contains("soon"))throw new Exception("Finishing message");
        await Task.Delay(230);double angle=spin.Angle;var spot=spotCenter;
        var glowField=(Grid)owner.FindName("MakerLight");
        if(sky==null||!(glowField.Background is ImageBrush)||!(Get<System.Windows.Shapes.Rectangle>("DiscLight").Fill is ImageBrush))
            throw new Exception("Missing soft light layers");
        var bloom=(BitmapSource)((ImageBrush)Get<System.Windows.Shapes.Rectangle>("DiscLight").Fill).ImageSource;
        var corner=new int[1];bloom.CopyPixels(new Int32Rect(0,0,1,1),corner,4,0);
        if(bloom.Format!=PixelFormats.Pbgra32||corner[0]!=0)throw new Exception("Opaque glow backdrop");
        CheckUI.Shot(owner,"glow-start.png");
        await Task.Delay(1150);
        if(angle==spin.Angle||spot==spotCenter||!motion.IsEnabled)throw new Exception("Static maker glow");
        if(!Get<FrameworkElement>("DiscLight").IsVisible)throw new Exception("Missing glow");
        CheckUI.Shot(owner,"glow.png");
        for(int i=0;i<2400&&Busy;i++)await Task.Delay(100);
        if(Label("TimeLeft").IsVisible||Label("Encouragement").IsVisible||!Btn("GlowPreview").IsVisible)
            throw new Exception("Conversion labels left visible");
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
        Console.WriteLine("Local WebView2 download passed after automatic failover");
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
        var previous=active;
        if(NextProvider(previous))throw new Exception("Untested backup enabled");
        Unavailable(spotify,"Late failure");
        if(active!=previous)throw new Exception("Stale failure replaced current song");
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
