using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VoiceRoom {
 internal sealed partial class LiveLyricsPane {
    const int DefaultPercent=55,DefaultFont=17;
    int wordSize;
    bool inTake,tracking;
    Action recordAction;
    internal float TakeVolume{get{return Gain;}}
    void InitEditor(Action record){
        recordAction=record;
        ActionOn("RecordHere",record);
        ActionOn("PreviewTake",PreviewTake);
        var grip=UI<GridSplitter>("EditorGrip");
        grip.DragCompleted+=(sender,e)=>{
            if(e.Canceled){ApplyWidth();return;}
            RememberWidth();
        };
        grip.KeyUp+=(sender,e)=>{
            if(e.Key==Key.Left||e.Key==Key.Right)RememberWidth();
        };
        grip.MouseDoubleClick+=(sender,e)=>{
            Preferences.Data.LiveEditorPercent=DefaultPercent;
            ApplyWidth();StoreLayout();e.Handled=true;
        };
        ApplyWidth();
        ActionOn("WordsUp",()=>WordSize(wordSize+1,true));
        ActionOn("WordsDown",()=>WordSize(wordSize-1,true));
        ActionOn("WordsSize",()=>WordSize(DefaultFont,true));
        UI<ScrollViewer>("Scroll").PreviewMouseWheel+=(sender,e)=>{
            if(Keyboard.Modifiers!=ModifierKeys.Control||e.Delta==0)return;
            WordSize(wordSize+Math.Sign(e.Delta),true);e.Handled=true;
        };
        WordSize(Preferences.Data.LiveWordSize,false);
    }
    void StoreLayout(){
        if(!Preferences.Save())Status("This layout is available until you close Singlight. Windows could not save your settings.");
    }
    void ApplyWidth(){
        var columns=UI<Grid>("Body").ColumnDefinitions;
        int percent=Preferences.Data.LiveEditorPercent;
        if(percent<5||percent>95)percent=DefaultPercent;
        // A saved width may come from a much wider monitor. Bound it before
        // the lyric stage measures its text, so neither pane can push past the edge.
        double layout=UI<Grid>("Layout").Width;
        if(Double.IsNaN(layout))return;
        double available=layout-UI<GridSplitter>("EditorGrip").Width;
        double limit=Math.Max(496,available-columns[0].MinWidth-1);
        columns[2].MinWidth=full?0:496;
        columns[2].MaxWidth=limit;
        columns[2].Width=new GridLength(full?0:Math.Round(Math.Max(496,Math.Min(limit,available*percent/100))));
        columns[0].Width=new GridLength(1,GridUnitType.Star);
    }
    void RememberWidth(){
        if(full)return;
        var grid=UI<Grid>("Body");grid.UpdateLayout();
        var c=grid.ColumnDefinitions;
        double sum=c[0].ActualWidth+c[2].ActualWidth;
        if(sum<=0)return;
        Preferences.Data.LiveEditorPercent=(int)Math.Round(c[2].ActualWidth*100/sum);
        StoreLayout();
    }
    void WordSize(int requested,bool save){
        int size=Math.Max(12,Math.Min(40,requested));
        if(size==wordSize)return;
        var scroll=UI<ScrollViewer>("Scroll");
        // Keep the top visible word at its screen position while lines rewrap.
        Border top=null;double y=0;
        if(shown&&!full&&scroll.IsVisible&&scroll.IsArrangeValid){
            foreach(var chip in chips){
                if(!chip.IsArrangeValid)continue;
                y=chip.TranslatePoint(new Point(),scroll).Y;
                if(y+chip.ActualHeight>0){top=chip;break;}
            }
        }
        wordSize=size;
        B("WordsSize").Content=size.ToString();
        B("WordsDown").IsEnabled=size>12;B("WordsUp").IsEnabled=size<40;
        foreach(var chip in chips)((TextBlock)chip.Child).FontSize=size;
        if(top!=null){
            scroll.UpdateLayout();
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset+top.TranslatePoint(new Point(),scroll).Y-y);
        }
        Preferences.Data.LiveWordSize=size;
        if(save)StoreLayout();
    }
    internal void TakeState(bool reserved,bool listening,string message){
        if(reserved&&!inTake){
            EndDrag();StopRecognition();Pause();scrub=scrubPlay=false;
            if(lookup!=null){lookup.Cancel();lookup=null;}
        }
        reviewing=false;B("PreviewTake").Content="Play mastered mix";inTake=reserved;tracking=listening;
        if(listening)CrashReports.Mark(Activity.RecordingLyrics);
        else if(!reserved)CrashReports.Mark(Activity.LiveLyrics);
        B("RecordHere").Content=listening?"■   Stop":reserved?"Please wait":"●   Record";
        B("RecordHere").ToolTip=listening?"Stop and review the take (Ctrl + R)":"Record your voice while listening to Record with (Ctrl + R)";
        UI<ProgressBar>("LiveInput").Visibility=listening?Visibility.Visible:Visibility.Collapsed;
        State();Status(message);
        if(listening||!reserved){
            now=0;
            try{RestoreStage();Paint();}
            catch(Exception ex){TakeDisplayFault(ex);}
        }
    }
    internal void FollowTake(double time,float peak,Device playback=null){
        if(!tracking||redrawFailed)return;
        try{
            UI<ProgressBar>("LiveInput").Value=Math.Min(1,Math.Sqrt(Math.Max(0,peak)));
            now=Math.Max(0,Math.Min(project.Duration,time));
            Paint(playback);
        }catch(Exception ex){TakeDisplayFault(ex);}
    }
    void TakeDisplayFault(Exception ex){
        if(ex is OutOfMemoryException||ex is AccessViolationException)throw ex;
        redrawFailed=true;CrashReports.Log("Lyric display during recording",ex);
        if(tracking)Status("Recording continues. The lyric display is paused. Press Stop when ready.");
    }
 }

 internal partial class Studio {
    bool takingInEditor;
    async void RecordFromEditor(){
        if(!OnLive||livePane==null||busy||calibration!=null||ToolsOpen)return;
        if(takingInEditor){
            if(Recording)Toggle();
            return;
        }
        if(Recording)return;
        try{
            var request=livePane.Request(null,true);
            if(request==null)return;
            bool same=songProject!=null&&SongKey.SameFile(request.File,songProject.PathFor("Song.singlight"));
            takingInEditor=true;
            livePane.TakeState(true,false,"Preparing playback and the final backing. The microphone is still off.");
            // Retain the previous take until the microphone has actually started.
            await LoadTrack(request.Song.PathFor("Instrumental.mp3"),request.Song,false,same?sessionKey:0,false,request);
            if(!OnLive||Locked||recordParts!=request||!HasTrack||!Win.IsLoaded)return;
            await RunRecorder(true);
            if(Recording)livePane.TakeState(true,true,"Recording   ·   Press Stop or Ctrl + R to review your take.");
        }catch(Exception ex){Alert(ex);}
        finally{
            if(takingInEditor&&!Recording)FinishEditorTake(false);
        }
    }
    void FinishEditorTake(bool review){
        takingInEditor=false;
        livePane.TakeState(false,false,review?(activeTake!=null&&activeTake.SaveFailed?TakeNotice:result!=null&&result.Mix!=null?
            composite!=null?"Your mix includes the best phrases. In Record, uncheck Best take to hear this take alone.":"Choose Play mastered mix to hear your take. "+TakeNotice:"Open Record to review the original take."):
            "Recording did not start or was too short. Check the input device in Settings.");
        Refresh();
    }
 }
}
