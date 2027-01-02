using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace VoiceRoom {
 // All endpoint calls run on the recording UI thread. The WinMM worker only
 // records a peak, so a slow driver cannot stall the capture queue.
 internal interface IMicGain : IDisposable {
    float Read();
    void Set(float db);
 }
 internal interface ISoundSwitch : IDisposable {bool Muted{get;set;}}
 internal sealed class WindowsMic : IMicGain {
    // The default render device's System Sounds session is separate from
    // both Singlight's audio session and the endpoint master volume.
    [ComImport,Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessions {
        void GetAudioSessionControl();
        void GetSimpleAudioVolume();
        void GetSessionEnumerator(out ISessionList list);
    }
    [ComImport,Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionList {
        void GetCount(out int count);
        void GetSession(int index,[MarshalAs(UnmanagedType.IUnknown)]out object control);
    }
    [ComImport,Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionControl2 {
        void GetState(out int state);
        void GetDisplayName();void SetDisplayName();void GetIconPath();void SetIconPath();
        void GetGroupingParam();void SetGroupingParam();void RegisterAudioSessionNotification();
        void UnregisterAudioSessionNotification();void GetSessionIdentifier();void GetSessionInstanceIdentifier();
        void GetProcessId();
        // S_FALSE is also a successful HRESULT. Only S_OK is System Sounds.
        [PreserveSig] int IsSystemSoundsSession();
    }
    [ComImport,Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionVolume {
        void SetMasterVolume();void GetMasterVolume();
        void SetMute([MarshalAs(UnmanagedType.Bool)]bool mute,IntPtr context);
        void GetMute([MarshalAs(UnmanagedType.Bool)]out bool mute);
    }
    sealed class SoundSwitch : ISoundSwitch {
        internal ISessionVolume Volume;
        public bool Muted {
            get{bool value;Volume.GetMute(out value);return value;}
            set{Volume.SetMute(value,IntPtr.Zero);}
        }
        public void Dispose(){if(Volume!=null)Marshal.ReleaseComObject(Volume);Volume=null;}
    }
    internal static ISoundSwitch SystemSounds(){
        IDevices devices=null;IEndpoint device=null;object manager=null;ISessionList list=null;
        try{
            devices=(IDevices)new Enumerator();
            devices.GetDefaultAudioEndpoint(0,0,out device);
            Guid iid=typeof(ISessions).GUID;
            device.Activate(ref iid,23,IntPtr.Zero,out manager);
            ((ISessions)manager).GetSessionEnumerator(out list);
            int count;list.GetCount(out count);
            for(int i=0;i<count;i++){
                object item=null;
                try{
                    list.GetSession(i,out item);
                    var control=(ISessionControl2)item;
                    if(control.IsSystemSoundsSession()!=0)continue;
                    int state;control.GetState(out state);
                    if(state==2)continue; // expired
                    var result=new SoundSwitch{Volume=(ISessionVolume)item};
                    item=null;
                    return result;
                }catch(COMException){ /* a session may disappear during enumeration */ }
                finally{if(item!=null)Marshal.ReleaseComObject(item);}
            }
            return null;
        }finally{
            if(list!=null)Marshal.ReleaseComObject(list);
            if(manager!=null)Marshal.ReleaseComObject(manager);
            if(device!=null)Marshal.ReleaseComObject(device);
            if(devices!=null)Marshal.ReleaseComObject(devices);
        }
    }

    [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class Enumerator {}
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices {
        void EnumAudioEndpoints(int flow,int mask,out IntPtr devices);
        void GetDefaultAudioEndpoint(int flow,int role,out IEndpoint device);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)]string id,out IEndpoint device);
    }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEndpoint {
        void Activate(ref Guid iid,int context,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)]out object controller);
    }
    [ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVolume {
        void RegisterControlChangeNotify(IntPtr callback);
        void UnregisterControlChangeNotify(IntPtr callback);
        void GetChannelCount(out uint n);
        void SetMasterVolumeLevel(float db,IntPtr context);
        void SetMasterVolumeLevelScalar(float value,IntPtr context);
        void GetMasterVolumeLevel(out float db);
    }
    [DllImport("winmm.dll")] static extern int waveInGetID(IntPtr handle,out uint id);
    [DllImport("winmm.dll")] static extern int waveInMessage(IntPtr device,uint message,IntPtr value,IntPtr size);
    [DllImport("winmm.dll")] static extern int waveOutGetID(IntPtr handle,out uint id);
    [DllImport("winmm.dll")] static extern int waveOutMessage(IntPtr device,uint message,IntPtr value,IntPtr size);
    [DllImport("winmm.dll",EntryPoint="waveInMessage")] static extern int PreferredInput(IntPtr mapper,uint message,out uint id,out uint flags);
    [DllImport("winmm.dll",EntryPoint="waveOutMessage")] static extern int PreferredOutput(IntPtr mapper,uint message,out uint id,out uint flags);
    // GetID on a WAVE_MAPPER handle can report -1 even while audio works.
    // Resolve the default on every open, before choosing the device. Keep
    // checking the actual handle below for calibration and gain changes.
    internal static int ResolveIndex(int requested,bool input){
        if(requested!=-1)return requested;
        const uint DRVM_MAPPER_PREFERRED_GET=0x2015;
        var mapper=new IntPtr(-1);
        uint id,flags;
        int result=input?PreferredInput(mapper,DRVM_MAPPER_PREFERRED_GET,out id,out flags):
                         PreferredOutput(mapper,DRVM_MAPPER_PREFERRED_GET,out id,out flags);
        return result==0&&id<=Int32.MaxValue?(int)id:-1;
    }
    // Resolve the actual opened WinMM endpoint, even for Windows default.
    // Never fall back to changing a different device if resolution fails.
    internal static string Endpoint(IntPtr handle,bool input){
        uint id;
        if((input?waveInGetID(handle,out id):waveOutGetID(handle,out id))!=0||id==uint.MaxValue)return null;
        return EndpointId(id,input);
    }
    internal static string CaptureId(uint id){return EndpointId(id,true);}
    internal static string EndpointId(uint id,bool input){
        IntPtr device=(IntPtr)(long)id,buffer=Marshal.AllocHGlobal(4);
        try{
            if((input?waveInMessage(device,0x812,buffer,IntPtr.Zero):waveOutMessage(device,0x812,buffer,IntPtr.Zero))!=0)return null;
            int bytes=Marshal.ReadInt32(buffer);
            if(bytes<4||bytes>65536||bytes%2!=0)return null;
            buffer=Marshal.ReAllocHGlobal(buffer,(IntPtr)bytes);
            if((input?waveInMessage(device,0x811,buffer,(IntPtr)bytes):waveOutMessage(device,0x811,buffer,(IntPtr)bytes))!=0)return null;
            return Marshal.PtrToStringUni(buffer,bytes/2).TrimEnd('\0');
        }finally{Marshal.FreeHGlobal(buffer);}
    }
    IVolume volume;
    internal static WindowsMic Open(IntPtr handle){
        return OpenId(Endpoint(handle,true));
    }
    internal static WindowsMic OpenId(string endpoint){
        if(String.IsNullOrEmpty(endpoint))return null;
        IDevices devices=null;IEndpoint device=null;object control=null;
        try{
            devices=(IDevices)new Enumerator();
            devices.GetDevice(endpoint,out device);
            Guid iid=typeof(IVolume).GUID;
            device.Activate(ref iid,23,IntPtr.Zero,out control);
            var mic=new WindowsMic{volume=(IVolume)control};
            control=null;return mic;
        }finally{
            if(control!=null)Marshal.ReleaseComObject(control);
            if(device!=null)Marshal.ReleaseComObject(device);
            if(devices!=null)Marshal.ReleaseComObject(devices);
        }
    }
    public float Read(){float db;volume.GetMasterVolumeLevel(out db);return db;}
    public void Set(float db){volume.SetMasterVolumeLevel(db,IntPtr.Zero);}
    public void Dispose(){if(volume!=null)Marshal.ReleaseComObject(volume);volume=null;}
 }
 internal sealed class MicLevel : IDisposable {
    readonly IMicGain input;
    readonly float initial;
    float current;
    double next,quietSince=-1;
    bool paused,changed;
    internal string Message;
    internal MicLevel(IMicGain input){
        this.input=input;
        if(input==null){Unavailable();return;}
        try{
            current=initial=input.Read();
            if(!Finite(initial))Unavailable();
            else Message="Watching for loud notes.";
        }catch(Exception){Unavailable();}
    }
    static bool Finite(float v){return !float.IsNaN(v)&&!float.IsInfinity(v);}
    void Unavailable(){
        paused=true;Message="Auto level unavailable. Turn down your mic if the meter reaches red.";
    }
    internal void Watch(double peak,double seconds){
        if(paused)return;
        // Leave about 6 dB for the next peak. Limit total cuts and allow
        // gradual recovery only during sustained soft singing, never silence.
        if(peak<.02||peak>.19)quietSince=-1;
        else if(quietSince<0)quietSince=seconds;
        if(seconds<next)return;
        float change=peak>=.98?-6:peak>=.79?-4:peak>=.66?-2:
            quietSince>=0&&seconds-quietSince>=4?1:0;
        if(change==0)return;
        float target=Math.Max(initial-18,Math.Min(initial,current+change));
        if(Math.Abs(target-current)<.1)return;
        next=seconds+(change>0?2:.45);
        try{
            float actual=input.Read();
            if(!Finite(actual)||Math.Abs(actual-current)>.05){
                paused=true;changed=false;Message="Mic adjusted manually. Keeping your new level.";return;
            }
            input.Set(target);
            current=target;changed=true;
            current=input.Read();
            if(!Finite(current)||current>initial+.05||current<initial-18.5){
                input.Set(initial);changed=false;Unavailable();return;
            }
            if(Math.Abs(actual-current)<.05&&change<0){Unavailable();return;}
            Message=current<initial-.1?"Mic lowered by "+(initial-current).ToString("0.#")+" dB for loud notes.":"Watching for loud notes.";
        }catch(Exception){Unavailable();}
    }
    internal bool RestoreFailed;
    public void Dispose(){
        if(input==null)return;
        try{
            // An external adjustment always takes precedence.
            if(changed&&Math.Abs(input.Read()-current)<.05){
                input.Set(initial);
                RestoreFailed=Math.Abs(input.Read()-initial)>.1;
            }
        }catch(Exception){RestoreFailed=true;}
        finally{input.Dispose();changed=false;}
    }
 }
 // The existing observer owns the session mute. It waits for the actual
 // application process as well as Stop, so a crash still releases the mute.
 internal sealed class RecordingQuiet : IDisposable {
    readonly EventWaitHandle begin,end,ok,failed;
    static RecordingQuiet client;
    static EventWaitHandle Signal(string id,string name){
        return new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\SinglightSounds-"+id+name);
    }
    internal RecordingQuiet(string id){
        begin=Signal(id,"-begin");end=Signal(id,"-end");
        ok=Signal(id,"-ok");failed=Signal(id,"-failed");
    }
    public void Dispose(){begin.Dispose();end.Dispose();ok.Dispose();failed.Dispose();}
    internal static void Prepare(string id){
        try{client=new RecordingQuiet(id);}catch(Exception){client=null;}
    }
    internal static bool Request(bool mute){
        return client!=null&&client.Send(mute);
    }
    bool unavailable;
    internal bool Send(bool mute){
        if(unavailable)return false;
        try{
            (mute?begin:end).Set();
            int result=WaitHandle.WaitAny(new WaitHandle[]{ok,failed},750);
            if(result!=WaitHandle.WaitTimeout)return result==0;
            // Cancel a late start and never interpret a stale reply as the
            // next recording's acknowledgement.
            end.Set();
        }catch(Exception){}
        unavailable=true;return false;
    }
    internal static Thread Observe(string id,IntPtr process){
        var worker=new Thread(delegate(){
            try{
                using(var quit=new ManualResetEvent(false))
                using(var channel=new RecordingQuiet(id)){
                    quit.SafeWaitHandle=new Microsoft.Win32.SafeHandles.SafeWaitHandle(process,false);
                    channel.Serve(quit,WindowsMic.SystemSounds);
                }
            }catch(Exception ex){System.Diagnostics.Trace.WriteLine("Windows sounds unavailable: "+ex.Message);}
        });
        worker.IsBackground=true;worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();return worker;
    }
    internal void Serve(WaitHandle quit,Func<ISoundSwitch> open){
        ISoundSwitch owned=null;
        var wait=new WaitHandle[]{quit,begin,end};
        try{
            while(true){
                int action=WaitHandle.WaitAny(wait);
                if(action==0)return;
                try{
                    if(action==1){
                        if(owned==null){
                            var session=open();
                            if(session==null){failed.Set();continue;}
                            try{
                                if(!session.Muted){
                                    session.Muted=true;
                                    owned=session;
                                }
                            }finally{if(owned==null)session.Dispose();}
                        }
                    }else Restore(ref owned);
                    ok.Set();
                }catch(Exception){failed.Set();}
            }
        }finally{Restore(ref owned);}
    }
    static void Restore(ref ISoundSwitch owned){
        if(owned==null)return;
        if(owned.Muted)owned.Muted=false;
        owned.Dispose();owned=null;
    }
 }
 internal partial class Studio {
    string micWarning;
    bool quietRequested;
    void RestoreSounds(){
        if(!quietRequested)return;
        quietRequested=false;
        if(!RecordingQuiet.Request(false))micWarning="Check System Sounds in the Windows volume mixer. Singlight could not confirm restoration.";
    }
    bool recordingWithSpeakers;
    void InitMic(){
        var speakers=Get<CheckBox>("RecordingWithSpeakers");
        speakers.IsChecked=recordingWithSpeakers=Preferences.ReadSpeakers();
        speakers.Click+=async delegate{
            if(Locked||ToolsOpen){speakers.IsChecked=recordingWithSpeakers;return;}
            recordingWithSpeakers=speakers.IsChecked==true;
            bool persisted=Preferences.SaveSpeakers(recordingWithSpeakers);
            if(Have&&recordParts!=null&&activeTake!=null&&activeTake.Recorded){
                int wanted=selected;
                double at=VideoPosition(play==null?position:play.Seconds);
                bool compare=BestActive;
                protectedSource=composite=null;bestUnchanged=false;dirty=true;
                try{
                    await Render();
                    if(compare&&CanCompare())await CombineTakes(true);
                    Choose(wanted);
                    position=Math.Max(0,Math.Min(seconds,at-VideoPosition(0)));ShowPosition();
                    if(stage!=null)stage.ShowFrame(VideoPosition(position));
                }catch(Exception ex){Recover(ex);}
                finally{busy=false;Refresh();}
            }else RefreshMic(true);
            if(!persisted)Say("Speaker setting changed for this session only.");
        };
        var quiet=Get<CheckBox>("QuietWindows");
        quiet.IsChecked=Preferences.Data.QuietWindows;
        quiet.Click+=delegate{
            Preferences.Data.QuietWindows=quiet.IsChecked==true;
            if(!Preferences.Save())Say("Windows sound setting changed for this session only.");
        };
        var skip=Get<CheckBox>("SkipLongIntros");
        skip.IsChecked=Preferences.Data.SkipLongIntros;
        RoutedEventHandler introChanged=delegate{
            Preferences.Data.SkipLongIntros=skip.IsChecked==true;
            if(!Preferences.Save())Say("Intro setting changed for this session only.");
            Refresh();
        };
        skip.Checked+=introChanged;skip.Unchecked+=introChanged;
        var breaks=Get<CheckBox>("SkipLongInstrumentals");
        breaks.IsChecked=Preferences.Data.SkipLongInstrumentals;
        RoutedEventHandler breaksChanged=delegate{
            Preferences.Data.SkipLongInstrumentals=breaks.IsChecked==true;
            if(!Preferences.Save())Say("Instrumental setting changed for this session only.");
        };
        breaks.Checked+=breaksChanged;breaks.Unchecked+=breaksChanged;
        LinkSkips(Win,"TrackFirst","TrackBreaks");
        var box=Get<CheckBox>("AutoMic");
        box.IsChecked=Preferences.Data.AutoMic;
        box.Click+=delegate{
            Preferences.Data.AutoMic=box.IsChecked==true;
            if(!Preferences.Save())Say("Mic setting changed for this session only.");
            RefreshMic(true);
        };
    }
    void RefreshMic(bool idle){
        Get<CheckBox>("RecordingWithSpeakers").IsEnabled=idle&&!ToolsOpen;
        Get<CheckBox>("QuietWindows").IsEnabled=idle;
        Get<CheckBox>("SkipLongIntros").IsEnabled=idle;
        Get<CheckBox>("SkipLongInstrumentals").IsEnabled=idle;
        var box=Get<CheckBox>("AutoMic");box.IsEnabled=idle;
        var note=Label("InputInfo");
        var warning=PlaybackNotice??micWarning;
        note.Text=warning??(Recording&&rec.Auto!=null?rec.Auto.Message:"");
        note.Foreground=warning==null?BrushFor("UiSubtle"):coral;
        note.Visibility=note.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
    }
 }
}
