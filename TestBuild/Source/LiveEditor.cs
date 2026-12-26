using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VoiceRoom {
 internal sealed partial class LiveLyricsPane {
    const int DefaultFont=17;
    static readonly SheetTypeface[] sheetFonts=SheetTypeface.All;
    SheetTypeface sheetFont;
    System.Windows.Media.FontFamily SheetFace{get{return sheetFont.Name=="Match Record"?LyricStage.Face(A.Font):sheetFont.Face;}}
    int wordSize;
    bool inTake,tracking;
    Action recordAction;
    void InitEditor(Action record){
        recordAction=record;
        var fonts=Pick("SheetFont");
        fonts.ItemsSource=sheetFonts;
        fonts.SelectedItem=sheetFont=sheetFonts.FirstOrDefault(f=>f.Name==Preferences.Data.LiveSheetFont)??sheetFonts[0];
        fonts.SelectionChanged+=delegate{
            var choice=fonts.SelectedItem as SheetTypeface;
            if(choice==null||choice==sheetFont)return;
            sheetFont=choice;
            Preferences.Data.LiveSheetFont=choice.Name;
            ThemeChanged();
            StoreLayout();
        };
        ActionOn("RecordHere",record);
        ActionOn("PreviewTake",PreviewTake);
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
    void WordSize(int requested,bool save){
        const int maxSize=60;
        int size=Math.Max(12,Math.Min(maxSize,requested));
        if(size==wordSize)return;
        wordSize=size;
        B("WordsSize").Content=size.ToString();
        B("WordsDown").IsEnabled=size>12;B("WordsUp").IsEnabled=size<maxSize;
        ApplySheetType();
        Preferences.Data.LiveWordSize=size;
        if(save)StoreLayout();
    }
    double SheetSize{get{return wordSize*sheetFont.Scale;}}
    Thickness WordPadding(System.Windows.Media.FontFamily face){
        // Keep the natural ascent and descenders, including Hebrew marks.
        // The border and margin already contribute 1 horizontal and 4 vertical units.
        double gap=Math.Max(4,SheetSize*sheetFont.Space);
        double leading=Math.Max(0,wordSize*1.30+6-SheetSize*face.LineSpacing-4);
        return new Thickness((gap-1)/2,leading/2,(gap-1)/2,leading/2);
    }
    Thickness LineMargin(bool paragraph){
        return new Thickness(0,paragraph?12+.6*wordSize:0,0,0);
    }
    void ApplySheetType(){
        var scroll=UI<ScrollViewer>("Scroll");
        // Keep the top visible word at its screen position while lines rewrap.
        Border top=null;double y=0;
        if(shown&&scroll.IsVisible&&scroll.IsArrangeValid){
            foreach(var chip in chips){
                if(!chip.IsArrangeValid)continue;
                y=chip.TranslatePoint(new Point(),scroll).Y;
                if(y+chip.ActualHeight>0){top=chip;break;}
            }
        }
        var rows=UI<StackPanel>("Rows");
        // Center the measured lines together while keeping their reading direction.
        rows.HorizontalAlignment=HorizontalAlignment.Center;
        rows.MaxWidth=Math.Min(28*wordSize,Math.Max(720,20*wordSize));
        if(book==null||chips.Count==0)return;
        foreach(WrapPanel row in rows.Children)row.Margin=LineMargin(Equals(row.Tag,true));
        var face=SheetFace;
        var padding=WordPadding(face);
        foreach(var chip in chips){
            chip.Padding=padding;
            var text=(TextBlock)chip.Child;
            text.FontFamily=face;text.FontWeight=sheetFont.At(wordSize);text.FontSize=SheetSize;
        }
        if(top!=null){
            scroll.UpdateLayout();
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset+top.TranslatePoint(new Point(),scroll).Y-y);
        }
    }
    internal void TakeState(bool reserved,bool listening,string message){
        if(reserved&&!inTake){
            EndDrag();ClearSelection();StopRecognition();Pause();scrub=scrubPlay=false;
            if(lookup!=null){lookup.Cancel();lookup=null;}
        }
        reviewing=false;B("PreviewTake").Content="Play mastered mix";inTake=reserved;tracking=listening;
        if(listening)CrashReports.Mark(Activity.RecordingLyrics);
        else if(!reserved)CrashReports.Mark(Activity.LiveLyrics);
        B("RecordHere").Tag=listening?"Recording":null;
        B("RecordHere").Content=listening?"Recording":reserved?"Please wait":"Record";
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
            await LoadTrack(request.Song.PathFor("Instrumental.mp3"),request.Song,false,same?(int?)sessionKey:null,false,request);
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
            composite!=null?"Your mix includes the best phrases. In Record, uncheck Best take to hear this take alone.":"Choose Play mastered mix to hear your take. "+TakeNotice:"Original selected. Choose Play mastered mix to prepare a mix."):
            "Recording did not start or was too short. Check the input device in Settings.");
        Refresh();
    }
 }
}
