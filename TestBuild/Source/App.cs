using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Anim=System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using System.Reflection;
using System.IO;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Collections.Generic;
using Path=System.IO.Path;
using Line=System.Windows.Shapes.Line;
[assembly:AssemblyTitle("Singlight Studio")]
[assembly:AssemblyDescription("Karaoke video maker, recorder and vocal mastering")]
[assembly:AssemblyVersion("3.1.567.0")]
namespace VoiceRoom {
 // Cut only the headphone feed. Keep absolute song positions for the
 // display and restore the missing frames in the mic take after recording.
 internal sealed class InstrumentalSkips {
    const int R=Audio.Rate;
    struct Gap {internal int At,Length;}
    readonly List<Gap> gaps=new List<Gap>();
    int removed;
    double lastEnd=-1;
    internal double[] BackingCues;
    internal void Add(double start,double end,double duration){
        if(!(start>=0&&end>=start&&end<=duration+.1))return;
        // Let the phrase decay for a second, blend for two, then leave
        // four clear seconds to hear the beat before the next entrance.
        if(lastEnd>=0&&start-lastEnd>=14){
            if(BackingCues!=null)for(int j=0;j+1<BackingCues.Length;j+=2){
                if(BackingCues[j]<start&&BackingCues[j+1]>lastEnd){lastEnd=end;return;}
            }
            int from=(int)Math.Round((lastEnd+2)*R);
            int to=(int)Math.Round((start-4-1)*R); // midpoint, one second before fade ends
            gaps.Add(new Gap{At=from-removed,Length=to-from});
            removed+=to-from;
        }
        lastEnd=Math.Max(lastEnd,end);
    }
    internal int SongFrame(int frame){
        int result=frame;
        foreach(var gap in gaps){
            if(frame<gap.At)break;
            result+=gap.Length;
        }
        return result;
    }
    // Make a fresh decision at the start of each crossfade. A seek into a
    // break deliberately plays it, and a running fade always finishes.
    internal static PreviewMap ForPreview(Arrangement score,Singlight.Project song,double duration,double start){
        var map=new InstrumentalSkips{BackingCues=song==null?null:song.BackingCues};
        foreach(var w in score.Words)if(w.End+1>=start)map.Add(w.Start,w.End,duration);
        return map.gaps.Count==0?null:new PreviewMap(map);
    }
    internal sealed class PreviewMap {
        readonly Gap[] pending,taken;
        int next,shift;
        volatile int used;
        internal PreviewMap(InstrumentalSkips map){
            pending=map.gaps.ToArray();taken=new Gap[pending.Length];
            int delta=0;
            for(int i=0;i<pending.Length;i++){
                pending[i].At+=delta;delta+=pending[i].Length;
            }
        }
        // Only the playback thread writes decisions. Publish the completed
        // entry before advancing the count read by the lyric and seek clocks.
        internal int Source(int frame,int count,bool enabled,out int jump,out int fade){
            jump=fade=0;
            while(next<pending.Length){
                var gap=pending[next];
                int phase=frame+shift-gap.At+R;
                if(phase+count<=0)break;
                if(phase<2*R&&(phase<=0||jumping)){
                    if(!jumping){
                        if(!enabled){next++;continue;}
                        taken[used]=new Gap{At=gap.At-shift,Length=gap.Length};
                        used++;jumping=true;
                    }
                    jump=gap.Length;fade=phase;break;
                }
                if(jumping)shift+=gap.Length;
                jumping=false;next++;
            }
            return frame+shift;
        }
        bool jumping;
        internal int SongFrame(int frame){
            int result=frame,n=used;
            for(int i=0;i<n&&frame>=taken[i].At;i++)result+=taken[i].Length;
            return result;
        }
    }
    internal static float FadeWeight(int frame,int length){
        float t=frame/(float)(length-1);
        return t*t*(3-2*t);
    }
    static void Fade(float[] x,int frame,int channels,bool after){
        const int n=480;
        for(int i=0;i<n;i++){
            int at=after?frame+i:frame-1-i;
            if(at<0||at>=x.Length/channels)break;
            for(int c=0;c<channels;c++)x[at*channels+c]*=i/(float)n;
        }
    }
    // Blend across the cut using audio from inside the skipped section.
    // Complementary gains keep correlated channels from peaking above either
    // source. Neither the song clock nor the microphone alignment moves.
    static void Crossfade(float[] source,float[] output,int from,int to,int at){
        int half=Math.Min(R,Math.Min(at,output.Length/2-at));
        for(int i=-half;i<half;i++){
            float mix=FadeWeight(i+half,2*half);
            for(int c=0;c<2;c++){
                float before=source[2*(from+i)+c],after=source[2*(to+i)+c];
                output[2*(at+i)+c]=before*(1-mix)+after*mix;
            }
        }
    }
    internal float[] Monitor(float[] stereo){
        if(removed==0)return stereo;
        var output=new float[stereo.Length-2*removed];
        int src=0,dst=0;
        foreach(var gap in gaps){
            int length=gap.At-dst;
            Array.Copy(stereo,2*src,output,2*dst,2*length);
            src+=length+gap.Length;dst=gap.At;
        }
        Array.Copy(stereo,2*src,output,2*dst,output.Length-2*dst);
        int shift=0;
        foreach(var gap in gaps){
            int from=gap.At+shift;
            Crossfade(stereo,output,from,from+gap.Length,gap.At);
            shift+=gap.Length;
        }
        return output;
    }
    internal float[] Restore(float[] mic,int origin){
        int extra=SongFrame(origin+mic.Length-1)-(origin+mic.Length-1);
        if(extra==0)return mic;
        var output=new float[mic.Length+extra];
        int src=0,dst=0;
        foreach(var gap in gaps){
            int at=gap.At-origin;
            if(at>=mic.Length)break;
            int n=at-src;
            Array.Copy(mic,src,output,dst,n);
            dst+=n;src=at;
            Fade(output,dst,1,false);
            dst+=gap.Length;
        }
        Array.Copy(mic,src,output,dst,mic.Length-src);
        int shift=0;
        foreach(var gap in gaps){
            if(gap.At-origin>=mic.Length)break;
            shift+=gap.Length;
            Fade(output,gap.At-origin+shift,1,true);
        }
        return output;
    }
 }
 internal partial class Studio {
    public Window Win;
    KaraokePane maker;
    TabControl pages;
    bool OnRecord{get{return pages.SelectedIndex==1;}}
    T Get<T>(string name) where T:FrameworkElement{return (T)Win.FindName(name);}
    TextBlock Label(string n){return Get<TextBlock>(n);}
    Button Btn(string n){return Get<Button>(n);}
    ComboBox Pick(string n){return Get<ComboBox>(n);}
    Slider Slide(string n){return Get<Slider>(n);}
    public static Brush BrushFor(string role){return StudioColors.Get(role);}
    static Brush mint=BrushFor("AccentText"), coral=BrushFor("Coral"),lilac=BrushFor("Second"),gray=BrushFor("Control"),ink=BrushFor("OnSecond");
    string root,backName;
    byte[] guide;
    Singlight.Recognition recognition;
    System.Threading.CancellationTokenSource identifying;
    bool programName,managedName;
    readonly string offlineFlag=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Singlight Studio","lyrics-search.off");
    bool OnlineEnabled{get{return Get<CheckBox>("AutoLyrics").IsChecked==true;}}
    int edited;
    bool unsaved;
    bool[] saved=new bool[3];
    readonly string[] versions={"Original","Mastered","Mix"};
    float[] Samples(int i){return i==0?source:result==null?null:i==1?result.Vocal:result.Mix;}
    int Channels(int i){return i==0?1:i==1?result.VocalChannels:2;}
    Effects fx=Effects.Preset(0);
    bool settingPreset;
    int selected=1;
    Result result;
    float[] source,back,finalAudio;
    // back is the song preview and headphones. Only the output path uses MixMusic.
    float[] MixMusic{get{return finalAudio??back;}}
    double seconds,position;
    int recordingStart,takeStart;
    internal static int IntroCue(bool enabled,double first,double length,int countIn=0,double[] backing=null){
        if(backing!=null)for(int i=0;i+1<backing.Length;i+=2)if(backing[i]>=0)first=Math.Min(first,backing[i]);
        if(!enabled||!(first>=10&&first+countIn<length))return 0;
        return (int)Math.Round((first+countIn-4)*Audio.Rate);
    }
    InstrumentalSkips breaks;
    InstrumentalSkips RecordingBreaks(){
        if(!Preferences.Data.SkipLongInstrumentals||!HasTrack||punch!=null)return null;
        var song=recordParts!=null?recordParts.Song:songProject;
        var map=new InstrumentalSkips{BackingCues=song==null?null:song.BackingCues};
        double length=back.Length/96000.0;
        if(recordParts!=null){
            foreach(var word in recordParts.Score.Words)map.Add(word.Start,word.End,length);
        }else if(songProject!=null&&songProject.Lines!=null){
            int offset=VideoStage.Candidate(backingPath)?3:0;
            foreach(var line in songProject.Lines)map.Add(line.A+offset,line.B+offset,length);
        }
        return map;
    }
    int RecordCue(){
        if(!HasTrack||!Preferences.Data.SkipLongIntros)return 0;
        if(recordParts!=null)return recordParts.Score.Words.Length==0?0:IntroCue(true,recordParts.Score.Words[0].Start,back.Length/96000.0,0,recordParts.Song==null?null:recordParts.Song.BackingCues);
        if(songProject==null||songProject.Lines==null||songProject.Lines.Count==0)return 0;
        // Only a Singlight video has the extra three-second countdown.
        bool movie=VideoStage.Candidate(backingPath);
        return IntroCue(true,songProject.Lines[0].A,back.Length/96000.0,movie?3:0,songProject.BackingCues);
    }
    bool busy,dirty,clipped;
    Device rec,play;
    VideoStage stage;
    double VideoPosition(double secondsInTake){
        if(result==null||selected==0)return secondsInTake+(HasTrack?takeStart-takeDelay:0)/48000.0;
        return secondsInTake+(selected==2?result.MixFrom:result.Shift)/48000.0;
    }
    double? VideoClock(){
        if(Recording)return play!=null?play.Seconds:back.Length/96000.0;
        return play==null?(double?)null:VideoPosition(play.Seconds);
    }
    void ClearVideo(){ClearParts();if(stage!=null){stage.Dispose();stage=null;}}
    Canvas wave;
    Line cursor;
    List<double> points=new List<double>();
    DispatcherTimer tick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};
    bool Recording{get{return rec!=null;}}
    bool Have{get{return source!=null;}}
    bool HasTrack{get{return back!=null;}}
    bool Locked{get{return busy||Recording||calibration!=null;}}
    static string Time(double t){return string.Format("{0:00}:{1:00}.{2}",(int)(t/60),(int)t%60,(int)(t*10)%10);}
    public Studio(string customRoot){
        var asm=Assembly.GetExecutingAssembly();
        using(var stream=asm.GetManifestResourceStream("Studio.xaml"))Win=(Window)XamlReader.Load(stream);
        using(var s=asm.GetManifestResourceStream("Room.ico"))Win.Icon=BitmapFrame.Create(s,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        Application.Current.Resources["RecordingIndicator"]=Win.Resources["RecordingIndicator"];
        Application.Current.Resources[typeof(Button)]=Win.Resources[typeof(Button)];
        Application.Current.Resources[typeof(ComboBox)]=Win.Resources[typeof(ComboBox)];
        Application.Current.Resources[typeof(ComboBoxItem)]=Win.Resources[typeof(ComboBoxItem)];
        Application.Current.Resources[typeof(CheckBox)]=Win.Resources[typeof(CheckBox)];
        Application.Current.Resources[typeof(ToolTip)]=Win.Resources[typeof(ToolTip)];
        PointerBars.Install();
        InitAppearance();InitCaption(asm.GetName().Version);
        Win.SourceInitialized+=delegate{ThemeCaption(Win);};
#if !PREVIEW
        Win.WindowState=WindowState.Maximized;
#endif
        Win.Width=Math.Min(1460,SystemParameters.WorkArea.Width*.95);Win.Height=Math.Min(864,SystemParameters.WorkArea.Height*.95);
        root=customRoot??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),"Singlight Studio");
        if(customRoot==null&& !Path.IsPathRooted(root))root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Singlight Studio");
        if(customRoot==null&&Directory.Exists(Preferences.Data.AudioFolder))root=Preferences.Data.AudioFolder;
        wave=Get<Canvas>("Wave");
        var devices=Device.Inputs();var mic=Pick("Mic");
        mic.ItemsSource=devices;
        mic.SelectedIndex=Math.Max(0,Array.IndexOf(devices,Preferences.Data.InputDevice));
        mic.SelectionChanged+=delegate{
            Preferences.Data.InputDevice=mic.SelectedIndex>0?mic.SelectedItem as string:null;
            if(!Preferences.Save())Say("This input device selection will last for this session.");
        };
        Pick("Tone").ItemsSource=Effects.Names;Pick("Tone").SelectedIndex=0;
        pages=Get<TabControl>("Pages");
        maker=new KaraokePane(Win,SendToRecorder);
        maker.ArtworkChanged=FollowArtist;
        maker.BeforePlayback=delegate{PauseRecordAudio();if(livePane!=null)livePane.PauseAudio();};
        maker.LiveOpen=file=>OpenParts(file);
        maker.CanChangeHarmony=()=>!Locked&&!ToolsOpen;
        maker.HarmonyChanged=ChangeHarmony;
        maker.RevealCreated=file=>SongReveal.Play(Win,Get<Grid>("StudioSurface"),()=>{
            if(!Win.IsLoaded||pages.SelectedIndex!=0)return null;
            if(NeedsSave||Locked||ToolsOpen||!Win.IsEnabled||OtherTabPlaying||play!=null||trackPreview!=null||(stage!=null&&stage.Previewing)){
                maker.RecordLater();
                return null;
            }
            pages.SelectedIndex=1;
            return LoadSessionAsync(file);
        });
        InitProjects();
        InitTrackPreview();

        maker.CompletedSound=delegate{
            if(!Locked&&play==null&&trackPreview==null&&(stage==null||!stage.Previewing)&&(livePane==null||!livePane.IsPlaying))FinishTone.Play(maker.Revealing);
        };
        pages.Loaded+=delegate{PositionPageSelector(false);};
        pages.PreviewMouseLeftButtonDown+=GrabPageSelector;
        pages.PreviewMouseMove+=DragPageSelector;
        pages.PreviewMouseLeftButtonUp+=(o,e)=>{
            if(pageDrag==null)return;
            e.Handled=true;
            FinishPageDrag(true,e.GetPosition(pages).X);
        };
        pages.LostMouseCapture+=delegate{if(!pages.IsMouseCaptured)FinishPageDrag(false,0);};
        Win.Deactivated+=delegate{FinishPageDrag(false,0);};
        pages.SelectionChanged+=(o,e)=>{
            if(e.Source!=pages)return;
            if(selectingDragTab){SwitchPage();return;}
            FinishPageDrag(false,0);
            bool click=!snappingPage&&(pages.IsMouseOver&&Mouse.LeftButton==MouseButtonState.Pressed||
                pages.IsKeyboardFocusWithin||Keyboard.Modifiers==ModifierKeys.Control);
            PositionPageSelector(true,click);SwitchPage();
        };
        Win.PreviewKeyDown+=(o,e)=>{
            if(pageDrag!=null&&e.Key==Key.Escape){FinishPageDrag(false,0,true);e.Handled=true;return;}
            // While the editor is covered, a skip key must not also start
            // playback, open a second song or switch tabs behind the veil.
            if(maker.Revealing&&e.Key!=Key.System){e.Handled=true;return;}
            if(Keyboard.Modifiers!=ModifierKeys.Control||e.IsRepeat)return;
            int index=e.Key==Key.Tab?(pages.SelectedIndex+1)%pages.Items.Count:e.Key==Key.D1?0:e.Key==Key.D2?1:e.Key==Key.D3?2:e.Key==Key.D4?3:-1;
            if(index<0||Locked||ToolsOpen)return;
            if(pageDrag==null&&((TabItem)pages.Items[index]).IsEnabled)
                PositionPageSelector(true,index!=pages.SelectedIndex,index);
            e.Handled=true;
        };
        foreach(string n in new[]{"Room","Reduce","Music","VoiceGain"})Slide(n).ValueChanged+=delegate{Change();};
        foreach(string name in new[]{"VoiceGain","Music"}){
            var gain=Slide(name);
            MouseButtonEventHandler reset=(s,e)=>{
                if(!gain.IsEnabled)return;
                gain.Value=100;e.Handled=true;
            };
            gain.PreviewMouseRightButtonDown+=reset;
        }
        var masterMix=Get<CheckBox>("MasterMix");
        masterMix.IsChecked=Preferences.Data.MasterMix;
        masterMix.Click+=delegate{Preferences.Data.MasterMix=masterMix.IsChecked==true;Change();};
        var mute=Get<CheckBox>("MuteBetweenLyrics");
        mute.IsChecked=Preferences.Data.MuteBetweenLyrics;
        mute.Click+=delegate{Preferences.Data.MuteBetweenLyrics=mute.IsChecked==true;Change();};
        Get<CheckBox>("Filters").Click+=delegate{Change();};
        InitListeningVolumes();
        Btn("Record").Click+=delegate{Toggle();};
        Btn("Play").Click+=delegate{Listen();};
        Btn("Rewind").Click+=delegate{Seek(0);};
        Btn("Track").Click+=delegate{Track();};
        Btn("Video").Click+=delegate{if(stage!=null)stage.Show();};
        Btn("Import").Click+=delegate{Import();};InitComp();
        Btn("Folder").Click+=delegate{try{Process.Start("explorer.exe","\""+(Directory.Exists(root)?root:Path.GetDirectoryName(root))+"\"");}catch(Exception e){Alert(e);}};
        Btn("Apply").Click+=delegate{Apply();};
        Btn("Export").Click+=delegate{Export();};
        Btn("CreateVideo").Click+=delegate{CreateVideo();};
        Get<Grid>("TakeControls").SizeChanged+=delegate{LayoutTakeControls();};
        var online=Get<CheckBox>("AutoLyrics");
        online.IsChecked=!File.Exists(offlineFlag);
        Action lookupStatus=()=>{Label("LookupStatus").Text=OnlineEnabled?"Lyric search on":"Lyric search off";};
        lookupStatus();online.Click+=delegate{
            lookupStatus();
            if(!OnlineEnabled&&identifying!=null){ForgetRecognition();Refresh();}
            Say(OnlineEnabled?"Online identification sends a short phrase to Genius. Melody settings are separate.":"Automatic lyrics search off. Melody settings are separate.");
#if !PREVIEW
            try{
                if(OnlineEnabled){if(File.Exists(offlineFlag))File.Delete(offlineFlag);}
                else{Directory.CreateDirectory(Path.GetDirectoryName(offlineFlag));File.WriteAllText(offlineFlag,"off");}
            }catch{Say("The lyrics search preference changed for this session only.");}
#endif
        };
        InitTools();
        Btn("IdentifySong").Click+=delegate{Recognize(true);};
        foreach(string field in new[]{"Artist","Title"})Get<TextBox>(field).TextChanged+=delegate{
            if(!programName){managedName=false;edited++;}
        };
        for(int i=0;i<3;i++){int j=i;Btn(new[]{"Original","Vocal","Mix"}[j]).Click+=delegate{SelectVersion(j);};}
        InitWaveEditor();
        Win.PreviewKeyDown+=(s,e)=>{if(OnRecord&&!ToolsOpen&&Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.R){e.Handled=true;if(!e.IsRepeat&&!busy)Toggle();}};
        Win.PreviewKeyDown+=(s,e)=>{if(OnRecord&&!ToolsOpen&&Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.S){e.Handled=true;if(!e.IsRepeat&&Btn("Export").IsEnabled)Export();}};
#if !PREVIEW && !VERIFYAUDIO
        Btn("Feedback").Click+=delegate{
            Get<System.Windows.Controls.Primitives.Popup>("SettingsPopup").IsOpen=false;
            const string url="https://antonbwxp-blip.github.io/Singlight/feedback.html";
            var version=typeof(Studio).Assembly.GetName().Version;
            string target=url+"#v="+version.ToString(version.Build>0?3:2);
            try{
                using(var browser=Process.Start(new ProcessStartInfo(target){UseShellExecute=true})){}
            }catch(System.ComponentModel.Win32Exception){
                Say("Could not open a browser. Open "+url+" to send feedback.");
            }catch(InvalidOperationException){
                Say("Open "+url+" in your browser to send feedback.");
            }
        };
#if !PARTCHECK
        Updates.Attach(Win,Btn("UpdateMenu"));
#endif
#endif
        Win.Closing+=(s,e)=>{
            if(calibration!=null)calibration.Cancel();
            if(busy){e.Cancel=true;Say("Please wait until the current operation finishes.");return;}
            if(maker.Busy){e.Cancel=true;maker.Cancel(true);return;}
            if(Recording){e.Cancel=true;Toggle();return;}
            if(ToolsOpen)CloseTools();
            if(livePane!=null&&!livePane.Close()){e.Cancel=true;return;}
            RememberWorkspace();
            CrashReports.Mark(Activity.Closing);
            FinishTone.Stop();CancelUpdate();StoreSettings();maker.Dispose();
            StopWaveFrames();ForgetRecognition();StopPlaying();tick.Stop();ClearVideo();
        };
        wave.SizeChanged+=delegate{if(Have&&!Recording&&Samples(selected)!=null){Draw(Samples(selected),Channels(selected));ShowPosition();}};
        settle.Tick+=delegate{FinishEdit();};
        InitInsights();InitRack();InitSessions();InitRecordSize();
        tick.Tick+=delegate{Tick();};tick.Start();
        Refresh();
    }
    void Alert(Exception ex){
#if PREVIEW || PARTCHECK
        if(!Win.ShowInTaskbar)throw new InvalidOperationException("Unattended session stopped",ex);
#endif
        Say(ex.Message);MessageBox.Show(Win,ex.Message,"Singlight Studio",MessageBoxButton.OK,MessageBoxImage.Information);
    }
    void Say(string message){Label("Status").Text=message;Label("Status").ToolTip=message;}
    void State(string message,Brush b){Label("State").Text=message;Get<Ellipse>("Lamp").Fill=b;}
    // The audio thread and automatic mic gain still see the original peaks.
    // Hold brief attacks across UI ticks and interpolate in the displayed dB scale.
    internal sealed class InputDisplay {
        internal double Db=-60;
        internal bool Hot{get{return warning>0;}}
        double latest=-60,target=-60,hold,warning;
        internal void Peak(double peak){
            latest=Math.Min(0,20*Math.Log10(Math.Max(.001,peak)));
            if(latest>=target){target=latest;hold=.055;}
            if(peak>.95)warning=.32;
        }
        internal void Frame(double seconds){
            double dt=Math.Max(0,Math.Min(.10,seconds));
            warning=Math.Max(0,warning-dt);
            if(hold>0){
                double held=Math.Min(dt,hold);
                Advance(held);hold-=held;dt-=held;
            }
            if(hold<=0)target=latest;
            Advance(dt);
        }
        void Advance(double dt){
            double tau=target>Db?.048:.22;
            Db+=(target-Db)*(1-Math.Exp(-dt/tau));
            if(Math.Abs(target-Db)<.045)Db=target;
        }
    }
    InputDisplay inputDisplay=new InputDisplay();
    readonly RectangleGeometry meterClip=new RectangleGeometry(Rect.Empty,4,4);
    TimeSpan meterLabelAt;
    void ResetMeter(){
        inputDisplay=new InputDisplay();
        meterLabelAt=TimeSpan.Zero;
        var bar=Get<Border>("Meter");
        bar.Clip=meterClip;meterClip.Rect=Rect.Empty;
        bar.SetResourceReference(Border.BackgroundProperty,"SlAccent");
        Label("MeterText").Text="— dB";
    }
    void MeterFrame(TimeSpan now,double dt){
        bool hot=inputDisplay.Hot;
        inputDisplay.Frame(dt);
        var bar=Get<Border>("Meter");
        if(hot&&!inputDisplay.Hot)bar.SetResourceReference(Border.BackgroundProperty,"SlAccent");
        if(!bar.IsVisible)return;
        double width=bar.ActualWidth*(inputDisplay.Db+60)/60;
        meterClip.Rect=new Rect(0,0,width,bar.ActualHeight);
        if(now>=meterLabelAt){
            Label("MeterText").Text=inputDisplay.Db<=-60?"— dB":inputDisplay.Db.ToString("0")+" dB";
            meterLabelAt=now+TimeSpan.FromMilliseconds(100);
        }
    }
    internal static string PlaybackLabel(bool playing,bool have,int version,bool wet){
        if(playing)return "\u2161   Pause";
        string action=!have||version==2?"Play mastered mix":version==0?"Play original":
            wet?"Play mastered vocal":"Play dry vocal";
        return "\u25B6   "+action;
    }
    void Refresh(){
        bool idle=!Locked;
        UpdateInsights();RefreshTools(idle);if(ready){ShowCoach();RefreshSessions(idle);}
        Get<TabItem>("ProjectsTab").IsEnabled=idle&&!takingInEditor&&!remixingLive;
        Get<TabItem>("LiveTab").IsEnabled=idle||takingInEditor||remixingLive;
        Get<TabItem>("RecordTab").IsEnabled=!takingInEditor&&!remixingLive;
        RefreshTrackPreview(idle);RefreshComp(idle);
        Btn("Melody").IsEnabled=idle;
        Btn("IdentifySong").IsEnabled=idle&&Have;
        Btn("IdentifySong").Content=identifying!=null?"Stop identifying":recognition!=null?"Review matches":"Identify song";
        Btn("Record").IsEnabled=calibration==null&&(!busy||separating!=null);
        Btn("Record").Content=separating!=null?"Cancel split":Recording?"Recording":PunchArmed?"Punch in":Have?"New take":"Record";
        Btn("Record").Tag=Recording?"Recording":null;
        Get<TabItem>("Maker").IsEnabled=idle&&!takingInEditor;
        Btn("Track").IsEnabled=Btn("Import").IsEnabled=Pick("Mic").IsEnabled=idle;
        Slide("Monitor").IsEnabled=idle||(Recording&&HasTrack);
        Btn("Track").Visibility=HasTrack?Visibility.Collapsed:Visibility.Visible;
        Btn("RecordFull").Visibility=Get<StackPanel>("RecordLyricSize").Visibility=recordDisplay!=null?Visibility.Visible:Visibility.Collapsed;
        Btn("Video").Visibility=stage==null||stage.Visible?Visibility.Collapsed:Visibility.Visible;
        Btn("Video").IsEnabled=!busy;
        if(stage!=null)stage.Controls(busy||calibration!=null,Recording);
        Label("TrackName").Text=!HasTrack?"Backing track":recordParts!=null?recordParts.Song.DisplayName:songProject!=null&&songProject.ProjectName!=null?songProject.DisplayName:backName;
        var tip=Label("TrackTip");
        tip.Text=!HasTrack?"Optional backing track":stage!=null?Time(back.Length/96000.0)+"   Use headphones.":
            recordParts!=null&&recordParts.Song.UsingUltra?"Ultra instrumental":"";
        tip.Visibility=tip.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        Label("TrackName").ToolTip=backName;
        bool live=play!=null&&play.Feed!=null;
        Btn("Apply").IsEnabled=idle&&Have&&dirty&&!live;
        Btn("Apply").Visibility=Btn("Apply").IsEnabled?Visibility.Visible:Visibility.Collapsed;
        RefreshMic(idle);
        Btn("Export").IsEnabled=Btn("Play").IsEnabled=Btn("Rewind").IsEnabled=idle&&Have&&Samples(selected)!=null;
        Btn("RecordArt").IsEnabled=idle&&!ToolsOpen&&recordParts!=null;
        Btn("CreateVideo").IsEnabled=idle&&!ToolsOpen&&recordParts!=null&&recordDisplay!=null;
        Get<CheckBox>("MuteBetweenLyrics").IsEnabled=idle&&recordParts!=null;
        Get<CheckBox>("Filters").IsEnabled=idle;
        bool filters=Get<CheckBox>("Filters").IsChecked==true;

        RefreshRack(idle,filters);
        Pick("BackingMode").IsEnabled=Pick("FinalMode").IsEnabled=Slide("VoiceGain").IsEnabled=idle&&HasTrack;
        bool wet=filters&&fx.AnyGroup&&(!fx.EssentialsOn||fx.Wet>0);
        Btn("Play").Content=PlaybackLabel(play!=null,Have,selected,wet);
        Btn("Vocal").Content=versions[1]=wet?"Mastered":"Dry vocal";
        Btn("Export").ToolTip=(RecordingLevel.Applies(selected,result)?
            "Export at -14 LUFS with a -1 dB true-peak ceiling":selected==0&&activeTake!=null&&activeTake.Key!=sessionKey?"Export the original recording in its recorded key":"Export without loudness adjustment")+"  ·  WAV or MP3  ·  Ctrl + S";
        Get<CheckBox>("MasterMix").IsEnabled=idle&&HasTrack;
        Slide("Music").IsEnabled=idle&&HasTrack;
        for(int i=0;i<3;i++){
            var b=Btn(new[]{"Original","Vocal","Mix"}[i]);
            b.IsEnabled=idle&&Have&&(i!=2||HasTrack);
            b.Tag=Have&&i==selected;
            System.Windows.Automation.AutomationProperties.SetItemStatus(b,Have&&i==selected?"Selected":"");
        }
        Get<StackPanel>("Hint").Visibility=Have||Locked?Visibility.Hidden:Visibility.Visible;
        int cue=RecordCue();
        Label("ReadyHint").Text=cue>0?"Record starts at "+StampTrack(cue/48000.0)+", four seconds before the first lyric. Your mix keeps the intro.":stage!=null?"Preview the video or press Record to sing from the start.":
            HasTrack?"Preview the song above or press Record to sing from the start.":"Record your voice solo or add a backing track above.";
        Get<ProgressBar>("Progress").Visibility=busy?Visibility.Visible:Visibility.Hidden;
        UpdateEditor();
        if(idle)State(trackPreview!=null?"Preview":play!=null?"Playing":!Have?"Ready":saved[selected]?versions[selected]+" saved":TakeSaved?"Take saved":activeTake!=null&&activeTake.SaveFailed?"Save failed":"Session only",Have&&play==null&&!saved[selected]&&!TakeSaved?coral:mint);
    }
    void Change(){
        if(settingPreset)return;
        if(ready){ClearSmart();persist.Stop();persist.Start();}
        Label("RoomText").Text=Slide("Room").Value+"%";Label("ReductionText").Text=Slide("Reduce").Value+"%";
        if(Have)EditSound();
        Refresh();
    }
    Settings Config(){
        var current=fx.Copy();current.Reverb=(int)Slide("Room").Value;
        var plan=recordParts!=null&&recordParts.FinalMode==0?recordParts.Plan:null;
        var gate=recordParts!=null&&Get<CheckBox>("MuteBetweenLyrics").IsChecked==true?
            recordParts.MicGate:null;
        return new Settings{MasterMix=Get<CheckBox>("MasterMix").IsChecked==true,Lyrics=gate,BreathCues=recordParts==null?null:recordParts.Score,
            ChoirCues=recordParts!=null&&(recordParts.FinalMode==0||recordParts.FinalMode==3)&&recordParts.Song!=null&&!recordParts.Song.SkipHarmonies?recordParts.Score:null,Shape=recordParts!=null?recordParts.Audio.Shape:null,Parts=plan,SingerEntries=plan!=null?plan.MyEntries:null,BackingOverlaps=plan!=null?plan.Overlaps:null,
            TakeStart=HasTrack?takeStart:0,MicDelay=HasTrack?takeDelay:0,Study=result!=null&&result.Input!=null&&result.Input.Target==RenderInput&&result.ReferenceGuide==guide&&result.Lyrics==gate&&(gate==null||result.LyricDelay==(takeShift??0))?result.Study:null,SongGuide=guide,Personal=CurrentProfile(),CutIn=cutIn,CutOut=cutOut,TrimMusic=trimMusic,Voice=(int)Slide("VoiceGain").Value,Fx=current,Reduction=(int)Slide("Reduce").Value,Music=(int)Slide("Music").Value,Delay=takeShift??0,AutoTiming=HasTrack&&!takeShift.HasValue,Trim=true,Bypass=Get<CheckBox>("Filters").IsChecked!=true};
    }
    bool NeedsSave{get{return Have&&(unsaved||!saved[selected]);}}
    // Whole-take peaks use a constant physical pitch. Distributing spare
    // pixels across hundreds of strokes makes a visible band of soft edges.
    internal struct WaveBarGrid {
        internal readonly int Count;
        internal readonly double First,Step,Thickness;
        internal WaveBarGrid(double width,double scale,double origin){
            int pitch=Math.Max(2,(int)Math.Round(3*scale,MidpointRounding.AwayFromZero));
            int bar=Math.Max(1,Math.Min(pitch-1,(int)Math.Round(pitch*.64)));
            double left=Math.Ceiling(origin-1e-6),right=Math.Floor(origin+width*scale+1e-6);
            Count=Math.Max(1,(int)((right-left+pitch-bar)/pitch));
            double spare=right-left-(Count-1)*pitch-bar;
            First=(left-origin+Math.Floor(spare*.5)+bar*.5)/scale;
            Step=pitch/scale;Thickness=bar/scale;
        }
    }
    WaveBarGrid OverviewGrid(double width){
        var source=PresentationSource.FromVisual(wave);
        var root=source==null?null:source.RootVisual as Visual;
        if(root==null||source.CompositionTarget==null)return new WaveBarGrid(width,1,0);
        // Include workspace zoom as well as Windows display scaling.
        var map=wave.TransformToAncestor(root);
        var pixels=source.CompositionTarget.TransformToDevice;
        double x=pixels.Transform(map.Transform(new Point())).X;
        double dx=pixels.Transform(map.Transform(new Point(1,0))).X-x;
        return new WaveBarGrid(width,dx>0?dx:1,x);
    }
    WeakReference peakSource=new WeakReference(null);
    double[] cachedPeaks;
    int peakBegin,peakLimit;
    void Draw(float[] data,int ch){
        // A take started in Live lyrics can finish before the Record
        // waveform has ever been measured. Its duration is already known.
        seconds=data.Length/(double)(48000*ch);Label("Length").Text=Time(seconds);
        if(waveVersion!=selected){
            markStart=markEnd=-1;viewStart=viewSpan=0;waveVersion=selected;
        }
        viewStart=Math.Max(0,Math.Min(viewStart,seconds-SpanSeconds));
        wave.Children.Clear();double h=wave.ActualHeight,w=wave.ActualWidth;
        if(w<1){cursor=null;ShowPosition();return;}
        for(int i=1;i<16;i++)wave.Children.Add(new Line{X1=w*i/16,X2=w*i/16,Y1=8,Y2=h-8,Stroke=BrushFor("Line"),StrokeThickness=1});
        var shape=new StreamGeometry();
        int begin=(int)Math.Round(viewStart*48000),limit=Math.Min(data.Length/ch,(int)Math.Round((viewStart+SpanSeconds)*48000));
        int len=limit-begin;
        bool detail=len<=w*2;
        double stroke=detail?1.5:1;
        using(var ctx=shape.Open()){
            if(detail){
                for(int j=0;j<len;j++){
                    double v=data[(begin+j)*ch];
                    if(ch==2)v=(v+data[(begin+j)*ch+1])*.5;
                    var pt=new Point(w*j/Math.Max(1,len-1),h*.5-Math.Max(1,h*.5-9)*v);
                    if(j==0)ctx.BeginFigure(pt,false,false);else ctx.LineTo(pt,true,false);
                }
            }else{
                int cols=Math.Max(1,(int)w);
                double step=w/cols,first=step*.5;
                if(viewSpan<=0){
                    var grid=OverviewGrid(w);
                    cols=grid.Count;first=grid.First;step=grid.Step;stroke=grid.Thickness;
                }
                if(peakSource.Target!=data||cachedPeaks==null||cachedPeaks.Length!=cols||peakBegin!=begin||peakLimit!=limit){
                    peakSource.Target=data;cachedPeaks=new double[cols];peakBegin=begin;peakLimit=limit;
                    for(int k=0;k<cols;k++){
                        double amp=0;
                        int lo=ch*(begin+(int)((long)k*len/cols)),hi=ch*(begin+(int)((long)(k+1)*len/cols));
                        for(int j=lo;j<hi;j++)amp=Math.Max(amp,Math.Abs(data[j]));
                        cachedPeaks[k]=Math.Pow(amp,.68);
                    }
                }
                for(int k=0;k<cols;k++){
                    double height=Math.Max(.9,cachedPeaks[k]*Math.Max(1,h*.5-9)),x=first+k*step;
                    ctx.BeginFigure(new Point(x,h*.5-height),false,false);ctx.LineTo(new Point(x,h*.5+height),true,false);
                }
            }
        }
        shape.Freeze();wave.Children.Add(new System.Windows.Shapes.Path{Data=shape,Stroke=selected==0?BrushFor("Subtle"):selected==1?lilac:mint,StrokeThickness=stroke});
        markBand=new Rectangle{Fill=BrushFor("Second"),Opacity=.35,Height=h,IsHitTestVisible=false};
        wave.Children.Add(markBand);DrawWaveMarks(h);UpdateEditor();
        cursor=new Line{RenderTransform=cursorMove,Stroke=coral,Y1=2,Y2=h-2,StrokeThickness=2};wave.Children.Add(cursor);
        ShowPosition();
    }
    void ShowPosition(){
        if(recordDisplay!=null&&play==null&&trackPreview==null&&Have&&!Recording)trackTime=Math.Max(0,Math.Min(TrackSeconds,VideoPosition(position)));
        Label("Clock").Text=viewSpan>0?FineTime(position):Time(position);
        if(cursor!=null){
            if(play!=null&&!Recording)FollowWave(play);
            else cursorMove.X=WaveX(position);
        }
        if(Have)WordCursor(VideoPosition(position));
        if(Have&&!Recording&&viewSpan>0)Label("Length").Text=FineTime(viewStart)+" - "+FineTime(viewStart+SpanSeconds);
    }
    // Keep completed waveform strips on the compositor. Only the last
    // strip changes as new capture blocks arrive.
    Canvas liveWave;
    readonly TranslateTransform cursorMove=new TranslateTransform(),waveMove=new TranslateTransform();
    readonly RectangleGeometry waveReveal=new RectangleGeometry();
    int firstBar=-1,lastWaveBlocks;
    double waveHeight,scrollWidth;
    void EndWaveScroll(){
        if(!waveMove.HasAnimatedProperties)return;
        double left=waveMove.X;
        waveMove.BeginAnimation(TranslateTransform.XProperty,null);
        waveMove.X=left;
    }
    void ScrollRibbon(double width,double offset){
        // Run the translation independently of the cadence of the UI thread
        // and audio callbacks. Only re-anchor on resize or real clock drift.
        if(waveMove.HasAnimatedProperties&&width==scrollWidth&&Math.Abs(waveMove.X+offset)<12)return;
        scrollWidth=width;
        var motion=new Anim.DoubleAnimation(-offset,-offset-200.0*Audio.MaxSeconds,
            new Duration(TimeSpan.FromSeconds(Audio.MaxSeconds)));
        motion.Freeze();
        waveMove.BeginAnimation(TranslateTransform.XProperty,motion);
    }
    Device waveSource;
    double displayTime;
    TimeSpan waveStamp;
    void StopWaveFrames(){
        EndWaveScroll();
        CompositionTarget.Rendering-=WaveFrame;
        waveSource=null;
    }
    void FollowWave(Device device){
        if(waveSource==device)return;
        EndWaveScroll();
        if(waveSource==null)CompositionTarget.Rendering+=WaveFrame;
        waveSource=device;waveStamp=TimeSpan.Zero;displayTime=device.Seconds;
    }
    // Smooth the block clock for presentation only. Follow seeks, loops and
    // long UI stalls immediately and never run ahead of the audio.
    internal static double WaveTime(double previous,double actual,double dt){
        double next=previous+dt;
        if(dt>.10||actual<previous||Math.Abs(next-actual)>.10)return actual;
        // Leave a small presentation buffer for uneven audio callbacks.
        // Slew gently instead of chasing the 20 ms staircase on each frame.
        double correction=Math.Max(-.035,Math.Min(.035,(actual-.022-next)*2));
        return Math.Max(previous,Math.Min(actual,next+dt*correction));
    }
    void WaveFrame(object sender,EventArgs args){
        var device=waveSource;
        if(device==null||device!=(rec??play)){StopWaveFrames();return;}

        var now=((RenderingEventArgs)args).RenderingTime;
        if(now==waveStamp)return;
        double dt=waveStamp==TimeSpan.Zero?0:(now-waveStamp).TotalSeconds;
        waveStamp=now;
        if(device==rec)MeterFrame(now,dt);
        if(!wave.IsVisible||wave.ActualHeight<1)return;
        displayTime=WaveTime(displayTime,device.Seconds,dt);
        if(device==rec)DrawLiveWave(device);
        else if(cursor!=null)cursorMove.X=WaveX(displayTime);
    }
    void Live(double peak){
        points.Add(peak);
        int count=Math.Max(1,(int)(wave.ActualWidth/4));
        if(points.Count>count)points.RemoveRange(0,points.Count-count);
        LiveAdvice(peak);
    }
    static double WaveAmplitude(Device device,int boundary,double mid){
        int i=Math.Max(0,boundary-1);
        double peak=.75*device.WavePeak(i)+.25*device.WavePeak(Math.Max(0,i-1));
        return Math.Max(1,Math.Pow(peak,.62)*(mid-5));
    }
    void DrawLiveWave(Device device){
        int blocks=device.WaveBlocks;
        if(blocks==0)return;
        const int strip=32;
        double width=wave.ActualWidth,height=wave.ActualHeight;
        double edge=Math.Min(blocks,displayTime*50)*4;
        double scroll=Math.Max(0,edge-width);
        // Keep one extra strip behind the left edge for clock correction.
        int start=Math.Max(Math.Max(0,(int)(scroll/4)/strip-1)*strip,Math.Max(0,blocks-4032)/strip*strip);
        if(liveWave==null)liveWave=new Canvas{IsHitTestVisible=false,RenderTransform=waveMove,
            Clip=waveReveal,SnapsToDevicePixels=false,UseLayoutRounding=false};
        if(liveWave.Parent==null)wave.Children.Add(liveWave);
        if(firstBar<0||start<firstBar||start>lastWaveBlocks||height!=waveHeight){
            liveWave.Children.Clear();firstBar=lastWaveBlocks=start;waveHeight=height;
        }
        while(firstBar<start&&liveWave.Children.Count>0){
            liveWave.Children.RemoveAt(0);firstBar+=strip;
        }
        if(blocks!=lastWaveBlocks){
            double mid=height*.5;
            for(int at=lastWaveBlocks/strip*strip;at<blocks;at+=strip){
                int index=(at-firstBar)/strip;
                if(index==liveWave.Children.Count){
                    var path=new System.Windows.Shapes.Path{Fill=coral,Opacity=.72};
                    Canvas.SetLeft(path,at*4);
                    liveWave.Children.Add(path);
                }
                var shape=new StreamGeometry();
                using(var ctx=shape.Open()){
                    // Adjacent strips share a boundary amplitude. A continuous
                    // silhouette avoids the strobing four-pixel bar pattern.
                    int n=Math.Min(strip,blocks-at);
                    for(int k=0;k<=n;k++){
                        double amp=WaveAmplitude(device,at+k,mid);
                        var top=new Point(k*4,mid-amp);
                        if(k==0)ctx.BeginFigure(top,true,true);
                        else ctx.LineTo(top,true,false);
                    }
                    for(int k=n;k>=0;k--)
                        ctx.LineTo(new Point(k*4,mid+WaveAmplitude(device,at+k,mid)),true,false);
                }
                shape.Freeze();
                ((System.Windows.Shapes.Path)liveWave.Children[index]).Data=shape;
            }
            lastWaveBlocks=blocks;
        }
        liveWave.Width=Math.Ceiling(blocks/(double)strip)*strip*4;liveWave.Height=height;
        if(scroll>0){
            if(liveWave.Clip!=null)liveWave.Clip=null;
            ScrollRibbon(width,scroll);
        }else{
            EndWaveScroll();waveMove.X=0;
            if(liveWave.Clip==null)liveWave.Clip=waveReveal;
            waveReveal.Rect=new Rect(0,0,edge,height);
        }
    }
    void Tick(){
        TickKeyOutput();
        var interval=TimeSpan.FromMilliseconds((recordDisplay!=null&&(trackPreview!=null||play!=null||followingLive)||takingInEditor)?16:40);
        if(tick.Interval!=interval)tick.Interval=interval;
        CrashReports.UiTick();
        if(OnRecord)CrashReports.Mark(Recording?Activity.Recording:trackPreview!=null||play!=null||stage!=null&&stage.Previewing?Activity.PreviewTrack:Activity.RecordTab,
            Recording?rec.Seconds:trackPreview!=null?trackPreview.Seconds:play!=null?play.Seconds:stage!=null?stage.PreviewTime:trackTime);
        TickTrackPreview();
        SyncTabPlayback();
        // The track transport and lyric stage share one playback clock.
        if(ToolsOpen){ToolTick();return;}
        if(Recording){
            float peak=rec.MeterPeak();
            if(peak>.95&&!inputDisplay.Hot)Get<Border>("Meter").Background=coral;
            inputDisplay.Peak(peak);Live(peak);Label("Clock").Text=Time(rec.Seconds);
            if(rec.Auto!=null&&micWarning==null)Label("InputInfo").Text=rec.Auto.Message;
            if(rec.Clipped&&!clipped){clipped=true;Say("The microphone peaked. Lower the input level or move back a little.");}
            if(takingInEditor){
                livePane.FollowTake(play!=null?play.Seconds:rec.Seconds,peak,play);
            }
            bool punchEnd=false;
            if(punch!=null&&play!=null){
                double remaining=punch.Start/(double)Hz-play.Seconds;
                Label("Clock").Text=remaining>0?"In "+remaining.ToString("0.0")+" s":FineTime(play.Seconds);
                punchEnd=punch.Selection&&play.Seconds*Hz>=punch.End+recordingDelay;
            }
            if(punchEnd||rec.Ended||(play!=null&&play.Ended)){
                string error=play==null?null:play.Error;
                Toggle();
                if(error!=null)Say("Playback stopped. "+error);
                return;
            }
        }else if(play!=null){
            position=play.Seconds;
            if(listenEnd>=0&&(position>=listenEnd||play.Ended)){
                StopPlaying();position=Math.Max(0,MarkA);pausedTake=true;ShowPosition();Refresh();return;
            }
            if(play.Feed!=null&&play.Feed.Error!=null){Say("Preview delayed. "+play.Feed.Error);play.Feed.Error=null;}
            if(play.Ended){
                var err=play.Error;StopPlaying();position=0;
                if(stage!=null)stage.ShowFrame(VideoPosition(0));
                Refresh();
                if(err!=null)Say(err);
                else if(LoopTrack)Listen();
            }
            ShowPosition();
        }
    }
    bool pausedTake;
    bool OtherTabPlaying{get{return livePane!=null&&livePane.IsPlaying||maker!=null&&maker.Playing;}}
    void PauseRecordAudio(){
        if(Recording)return;
        if(play!=null){position=play.Seconds;StopPlaying();pausedTake=true;}
        if(trackPreview!=null)StopTrackPreview(false);
        if(stage!=null)stage.StopPreview();
    }
    void BeforeRecordPlayback(){
        if(maker!=null&&maker.Playing)maker.Stop();
        if(livePane!=null)livePane.PauseAudio();
    }
    void StopPlaying(){
        if(play!=null&&play.RepeatingSelection)Get<System.Windows.Controls.Primitives.ToggleButton>("LoopWave").IsChecked=false;
        listenEnd=-1;pausedTake=false;StopTrackPreview(false);if(play!=null){play.Dispose();play=null;}}
    void Listen(){
        if(Locked||!Have)return;
        StopTrackPreview(false);
        if(stage!=null)stage.StopPreview();
        try{
            if(play!=null){position=play.Seconds;double end=listenEnd;StopPlaying();listenEnd=end;pausedTake=true;ShowPosition();}
            else{
                pausedTake=false;
                if(position>=seconds-.01)position=0;
                if(stage!=null)stage.ShowFrame(VideoPosition(position));
                BeforeRecordPlayback();play=CreatePlayback();play.Start();
            }
        }catch(Exception ex){StopPlaying();Alert(ex);}Refresh();
    }
    void Seek(double at,bool start=false){
        bool resume=start||play!=null;if(start)at=Math.Min(at,Math.Max(0,seconds-.03));StopPlaying();pausedTake=!resume&&Have;position=Math.Max(0,Math.Min(at,seconds));if(!Marked)RevealSeek();ShowPosition();
        if(stage!=null){stage.StopPreview();stage.ShowFrame(VideoPosition(position));}
        if(resume)Listen();else Refresh();
    }
    void Choose(int index){
        if(Samples(index)==null)return;
        StopPlaying();selected=index;position=0;
        if(stage!=null){stage.StopPreview();stage.ShowFrame(VideoPosition(0));}
        Draw(Samples(index),Channels(index));
        Refresh();
    }
    void Working(string text){
        CancelUpdate();
        if(stage!=null)stage.StopPreview();
        StopPlaying();busy=true;State(text,lilac);Get<ProgressBar>("Progress").Value=2;Refresh();
    }
    static string Browse(string title){
        var d=new OpenFileDialog{Title=title,Filter="Audio and karaoke videos|*.mp3;*.wav;*.m4a;*.mp4;*.flac;*.ogg;*.aac;*.wma;*.webm;*.mkv;*.mov;*.avi;*.m4v;*.wmv;*.mpg;*.mpeg;*.ts;*.vob|All files|*.*"};
        return d.ShowDialog()==true?d.FileName:null;
    }
    sealed class Owner:System.Windows.Forms.IWin32Window {
        public IntPtr Handle{get;set;}
    }
    string ExportName{get{return Singlight.SongName.Stem(Get<TextBox>("Artist").Text,Get<TextBox>("Title").Text);}}
    static bool KnownPart(string text){
        if(String.IsNullOrWhiteSpace(text))return false;
        switch(text.Trim().ToLowerInvariant()){
            case "unknown":case "unknown artist":case "unknown title":case "untitled":return false;
            default:return true;
        }
    }
    void NameFields(Singlight.SongName name,bool matched=true){
        programName=true;
        try{
            Get<TextBox>("Artist").Text=name.Artist??"";
            Get<TextBox>("Title").Text=name.Title??"";
            // Keep the name with this take even if its backing is removed.
            // A guess parsed from a local file remains editable and searchable.
            bool known=matched&&KnownPart(name.Artist)&&KnownPart(name.Title);
            var panel=Get<Expander>("SongDetails");
            if(known)panel.IsExpanded=false;
            panel.Visibility=known?Visibility.Collapsed:Visibility.Visible;
        }finally{programName=false;managedName=true;}
    }
    void ForgetRecognition(){
        var pending=identifying;identifying=null;recognition=null;
        if(pending!=null)pending.Cancel();
    }
    bool NeedName(){
        return String.IsNullOrWhiteSpace(Get<TextBox>("Artist").Text)&&String.IsNullOrWhiteSpace(Get<TextBox>("Title").Text);
    }
#if PREVIEW
    Singlight.Recognition analysisFixture;
    Func<string,System.Threading.CancellationToken,string> mockWeb=(url,ct)=>{throw new InvalidOperationException("Unexpected network request");};
#endif
    async void Recognize(bool manual){
        if(identifying!=null){ForgetRecognition();Say("Song identification stopped. The take is still available.");Refresh();return;}
        if(Locked||!Have)return;
        var take=source;int revision=edited;
        if(recognition==null){
            var job=new System.Threading.CancellationTokenSource();identifying=job;
            var token=job.Token;Refresh();Say("Checking the melody and words locally. You can still preview your take.");
            try{
#if PREVIEW
                var report=analysisFixture??await Task.Run(()=>Singlight.Identify.Analyze(take,token));
#else
                var report=await Task.Run(()=>Singlight.Identify.Analyze(take,token));
#endif
                if(token.IsCancellationRequested||source!=take||identifying!=job)return;
                if(OnlineEnabled&&report.Winner==null&&(manual||(!HasTrack&&revision==edited&&NeedName()))){
                    Say("Searching Genius by lyrics and checking possible titles on LRCLIB...");
#if PREVIEW
                    await Task.Run(()=>Singlight.Identify.AutoSearch(report,token,mockWeb));
#else
                    await Task.Run(()=>Singlight.Identify.AutoSearch(report,token));
#endif
                    if(token.IsCancellationRequested||source!=take||identifying!=job)return;
                }
                recognition=report;
            }catch(OperationCanceledException){return;}
            catch(Exception){if(!token.IsCancellationRequested)Say("Unable to identify this take. You can enter the artist and title manually.");return;}
            finally{if(identifying==job){identifying=null;Refresh();}job.Dispose();}
        }
        if(source!=take||recognition==null||Locked)return;
        var match=recognition.Winner;
        if(!manual){
            if(!HasTrack&&revision==edited&&NeedName()&&match!=null){
                NameFields(match.Name);Say("Matched "+ExportName+". You can change the filename when saving.");
            }else if(revision==edited&&NeedName()){
                Say("Open Song details to try Find melody. "+recognition.Note);
                if(OnRecord&&!HasTrack&&AutoHum&&!ToolsOpen&&HumClip.Suitable(recognition.Melody)&&source.Length>=10*Audio.Rate)OpenHum(true);
            }
            else if(revision!=edited)Say("Identification finished. Your edits were kept.");
            return;
        }
        StopPlaying();if(stage!=null)stage.StopPreview();Refresh();
        var ctx=System.Threading.SynchronizationContext.Current;
        try{
            using(var form=new Singlight.IdentifyWindow(recognition)){
                if(form.ShowDialog(new Owner{Handle=new System.Windows.Interop.WindowInteropHelper(Win).Handle})==System.Windows.Forms.DialogResult.OK){
                    NameFields(form.ChoiceName);Say("Artist and title updated. Choose Save to export this version.");
                }
            }
        }catch(Exception ex){Alert(ex);}
        finally{System.Threading.SynchronizationContext.SetSynchronizationContext(ctx);}
    }
    int lastPage;
    TranslateTransform pageDrag;
    double grabX,grabOffset;
    int dragTab,dragStartTab,heldNotch=-1;
    double previousDragX;
    bool selectingDragTab,sendAfterDrag;
    bool snappingPage;
    int pageMotionId;
    void GrabPageSelector(object sender,MouseButtonEventArgs e){
        if(pageDrag!=null||pages.SelectedIndex<0||pages.ActualWidth<=0)return;
        var handle=pages.Template.FindName("PageSelector",pages) as Border;
        if(handle==null)return;
        if(!new Rect(handle.RenderSize).Contains(e.GetPosition(handle))){
            e.Handled=true;
            int target=Math.Max(0,Math.Min(pages.Items.Count-1,(int)(e.GetPosition(pages).X*pages.Items.Count/pages.ActualWidth)));
            if(((TabItem)pages.Items[target]).IsEnabled)
                PositionPageSelector(true,target!=pages.SelectedIndex,target);
            return;
        }
        var slide=handle.RenderTransform as TranslateTransform;
        if(slide==null||slide.IsFrozen||!pages.CaptureMouse())return;
        e.Handled=true;
        pageMotionId++;
        grabX=e.GetPosition(pages).X;
        double current=slide.X;
        grabOffset=grabX-current;
        slide.BeginAnimation(TranslateTransform.XProperty,null);
        slide.X=current;
        pageDrag=slide;
        dragStartTab=pages.SelectedIndex;sendAfterDrag=false;
        dragTab=NearestPage(current,pages.ActualWidth,pages.Items.Count);
        previousDragX=current;
        heldNotch=PageNotch(current,current,pages.ActualWidth,pages.Items.Count,-1);
        pages.Cursor=Cursors.Hand;
    }
    double PageDragPosition(double x){
        double step=pages.ActualWidth/pages.Items.Count;
        return Math.Max(0,Math.Min(step*(pages.Items.Count-1),x-grabOffset));
    }
    internal static int NearestPage(double position,double width,int count){
        return Math.Min(count-1,Math.Max(0,(int)Math.Floor(position*count/width+.5)));
    }
    // Use a wider release zone so jitter at the edge cannot retrigger a click.
    internal static int PageNotch(double x,double prior,double width,int count,int held){
        double step=width/count;
        int nearest=NearestPage(x,width,count);
        if(Math.Abs(x-nearest*step)<=(nearest==held?10:6))return nearest;
        // Fast mouse events can straddle the entire catch zone.
        int crossed=(int)(x>prior?Math.Floor(x/step):Math.Ceiling(x/step));
        double center=crossed*step;
        return crossed!=held&&(x-center)*(prior-center)<0?crossed:-1;
    }
    const int NotchPauseMs=50;
    void MovePageHandle(double x){
        double width=pages.ActualWidth;
        if(width<=0)return;
        int count=pages.Items.Count;
        double raw=PageDragPosition(x),step=width/count;
        int notch=PageNotch(raw,previousDragX,width,count,heldNotch);
        previousDragX=raw;
        bool landed=notch>=0&&notch!=heldNotch;
        heldNotch=notch;
        int next=NearestPage(raw,width,count);
        if(next!=dragTab)pageDrag.BeginAnimation(TranslateTransform.XProperty,null);
        dragTab=next;
        // Keep tracking the pointer beneath a short stationary hold. WPF
        // reveals the latest position when it expires, even without a new event.
        pageDrag.X=notch>=0&&Math.Abs(raw-notch*step)<=10?notch*step:raw;
        if(landed){
            if(SystemParameters.ClientAreaAnimation&&next==notch)
                pageDrag.BeginAnimation(TranslateTransform.XProperty,new Anim.DoubleAnimation(
                    notch*step,notch*step,TimeSpan.FromMilliseconds(NotchPauseMs)){FillBehavior=Anim.FillBehavior.Stop});
            ClickPageNotch();
            SelectSeatedPage(notch);
        }
    }
    // During a slide the lamp follows each seated notch, while the page
    // stays loaded until arrival. A manual drag still selects each page.
    void LightPageNotch(int index){
        for(int i=0;i<pages.Items.Count;i++)((TabItem)pages.Items[i]).Tag=i==index;
    }
    void SelectSeatedPage(int next){
        LightPageNotch(((TabItem)pages.Items[next]).IsEnabled?next:pages.SelectedIndex);
        if(next==pages.SelectedIndex||!((TabItem)pages.Items[next]).IsEnabled)return;
        selectingDragTab=true;
        try{pages.SelectedIndex=next;}finally{selectingDragTab=false;}
    }
    void DragPageSelector(object sender,MouseEventArgs e){
        if(pageDrag==null)return;
        e.Handled=true;
        if(e.LeftButton!=MouseButtonState.Pressed){FinishPageDrag(false,0);return;}
        MovePageHandle(e.GetPosition(pages).X);
    }
    void FinishPageDrag(bool drop,double x,bool revert=false){
        if(pageDrag==null)return;
        if(drop&&Math.Abs(x-grabX)>=SystemParameters.MinimumHorizontalDragDistance)MovePageHandle(x);
        if(pageDrag==null)return;
        int target=pages.SelectedIndex;
        bool moved=drop&&Math.Abs(x-grabX)>=SystemParameters.MinimumHorizontalDragDistance;
        if(moved&&((TabItem)pages.Items[dragTab]).IsEnabled)target=dragTab;
        if(revert&&((TabItem)pages.Items[dragStartTab]).IsEnabled)target=dragStartTab;
        pageDrag=null;
        pages.ClearValue(FrameworkElement.CursorProperty);
        if(pages.IsMouseCaptured)pages.ReleaseMouseCapture();
        snappingPage=true;
        try{
            if(revert&&target!=pages.SelectedIndex)pages.SelectedIndex=target;
            else PositionPageSelector(true,moved&&heldNotch!=target,target);
        }finally{snappingPage=false;}
        if(drop&&sendAfterDrag&&OnRecord&&target==pages.SelectedIndex)BringPartsToRecord();
        sendAfterDrag=false;
    }
    void ClickPageNotch(){
        if(Win.IsActive&&!Recording&&!maker.Revealing&&!Preferences.Data.MuteTabClick)FinishTone.Click();
    }
    void PositionPageSelector(bool animate,bool click=false,int target=-1){
        int motionId=++pageMotionId;
        if(!pages.IsLoaded||pages.SelectedIndex<0)return;
        var selector=pages.Template.FindName("PageSelector",pages) as Border;
        if(selector==null)return;
        var slide=selector.RenderTransform as TranslateTransform;
        if(slide==null||slide.IsFrozen)selector.RenderTransform=slide=new TranslateTransform();
        if(target<0)target=pages.SelectedIndex;
        double from=slide.X,to=target*pages.ActualWidth/pages.Items.Count;
        // Commit the destination page with the final click, unless another
        // gesture superseded this movement or the tab became unavailable.
        Action arrive=delegate{
            if(motionId!=pageMotionId||pageDrag!=null)return;
            if(!pages.IsEnabled||!((TabItem)pages.Items[target]).IsEnabled){
                LightPageNotch(pages.SelectedIndex);
                if(target!=pages.SelectedIndex)PositionPageSelector(false);
                return;
            }
            if(click)ClickPageNotch();
            SelectSeatedPage(target);
        };
        slide.BeginAnimation(TranslateTransform.XProperty,null);
        slide.X=to;
        if(animate&&SystemParameters.ClientAreaAnimation&&Math.Abs(from-to)>1){
            var motion=new Anim.DoubleAnimationUsingKeyFrames{FillBehavior=Anim.FillBehavior.Stop};
            motion.KeyFrames.Add(new Anim.LinearDoubleKeyFrame(from,TimeSpan.Zero));
            double step=pages.ActualWidth/pages.Items.Count;
            int direction=Math.Sign(to-from);
            var passes=new Queue<KeyValuePair<TimeSpan,int>>();
            double elapsed=0,previous=from;
            for(int i=0;i<pages.Items.Count;i++){
                double stop=direction>0?i*step:(pages.Items.Count-1-i)*step;
                if(snappingPage||direction*(stop-from)<10||direction*(to-stop)<1)continue;
                elapsed+=440*Math.Abs(stop-previous)/Math.Abs(to-from);
                motion.KeyFrames.Add(new Anim.LinearDoubleKeyFrame(stop,TimeSpan.FromMilliseconds(elapsed)));
                passes.Enqueue(new KeyValuePair<TimeSpan,int>(TimeSpan.FromMilliseconds(elapsed),(int)Math.Round(stop/step)));
                elapsed+=NotchPauseMs;
                motion.KeyFrames.Add(new Anim.LinearDoubleKeyFrame(stop,TimeSpan.FromMilliseconds(elapsed)));
                previous=stop;
            }
            elapsed+=snappingPage?180:440*Math.Abs(to-previous)/Math.Abs(to-from);
            motion.KeyFrames.Add(new Anim.EasingDoubleKeyFrame(to,TimeSpan.FromMilliseconds(elapsed),
                new Anim.SineEase{EasingMode=previous==from&&!snappingPage?Anim.EasingMode.EaseInOut:Anim.EasingMode.EaseOut}));
            // Follow the animation clock so the sound starts at each hold,
            // including when a slow frame crosses more than one notch.
            Action<TimeSpan> playThrough=time=>{
                if(motionId!=pageMotionId||pageDrag!=null||!pages.IsEnabled)return;
                while(passes.Count>0&&passes.Peek().Key<=time){
                    LightPageNotch(passes.Dequeue().Value);
                    if(click)ClickPageNotch();
                }
            };
            if(passes.Count>0)motion.CurrentTimeInvalidated+=(sender,args)=>{
                var time=((Anim.Clock)sender).CurrentTime;
                if(time.HasValue)playThrough(time.Value);
            };
            motion.Completed+=delegate{playThrough(TimeSpan.MaxValue);arrive();};
            slide.BeginAnimation(TranslateTransform.XProperty,motion);
        }else arrive();
    }
    void SwitchPage(){
        int was=lastPage;lastPage=pages.SelectedIndex;
        if(recordFull&&!OnRecord)SetRecordFull(false);
        if(was==2&&livePane!=null)livePane.Leave();
        if(OnRecord&&LivePreviewPlaying)trackTime=livePane.AudioTime;
        if(was==3)LeaveProjects();
        Get<Grid>("ProjectsPane").Visibility=OnProjects?Visibility.Visible:Visibility.Collapsed;
        CrashReports.Mark(OnLive?Activity.LiveLyrics:OnRecord?Activity.RecordTab:Activity.CreateKaraoke);
        if(was==1&&!OnRecord){StopSelectionLoop();CloseTools();if(stage!=null)stage.ReturnToStudio(true);}
        if(was==0)maker.LeaveTab();
        Get<Grid>("RecordPane").Visibility=Get<StackPanel>("RecordTools").Visibility=OnRecord?Visibility.Visible:Visibility.Collapsed;
        Get<ContentControl>("VideoMaker").Visibility=Btn("LoadProject").Visibility=pages.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;
        Get<ContentControl>("LivePane").Visibility=OnLive?Visibility.Visible:Visibility.Collapsed;
        LayoutWorkspace();Get<ScrollViewer>("PageScroll").ScrollToHome();
        if(OnRecord)Refresh();
        if(OnLive)ActivateParts(was==1);
        else if(OnRecord){
            if(stage!=null)stage.Show();
            if(was==2){
                if(pageDrag!=null)sendAfterDrag=true;
                else BringPartsToRecord();
            }
            SyncTabPlayback();
        }else if(OnProjects)RefreshProjects();
        else maker.Activate();
        FollowArtist();
    }
    internal void Make(string input){
        if(Locked)return;
        pages.SelectedIndex=0;
        maker.Open(input);
    }
    async Task SendToRecorder(Singlight.Project chosen,bool automatic=false){
        if(chosen==null)return;
        NoteProject(chosen);
        // A render can finish while the singer is using the other tab.
        // Do not replace an unsaved mix, interrupt playback or start the mic.
        if(automatic&&(OnLive||OnProjects||Locked||NeedsSave||ToolsOpen||OtherTabPlaying||play!=null||trackPreview!=null||(stage!=null&&stage.Previewing)||!Win.IsEnabled)){
            maker.RecordLater();
            return;
        }
        if(Locked)return;
        pages.SelectedIndex=1;
        await LoadTrack(chosen.PathFor("Karaoke.mp4"),chosen,true);
    }
    async void Track(){
        if(HasTrack){
            CancelUpdate();StopPlaying();ClearVideo();if(selected==2)Choose(Samples(1)!=null?1:0);
            ClearSmart();SetPair(null,null);back=finalAudio=null;backName=null;guide=null;ClearBackingCache();if(result!=null)result.Mix=null;saved[2]=false;
            if(Have&&result!=null&&(result.ReferenceGuide!=null||dirty))EditSound();
            if(!Have&&managedName)NameFields(new Singlight.SongName());
            Say("Backing removed. Files you saved are unchanged.");Refresh();return;
        }
        string path=Browse("Choose a karaoke backing track");if(path==null)return;
        await LoadTrack(path,null,false,null,true);
    }
    async Task LoadTrack(string path,Singlight.Project project=null,bool switchProject=false,int? wantedKey=null,bool discover=false,PartRequest arrangement=null,int reference=0){
        if(identifying!=null)ForgetRecognition();
        if(arrangement==null)BeforeRecordPlayback();
        Working("Loading track");Say("Opening "+Path.GetFileName(path));
        Frames initial=null;
        try{
            if(discover)project=await Task.Run(()=>SongKey.FindProject(path));
            bool checkVideo=VideoStage.Candidate(path);
            int renderedKey=project!=null&&checkVideo?SongKey.Clamp(project.Transpose):0;
            int currentKey=SongKey.Clamp(wantedKey??Preferences.Data.SingingKey(
                project==null?path:project.PathFor("Song.singlight"))??renderedKey);
            if(currentKey!=renderedKey)Say("Changing the key to "+SongKey.Label(currentKey)+". This can take a few seconds.");
            if(checkVideo)initial=new Frames(path,0);
            var prepared=livePane==null?null:livePane.PreparedMonitor(arrangement,currentKey);
            var data=prepared!=null?await prepared:await Task.Run(()=>{
                if(arrangement!=null)return arrangement.Preview(currentKey);
                string media=project!=null&&!checkVideo&&SongKey.SameFile(path,project.PathFor("Instrumental.mp3"))?project.ForListening("Instrumental.mp3"):path;
                // A reference mix is shifted after the stems have been combined.
                // Decode only for its length here, avoiding a redundant full shift.
                bool referenceMix=reference!=0&&project!=null;
                var samples=Audio.Decode(media,true,checkVideo,0,0,referenceMix?0:currentKey-renderedKey,checkVideo&&project!=null);
                return referenceMix?ReferenceAudio(project,reference,currentKey,samples.Length,checkVideo):samples;
            });
            // Prepare preview and output independently. The original listening
            // reference can have a different key from the final accompaniment.
            if(prepared!=null&&arrangement.Mode==0&&arrangement.Plan==null)
                arrangement.Plan=await Task.Run(()=>new PartPlan(arrangement.Score,0,arrangement.Audio.Shared,arrangement.Audio));
            int keepOutput=arrangement==null&&!switchProject&&pair!=null&&pair==project?finalIndex:-1;
            var output=arrangement!=null?await Task.Run(()=>arrangement.FinalAudio(currentKey,data)):
                keepOutput<0?data:currentKey==sessionKey&&MixMusic.Length==data.Length?MixMusic:
                await Task.Run(()=>ReadVersion(keepOutput,currentKey,data.Length));
            bool sameTrack=!switchProject&&(project!=null?project==songProject:SongKey.SameFile(path,backingPath));
            var shiftedTake=sameTrack?await PrepareTakeKey(currentKey):null;
            int detected=sameTrack?recordKeys.Detected:project==null?-1:MusicalKey.Valid(project.DetectedKey);
            int original=sameTrack?recordKeys.Manual:project==null?-1:MusicalKey.Valid(project.OriginalKey);
            if(!sameTrack&&detected<0&&original<0){
                var stems=arrangement==null?null:arrangement.Audio;
                int previewShift=arrangement!=null&&arrangement.Mode==1?0:currentKey;
                detected=await Task.Run(()=>MusicalKey.DetectOriginal(data,previewShift,
                    stems==null?null:stems.Music,stems==null?null:stems.Original));
            }
            var names=project!=null?new Singlight.SongName{Artist=project.Artist,Title=project.Title}:await Task.Run(()=>Singlight.SongName.Read(path));
            ClearVideo();
            if(selected==2)Choose(result!=null?1:0);
            if(result!=null)result.Mix=null;
            saved[2]=false;NameFields(names,project!=null);guide=project==null||!checkVideo?null:SongKey.Guide(project.Guide(),currentKey);
            
            if(initial!=null){
                await Task.WhenAny(initial.Opened,Task.Delay(5000));
                if(initial.Opened.IsCompleted&&initial.Opened.Result){
                    stage=new VideoStage(Win,path,data,data.Length/96000.0,initial,Toggle,()=>play!=null,VideoClock,Say,at=>Seek(at-VideoPosition(0),true),()=>Have&&selected==2&&Samples(2)!=null&&(!dirty||play!=null),ToggleEditedTake);
                    stage.BeforePlayback=BeforeRecordPlayback;
                    initial=null;
                }
            }
            if(switchProject&&Have)ClearPriorTake();
            recordKeys.Reset(detected,original,currentKey);
            KeepBacking(project,path,data,currentKey,checkVideo,switchProject);
            alternate=reference;
            if(reference!=0)stripped=reference==3?data:null;
            ClearSmart();back=data;backName=reference!=0?project.Title+"   /   "+PartRequest.Modes[reference]:Path.GetFileName(path);
            finalAudio=output;
            SetPair(arrangement==null?project:null,path,keepOutput);
            if(project!=null)NoteProject(project);
            if(Have){dirty=true;Say("Choose Apply now to mix this track with your take, or record a new take.");}
            else Say(project!=null&&project.ACappella?(project.Multiple?"Choose A cappella above the video to study the singer in isolation.":"Listen to the isolated voice or select Instrumental to sing with the music."):pair!=null?"Switch between Instrumental and With vocals above the video.":stage!=null?"Use headphones to keep the backing track out of your mic.":"Press Record to start the backing track and microphone together.");
            if(arrangement!=null)UseParts(arrangement,currentKey);
            UseTakeKey(shiftedTake);
            if(project!=null)await ReadProjectTakes();
            else if(arrangement==null&&!checkVideo){
                PrepareFileModes(data,currentKey);
                Say("Preview the song or choose A cappella or Instrumental to separate it locally.");
            }
            if(checkVideo&&stage==null)Say("Audio loaded. No playable video was found in this file.");
            if(stage!=null)stage.Show();
        }catch(Exception ex){Alert(ex);}finally{
            if(initial!=null)initial.Dispose();
            busy=false;Refresh();
        }
    }
    void Adopt(float[] data,int delayFrames=0,int songFrame=0,KeptVocal restored=null,bool recorded=true){
        Get<CheckBox>("PunchIn").IsChecked=false;
        ResetWaveView();protectedSource=null;composite=null;bestUnchanged=false;takeStart=songFrame;takeDelay=delayFrames;takeShift=null;
        ForgetRecognition();
        cutIn=cutOut=-1;trimMusic=false;
        ClearSmart();
        profileIssue=null;learned=false;source=data;selected=0;result=null;dirty=true;unsaved=true;saved=new bool[3];
        position=0;seconds=data.Length/48000.0;
        RememberTake(restored,recorded);
    }
    async void Import(){
        string path=Browse("Open a recorded vocal");if(path==null)return;
        Working("Opening take");Say("Preparing the recording.");
        try{
            var data=await Task.Run(()=>Audio.Decode(path,false));
            if(!HasTrack)NameFields(await Task.Run(()=>Singlight.SongName.Read(path)),false);
            micWarning=null;Adopt(data,recorded:false);await PrepareTake();
        }catch(Exception ex){Recover(ex);}finally{busy=false;Refresh();}
    }
    async void Toggle(){
        if(!takingInEditor){await RunRecorder(false);return;}
        if(!Recording||busy)return;
        livePane.TakeState(true,false,"Saving your take.");
        try{await RunRecorder(false);}
        finally{FinishEditorTake(Have);}
    }
    async Task RunRecorder(bool editorStart){
        if(calibration!=null)return;
        if(separating!=null){separating.Cancel();Say("Stopping separation...");return;}
        if(busy)return;
        if(!Recording){
            if(!editorStart&&PunchArmed){
                punch=PreparePunch();
                if(punch==null)return;
            }else punch=null;
            StopKeyNote();BeforeRecordPlayback();FinishTone.Stop();CancelUpdate();StopPlaying();StopTrackPreview(true);
            try{
                recordingStart=punch==null?RecordCue():punch.Cue;
                breaks=RecordingBreaks();
                if(HasTrack){
                    Working("Preparing track");Say("Preparing headphone playback.");
                    double from=recordingStart/(double)Audio.Rate;
                    if(stage!=null)await stage.Cue(from);
                    var monitor=back;
                    if(recordParts!=null&&recordParts.Mode==1&&sessionKey!=0)
                        monitor=recordParts.FinalMode==1?MixMusic:await Task.Run(()=>recordParts.Render(sessionKey));
                    var headphones=breaks==null?monitor:await Task.Run(()=>breaks.Monitor(monitor));
                    play=Device.Playback(headphones,2,from,MonitorGain,visualize:recordParts!=null,
                        fadeIn:punch==null&&recordingStart>0);
                    play.Skips=breaks;
                }
                if(play!=null)recordingStart=(int)(play.Samples/2);
                recordingDelay=0;
                bool skipped=false,quietUnavailable=false;
#if PREVIEW || PARTCHECK
                rec=Device.Simulate();
#else
                if(Preferences.Data.QuietWindows){
                    if(!busy)Working("Preparing microphone");
                    quietRequested=await Task.Run(()=>RecordingQuiet.Request(true));
                    quietUnavailable=!quietRequested;
                }
                rec=Device.Record(Pick("Mic").SelectedIndex-1,Preferences.Data.AutoMic);
                var savedDelay=Preferences.Data.Calibration;
                if(play!=null&&savedDelay!=null){
                    if(savedDelay.Matches(rec.EndpointId,play.EndpointId,rec.SampleRate))recordingDelay=savedDelay.Frames;
                    else skipped=true;
                }
                rec.Start();
#endif
                if(play!=null)play.Start();
                ForgetRecognition();
                if(!HasTrack&&managedName)NameFields(new Singlight.SongName());
                micWarning=quietUnavailable?"Windows sounds could not be muted for this take.":null;ClearSmart();
                if(punch==null){
                    learned=false;activeTake=null;composite=null;source=null;result=null;unsaved=false;saved=new bool[3];
                }
                points.Clear();firstBar=-1;cursor=null;ResetMeter();FollowWave(rec);
                wave.Children.Clear();Label("Length").Text="";clipped=false;position=0;
                State("Recording",coral);
                if(punch!=null)Say("Punch in at "+FineTime(punch.Start/(double)Hz)+(punch.Selection?" · Stops at "+FineTime(punch.End/(double)Hz):" · Press Stop after your correction.")+(skipped?" Calibration skipped.":""));
                else Say(skipped?"Calibration skipped. The mic or output changed. Run the test in Settings after this take.":
                    (recordingDelay>0?Math.Round(recordingDelay/48.0)+" ms mic delay correction. ":"")+(TakeDirectory!=null?"Takes save automatically in this project. Press Stop or Ctrl + R to finish.":"Press Stop or Ctrl + R to finish. Export to keep this take."));
            }catch(Exception ex){
                punch=null;
                try{StopPlaying();if(rec!=null){rec.Dispose();rec=null;}}
                finally{RestoreSounds();}
                Alert(ex);
            }finally{busy=false;Refresh();}
        }else{
            var input=rec;rec=null;
            try{
                try{StopPlaying();ResetMeter();Working("Preparing take");
                    if(stage!=null)stage.StopPreview();
                }finally{
                    try{input.Dispose();}finally{RestoreSounds();}
                }
                if(input.Auto!=null&&input.Auto.RestoreFailed)micWarning="Check Windows mic level. The starting gain could not be restored.";
                else if(input.Clipped)micWarning="The mic hit its limit. If you hear crackling, lower the gain and try that line again.";
                if(punch!=null){
                    if(input.Samples==0){CancelPunch(input.Error??"No microphone audio received.");return;}
                    await FinishPunch(await Task.Run(()=>input.Take()),input.Error);
                    return;
                }
                if(input.Samples<8000)throw new Exception(input.Error??"Record for at least a second. Check the selected input if the meter stays flat.");
                var raw=await Task.Run(()=>breaks==null?input.Take():breaks.Restore(input.Take(),recordingStart-recordingDelay));
                Adopt(raw,recordingDelay,recordingStart);await PrepareTake();
                if(input.Error!=null)Say("Recording stopped early. You can still save the partial take.");
                else if(!HasTrack&&NeedName()&&raw.Length>=Audio.Rate*3){
                    busy=false;Recognize(false);
                }else if(!HasTrack&&NeedName())Say("Sing a longer phrase. Try 12 seconds of the chorus.");
                else if(!HasTrack)Say("Kept your name. Choose Identify song to search manually.");
            }catch(Exception ex){punch=null;Recover(ex);}finally{busy=false;Refresh();}
        }
    }
    void Recover(Exception ex){
        if(Have)Choose(0);else{wave.Children.Clear();Label("Clock").Text="00:00.0";}
        Alert(ex);
    }
    async void SelectVersion(int index){
        if(Locked||!Have||index==2&&!HasTrack)return;
        if(index==0||Samples(index)!=null){CompareVersion(index);return;}
        bool resume=play!=null,looping=SelectionLooping;
        double start=MarkA+WaveOffset()/48000.0,end=MarkB+WaveOffset()/48000.0;
        double at=VideoPosition(resume?play.Seconds:position);
        try{
            await Render();
            if(Samples(index)==null)return;
            if(selected!=index)Choose(index);
            busy=false;
            if(looping)RestoreSelectionLoop(start,end);
            else Seek(Math.Max(0,at-VideoPosition(0)),resume);
        }catch(Exception ex){Recover(ex);}
        finally{busy=false;Refresh();}
    }
    async void Apply(){try{await Render();}catch(Exception ex){Recover(ex);}finally{busy=false;Refresh();}}
    async Task Render(){
        Working("Mastering");Say("Balancing your voice.");
        await ProtectMicrophone();
        var settings=Config();var progress=Get<ProgressBar>("Progress");
        float[] music=MixMusic;
        var input=RenderInput;
        result=await Task.Run(()=>Master.Render(input,music,settings,n=>Win.Dispatcher.BeginInvoke(new Action(()=>progress.Value=n))));
        if(activeTake!=null&&composite==null&&activeTake.File==TakeSong&&activeTake.Key==(HasTrack?sessionKey:0))
            activeTake.Correction=takeShift.HasValue?48*takeShift.Value:result.AutoShift;
        StoreEdits();
        saved[1]=saved[2]=false;unsaved=true;dirty=false;
        Choose(HasTrack?2:1);
        if(result.Quiet&&settings.CutIn<0)Say("No clear vocal detected. Kept the full take. Check the input or try moving closer to the mic.");
        else{
            double removed=(source.Length-result.To+result.From)/48000.0;
            Say((result.Peak>=.999?"Input peaked. ":"")+(trimMusic?"Backing cropped to vocal range. ":removed>0?removed.ToString("0.0")+" s trimmed from the vocal in Mix. ":"")+TakeNotice);
        }
    }
    async void Export(){
        if(identifying!=null&&NeedName()){
            if(MessageBox.Show(Win,"Still identifying this song. Save now with a name you enter? Choose No to keep waiting.","Singlight Studio",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            ForgetRecognition();
        }
        if(dirty&&selected!=0){
            int wanted=selected;double at=VideoPosition(play==null?position:play.Seconds);
            try{
                await Render();
                if(dirty||Samples(wanted)==null)return;
                Choose(wanted);position=Math.Min(seconds,Math.Max(0,at-VideoPosition(0)));ShowPosition();
            }catch(Exception ex){Alert(ex);return;}
            finally{busy=false;Refresh();}
        }
        StopPlaying();Refresh();
        int prior=Audio.Mp3Rate(Preferences.Data.Mp3Kbps);
        var dlg=new SaveFileDialog{Title="Export "+versions[selected].ToLowerInvariant()+" audio",
            Filter="WAV audio (lossless)|*.wav|"+String.Join("|",Array.ConvertAll(Audio.Mp3Rates,rate=>"MP3 audio - "+rate+" kbps|*.mp3")),
            AddExtension=true,OverwritePrompt=true,FilterIndex=Preferences.Data.AudioFormat==2?2+Array.IndexOf(Audio.Mp3Rates,prior):1,
            InitialDirectory=Directory.Exists(root)?root:Path.GetDirectoryName(root),
            FileName=ExportName};
        if(dlg.ShowDialog(Win)!=true)return;
        string target=dlg.FileName;string ext=Path.GetExtension(target).ToLowerInvariant();
        if(ext!=".mp3"&&ext!=".wav"){Say("Choose a .wav or .mp3 file.");return;}
        int rateIndex=dlg.FilterIndex-2;
        int kbps=rateIndex>=0&&rateIndex<Audio.Mp3Rates.Length?Audio.Mp3Rates[rateIndex]:prior;
        try{await SaveVersion(target,kbps);}catch(Exception ex){Alert(ex);}
    }
    async Task SaveVersion(string target,int kbps=256){
        int choice=selected;var audio=choice==0&&activeTake!=null&&activeTake.Key!=sessionKey?activeTake.Load():Samples(choice);
        bool level=RecordingLevel.Applies(choice,result);
        Working(level?"Leveling":"Saving");
        try{
            int channels=Channels(choice);
            var bar=Get<ProgressBar>("Progress");
            if(level)Say("Measuring the entire recording for a -14 LUFS export...");
            Action<int> update=n=>Win.Dispatcher.BeginInvoke(new Action(()=>{
                if(!busy)return;
                bar.Value=n;
                Say(n<60?"Balancing the output level...":"Checking the loudness and true peaks of the saved audio...");
            }));
            var reading=await Task.Run(()=>Audio.SaveSelected(target,audio,channels,level,update,kbps));
            root=Path.GetDirectoryName(target);saved[choice]=true;unsaved=false;
            Preferences.Data.AudioFolder=root;
            Preferences.Data.AudioFormat=String.Equals(Path.GetExtension(target),".mp3",StringComparison.OrdinalIgnoreCase)?2:1;
            if(Preferences.Data.AudioFormat==2)Preferences.Data.Mp3Kbps=kbps;
            bool remembered=Preferences.Save();
            string measured=reading==null?"":"  ·  "+reading.Summary;
            Say("Saved "+versions[choice].ToLowerInvariant()+measured+"  ·  "+target+(remembered?"":" (folder could not be remembered)"));
        }finally{busy=false;Refresh();}
    }
#if PREVIEW
    internal async Task TestConversion(string f){
        pages.SelectedIndex=0;
        await maker.TestConversion(f);
        // No manual transfer call here. The render itself must switch tabs.
        for(int k=0;k<400&&busy;k++)await Task.Delay(60);
        if(busy||!OnRecord||stage==null||!stage.Visible||!HasTrack||guide==null)throw new Exception("Missing automatic video or guide");
        if(Recording||play!=null||stage.Previewing||!Btn("Record").IsEnabled)throw new Exception("Recorder should be idle and ready");
        if(!Label("ReadyHint").Text.Contains("video"))throw new Exception("Missing video instructions");
        if(pair!=maker.Song||backName!=Path.GetFileName(maker.Song.PathFor("Karaoke.mp4"))||
            Get<TextBox>("Artist").Text!=pair.Artist||Get<TextBox>("Title").Text!=pair.Title)throw new Exception("Wrong video or song details");
        Console.WriteLine("PASS render to Record automatically, correct video and song details, microphone idle");
        CheckUI.Shot(Win,"converted.png");
        if(Application.Current.Windows.Count!=1)throw new Exception("Unexpected second window");
        if(pair==null||Pick("BackingMode").SelectedIndex!=0)throw new Exception("Missing pair");
        var demo=Audio.Decode(Path.Combine(Environment.CurrentDirectory,"check.wav"),false);
        Adopt(demo);
        foreach(int index in new[]{1,0}){
            Pick("BackingMode").SelectedIndex=index;
            for(int k=0;k<400&&busy;k++)await Task.Delay(60);
            if(busy||source!=demo||dirty||!unsaved||result.Mix==null||backName.Contains("With Vocals")!=(index==1))throw new Exception("Switching backing lost mix");
            if(index==1)CheckUI.Shot(Win,"singalong.png");
        }
        Console.WriteLine("Both versions mixed with one unsaved take.");
        var previous=result.Mix;
        var oldStage=stage;
        pages.SelectedIndex=0;
        await SendToRecorder(maker.Song,true);
        if(OnRecord||stage!=oldStage||source!=demo||!unsaved||result.Mix!=previous||!maker.CanSend)
            throw new Exception("Automatic transfer disturbed an unsaved session");
        Console.WriteLine("PASS unsaved take and mix protected, manual transfer available");
        pages.SelectedIndex=1;
        stage.ReturnToStudio();Track();pages.SelectedIndex=0;
        if(!maker.CanSend)throw new Exception("Project lost on tab switch");
        Console.WriteLine("Single window, tab persistence and video handoff passed");
    }
    internal Task TestBrowser(){pages.SelectedIndex=0;return maker.TestBrowser();}
    internal void TestTabs(){
        if(OnRecord||!maker.View.IsVisible)throw new Exception("Startup tab");
        maker.TestLinks();
        pages.SelectedIndex=1;
        if(maker.View.IsVisible||!Btn("Record").IsVisible)throw new Exception("Record tab");
        pages.SelectedIndex=0;
        if(!maker.View.IsVisible||Btn("Record").IsVisible)throw new Exception("Maker tab");
        pages.SelectedIndex=1;
    }
    internal async Task TestRecorder(string track){
        int files=Directory.GetFileSystemEntries(root).Length;
        var song=Audio.Decode(track,true,false,42,14);
        back=song;backName="Test song";
        stripped=await RemoveSinger(song);back=stripped;
        var raw=new float[14*Hz];
        for(int i=Hz*2;i<Hz*11;i++)raw[i]=(float)(.14*Math.Sin(2*Math.PI*243*i/Hz));
        Adopt(raw);
        var watch=Stopwatch.StartNew();
        await Render();busy=false;Refresh();
        Console.WriteLine("Separation and render seconds "+watch.Elapsed.TotalSeconds);
        if(stripped==null||stripped.Length!=song.Length||result.Mix==null||selected!=2||source!=raw||result.From>1.8*Hz||result.To<11.45*Hz)
            throw new Exception("Separation, bounds or timing");
        double energy=0,removed=0;
        for(int i=0;i<stripped.Length;i++){
            double diff=song[i]-stripped[i];removed+=diff*diff;energy+=stripped[i]*stripped[i];
        }
        Console.WriteLine("Instrumental RMS {0:F4}, removed RMS {1:F4}",Math.Sqrt(energy/song.Length),Math.Sqrt(removed/song.Length));
        if(energy<.5||removed<.5)throw new Exception("Empty split");
        var cached=stripped;
        var expected=Master.Render(raw,cached,Config(),n=>{});
        if(!System.Linq.Enumerable.SequenceEqual(result.Mix,expected.Mix))throw new Exception("Wrong mix source");
        Console.WriteLine("PASS instrumental + mic, exact rendered mix, original reference timing preserved");
        CheckUI.Shot(Win,"replace.png");
        Seek(3,true);await Task.Delay(300);
        if(play==null||play.Seconds<=3.05)throw new Exception("Playback after waveform seek");
        Seek(8,true);await Task.Delay(180);
        if(play==null||play.Seconds<=8.01)throw new Exception("Moving seek failed");
        StopPlaying();OpenCut();
        if(play!=null||first!=result.DetectedFrom||last!=result.DetectedTo)throw new Exception("Slider reset");
        Slide("EdgeStart").Value=.5;Slide("EdgeEnd").Value=12.5;
        CheckUI.Shot(Win,"cut.png");
        if(first!=Hz/2||last!=25*Hz/2)throw new Exception("Slider position");
        Btn("HearEnd").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(80);if(toolPlayer==null)throw new Exception("Preview ending");
        CloseTools();
        if(cutIn!=-1||toolPlayer!=null)throw new Exception("Cancel trim");
        OpenCut();SetRange(Hz/2,25*Hz/2);Get<CheckBox>("CropMusic").IsChecked=true;
        CommitEdges();await Render();busy=false;Refresh();
        if(result.From!=Hz/2||result.To!=25*Hz/2||result.Mix.Length!=24*Hz||result.MixFrom!=Hz/2||stripped!=cached||source!=raw)throw new Exception("Trim not applied");
        if(source.Length!=14*Hz||!unsaved||Directory.GetFileSystemEntries(root).Length!=files)throw new Exception("Unexpected save");
        OpenCut();SetRange(last+1,0);
        if(last-first<Hz/6)throw new Exception("Boundaries crossed");
        Btn("DetectCut").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(first!=result.DetectedFrom||last!=result.DetectedTo)throw new Exception("Reset to detection");
        CloseTools();Track();
        if(stripped!=null||!Have)throw new Exception("Stale instrumental");
        Adopt(new float[2*Hz]);if(cutIn!=-1||cutOut!=-1||trimMusic)throw new Exception("Trim leaked to another take");
        Console.WriteLine("PASS click to play, trim preview, cancel, reset, render, limits and new take");
    }
    internal async Task TestHumPage(){
        var tone=new float[12*Hz];
        for(int i=0;i<tone.Length;i++)tone[i]=(float)(.13*Math.Sin(2*Math.PI*250*i/Hz));
        Adopt(tone);await Render();busy=false;Refresh();
        humFixture=Path.Combine(Environment.CurrentDirectory,"HumFixture");
        Directory.CreateDirectory(humFixture);
        File.WriteAllText(Path.Combine(humFixture,"index.html"),@"<!doctype html><meta charset=utf-8>
        <button role=tab aria-selected=true>Hum / Cover</button>
        <button id=hum aria-label='Click and Hum'>Click and Hum</button>
        <div id=found></div>
        <script>hum.onclick=async()=>{
          try {
            const stream=await navigator.mediaDevices.getUserMedia({audio:true});
            const ac=new AudioContext();await ac.resume();const fft=ac.createAnalyser();
            ac.createMediaStreamSource(stream).connect(fft);
            const bin=new Uint8Array(fft.frequencyBinCount);
            let ok=0,total=0;
            const timer=setInterval(()=>{
                fft.getByteFrequencyData(bin);total++;
                const peak=bin.indexOf(Math.max(...bin))*ac.sampleRate/fft.fftSize;
                if(Math.abs(peak-250)<35)ok++;
                if(total===90){
                   clearInterval(timer);stream.getTracks().forEach(t=>t.stop());ac.close();
                   if(ok>72)found.innerHTML='<h2>Blue Sky</h2><p>Example Band</p><button>View Details</button>';
                }
            },100);
          }catch(e){found.innerText=e.message;}
        }</script>");
        OpenHum(false);CheckUI.Shot(Win,"melody.png");
        if(page!=null||AutoHum)throw new Exception("Audio sent without opt-in");
        BeginHum();
        for(int i=0;i<300&&!Btn("UseHum").IsEnabled;i++)await Task.Delay(100);
        if(Get<TextBox>("HumTitle").Text!="Blue Sky"||Get<TextBox>("HumArtist").Text!="Example Band")throw new Exception("Hum fixture: "+Label("HumStatus").Text);
        Btn("UseHum").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(ToolsOpen||!unsaved||source!=tone||Get<TextBox>("Title").Text!="Blue Sky")throw new Exception("Apply match");
        Console.WriteLine("PASS WebView2 250 Hz virtual input, result and manual naming");
    }
    internal async Task TestRecognition(string vocal,string project){
        var song=Singlight.Project.Open(project);Singlight.Identify.Remember(song);
        int before=Directory.GetFileSystemEntries(root).Length;
        Adopt(Audio.Decode(vocal,false));await Render();busy=false;Refresh();Recognize(false);
        for(int i=0;i<1100&&identifying!=null;i++)await Task.Delay(100);
        if(identifying!=null||Get<TextBox>("Artist").Text!=song.Artist||Get<TextBox>("Title").Text!=song.Title)
            throw new Exception("Missing identification in the export name");
        CheckUI.Shot(Win,"auto-name.png");
        if(before!=Directory.GetFileSystemEntries(root).Length||!unsaved)throw new Exception("Unexpected save during identification");
        Get<TextBox>("Title").Text="My preferred title";Recognize(false);
        if(Get<TextBox>("Title").Text!="My preferred title")throw new Exception("Manual change overwritten");
        Console.WriteLine("Local match populated artist and title, manual edit kept, no autosave");
        var opt=Get<CheckBox>("AutoLyrics");
        int calls=0;
        mockWeb=(url,ct)=>{
            calls++;
            if(url.StartsWith("https://genius.com/"))return @"{""response"":{""hits"":[{""result"":{""title"":""Northern Spring"",""artist_names"":""Harbor""}}]}}";
            return @"[{""trackName"":""Northern Spring"",""artistName"":""Harbor"",""plainLyrics"":""Hundreds of sparrows in the quiet morning sky above the trees""}]";
        };
        const string testWords="Hundreds of sparrows in the quiet morning sky above the trees";
        NameFields(new Singlight.SongName());ForgetRecognition();
        analysisFixture=new Singlight.Recognition{Words=testWords};
        opt.IsChecked=false;Recognize(false);
        if(calls!=0||!NeedName())throw new Exception("Offline toggle failed");
        opt.IsChecked=true;ForgetRecognition();Recognize(false);
        for(int i=0;i<100&&identifying!=null;i++)await Task.Delay(50);
        if(calls!=2||identifying!=null||Get<TextBox>("Artist").Text!="Harbor"||Get<TextBox>("Title").Text!="Northern Spring")throw new Exception("Online name missing");
        CheckUI.Shot(Win,"web-name.png");
        ForgetRecognition();NameFields(new Singlight.SongName());
        analysisFixture=new Singlight.Recognition{Words=testWords};
        // Make the simulated reply wait for the edit even on a fast CPU.
        var resolver=mockWeb;
        using(var typed=new System.Threading.ManualResetEventSlim(false)){
            mockWeb=(url,ct)=>{typed.Wait(ct);return resolver(url,ct);};
            Recognize(false);Get<TextBox>("Title").Text="Name typed while waiting";
            typed.Set();
        for(int i=0;i<100&&identifying!=null;i++)await Task.Delay(50);
        }
        mockWeb=resolver;
        if(identifying!=null||Get<TextBox>("Title").Text!="Name typed while waiting"||Get<TextBox>("Artist").Text!="")throw new Exception("Late match replaced edits");
        if(before!=Directory.GetFileSystemEntries(root).Length||!unsaved)throw new Exception("Unexpected save");
        Console.WriteLine("Automatic lyric search, opt-out, artist and title, late edits and unsaved take passed with simulated services.");
        OpenHum(false);if(page!=null||!Finding||AutoHum)throw new Exception("Unexpected search");
        var selection=Slide("StartHum");selection.Value=selection.Maximum;
        if(HumLast-HumFirst>10*Hz||HumLast>source.Length)throw new Exception("Clip bounds");
        Get<TextBox>("HumArtist").Text="Example Artist";Get<TextBox>("HumTitle").Text="A Song";
        Btn("UseHum").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(ToolsOpen||Get<TextBox>("Artist").Text!="Example Artist"||Get<TextBox>("Title").Text!="A Song"||!unsaved)throw new Exception("Melody handoff");
        Console.WriteLine("PASS free melody UI, clip bounds, no sending before opt-in and manual handoff");
    }
    internal async Task TestBridge(string path){
        var song=Singlight.Project.Open(path);
        Make(path);
        CheckUI.Shot(Win,"project.png");
        if(maker.View.FindName("Sync")!=null)throw new Exception("Unexpected sync button");
        if(!maker.CanSend)throw new Exception("Handoff disabled");
        await SendToRecorder(maker.Song);
        if(!HasTrack||stage==null||guide==null||Config().SongGuide==null||Get<TextBox>("Artist").Text!=song.Artist||Get<TextBox>("Title").Text!=song.Title)
            throw new Exception("Karaoke handoff failed");
        Win.UpdateLayout();CheckUI.Shot(Win,"handoff.png");
        Track();
        if(stage!=null||guide!=null)throw new Exception("Removed guide retained");
        Console.WriteLine("Video, melody and metadata handoff passed.");
    }
    async Task PanelChecks(){
        var panel=new EffectsPanel(Win,Config().Fx,0,new float[2*Audio.Rate],0,0);
        var view=panel.Dialog;view.Opacity=0;view.ShowInTaskbar=false;view.ShowActivated=false;
        view.Show();view.UpdateLayout();
        panel.TestPreset(1);
        if(panel.Values.Echo!=12||panel.Values.Time!=108)throw new Exception("Preset binding");
        CheckUI.Shot(view,"effects.png");
        await panel.TestPreview(false);
        if(!panel.IsPlaying)throw new Exception("Before failed");
        await panel.TestPreview(true);
        if(!panel.IsPlaying)throw new Exception("After failed");
        view.Close();
        if(panel.IsPlaying||fx.Echo!=0)throw new Exception("Cancel failed");
        Console.WriteLine("Before/after and preset binding passed");
    }
    internal async Task TestStage(string path){
        await LoadTrack(Path.Combine(Environment.CurrentDirectory,"check.mp3"));
        if(stage!=null||!HasTrack)throw new Exception("Unexpected window for audio");
        Track();
        await LoadTrack(path);
        if(stage==null||!stage.Visible||stage.Index!=0)throw new Exception("No video");
        double music=Slide("Music").Value;
        Slide("Monitor").Value=29;Slide("PreviewVolume").Value=68;
        if(stage.TestLevel!=68)throw new Exception("Video volume not linked");
        stage.PlayFrom(0.6);
        if(!stage.Previewing||stage.PlayTime<.55)throw new Exception("Video click to play");
        if(stage.TestOutput!=.68f)throw new Exception("Initial preview volume");
        stage.TestLevel=37;
        if(stage.TestOutput!=.37f||Slide("PreviewVolume").Value!=37||Slide("Monitor").Value!=29)throw new Exception("Preview volume");
        stage.TestMute();
        if(stage.TestOutput!=0||Slide("PreviewVolume").Value!=0||Slide("Monitor").Value!=29)throw new Exception("Mute");
        stage.TestMute();
        if(stage.TestOutput!=.37f)throw new Exception("Unmute");
        await Task.Delay(1350);
        int delta=(int)(stage.PlayTime*Frames.Fps)-stage.Index;
        Console.WriteLine("Preview audio {0:0.000}s, video frame {1}, delta {2}",stage.PlayTime,stage.Index,delta);
        if(stage.Index<10||Math.Abs(delta)>5)throw new Exception("Video lag");
        stage.TestPreview();await Task.Delay(130);
        int paused=stage.Index;await Task.Delay(160);
        if(stage.Index!=paused||stage.Previewing)throw new Exception("Pause");
        stage.ShowFrame(5.2);await Task.Delay(960);
        if(stage.Index!=130)throw new Exception("Seek "+stage.Index);
        CheckUI.Shot(Win,"stage.png");
        stage.TestFull(true);stage.TestFull(false);
        stage.ReturnToStudio();if(stage.Visible)throw new Exception("Close");
        await stage.Cue();
        if(stage.Index!=0||!stage.Visible)throw new Exception("Cue");
        Toggle();
        for(int k=0;k<100&&busy;k++)await Task.Delay(80);
        if(!Recording||play==null)throw new Exception("Recording did not start");
        if(play.Volume!=.29f)throw new Exception("Initial backing volume");
        stage.TestFull(true);stage.TestLevel=53;
        if(play.Volume!=.53f||Slide("Monitor").Value!=53||Slide("PreviewVolume").Value!=37)throw new Exception("Recording volume");
        stage.TestMute();
        if(play.Volume!=0||Slide("Music").Value!=music||Slide("PreviewVolume").Value!=37||!Recording)throw new Exception("Recording mute");
        stage.TestMute();stage.TestFull(false);
        if(play.Volume!=.53f||Slide("Music").Value!=music)throw new Exception("Recording restore");
        Console.WriteLine("Video volume, mute, unmute and full screen during recording passed");
        await Task.Delay(1400);
        delta=(int)(play.Seconds*Frames.Fps)-stage.Index;
        Console.WriteLine("Backing audio {0:0.000}s, video frame {1}, delta {2}",play.Seconds,stage.Index,delta);
        if(stage.Index<15||Math.Abs(delta)>5)Console.WriteLine("Slow startup");
        for(int i=0;i<6;i++){
            await Task.Delay(1000);delta=(int)(play.Seconds*Frames.Fps)-stage.Index;
            Console.WriteLine("Playing {0:0.000}s, video frame {1}, delta {2}, {3}",play.Seconds,stage.Index,delta,stage.DebugTime);
        }
        if(Math.Abs(delta)>3)throw new Exception("Track clock");
        Toggle();
        for(int k=0;k<100&&busy;k++)await Task.Delay(80);
        if(Recording||busy||selected!=2||Samples(2)==null||!unsaved)throw new Exception("Recording did not produce an unsaved mix");
        Seek(4.0);stage.Show();Listen();
        stage.TestLevel=85;
        if(play==null||play.Volume!=.85f||Slide("Music").Value!=music)throw new Exception("Mix preview volume");
        await Task.Delay(950);
        if(play==null||Math.Abs(stage.Index-play.Seconds*Frames.Fps)>4)throw new Exception("Mix playback");
        Listen();Track();
        if(stage!=null)throw new Exception("Removing a video did not clean up");
        Console.WriteLine("Video tests passed");
    }
    internal async Task Demo(string dir){
        await PanelChecks();
        var prior=CapturePreset();var trial=CapturePreset();trial.Name="Studio check";trial.Fx.AutoEq=38;trial.Fx.SmartEq=73;trial.Fx.Adapt=30;trial.Fx.Declip=23;trial.Fx.Blend=73;trial.Fx.Wet=24;trial.Voice=87;
        Preferences.Data.Custom[trial.Name]=trial;
        ListPresets(trial.Name);Recall();StoreSettings();
        var loaded=Preferences.Load();
        if(loaded.Last==null||loaded.Last.Fx.AutoEq!=38||loaded.Last.Fx.SmartEq!=73||loaded.Last.Fx.Adapt!=30||loaded.Last.Fx.Declip!=23||loaded.Custom[trial.Name].Fx.Blend!=73||loaded.Last.Fx.Wet!=24||loaded.Last.Voice!=87)throw new Exception("Preset round trip");
        Preferences.Data.Custom.Remove(trial.Name);ListPresets(prior.Name);ShowPreset(prior);StoreSettings();
        Console.WriteLine("Preset and last-used settings persisted.");
        Singlight.Player.Play(Path.Combine(dir,"check.mp3"),.55,1.0);
        await Task.Delay(150);
        if(Singlight.Player.Status("mode")!="playing"||Singlight.Player.Position<=.55)throw new Exception("Line player start");
        await Task.Delay(650);
        if(Singlight.Player.Status("mode")=="playing"||Math.Abs(Singlight.Player.Position-1.0)>.025)throw new Exception("Line player end");
        Singlight.Player.Stop();Console.WriteLine("Line playback range passed.");
        var audio=Audio.Decode(Path.Combine(dir,"check.wav"),false);
        back=Audio.Decode(Path.Combine(dir,"mix.wav"),true);backName="Practice instrumental.wav";
        Adopt(audio);
        await Render();busy=false;Refresh();
        if(!Have||Samples(1)==null||Samples(2)==null||!Btn("Export").IsEnabled||selected!=2||!unsaved)
            throw new Exception("Missing output");
        var takeBefore=source;
        pages.SelectedIndex=0;pages.SelectedIndex=1;
        if(source!=takeBefore||!unsaved)throw new Exception("Tab switch lost take");
        if(Get<Expander>("SongDetails").IsExpanded)throw new Exception("Song details default");
        SetWaveHeight(168);Win.UpdateLayout();
        if(Math.Abs(Get<Border>("TimelineCard").ActualHeight-168)>1)throw new Exception("Resize audio-only timeline");
        SetWaveHeight(200);Win.UpdateLayout();
        Choose(0);Seek(3.0);CompareVersion(1);
        if(Math.Abs(VideoPosition(position)-3.0)>.001)throw new Exception("A/B offset");
        Get<CheckBox>("MatchLevel").IsChecked=true;
        Listen();await Task.Delay(100);CompareVersion(0);
        if(play==null||Math.Abs(play.Volume-PreviewGain*result.MatchDry)>.001||Math.Abs(position-3.1)>.50)
            throw new Exception("Matched preview or resume");
        Listen();Get<CheckBox>("MatchLevel").IsChecked=false;
        Choose(1);
        Console.WriteLine("PASS collapsed details, audio timeline size, dry/wet position and level matching");
        var restore=CapturePreset();
        foreach(int version in new[]{1,2}){
            Choose(version);Seek(1.1,true);var active=play;
            if(active==null||active.Feed==null)throw new Exception("Missing live device");
            foreach(int amount in new[]{0,25,75,100}){
                fx.Wet=amount;fx.Harmony=amount/2;Change();
                await Task.Delay(100);
                if(play!=active||play.Ended||play.Feed.Error!=null)throw new Exception("Interrupted playback");
            }
            if(play.Seconds<1.3)throw new Exception("Playhead stalled");
            Listen();
        }
        ShowPreset(restore);CancelUpdate();Choose(1);
        Console.WriteLine("Live mix and master controls kept the device running.");
        takeShift=takeShift==-45?-30:-45;Change();
        if(!dirty||!Btn("Apply").IsEnabled)throw new Exception("Settings change not detected");
        await Render();busy=false;Refresh();Choose(1);
        var before=source;
        if(!keeps.Exists(t=>t.Raw==before))throw new Exception("Missing session take");
        if(Directory.GetFileSystemEntries(root).Length!=0)throw new Exception("Unexpected automatic files");
        string originalFolder=Preferences.Data.AudioFolder;
        string output=Path.Combine(root,"selected.wav");
        try{
            await SaveVersion(Path.Combine(root,"missing","cancelled.wav"));
            throw new Exception("Save should have failed");
        }catch(DirectoryNotFoundException){}
        if(!unsaved||source!=before)throw new Exception("Failed save lost the take");
        if(Preferences.Data.AudioFolder!=originalFolder)throw new Exception("Failed export changed folder");
        await SaveVersion(output);
        if(Preferences.Load().AudioFolder!=root||Preferences.Load().AudioFormat!=1)throw new Exception("WAV folder");
        if(unsaved||!saved[1]||saved[0]||saved[2]||Audio.ReadWave(output).Length!=result.Vocal.Length||Directory.GetFileSystemEntries(root).Length!=1)
            throw new Exception("Did not save only the selected version");
        await Render();busy=false;Refresh();Choose(1);
        if(!unsaved||Directory.GetFileSystemEntries(root).Length!=1||saved[1])throw new Exception("Reapplying effects wrote a file");
        string mp3dir=Directory.CreateDirectory(Path.Combine(root,"MP3")).FullName;
        await SaveVersion(Path.Combine(mp3dir,"selected.mp3"));
        if(Preferences.Load().AudioFolder!=mp3dir||Preferences.Load().AudioFormat!=2)throw new Exception("MP3 folder");
        Console.WriteLine("PASS audio export preferences after WAV, MP3 and failed save");
        await Render();busy=false;Refresh();Choose(1);
        Console.WriteLine("Manual save, cancellation, close, failed save and remaster tests passed.");
    }
#endif
 }
 internal static class FinishTone {
    static System.Media.SoundPlayer player;
    // Keep device startup off the UI thread. Queue individual detents so
    // one fast mouse event crossing two boundaries still makes two clicks.
    // Kenney Interface Sounds (CC0), Switch 4 at the chosen 100% level.
    static readonly Lazy<byte[]> tabClick=new Lazy<byte[]>(ClickWave);
    static int queuedClicks;
    internal static void Click(){
        if(System.Threading.Volatile.Read(ref queuedClicks)>=3)return;
        if(System.Threading.Interlocked.Increment(ref queuedClicks)!=1)return;
        Task.Run(()=>{
            do{
                try{
                    using(var stream=new MemoryStream(tabClick.Value,false))
                    using(var sound=new System.Media.SoundPlayer(stream))sound.PlaySync();
                }catch(Exception ex){Trace.WriteLine(ex.Message);}
            }while(System.Threading.Interlocked.Decrement(ref queuedClicks)>0);
        });
    }
    internal static byte[] ClickWave(){
        using(var stream=typeof(FinishTone).Assembly.GetManifestResourceStream("TabClicks.bin"))
        using(var reader=new BinaryReader(stream))return Wave((int)stream.Length/2,t=>reader.ReadInt16());
    }
    internal static byte[] Sunrise(){
        return Wave(52920,t=>{
            double x=.65*Note(t,293.665)+.58*Note(t-.045,440)+.58*Note(t-.105,554.365)+.5*Note(t-.18,659.255);
            double tail=Math.Min(1,(1.2-1.0/44100-t)/.22);
            return (short)(4200*x*tail*tail*(3-2*tail));
        });
    }
    static byte[] Wave(int count,Func<double,short> sample){
        const int rate=44100;
        using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream)){
            writer.Write(0x46464952);writer.Write(36+count*2);writer.Write(0x45564157);
            writer.Write(0x20746d66);writer.Write(16);writer.Write((short)1);writer.Write((short)1);
            writer.Write(rate);writer.Write(rate*2);writer.Write((short)2);writer.Write((short)16);
            writer.Write(0x61746164);writer.Write(count*2);
            for(int n=0;n<count;n++)writer.Write(sample(n/(double)rate));
            return stream.ToArray();
        }
    }
    static double Note(double t,double hz){
        if(t<=0)return 0;
        double phase=2*Math.PI*hz*t;
        double env=.5-.5*Math.Cos(Math.PI*Math.Min(1,t/.085));
        return env*Math.Exp(-2.7*t)*(.6*Math.Sin(phase)+.4*Math.Sin(phase*1.003));
    }
    internal static readonly string[] MagicSounds={"Ripple","Bloom","Grove"};
    internal const string DefaultMagic="Bloom";
    internal static Stream Magic(string choice){
        string asset=Array.IndexOf(MagicSounds,choice)<0?DefaultMagic:choice;
        return typeof(FinishTone).Assembly.GetManifestResourceStream(asset+".wav");
    }
    internal static void Play(bool magic){
        if(Preferences.Data.MuteCompletion)return;
        try{
            Stop();
            player=new System.Media.SoundPlayer(magic?Magic(Preferences.Data.MagicSound):new MemoryStream(Sunrise(),false));
            player.Load();
            player.Play();
        }catch(Exception){Stop();}
    }
    internal static void Stop(){
        if(player==null)return;
        try{player.Stop();player.Dispose();}catch(Exception){}player=null;
    }
 }
 internal static class RuntimeCheck {
    const string Link="https://github.com/microsoft/onnxruntime/releases/download/v1.32.0/onnxruntime-win-x64-1.32.0.zip";
    static int Probe(){
        try{
            string engine=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"engine");
            var worker=Path.Combine(engine,"Separate.exe");
            if(!File.Exists(worker))return -1;
            using(var proc=Process.Start(new ProcessStartInfo(worker,"--check-onnx"){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=engine
            })){
                if(!proc.WaitForExit(10000)){proc.Kill();return -2;}
                return proc.ExitCode;
            }
        }catch{return -2;}
    }
    internal static async void OnLoaded(object sender,RoutedEventArgs args){
        var win=(Window)sender;
        win.Loaded-=OnLoaded;
        int result=await Task.Run(()=>Probe());
        if(result==0||!win.IsVisible)return;
        if(result<14||result>17){
            MessageBox.Show(win,result==-1?"The audio worker is missing. Extract the complete Singlight ZIP, including the engine folder.":"Singlight could not check the audio worker. Try restarting the app. You can keep using the recorder.","Audio setup",MessageBoxButton.OK,MessageBoxImage.Information);
            return;
        }
        string note=result==14?"Windows ONNX Runtime is missing.":result==15?"Your Windows ONNX Runtime is too old.":result==17?"The local ONNX Runtime does not match the supported download.":"Windows could not load ONNX Runtime. Check the Microsoft Visual C++ x64 runtime as well.";
        string message=note+"\n\nVocal separation needs ONNX Runtime 1.14 or newer. You can still record and play existing projects.\n\nDownload Microsoft's ONNX Runtime 1.32.0 for Windows x64 (92 MB)?\n\nExtract the ZIP, copy lib\\onnxruntime.dll into SinglightStudio\\engine and restart Singlight. Leave Windows system files untouched.";
        if(MessageBox.Show(win,message,"Vocal separation setup",MessageBoxButton.YesNo,MessageBoxImage.Information,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try{Process.Start(new ProcessStartInfo(Link){UseShellExecute=true});}
        catch{MessageBox.Show(win,"Open this link in your browser. You can also find it in START-HERE.txt.\n\n"+Link,"ONNX Runtime download");}
    }
 }
 internal static class Program {
    [STAThread] public static void Main(string[] args){
        if(CrashReports.Observe(args))return;
        if(args.Length==1&&args[0]=="--verify-build"){
            try{StartupCheck.Run();File.WriteAllText("Check.log","PASS Singlight Studio build checks");}
            catch(Exception ex){File.WriteAllText("Check.log",ex.ToString());Environment.ExitCode=1;}
            return;
        }
        if(args.Length==1&&args[0]=="--verify-sound"){
            try{StartupCheck.Run();}
            catch(Exception ex){Environment.ExitCode=1;MessageBox.Show(ex.ToString(),"Singlight startup check");}
            return;
        }
        try{
            if(Updates.Forward(args))return;
            System.Windows.Forms.Application.EnableVisualStyles();
            CrashReports.Begin(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"CrashReports"));
            CrashReports.StartObserver();
            AppDomain.CurrentDomain.UnhandledException+=(o,e)=>CrashReports.Log("Unhandled exception",e.ExceptionObject as Exception,true);
            var app=new Application();
            app.DispatcherUnhandledException+=(o,e)=>CrashReports.Log("Unhandled UI exception",e.Exception,true);
            var ui=new Studio(null);
            CrashReports.Mark(Activity.CreateKaraoke);
            if(args.Length==2&&args[0]=="--live"&&File.Exists(args[1])&&String.Equals(Path.GetExtension(args[1]),".singlight",StringComparison.OrdinalIgnoreCase)){
                string project=Path.GetFullPath(args[1]);
                ui.Win.Loaded+=delegate{ui.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>ui.OpenParts(project)));};
            }
            else if(args.Length>0&&File.Exists(args[0]))ui.Make(Path.GetFullPath(args[0]));
            else if(args.Length==0||args[0]=="--live")ui.ShowPlayerOnStart(args.Length!=0);
            ui.Win.Loaded+=RuntimeCheck.OnLoaded;
            app.Run(ui.Win);
        }
        catch(Exception e){
            Environment.ExitCode=1;
            bool saved=CrashReports.Log("Unexpected application error",e,true);
            MessageBox.Show(e.Message+(saved?"\n\nLocal report saved in "+CrashReports.Folder:""),"Singlight Studio");
        }finally{CrashReports.Close();}
    }
 }
}
