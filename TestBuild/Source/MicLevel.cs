using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace VoiceRoom {
 // All endpoint calls run on the recording UI thread. The WinMM worker only
 // records a peak, so a slow driver cannot stall the capture queue.
 internal interface IMicGain : IDisposable {
    float Read();
    void Set(float db);
 }
 internal sealed class WindowsMic : IMicGain {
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
 internal partial class Studio {
    string micWarning;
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
        var skip=Get<CheckBox>("SkipLongIntros");
        skip.IsChecked=Preferences.Data.SkipLongIntros;
        skip.Click+=delegate{
            Preferences.Data.SkipLongIntros=skip.IsChecked==true;
            if(!Preferences.Save())Say("Intro setting changed for this session only.");
            Refresh();
        };
        var breaks=Get<CheckBox>("SkipLongInstrumentals");
        breaks.IsChecked=Preferences.Data.SkipLongInstrumentals;
        breaks.Click+=delegate{
            Preferences.Data.SkipLongInstrumentals=breaks.IsChecked==true;
            if(!Preferences.Save())Say("Instrumental setting changed for this session only.");
        };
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
