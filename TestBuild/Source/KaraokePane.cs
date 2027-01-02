using System;
using System.IO;
using System.Linq;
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
using System.Windows.Media.Animation;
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
    internal Action<Project> HarmonyChanged;
    internal Func<bool> CanChangeHarmony;
    internal Func<string,Task> RevealCreated;
    bool revealing;
    internal bool Revealing{get{return revealing;}}
    internal bool OnlineParts{get{return onlineLyrics&&detectDuets;}}
    Task<int> keyScan;
    bool OutputChange{get{return Song!=null&&!Song.LiveAudio;}}
    readonly Window owner;
    readonly Func<Project,bool,Task> send;
    readonly string[] codes={"auto","en","he","es","fr","de","it","pt","ru","ar","ja","ko","zh","hi","uk","nl","pl","tr"};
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
    string path,destination;
#if PREVIEW || PARTCHECK
    string lrc;
#else
    const string lrc=null;
#endif
    bool stale,playing,exiting,disposed,rendered,dialog,reviewPending;
    uint? sequence;
    Singlight.Converter converter;
    TrackLink active;
    CancellationTokenSource direct;
    // Only a verified file created by the in-app downloader may be removed.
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
        bool Unchanged(){
            var f=new FileInfo(FileName);
            return Regular(f,root)&&length==f.Length&&created==f.CreationTimeUtc.Ticks&&written==f.LastWriteTimeUtc.Ticks&&!ProjectMedia(f);
        }
        internal static string Original(Project p){
            return p.Dual||p.StoredOriginal?p.PathFor("Original.singlight.mp3"):p.KeepVocals?p.PathFor("Instrumental.mp3"):null;
        }
        // Only successful in-app imports can create a local download record.
        // Choosing or dropping an audio file revokes even an earlier download record.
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
        Show("DeleteMP3",false);
        if(download!=null)option.ToolTip="Permanently remove this Singlight download after all videos are saved and an identical copy is verified in the project.\n"+download.FileName;
        option.IsEnabled=!Busy;
    }
    void ReleaseInput(Project completed){
        // Leave the completed project ready for editing and the Record tab.
        // No player, cue, preview path or import control should still use the input.
        Stop();playingPath=null;videoSheet=null;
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
    CancellationTokenSource languageScan;
    string[] languagePreview;
    void StopLanguageScan(){
        var pending=languageScan;languageScan=null;
        if(pending!=null)pending.Cancel();
    }
    string LanguageName(string code){
        int i=Array.IndexOf(codes,code);
        if(i>0)return (string)Choice("Language").Items[i];
        if(String.IsNullOrEmpty(code)||code.Length>3)return null;
        try{return System.Globalization.CultureInfo.GetCultureInfo(code).EnglishName;}
        catch(System.Globalization.CultureNotFoundException){return null;}
    }
    void LanguageLabel(string[] result,bool listening=false){
        languagePreview=result;
        var box=Choice("Language");
        var items=(string[])box.ItemsSource;
        var names=(result??new string[0]).Select(LanguageName).Where(n=>!String.IsNullOrEmpty(n)).Distinct();
        string detail=listening?"listening…":String.Join(", ",names);
        int index=box.SelectedIndex;
        items[0]="Detect language"+(detail.Length==0?"":" ("+detail+")");
        box.Items.Refresh();
        box.SelectedIndex=Math.Max(0,index);
        box.ToolTip=items[0];
    }
    async void DetectLanguage(string file,Project project){
        StopLanguageScan();
        Choice("Language").SelectedIndex=0;
        if(project!=null){
            LanguageLabel(project.DetectedLanguages);
            if(project.DetectedLanguages!=null&&project.DetectedLanguages.Length>0)return;
            file=project.PathFor("ACappella.mp3");
            if(!File.Exists(file))return;
        }
        var scan=languageScan=new CancellationTokenSource();
        LanguageLabel(null,true);
        string[] result=null;
        try{result=await Task.Run(()=>Pipeline.ScanLanguages(file,scan.Token));}
        catch(OperationCanceledException){}
        catch(Exception ex){Debug.WriteLine(ex.Message);}
        finally{
            if(scan==languageScan){languageScan=null;if(!disposed)LanguageLabel(result);}
            scan.Dispose();
        }
    }
    void Options(string n,string values){
        var c=Choice(n);c.ItemsSource=values.Split('|');c.SelectedIndex=0;
    }
    void Bind(string n,Action action){
        Btn(n).Click+=delegate{try{action();}catch(Exception ex){Warn(ex.Message);}};
    }
    public KaraokePane(Window window,Func<Project,bool,Task> transfer){
        owner=window;send=transfer;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Maker.xaml"))View=(Grid)XamlReader.Load(stream);
        var makerHost=(ContentControl)owner.FindName("VideoMaker");
        makerHost.Content=View;
        makerHost.SizeChanged+=delegate{ArrangeMaker(makerHost);};
        openProject=(Button)owner.FindName("LoadProject");
        openProject.Click+=delegate{Open(Choose("Singlight projects|*.singlight"));};
        destination=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"Singlight");
        if(Directory.Exists(Preferences.Data.Destination))destination=Preferences.Data.Destination;
        Options("Language","Detect language|English|Hebrew|Spanish|French|German|Italian|Portuguese|Russian|Arabic|Japanese|Korean|Chinese|Hindi|Ukrainian|Dutch|Polish|Turkish");
        var readySound=(CheckBox)window.FindName("ReadySound");
        readySound.IsChecked=!Preferences.Data.MuteCompletion;
        readySound.Click+=delegate{
            Preferences.Data.MuteCompletion=readySound.IsChecked!=true;
            if(Preferences.Data.MuteCompletion)FinishTone.Stop();
            if(!Preferences.Save())Say("Ready sound changed for this session only.");
        };
        var harmonies=Get<CheckBox>("KeepHarmonies");
        harmonies.Click+=delegate{
            bool keep=harmonies.IsChecked==true;
            if(Song==null){
                Preferences.Data.SkipHarmonies=!keep;
                if(!Preferences.Save())Say("Harmony setting changed for this session only.");
                return;
            }
            if(CanChangeHarmony!=null&&!CanChangeHarmony()){
                harmonies.IsChecked=!Song.SkipHarmonies;
                Say("Finish recording or processing before switching harmonies.");return;
            }
            try{
                Stop();Song.SetHarmonies(keep);stale=true;
                Say(keep?"Sustained harmonies enabled.":"Clean instrumental selected. Previously exported files stay unchanged.");
                if(HarmonyChanged!=null)HarmonyChanged(Song);
            }catch(Exception ex){harmonies.IsChecked=!Song.SkipHarmonies;Warn(ex.Message);}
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
        Options("Resolution","Full HD 1080p|HD 720p");InitVideoColors();
        Bind("Choose",()=>Open(Choose("Audio files (MP3, WAV)|*.mp3;*.wav|MP3 audio|*.mp3|WAV audio|*.wav")));
        Bind("LyricsMenu",ShowLyricsMenu);
        Bind("Preview",()=>Play(path));

        Bind("Watch",()=>{
            if(Song!=null&&Song.Pending){
                if((Song.TranscriptPreview||Song.ReviewRequired)&&onlineLyrics&&recovery==null)Recover(Song);
                else Edit(true);
            }else PreviewSong();
        });
        Bind("Change",ChangeFolder);Bind("Edit",()=>Edit(Song!=null&&Song.Pending));
        Bind("Listen",()=>Play(Song.ForListening(Song.ACappella?"ACappella.mp3":"Instrumental.mp3")));
        Bind("OpenFolder",()=>Launch(Song.Folder));Bind("Go",Start);
        Btn("Send").Click+=async delegate{if(CanSend){Stop();await send(Song,false);}};
        View.PreviewDragOver+=(o,e)=>{e.Effects=!Busy&&active==null&&e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
        View.Drop+=(o,e)=>{
            if(Busy||active!=null)return;
            var files=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(files!=null&&files.Length==1)Open(files[0]);else Say("Drop one MP3, WAV or Singlight project here.");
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
        Get<CheckBox>("OwnSong").Click+=delegate{UpdateLink();};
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
        Get<Grid>("SetupCard").SizeChanged+=delegate{ArrangeSongOptions();};
        Label("Encouragement").RenderTransform=swipe;
        View.IsVisibleChanged+=delegate{if(!View.IsVisible)EndGlowPreview();};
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
        Say("Project ready. Your current session is still open. Open the new song from Projects when ready.");
    }
    void LinkNote(string text){Label("LinkNote").ToolTip=Label("LinkNote").Text=text;}
    void UpdateLink(){
        Show("Placeholder",address.Text.Length==0);
        var link=TrackLink.Parse(address.Text);
        bool creator=link!=null&&link.CreatorExport;
        bool confirm=active==null&&creator&&link.Site=="Mureka";
        var own=Get<CheckBox>("OwnSong");
        string target=confirm?link.Source:null;
        if((string)own.Tag!=target){own.IsChecked=false;own.Tag=target;}
        Show("OwnSong",confirm);
        Btn("Fetch").IsEnabled=!Busy&&(active!=null||link!=null||Searching)&&(!confirm||own.IsChecked==true);
        Btn("Fetch").Content=active!=null?"Cancel":Searching?"Search":creator?"Import my MP3":"Get MP3";
        if(active==null&&!Searching)LinkNote(confirm?"Export via murekadownloader.com.":creator?"For songs you created and may download. Import sends this link to murekadownloader.com.":address.Text.Length!=0&&link==null?"Use a single Spotify, YouTube, Suno or Mureka song link.":note);
    }
    public void Activate(){
        if(disposed||!rendered||!View.IsVisible||!owner.IsActive)return;
        owner.Dispatcher.BeginInvoke(DispatcherPriority.Background,(Action)(()=>{
            if(disposed||!View.IsVisible||!owner.IsActive)return;
            if(glowPreview)return;
            if(reviewPending){PreviewSong();return;}
            Detect();
        }));
    }
    bool MayDetect{get{return auto.IsChecked==true&&rendered&&!disposed&&!dialog&&!revealing&&!glowPreview&&owner.IsActive&&owner.WindowState!=WindowState.Minimized&&View.IsVisible&&View.IsEnabled&&!Busy&&active==null&&!playing;}}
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
        if(link==null){LinkNote("Copy a Spotify, YouTube, Suno or Mureka song link first.");return;}
        address.Text=link.Source;
        if(link.Site=="Suno"||link.Site=="YouTube"||(!link.CreatorExport&&auto.IsChecked==true))Begin(link,true);
    }
    // Only an explicit import may set up the verified helpers for the first time.
    internal static bool ImportNow(bool manual,bool configured){return manual||configured;}
    readonly Stopwatch waiting=new Stopwatch();
    CancellationTokenSource lyricRequest;
    Task<Singlight.LyricInput> sunoWords;
    byte[] importedCover;
    string sunoPage;
    bool removedSheet;
    void StopSunoLyrics(){
        var request=lyricRequest;lyricRequest=null;sunoWords=null;
        if(request!=null){request.Cancel();request.Dispose();}
    }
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
        if(t.CreatorExport&&!manual){
            if(!address.IsKeyboardFocused&&address.Text.Length==0)address.Text=t.Source;
            return;
        }
        if(t.Site=="Mureka"&&(!Yes("OwnSong")||(string)Get<CheckBox>("OwnSong").Tag!=t.Source))return;
        CancelRecovery();Stop();active=t;address.Text=t.Source;
        State();
        waiting.Restart();Show("HelpImport",false);Show("EnableDirect",false);
        ImportDetails(false);Loading(false);
        if(t.CreatorExport){
            if(t.Site=="Suno"){
                lyricRequest=new CancellationTokenSource(TimeSpan.FromSeconds(12));
                sunoWords=Singlight.SunoLyrics.Read(t,new System.Windows.Interop.WindowInteropHelper(owner).Handle,lyricRequest.Token,onlineLyrics&&(attached==null||path!=null));
            }
            OpenSite(t);
            return;
        }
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
            if(!disposed&&direct==cts){direct=null;Finish(file,true);if(path==file){
                videoSheet=link.LyricsText;
                if(link.Artwork!=null)Cover(null,link.Artwork);
            }}
        }catch(Exception e){
            if(disposed||direct!=cts)return;
            direct=null;
            if((cts.IsCancellationRequested||e is System.Net.WebException||e.Message.StartsWith("YouTube could not supply the audio."))&&NextProvider(link))return;
            Loading(false);Label("DirectTitle").Text="YouTube import paused";
            Label("DirectInfo").Text=cts.IsCancellationRequested?"The download timed out. Retry or choose a local MP3 or WAV.":e.Message;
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
        Label("DirectInfo").Text=reason+" Cancel to return to your song or choose a local MP3 or WAV.";
        LinkNote(reason);
    }
    async void OpenSite(TrackLink t){
        foreach(string name in new[]{"Home","Outside","BrowserMessage","BrowserSlot"})Show(name,true);
        Show("Outside",!t.CreatorExport);
        Label("Domain").Text=new Uri(t.Launch).Host;
        Label("BrowserMessage").Text="Opening "+t.Site+"...";
        Label("DirectTitle").Text="Preparing your MP3";
        Label("DirectInfo").Text=t.CreatorExport?"Connecting to Mureka Downloader…":"Getting audio…";
        Loading(true);LinkNote("Cancel to keep your previous song.");
#if PREVIEW
        if(simulated)return;
#endif
        try{
            Action<string> update=message=>{
                if(disposed||active!=t)return;
                Label("BrowserMessage").Text=message;
                if(t.CreatorExport){
                    Label("DirectInfo").Text=message;
                    if(message.StartsWith("Complete the export")){
                        Loading(false);waiting.Reset();Show("HelpImport",true);
                    }
                }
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
        if(active!=null&&active.CreatorExport)return;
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
        else if(offered.Count>1)LinkNote("Several MP3s found. Cancel and use Choose audio to pick the correct song.");
    }
    async void FinishConverted(TrackLink t,string file,bool createdHere=true){
        if(t.Site=="Suno"&&sunoWords!=null){
            var lookup=sunoWords;
            if(!lookup.IsCompleted){
                Label("DirectInfo").Text="Reading song details from Suno…";
                // Artwork can finish before the public lyric sheet expands.
                await Task.WhenAny(lookup,Task.Delay(12000));
            }
            if(disposed||active!=t||lookup!=sunoWords)return;
            Finish(file,createdHere,lookup.Status==TaskStatus.RanToCompletion?lookup.Result:null);
            return;
        }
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
        if(valid&&active!=null&&active.Site=="Suno")FinishConverted(active,file,false);
        else if(valid)Finish(file);else LinkNote("That file failed the MP3 check. Choose another MP3.");
    }
    void Finish(string file,bool createdHere=false,Singlight.LyricInput lyrics=null){
        bool checkedSuno=sunoWords!=null&&onlineLyrics;
        bool fromSuno=active!=null&&active.Site=="Suno";
        var tPage=fromSuno?active.Source:null;
        var songCover=fromSuno?active.Artwork:null;
        StopSunoLyrics();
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
                if(fromSuno){
                    address.Clear();
                    var tagged=Singlight.SunoLyrics.TaggedSong(file);
                    sunoPage=tagged??tPage;
                    if(tagged!=null&&!Singlight.SunoLyrics.Page(tagged,tPage))lyrics=null;
                }
                if(songCover!=null){importedCover=songCover;Cover(null,songCover);}
                if(lyrics!=null&&attached==null)Attach(lyrics);
                Say(lyrics!=null&&attached==lyrics?"Audio and Suno lyrics ready. Create live lyrics to sync them.":
                    checkedSuno&&attached==null?"Audio ready. Create live lyrics to retry Suno, or paste your lyrics.":
                    "Audio ready. Create live lyrics to start singing.");
            }
        }
        else Say("Import cancelled. Your previous song and settings are unchanged.");
    }
    // The bar allocates fixed spans to very different operations. Estimate
    // the time for each pass independently and sum the outstanding work.
    internal sealed class CreationEstimate {
        enum Pass { Separation, Backing, Transcript, Review, Words }
        readonly bool fresh,video,imported,web;
        readonly string[] keys;
        readonly double[] rates,budget=new double[5],samples=new double[5];
        int stage=-1,percent,last,shown;
        double length,started,updated,deadline=-1,reserve;
        bool rendering,finishing,downloading,retried;
        public CreationEstimate(bool analyze,bool export,int quality=0,bool lrc=false,bool online=false,
                System.Collections.Generic.Dictionary<string,double> history=null){
            fresh=analyze;video=export;imported=lrc;web=online&&!lrc;
            keys=new[]{"separate"+quality,"backing","transcript",web?"reviewOnline":lrc?"reviewImported":"review","words"};
            // Seconds per second of audio until this PC has completed a song.
            rates=new[]{quality==2 ? .27 : quality==1 ? .14 : .07, .03, .31, web ? .05 : .008, .018};
            if(history!=null)for(int i=0;i<rates.Length;i++){
                double learned;
                if(history.TryGetValue(keys[i],out learned)&&learned>0&&learned<30)rates[i]=learned;
            }
        }
        void Initialize(double duration){
            length=duration;
            for(int i=0;i<rates.Length;i++)budget[i]=1+length*rates[i];
            if(imported)budget[(int)Pass.Transcript]=0;
            if(length>1200)budget[(int)Pass.Words]=0;
            if(web)budget[(int)Pass.Review]+=5;
        }
        void CompletePass(double now){
            if(stage<0||retried||downloading||length<30||now<=started)return;
            double elapsed=now-started;
            if(elapsed<1||elapsed>Math.Max(90,budget[stage]*6))return;
            samples[stage]=elapsed/length;
        }
        internal void Learn(Preferences prefs){
            if(!finishing||!fresh||rendering)return;
            if(prefs.ConversionRates==null)prefs.ConversionRates=new System.Collections.Generic.Dictionary<string,double>();
            for(int i=0;i<samples.Length;i++){
                if(samples[i]<=0)continue;
                double prior;
                if(!prefs.ConversionRates.TryGetValue(keys[i],out prior)||!(prior>0&&prior<30))prior=samples[i];
                // Limit the influence of unusually busy or quiet conversions.
                double measured=Math.Max(prior*.5,Math.Min(prior*2,samples[i]));
                prefs.ConversionRates[keys[i]]=.65*prior+.35*measured;
            }
        }
        public void Report(int value,bool encoding,double now,double duration=0,int pc=-1,bool download=false){
            if(encoding&&!rendering){
                rendering=true;finishing=false;last=shown=0;started=now;deadline=-1;reserve=0;
            }
            if(rendering){
                if(!encoding||value<last)return;
                last=value;finishing=value>=99;
                if(value>1&&now-started>=1.5)deadline=now+(now-started)*(99-value)/value;
                updated=now;return;
            }
            if(!fresh||finishing||value<3)return;
            last=Math.Max(value,last);
            if(length==0&&duration>0&&duration<=7200)Initialize(duration);
            if(value>=79&&!video){
                CompletePass(now);finishing=true;downloading=false;return;
            }
            if(length==0)return;
            if(download){downloading=true;return;}
            if(downloading){retried=true;downloading=false;deadline=now+reserve;shown=0;}
            int next=(int)(value<57?Pass.Separation:value<59?Pass.Backing:value<76?Pass.Transcript:
                value==78&&(pc>=0||stage==(int)Pass.Words)?Pass.Words:Pass.Review);
            if(next<stage)return;
            if(next!=stage){
                CompletePass(now);
                stage=next;started=updated=now;percent=0;retried=false;
                reserve=budget.Skip(stage+1).Sum()+(video?length*.45:0);
                deadline=now+budget[stage]+reserve;
                return;
            }
            if(pc<0)return;
            if(pc<percent){
                // A fallback worker has restarted a pass. Discard its old rate.
                if(pc!=0&&pc+10>=percent)return;
                started=updated=now;percent=0;retried=true;deadline=now+budget[stage]+reserve;
            }
            if(pc<=percent||pc>100)return;
            percent=pc;
            double elapsed=now-started;
            if(elapsed<1.5||pc<4)return;
            double measured=elapsed*100/pc;
            double confidence=Math.Min(1,pc/30.0);
            double total=budget[stage]*(1-confidence)+measured*confidence;
            double target=now+reserve+total*(1-pc/100.0);
            // Smooth the expected finish time, not the countdown. Reports are
            // irregular, so an event burst must not count as many seconds.
            double weight=1-Math.Exp(-(now-updated)/6);
            deadline+=weight*(target-deadline);
            updated=now;
        }
        public string TimeLeft(double now){
            if(finishing)return "Finishing up…";
            if(downloading)return "Downloading timing…";
            if(!fresh&&!rendering)return "Preparing lyrics…";
            if(deadline<0)return "Estimating time…";
            double left=Math.Max(reserve,deadline-now);
            if(rendering&&now-updated>40)return "Updating estimate…";
            if(!rendering&&now>=deadline-reserve&&now-updated>8){
                if(stage==(int)Pass.Transcript)return "Transcribing…";
                if(stage==(int)Pass.Separation)return "Separating vocals…";
                if(stage==(int)Pass.Backing)return "Saving audio…";
                return "Checking lyrics…";
            }
            if(left<3)return rendering?"Finishing video…":"Matching lyrics…";
            int unit=left>300?30:left>60?15:5;
            int rounded=unit*(int)(unit==5?Math.Ceiling(left/unit):Math.Floor(left/unit+.5));
            // Do not bounce back up a bucket for a small correction.
            if(shown==0||rounded<shown||left>shown+Math.Max(5,shown*.08))shown=rounded;
            string time=shown<60?shown+" sec":shown%60==0?(shown/60)+" min":(shown/60)+"m "+(shown%60)+"s";
            return "About "+time+" left";
        }
        public string Message(){
            if(finishing||(rendering&&last>=85))return "Almost there. It’ll be ready soon.";
            if(rendering)return last<50?"Your video is taking shape.":"You’re past the halfway mark!";
            if(last>=58)return "Getting your lyrics ready to sing.";
            if(last>=3)return "Bringing out the music in your song.";
            return "Getting your song ready…";
        }
    }
    CreationEstimate estimate;
    readonly TranslateTransform swipe=new TranslateTransform();
    double messageStart;
    bool swipingOut;
    string shownPhase;
    int interlude;
    void SwipeMessage(double now){
        if(estimate==null||!Busy||task.IsCancellationRequested)return;
        var text=Label("Encouragement");
        string phase=estimate.Message();
        if(swipingOut)return;
        if(shownPhase==null){EnterMessage(now,phase);return;}
        if(now-messageStart<(phase==shownPhase?7.5:4.2))return;
        if(!SystemParameters.ClientAreaAnimation){EnterMessage(now,phase);return;}
        swipingOut=true;
        var exit=Travel(0,MessageTravel,MessageExitSeconds);
        var current=estimate;
        exit.Completed+=delegate{
            if(estimate!=current||!Busy||task.IsCancellationRequested||disposed)return;
            EnterMessage(lightTime.Elapsed.TotalSeconds,current.Message());
        };
        text.BeginAnimation(UIElement.OpacityProperty,Travel(1,0,MessageExitSeconds));
        swipe.BeginAnimation(TranslateTransform.XProperty,exit);
    }
    // Bound the speed on wide monitors. Both clocks run on WPF's animation
    // timeline, independently of the progress callbacks and the glow timer.
    const double MessageTravel=96,MessageEnterSeconds=1.28,MessageExitSeconds=1.12;
    void ResetMessage(){
        swipe.BeginAnimation(TranslateTransform.XProperty,null);
        Label("Encouragement").BeginAnimation(UIElement.OpacityProperty,null);
    }
    static DoubleAnimation Travel(double from,double to,double duration){
        return new DoubleAnimation(from,to,TimeSpan.FromSeconds(duration)){
            EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}
        };
    }
    void EnterMessage(double now,string phase){
        var text=Label("Encouragement");
        bool alternate=phase==shownPhase&&text.Text==phase;
        text.Text=alternate?(interlude++%2==0?"A good time to warm up your voice.":"Take a breath. Your turn is coming."):phase;
        shownPhase=phase;messageStart=now;swipingOut=false;
        if(!SystemParameters.ClientAreaAnimation){ResetMessage();return;}
        text.BeginAnimation(UIElement.OpacityProperty,Travel(0,1,MessageEnterSeconds));
        swipe.BeginAnimation(TranslateTransform.XProperty,Travel(-MessageTravel,0,MessageEnterSeconds));
    }
    void UpdateEstimate(){
        if(estimate==null||!Busy||task.IsCancellationRequested)return;
        Label("TimeLeft").Text=estimate.TimeLeft(lightTime.Elapsed.TotalSeconds);
    }
    void CreationProgress(int value,string message,bool encoding,double duration=0,int percent=-1,bool download=false){
        estimate.Report(value,encoding,lightTime.Elapsed.TotalSeconds,duration,percent,download);
        SwipeMessage(lightTime.Elapsed.TotalSeconds);
        UpdateEstimate();
        int start=encoding&&Song==null?80:0;
        Progress(encoding?start+(100-start)*value/100:value,message);
    }
    void Progress(int percent,string text){Get<ProgressBar>("Progress").Value=percent;Say(text);}
    void Warn(string text){Say(text);if(View.IsVisible)MessageBox.Show(owner,text,"Singlight Studio",MessageBoxButton.OK,MessageBoxImage.Information);}
    internal Action BeforePlayback;
    internal bool Playing{get{return playing;}}
    internal void LeaveTab(){CloseColorPreview();}
    public void Stop(){CloseColorPreview();if(playing)Player.Stop();playing=false;Btn("Preview").Content="Preview";Btn("Listen").Content=Song!=null&&Song.ACappella?"A cappella":Song!=null&&Song.KeepVocals?"Full mix":"Backing MP3";}
    string playingPath;
    void Play(string file){
        if(playing&&playingPath==file){Stop();return;}
        Stop();if(BeforePlayback!=null)BeforePlayback();Player.Play(file);playing=true;playingPath=file;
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
            double a=.70*w*Math.Exp(-Math.Max(0,distance-90)/49);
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
    Color tint,skyGlow,haloTint;

    const double GlowPeriod=22;
    readonly TranslateTransform haloOffset=new TranslateTransform();
    double glowSeconds,lastGlowTick,lastSkyPaint;
    internal static Point GlowCenter(double seconds){
        double phase=seconds*(2*Math.PI/GlowPeriod);
        return new Point(.5+.41*Math.Cos(phase),.5+.41*Math.Sin(phase));
    }
    internal void PaintSky(double seconds){
        // Opposite lights follow one continuous orbit at constant intensity.
        spotCenter=GlowCenter(seconds);
        double cx=spotCenter.X,cy=spotCenter.Y;
        var ground=StudioColors.Get("Canvas").Color;
        for(int y=0;y<GH;y++){
            double dy=y/(double)GH-cy,other=dy+2*cy-1;
            double a=.58*Math.Exp(-4*dy*dy),b=.45*Math.Exp(-4*other*other);
            double p=a*Math.Exp(-4*cx*cx),q=b*Math.Exp(-4*(1-cx)*(1-cx));
            int r=(int)(65536*(ground.R+p*(tint.R-ground.R)+q*(skyGlow.R-ground.R)));
            int g=(int)(65536*(ground.G+p*(tint.G-ground.G)+q*(skyGlow.G-ground.G)));
            int blue=(int)(65536*(ground.B+p*(tint.B-ground.B)+q*(skyGlow.B-ground.B)));
            for(int x=0;x<GW;x+=16){
                double u=(x+16.0)/GW;
                double dx=u-cx,opposite=u+cx-1;
                p=a*Math.Exp(-4*dx*dx);q=b*Math.Exp(-4*opposite*opposite);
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
        // The previous frame may still be uploading. Never stall the UI
        // thread waiting for this decorative layer during a conversion.
        if(!sky.TryLock(Busy?new Duration(TimeSpan.Zero):Duration.Forever))return;
        try{
            Marshal.Copy(shades,0,sky.BackBuffer,shades.Length); // 32 bpp, one int per pixel
            sky.AddDirtyRect(new Int32Rect(0,0,GW,GH));
        }finally{sky.Unlock();}
    }
    void InitSky(Grid field){
        skyField=field;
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
    
    static double GlowLuma(Color c){return .2126*c.R+.7152*c.G+.0722*c.B;}
    static Color GlowTone(Color c,double target){
        double y=GlowLuma(c),edge=target>y?255:0;
        if(Math.Abs(y-target)<.5)return c;
        double f=Math.Min(1,(target-y)/(edge-y));
        return Color.FromRgb((byte)Math.Round(c.R+(edge-c.R)*f),
            (byte)Math.Round(c.G+(edge-c.G)*f),(byte)Math.Round(c.B+(edge-c.B)*f));
    }
    void MoveGlow(){
        if(glowPreview&&lightTime.Elapsed.TotalSeconds>=6){EndGlowPreview();return;}
        if(!lightTime.IsRunning||disposed||!View.IsVisible||owner.WindowState==WindowState.Minimized)return;
        double now=lightTime.Elapsed.TotalSeconds;
        SwipeMessage(now);
        // Don't jump across the screen after a slow conversion frame or minimize.
        glowSeconds+=Math.Min(.08,now-lastGlowTick);lastGlowTick=now;
        var halo=Get<System.Windows.Shapes.Rectangle>("DiscLight");
        var accent=StudioColors.Get("Accent").Color;
        var secondary=StudioColors.Get("Second").Color;
        double baseY=GlowLuma(StudioColors.Get("Canvas").Color);
        // Two nearly identical lights make the moving wash look stationary.
        // Separate their brightness while retaining the theme's hue.
        bool light=baseY>=128;
        double key=GlowLuma(accent);
        tint=GlowTone(accent,light?Math.Min(key,baseY-92):Math.Max(key,baseY+96));
        skyGlow=Math.Abs(GlowLuma(secondary)-GlowLuma(tint))<78?
            GlowTone(secondary,light?Math.Min(255,baseY+44):Math.Max(0,baseY-44)):secondary;
        var rim=GlowTone(accent,Math.Max(228,GlowLuma(accent)));
        if(halo.Fill==null||rim!=haloTint){
            haloTint=rim;
            halo.Fill=DiscBloom(rim);
        }
        // On software renderers, redrawing the whole window competes with
        // moving the label. Sample only the slow wash less often while it slides.
        bool moving=Busy&&estimate!=null&&SystemParameters.ClientAreaAnimation&&
            (swipingOut||now-messageStart<MessageEnterSeconds);
        bool software=RenderOptions.ProcessRenderMode==System.Windows.Interop.RenderMode.SoftwareOnly||
            (RenderCapability.Tier>>16)==0;
        if(!moving||!software||now-lastSkyPaint>=.10){
            SizeSky(false);PaintSky(glowSeconds);lastSkyPaint=now;
        }else spotCenter=GlowCenter(glowSeconds);
        spin.Angle=(glowSeconds*360/GlowPeriod)%360;
        haloOffset.X=24*(spotCenter.X-.5);
        haloOffset.Y=24*(spotCenter.Y-.5);
    }
    bool glowPreview;
    internal bool CanPreviewEffects{get{return !disposed&&!Busy&&!revealing&&!playing&&active==null&&!dialog;}}
    internal void PreviewGlow(){
        if(!CanPreviewEffects)return;
        glowPreview=true;
        RenderLight(true);
    }
    void EndGlowPreview(){
        if(!glowPreview)return;
        glowPreview=false;
        if(!Busy&&!disposed)RenderLight(false);
    }
    internal async Task PreviewTransition(){
        if(!CanPreviewEffects)return;
        EndGlowPreview();
        revealing=true;
        try{
            FinishTone.Play(true);
            await SongReveal.Play(owner,(Grid)owner.FindName("StudioSurface"),()=>Task.FromResult(true));
        }finally{revealing=false;}
    }
    void RenderLight(bool active){
        if(Busy)glowPreview=false;
        var field=(Grid)owner.FindName("MakerLight");
        var ring=Get<System.Windows.Shapes.Ellipse>("Orbit");
        motion.Stop();lightTime.Reset();
        bool creating=active&&Busy;
        Show("TimeLeft",creating);
        Show("MessageStrip",creating);Show("ProjectActions",!creating);
        shownPhase=null;interlude=0;swipingOut=false;
        ResetMessage();
        Label("Encouragement").Text="";
        if(!creating){estimate=null;Label("TimeLeft").Text="";}
        field.Opacity=active?1:0;
        Show("DiscLight",active);Show("Orbit",active);
        if(!active)return;
        InitSky(field);
        glowSeconds=lastGlowTick=0;lastSkyPaint=-1;
        var halo=Get<System.Windows.Shapes.Rectangle>("DiscLight");
        halo.RenderTransform=haloOffset;halo.Opacity=.84;
        ring.Stroke=StudioColors.Get("Accent");ring.RenderTransform=spin;
        motion.Interval=TimeSpan.FromMilliseconds(Busy?42:33);
        lightTime.Start();MoveGlow();motion.Start();
    }
    void ArrangeSongOptions(){
        var options=Get<System.Windows.Controls.Primitives.UniformGrid>("SongOptions");
        bool compact=Song!=null||Get<Grid>("SetupCard").ActualHeight<331;
        options.Columns=compact?2:1;
        options.Height=compact?82:Math.Min(198,168+Math.Max(0,Get<Grid>("SetupCard").ActualHeight-373)*.6);
    }
    void ArrangeMaker(ContentControl host){
        LayoutMaker(View,host.ActualWidth,host.ActualHeight,Busy);
    }
    // Size both stages from the same viewport. Only the card scales, so
    // the message strip keeps its own clock, travel distance and clearance.
    internal static void LayoutMaker(Grid view,double width,double height,bool busy){
        var rows=view.RowDefinitions;
        double available=Math.Max(460,height-view.Margin.Top-view.Margin.Bottom);
        double room=Math.Min(1,Math.Max(0,Math.Min((width-1180)/750,(available-686)/360)));
        double scale=1+.15*room;
        double inset=28+10*room;
        view.MaxWidth=(1040+100*room)*scale;
        view.MaxHeight=busy?available:(642+62*room)*scale;
        var card=(Grid)view.FindName("MakerPanel");
        var previous=card.LayoutTransform as ScaleTransform;
        if(previous==null||previous.ScaleX!=scale)card.LayoutTransform=new ScaleTransform(scale,scale);
        ((Border)view.FindName("FindSongBar")).Padding=new Thickness(inset,18+7*room,inset,13+5*room);
        ((Grid)view.FindName("Options")).Margin=new Thickness(inset,20+9*room,inset,20+9*room);
        ((Grid)view.FindName("SetupCard")).ColumnDefinitions[1].Width=new GridLength(40+14*room);
        ((Grid)view.FindName("SetupFields")).RowDefinitions[0].Height=new GridLength(38+6*room);
        ((Viewbox)view.FindName("MakerDisc")).MaxHeight=185+28*room;
        ((Border)view.FindName("FooterInset")).Padding=new Thickness(inset,16+6*room,inset,18+6*room);
        double panel=Math.Min((538+50*room)*scale,Math.Max(354,available-156));
        double above=Math.Max(0,Math.Min((available-panel)*.5,available-panel-156));
        rows[0].Height=new GridLength(busy?above:0);
        rows[1].Height=busy?new GridLength(panel):new GridLength(1,GridUnitType.Star);
        rows[2].Height=new GridLength(busy?available-panel-above:0);
    }
    void State(){
        bool has=Song!=null,web=active!=null,idle=!web&&!Busy;
        if(Busy||web){DismissSearch();CloseColorPreview();}
        Show("Options",!web&&!showingColors);Show("WebPane",web);Show("MakerFooter",!web);

        openProject.IsEnabled=address.IsEnabled=Btn("Paste").IsEnabled=idle;
        Get<Grid>("Options").IsEnabled=!Busy;
        Btn("Change").IsEnabled=idle&&!has;
        Show("FindSongBar",!Busy);
        Show("Change",!has&&!Busy);
        Get<ProgressBar>("Progress").Tag=SystemParameters.ClientAreaAnimation?"Animate":null;
        Show("Progress",Busy);
        Label("Destination").MaxWidth=has||Busy?470:360;
        Btn("Preview").IsEnabled=path!=null&&idle;
        Btn("Choose").Content=has?"Change song":"Choose audio";
        bool guided=has&&Song.Pending&&Song.TimingPreview!=null;
        bool transcript=guided&&Song.TranscriptPreview;
        bool opening=has&&!Song.Pending&&!OutputChange;
        Btn("Go").Content=Busy?"Cancel conversion":recovery!=null?"Cancel lookup":
            opening?"Open live lyrics":has&&Song.ReviewRequired?(onlineLyrics?"Retry lyrics":"Edit lyrics"):has&&Song.Pending&&!guided?(onlineLyrics?"Retry lyrics":"Edit lyrics"):"Create live lyrics";
        Btn("Go").IsEnabled=!web&&path!=null;
        Get<CheckBox>("KeepHarmonies").IsChecked=!(has?Song.SkipHarmonies:Preferences.Data.SkipHarmonies);
        Choice("Quality").IsEnabled=!has;Choice("Language").IsEnabled=!has;
        ArrangeMaker((ContentControl)owner.FindName("VideoMaker"));
        Show("SetupHelp",!has);
        Show("Preview",path!=null);
        Show("LyricsMenu",!has);
        ArrangeSongOptions();
        Show("LyricTitle",has);
        Show("Summary",has);ShowCleanup();
        foreach(var item in new[]{"Edit","Watch","Listen","OpenFolder"}){Show(item,has&&!web);Btn(item).IsEnabled=idle;}
        bool held=has&&Song.Pending,canReview=held&&Song.Draft.Exists(Singlight.Editor.Reviewable);
        if(held&&Song.ReviewRequired)Show("Watch",false);
        Btn("Watch").Content=transcript&&onlineLyrics&&recovery==null?"Check online":canReview?"Review draft":"Preview song";
        Btn("Watch").IsEnabled=idle&&has&&(!held||canReview||onlineLyrics&&Song.ReviewRequired);
        Show("Send",false);Btn("Send").IsEnabled=false;
        Label("Destination").ToolTip=Label("Destination").Text=web?Singlight.Downloads.Imports():has?Song.Folder:destination;
        Label("LyricTitle").Foreground=Studio.BrushFor(held&&!Busy?"Danger":"UiText");
        Label("LyricTitle").Text=held?(Busy||recovery!=null?"Checking lyrics...":Song.ReviewRequired?"Lyrics not matched":transcript?(Song.PartialTranscript?"Partial draft available.":"Detected words ready."):guided?"Estimated timing ready.":"Lyrics unconfirmed."):has?Song.Lines.Count+(Song.Lines.Count==1?" timed line":" timed lines"):"";
        if(has){
            Choice("Quality").SelectedIndex=Song.UsingUltra?2:Song.EnhancedRemoval||Song.VocalMode==1?1:0;
            if(!playing)Btn("Listen").Content=Song.ACappella?"A cappella":Song.KeepVocals?"Full mix":"Backing MP3";
            Label("SongTitle").Text=Song.Title;Label("Details").Text=Song.Artist+"   ·   "+Pipeline.Clock(Song.Duration);
            Label("Source").Text=Song.KeepVocals?"With vocals":path==Song.Original?"Original":"Instrumental";
            Label("Summary").Text=recovery!=null?(transcript?"Checking online. Preview or edit the detected words now to stop the lookup.":"Comparing online lyrics with your saved vocal timing."):held&&Song.VerificationIssue!=null?Song.VerificationIssue:guided?Song.Report:held?
                (Busy?"Checking the lyrics against your saved timing.":(Song.Report??"Lyrics could not be verified.")+"\n"+
                    (canReview?"Review the draft to correct the detected words.":"Choose Edit lyrics to add the words manually.")):
                Song.Report??"Edit lyrics to check timing and choose the singer for each line.";
        }
        Label("SongTitle").ToolTip=Label("SongTitle").Text;UpdateLink();
    }

    void Cover(string file,byte[] picture=null){
        var cover=Get<System.Windows.Shapes.Ellipse>("Cover");cover.Fill=null;
        try{
            if(picture==null&&!File.Exists(file))return;
            using(var f=picture!=null?(Stream)new MemoryStream(picture,false):File.OpenRead(file)){
                var art=new BitmapImage();art.BeginInit();art.CacheOption=BitmapCacheOption.OnLoad;
                art.StreamSource=f;art.DecodePixelWidth=300;art.EndInit();art.Freeze();
                cover.Fill=new ImageBrush(art){Stretch=Stretch.UniformToFill};
            }
        }catch{}
        finally{if(ArtworkChanged!=null)ArtworkChanged();}
    }
    Singlight.LyricInput attached;
    void Attach(Singlight.LyricInput input){
        attached=input;
        Btn("LyricsMenu").Content=input==null?"Lyrics  ▾":"Lyrics ✓  ▾";
        Btn("LyricsMenu").ToolTip=input==null?"Add an LRC file or paste lyrics":input.Description;
    }
    void ShowLyricsMenu(){
        if(Busy||active!=null||Song!=null)return;
        var button=Btn("LyricsMenu");
        var menu=new ContextMenu{FontSize=14,FontFamily=owner.FontFamily,PlacementTarget=button,
            Template=(ControlTemplate)owner.Resources["ProjectMenu"],
            Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        Action<string,Action> add=(title,run)=>{
            var item=new MenuItem{Header=title,Foreground=StudioColors.Get("UiText"),
                Template=(ControlTemplate)owner.Resources["CardOption"]};
            item.Click+=delegate{
                if(Busy||active!=null||Song!=null)return;
                dialog=true;
                try{run();}catch(Exception ex){Warn(ex.Message);}
                finally{dialog=false;}
            };
            menu.Items.Add(item);
        };
        if(attached!=null){
            var label=new TextBlock{Text=attached.Description,FontSize=12,MaxWidth=220,
                TextTrimming=TextTrimming.CharacterEllipsis,Foreground=StudioColors.Get("UiSubtle")};
            menu.Items.Add(new MenuItem{IsHitTestVisible=false,Focusable=false,
                Header=new Border{BorderThickness=new Thickness(0,0,0,1),BorderBrush=StudioColors.Get("Edge"),
                    Padding=new Thickness(0,0,0,8),Child=label},Template=(ControlTemplate)owner.Resources["CardOption"]});
        }
        add("Add LRC…",()=>{
            string file=Choose("Timed lyrics (*.lrc)|*.lrc");
            if(file==null)return;
            if(new FileInfo(file).Length>1024*1024)throw new IOException("Choose an LRC file smaller than 1 MB.");
            Attach(new Singlight.LyricInput(File.ReadAllText(file),Path.GetFileName(file)));
        });
        add("Paste lyrics…",PasteLyrics);
        if(attached!=null)add("Remove lyrics",()=>{removedSheet=true;Attach(null);});
        menu.IsOpen=true;
    }
    void PasteLyrics(){
        var form=new Window();
        var body=Studio.StudioDialog(form,owner,"Paste lyrics",530);
        Studio.DialogHeader(form,body).Children.Add(new TextBlock{Text=form.Title,FontSize=19,FontWeight=FontWeights.SemiBold});
        var field=new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Height=Math.Max(100,Math.Min(260,SystemParameters.WorkArea.Height-280)),FontSize=16,Padding=new Thickness(10),
            Background=StudioColors.Get("Inset"),Foreground=StudioColors.Get("UiText"),CaretBrush=StudioColors.Get("UiText"),
            BorderThickness=new Thickness(0),FocusVisualStyle=null,VerticalContentAlignment=VerticalAlignment.Top};
        System.Windows.Automation.AutomationProperties.SetName(field,"Song lyrics");
        field.TextChanged+=delegate{field.FlowDirection=LyricStage.Flow(field.Text);};
        if(attached!=null&&attached.FileName==null)field.Text=attached.Text;
        field.Loaded+=delegate{field.Focus();field.SelectAll();};
        body.Children.Add(new Border{CornerRadius=new CornerRadius(7),BorderThickness=new Thickness(1),
            BorderBrush=StudioColors.Get("Edge"),Background=field.Background,Padding=new Thickness(3),Child=field});
        var hint=new TextBlock{Text="One line per phrase. Include repeated verses and choruses. Singlight will match the words to your vocals.",
            TextWrapping=TextWrapping.Wrap,Foreground=StudioColors.Get("UiSubtle"),Margin=new Thickness(0,10,0,16)};
        body.Children.Add(hint);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var use=new Button{Content="Use lyrics",MinWidth=106,Height=35,Margin=new Thickness(8,0,0,0),IsDefault=true};
        use.Click+=delegate{
            try{Attach(new Singlight.LyricInput(field.Text,null));form.DialogResult=true;}
            catch(Exception ex){hint.Text=ex.Message;hint.Foreground=StudioColors.Get("Danger");field.Focus();}
        };
        actions.Children.Add(new Button{Content="Cancel",IsCancel=true,MinWidth=86,Height=35});
        actions.Children.Add(use);body.Children.Add(actions);form.ShowDialog();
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
            string format=Pipeline.InputFormat(full);
            if(!info.Exists||(!project&&format==null))throw new IOException("Choose an MP3, WAV or Song.singlight file.");
            var song=project?Project.Open(full):null;
            Singlight.Lyrics.ReviewLegacy(song);
            if(project||path!=null&&!SongKey.SameFile(path,full))Attach(null);
            sunoPage=null;removedSheet=false;
            CancelRecovery();Stop();videoSheet=null;download=null;importedCover=null;Song=song;reviewPending=false;stale=false;
            sequence=GetClipboardSequenceNumber();
            if(project)download=ImportedDownload.Restore(song);
            else PendingInput.ForgetFile(full);
            Get<CheckBox>("DeleteMP3").IsChecked=download!=null;
            if(project){
                path=Song.PathFor("Instrumental.mp3");
                if(Song.KeepVocals)Song.Original=path;else if((Song.Dual||Song.StoredOriginal)&&File.Exists(Song.Original))path=Song.Original;
                stale=!Song.HasVideos||info.LastWriteTimeUtc>File.GetLastWriteTimeUtc(Song.PathFor("Karaoke.mp4"));
                Choice("Resolution").SelectedIndex=Song.Height==720?1:0;
                RestorePalette(Song.Theme);
                Singlight.Identify.Remember(Song);Cover(Singlight.YouTube.ProjectCover(Song));
                Progress(0,Song.Pending?"Retry lyrics or choose Edit lyrics.":"Edit in Live lyrics, or open Record to sing or create a video.");
            }else{
                RestorePalette(Preferences.Data.VideoColors);
                Choice("Quality").SelectedIndex=Preferences.Data.UltraRemoval?2:Preferences.Data.EnhancedRemoval?1:0;
                path=full;importedCover=Singlight.SunoLyrics.CachedCover(full);Cover(null,importedCover);
                Label("SongTitle").Text=Path.GetFileNameWithoutExtension(path);
                Label("Details").Text=format.ToUpperInvariant()+"   ·   "+(info.Length/1048576.0).ToString("0.0")+" MB";
                Label("Source").Text=format.ToUpperInvariant();
                Progress(0,"Create live lyrics with three audio tracks.");
            }
            DetectLanguage(full,song);
            int detected=song==null?-1:MusicalKey.Valid(song.DetectedKey);
            string keySource=path;
            keyScan=detected>=0?Task.FromResult(detected):Task.Run(()=>MusicalKey.FromFile(keySource));
            if(song!=null&&song.Pending){
                bool available=Singlight.Lyrics.OfferTranscript(song);
                if(song.VerificationIssue!=null)Progress(0,song.VerificationIssue);
                else if(available)Progress(0,"Draft ready. Preview the words or open Edit lyrics.");
                else if(!onlineLyrics)Progress(0,"Online lookup is off. Choose Edit lyrics to add the words.");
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
                original.Artist=work.Artist;original.Title=work.Title;
                original.Lines=work.Lines;original.LyricSource=work.LyricSource;original.Draft=null;
                original.TimingPreview=null;original.TranscriptPreview=original.PartialTranscript=false;
                original.VerificationIssue=null;original.VocalReview=false;
                original.Report=work.Report;stale=true;
                Progress(0,"Lyrics recovered. Preview the song or open Live lyrics.");
            }else{
                if(work.TimingPreview!=null){
                    original.TimingPreview=work.TimingPreview;original.TranscriptPreview=work.TranscriptPreview;
                    original.PartialTranscript=work.PartialTranscript;original.WordAgreement=work.WordAgreement;original.OnlineSheets=work.OnlineSheets;
                }
                original.VerificationIssue=work.VerificationIssue;original.VocalReview=work.VocalReview;
                original.Report=work.Report;
                Progress(0,original.ReviewRequired?original.VerificationIssue??"Lyrics not matched.":original.TranscriptPreview?"Ready to sing with detected words.":
                    original.TimingPreview!=null?"Ready to sing with estimated timing.":"Draft retained. Choose Edit lyrics to review it.");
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
            using(var d=new Singlight.SongPreview(Song,guided?Song.TimingPreview:Song.Lines,false)){
                if(guided)d.Text=Song.TranscriptPreview?"Detected lyrics   /   Check the words before singing":"Estimated studio timing   /   Check this version before singing";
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
                    stale=true;Progress(0,"Lyrics saved. Open Live lyrics to sing.");State();
                }
            }
        }catch(Exception ex){Warn(ex.Message);}
        finally{dialog=false;SynchronizationContext.SetSynchronizationContext(ctx);}
    }
    public void Cancel(bool close){
        if(task==null)return;
        exiting|=close;task.Cancel();Btn("Go").IsEnabled=false;Say("Cancelling conversion...");
        ResetMessage();
        Label("TimeLeft").Text="Cancelling…";Label("Encouragement").Text="";
    }
    void Start(){StartRendering(false);}
    async void StartRendering(bool acceptPreview){
        if(revealing)return;
        if(Busy){Cancel(false);return;}
        if(path==null||active!=null)return;
        if(Song!=null&&!Song.Pending&&!OutputChange&&Song.Lines.Count>0){
            Stop();if(LiveOpen!=null)LiveOpen(Song.PathFor("Song.singlight"));return;
        }
        bool repackage=OutputChange;
        if(!acceptPreview&&Song!=null&&Song.ReviewRequired&&recovery==null){
            if(onlineLyrics)Recover(Song);else Edit(true);return;
        }
        bool readyDraft=!acceptPreview&&Song!=null&&Song.Pending&&Song.TimingPreview!=null;
        if(recovery!=null){CancelRecovery();Progress(0,"Lookup stopped. Your draft is unchanged.");State();return;}
        if(!acceptPreview&&!readyDraft&&Song!=null&&Song.Pending&&!onlineLyrics){Edit(true);return;}
        try{
            if(!Singlight.Setup.Ready())return;
            if(Song!=null){
                if(acceptPreview){Singlight.Lyrics.AcceptTimingPreview(Song);stale=true;}
                else if(readyDraft){
                    if(!Singlight.Lyrics.PrepareAutomatic(Song,false)&&!(onlineLyrics&&Singlight.Lyrics.KeepDraft(Song))){State();Edit(true);return;}
                    Singlight.AutoSync.Align(Song);stale=true;
                }
            }
        }catch(Exception ex){Warn(ex.Message);return;}
        Stop();
        bool analyze=Song==null,retry=!analyze&&Song.Pending,review=false,hq=Choice("Quality").SelectedIndex>=1;
        bool ultra=Choice("Quality").SelectedIndex==2;
        if(languageScan!=null){StopLanguageScan();LanguageLabel(null);}
        string lang=codes[Choice("Language").SelectedIndex],theme=SelectedVideoColors;
        int height=Choice("Resolution").SelectedIndex==0?1080:720;
        task=new CancellationTokenSource();var token=task.Token;
        estimate=new CreationEstimate(analyze,false,ultra?2:hq?1:0,lrc!=null||attached!=null&&attached.Timed,onlineLyrics&&attached==null,Preferences.Data.ConversionRates);
        State();RenderLight(true);CreationProgress(0,"Starting local processing...",false);
        string phase="Reading the recording";
        var job=new Pipeline{LanguagePreview=languagePreview,Cancel=token,Song=Song};
        job.DetailedReport=(n,m,percent,download)=>{
            double duration=job.Song==null?0:job.Song.Duration;
            owner.Dispatcher.BeginInvoke((Action)(()=>{
                if(task!=null&&task.Token==token&&!token.IsCancellationRequested){
                    phase=m;CreationProgress(n,m,false,duration,percent,download);
                }
            }));
        };
        job.Report=(n,m)=>job.DetailedReport(n,m,-1,false);
        job.SkipHarmonies=Get<CheckBox>("KeepHarmonies").IsChecked!=true;
        job.CreateLive=true;job.AcceptAutomaticLyrics=!review;
        job.SelectVersions(false,false,false);
        job.VideoSheet=videoSheet;job.WebCheck=onlineLyrics;job.Duets=detectDuets;
        if(analyze){job.Attachment=attached;if(Song==null)job.ImportedCover=importedCover;}
        bool success=false;
        try{
            // Tagged MP3s can be reopened without the original import session.
            // Never replace a manual sheet or silently invent words on a failed lookup.
            if(analyze&&onlineLyrics&&job.Attachment==null&&lrc==null&&!removedSheet){
                string source=sunoPage??Singlight.SunoLyrics.TaggedSong(path);
                if(source!=null){
                    var link=TrackLink.Parse(source);
                    CreationProgress(0,"Checking the song’s lyrics on Suno…",false);
                    using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
                        limit.CancelAfter(12000);
                        var lookup=Singlight.SunoLyrics.Read(link,new System.Windows.Interop.WindowInteropHelper(owner).Handle,limit.Token,true);
                        if(await Task.WhenAny(lookup,Task.Delay(12000,token))==lookup)job.Attachment=await lookup;
                        else limit.Cancel();
                    }
                    token.ThrowIfCancellationRequested();
                    if(job.ImportedCover==null)job.ImportedCover=link.Artwork;
                    if(job.Attachment!=null)Attach(job.Attachment);
                    else if(MessageBox.Show(owner,"Singlight couldn’t verify the full lyrics on Suno. Continue with automatic lyrics? They may be inaccurate. Choose No to retry or paste the lyrics yourself.",
                        "Suno lyrics",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes){
                        Progress(0,"Choose Lyrics to paste the words, or Create live lyrics to retry Suno.");
                        return;
                    }
                }
            }
            job.OriginalKey=Song==null?-1:MusicalKey.Valid(Song.OriginalKey);
            job.DetectedKey=keyScan==null?-1:await keyScan;
            token.ThrowIfCancellationRequested();
            if(job.Song!=null){job.Song.DetectedKey=job.DetectedKey;job.Song.OriginalKey=job.OriginalKey;}
            if(analyze){
                await Task.Run(()=>job.Separate(path,destination,hq,lang,lrc,theme,height,ultra));
            }
            token.ThrowIfCancellationRequested();
            await Task.Run(()=>{
                if(retry){
                    job.Report(60,"Checking online lyrics again...");
                    Singlight.Lyrics.Resolve(job.Song,token,videoSheet,message=>job.Report(60,message));
                    job.Song.Save();
                }
                token.ThrowIfCancellationRequested();
                if(job.Song.Pending&&(Singlight.Lyrics.PrepareAutomatic(job.Song,review)||onlineLyrics&&!review&&Singlight.Lyrics.KeepDraft(job.Song)))Singlight.AutoSync.Align(job.Song);
                if(repackage&&!job.Song.Pending){
                    token.ThrowIfCancellationRequested();
                    job.Report(1,"Preparing the selected outputs in a separate project");
                    job.CopyOutputs(job.Song,destination,hq,lang,theme,height,ultra);
                }
                job.Song.Save();
            });
            token.ThrowIfCancellationRequested();
            if(job.Song.Pending){
                stale=true;Progress(100,"Audio saved. "+(job.Song.VerificationIssue??"Choose Edit lyrics to add words."));
            }else if(job.Song.Lines.Count==0&&(job.Song.Draft==null||job.Song.Draft.Count==0)){
                stale=true;Progress(100,"Audio saved. Choose Edit lyrics to add words before opening Live lyrics.");
            }else{
                success=true;stale=true;
                if(analyze)estimate.Learn(Preferences.Data);
                Progress(100,job.Song.VocalReview?job.Song.Report:"Live project ready. Open Live lyrics to sing or change parts.");
            }
        }catch(OperationCanceledException){Progress(0,"Conversion cancelled. Your original recording is unchanged.");}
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
                Attach(null);
                Song=job.Song;LanguageLabel(Song.DetectedLanguages);if((Song.Dual||Song.StoredOriginal)&&File.Exists(Song.Original))path=Song.Original;Singlight.Identify.Remember(Song);Cover(Singlight.YouTube.ProjectCover(Song));
                if(!File.Exists(Song.PathFor("Song.singlight")))Say("Your work is still in memory. Close the file using the project folder and try again.");
            }
            task.Dispose();task=null;
            revealing=success&&analyze&&!exiting&&!disposed&&View.IsVisible&&RevealCreated!=null&&
                !job.Song.Pending&&job.Song.Lines.Count>0;
            // Keep the conversion artwork visible until the transition covers it.
            if(!revealing){RenderLight(false);State();}
        }
        if(exiting){exiting=false;owner.Close();return;}
        if(disposed||!success)return;
        var file=job.Song.PathFor("Song.singlight");
        Preferences.Data.RecentVideos=SongKey.Remember(Preferences.Data.RecentVideos,file);Preferences.Save();
        if(!Preferences.Data.MuteCompletion&&CompletedSound!=null)CompletedSound();
        if(revealing){
            try{await RevealCreated(file);}
            catch(Exception ex){if(!disposed)Warn("Your project is saved. Open it from Projects to try again.\n\n"+ex.Message);}
            finally{revealing=false;if(!disposed){RenderLight(false);State();}}
        }else if(LiveOpen!=null)LiveOpen(file);
    }
    public void Dispose(){
        StopSunoLyrics();
        disposed=true;StopLanguageScan();DismissSearch();CancelRecovery();motion.Stop();lightTime.Stop();timer.Stop();StopDirect();Stop();
        if(converter!=null)converter.Dispose();
    }
#if PREVIEW
    bool simulated;
    string fixture;
    internal async Task TestConversion(string mp3){
        
        destination=Environment.CurrentDirectory;
        Choice("Resolution").SelectedIndex=1;
        onlineLyrics=false;
        Open(mp3);
        lrc=Path.GetFullPath("test.lrc");
        File.WriteAllText(lrc,"[00:00.65]A little light in the room\n[00:03.20]A little rhythm in my shoes\n[00:06.00]Sing along tonight\n[00:09.50]Take it from the top");
        Start();
        if(!Busy)throw new Exception("Conversion did not start");
        if(!Label("TimeLeft").IsVisible||!Label("Encouragement").IsVisible)
            throw new Exception("Missing conversion estimate or encouragement");
        owner.UpdateLayout();
        var text=Label("Encouragement");var time=Label("TimeLeft");
        var footer=Get<Grid>("MakerFooter");
        if(Get<Grid>("MessageStrip").ClipToBounds||Math.Abs(swipe.X)>MessageTravel||
           (SystemParameters.ClientAreaAnimation&&(!swipe.HasAnimatedProperties||!text.HasAnimatedProperties)))
            throw new Exception("Expected a bounded conversion message slide and fade");
        var bottom=footer.TranslatePoint(new Point(0,footer.ActualHeight),View);
        var origin=text.TranslatePoint(new Point(),View);
        if(origin.Y<bottom.Y||origin.Y+text.ActualHeight>View.ActualHeight+1||
           time.TranslatePoint(new Point(time.ActualWidth,0),View).X>Btn("Go").TranslatePoint(new Point(),View).X||
           Get<Viewbox>("ProjectActions").IsVisible)throw new Exception("Creation message or time overlaps the controls");
        var timing=new CreationEstimate(true,true);
        timing.Report(4,false,3,180,2);timing.Report(22,false,30,180,36);
        if(!timing.TimeLeft(30).Contains("min")&&!timing.TimeLeft(30).Contains("m "))throw new Exception("Preparation estimate");
        timing.Report(0,true,125);timing.Report(1,true,130);timing.Report(50,true,160);
        if(timing.TimeLeft(160)!="About 35 sec left")throw new Exception("Encoding estimate");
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
        if(Label("TimeLeft").IsVisible||Label("Encouragement").IsVisible||swipe.X!=0||Label("Encouragement").Opacity!=1)
            throw new Exception("Conversion labels left visible");
        if(motion.IsEnabled||Get<FrameworkElement>("Orbit").Visibility!=Visibility.Collapsed||((Grid)owner.FindName("MakerLight")).Opacity!=0||Get<FrameworkElement>("DiscLight").Visibility!=Visibility.Collapsed)throw new Exception("Glow after completion");
        if(Busy||CanSend||Song==null||Song.Lines.Count==0||File.Exists(Song.PathFor("Karaoke.mp4")))
            throw new Exception("Failed conversion in maker. "+Label("Status").Text);
        Console.WriteLine("Maker prepared live lyrics with {0} timed lines",Song.Lines.Count);
    }
    internal async Task TestBrowser(){
        fixture=Path.Combine(Environment.CurrentDirectory,"BrowserCheck-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        File.Copy("check.mp3",Path.Combine(fixture,"sample.mp3"));
        File.WriteAllText(Path.Combine(fixture,"index.html"),"<html><body><a download='demo.mp3' href='sample.mp3'>MP3</a><script>document.querySelector('a').click()</script></body></html>");
        Begin(TrackLink.Parse("spotify:track:4uLU6hMCjMI75M1A2tKUQE"),true);
        // Cold WebView2 startup alone can take up to 18 seconds on a clean runner.
        for(int i=0;i<450&&active!=null;i++)await Task.Delay(100);
        if(active!=null){
            Console.WriteLine("Embedded browser status: "+Label("LinkNote").Text+" / "+Label("BrowserMessage").Text+" / "+Label("DirectInfo").Text);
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
        double cardLimit=View.MaxHeight;
        ReadOnce(13,()=>"spotify:track:4uLU6hMCjMI75M1A2tKUQE",()=>13);
        if(View.MaxHeight!=cardLimit)throw new Exception("MP3 import resized the workspace");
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
        if(path!=downloaded||!Btn("Go").IsEnabled||!Get<Grid>("Options").IsVisible)throw new Exception("Auto-load after download");
        address.Text="";simulated=false;
        Console.WriteLine("YouTube direct routing, Spotify clipboard, manual paste, MP3 loading and duplicate suppression passed.");
    }
#endif
 }
}
