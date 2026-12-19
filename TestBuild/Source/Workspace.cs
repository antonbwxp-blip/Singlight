using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace VoiceRoom {
 internal sealed class Snapshot {
    public Effects Fx;
    public int Noise=68,Tune=60,Voice=100,Music=65,Delay,Mode;
    public bool Enabled=true;
    public string Name;
 }
 // This record stays in the local user profile, never in Song.singlight.
 internal sealed class PendingInput {
    public string Folder,Hash,Source,Id;
    public long Bytes,Created,Written;
    static string FilePath{
        get{
#if PREVIEW || VERIFYAUDIO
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
    public string Destination,AudioFolder;
    public int RecentHeight,SessionWidth=292;
    public int AudioFormat=1,TimelineHeight=200,ExportMode,CompletionStyle;
    public string[] RecentVideos=new string[0];
    public bool HideRecents,RecentsInitialized,MuteCompletion,EnhancedRemoval;
    public Snapshot Last;
    public SingerProfile Singer;
    public bool UseSinger;
    public Dictionary<string,Snapshot> Custom=new Dictionary<string,Snapshot>();
    static string FilePath{
        get{
#if PREVIEW || VERIFYAUDIO
            return Path.Combine(Environment.CurrentDirectory,"preferences-test.json");
#else
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Singlight Studio","preferences-2.20-test.json");
#endif
        }
    }
    public static readonly Preferences Data=Load();
    internal static Preferences Load(){
        try{
            string input=FilePath;
#if !PREVIEW && !VERIFYAUDIO
            if(!File.Exists(input))input=Path.Combine(Path.GetDirectoryName(input),"preferences-live.json");
            if(!File.Exists(input))input=Path.Combine(Path.GetDirectoryName(input),"preferences.json");
#endif
            if(File.Exists(input)&&new FileInfo(input).Length<1024*1024){
                var p=Singlight.Studio.Json().Deserialize<Preferences>(File.ReadAllText(input));
                if(p!=null&&p.Custom!=null&&p.Custom.All(v=>v.Value!=null&&v.Value.Fx!=null))return p;
            }
        }catch{}
        return new Preferences();
    }
    public static bool Save(){
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            Singlight.SafeFiles.Write(FilePath,Singlight.Studio.Json().Serialize(Data));return true;
        }catch{return false;}
    }
 }
 internal partial class Studio {
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int key,ref int value,int size);
    internal static void DarkCaption(Window w){
        try{var window=new System.Windows.Interop.WindowInteropHelper(w).Handle;
            int dark=1,color=0x181110,white=0xF6F3F0;
            if(DwmSetWindowAttribute(window,20,ref dark,4)!=0)DwmSetWindowAttribute(window,19,ref dark,4);
            DwmSetWindowAttribute(window,35,ref color,4);DwmSetWindowAttribute(window,36,ref white,4);
        }catch(EntryPointNotFoundException){}
    }
    Singlight.Project pair;
    bool versionChange,ready;
    DispatcherTimer persist=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
    readonly List<Action> reflect=new List<Action>();
    Snapshot CapturePreset(){
        var copy=fx.Copy();copy.Reverb=(int)Slide("Room").Value;
        return new Snapshot{Name=Pick("Tone").SelectedItem as string,Fx=copy,
            Tune=(int)Slide("Tune").Value,Noise=(int)Slide("Reduce").Value,Mode=Pick("PitchMode").SelectedIndex,
            Music=(int)Slide("Music").Value,Voice=(int)Slide("VoiceGain").Value,Delay=(int)Slide("Shift").Value,
            Enabled=Get<CheckBox>("Filters").IsChecked==true};
    }
    void StoreSettings(){
        persist.Stop();Preferences.Data.Last=CapturePreset();
        if(!Preferences.Save())Say("Could not write preferences. Settings will last for this session.");
    }
    void ShowPreset(Snapshot state){
        if(state==null||state.Fx==null)return;
        settingPreset=true;
        fx=state.Fx.Copy();fx.GlobalMix();
        Slide("Room").Value=fx.Reverb;Slide("Tune").Value=state.Tune;Slide("Reduce").Value=state.Noise;
        Slide("VoiceGain").Value=state.Voice;Slide("Music").Value=state.Music;Slide("Shift").Value=state.Delay;
        Get<CheckBox>("Filters").IsChecked=state.Enabled;Pick("PitchMode").SelectedIndex=state.Mode==1?1:0;
        foreach(var a in reflect)a();
        settingPreset=false;Change();
    }
    void Recall(){
        if(settingPreset)return;
        Snapshot custom;var name=Pick("Tone").SelectedItem as string;
        if(name==null)return;
        if(Preferences.Data.Custom.TryGetValue(name,out custom))ShowPreset(custom);
        else{var preset=CapturePreset();preset.Fx=Effects.Preset(Pick("Tone").SelectedIndex);preset.Noise=68;preset.Tune=60;ShowPreset(preset);}
        Get<DockPanel>("PresetEditor").Visibility=Visibility.Collapsed;
    }
    void ListPresets(string name){
        settingPreset=true;
        Pick("Tone").ItemsSource=Effects.Names.Concat(Preferences.Data.Custom.Keys.OrderBy(x=>x)).ToArray();
        Pick("Tone").SelectedItem=name;
        if(Pick("Tone").SelectedIndex<0)Pick("Tone").SelectedIndex=0;
        settingPreset=false;
    }
    void ControlRow(StackPanel parent,string name,string field,int min,int max,string suffix,string help){
        var info=typeof(Effects).GetField(field);
        var line=new Grid{Height=40,ToolTip=help};
        var title=new TextBlock{Text=name,VerticalAlignment=VerticalAlignment.Center,FontSize=13};
        var label=new TextBlock{HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Foreground=lilac,FontSize=13};
        var slider=new Slider{Minimum=min,Maximum=max,Margin=new Thickness(129,0,57,0),SmallChange=1,LargeChange=5};
        System.Windows.Automation.AutomationProperties.SetName(slider,name);
        Action display=()=>{int v=(int)slider.Value;label.Text=(field=="Decay"?(v*.01).ToString("0.00"):v.ToString())+suffix;
            info.SetValue(fx,v);};
        slider.ValueChanged+=delegate{display();if(!settingPreset)Change();};
        reflect.Add(()=>{slider.Value=(int)info.GetValue(fx);display();});
        line.Children.Add(title);line.Children.Add(slider);line.Children.Add(label);parent.Children.Add(line);
    }
    StackPanel Group(string name,bool open){
        var group=new StackPanel();
        var pane=new Expander{Header=name,IsExpanded=open,Foreground=BrushFor("#EEEAFD"),FontWeight=FontWeights.SemiBold,FontSize=15,Content=group,Margin=new Thickness(0,11,0,4)};
        group.Margin=new Thickness(0,6,0,3);Get<StackPanel>("RackRows").Children.Add(pane);return group;
    }
    void LayoutSession(){
        ApplyRecentSize();
        var left=Get<ScrollViewer>("ChannelScroll");var slim=Get<Expander>("SmallSession");
        var sidebar=Get<Border>("ChannelSidebar");var controls=Get<StackPanel>("SessionControls");
        bool narrow=Win.ActualWidth<1260;
        if(narrow&&left.Content!=null){
            left.Content=null;slim.Content=controls;slim.IsExpanded=true;
        }else if(!narrow&&slim.Content!=null){
            slim.Content=null;left.Content=controls;
        }
        sidebar.Visibility=narrow?Visibility.Collapsed:Visibility.Visible;
        slim.Visibility=narrow?Visibility.Visible:Visibility.Collapsed;
    }
    void InitRack(){
        Win.SizeChanged+=delegate{LayoutSession();};
        Win.Loaded+=delegate{LayoutSession();};
        var rows=Get<StackPanel>("RackRows");
        ControlRow(rows,"Dry / Wet","Wet",0,100,"%","All vocal effects together. 0% is your dry voice. 100% is the full effect chain. Backing level stays independent.");
        ControlRow(rows,"AI Voice Fixer","Fix",0,100,"%","Neural cleanup, pitch and dynamics. With a melody guide, checks consistent timing drift when manual timing is zero.");
        ControlRow(rows,"AI Reconstruct","Rebuild",0,100,"%","AI Vocal Reconstruction. Repair brief dropouts, even out held notes and align phrase entries to the song guide. Start near 25%. Use Original to compare.");
        ControlRow(rows,"Vocal Blend","Blend",0,100,"%","Adapts vocal level, low frequencies and ambience to the backing music in the mix.");
        InitCoach(rows);
        var smart=Group("Microphone & EQ",false);
        ControlRow(smart,"AI Auto EQ","AutoEq",0,100,"%","Estimate a gentle seven-band correction from the vocal tone across the take. Set to zero to keep the mic colour.");
        ControlRow(smart,"Smart EQ","SmartEq",0,100,"%","Ease low boom, harsh high notes and sharp consonants only while they stand out.");
        ControlRow(smart,"Adapt to input","Adapt",0,100,"%","Adjust compression, leveling, de-essing and cleanup for this take. Controls set to zero stay off.");
        ControlRow(smart,"Clip repair","Declip",0,100,"%","Round off short, flat peaks before EQ. Severe clipping needs a quieter retake.");
        micNote=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12,LineHeight=17,Foreground=mint,FontWeight=FontWeights.Normal,Margin=new Thickness(0,5,0,4)};
        smart.Children.Add(micNote);
        var dyn=Group("Tone & dynamics",false);
        var space=Group("Space & colour",false);
        ControlRow(dyn,"Body","Body",-6,6," dB","At 175 Hz, add fullness to a thin voice or cut boom from close miking.");
        ControlRow(dyn,"Presence","Clarity",-6,6," dB","Around 3 kHz, add definition to lyrics. Reduce this if high notes sound harsh.");
        ControlRow(dyn,"Air","Air",-6,6," dB","Lift or soften the top end above 9 kHz. Too much can emphasize hiss.");
        ControlRow(dyn,"De-esser","Ess",0,100,"%","Soften sharp S and T sounds. Back off if consonants lose clarity.");
        ControlRow(dyn,"Leveling","Level",0,100,"%","Smooth volume differences between phrases. Keep this low for expressive dynamics.");
        ControlRow(dyn,"Compression","Comp",0,100,"%","Tame louder peaks and keep the lead forward. High values can flatten the performance.");
        ControlRow(space,"Saturation","Drive",0,100,"%","Blend in soft harmonic distortion. Start low for warmth or push it for a rock vocal.");
        ControlRow(space,"Doubler","Width",0,70,"%","Add two gently modulated voices to the sides while the main vocal stays centered.");
        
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
        Pick("BackingMode").ItemsSource=new[]{"Instrumental","With vocals"};
        Pick("BackingMode").SelectionChanged+=async delegate{
            if(versionChange||pair==null||Locked||Pick("BackingMode").SelectedIndex<0)return;
            var chosen=pair;var full=Pick("BackingMode").SelectedIndex==1;
            await LoadTrack(chosen.PathFor(full?"WithVocals.mp4":"Karaoke.mp4"),chosen,false,sessionKey);
            if(!Locked&&Have&&dirty)Apply();
        };
        ready=true;
    }
    void SetPair(Singlight.Project song,string path){
        pair=song!=null&&song.Dual&&File.Exists(song.PathFor("WithVocals.mp4"))&&File.Exists(song.PathFor("Karaoke.mp4"))?song:null;
        versionChange=true;Pick("BackingMode").Visibility=pair==null?Visibility.Collapsed:Visibility.Visible;
        Pick("BackingMode").SelectedIndex=pair==null?-1:SongKey.SameFile(path,pair.PathFor("WithVocals.mp4"))?1:0;
        versionChange=false;
    }
 }
}
