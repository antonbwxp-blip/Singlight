using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace VoiceRoom {
 // Explorer owns its own cursor. The existing session observer owns this
 // short-lived swap so even an abrupt exit of the editor releases the arrow.
 internal static class TaskbarCursor {
    const uint Arrow=32512,Hand=32649;
    static System.Threading.EventWaitHandle active;
    static string Name(string id){return @"Local\SinglightTray-"+id;}
    internal static void Prepare(string id){
        try{active=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,Name(id));}
        catch(UnauthorizedAccessException){}
        catch(System.Threading.WaitHandleCannotBeOpenedException){}
    }
    internal static void Enable(bool on){
        if(active==null)return;
        if(on)active.Set();else active.Reset();
    }
    [StructLayout(LayoutKind.Sequential)]
    struct PointerInfo {
        internal int Size,Flags;
        internal IntPtr Cursor;
        internal System.Drawing.Point Point;
    }
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref PointerInfo info);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int owner);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,int kind);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,System.Text.StringBuilder text,int count);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr instance,IntPtr id);
    [DllImport("user32.dll")] static extern IntPtr CopyIcon(IntPtr icon);
    [DllImport("user32.dll")] internal static extern bool DestroyCursor(IntPtr cursor);
    [DllImport("user32.dll")] static extern bool SetSystemCursor(IntPtr cursor,uint role);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action,uint value,IntPtr data,uint flags);
    internal static bool IsTray(string name){
        return name=="Shell_TrayWnd"||name=="Shell_SecondaryTrayWnd";
    }
    internal static bool OnBar(System.Drawing.Point pt){
        var root=GetAncestor(WindowFromPoint(pt),2);
        if(root==IntPtr.Zero)return false;
        var name=new System.Text.StringBuilder(64);
        return GetClassName(root,name,name.Capacity)>0&&IsTray(name.ToString());
    }
    static IntPtr Stock(uint id){return LoadCursor(IntPtr.Zero,new IntPtr((int)id));}
    static uint Role(int pid){
        int owner;
        if(GetWindowThreadProcessId(GetForegroundWindow(),out owner)==0||owner!=pid)return 0;
        var info=new PointerInfo{Size=Marshal.SizeOf(typeof(PointerInfo))};
        if(!GetCursorInfo(ref info)||info.Flags!=1||info.Cursor==IntPtr.Zero||
            (GetAsyncKeyState(1)&0x8000)!=0||(GetAsyncKeyState(2)&0x8000)!=0||!OnBar(info.Point))return 0;
        return info.Cursor==Stock(Arrow)?Arrow:info.Cursor==Stock(Hand)?Hand:0;
    }
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern IntPtr CreateIconFromResourceEx(
        byte[] bits,uint length,bool icon,uint version,int width,int height,uint flags);
    // The Forms stream constructor reduces this multi-size CUR to a black
    // mask. RT_CURSOR uses the original BGRA bitmap prefixed by its hotspot.
    internal static IntPtr LoadHand(int size,string name="Claw.cur"){
        using(var stream=HellscapeCursor.Artwork(name))
        using(var reader=new BinaryReader(stream)){
            if(reader.ReadUInt16()!=0||reader.ReadUInt16()!=2)return IntPtr.Zero;
            int count=reader.ReadUInt16(),best=-1,distance=int.MaxValue;
            for(int i=0;i<count;i++){
                stream.Position=6+16*i;
                int width=reader.ReadByte();
                int delta=Math.Abs((width==0?256:width)-size);
                if(delta<=distance){best=i;distance=delta;}
            }
            if(best<0)return IntPtr.Zero;
            stream.Position=6+16*best+4;
            var hotspot=reader.ReadBytes(4);
            int length=reader.ReadInt32(),offset=reader.ReadInt32();
            if(length<40||offset<0||length>stream.Length-offset)return IntPtr.Zero;
            stream.Position=offset;
            var bits=new byte[4+length];
            hotspot.CopyTo(bits,0);
            if(reader.Read(bits,4,length)!=length)return IntPtr.Zero;
            return CreateIconFromResourceEx(bits,(uint)bits.Length,false,0x30000,size,size,0);
        }
    }
    // Only pass private copies to SetSystemCursor. It consumes the handle.
    // Preserve the user's actual cursor, including a custom pointer theme.
    sealed class Swap:IDisposable {
        IntPtr prior,claw;
        uint current;
        internal void Set(uint role){
            if(role==current)return;
            if(prior!=IntPtr.Zero){
                if(!SetSystemCursor(prior,current))SystemParametersInfo(0x0057,0,IntPtr.Zero,0);
                prior=IntPtr.Zero;current=0;
            }
            if(role==0)return;
            if(claw==IntPtr.Zero)claw=LoadHand(GetSystemMetrics(13)); // SM_CXCURSOR
            if(claw==IntPtr.Zero)return;
            var saved=CopyIcon(Stock(role));
            if(saved==IntPtr.Zero)return;
            var copy=CopyIcon(claw);
            if(copy==IntPtr.Zero||!SetSystemCursor(copy,role)){DestroyCursor(saved);return;}
            prior=saved;current=role;
        }
        public void Dispose(){
            Set(0);
            if(claw!=IntPtr.Zero){DestroyCursor(claw);claw=IntPtr.Zero;}
        }
    }
    internal static void Watch(int pid,IntPtr process,string id){
        using(var signal=System.Threading.EventWaitHandle.OpenExisting(Name(id)))
        using(var ended=new System.Threading.ManualResetEvent(false))
        using(var swap=new Swap()){
            ended.SafeWaitHandle=new Microsoft.Win32.SafeHandles.SafeWaitHandle(process,false);
            var wait=new System.Threading.WaitHandle[]{ended,signal};
            while(System.Threading.WaitHandle.WaitAny(wait)==1){
                do {
                    swap.Set(Role(pid));
                    if(ended.WaitOne(15))return;
                }while(signal.WaitOne(0));
                swap.Set(0);
            }
        }
    }
 }
 // A routed query lets editing, resizing, dragging and the colour picker
 // keep their own cursors. The tray extension runs only while active.
 internal static class HellscapeCursor {
    static Cursor pointer,link;
    static bool installed,enabled,failed,foreground;
    // Both WPF and the taskbar use the same ember tones. Retain the dark
    // shading and roll off the gold highlights without dimming the outline.
    internal static Stream Artwork(string name){
        byte[] data;
        using(var stream=typeof(HellscapeCursor).Assembly.GetManifestResourceStream(name))
        using(var input=new BinaryReader(stream))data=input.ReadBytes((int)stream.Length);
        int count=BitConverter.ToUInt16(data,4);
        for(int i=0;i<count;i++){
            int entry=6+16*i,offset=BitConverter.ToInt32(data,entry+12);
            int width=data[entry],height=data[entry+1];
            // Embedded 32-bit DIBs only. Leave the hotspot, alpha and AND mask intact.
            if(BitConverter.ToInt32(data,offset)!=40||BitConverter.ToUInt16(data,offset+14)!=32)continue;
            int first=offset+40,end=first+width*height*4;
            for(int p=first;p<end;p+=4){
                if(data[p+3]==0)continue;
                double heat=data[p+2]/255.0;
                double gain=1-.22*heat;
                data[p]=(byte)Math.Round(data[p]*gain);
                data[p+1]=(byte)Math.Round(data[p+1]*(gain-.09*heat));
                data[p+2]=(byte)Math.Round(data[p+2]*gain);
            }
        }
        return new MemoryStream(data,false);
    }
    static Cursor Load(string name){
        using(var stream=Artwork(name))
            return new Cursor(stream,true);
    }
    internal static void Refresh(){
        bool on=Preferences.Data.Hellscape&&!SystemParameters.HighContrast;
        if(on==enabled||failed)return;
        if(on&&!installed){
            try{
                pointer=Load("Claw.cur");
                link=Load("ClawLink.cur");
            }catch(Exception ex){
                if(ex is OutOfMemoryException)throw;
                if(pointer!=null)pointer.Dispose();
                failed=true;
                System.Diagnostics.Trace.WriteLine("Using standard cursors: "+ex.Message);
                return;
            }
            var handler=new QueryCursorEventHandler(Query);
            foreach(var type in new[]{typeof(Window),typeof(Popup),typeof(ContextMenu)})
                EventManager.RegisterClassHandler(type,Mouse.QueryCursorEvent,handler,true);
            installed=true;
        }
        enabled=on;
        TaskbarCursor.Enable(enabled&&foreground);
        Mouse.UpdateCursor();
    }
    // WindowChrome delegates the title and border pixels to Windows.
    // Answer only cursor queries for our own frame. Leave hit testing,
    // capture, resize drags and the desktop cursor scheme alone.
    internal static void HookFrame(Window window){
        window.Activated+=delegate{foreground=true;TaskbarCursor.Enable(enabled);};
        window.Deactivated+=delegate{foreground=false;TaskbarCursor.Enable(false);};
        window.Closed+=delegate{foreground=false;TaskbarCursor.Enable(false);};
        Action attach=()=>{
            var source=System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(window).Handle);
            if(source!=null)source.AddHook(FrameCursor);
        };
        if(new System.Windows.Interop.WindowInteropHelper(window).Handle!=IntPtr.Zero)attach();
        else window.SourceInitialized+=delegate{attach();};
    }
    internal static bool FrameHit(int hit){
        return hit==2||hit==3||hit==8||hit==9||(hit>=10&&hit<=18)||hit==20||hit==21;
    }
    static IntPtr FrameCursor(IntPtr window,int message,IntPtr target,IntPtr detail,ref bool handled){
        if(message==0x20&&enabled&&window==target&&FrameHit((int)(detail.ToInt64()&65535))&&
            Mouse.OverrideCursor==null&&Mouse.Captured==null&&!SystemParameters.HighContrast&&Mouse.SetCursor(pointer)){
            handled=true;return new IntPtr(1);
        }
        return IntPtr.Zero;
    }
    static void Query(object sender,QueryCursorEventArgs e){
        if(!enabled||Mouse.OverrideCursor!=null)return;
        if(e.Cursor==Cursors.Hand)e.Cursor=link;
        else if(e.Cursor==Cursors.Arrow||e.Cursor==null)e.Cursor=pointer;
        else return;
        e.Handled=true;
    }
 }
 internal sealed class Snapshot {
    public Effects Fx;
    public int Noise=68,Voice=100,Music=65,Delay;
    public bool Enabled=true;
    public string Name;
 }
 // This record stays in the local user profile, never in Song.singlight.
 internal sealed class PendingInput {
    public string Folder,Hash,Source,Id;
    public long Bytes,Created,Written;
    static string FilePath{
        get{
#if PREVIEW || VERIFYAUDIO || PARTCHECK
            return Path.Combine(Environment.CurrentDirectory,"download-list-test.json");
#else
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Singlight Studio","download-list.json");
#endif
        }
    }
    internal static PendingInput[] Read(){
        try{
            if(File.Exists(FilePath)&&new FileInfo(FilePath).Length<256*1024)
                return Singlight.Studio.Json().Deserialize<PendingInput[]>(File.ReadAllText(FilePath))??new PendingInput[0];
        }catch(Exception){}
        return new PendingInput[0];
    }
    internal static void Save(IEnumerable<PendingInput> entries){
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            Singlight.SafeFiles.Write(FilePath,Singlight.Studio.Json().Serialize(entries.Take(64).ToArray()));
        }catch(Exception){} // No cleanup on a later session without a valid local record.
    }
    internal static void ForgetFile(string file){
        var entries=Read();
        var keep=entries.Where(x=>x!=null&&!String.Equals(x.Source,file,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(entries.Length!=keep.Length)Save(keep);
    }
    internal static void ForgetFolder(string folder){
        var entries=Read();
        var keep=entries.Where(x=>x!=null&&!String.Equals(x.Folder,folder,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(entries.Length!=keep.Length)Save(keep);
    }
 }
 internal sealed class Preferences {
    public string Destination,AudioFolder,DataRoot;
    public Dictionary<string,int> SingingKeys=new Dictionary<string,int>();
    static string KeyId(string path){return Path.GetFullPath(path).ToUpperInvariant();}
    internal int? SingingKey(string path){
        int key;
        return SingingKeys!=null&&SingingKeys.TryGetValue(KeyId(path),out key)&&key==SongKey.Clamp(key)?(int?)key:null;
    }
    internal void RememberKey(string path,int key){
        if(SingingKeys==null)SingingKeys=new Dictionary<string,int>();
        SingingKeys[KeyId(path)]=SongKey.Clamp(key);
    }
    // This preference belongs to the current Windows user. A portable copy
    // on another PC continues to use that PC's folders.
    internal static string DataPath(string name,string fallback){
        string folder=Data.DataRoot;
        if(String.IsNullOrEmpty(folder)||!System.Text.RegularExpressions.Regex.IsMatch(folder,@"^[A-Za-z]:\\")||!Directory.Exists(folder))return fallback;
        string path=Path.Combine(folder,name);
        if(!Directory.Exists(path))return fallback;
        return path;
    }
    public int ProjectCardSize=244;
    public int RecentHeight,SessionWidth=292;
    // Preserve the existing settings keys. RecordVolume is for headphone
    // monitoring and LiveVolume is the shared preview level across tabs.
    public double RecordVolume=85,LiveVolume=68;
    public bool MasterMix=true;
    public bool VocalStudioHidden,HideCueBall,MuteBetweenLyrics,DisableAutoBestTake;
    // Retain the original serialized key so existing opt-outs survive the update.
    public bool VocalCueBeta=true;
    public bool PlayOnWaveClick;
    public bool HideVideoBranding;
    public int ExportVideoStyle,ExportVideoHeight=1080,ExportVideoFps=30,ExportVideoSound=-1,ExportMovieSound=-1;
    public string VideoFolder;
    // Only remember explicit overrides. A different song starts in its own Record key.
    public Dictionary<string,int> VideoKeys=new Dictionary<string,int>();
    internal int VideoKey(string folder,int current){
        int key;
        return VideoKeys!=null&&VideoKeys.TryGetValue(KeyId(folder),out key)&&key==SongKey.Clamp(key)?key:current;
    }
    internal void RememberVideoKey(string folder,int key,int current){
        if(VideoKeys==null)VideoKeys=new Dictionary<string,int>();
        if(key==current)VideoKeys.Remove(KeyId(folder));
        else VideoKeys[KeyId(folder)]=SongKey.Clamp(key);
    }
    internal string VideoDestination(string folder){
        return Directory.Exists(VideoFolder)?VideoFolder:folder;
    }
    // Local processing seconds per second of audio, without song metadata.
    public Dictionary<string,double> ConversionRates=new Dictionary<string,double>();
    public bool ShowWordLane=true;
    public int LetterOutlinePercent=100;
    public double CueBallPercent=100,PentagramPercent=100;
    // Builds that shared the slider stored zero until the first star adjustment.
    internal double StarSize{get{return PentagramPercent>0?Math.Max(25,Math.Min(150,PentagramPercent)):100;}}
    // New preference keys keep the previous local tuning from being applied twice.
    public int ShakeAmountPercent=100,ShakeRatePercent=100,EarthquakePercent=60;
    public int LineSpacingPercent=100;
    public bool OuterGlow;
    public string LyricFont="";
    // An empty selection means use the song font. Only an unset preference
    // inherits the current font or the default for the Hellscape show.
    public string HellscapeFont;
    internal string ActiveLyricFont{
        get{return Hellscape?(HellscapeFont??(string.IsNullOrEmpty(LyricFont)?"Grenze Gotisch":LyricFont)):LyricFont;}
        set{if(Hellscape)HellscapeFont=value;else LyricFont=value;}
    }
    public string LyricEffect="Liquid Light";
    public string MusicBackground="Silk Waves";
    public List<string> DisabledShows=new List<string>();
    public bool HideRoomTV,HideSummerFilm;
    public bool DayLampOff,NightLampOff;
    internal bool RoomLampOff{
        get{return NightRoom?NightLampOff:DayLampOff;}
        set{if(NightRoom)NightLampOff=value;else DayLampOff=value;}
    }
    public bool SceneArtwork,HideStudioArtwork,HideSceneRoad,HideOrbitStars;
    public bool HideHellscape;
    string BasisOf(string name){
        string basis;
        return ThemeBases!=null&&name!=null&&ThemeBases.TryGetValue(name,out basis)?basis:name;
    }
    internal string ThemeBasis{get{return BasisOf(Appearance);}}
    internal bool ThemeVisible(string name){
        return !HideHellscape||ConcertScene.Index(BasisOf(name))!=ConcertScene.Hellscape;
    }
    internal bool RoomTheme{get{return StudioColors.IsRoom(ThemeBasis);}}
    internal bool NightRoom{get{return ThemeBasis==StudioColors.NightRoom;}}
    internal bool RoomShow{get{return RoomTheme&&(DisabledShows==null||!DisabledShows.Contains(Appearance));}}
    internal int ThemeScene{get{
        int scene=ConcertScene.Index(ThemeBasis);
        return HideHellscape&&scene==ConcertScene.Hellscape?0:scene;
    }}
    internal int ActiveScene{get{return DisabledShows!=null&&DisabledShows.Contains(Appearance)?0:ThemeScene;}}
    internal bool Hellscape{get{return ActiveScene==ConcertScene.Hellscape;}}
    internal string ActiveEffect{get{return ConcertScene.LyricEffect(ActiveScene)??LyricEffect;}}
    internal void SetThemeShow(bool enabled){
        if(ThemeScene==0&&!RoomTheme)return;
        if(DisabledShows==null)DisabledShows=new List<string>();
        DisabledShows.Remove(Appearance);
        if(!enabled)DisabledShows.Add(Appearance);
    }
    // Only explicit selections travel between scenes. Each signature effect
    // starts enabled on its own scene until the user switches it off there.
    internal string ActiveOverlays(){
        // Keep the shared selection intact while the tower is on screen.
        if(Hellscape)return (MusicBackdrop.Parse(MusicBackground)&MusicBackdrop.Parse(MusicBackdrop.EchoRings))!=0?MusicBackdrop.EchoRings:"Off";
        if(ConcertScene.Names[ActiveScene]=="Neon Road"&&!HideSceneRoad)return MusicBackground+"|Running Road";
        if(ConcertScene.Names[ActiveScene]=="Meteor Orbit"&&!HideOrbitStars)return MusicBackground+"|Shooting Stars";
        return MusicBackground;
    }
    internal void ChangeOverlay(string name,bool enabled){
        if(Hellscape){
            if(name==null&&!enabled)name=MusicBackdrop.EchoRings;
            if(name!=MusicBackdrop.EchoRings)return;
        }
        if(ConcertScene.Names[ActiveScene]=="Neon Road"&&(name==null||name=="Running Road"))HideSceneRoad=!enabled;
        if(ConcertScene.Names[ActiveScene]=="Meteor Orbit"&&(name==null||name=="Shooting Stars"))HideOrbitStars=!enabled;
        int mask=name==null?0:MusicBackdrop.Parse(MusicBackground);
        int flag=MusicBackdrop.Parse(name);
        mask=enabled?mask|flag:mask&~flag;
        MusicBackground=mask==0?"Off":String.Join("|",MusicBackdrop.Styles.Skip(1).Where((s,i)=>(mask&(1<<i))!=0));
    }
    public string LiveSheetFont="Assistant";
    public int LiveWordSize=17,LiveEditorPercent=55,RecordLyricPercent=100,LiveLyricPercent=100;
    public int LiveMonitorMode,LiveFinalMode;
    public int Mp3Kbps=256;
    public int AudioFormat=1,TimelineHeight=200,SongTimelineHeight=148,ExportMode=0,VideoVersions;
    public string[] RecentVideos=new string[0];
    public bool SkipHarmonies,MuteTabClick;
    public int LastStudioPage=-1;
    public string LastStudioProject;
    public bool RepeatRecord,RepeatLive;
    public bool HideRecents,RecentsInitialized,MuteCompletion,EnhancedRemoval,UltraRemoval;
    public string MagicSound=FinishTone.DefaultMagic;
    public Snapshot Last;
    public SingerProfile Singer;
    public bool UseSinger,AutoMic=true,QuietWindows,SkipLongIntros,HideKey;
    public volatile bool SkipLongInstrumentals;
    public string InputDevice;
    public MicCalibration Calibration;
    public int FontPercent=100;
    public bool DarkRedLampMigrated;
    public Dictionary<string,ThemeEditor.Tuning> ThemeTuning=new Dictionary<string,ThemeEditor.Tuning>();
    public Dictionary<string,int> TabHandleShadows=new Dictionary<string,int>();
    public Dictionary<string,Dictionary<string,string>> ThemeColors=new Dictionary<string,Dictionary<string,string>>();
    public Dictionary<string,string> ThemeBases=new Dictionary<string,string>();
    public string Appearance=StudioColors.DefaultName,VideoColors="Aurora";
    public Dictionary<string,Snapshot> Custom=new Dictionary<string,Snapshot>();
    static string FilePath{
        get{
#if PREVIEW || VERIFYAUDIO || PARTCHECK
            return Path.Combine(Environment.CurrentDirectory,"preferences-test.json");
#else
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Singlight Studio","preferences-3.json");
#endif
        }
    }
    public static readonly Preferences Data=Load();
    // Keep the local monitoring setup independent of project and preset changes.
    internal static string SpeakerFile{get{return Path.Combine(Path.GetDirectoryName(FilePath),"recording-speakers.txt");}}
    internal static bool ReadSpeakers(){
        try{return File.ReadAllText(Singlight.SafeFiles.SettingsInput(SpeakerFile)).Trim()=="1";}
        catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }
    internal static bool SaveSpeakers(bool enabled){
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(SpeakerFile));
            Singlight.SafeFiles.WriteSettings(SpeakerFile,enabled?"1":"0");
            return true;
        }catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
        catch(System.ComponentModel.Win32Exception){return false;}
    }
    internal static Preferences Load(){
        try{
            string input=Singlight.SafeFiles.SettingsInput(FilePath);
#if !PREVIEW && !VERIFYAUDIO && !PARTCHECK
            if(!File.Exists(input))input=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Singlight Studio","preferences-2.20-test.json");
            if(!File.Exists(input))input=Path.Combine(Path.GetDirectoryName(input),"preferences-live.json");
            if(!File.Exists(input))input=Path.Combine(Path.GetDirectoryName(input),"preferences.json");
            bool previewDefaults=!File.Exists(input);
            if(previewDefaults)input=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"preferences-live-preview.json");
#endif
            if(File.Exists(input)&&new FileInfo(input).Length<1024*1024){
                var p=Singlight.Studio.Json().Deserialize<Preferences>(File.ReadAllText(input));
                if(p!=null&&p.Custom!=null&&p.Custom.All(v=>v.Value!=null&&v.Value.Fx!=null)){
#if !PREVIEW && !VERIFYAUDIO && !PARTCHECK
                    // The bundled preview may supply setup defaults, but its theme belongs to the demo.
                    if(previewDefaults)p.Appearance=StudioColors.DefaultName;
#endif
                    return p;
                }
            }
        }catch{}
        return new Preferences();
    }
    public static bool Save(){
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            Singlight.SafeFiles.WriteSettings(FilePath,Singlight.Studio.Json().Serialize(Data));return true;
        }catch{return false;}
    }
 }
 internal partial class Studio {
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int key,ref int value,int size);
    internal static void ThemeCaption(Window w){
        ThemeCaption(new System.Windows.Interop.WindowInteropHelper(w).Handle);
    }
    internal static void ThemeCaption(IntPtr window){
        if(window==IntPtr.Zero)return;
        try{
            var canvas=StudioColors.Drawing("Canvas");var text=StudioColors.Drawing("Text");
            int dark=canvas.GetBrightness()<.5?1:0;
            int color=System.Drawing.ColorTranslator.ToWin32(canvas),foreground=System.Drawing.ColorTranslator.ToWin32(text);
            if(DwmSetWindowAttribute(window,20,ref dark,4)!=0)DwmSetWindowAttribute(window,19,ref dark,4);
            DwmSetWindowAttribute(window,35,ref color,4);DwmSetWindowAttribute(window,36,ref foreground,4);
        }catch(EntryPointNotFoundException){}
    }
    void InitCaption(Version version){
        HellscapeCursor.HookFrame(Win);
        Label("CaptionVersion").Text=version.ToString(3);
        Btn("MinWindow").Click+=delegate{SystemCommands.MinimizeWindow(Win);};
        Btn("MaxWindow").Click+=delegate{
            if(Win.WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(Win);
            else SystemCommands.MaximizeWindow(Win);
        };
        Btn("CloseWindow").Click+=delegate{SystemCommands.CloseWindow(Win);};
        Action resize=delegate{
            bool max=Win.WindowState==WindowState.Maximized;
            var button=Btn("MaxWindow");button.Content=max?"\uE923":"\uE922";
            string text=max?"Restore down":"Maximize";
            button.ToolTip=text;
            System.Windows.Automation.AutomationProperties.SetName(button,text);
            Get<DockPanel>("WindowBody").Margin=max?SystemParameters.WindowResizeBorderThickness:new Thickness(0);
        };
        Win.StateChanged+=delegate{resize();};Win.Loaded+=delegate{resize();};resize();
    }
    void InitLyricFont(ComboBox font,Action redraw){
        font.ItemsSource=LyricFontChoice.All;
        font.SelectedItem=LyricFontChoice.Current??LyricFontChoice.All[0];
        font.SelectionChanged+=delegate{
            var choice=font.SelectedItem as LyricFontChoice;
            if(choice==null||choice==(LyricFontChoice.Current??LyricFontChoice.All[0]))return;
            Preferences.Data.ActiveLyricFont=choice.Key;
            redraw();
            if(!Preferences.Save())Say("Lyric font changed for this session only.");
        };
    }
    // Both preview toolbars open this one card. Only the anchor changes.
    void ToggleGraphics(object sender,RoutedEventArgs e){
        var popup=Get<Popup>("GraphicsPopup");
        var anchor=(Button)sender;
        if(popup.IsOpen&&popup.PlacementTarget==anchor){popup.IsOpen=false;return;}
        Get<Popup>("SettingsPopup").IsOpen=false;
        popup.IsOpen=false;
        popup.PlacementTarget=anchor;
        popup.IsOpen=true;
    }
    void BindGraphicPercent(string name,int saved,Action<int> store,Action<LyricStage> refresh,int defaultPercent=100){
        var slider=Slide(name);
        var reset=Btn("Reset"+name);
        slider.Value=Math.Max(slider.Minimum,Math.Min(slider.Maximum,saved));
        reset.Content=slider.Value+"%";
        slider.ValueChanged+=delegate{
            int percent=(int)Math.Round(slider.Value);
            store(percent);
            reset.Content=percent+"%";
            if(recordDisplay!=null)refresh(recordDisplay);
            persist.Stop();persist.Start();
        };
        reset.Click+=delegate{slider.Value=defaultPercent;};
        slider.PreviewMouseRightButtonDown+=(sender,e)=>{e.Handled=true;slider.Value=defaultPercent;};
    }
    Action refreshThemeShow;
    void BindCueSize(string name,FrameworkElement sample,double saved,Action<double> store){
        var slider=Slide(name);
        var reset=Btn("Default"+name);
        slider.Value=saved;
        var scale=new ScaleTransform();
        sample.RenderTransformOrigin=new Point(.5,.5);
        sample.RenderTransform=scale;
        Action preview=delegate{
            reset.Content=Math.Round(slider.Value)+"%";
            scale.ScaleX=scale.ScaleY=slider.Value*.01;
        };
        preview();
        slider.ValueChanged+=delegate{
            store(slider.Value);
            preview();
            if(recordDisplay!=null)recordDisplay.RefreshCueBall();
            persist.Stop();persist.Start();
        };
        reset.Click+=delegate{slider.Value=100;};
        slider.PreviewMouseRightButtonDown+=(sender,e)=>{e.Handled=true;slider.Value=100;};
    }
    void InitSettings(){
        var button=Btn("SettingsButton");
        var popup=Get<Popup>("SettingsPopup");
        var card=Get<Border>("SettingsCard");
        var background=Get<UniformGrid>("MusicBackground");
        var clear=Btn("BackgroundOff");
        var layers=new List<CheckBox>();
        var tips=new[]{
            "Flowing strands swell with the chorus.",
            "Stars rush past the record on strong beats.",
            "Soft ripples spread out from the record on drum hits.",
            "Curtains of light drift and unfold as the song grows.",
            "Tiny glowing lights float up from the edges.",
            "Twin banks of light follow the sound from bass to treble.",
            "The moving perspective grid from Neon Road.",
            "Glowing diagonal trails from Meteor Orbit."
        };
        Action describe=delegate{
            int selected=MusicBackdrop.Parse(Preferences.Data.ActiveOverlays());
            bool hellscape=Preferences.Data.Hellscape;
            for(int i=0;i<layers.Count;i++){
                var layer=layers[i];
                layer.Visibility=hellscape&&(string)layer.Content!=MusicBackdrop.EchoRings?Visibility.Collapsed:Visibility.Visible;
                layer.IsChecked=(selected&(1<<i))!=0;
            }
            clear.ToolTip=hellscape?"Turn off Echo Rings and keep Hellscape.":"Clear optional overlays and keep the theme show.";
            int n=layers.Count(c=>c.IsChecked==true);
            Label("LayerCount").Text=n==0?"Off":n==1?"1 active":n+" active";
            clear.IsEnabled=n>0;
        };
        for(int i=1;i<MusicBackdrop.Styles.Length;i++){
            string name=MusicBackdrop.Styles[i];
            var choice=new CheckBox{Content=name,ToolTip=tips[i-1]};
            background.Children.Add(choice);layers.Add(choice);
        }
        describe();
        var font=Pick("LyricFont");
        var show=Get<CheckBox>("ThemeShow");
        var sceneArt=Get<CheckBox>("SceneArtwork");
        var film=Get<CheckBox>("SummerFilm");
        var artworkTitle=sceneArt.Content;var artworkHelp=sceneArt.ToolTip;
        var effect=Pick("LyricEffect");
        var ball=Get<CheckBox>("ShowCueBall");
        var delivery=Get<CheckBox>("FollowVocalIntensity");
        BindGraphicPercent("RecordMovement",Preferences.Data.ShakeAmountPercent,p=>Preferences.Data.ShakeAmountPercent=p,s=>s.RefreshShake());
        BindGraphicPercent("ShakeSpeed",Preferences.Data.ShakeRatePercent,p=>Preferences.Data.ShakeRatePercent=p,s=>s.RefreshShake());
        BindGraphicPercent("Earthquake",Preferences.Data.EarthquakePercent,p=>Preferences.Data.EarthquakePercent=p,s=>s.RefreshShake(),60);
        BindGraphicPercent("LineSpacing",Preferences.Data.LineSpacingPercent,p=>Preferences.Data.LineSpacingPercent=p,s=>s.RefreshLineSpacing());
        delivery.IsChecked=Preferences.Data.VocalCueBeta;
        delivery.Click+=delegate{
            Preferences.Data.VocalCueBeta=delivery.IsChecked==true;
            if(recordDisplay!=null)recordDisplay.RefreshShake();
            if(!Preferences.Save())Say("Vocal cue changed for this session only.");
        };
        var glow=Get<CheckBox>("OuterGlow");
        glow.IsChecked=Preferences.Data.OuterGlow;
        effect.ItemsSource=LyricStage.FillOptions;
        bool syncingEffect=false;
        ball.IsChecked=!Preferences.Data.HideCueBall;
        var options=Get<StackPanel>("BallOptions");
        Action enableBall=delegate{
            options.IsEnabled=ball.IsChecked==true;
            options.Opacity=options.IsEnabled?1:.48;
        };
        enableBall();
        var starSample=Get<Image>("PentagramSample");
        BindCueSize("BallSize",Get<Border>("BallSample"),Preferences.Data.CueBallPercent,v=>Preferences.Data.CueBallPercent=v);
        BindCueSize("PentagramSize",starSample,Preferences.Data.StarSize,v=>Preferences.Data.PentagramPercent=v);
        var outline=Slide("LetterOutline");
        var outlineOptions=Get<DockPanel>("OutlineOptions");
        var resetOutline=Btn("ResetOutline");
        outline.Value=Preferences.Data.LetterOutlinePercent;
        Action updateOutline=delegate{
            Preferences.Data.LetterOutlinePercent=(int)Math.Round(outline.Value);
            resetOutline.Content=Preferences.Data.LetterOutlinePercent+"%";
            outlineOptions.IsEnabled=Preferences.Data.ActiveEffect!="Simple";
            outlineOptions.Opacity=outlineOptions.IsEnabled?1:.48;
        };
        updateOutline();
        // Coalesce drag events before rebuilding the visible letter masks.
        var outlineDelay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};
        Action redrawLyrics=delegate{
            outlineDelay.Stop();
            if(livePane!=null)livePane.ThemeChanged();
            if(recordDisplay!=null)recordDisplay.ThemeChanged();
        };
        outlineDelay.Tick+=delegate{redrawLyrics();};
        outline.ValueChanged+=delegate{
            updateOutline();
            outlineDelay.Stop();outlineDelay.Start();
            persist.Stop();persist.Start();
        };
        resetOutline.Click+=delegate{outline.Value=100;};
        Action applyLyrics=delegate{
            if(syncingEffect||effect.SelectedIndex<0)return;
            if(Preferences.Data.ActiveScene==0)Preferences.Data.LyricEffect=(string)effect.SelectedValue;
            Preferences.Data.OuterGlow=glow.IsChecked==true;
            Preferences.Data.HideCueBall=ball.IsChecked!=true;
            enableBall();updateOutline();redrawLyrics();
            if(!Preferences.Save())Say("Lyric display changed for this session only.");
        };
        Action<CheckBox> applyBackground=choice=>{
            Preferences.Data.ChangeOverlay(choice==null?null:(string)choice.Content,choice!=null&&choice.IsChecked==true);
            describe();RefreshPalette();
            if(!Preferences.Save())Say("Background changed for this session only.");
        };
        foreach(var choice in layers)choice.Click+=delegate{applyBackground(choice);};
        clear.Click+=delegate{applyBackground(null);};
        refreshThemeShow=delegate{
            HellscapeCursor.Refresh();
            var prefs=Preferences.Data;
            bool active=prefs.ActiveScene!=0;
            show.IsEnabled=prefs.ThemeScene!=0||prefs.RoomTheme;
            show.IsChecked=active||prefs.RoomShow;
            show.Content=prefs.ThemeScene==ConcertScene.Hellscape?"Hellscape":"Theme show";
            Get<DockPanel>("BallSizeRow").Visibility=prefs.Hellscape?Visibility.Collapsed:Visibility.Visible;
            Get<DockPanel>("PentagramSizeRow").Visibility=prefs.Hellscape?Visibility.Visible:Visibility.Collapsed;
            if(prefs.Hellscape)starSample.Source=LyricStage.Pentagram(StudioColors.Snapshot("RecordMe").Color);
            Get<DockPanel>("EarthquakeOptions").Visibility=prefs.Hellscape?Visibility.Visible:Visibility.Collapsed;
            sceneArt.Visibility=prefs.Hellscape?Visibility.Collapsed:Visibility.Visible;
            if(font.ItemsSource!=null)font.SelectedItem=LyricFontChoice.Current??LyricFontChoice.All[0];
            film.Visibility=prefs.RoomShow&&!prefs.HideRoomTV?Visibility.Visible:Visibility.Collapsed;
            film.IsChecked=!prefs.HideSummerFilm;
            sceneArt.Content=prefs.RoomShow?"VCR television":artworkTitle;
            sceneArt.ToolTip=prefs.RoomShow?"Show the lyrics on a vintage TV beside the turntable. Turn off to put them on the walnut cabinet.":artworkHelp;
            show.ToolTip=prefs.ThemeScene==ConcertScene.Hellscape?"A black tower above rivers of lava, drifting embers and glowing lyrics. Turn off to restore the studio record.":prefs.RoomTheme?"Show the listening room. Turn off for the studio record and song image.":show.IsEnabled?"Use the "+prefs.Appearance+" show with "+ConcertScene.LyricEffect(prefs.ThemeScene)+" lyrics.":"Choose an animated color scheme in Settings, such as Neon Road.";
            sceneArt.IsChecked=prefs.RoomShow?!prefs.HideRoomTV:active?prefs.SceneArtwork:!prefs.HideStudioArtwork;
            syncingEffect=true;
            try{
                effect.SelectedValue=LyricStage.FillStyles.Contains(prefs.ActiveEffect)?prefs.ActiveEffect:"Liquid Light";
                effect.IsEnabled=!active;
                effect.ToolTip=active?"Turn off Theme show to choose your own lyric effect.":"Choose Simple for plain timed color without shading or sparkles.";
                ToolTipService.SetShowOnDisabled(effect,true);
            }finally{syncingEffect=false;}
            describe();updateOutline();redrawLyrics();
        };
        refreshThemeShow();
        show.Click+=delegate{
            Preferences.Data.SetThemeShow(show.IsChecked==true);
            refreshThemeShow();
            if(!Preferences.Save())Say("Theme show changed for this session only.");
        };
        film.Click+=delegate{
            Preferences.Data.HideSummerFilm=film.IsChecked!=true;
            redrawLyrics();
            if(!Preferences.Save())Say("Film setting changed for this session only.");
        };
        sceneArt.Click+=delegate{
            if(Preferences.Data.RoomShow){
                Preferences.Data.HideRoomTV=sceneArt.IsChecked!=true;
                refreshThemeShow();
                if(!Preferences.Save())Say("Television changed for this session only.");
                return;
            }
            if(Preferences.Data.ActiveScene==0)Preferences.Data.HideStudioArtwork=sceneArt.IsChecked!=true;
            else Preferences.Data.SceneArtwork=sceneArt.IsChecked==true;
            RefreshPalette();
            if(!Preferences.Save())Say("Song image changed for this session only.");
        };
        effect.SelectionChanged+=delegate{applyLyrics();};
        ball.Click+=delegate{applyLyrics();};
        glow.Click+=delegate{applyLyrics();};
        popup.CustomPopupPlacementCallback=(size,target,offset)=>new[]{
            new CustomPopupPlacement(new Point(target.Width-size.Width-32,target.Height-14),PopupPrimaryAxis.Horizontal)};
        var graphics=Get<Popup>("GraphicsPopup");
        var graphicsCard=Get<Border>("GraphicsCard");
        var dismiss=Btn("CloseGraphics");
        Btn("RecordGraphics").Click+=ToggleGraphics;
        Btn("FullGraphics").Click+=ToggleGraphics;
        graphics.CustomPopupPlacementCallback=(size,target,offset)=>new[]{
            new CustomPopupPlacement(new Point(target.Width-size.Width+12,target.Height-6),PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(target.Width-size.Width+12,-size.Height+6),PopupPrimaryAxis.Horizontal)};
        var position=Slide("LyricPosition");
        var center=Btn("ResetPosition");
        PartRequest editing=null;
        double originalHeight=50;
        center.Click+=delegate{position.Value=50;};
        position.PreviewMouseRightButtonDown+=(sender,e)=>{e.Handled=true;position.Value=50;};
        position.ValueChanged+=delegate{
            center.Content=Math.Round(position.Value)+"%";
            if(editing==null||editing!=recordParts)return;
            editing.Score.Height=position.Value;
            if(recordDisplay!=null)recordDisplay.RepositionLyrics();
        };
        graphics.Opened+=delegate{
            originalHeight=recordParts==null?50:recordParts.Score.Height;
            position.Value=originalHeight;
            center.Content=Math.Round(position.Value)+"%";
            editing=Locked?null:recordParts;
            Get<DockPanel>("PositionOptions").IsEnabled=editing!=null;
        };
        graphics.Closed+=delegate{
            var request=editing;editing=null;
            if(request==null||request.Score.Height==originalHeight)return;
            try{
                if(livePane!=null&&SongKey.SameFile(livePane.CurrentFile,request.File))
                    livePane.StorePosition(request);
                else LiveLyricsPane.SavePosition(PartBook.Read(request.Song,request.File),request);
            }catch(Exception ex){
                request.Score.Height=originalHeight;
                if(request==recordParts&&recordDisplay!=null)recordDisplay.RepositionLyrics();
                Say("Could not save lyric position. "+ex.Message);
            }
        };
        graphics.Opened+=delegate{
            if(font.ItemsSource==null)InitLyricFont(font,redrawLyrics);
            Get<ScrollViewer>("GraphicsScroll").ScrollToTop();
            dismiss.Focus();
        };
        Action hideGraphics=delegate{
            var target=graphics.PlacementTarget;
            graphics.IsOpen=false;
            if(target!=null&&target.IsVisible)target.Focus();
        };
        dismiss.Click+=delegate{hideGraphics();};
        graphicsCard.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape&&!font.IsDropDownOpen&&!effect.IsDropDownOpen){hideGraphics();e.Handled=true;}
        };
        var clickSound=Get<CheckBox>("TabClickSound");
        clickSound.IsChecked=!Preferences.Data.MuteTabClick;
        clickSound.Click+=delegate{
            Preferences.Data.MuteTabClick=clickSound.IsChecked!=true;
            if(!Preferences.Save())Say("Tab sound changed for this session only.");
        };
        var magicSound=Pick("MagicSound");
        magicSound.ItemsSource=FinishTone.MagicSounds;
        magicSound.SelectedItem=FinishTone.MagicSounds.Contains(Preferences.Data.MagicSound)
            ?Preferences.Data.MagicSound:FinishTone.DefaultMagic;
        magicSound.SelectionChanged+=delegate{
            if(magicSound.SelectedIndex<0)return;
            FinishTone.Stop();
            Preferences.Data.MagicSound=(string)magicSound.SelectedItem;
            if(!Preferences.Save())Say("Magic sound changed for this session only.");
        };
        Func<bool> idle=()=>maker!=null&&maker.CanPreviewEffects&&!Locked&&!ToolsOpen&&play==null&&trackPreview==null&&
            (livePane==null||!livePane.IsPlaying)&&(stage==null||!stage.Previewing);
        Action updatePreviews=delegate{
            bool available=idle();
            Btn("TransitionPreview").IsEnabled=available&&SystemParameters.ClientAreaAnimation&&!SystemParameters.HighContrast;
            Btn("GlowPreview").IsEnabled=available;
            Btn("ListenMagic").IsEnabled=available&&!Preferences.Data.MuteCompletion;
        };
        Get<CheckBox>("ReadySound").Click+=delegate{updatePreviews();};
        Btn("ListenMagic").Click+=delegate{if(idle())FinishTone.Play(true);};
        Btn("GlowPreview").Click+=delegate{
            if(!idle())return;
            popup.IsOpen=false;
            pages.SelectedIndex=0;
            maker.PreviewGlow();
        };
        Btn("TransitionPreview").Click+=async delegate{
            if(!idle())return;
            popup.IsOpen=false;
            try{await maker.PreviewTransition();}
            catch(Exception ex){Say("Could not preview the transition. "+ex.Message);}
            if(Win.IsLoaded)button.Focus();
        };
        button.Click+=delegate{graphics.IsOpen=false;popup.IsOpen=!popup.IsOpen;};
        popup.Opened+=delegate{
            updatePreviews();
            Get<ScrollViewer>("SettingsScroll").ScrollToTop();
            button.Background=BrushFor("AccentWash");
        };
        popup.Closed+=delegate{button.Background=BrushFor("Tray");};
        Action close=delegate{popup.IsOpen=false;button.Focus();};
        Btn("CloseSettings").Click+=delegate{close();};
        card.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape&&!Pick("AppColors").IsDropDownOpen&&!Pick("Mic").IsDropDownOpen&&!magicSound.IsDropDownOpen){close();e.Handled=true;}};
        Win.PreviewMouseDown+=delegate{
            if(popup.IsOpen&&!card.IsMouseOver&&!button.IsMouseOver&&!Pick("AppColors").IsDropDownOpen&&!Pick("Mic").IsDropDownOpen&&!magicSound.IsDropDownOpen)popup.IsOpen=false;
            if(graphics.IsOpen&&!graphicsCard.IsMouseOver&&!graphics.PlacementTarget.IsMouseOver&&!font.IsDropDownOpen&&!effect.IsDropDownOpen)graphics.IsOpen=false;
        };
        Action closePopups=delegate{popup.IsOpen=graphics.IsOpen=false;};
        Win.Deactivated+=delegate{closePopups();};
        Win.LocationChanged+=delegate{closePopups();};
        Win.SizeChanged+=delegate{closePopups();};
        Win.PreviewKeyDown+=(s,e)=>{
            if(graphics.IsOpen&&e.Key==Key.Escape&&!font.IsDropDownOpen&&!effect.IsDropDownOpen){hideGraphics();e.Handled=true;}
        };
        pages.SelectionChanged+=(s,e)=>{if(e.OriginalSource==pages)graphics.IsOpen=false;};
        Btn("SmallerFont").Click+=delegate{ApplyFontSize(Preferences.Data.FontPercent-10,true);};
        Btn("LargerFont").Click+=delegate{ApplyFontSize(Preferences.Data.FontPercent+10,true);};
        Btn("DefaultFont").Click+=delegate{ApplyFontSize(100,true);};
        Get<ScrollViewer>("PageScroll").SizeChanged+=delegate{LayoutWorkspace();};
        ApplyFontSize(Preferences.Data.FontPercent,false);
        InitMic();
        InitCalibration(popup);
    }
    void ApplyFontSize(int percent,bool save){
        if(percent<90||percent>140||percent%10!=0)percent=100;
        Preferences.Data.FontPercent=percent;
        Btn("DefaultFont").Content=percent+"%";
        Btn("SmallerFont").IsEnabled=percent>90;
        Btn("LargerFont").IsEnabled=percent<140;
        // Scale the labels and their controls together. Keep the title bar and
        // toolbar fixed so the gear stays accessible even at the largest size.
        double zoom=percent/100.0;
        var transform=new ScaleTransform(zoom,zoom);transform.Freeze();
        Get<Grid>("Workspace").LayoutTransform=transform;
        Get<Border>("SettingsCard").LayoutTransform=transform;
        Get<Border>("GraphicsCard").LayoutTransform=transform;
        Get<ScrollViewer>("GraphicsScroll").MaxHeight=Math.Max(180,(SystemParameters.WorkArea.Height-175)/zoom-130);
        Get<ScrollViewer>("SettingsScroll").MaxHeight=Math.Max(200,(SystemParameters.WorkArea.Height-84)/zoom-102);
        LayoutWorkspace();
        if(save&&!Preferences.Save())Say("Font size changed for this session only.");
    }
    void LayoutWorkspace(){
        var scroll=Get<ScrollViewer>("PageScroll");
        double width=scroll.ActualWidth,height=scroll.ActualHeight;
        if(width<=0||height<=0)return;
        var area=Get<Grid>("Workspace");
        double zoom=Preferences.Data.FontPercent/100.0;
        const double minWidth=940;
        // Leave room for both the waveform and its word lane when the
        // transport and take controls wrap on a small display.
        double minHeight=OnRecord&&!recordFull&&WordsVisible&&Have?670:550;
        // A ScrollViewer measures without limits. Give its content a finite
        // layout area and allow scrolling only if the controls can no longer fit.
        bool vertical=height<minHeight*zoom;
        bool horizontal=width-(vertical?SystemParameters.VerticalScrollBarWidth:0)<minWidth*zoom;
        if(horizontal&&height-SystemParameters.HorizontalScrollBarHeight<minHeight*zoom)vertical=true;
        scroll.VerticalScrollBarVisibility=vertical?ScrollBarVisibility.Visible:ScrollBarVisibility.Disabled;
        scroll.HorizontalScrollBarVisibility=horizontal?ScrollBarVisibility.Visible:ScrollBarVisibility.Disabled;
        area.Width=horizontal?minWidth:Math.Floor((width-(vertical?SystemParameters.VerticalScrollBarWidth:0))/zoom);
        area.Height=vertical?minHeight:Math.Floor((height-(horizontal?SystemParameters.HorizontalScrollBarHeight:0))/zoom);
        LayoutSession();
    }
    Singlight.Project pair;
    bool versionChange,ready;
    DispatcherTimer persist=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
    readonly List<Action> reflect=new List<Action>();
    Snapshot CapturePreset(){
        var copy=fx.Copy();copy.Reverb=(int)Slide("Room").Value;
        return new Snapshot{Name=Pick("Tone").SelectedItem as string,Fx=copy,
            Noise=(int)Slide("Reduce").Value,
            Music=(int)Slide("Music").Value,Voice=(int)Slide("VoiceGain").Value,Delay=0,
            Enabled=Get<CheckBox>("Filters").IsChecked==true};
    }
    float MonitorGain{get{return (float)(Slide("Monitor").Value/100);}}
    float PreviewGain{get{return (float)(Slide("PreviewVolume").Value/100);}}
    // Record owns the two persistent levels. Extra controls only mirror them,
    // including the video player that can detach into a separate window.
    internal static void LinkVolume(Slider control,Slider source){
        control.SetBinding(Slider.ValueProperty,new System.Windows.Data.Binding("Value"){
            Source=source,Mode=System.Windows.Data.BindingMode.TwoWay
        });
    }
    void InitListeningVolumes(){
        var monitor=Slide("Monitor");var preview=Slide("PreviewVolume");
        RememberVolume(monitor,Preferences.Data.RecordVolume,v=>Preferences.Data.RecordVolume=v);
        RememberVolume(preview,Preferences.Data.LiveVolume,v=>Preferences.Data.LiveVolume=v);
        monitor.ValueChanged+=delegate{
            if(Recording&&play!=null)play.Volume=MonitorGain;
        };
        preview.ValueChanged+=delegate{
            if(!Recording&&play!=null)play.Volume=ListeningVolume();
            if(trackPreview!=null)trackPreview.Volume=PreviewGain;
            if(toolPlayer!=null)toolPlayer.Volume=PreviewGain;
            if(keyNote!=null)keyNote.Volume=PreviewGain;
        };
    }
    void RememberVolume(Slider slider,double saved,Action<double> update){
        if(!double.IsNaN(saved))slider.Value=Math.Max(slider.Minimum,Math.Min(slider.Maximum,saved));
        slider.ValueChanged+=(sender,e)=>{
            update(e.NewValue);
            persist.Stop();persist.Start();
        };
    }
    void StoreSettings(){
        persist.Stop();Preferences.Data.Last=CapturePreset();
        if(!Preferences.Save())Say("Could not write preferences. Settings will last for this session.");
    }
    void ShowPreset(Snapshot state){
        if(state==null||state.Fx==null)return;
        settingPreset=true;
        fx=state.Fx.Copy();fx.GlobalMix();
        Slide("Room").Value=fx.Reverb;Slide("Reduce").Value=state.Noise;
        Slide("VoiceGain").Value=state.Voice;Slide("Music").Value=state.Music;
        Get<CheckBox>("Filters").IsChecked=state.Enabled;
        foreach(var a in reflect)a();
        settingPreset=false;Change();
    }
    Snapshot SelectedDefaults(){
        Snapshot custom;
        var name=Pick("Tone").SelectedItem as string;
        if(name!=null&&Preferences.Data.Custom.TryGetValue(name,out custom)&&custom.Fx!=null)return custom;
        var preset=CapturePreset();
        preset.Fx=Effects.Preset(Pick("Tone").SelectedIndex);
        preset.Noise=68;
        return preset;
    }
    void ResetOnRightClick(Slider slider,Func<Snapshot,int> read){
        slider.PreviewMouseRightButtonDown+=(sender,e)=>{
            e.Handled=true;
            slider.Value=read(SelectedDefaults());
        };
    }
    void Recall(){
        if(settingPreset)return;
        if(Pick("Tone").SelectedItem==null)return;
        ShowPreset(SelectedDefaults());
        Get<DockPanel>("PresetEditor").Visibility=Visibility.Collapsed;
    }
    void ListPresets(string name){
        settingPreset=true;
        Pick("Tone").ItemsSource=Effects.Names.Concat(Preferences.Data.Custom.Keys.OrderBy(x=>x)).ToArray();
        Pick("Tone").SelectedItem=name;
        if(Pick("Tone").SelectedIndex<0)Pick("Tone").SelectedIndex=0;
        settingPreset=false;
    }
    void AutoSwitch(StackPanel parent,string name,string field,int level,string help){
        var info=typeof(Effects).GetField(field);
        var button=new CheckBox{Content=name,VerticalContentAlignment=VerticalAlignment.Center,Height=32,FontSize=13,ToolTip=help,Foreground=BrushFor("UiText")};
        int last=level;
        button.Click+=delegate{
            int old=(int)info.GetValue(fx);
            if(old>0)last=old;
            info.SetValue(fx,button.IsChecked==true?last:0);Change();
        };
        reflect.Add(()=>{int old=(int)info.GetValue(fx);last=old>0?old:level;button.IsChecked=old>0;});
        parent.Children.Add(button); 
    }
    void ControlRow(StackPanel parent,string name,string field,int min,int max,string suffix,string help){
        var info=typeof(Effects).GetField(field);
        var line=new Grid{Height=40,ToolTip=help};
        var title=new TextBlock{Text=name,VerticalAlignment=VerticalAlignment.Center,FontSize=13};
        var label=new TextBlock{HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Foreground=BrushFor("UiSecond"),FontSize=13};
        var slider=new Slider{Minimum=min,Maximum=max,Margin=new Thickness(129,0,57,0),SmallChange=1,LargeChange=5};
        System.Windows.Automation.AutomationProperties.SetName(slider,name);
        ResetOnRightClick(slider,p=>(int)info.GetValue(p.Fx));
        Action display=()=>{int v=(int)slider.Value;label.Text=(field=="Decay"?(v*.01).ToString("0.00"):v.ToString())+suffix;
            info.SetValue(fx,v);};
        slider.ValueChanged+=delegate{display();if(!settingPreset)Change();};
        reflect.Add(()=>{slider.Value=(int)info.GetValue(fx);display();});
        if(field=="Blend"||field=="Time"||field=="Decay")syncGroups.Add(()=>{
            bool ok=field=="Blend"?HasTrack:field=="Time"?fx.Echo>0:fx.EssentialsOn&&Slide("Room").Value>0;
            line.IsEnabled=ok;line.Opacity=ok?1:.44;
            ToolTipService.SetShowOnDisabled(line,true);
            line.ToolTip=ok?help:field=="Blend"?"Load a backing track to match the mix.":field=="Time"?"Turn up Echo to set its time.":"Turn on vocal reverb to adjust its decay.";
        });
        line.Children.Add(title);line.Children.Add(slider);line.Children.Add(label);parent.Children.Add(line);
        if(field=="MatchEffects"){
            var detail=new TextBlock{FontSize=12,Foreground=BrushFor("UiSecond"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,5)};
            parent.Children.Add(detail);
            ToolTipService.SetShowOnDisabled(line,true);
            syncGroups.Add(delegate{
                var shape=recordParts==null||recordParts.Audio==null?null:recordParts.Audio.Shape;
                var match=shape==null?null:shape.Space;
                line.IsEnabled=match!=null;
                detail.Text=match==null?"Open a song with an isolated vocal to match effects.":match.Description();
                detail.Visibility=match==null||fx.MatchEffects>0?Visibility.Visible:Visibility.Collapsed;
            });
        }
    }
    readonly List<Action> syncGroups=new List<Action>();
    void WireGroup(string title,CheckBox box,StackPanel rows,Func<bool> enabled,Action<bool> toggle){
        System.Windows.Automation.AutomationProperties.SetName(box,title+" filters");
        box.ToolTip="Bypass "+title+" without losing its settings.";
        box.Click+=delegate{toggle(box.IsChecked==true);Change();};
        syncGroups.Add(delegate{
            bool on=enabled();
            box.IsChecked=on;
            rows.IsEnabled=on;rows.Opacity=on?1:.36;
        });
    }
    StackPanel Group(string title,Func<bool> enabled,Action<bool> toggle){
        var group=new StackPanel{Margin=new Thickness(0,6,0,3)};
        var pane=new Expander{Header=title,Foreground=BrushFor("UiText"),FontWeight=FontWeights.SemiBold,FontSize=15,Content=group};
        var box=new CheckBox{HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,
            VerticalContentAlignment=VerticalAlignment.Center,FontSize=13,Height=23};
        // Sibling controls keep expansion independent of audio bypass.
        var holder=new Grid{Margin=new Thickness(0,11,0,4)};
        holder.Children.Add(pane);holder.Children.Add(box);
        Get<StackPanel>("RackRows").Children.Add(holder);
        WireGroup(title,box,group,enabled,toggle);
        return group;
    }
    void RefreshRack(bool idle,bool filters){
        foreach(string name in new[]{"Rack","PresetRow","PresetEditor"}){
            var panel=Get<Panel>(name);
            panel.IsEnabled=idle&&filters;
            panel.Opacity=filters?1:.36;
        }
        foreach(var update in syncGroups)update();
        Btn("ResetFx").IsEnabled=idle&&filters;
        RefreshSmart(idle,filters);
    }
    void LayoutSession(){
        ApplyRecentSize();
        var left=Get<ScrollViewer>("ChannelScroll");var slim=Get<Expander>("SmallSession");
        var sidebar=Get<Border>("ChannelSidebar");var controls=Get<StackPanel>("SessionControls");
        // When the rack is tucked away, keep Session and Mix accessible on the left.
        bool narrow=Get<Grid>("Workspace").Width<1260&&!Preferences.Data.VocalStudioHidden;
        if(narrow&&left.Content!=null){
            left.Content=null;slim.Content=controls;slim.IsExpanded=true;
        }else if(!narrow&&slim.Content!=null){
            slim.Content=null;left.Content=controls;
        }
        sidebar.Visibility=narrow?Visibility.Collapsed:Visibility.Visible;
        slim.Visibility=narrow?Visibility.Visible:Visibility.Collapsed;
    }
    void LayoutVocalStudio(){
        bool hidden=Preferences.Data.VocalStudioHidden;
        var panel=Get<Border>("VocalStudioPanel");
        var col=Get<Grid>("TakeView").ColumnDefinitions[Grid.GetColumn(panel)];
        panel.Visibility=hidden?Visibility.Collapsed:Visibility.Visible;
        col.MinWidth=hidden?0:364;
        col.Width=hidden?new GridLength(0):new GridLength(.5,GridUnitType.Star);
        var button=Btn("ToggleVocalStudio");
        string hint=hidden?"Show Vocal studio":"Hide Vocal studio";
        button.ToolTip=hint;
        System.Windows.Automation.AutomationProperties.SetName(button,hint);
        Get<System.Windows.Shapes.Path>("StudioChevron").RenderTransform=new ScaleTransform(hidden?-1:1,1);
    }
    void InitRack(){
        LayoutVocalStudio();
        Btn("ToggleVocalStudio").Click+=delegate{
            Preferences.Data.VocalStudioHidden=!Preferences.Data.VocalStudioHidden;
            LayoutVocalStudio();LayoutSession();
            persist.Stop();persist.Start();
        };
        Win.Loaded+=delegate{LayoutWorkspace();};
        var rows=Get<StackPanel>("EssentialsRows");
        WireGroup("Essentials",Get<CheckBox>("EssentialsOn"),rows,()=>fx.EssentialsOn,on=>fx.EssentialsOn=on);
        InitSmart();
        InitSettings();
        ControlRow(rows,"Dry / Wet","Wet",0,100,"%","All vocal effects together. 0% is your dry voice. 100% is the full effect chain. Instrumental level stays independent.");
        ControlRow(rows,"Vocal blend","Blend",0,100,"%","In Mix, ease the voice back over sparse music and lift it when the backing gets louder. Zero turns off automatic balancing. Live lyrics also matches the original song’s tone.");
        ControlRow(rows,"Match FX","MatchEffects",0,100,"%","Follow changes in the original singer’s stereo width, phrase reverb and echoes on individual words. Only your voice feeds the effects. Zero restores your manual settings.");
        InitCoach(rows);
        ResetOnRightClick(Slide("Reduce"),p=>p.Noise);
        ResetOnRightClick(Slide("Room"),p=>p.Fx.Reverb);
        var smart=Group("Microphone & EQ",()=>fx.MicrophoneOn,on=>fx.MicrophoneOn=on);
        ControlRow(smart,"Bass","Bass",-6,6," dB","Adjust warmth below 200 Hz. Right-click to reset to the preset.");
        ControlRow(smart,"Mid","Mid",-6,6," dB","Bring the voice forward or soften it around 1 kHz. Right-click to reset to the preset.");
        ControlRow(smart,"Treble","Treble",-6,6," dB","Adjust brightness above 5 kHz. Right-click to reset to the preset.");
        ControlRow(smart,"Mic EQ","AutoEq",0,100,"%","Estimate a gentle seven-band correction from the vocal tone across the take. Set to zero to keep the mic colour.");
        ControlRow(smart,"Dynamic EQ","SmartEq",0,100,"%","Ease low boom, harsh high notes and sharp consonants only while they stand out.");
        AutoSwitch(smart,"Adapt to this take","Adapt",70,"Adjust compression, leveling, de-essing and noise control to the recording. Zero settings stay off.");
        AutoSwitch(smart,"Repair clipped peaks","Declip",85,"Only works on short, flattened peaks. For severe clipping, record again with lower mic gain.");
        micNote=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12,LineHeight=17,Foreground=BrushFor("UiAccentText"),FontWeight=FontWeights.Normal,Margin=new Thickness(0,5,0,4)};
        smart.Children.Add(micNote);
        var dyn=Group("Tone & dynamics",()=>fx.DynamicsOn,on=>fx.DynamicsOn=on);
        var space=Group("Space & colour",()=>fx.SpaceOn,on=>fx.SpaceOn=on);
        ControlRow(dyn,"AI mastering","LearnedMaster",0,100,"%","Balance tone and strong notes using a model trained on isolated vocals. Try 50%. Each take is analyzed automatically. Zero turns it off.");
        ControlRow(dyn,"Body","Body",-6,6," dB","At 175 Hz, add fullness to a thin voice or cut boom from close miking.");
        ControlRow(dyn,"Presence","Clarity",-6,6," dB","Around 3 kHz, add definition to lyrics. Reduce this if high notes sound harsh.");
        ControlRow(dyn,"Air","Air",-6,6," dB","Lift or soften the top end above 9 kHz. Too much can emphasize hiss.");
        ControlRow(dyn,"De-esser","Ess",0,100,"%","Soften sharp S and T sounds. Back off if consonants lose clarity.");
        ControlRow(dyn,"Soften breaths","Breath",0,100,"%","Gently lower airy inhales between sung phrases. Set to 0% to leave breaths unchanged. Lower this for whispered vocals.");
        ControlRow(dyn,"Leveling","Level",0,100,"%","Smooth volume differences between phrases. Keep this low for expressive dynamics.");
        ControlRow(dyn,"Compression","Comp",0,100,"%","Soften sudden loud entrances and control peaks. Increase gently to preserve the expression in your voice.");
        ControlRow(space,"Saturation","Drive",0,100,"%","Blend in soft harmonic distortion. Start low for warmth or push it for a rock vocal.");
        ControlRow(space,"Smart double","Width",0,70,"%","Widen held notes and layered sections. Keep attacks and quieter passages closer to the center.");
        
        ControlRow(space,"Decay","Decay",40,320,"s","Set the reverb tail length. Short works well for busy arrangements.");

        ControlRow(space,"Echo","Echo",0,45,"%","Add filtered repeats that recede during phrases and come forward between lines.");
        ControlRow(space,"Echo time","Time",65,650," ms","Try 90–120 ms for slapback, or 250–400 ms for a longer rhythmic repeat.");

        var data=Preferences.Data;var editor=Get<DockPanel>("PresetEditor");var field=Get<TextBox>("PresetName");
        Btn("SavePreset").Click+=delegate{
            bool custom=Pick("Tone").SelectedIndex>=Effects.Names.Length;
            field.Text=custom?(string)Pick("Tone").SelectedItem:"";
            Btn("DeletePreset").Visibility=custom?Visibility.Visible:Visibility.Collapsed;
            editor.Visibility=editor.IsVisible?Visibility.Collapsed:Visibility.Visible;field.Focus();field.SelectAll();
        };
        Btn("StorePreset").Click+=delegate{
            string name=field.Text.Trim();
            if(name==""||Effects.Names.Contains(name,StringComparer.OrdinalIgnoreCase)){Say("Choose a new name for your preset.");return;}
            if(data.Custom.ContainsKey(name)&&MessageBox.Show(Win,"Save current settings over "+name+"?","Update preset",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
            var state=CapturePreset();state.Name=name;data.Custom[name]=state;ListPresets(name);editor.Visibility=Visibility.Collapsed;
            Say("Saved preset "+name);StoreSettings();
        };
        Btn("DeletePreset").Click+=delegate{
            var name=(string)Pick("Tone").SelectedItem;
            if(!data.Custom.ContainsKey(name)||MessageBox.Show(Win,"Remove preset "+name+"?","Delete preset",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
            data.Custom.Remove(name);ListPresets(Effects.Names[0]);Recall();StoreSettings();
        };
        Btn("ResetFx").Click+=delegate{Recall();};
        persist.Tick+=delegate{StoreSettings();};
        var last=data.Last;ListPresets(last==null?null:last.Name);
        Pick("Tone").SelectionChanged+=delegate{Recall();};
        ShowPreset(last!=null&&last.Fx!=null?last:CapturePreset());
        Pick("BackingMode").SelectionChanged+=async delegate{
            try{await ChangeBackingMode();}catch(Exception ex){Alert(ex);}
        };
        Pick("FinalMode").SelectionChanged+=async delegate{
            try{await ChangeFinalMode();}catch(Exception ex){Alert(ex);}
        };
        ready=true;
    }
    readonly List<string> versionsForSong=new List<string>();
    readonly List<int> versionAudio=new List<int>();
    void SetPair(Singlight.Project song,string path,int output=-1){
        var items=new List<string>();versionsForSong.Clear();versionAudio.Clear();
        if(song!=null){
            bool video=VideoStage.Candidate(path);
            bool bed=File.Exists(song.PathFor(song.KeepVocals?"Backing.singlight.mp3":"Instrumental.mp3"));
            bool full=File.Exists(song.PathFor(song.KeepVocals?"Instrumental.mp3":"Original.singlight.mp3"));
            bool vocal=File.Exists(song.PathFor("ACappella.mp3"));
            Action<int,string,bool> add=(number,file,canMake)=>{
                string media=file==null?null:song.ForListening(file);
                if(media!=null&&File.Exists(media)){versionsForSong.Add(media);versionAudio.Add(0);}
                else if(canMake&&path!=null){versionsForSong.Add(path);versionAudio.Add(number);}
                else return;
                items.Add(PartRequest.Modes[number]);
            };
            add(3,video?(!song.KeepVocals&&!song.VocalsOnly?"Karaoke.mp4":null):(song.KeepVocals?"Backing.singlight.mp3":"Instrumental.mp3"),bed);
            add(1,video?(song.Dual?"WithVocals.mp4":song.KeepVocals?"Karaoke.mp4":null):(song.KeepVocals?"Instrumental.mp3":"Original.singlight.mp3"),full||bed&&vocal);
            add(2,video?(song.ACappella?"ACappella.mp4":null):"ACappella.mp3",vocal||bed&&full);
        }
        pair=items.Count>=2?song:null;
        versionChange=true;
        try{
            var mode=Pick("BackingMode");
            mode.Visibility=pair==null?Visibility.Collapsed:Visibility.Visible;
            mode.ItemsSource=items;
            int index=alternate!=0?versionAudio.IndexOf(alternate):
                Enumerable.Range(0,versionsForSong.Count).FirstOrDefault(i=>versionAudio[i]==0&&SongKey.SameFile(versionsForSong[i],path));
            if(index<0&&pair!=null&&song.ACappella&&SongKey.SameFile(path,song.PathFor("ACappella.mp3")))index=items.IndexOf("A cappella");
            mode.SelectedIndex=pair==null?-1:Math.Max(0,index);
            SetFinalChoices(pair!=null&&output>=0&&output<items.Count?output:mode.SelectedIndex);
        }finally{versionChange=false;}
    }
 }
}
