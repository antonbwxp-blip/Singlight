using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Pipeline=Singlight.Studio;

namespace VoiceRoom {
 internal sealed partial class KaraokePane {
    bool syncing;
    double delta,sampleFrom;
    int sampleRequest;
    Device cue;
    readonly DispatcherTimer clock=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};
    Singlight.Line ReferenceLine{get{return Song.Lines[Math.Max(0,Choice("CueLine").SelectedIndex)];}}
    void WireSync(){
        Bind("Sync",ShowSync);Bind("CloseSync",CloseSync);
        Bind("OriginalSync",SelectOriginal);Bind("PlayCue",PlayCue);Bind("TapCue",Tap);
        Bind("EarlierBig",()=>Shift(delta-1));Bind("LaterBig",()=>Shift(delta+1));
        Bind("Earlier",()=>Shift(delta-.1));Bind("Later",()=>Shift(delta+.1));
        Bind("Zero",()=>Shift(0));
        owner.PreviewKeyDown+=(s,e)=>{
            if(!syncing||!View.IsVisible||Choice("CueLine").IsDropDownOpen)return;
            if(e.Key==Key.Escape){e.Handled=true;CloseSync();}
            if(e.Key==Key.Space&&Keyboard.Modifiers==ModifierKeys.None){
                e.Handled=true;if(!e.IsRepeat){if(cue==null)PlayCue();else Tap();}
            }
        };
        Choice("CueLine").SelectionChanged+=delegate{if(syncing&&Choice("CueLine").SelectedIndex>=0){EndCue();UpdateSync();}};
        clock.Tick+=delegate{
            if(cue==null||!syncing)return;
            if(cue.Ended){EndCue();return;}
            UpdateSync();
        };
    }
    void ShowSync(){
        if(Song==null||Song.Lines.Count==0)return;
        Stop();delta=0;
        var combo=Choice("CueLine");combo.ItemsSource=Song.Lines.Select(x=>Pipeline.Clock(x.A)+"   "+x.Text).ToArray();combo.SelectedIndex=0;
        syncing=true;State();UpdateSync();
        Say("Use Apply & render to keep the correction. Back to settings discards the adjustment.");
    }
    void CloseSync(){
        EndCue();delta=0;syncing=false;State();Say("Returned to video settings. Timing is unchanged.");
    }
    void ApplySync(){
        EndCue();
        var moved=Singlight.Timing.Shift(Song.Lines,delta,Song.Duration);
        if(Math.Abs(delta)>.0001){
            var original=Song.Lines;string previous=Song.Report;Song.Lines=moved;
            Song.Report="Shifted lyrics by "+delta.ToString("+0.00;-0.00",Pipeline.CI)+" s. "+previous;
            try{Song.Save();}catch{Song.Lines=original;Song.Report=previous;throw;}
            stale=true;
        }
        delta=0;syncing=false;State();
    }
    void SelectOriginal(){
        EndCue();
        string mp3=Choose("Original song|*.mp3");if(mp3==null)return;
        if(!String.IsNullOrWhiteSpace(Song.Hash)&&!String.Equals(Pipeline.Hash(mp3),Song.Hash,StringComparison.OrdinalIgnoreCase)){
            Warn("This is a different MP3. Choose the file used to make this project.");return;
        }
        Song.Original=mp3;UpdateSync();
    }
    void UpdateSync(){
        var l=ReferenceLine;double at=l.A+delta;
        Label("Offset").Text=Math.Abs(delta)<.005?"0.00 s":delta.ToString("+0.00;-0.00",Pipeline.CI)+" s";
        Label("CueWords").Text=l.Text;
        double now=cue==null?-1:sampleFrom+cue.Seconds;
        Label("CueWords").Foreground=Studio.BrushFor(now>=at&&now<l.B+delta?"Accent":"Text");
        Label("CueClock").Text=(cue==null?"":"Playing "+Pipeline.Clock(now)+"     ·     ")+"Line starts at "+Pipeline.Clock(at);
        Label("CueHint").Text=File.Exists(Song.Original)?"Previewing the original vocals. The line turns green at the adjusted time.":"Previewing the backing track. Choose the original MP3 to hear the singer.";
    }
    void Shift(double value){
        try{
            value=Math.Round(value,2);
            Singlight.Timing.Shift(Song.Lines,value,Song.Duration);
            delta=value;UpdateSync();Say("Preview another line to check. Apply & render saves this change to the project.");
        }catch(ArgumentException e){Say(e.Message);}
    }
    void Tap(){
        if(cue==null||cue.Ended)return;
        double change=sampleFrom+cue.Seconds-ReferenceLine.A;
        Shift(change);EndCue();
    }
    void EndCue(){
        sampleRequest++;clock.Stop();
        if(cue!=null){cue.Dispose();cue=null;}
        Btn("TapCue").IsEnabled=false;Btn("PlayCue").Content="Play sample";Btn("PlayCue").IsEnabled=true;
        if(syncing)UpdateSync();
    }
    async void PlayCue(){
        if(!syncing)return;
        if(cue!=null){EndCue();return;}
        int id=++sampleRequest;
        string file=File.Exists(Song.Original)?Song.Original:Song.PathFor("Instrumental.mp3");
        sampleFrom=Math.Max(0,ReferenceLine.A+delta-5);
        double start=sampleFrom;Btn("PlayCue").IsEnabled=false;
        try{
            var data=await Task.Run(()=>Audio.Decode(file,false,false,start,13));
            if(id!=sampleRequest||!syncing||disposed)return;
            cue=Device.Playback(data,1,0);cue.Start();
            Btn("PlayCue").Content="Stop sample";Btn("TapCue").IsEnabled=true;clock.Start();
        }catch(Exception ex){if(id==sampleRequest){EndCue();Warn(ex.Message);}}
        finally{if(id==sampleRequest)Btn("PlayCue").IsEnabled=true;}
    }
#if PREVIEW
    internal async Task TestSync(){
        ShowSync();Shift(.3);
        if(Math.Abs(delta-.3)>.001||!Get<Viewbox>("SyncPanel").IsVisible)throw new Exception("Timing panel");
        CheckUI.Shot(owner,"sync.png");PlayCue();
        for(int j=0;j<60&&cue==null;j++)await Task.Delay(50);
        if(cue==null)throw new Exception("Sample player");
        await Task.Delay(250);EndCue();CloseSync();
        if(delta!=0||!CanSend)throw new Exception("Timing cancel");
        Console.WriteLine("Sync panel, preview, shift and cancel passed.");
    }
#endif
 }
}
