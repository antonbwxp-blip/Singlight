using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace VoiceRoom {
 internal sealed partial class LyricStage {
    // Only the lyrics surface receives these gestures. The buttons over it
    // and the separate word editor retain their normal mouse handling.
    internal void BindPlayback(Func<Slider> currentVolume,Action toggle){
        Cursor=Cursors.Hand;
        MouseLeftButtonDown+=(sender,e)=>{
            if(Keyboard.Modifiers!=ModifierKeys.None)return;
            e.Handled=true;toggle();
        };
        int remainder=0;
        PreviewMouseWheel+=(sender,e)=>{
            var volume=currentVolume();
            if(Keyboard.Modifiers!=ModifierKeys.None||!volume.IsEnabled)return;
            e.Handled=true;
            // Accumulate high-resolution wheel deltas into 1% increments.
            remainder+=e.Delta*5;
            int change=remainder/Mouse.MouseWheelDeltaForOneLine;
            remainder%=Mouse.MouseWheelDeltaForOneLine;
            if(change!=0)volume.SetCurrentValue(Slider.ValueProperty,Math.Max(volume.Minimum,Math.Min(volume.Maximum,Math.Round(volume.Value)+change)));
        };
    }
 }
 internal sealed class PartRequest {
    internal PartAudio Audio;internal PartPlan Plan;
    internal Singlight.Project Song;internal Arrangement Score;internal string File;
    internal int Revision=-1,Mode,FinalMode;
    // A request holds a snapshot of the arrangement. WithMode clones it.
    LyricGate gate;
    int gateMode=-1;
    internal LyricGate MicGate{
        get{
            if(gateMode!=FinalMode){gate=LyricGate.Create(Score,FinalMode);gateMode=FinalMode;}
            return gate;
        }
    }
    internal static readonly string[] Modes={"My arrangement","With vocals","A cappella","Instrumental"};
    // Mode is the headphone feed. FinalMode is independent, including after a take.
    internal static readonly string[] LiveModes={Modes[0],"Original mix",Modes[2],Modes[3]};
    internal float[] FinalAudio(int key,float[] monitor){
        if(Mode==FinalMode)return monitor;
        var output=WithMode(FinalMode);
        var samples=output.Render(key);
        if(FinalMode==0)Plan=output.Plan;
        return samples;
    }
    internal PartRequest WithMode(int mode){
        if(mode<0||mode>=LiveModes.Length)throw new ArgumentOutOfRangeException("mode");
        var other=(PartRequest)MemberwiseClone();other.Mode=mode;return other;
    }
    internal static PartRequest FromFile(Singlight.Project song,string file){
        var book=PartBook.Read(song,file);var source=PartAudio.Load(song,book,0,CancellationToken.None);
        return new PartRequest{Audio=source,Score=book.Active,Song=song,File=file,Plan=new PartPlan(book.Active,0,source.Shared,source)};
    }
    internal float[] Render(int key){
        float[] mixed;
        if(Mode==0){
            if(Plan==null)Plan=new PartPlan(Score,0,Audio.Shared,Audio);
            mixed=Audio.Render(Plan);
        }else mixed=Audio.Reference(Mode);
        if(key==0)return mixed;
        return Shift(mixed,key);
    }
    internal static float[] Shift(float[] mixed,int key){
        if(key==0)return mixed;
        // Shift a completed stereo mix in one pass, keeping vocal attacks aligned.
        string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".wav");
        try{
            VoiceRoom.Audio.Save(temp,mixed,2);
            var data=VoiceRoom.Audio.Decode(temp,true,false,0,0,key);
            if(data.Length!=mixed.Length)Array.Resize(ref data,mixed.Length);
            return data;
        }finally{if(System.IO.File.Exists(temp))System.IO.File.Delete(temp);}
    }
 }
 internal partial class Studio {
    PartRequest recordParts;LyricStage recordDisplay;
    LiveLyricsPane livePane;
    bool OnLive{get{return pages.SelectedIndex==2;}}
    string pendingSong;
    bool sendingParts;
    WindowState beforeFull;
    WindowStyle savedStyle;
    ResizeMode savedResize;
    WindowChrome savedChrome;
    Rect savedBounds;
    bool coveringScreen,savedTopmost;
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    void ScreenActivation(object sender,EventArgs args){
        if(coveringScreen)Win.Topmost=Win.IsActive||savedTopmost;
    }
    void CoverScreen(bool full){
        if(coveringScreen==full)return;
        coveringScreen=full;
        if(full){
            // A maximized window uses the work area. Capture the monitor before
            // restoring the window and use its complete bounds in device pixels.
            var handle=new WindowInteropHelper(Win).Handle;
            var bounds=System.Windows.Forms.Screen.FromHandle(handle).Bounds;
            beforeFull=Win.WindowState;savedBounds=Win.RestoreBounds;
            savedChrome=WindowChrome.GetWindowChrome(Win);
            savedStyle=Win.WindowStyle;savedResize=Win.ResizeMode;savedTopmost=Win.Topmost;
            Win.WindowState=WindowState.Normal;
            WindowChrome.SetWindowChrome(Win,null);
            Win.WindowStyle=WindowStyle.None;Win.ResizeMode=ResizeMode.NoResize;
            Get<DockPanel>("WindowBody").Margin=new Thickness(0);
            Win.Activated+=ScreenActivation;Win.Deactivated+=ScreenActivation;
            ScreenActivation(null,EventArgs.Empty);
            const uint keepZOrderAndFocus=0x0004|0x0010;
            if(!SetWindowPos(handle,IntPtr.Zero,bounds.Left,bounds.Top,bounds.Width,bounds.Height,keepZOrderAndFocus))
                Win.WindowState=WindowState.Maximized;
        }else{
            Win.Activated-=ScreenActivation;Win.Deactivated-=ScreenActivation;
            Win.Topmost=savedTopmost;
            Win.WindowState=WindowState.Normal;
            Win.ResizeMode=savedResize;Win.WindowStyle=savedStyle;
            WindowChrome.SetWindowChrome(Win,savedChrome);
            Win.Left=savedBounds.Left;Win.Top=savedBounds.Top;
            Win.Width=savedBounds.Width;Win.Height=savedBounds.Height;
            Win.WindowState=beforeFull;
        }
    }
    void ExpandParts(bool full){
        Get<Border>("TopBar").Visibility=Get<DockPanel>("TitleBar").Visibility=full?Visibility.Collapsed:Visibility.Visible;
        CoverScreen(full);
        LayoutWorkspace();
    }
    internal void ShowPlayerOnStart(){
        Win.Loaded+=delegate{
            Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                if(!Locked&&pages.SelectedIndex==0&&maker.Song==null&&!maker.Busy&&(Preferences.Data.RecentVideos??new string[0]).Any(File.Exists))OpenParts(null);
            }));
        };
    }
    internal void OpenLivePreview(string file){
        OpenParts(file);
        if(livePane!=null&&SongKey.SameFile(livePane.CurrentFile,file))livePane.PreviewOriginal();
    }
    internal void OpenParts(string explicitFile){
        if(Locked||ToolsOpen||!Win.IsEnabled)return;
        pendingSong=explicitFile;
        if(OnLive)ActivateParts(false);
        else pages.SelectedIndex=2;
    }
    void ActivateParts(bool fromRecord){
        if(livePane==null){
            livePane=new LiveLyricsPane(Win,SendParts,ExpandParts,RecordFromEditor);
            livePane.EditCover=EditCover;
            ((Button)livePane.View.FindName("StageGraphics")).Click+=ToggleGraphics;
            LinkVolume((Slider)livePane.View.FindName("LiveMonitor"),Slide("Monitor"));
            LinkVolume((Slider)livePane.View.FindName("Volume"),Slide("PreviewVolume"));
            livePane.TakeForSong=()=>Have&&result!=null&&result.Mix!=null&&recordParts!=null&&
                SongKey.SameFile(recordParts.File,livePane.CurrentFile)?result:null;
            livePane.TakeCue=()=>takeStart/(double)Audio.Rate;
            livePane.PrepareReview=PrepareLiveReview;
            Get<ContentControl>("LivePane").Content=livePane.View;
        }
        var p=fromRecord?songProject:maker.Song;
        string file=pendingSong;pendingSong=null;
        if(file==null&&p!=null)file=p.PathFor("Song.singlight");
        var paths=new List<string>();
        if(file!=null)paths.Add(file);
        paths.AddRange(Preferences.Data.RecentVideos??new string[0]);
        if(livePane.CurrentFile==null)foreach(var entry in Existing(paths.ToArray(),true,Preferences.Data.Destination))paths.Add(entry.FileName);
        livePane.Enter(paths,file,maker.OnlineParts);
        if(fromRecord&&recordParts!=null)livePane.SyncModes(recordParts);
    }
    bool CanUseVideoRecording(){
        if(!Have||!HasTrack||Locked||ToolsOpen||stage!=null||recordParts==null||songProject==null)return false;
        return SongKey.SameFile(recordParts.File,songProject.PathFor("Song.singlight"))&&
            (dirty||result!=null&&result.Mix!=null);
    }
    async Task<Result> VideoRecording(){
        if(!CanUseVideoRecording())return null;
        if(dirty){
            try{await Render();}
            finally{busy=false;Refresh();}
        }
        return !dirty&&CanUseVideoRecording()?result:null;
    }
    bool remixingLive;
    async Task<bool> PrepareLiveReview(int mode,int revision){
        if(!OnLive||Locked||ToolsOpen||livePane.TakeForSong()==null)return false;
        if(recordParts.FinalMode==mode&&recordParts.Revision==revision){
            if(dirty)await UpdateBackingMix();
            return !dirty&&OnLive&&livePane.TakeForSong()!=null;
        }
        var request=livePane.Request(null,true);
        if(request==null)return false;
        // Use the same backing and mastering path as Record, keeping the
        // original microphone samples, trim, key and song start offset.
        remixingLive=true;
        try{
            await LoadTrack(backingPath,request.Song,false,sessionKey,false,request);
            if(recordParts!=request||!OnLive||!Have||Locked)return false;
            if(dirty)await UpdateBackingMix();
            return recordParts==request&&OnLive&&!dirty&&livePane.TakeForSong()!=null;
        }finally{remixingLive=false;Refresh();}
    }
    async void SendParts(PartRequest request){
        try{
            if(request==null||Locked||ToolsOpen)return;
            bool same=HasTrack&&songProject!=null&&SongKey.SameFile(request.File,songProject.PathFor("Song.singlight"));
            sendingParts=true;
            try{pages.SelectedIndex=1;}finally{sendingParts=false;}
            await LoadTrack(request.Song.PathFor("Instrumental.mp3"),request.Song,!same,same?sessionKey:0,false,request);
            if(recordParts==request&&Have&&dirty&&!Locked)await UpdateBackingMix();
        }catch(Exception ex){Alert(ex);}
    }
    async void BringPartsToRecord(){
        if(sendingParts||livePane==null||Locked)return;
        if(Have&&(recordParts==null||!SongKey.SameFile(recordParts.File,livePane.CurrentFile)))return;
        var pending=livePane.Ready;var prior=back;
        await pending;
        if(pending!=livePane.Ready||back!=prior||trackPreview!=null||stage!=null&&stage.Previewing)return;
        if(!OnRecord||Locked||sendingParts||Win==null||!Win.IsLoaded)return;
        var request=livePane.Request(recordParts,false);
        if(request!=null)SendParts(request);
    }
    void SetLiveMode(PartRequest request){
        versionChange=true;
        try{
            var mode=Pick("BackingMode");
            mode.ItemsSource=PartRequest.LiveModes;mode.SelectedIndex=request.Mode;mode.Visibility=Visibility.Visible;
            SetFinalChoices(request.FinalMode);
        }finally{versionChange=false;}
    }
    bool recordFull;
    void SetRecordFull(bool full){
        if(full==recordFull||full&&(!OnRecord||recordDisplay==null||ToolsOpen))return;
        recordFull=full;
        var normal=Get<Grid>("StudioArea");var wide=Get<Grid>("RecordFullView");
        var from=full?normal:wide;var to=full?wide:normal;
        // Move the same display and transport without changing the playback clock.
        foreach(var child in new UIElement[]{Get<ContentControl>("VideoDock"),Get<Grid>("RecordTransport")}){
            from.Children.Remove(child);to.Children.Add(child);
        }
        Get<Grid>("TakeView").Visibility=Get<Border>("TopBar").Visibility=Get<DockPanel>("TitleBar").Visibility=
            full?Visibility.Collapsed:Visibility.Visible;
        wide.Visibility=Get<StackPanel>("FullActions").Visibility=full?Visibility.Visible:Visibility.Collapsed;
        var toggle=Btn("RecordFull");
        toggle.Content=full?"\uE73F":"\uE740";
        toggle.ToolTip=full?"Exit full screen (Esc)":"Full screen (F11)";
        System.Windows.Automation.AutomationProperties.SetName(toggle,full?"Exit full screen":"Full screen lyrics");
        CoverScreen(full);
        LayoutWorkspace();toggle.Focus();
    }
    void RecordAppearance(){
        var request=recordParts;var viewer=recordDisplay;
        if(request==null||viewer==null||Locked)return;
        try{
            var style=LiveLyricsPane.EditStyle(Win,request.Score,viewer.PreviewAppearance);
            if(style==null||recordParts!=request||viewer!=recordDisplay)return;
            if(livePane!=null&&SongKey.SameFile(livePane.CurrentFile,request.File))
                livePane.StoreStyle(request,style);
            else LiveLyricsPane.SaveStyle(PartBook.Read(request.Song,request.File),request,style);
            LiveLyricsPane.CopyStyle(request.Score,style);
        }finally{if(recordDisplay==viewer)viewer.PreviewAppearance(request.Score);}
    }
    void InitRecordSize(){
        Btn("RecordFull").Click+=delegate{SetRecordFull(!recordFull);};
        Btn("FullRecord").Click+=delegate{Toggle();};
        Btn("FullPlay").Click+=delegate{Listen();};
        Win.PreviewKeyDown+=(sender,e)=>{
            if(e.Handled||!OnRecord||recordDisplay==null||ToolsOpen||Keyboard.Modifiers!=ModifierKeys.None)return;
            if(e.Key!=Key.F11&&!(recordFull&&e.Key==Key.Escape))return;
            e.Handled=true;
            if(!e.IsRepeat)SetRecordFull(!recordFull);
        };
        Btn("RecordArt").Click+=delegate{if(recordParts!=null)EditCover(recordParts.Song);};
        Btn("RecordSmaller").Click+=delegate{SetRecordSize(Preferences.Data.RecordLyricPercent-10,true);};
        Btn("RecordLarger").Click+=delegate{SetRecordSize(Preferences.Data.RecordLyricPercent+10,true);};
        SetRecordSize(Preferences.Data.RecordLyricPercent,false);
    }
    void SetRecordSize(int size,bool save){
        size=LyricStage.SizeButtons(Btn("RecordSmaller"),Btn("RecordLarger"),size);
        Preferences.Data.RecordLyricPercent=size;
        if(recordDisplay!=null)recordDisplay.SetScale(size);
        if(save&&!Preferences.Save())Say("Could not save the recording lyric size. It will last for this session.");
    }
    void UseParts(PartRequest r,int key){
        recordParts=r;recordDisplay=new LyricStage();
        recordDisplay.BindPlayback(()=>Slide(Recording?"Monitor":"PreviewVolume"),delegate{
            if(!OnRecord||Locked||ToolsOpen||scrubbingTrack||!HasTrack)return;
            if(!ToggleEditedTake())ToggleTrackPreview();
        });
        recordDisplay.Artwork(r.Song);
        recordDisplay.SetScale(Preferences.Data.RecordLyricPercent);recordDisplay.Reset(r.Score,r.Mode);recordDisplay.Paint(0);
        var dock=Get<ContentControl>("VideoDock");dock.Content=recordDisplay;dock.Visibility=Visibility.Visible;
        Get<Border>("AudioInsights").Visibility=Visibility.Collapsed;
        var card=Get<Border>("TimelineCard");card.Margin=new Thickness(0,6,0,0);
        backName=r.Song.Title+"   /   "+r.Score.Title;
        originalGuide=r.Song.Guide();
        // Projects made for video include a three-second countdown. Live
        // playback starts at sample zero, so align only padded pitch guides.
        if(originalGuide!=null&&Math.Abs(originalGuide.Length-r.Song.Duration*50-150)<2&&
           originalGuide.Take(150).All(n=>n==0))originalGuide=originalGuide.Skip(150).ToArray();
        guide=SongKey.Guide(originalGuide,key);UpdateKeyHint();
        stripped=null;
        SetLiveMode(r);
        Say("Preview the Record with track or press Record to start singing.");
    }
    void ClearParts(){
        if(recordFull)SetRecordFull(false);
        StopTrackPreview(true);PrepareFileModes(null,0);
        if(recordDisplay==null)return;
        var dock=Get<ContentControl>("VideoDock");dock.Content=null;dock.Visibility=Visibility.Collapsed;
        Get<Border>("AudioInsights").Visibility=Visibility.Visible;
        var card=Get<Border>("TimelineCard");card.Margin=new Thickness(0);
        recordDisplay=null;recordParts=null;
    }
 }
}
