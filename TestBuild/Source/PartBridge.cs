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
    bool ToggleLamp(Point point){
        bool television=tv.Visibility==Visibility.Visible;
        if(!television&&room.Visibility!=Visibility.Visible)return false;
        double w=body.ActualWidth,h=body.ActualHeight;
        var frame=television?Television.Frame(w,h):RoomStage.Frame(w,h);
        if(!RoomLights.HitsLamp(point,frame,television))return false;
        tv.LampOff=room.LampOff=Preferences.Data.RoomLampOff=!tv.LampOff;
        tv.InvalidateVisual();room.InvalidateVisual();
        return true;
    }
    // Only the lyrics surface receives these gestures. The buttons over it
    // and the separate word editor retain their normal mouse handling.
    internal void BindPlayback(Func<Slider> currentVolume,Action toggle){
        Cursor=Cursors.Hand;
        MouseLeftButtonDown+=(sender,e)=>{
            if(Keyboard.Modifiers!=ModifierKeys.None)return;
            e.Handled=true;
            if(ToggleLamp(e.GetPosition(body)))Preferences.Save();
            else toggle();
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
    internal static int ValidMode(int value){return value>=0&&value<LiveModes.Length?value:0;}
    internal static bool RememberModes(int monitor,int final){
        if(monitor!=ValidMode(monitor)||final!=ValidMode(final))return false;
        var prefs=Preferences.Data;
        if(prefs.LiveMonitorMode==monitor&&prefs.LiveFinalMode==final)return true;
        prefs.LiveMonitorMode=monitor;prefs.LiveFinalMode=final;
        return Preferences.Save();
    }
    internal float[] FinalAudio(int key,float[] monitor){
        if(Mode==FinalMode&&(Mode!=1||key==0))return monitor;
        var output=WithMode(FinalMode);
        var samples=output.Render(key);
        if(FinalMode==0)Plan=output.Plan;
        return samples;
    }
    internal PartRequest WithMode(int mode){
        if(mode<0||mode>=LiveModes.Length)throw new ArgumentOutOfRangeException("mode");
        var other=(PartRequest)MemberwiseClone();other.Mode=mode;return other;
    }
    // File-loaded scores have no editor revision. A reload or undo can also
    // give the same arrangement a new revision without changing the mix.
    internal bool MatchesScore(Arrangement other){
        if(!WordTiming.Same(Score,other)||Score.Lead!=other.Lead||Score.Glow!=other.Glow||
            Score.Size!=other.Size||Score.Height!=other.Height||Score.Color!=other.Color||Score.Font!=other.Font)return false;
        for(int i=0;i<Score.Words.Length;i++){
            var a=Score.Words[i];var b=other.Words[i];
            if(a.Row!=b.Row||a.Group!=b.Group||a.Voice!=b.Voice||a.Section!=b.Section||a.Cast!=b.Cast||
                a.TextEdited!=b.TextEdited||a.Manual!=b.Manual||a.Estimate!=b.Estimate||a.Sound!=b.Sound||
                a.BreakBefore!=b.BreakBefore||a.BreakEdited!=b.BreakEdited)return false;
        }
        return true;
    }
    internal static PartRequest FromFile(Singlight.Project song,string file){
        var book=PartBook.Read(song,file);var source=PartAudio.Load(song,book,0,CancellationToken.None);
        source.ApplyStops(book);
        return new PartRequest{Audio=source,Score=book.Active,Song=song,File=file,
            Mode=ValidMode(Preferences.Data.LiveMonitorMode),FinalMode=ValidMode(Preferences.Data.LiveFinalMode),Plan=new PartPlan(book.Active,0,source.Shared,source)};
    }
    // Original mix is a listening reference. A recording and its actual
    // accompaniment still need the same pitch as the singer's selected key.
    internal float[] Preview(int key){
        return Render(Mode==1?0:key);
    }
    internal sealed class Prepared {
        internal int Mode,Key;
        internal Arrangement Score;
        internal PartPlan Plan;
        internal float[] Samples;
    }
    internal float[] Reuse(int key){
        if(key==0)return Mode==1?Audio.Original:Mode==3?Audio.Music:null;
        lock(Audio.Mixes){
            foreach(var entry in Audio.Mixes){
                if(entry.Mode!=Mode||entry.Key!=key||Mode==0&&!MatchesScore(entry.Score))continue;
                if(Mode==0)Plan=entry.Plan;
                return entry.Samples;
            }
        }
        return null;
    }
    internal float[] Render(int key){
        var cached=Reuse(key);
        if(cached!=null)return cached;
        float[] mixed;
        if(Mode==0){
            if(Plan==null)Plan=new PartPlan(Score,0,Audio.Shared,Audio);
            mixed=Audio.Render(Plan);
        }else mixed=Audio.Reference(Mode);
        if(key==0)return mixed;
        var data=Shift(mixed,key);
        // One key per source, capped even for very long songs. Do not hold the
        // lock while rendering, decoding or writing a temporary WAV.
        const int budget=288*1024*1024/sizeof(float);
        if(data.Length<=budget){
            var entry=new Prepared{Mode=Mode,Key=key,Score=Mode==0?Score.Copy():null,
                Plan=Mode==0?Plan:null,Samples=data};
            lock(Audio.Mixes){
                Audio.Mixes.RemoveAll(e=>e.Mode==Mode);
                while(Audio.Mixes.Sum(e=>e.Samples.Length)>budget-data.Length)Audio.Mixes.RemoveAt(0);
                Audio.Mixes.Add(entry);
            }
        }
        return data;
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
    // Called only after close has been accepted, just before StoreSettings.
    void RememberWorkspace(){
        var prefs=Preferences.Data;
        prefs.LastStudioPage=pages.SelectedIndex;
        prefs.LastStudioProject=OnLive&&livePane!=null?livePane.CurrentFile:
            OnRecord&&songProject!=null&&!String.IsNullOrEmpty(songProject.Folder)?songProject.PathFor("Song.singlight"):null;
        prefs.RepeatRecord=prefs.RepeatLive=Get<System.Windows.Controls.Primitives.ToggleButton>("TrackLoop").IsChecked==true;
    }
    internal void ShowPlayerOnStart(bool forceLive=false){
        Win.Loaded+=delegate{
            Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                if(!Win.IsLoaded||Locked||pages.SelectedIndex!=0||maker.Song!=null||maker.Busy||pageDrag!=null)return;
                var prefs=Preferences.Data;
                int page=forceLive?2:prefs.LastStudioPage;
                if(page<0||page>=pages.Items.Count){
                    // Preserve the prior launch behavior until the first normal exit.
                    if(!(prefs.RecentVideos??new string[0]).Any(File.Exists))return;
                    page=2;
                }
                if(page==0)return;
                string file=prefs.LastStudioProject;
                if(!File.Exists(file)||!file.EndsWith(".singlight",StringComparison.OrdinalIgnoreCase))file=null;
                if(page==2)pendingSong=file;
                SelectSeatedPage(page);
                PositionPageSelector(false);
                if(OnRecord&&file!=null)OpenSession(file);
            }));
        };
    }
    async void ChangeHarmony(Singlight.Project song){
        string file=song.PathFor("Song.singlight");
        var prior=recordParts;
        bool refresh=prior!=null&&SongKey.SameFile(prior.File,file);
        if(refresh)PauseRecordAudio();
        if(livePane!=null)livePane.ReloadHarmony(file,song.SkipHarmonies);
        if(!refresh)return;
        try{
            Working("Switching instrumental");
            PartRequest next;
            try{
                next=await Task.Run(()=>PartRequest.FromFile(Singlight.Project.Open(file),file));
            }finally{busy=false;Refresh();}
            if(prior!=recordParts||Locked||!Win.IsLoaded)return;
            next.Mode=prior.Mode;next.FinalMode=prior.FinalMode;
            await LoadTrack(next.Song.PathFor("Instrumental.mp3"),next.Song,false,sessionKey,false,next);
        }catch(Exception ex){Alert(ex);}
    }
    internal void OpenParts(string explicitFile){
        if(Locked||ToolsOpen||!Win.IsEnabled)return;
        pendingSong=explicitFile;
        if(OnLive)ActivateParts(false);
        else pages.SelectedIndex=2;
    }
    void ActivateParts(bool fromRecord){
        if(livePane==null){
            livePane=new LiveLyricsPane(Win,ExpandParts,RecordFromEditor);
            LinkSkips(livePane.View,"First","LiveBreaks");
            LinkRepeat(livePane.View);
            livePane.ArtworkChanged=FollowArtist;
            LinkVolume((Slider)livePane.View.FindName("LiveMonitor"),Slide("Monitor"));
            LinkVolume((Slider)livePane.View.FindName("Volume"),Slide("PreviewVolume"));
            livePane.HasTakeForSong=()=>Have&&recordParts!=null&&SongKey.SameFile(recordParts.File,livePane.CurrentFile);
            livePane.TakeForSong=()=>livePane.HasTakeForSong()&&result!=null&&result.Mix!=null?result:null;
            livePane.TakeCue=()=>takeStart/(double)Audio.Rate;
            livePane.PrepareReview=PrepareLiveReview;
            livePane.KeyForPreview=KeyForPreview;
            livePane.RecordBuffer=RecordBuffer;
            livePane.FollowMode=mode=>{
                if(trackPreview!=null&&SamePreviewSong&&!Locked)Pick("BackingMode").SelectedIndex=mode;
            };
            livePane.BeforePlayback=delegate{PauseRecordAudio();if(maker.Playing)maker.Stop();};
            livePane.PauseRecord=PauseRecordAudio;
            Get<ContentControl>("LivePane").Content=livePane.View;
        }
        var p=fromRecord||trackPreview!=null||play!=null?songProject:maker.Song;
        string file=pendingSong;pendingSong=null;
        if(file==null&&livePane.IsPlaying)file=livePane.CurrentFile;
        if(file==null&&p!=null)file=p.PathFor("Song.singlight");
        var paths=new List<string>();
        if(file!=null)paths.Add(file);
        paths.AddRange(Preferences.Data.RecentVideos??new string[0]);
        // Start the chosen song immediately. Read the rest of the library
        // off the UI thread and append names without changing the selection.
        if(file==null&&livePane.CurrentFile==null)file=paths.FirstOrDefault(File.Exists);
        livePane.Enter(file==null?new string[0]:new[]{file},file,maker.OnlineParts);
        PopulateSongList(paths.ToArray());
    }
    int listGeneration;
    bool scannedSongList;
    async void PopulateSongList(string[] paths){
        int generation=++listGeneration;
        string root=Preferences.Data.Destination;
        bool scan=!scannedSongList;
        var known=livePane.KnownSongs();
        var missing=paths.Where(p=>!known.Contains(p)).ToArray();
        if(!scan&&missing.Length==0)return;
        try{
            var entries=await Task.Run(()=>Existing(missing,scan,root,false,true));
            if(generation!=listGeneration||!Win.IsLoaded)return;
            foreach(var item in entries)
                livePane.AppendSong(item.FileName,item.Caption+"   /   "+item.Artist);
            livePane.FinishSongList();
            scannedSongList=true;
        }catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex.Message);}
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
        if(!OnLive||Locked||ToolsOpen||!livePane.HasTakeForSong())return false;
        if(recordParts.FinalMode==mode&&(recordParts.Revision==revision||livePane.MatchesRecord(recordParts))){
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
            await LoadTrack(request.Song.PathFor("Instrumental.mp3"),request.Song,!same,same?(int?)sessionKey:null,false,request);
            if(recordParts==request&&Have&&result!=null&&dirty&&!Locked)await UpdateBackingMix();
        }catch(Exception ex){Alert(ex);}
    }
    int KeyForPreview(string file){
        if(songProject!=null&&HasTrack&&SongKey.SameFile(file,songProject.PathFor("Song.singlight")))return sessionKey;
        return Preferences.Data.SingingKey(file)??0;
    }
    float[] RecordBuffer(int mode,int key){
        if(key!=sessionKey||!SamePreviewSong||!HasTrack||recordParts.Song.SkipHarmonies!=livePane.SkipHarmony)return null;
        if(mode==0&&!livePane.MatchesRecord(recordParts))return null;
        if(mode==recordParts.Mode)return back;
        if(mode==1)return recordParts.Audio.Original;
        return mode==recordParts.FinalMode?MixMusic:recordParts.WithMode(mode).Reuse(key);
    }
    async void BringPartsToRecord(){
        if(sendingParts||livePane==null||Locked)return;
        if(Have&&(recordParts==null||!SongKey.SameFile(recordParts.File,livePane.CurrentFile)))return;
        var pending=livePane.Ready;var prior=back;
        await pending;
        if(pending!=livePane.Ready||back!=prior||play!=null||trackPreview!=null||stage!=null&&stage.Previewing)return;
        if(!OnRecord||Locked||sendingParts||Win==null||!Win.IsLoaded)return;
        var request=livePane.Request(recordParts,false);
        // A monitor change isn't an arrangement edit. Keep the loaded take,
        // final mix and preview clock when returning from the editor.
        if(request!=null&&recordParts!=null&&request.FinalMode==recordParts.FinalMode&&
            livePane.MatchesRecord(recordParts)&&recordParts.MatchesScore(request.Score)){
            var ready=livePane.PreparedMonitor(request,sessionKey);
            if(ready!=null&&ready.Status==TaskStatus.RanToCompletion&&ready.Result.Length==back.Length){
                recordParts=recordParts.WithMode(request.Mode);back=ready.Result;
                SetLiveMode(recordParts);DrawTrack(livePane.IsPlaying?livePane.AudioTime:trackTime);
            }else Pick("BackingMode").SelectedIndex=request.Mode;
            return;
        }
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
        Get<System.Windows.Controls.Primitives.Popup>("GraphicsPopup").IsOpen=false;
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
        ((System.Windows.Shapes.Path)toggle.Content).Data=(System.Windows.Media.Geometry)Win.FindResource(full?"RestoreCorners":"ExpandCorners");
        toggle.ToolTip=full?"Exit full screen (Esc)":"Full screen (F11)";
        System.Windows.Automation.AutomationProperties.SetName(toggle,full?"Exit full screen":"Full screen lyrics");
        CoverScreen(full);
        LayoutWorkspace();toggle.Focus();
    }
    void InitRecordSize(){
        Btn("RecordFull").Click+=delegate{SetRecordFull(!recordFull);};
        Btn("FullRecord").Click+=delegate{Toggle();};
        Btn("FullPlay").Click+=delegate{Listen();};
        Win.PreviewKeyDown+=(sender,e)=>{
            if(e.Handled||!OnRecord||recordDisplay==null||ToolsOpen||Keyboard.Modifiers!=ModifierKeys.None)return;
            if(e.Key!=Key.F11&&!(recordFull&&e.Key==Key.Escape))return;
            // Leave the first Escape to the graphics card, even after moving focus.
            if(e.Key==Key.Escape&&Get<System.Windows.Controls.Primitives.Popup>("GraphicsPopup").IsOpen)return;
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
        recordParts=r;recordDisplay=new LyricStage{RecordViewer=true,VocalGuide=r.Audio==null?null:r.Audio.Shape};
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
        originalGuide=SongKey.LiveGuide(r.Song);
        guide=SongKey.Guide(originalGuide,key);UpdateKeyHint();
        stripped=null;
        SetLiveMode(r);
        Say(r.Mode==1&&key!=0?"Original mix previews in its original key. Recording uses your singing key.":
            "Preview the Record with track or press Record to start singing.");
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
