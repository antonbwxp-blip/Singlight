using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Project=Singlight.Project;

namespace VoiceRoom {
 internal partial class Studio {
    Device trackPreview;
    PartPipe trackPipe;
    double trackTime;
    bool drawingTrack,scrubbingTrack,resumePreview;
    int alternate,finalIndex=-1;
    // Called with selection events suppressed when the available tracks change.
    void SetFinalChoices(int index){
        var output=Pick("FinalMode");var monitor=Pick("BackingMode");
        output.ItemsSource=monitor.ItemsSource;
        output.SelectedIndex=finalIndex=index;output.Visibility=monitor.Visibility;
    }
    float[] ReadVersion(int index,int key,int length){
        var path=versionsForSong[index];bool movie=VideoStage.Candidate(path);
        if(versionAudio[index]!=0)return ReferenceAudio(pair,versionAudio[index],key,length,movie);
        int renderedKey=movie?SongKey.Clamp(pair.Transpose):0;
        var samples=Audio.Decode(path,true,movie,0,0,key-renderedKey,movie);
        if(samples.Length!=length)Array.Resize(ref samples,length);
        return samples;
    }
    async Task ChangeFinalMode(){
        int index=Pick("FinalMode").SelectedIndex;
        if(versionChange||Locked||index<0||index==finalIndex||!HasTrack)return;
        if(fileOriginal!=null){await SwitchFileMix(fileMode,sessionKey,index);return;}
        var live=recordParts;
        if(live==null&&(pair==null||index>=versionsForSong.Count))return;
        bool running=stage!=null?stage.Previewing:trackPreview!=null;
        double at=stage!=null?stage.PreviewTime:trackPreview!=null?trackPreview.Seconds:trackTime;
        int monitor=Pick("BackingMode").SelectedIndex;
        Working("Preparing final mix");
        try{
            var request=live==null?null:live.WithMode(live.Mode);
            if(request!=null)request.FinalMode=index;
            var data=await Task.Run(()=>request!=null?request.FinalAudio(sessionKey,back):
                index==monitor?back:ReadVersion(index,sessionKey,back.Length));
            finalAudio=data;finalIndex=index;recordParts=request;
            ClearSmart();
            if(Have){dirty=true;saved[2]=false;}
            Say(request!=null&&!PartRequest.RememberModes(request.Mode,index)?"Final mix updated for this session only.":"Final mix backing updated. Your headphone track stays the same.");
        }finally{
            versionChange=true;
            try{Pick("FinalMode").SelectedIndex=finalIndex;}finally{versionChange=false;}
            busy=false;Refresh();
        }
        if(Have&&result!=null&&dirty)await UpdateBackingMix();
        if(!Locked&&OnRecord&&running){
            if(stage!=null)stage.PlayFrom(at);else SeekTrack(at,true);
        }
    }
    double TrackSeconds{get{return back==null?0:back.Length/(2.0*Audio.Rate);}}
    static string StampTrack(double value){return String.Format("{0}:{1:00}",(int)(value/60),(int)value%60);}
    bool TakeTimeline{get{return !Recording&&Have&&(play!=null||pausedTake)&&Samples(selected)!=null;}}
    double TakePosition(double songTime){
        // The mix may start after the intro, and dry takes have a mic offset.
        return Math.Max(0,Math.Min(seconds,songTime-VideoPosition(0)));
    }
    void SeekViewer(double songTime,bool resume){
        if(!OnRecord||Locked||ToolsOpen||!HasTrack||stage!=null)return;
        if(PunchArmed&&Marked){markStart=markEnd=-1;UpdateEditor();}
        if(!TakeTimeline){SeekTrack(songTime,resume);return;}
        Seek(TakePosition(songTime),resume);
        pausedTake=!resume;
        trackTime=Math.Max(0,Math.Min(TrackSeconds,VideoPosition(position)));
        DrawTrack(trackTime);
    }
    // Settings owns both switches. A new tab follows the stored state
    // without seeking or starting audio when its bindings initialize.
    void LinkSkips(FrameworkElement root,string first,string breaks){
        Action<string,string> link=(name,option)=>{
            var button=(ToggleButton)root.FindName(name);
            button.SetBinding(ToggleButton.IsCheckedProperty,new System.Windows.Data.Binding("IsChecked"){
                Source=Get<CheckBox>(option),Mode=System.Windows.Data.BindingMode.TwoWay});
        };
        link(first,"SkipLongIntros");link(breaks,"SkipLongInstrumentals");
    }
    void LinkRepeat(FrameworkElement live){
        ((ToggleButton)live.FindName("LiveLoop")).SetBinding(ToggleButton.IsCheckedProperty,
            new System.Windows.Data.Binding("IsChecked"){
                Source=Get<ToggleButton>("TrackLoop"),Mode=System.Windows.Data.BindingMode.TwoWay});
    }
    void InitTrackPreview(){
        // Old builds saved one flag per tab. Start with the last player used.
        var repeat=Get<ToggleButton>("TrackLoop");
        var prefs=Preferences.Data;
        repeat.IsChecked=prefs.RepeatLive=prefs.RepeatRecord=prefs.LastStudioPage==2?prefs.RepeatLive:prefs.RepeatRecord;
        RoutedEventHandler changed=delegate{
            Preferences.Data.RepeatRecord=Preferences.Data.RepeatLive=repeat.IsChecked==true;
            if(!Preferences.Save())Say("Repeat changed for this session only.");
        };
        repeat.Checked+=changed;repeat.Unchecked+=changed;
        Btn("TrackPreview").Click+=delegate{ToggleTrackPreview();};
        Btn("TrackStart").Click+=delegate{SeekTrack(0,trackPreview!=null||LivePreviewPlaying);};
        var first=Get<ToggleButton>("TrackFirst");
        first.Click+=delegate{
            if(first.IsChecked==true&&recordParts!=null)SeekTrack(recordParts.Score.FirstLineCue,true);
        };
        var transport=Get<Grid>("RecordTransport");
        transport.SizeChanged+=delegate{
            // Keep the seek bar usable when Session and Vocal studio are open.
            double width=transport.ActualWidth;
            var volumes=Get<StackPanel>("RecordVolumes");
            bool separate=width<(recordFull?1210:940);
            Grid.SetRow(volumes,separate?2:1);
            Grid.SetColumn(volumes,separate?0:2);
            Grid.SetColumnSpan(volumes,separate?3:1);
            double available=width-(recordFull?250:0)-(separate?0:545);
            Slide("Monitor").Width=Slide("PreviewVolume").Width=Math.Max(54,Math.Min(154,Math.Floor((available-174)/2)));
            bool stacked=width<560;
            var bar=Get<DockPanel>("AudioPreviewBar");
            Grid.SetRow(bar,stacked?0:1);
            Grid.SetColumn(bar,stacked?0:1);
            Grid.SetColumnSpan(bar,stacked?3:1);
            Btn("TrackPreview").Width=width<540?74:90;
            Get<StackPanel>("TrackControls").LayoutTransform=width>0&&width<350?new ScaleTransform(width/350,width/350):Transform.Identity;
        };
        var slider=Slide("TrackSeek");
        slider.Unloaded+=delegate{StopRail();};
        slider.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,new MouseButtonEventHandler((o,e)=>{
            if(Locked||!HasTrack)return;
            StopRail();
            StopSelectionLoop();
            resumePreview=trackPreview!=null||play!=null||LivePreviewPlaying;
            if(LivePreviewPlaying)livePane.PauseAudio();
            if(TakeTimeline){
                if(play!=null)position=play.Seconds;
                StopPlaying();pausedTake=true;
            }else StopTrackPreview(false);
            scrubbingTrack=true;
        }),true);
        slider.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent,new MouseButtonEventHandler((o,e)=>EndTrackSeek()),true);
        slider.LostMouseCapture+=delegate{if(scrubbingTrack)Win.Dispatcher.BeginInvoke(new Action(EndTrackSeek));};
        slider.ValueChanged+=delegate{
            if(drawingTrack||!HasTrack||Locked)return;
            if(scrubbingTrack){
                if(TakeTimeline){
                    position=TakePosition(slider.Value);RevealSeek();
                    ShowPosition();
                    trackTime=Math.Max(0,Math.Min(TrackSeconds,VideoPosition(position)));
                }else trackTime=slider.Value;
                Label("TrackNow").Text=StampTrack(trackTime);
                if(recordDisplay!=null)recordDisplay.Paint(trackTime);
            }else SeekViewer(slider.Value,trackPreview!=null||play!=null||LivePreviewPlaying);
        };
        Win.PreviewKeyDown+=(s,e)=>{
            if(!OnRecord||e.Handled||Locked||e.Key!=Key.Space||
               e.OriginalSource is TextBoxBase||e.OriginalSource is ComboBox||e.OriginalSource is CheckBox&&play==null&&trackPreview==null&&toolPlayer==null||
               Keyboard.Modifiers!=ModifierKeys.None)return;
            if(ToolsOpen){
                if(toolPlayer==null)return;
                e.Handled=true;if(!e.IsRepeat)StopToolPlayer();
                return;
            }
            if(stage!=null||!HasTrack&&!Have)return;
            e.Handled=true;
            if(!e.IsRepeat&&!scrubbingTrack&&!dragWave&&!panWave&&!ToggleEditedTake())ToggleTrackPreview();
        };
    }
    // Space and stage clicks must stay on the transport being edited.
    bool ToggleEditedTake(){
        if(LivePreviewPlaying){ToggleTrackPreview();return true;}
        if(trackPreview!=null||!Have||Samples(selected)==null)return false;
        if(play==null&&!pausedTake&&HasTrack)return false;
        Listen();return true;
    }
    void EndTrackSeek(){
        if(!scrubbingTrack)return;
        scrubbingTrack=false;SeekViewer(Slide("TrackSeek").Value,resumePreview);resumePreview=false;
    }
    void RefreshTrackPreview(bool idle){
        bool visible=HasTrack&&stage==null;
        // The embedded video player has its own linked pair of sliders.
        Get<Grid>("RecordTransport").Visibility=stage==null||!stage.Visible?Visibility.Visible:Visibility.Collapsed;
        var bar=Get<DockPanel>("AudioPreviewBar");
        var controls=Get<StackPanel>("TrackControls");
        controls.Visibility=bar.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        controls.IsEnabled=bar.IsEnabled=idle;
        Get<ToggleButton>("TrackFirst").Visibility=Get<ToggleButton>("TrackBreaks").Visibility=recordParts!=null&&recordParts.Score.Words.Length>0?Visibility.Visible:Visibility.Collapsed;
        if(!visible)return;
        Btn("TrackPreview").Content=trackPreview==null&&!LivePreviewPlaying?"Preview":"Pause";
        drawingTrack=true;
        try{
            Slide("TrackSeek").Maximum=TrackSeconds;
            Label("TrackEnd").Text=StampTrack(TrackSeconds);
        }finally{drawingTrack=false;}
        if(!scrubbingTrack&&play==null)DrawTrack(trackTime);
    }
    // The audio clock moves in blocks. Interpolate only the visible rail,
    // leaving the transport, lyric timing and user seeks on the source clock.
    Device railDevice;
    double railOrigin;
    TimeSpan? railFrame;
    void StopRail(){
        if(railDevice!=null)CompositionTarget.Rendering-=RenderRail;
        railDevice=null;railFrame=null;
    }
    void RenderRail(object sender,EventArgs args){
        var slider=Slide("TrackSeek");
        if(railDevice==null||scrubbingTrack||!slider.IsVisible||!OnRecord||stage!=null||
            (railDevice!=play&&railDevice!=trackPreview&&(!LivePreviewPlaying||railDevice!=livePane.PreviewDevice))||railDevice.Ended){
            StopRail();return;
        }
        var now=((RenderingEventArgs)args).RenderingTime;
        if(railFrame==now)return;
        double dt=railFrame.HasValue?(now-railFrame.Value).TotalSeconds:0;
        railFrame=now;
        double audio=Math.Max(0,Math.Min(slider.Maximum,railDevice.Seconds+railOrigin));
        if(recordDisplay!=null)recordDisplay.SyncCounter(audio);
        drawingTrack=true;
        try{
            slider.Value=dt<=0||dt>.1||Math.Abs(audio-slider.Value)>.1?audio:
                Math.Min(slider.Maximum,LyricStage.NextFrame(slider.Value,audio,dt,true));
        }finally{drawingTrack=false;}
    }
    void DrawTrack(double seconds,Device editor=null,double origin=0){
        if(!HasTrack||stage!=null)return;
        double v=Math.Max(0,Math.Min(TrackSeconds,seconds));
        WordCursor(v);
        drawingTrack=true;
        try{
            var slider=Slide("TrackSeek");
            var device=editor??trackPreview??play;
            double offset=editor!=null?origin:trackPreview!=null||Recording?0:VideoPosition(0);
            if(device==null||device.Ended||!slider.IsVisible||scrubbingTrack){
                StopRail();slider.Value=v;
            }else if(railDevice!=device||railOrigin!=offset||Math.Abs(slider.Value-v)>.1){
                if(railDevice==null)CompositionTarget.Rendering+=RenderRail;
                railDevice=device;railOrigin=offset;railFrame=null;slider.Value=v;
            }
            Label("TrackNow").Text=StampTrack(v);
            if(recordDisplay!=null){
                recordDisplay.SetMode(TakeTimeline&&selected==2?recordParts.FinalMode:recordParts.Mode);
                // The editor keeps ownership of the device across tabs. Share its
                // sample clock with the stage so it can interpolate every display frame.
                recordDisplay.Paint(v,editor??trackPreview??play,directClock:editor!=null||Recording||trackPreview!=null,
                    recording:Recording,clockOrigin:origin);
            }
        }finally{drawingTrack=false;}
    }
    bool SamePreviewSong{get{return livePane!=null&&recordParts!=null&&SongKey.SameFile(recordParts.File,livePane.CurrentFile);}}
    bool LivePreviewPlaying{get{return livePane!=null&&livePane.IsPlaying&&SamePreviewSong;}}
    bool followingLive;
    // Keep the original audio device running. Only the visible view follows its clock.
    void SyncTabPlayback(){
        if(Recording||livePane==null)return;
        if(OnLive){
            double? time=trackPreview!=null?(double?)trackTime:VideoClock();
            livePane.FollowPreview(time.HasValue&&SamePreviewSong?time:null);
        }
        bool follow=OnRecord&&!scrubbingTrack&&LivePreviewPlaying;
        if(follow){trackTime=livePane.AudioTime;DrawTrack(trackTime,livePane.PreviewDevice,livePane.PreviewOrigin);}
        if(followingLive!=follow){followingLive=follow;Btn("TrackPreview").Content=follow||trackPreview!=null?"Pause":"Preview";}
    }
    bool LoopTrack{get{return HasTrack&&stage==null&&!Locked&&!ToolsOpen&&Get<ToggleButton>("TrackLoop").IsChecked==true;}}
    void TickTrackPreview(){
        if(recordDisplay!=null&&trackPreview==null&&play==null&&!LivePreviewPlaying)recordDisplay.DeckOff();
        if(trackPreview!=null){
            if(trackPreview.Ended){
                string error=trackPreview.Error;StopTrackPreview(true);Refresh();
                if(!String.IsNullOrEmpty(error))Say(error);
                else if(LoopTrack)SeekTrack(0,true,true);
            }else {trackTime=trackPreview.Seconds;if(OnRecord)DrawTrack(trackTime);}
        }else if(play!=null&&HasTrack&&stage==null&&!scrubbingTrack){
            double seconds=VideoClock()??0;
            trackTime=Math.Max(0,Math.Min(TrackSeconds,seconds));
            if(OnRecord)DrawTrack(seconds);
        }
    }
    void StopTrackPreview(bool reset){
        if(trackPreview!=null){
            trackTime=trackPreview.Seconds;
            trackPreview.Dispose();trackPreview=null;trackPipe=null;
            Btn("TrackPreview").Content="Preview";
        }
        if(reset){trackTime=0;scrubbingTrack=resumePreview=false;}
    }
    void ToggleTrackPreview(){
        if(LivePreviewPlaying){trackTime=livePane.AudioTime;livePane.PauseAudio();Refresh();return;}
        if(trackPreview!=null){StopTrackPreview(false);Refresh();return;}
        SeekTrack(trackTime,true,false,true);
    }
    void SeekTrack(double at,bool run,bool repeat=false,bool starting=false){
        if((!OnRecord&&!repeat)||Locked||!HasTrack||stage!=null||ToolsOpen)return;
        if(play!=null)position=play.Seconds;
        StopPlaying();
        trackTime=Math.Min(TrackSeconds,Math.Max(0,at));
        if(run&&trackTime>=TrackSeconds-.02)trackTime=0;
        try{
            if(run){
                BeforeRecordPlayback();FinishTone.Stop();
                PartPipe pipe=null;
                if(recordParts!=null){
                    var score=recordParts.Score;
                    if((starting||repeat)&&trackTime==0&&Preferences.Data.SkipLongIntros)trackTime=score.FirstLineCue;
                    var gaps=InstrumentalSkips.ForPreview(score,recordParts.Song,TrackSeconds,trackTime);
                    pipe=new PartPipe(back,gaps);
                }
                trackPreview=Device.Playback(back,2,trackTime,PreviewGain,pipe:pipe,visualize:recordDisplay!=null);
                trackPipe=pipe;trackPreview.Start();
            }
        }catch(Exception e){StopTrackPreview(false);Say("Could not preview this track. "+e.Message);}
        Refresh();
    }
    // For older dual-video projects a vocal-only MP4 may never have been made.
    // Reuse the original timeline and derive only the missing audio, in memory.
    internal static float[] ReferenceAudio(Project p,int mode,int key,int size,bool movie){
        int count=2*(int)Math.Round(p.Duration*Audio.Rate);
        string music=p.ForListening(p.KeepVocals?"Backing.singlight.mp3":"Instrumental.mp3");
        string full=p.PathFor(p.KeepVocals?"Instrumental.mp3":"Original.singlight.mp3");
        string voice=p.PathFor("ACappella.mp3");
        float[] samples;
        if(mode==3)samples=PartAudio.Read(music,count,0);
        else if(mode==2&&File.Exists(voice))samples=PartAudio.Read(voice,count,0);
        else{
            if(File.Exists(full))samples=PartAudio.Read(full,count,0);
            else if(mode==1){
                samples=PartAudio.Read(voice,count,0);
                var bed=PartAudio.Read(music,count,0);
                for(int i=0;i<count;i++)samples[i]+=bed[i];
            }else throw new IOException("Restore the original or isolated vocal MP3 to hear this part.");
            if(mode==2){
                var bed=PartAudio.Read(music,count,0);
                for(int i=0;i<count;i++)samples[i]-=bed[i];
            }
        }
        if(key!=0)samples=PartRequest.Shift(samples,key);
        return SongKey.Fit(samples,size,movie);
    }
    // A single imported song has no project or stems. Split it only on demand,
    // and keep the source at its original pitch to avoid cumulative pitch shifts.
    float[] fileOriginal,fileMusic,fileVocal;
    int fileMode,fileKey;
    void PrepareFileModes(float[] original,int key){
        fileOriginal=original;fileKey=key;fileMode=0;
        fileMusic=fileVocal=null;
        if(original==null)return;
        versionChange=true;
        try{
            var list=Pick("BackingMode");
            list.ItemsSource=PartRequest.Modes.Skip(1).ToArray();
            list.SelectedIndex=0;list.Visibility=Visibility.Visible;SetFinalChoices(0);
        }finally{versionChange=false;}
    }
    async Task SwitchFileMix(int mode,int key,int output=-1){
        if(output<0)output=finalIndex;
        if(fileOriginal==null||mode<0||mode>2||mode==fileMode&&key==sessionKey&&output==finalIndex)return;
        bool running=trackPreview!=null;
        double at=running?trackPreview.Seconds:trackTime;
        Working("Preparing track");
        try{
            if(fileMusic==null&&stripped!=null&&sessionKey==fileKey)fileMusic=stripped;
            if((mode!=0||output!=0)&&fileMusic==null)fileMusic=await RemoveSinger(fileOriginal);
            if((mode==1||output==1)&&fileVocal==null){
                fileVocal=await Task.Run(()=>{
                    var v=new float[fileOriginal.Length];
                    for(int i=0;i<v.Length;i++)v[i]=fileOriginal[i]-fileMusic[i];
                    return v;
                });
            }
            Func<int,float[]> original=i=>i==0?fileOriginal:i==1?fileVocal:fileMusic;
            if(key!=fileKey)Say("Changing the key to "+SongKey.Label(key)+". This can take a few seconds.");
            var data=mode==fileMode&&sessionKey==key?back:await Task.Run(()=>PartRequest.Shift(original(mode),key-fileKey));
            var final=mode==output?data:output==finalIndex&&sessionKey==key?MixMusic:
                await Task.Run(()=>PartRequest.Shift(original(output),key-fileKey));
            var bed=fileMusic==null?null:mode==2?data:output==2?final:sessionKey==key&&stripped!=null?stripped:
                await Task.Run(()=>PartRequest.Shift(fileMusic,key-fileKey));
            var shiftedTake=await PrepareTakeKey(key);
            finalAudio=final;finalIndex=output;
            if(key!=sessionKey)recordKeys.Reset(recordKeys.Detected,recordKeys.Manual,key);
            back=data;stripped=bed;fileMode=mode;sessionKey=key;
            UseTakeKey(shiftedTake);
            ClearSmart();UpdateKeyHint();
            if(Have){dirty=true;saved[2]=false;if(result!=null)result.Mix=null;}
            Say(PartRequest.Modes[mode+1]+" ready. Preview the song or press Record to sing.");
        }catch(OperationCanceledException){Say("Separation canceled. Kept the previous mix.");}
        catch(Exception ex){Say("Kept the previous mix. "+ex.Message);}
        finally{
            versionChange=true;try{Pick("BackingMode").SelectedIndex=fileMode;Pick("FinalMode").SelectedIndex=finalIndex;}finally{versionChange=false;}
            busy=false;Refresh();
        }
        if(Have&&result!=null&&dirty)await UpdateBackingMix();
        if(OnRecord&&!Locked)SeekTrack(at,running);
    }
    async Task ChangeBackingMode(){
        int mode=Pick("BackingMode").SelectedIndex;
        if(versionChange||Locked||mode<0||!HasTrack)return;
        if(fileOriginal!=null){await SwitchFileMix(mode,sessionKey);return;}
        var live=recordParts;var project=pair;
        if(live==null&&(project==null||mode>=versionsForSong.Count))return;
        bool running=stage!=null?stage.Previewing:trackPreview!=null;
        double at=stage!=null?stage.PreviewTime:trackPreview!=null?trackPreview.Seconds:trackTime;
        if(live!=null){
            if(mode==live.Mode)return;
            var next=live.WithMode(mode);
            // Keep the device playing through source changes. PartPipe
            // crossfades the new buffer without resetting the skip clock.
            bool waiting=false;
            try{
                var data=mode==finalIndex&&mode!=1?MixMusic:next.Reuse(mode==1?0:sessionKey);
                if(data==null){
                    waiting=busy=true;Refresh();
                    data=await Task.Run(()=>next.Preview(sessionKey));
                }
                if(recordParts!=live)return;
                recordParts=next;back=data;
                if(trackPipe!=null)trackPipe.Stereo=data;
                bool savedModes=PartRequest.RememberModes(mode,next.FinalMode);
                Say(!savedModes?"Headphones updated for this session only.":
                    mode==1&&sessionKey!=0?"Original mix previews in its original key. Recording uses your singing key.":
                    "Song preview and headphones updated. Your final mix is unchanged.");
            }finally{
                if(waiting)busy=false;
                SetLiveMode(recordParts);Refresh();
            }
            if(LivePreviewPlaying&&livePane.PlayingTrack)SeekTrack(livePane.AudioTime,true);
            else if(OnRecord)DrawTrack(trackPreview==null?trackTime:trackPreview.Seconds);
            return;
        }else{
            string file=versionsForSong[mode];
            int fallback=versionAudio[mode];
            await LoadTrack(file,project,false,sessionKey,false,null,fallback);
            if(pair==project)SetPair(project,backingPath,finalIndex);
        }
        if(!Locked&&Have&&result!=null&&dirty)await UpdateBackingMix();
        if(Locked||!OnRecord||!HasTrack)return;
        if(stage!=null){
            if(running)stage.PlayFrom(at);else stage.ShowFrame(at);
        }else SeekTrack(at,running);
    }
    async Task UpdateBackingMix(){
        try{await Render();}
        catch(Exception ex){Recover(ex);}
        finally{busy=false;Refresh();}
    }
 }
}
