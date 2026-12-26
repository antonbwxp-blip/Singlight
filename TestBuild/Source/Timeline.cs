using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace VoiceRoom {
 // Store gain, not audio, so a take can be parked and replayed in edit order.
 internal sealed class VocalEdit {
    internal readonly int Start,End;
    internal readonly double Gain;
    internal bool Normalize{get{return Gain>0;}}
    internal VocalEdit(int start,int end,double gain=0){Start=start;End=end;Gain=gain;}
    static double Peak(float[] data,int a,int b){
        double peak=0;
        for(int i=a;i<b;i++)peak=Math.Max(peak,Math.Abs(data[i]));
        return peak;
    }
    internal static double MatchPeak(float[] data,int a,int b){
        // Typical loud peaks in the half-second on either side. Ignore gaps
        // and don't let another isolated spike set the reference.
        var levels=new System.Collections.Generic.List<double>();
        const int step=960;
        for(int i=0;i<25;i++){
            int left=a-i*step,right=b+i*step;
            if(left>0)levels.Add(Peak(data,Math.Max(0,left-step),left));
            if(right<data.Length)levels.Add(Peak(data,right,Math.Min(data.Length,right+step)));
        }
        double peak=Peak(data,a,b);
        if(peak<.0001)return 1;
        levels.RemoveAll(v=>v<Math.Max(.001,peak*.01));
        levels.Sort();
        // If the selection is surrounded by silence, soften it by 4 dB.
        // Limit a single pass to 12 dB. Never amplify an already quiet word.
        double target=levels.Count<3?peak*.631:levels[(levels.Count-1)*4/5];
        return Math.Min(1,Math.Max(.251,Math.Min(.501187,target)/peak));
    }
    internal void Apply(float[] data){
        if(Start<0||End>data.Length||End<=Start)return;
        if(!Normalize){Studio.SmoothPatch(data,Start,End);return;}
        // Ease gain within the selection. Never rewrite a neighboring word.
        int fade=Math.Min(240,Math.Max(1,(End-Start)/4));
        for(int i=Start;i<End;i++){
            int d=Math.Min(i-Start+1,End-i);
            double g=d>=fade?Gain:1+(Gain-1)*(.5-.5*Math.Cos(Math.PI*d/fade));
            data[i]*=(float)g;
        }
    }
 }
 // Handle the whole bar, including space outside the invisible thumb.
 internal static class PointerBars {
    static bool registered;
    static readonly DependencyProperty Wired=DependencyProperty.RegisterAttached("Wired",typeof(bool),typeof(PointerBars),new PropertyMetadata(false));
    internal static void Install(){
        if(registered)return;
        registered=true;
        // Wire before Slider handles the first press. Loaded alone misses
        // dynamically created controls and recycled views.
        EventManager.RegisterClassHandler(typeof(Window),Mouse.PreviewMouseDownEvent,new MouseButtonEventHandler(Prepare),true);
        EventManager.RegisterClassHandler(typeof(Slider),Mouse.PreviewMouseWheelEvent,new MouseWheelEventHandler(WheelSlider));
    }
    static readonly DependencyProperty WheelRemainder=DependencyProperty.RegisterAttached("WheelRemainder",typeof(int),typeof(PointerBars),new PropertyMetadata(0));
    internal static int WheelSteps(UIElement bar,int delta){
        int total=(int)bar.GetValue(WheelRemainder)+delta;
        bar.SetValue(WheelRemainder,total%Mouse.MouseWheelDeltaForOneLine);
        return total/Mouse.MouseWheelDeltaForOneLine;
    }
    static void WheelSlider(object sender,MouseWheelEventArgs e){
        var bar=(Slider)sender;
        if(!bar.IsEnabled||bar.IsMouseCaptureWithin||bar.Maximum<=bar.Minimum)return;
        e.Handled=true;
        Adjust(bar,WheelSteps(bar,e.Delta));
    }
    internal static void Adjust(Slider bar,int steps){
        if(steps==0)return;
        double step=bar.IsSnapToTickEnabled&&bar.TickFrequency>0?bar.TickFrequency:bar.SmallChange;
        double value=bar.Value+steps*step;
        if(bar.IsSnapToTickEnabled&&step>0)
            value=bar.Minimum+step*Math.Round((value-bar.Minimum)/step,MidpointRounding.AwayFromZero);
        bar.SetCurrentValue(Slider.ValueProperty,Math.Max(bar.Minimum,Math.Min(bar.Maximum,value)));
    }
    static void Prepare(object sender,MouseButtonEventArgs args){
        if(args.ChangedButton!=MouseButton.Left)return;
        DependencyObject node=args.OriginalSource as DependencyObject;
        while(node is Visual&&!(node is Slider))node=VisualTreeHelper.GetParent(node);
        var bar=node as Slider;
        if(bar==null)return;
        if((bool)bar.GetValue(Wired))return;
        bar.SetValue(Wired,true);
        bar.SetCurrentValue(Slider.IsMoveToPointEnabledProperty,false);
        Scrub(bar,()=>bar.IsEnabled,part=>SetFraction(bar,part),null);
    }
    internal static void SetFraction(Slider bar,double part){
        if(bar.IsDirectionReversed)part=1-part;
        double value=bar.Minimum+(bar.Maximum-bar.Minimum)*part;
        double step=bar.TickFrequency;
        if(bar.IsSnapToTickEnabled&&step>0&&part>0&&part<1)
            value=bar.Minimum+step*Math.Round((value-bar.Minimum)/step,MidpointRounding.AwayFromZero);
        bar.SetCurrentValue(Slider.ValueProperty,Math.Max(bar.Minimum,Math.Min(bar.Maximum,value)));
    }
    internal static void Scrub(FrameworkElement bar,Func<bool> allowed,Action<double> move,Action<double> end){
        bool dragging=false;
        double gripOffset=0,gripWidth=0;
        Func<MouseEventArgs,double> fraction=e=>{
            var p=e.GetPosition(bar);
            var slider=bar as Slider;
            double part=slider!=null&&slider.Orientation==Orientation.Vertical?
                1-p.Y/Math.Max(1,bar.ActualHeight):(p.X-gripWidth*.5-gripOffset)/Math.Max(1,bar.ActualWidth-gripWidth);
            return Math.Max(0,Math.Min(1,part));
        };
        bar.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,new MouseButtonEventHandler((s,e)=>{
            if(!allowed()||e.Handled)return;
            // Preserve the grab point on a visible volume thumb. The
            // timeline and other flush rails still use the full bar width.
            var slider=bar as Slider;
            var grip=slider==null||slider.Template==null?null:slider.Template.FindName("VolumeGrip",slider) as Thumb;
            gripWidth=grip==null?0:grip.ActualWidth;
            gripOffset=grip!=null&&grip.IsMouseOver?e.GetPosition(grip).X-gripWidth*.5:0;
            double part=fraction(e);
            if(bar.Focusable)bar.Focus();
            if(!bar.CaptureMouse())return;
            dragging=true;e.Handled=true;move(part);
        }),true);
        bar.PreviewMouseMove+=(s,e)=>{
            if(!dragging)return;
            if(!allowed()){bar.ReleaseMouseCapture();return;}
            move(fraction(e));e.Handled=true;
        };
        bar.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent,new MouseButtonEventHandler((s,e)=>{
            if(!dragging)return;
            dragging=false;double value=fraction(e);
            bar.ReleaseMouseCapture();e.Handled=true;
            if(allowed()&&end!=null)end(value);
        }),true);
        bar.LostMouseCapture+=delegate{dragging=false;};
    }
 }
 internal partial class Studio {
    bool SongPanel{get{return Get<Border>("AudioInsights").Visibility!=Visibility.Visible;}}
    double WaveHeightLimit(double free){
        // Let the lyric viewer give up a little height before it would
        // squeeze the recorded waveform out from under the word lane.
        double limit=free-160;
        if(WordsVisible&&Have)limit=Math.Max(limit,Math.Min(211,free-100));
        return Math.Max(126,Math.Min(640,limit));
    }
    void SizeWavePanel(){
        var area=Get<Grid>("StudioArea");if(area.ActualHeight<1)return;
        double free=area.ActualHeight-area.RowDefinitions[1].ActualHeight;
        var card=Get<Border>("TimelineCard");
        int want=SongPanel?Preferences.Data.SongTimelineHeight:Preferences.Data.TimelineHeight;
        if(WordsVisible)want=Math.Max(want,Have?211:164);
        card.Height=Math.Min(WaveHeightLimit(free),want);
        Label("EqSummary").MaxHeight=free-card.Height<245?21:60;
    }
    void SetWaveHeight(double value){
        var area=Get<Grid>("StudioArea");
        int h=(int)Math.Round(Math.Max(126,Math.Min(WaveHeightLimit(area.ActualHeight-area.RowDefinitions[1].ActualHeight),value)));
        if(SongPanel)Preferences.Data.SongTimelineHeight=h;else Preferences.Data.TimelineHeight=h;
        SizeWavePanel();if(ready){persist.Stop();persist.Start();}
    }
    void InitWaveGrip(){
        var grip=Get<Thumb>("WaveGrip");var panel=Get<Border>("TimelineCard");
        double origin=0;
        grip.DragStarted+=delegate{origin=panel.ActualHeight+Mouse.GetPosition(Win).Y;};
        grip.DragDelta+=delegate{SetWaveHeight(origin-Mouse.GetPosition(Win).Y);};
        grip.PreviewMouseLeftButtonDown+=(s,e)=>{if(e.ClickCount==2){SetWaveHeight(SongPanel?148:200);e.Handled=true;}};
        grip.KeyDown+=(s,e)=>{
            if(e.Key!=Key.Up&&e.Key!=Key.Down)return;
            SetWaveHeight(panel.ActualHeight+(e.Key==Key.Up?12:-12));e.Handled=true;
        };
        SizeWavePanel();
    }

    double viewStart,viewSpan,markStart=-1,markEnd=-1,panStart,panX;
    bool dragWave,dragMark,panWave;
    double dragOrigin;
    Rectangle markBand;
    double SpanSeconds{get{return viewSpan<=0?seconds:Math.Min(seconds,viewSpan);}}
    double MarkA{get{return Math.Min(markStart,markEnd);}}
    double MarkB{get{return Math.Max(markStart,markEnd);}}
    bool Marked{get{return MarkA>=0&&Math.Round(MarkB*48000)>Math.Round(MarkA*48000);}}
    int waveVersion=-1;
    float[] repairBase,repairAudio;
    int patchCount;
    void ResetWaveView(){
        repairBase=repairAudio=null;markStart=markEnd=-1;viewStart=viewSpan=0;waveVersion=-1;
    }
    const int MaxPatch=4800;
    bool WideSelection{get{return Marked&&Math.Round(MarkB*48000)-Math.Round(MarkA*48000)>MaxPatch;}}
    double WaveAt(double x){
        return viewStart+SpanSeconds*Math.Max(0,Math.Min(1,x/Math.Max(1,wave.ActualWidth)));
    }
    double WaveX(double t){return (t-viewStart)*wave.ActualWidth/Math.Max(1.0/48000,SpanSeconds);}
    static string FineTime(double value){
        int ms=(int)Math.Round(Math.Max(0,value)*1000);
        return String.Format("{0:00}:{1:00}.{2:000}",ms/60000,ms/1000%60,ms%1000);
    }
    void RevealSeek(){
        if(viewSpan<=0||!Have||position>=viewStart&&position<=viewStart+SpanSeconds)return;
        viewStart=Math.Max(0,Math.Min(seconds-SpanSeconds,position-SpanSeconds*.35));
        RedrawWave();
    }
    void RedrawWave(){
        if(!Have||Recording||Samples(selected)==null)return;
        Draw(Samples(selected),Channels(selected));UpdateEditor();
    }
    void ZoomWave(double scale,double anchor){
        if(!Have||Locked||seconds<=0||dragWave||panWave)return;
        double span=SpanSeconds;
        anchor=Math.Max(viewStart,Math.Min(viewStart+span,anchor));
        double length=Math.Min(seconds,Math.Max(.01,span*scale));
        viewStart=Math.Max(0,Math.Min(seconds-length,anchor-(anchor-viewStart)*length/span));
        viewSpan=length>=seconds?0:length;
        RedrawWave();
    }
    double ZoomAnchor(){
        double t=Marked?(MarkA+MarkB)*.5:position;
        return t<viewStart||t>viewStart+SpanSeconds?viewStart+SpanSeconds*.5:t;
    }
    void UpdateEditor(){
        bool show=Have&&!Recording;
        Get<CheckBox>("PunchIn").Visibility=show&&HasTrack&&activeTake!=null?Visibility.Visible:Visibility.Collapsed;
        var tools=Get<WrapPanel>("WaveTools");
        bool words=recordParts!=null&&!Recording;
        tools.Visibility=show||words?Visibility.Visible:Visibility.Collapsed;
        RefreshWordLane(words,show);
        Btn("FindWaveClick").Visibility=show&&WideSelection?Visibility.Visible:Visibility.Collapsed;
        tools.IsEnabled=!Locked;
        wave.Cursor=!show||Locked?Cursors.Arrow:panWave?Cursors.SizeWE:Cursors.Cross;
        if(!show){
            if(!Have)ResetWaveView();
            return;
        }
        bool zoomed=SpanSeconds<seconds;
        Label("WaveHelp").Visibility=tools.ActualWidth<(WordsVisible?920:680)+(Marked?150:0)?Visibility.Collapsed:Visibility.Visible;
        Label("WaveHelp").Text=WordsVisible?"Drag words or edges  ·  Shift skips snap":tools.ActualWidth<700?"Hold right button to pan":tools.ActualWidth<935?"Hold right button and drag to pan":"Left-drag to select  ·  Hold the right button and drag to pan when zoomed";
        Btn("WaveFit").IsEnabled=Btn("WaveOut").IsEnabled=zoomed;
        Btn("WaveIn").IsEnabled=SpanSeconds>.010001;
        Btn("HearWave").IsEnabled=Get<ToggleButton>("LoopWave").IsEnabled=Marked;
        var repair=Btn("HealWave");
        Btn("NormalizeWave").IsEnabled=repair.IsEnabled=Marked&&activeTake!=null;
        repair.ToolTip=!Marked?"Drag across a vocal click to select it. No marker is required.":
            activeTake==null?"Select a take in Session to repair its vocal.":
            MarkB-MarkA>=.008?"Fade the entire selected vocal to silence, including taps. Keep sung words outside the selection. The backing stays on.":
            "Smooth the selected vocal audio. Only Mastered and Mix change.";

        Btn("UndoWave").IsEnabled=activeTake!=null&&activeTake.Repairs.Count>0;
        Label("WaveInfo").Text=Marked?((MarkB-MarkA)*1000).ToString("0.##")+" ms":
            zoomed?SpanSeconds.ToString("0.###")+" s visible":"";
        Label("Clock").FontSize=viewSpan>0&&Get<Border>("TimelineCard").ActualWidth<600?19:25;
        if(markBand!=null){
            markBand.Visibility=Marked?Visibility.Visible:Visibility.Collapsed;
            Canvas.SetLeft(markBand,WaveX(MarkA));
            markBand.Width=Math.Max(1,WaveX(MarkB)-WaveX(MarkA));
        }
    }
    void InitWaveEditor(){
        InitWordLane();
        var playOnClick=Get<CheckBox>("PlayOnWaveClick");
        playOnClick.IsChecked=Preferences.Data.PlayOnWaveClick;
        playOnClick.Click+=delegate{
            Preferences.Data.PlayOnWaveClick=playOnClick.IsChecked==true;
            if(!Preferences.Save())Say("Play on click changed for this session only.");
        };
        Btn("WaveIn").Click+=delegate{if(Have)ZoomWave(.5,ZoomAnchor());else ZoomWords(.5,trackTime);};
        Btn("WaveOut").Click+=delegate{if(Have)ZoomWave(2,ZoomAnchor());else ZoomWords(2,trackTime);};
        Btn("WaveFit").Click+=delegate{if(Have){viewStart=viewSpan=0;RedrawWave();}else SetWordsView(0,TrackSeconds);};
        Btn("HealWave").Click+=delegate{ApplyPatch(false);};
        Btn("NormalizeWave").Click+=delegate{ApplyPatch(false,true);};
        Btn("FindWaveClick").Click+=delegate{
            if(!Have||!Marked||Locked||ToolsOpen||panWave||dragWave)return;
            int a,b;
            if(!SelectedVocal(out a,out b))return;
            int center;
            var input=RenderInput;
            if(!LocateClick(input,a,b,out center)){
                Say("No clear click. Your selection is unchanged. Use Repair to fade the selected vocal, including any taps.");
                return;
            }
            int offset=WaveOffset();
            FocusClick((center-offset)/48000.0);
            bool spike=SingleSpike(input,center);
            markStart=(Math.Max(a,spike?center:center-72)-offset)/48000.0;
            markEnd=(Math.Min(b,spike?center+1:center+72)-offset)/48000.0;
            UpdateEditor();
        };
        Btn("UndoWave").Click+=delegate{ApplyPatch(true);};
        Get<ToggleButton>("LoopWave").Click+=delegate{
            if(SelectionLooping)StopSelectionLoop();
            else StartSelectionLoop();
        };
        // Only the timeline owns selection dismissal. Keep the effects rack,
        // level controls, zoom buttons and other windows usable while looping.
        MouseButtonEventHandler endLoop=(o,e)=>StopSelectionLoop();
        wave.AddHandler(Mouse.PreviewMouseDownEvent,endLoop,true);
        Get<Canvas>("WordLane").AddHandler(Mouse.PreviewMouseDownEvent,endLoop,true);
        Btn("HearWave").Click+=delegate{
            if(!Marked||Locked)return;
            Seek(Math.Max(0,MarkA-.35),true);
            if(play!=null)listenEnd=Math.Min(seconds,MarkB+.35);
        };
        wave.PreviewMouseWheel+=(s,e)=>{
            if(!Have||Locked)return;
            ZoomWave(Math.Pow(2,-e.Delta/120.0),WaveAt(e.GetPosition(wave).X));e.Handled=true;
        };
        wave.MouseRightButtonDown+=(s,e)=>{
            if(!Have||Locked||dragWave||SpanSeconds>=seconds)return;
            panStart=viewStart;panX=e.GetPosition(wave).X;panWave=wave.CaptureMouse();UpdateEditor();e.Handled=true;
        };
        wave.MouseRightButtonUp+=(s,e)=>{if(panWave){wave.ReleaseMouseCapture();e.Handled=true;}};
        wave.MouseLeftButtonDown+=(s,e)=>{
            if(!Have||Locked||ToolsOpen||panWave||Samples(selected)==null)return;
            dragOrigin=e.GetPosition(wave).X;
            if(!wave.CaptureMouse())return;
            wave.Focus();dragWave=true;dragMark=false;
            // Leave the transport running until the pointer actually drags.
            markStart=markEnd=-1;
            UpdateEditor();e.Handled=true;
        };
        wave.MouseMove+=(s,e)=>{
            if(Locked){if(wave.IsMouseCaptured)wave.ReleaseMouseCapture();return;}
            double x=e.GetPosition(wave).X;
            if(panWave){
                viewStart=Math.Max(0,Math.Min(seconds-SpanSeconds,panStart+(panX-x)*SpanSeconds/Math.Max(1,wave.ActualWidth)));
                RedrawWave();
            }else if(dragWave)MoveWave(x);
        };
        wave.MouseLeftButtonUp+=(s,e)=>{
            if(!dragWave)return;
            double x=e.GetPosition(wave).X;e.Handled=true;
            if(Have&&!Locked)MoveWave(x);
            wave.ReleaseMouseCapture();
            if(Have&&!Locked&&!dragMark)ClickWave(WaveAt(dragOrigin));
        };
        wave.LostMouseCapture+=delegate{dragWave=panWave=false;UpdateEditor();};
    }
    void ClickWave(double at){
        if(PunchArmed)StopPlaying();
        Seek(at,!PunchArmed&&(play!=null||Get<CheckBox>("PlayOnWaveClick").IsChecked==true));
        if(HasTrack&&stage==null)DrawTrack(VideoPosition(position));
    }
    void MoveWave(double x){
        // On a long song even a couple of pixels can span a whole word.
        if(!dragMark){
            if(Math.Abs(x-dragOrigin)<1.5)return;
            dragMark=true;
            StopPlaying();if(stage!=null)stage.StopPreview();
            position=WaveAt(dragOrigin);pausedTake=true;ShowPosition();
            if(HasTrack&&stage==null)DrawTrack(VideoPosition(position));
            Refresh();
        }
        markStart=WaveAt(dragOrigin);markEnd=WaveAt(x);
        UpdateEditor();
    }
    // Compare 1 ms windows of the dry vocal to the local noise floor.
    // A sustained attack or a run of high frequencies is not an isolated click.
    internal static int[] SuspectClicks(float[] samples){
        const int step=48;
        int count=samples.Length/step;
        var candidates=new System.Collections.Generic.List<int>();
        var jump=new float[count];var level=new float[count];var bend=new float[count];
        for(int i=0;i<count;i++){
            int end=(i+1)*step;
            float diff=0,peak=0;
            for(int j=Math.Max(1,end-step);j<end;j++){
                float d=Math.Abs(samples[j]-samples[j-1]);
                if(d>diff)diff=d;
                if(j+1<samples.Length){
                    float curve=Math.Abs(samples[j-1]-2*samples[j]+samples[j+1]);
                    if(curve>bend[i])bend[i]=curve;
                }
                float m=Math.Abs(samples[j]);if(m>peak)peak=m;
            }
            jump[i]=diff;level[i]=peak;
        }
        for(int i=12;i<count-12;i++){
            bool sharp=bend[i]>.024f&&bend[i]>=bend[i-1]&&bend[i]>bend[i+1];
            bool edge=jump[i]>=.025f&&jump[i]>=jump[i-1]&&jump[i]>jump[i+1];
            if(!sharp&&!edge)continue;
            double local=0,amp=0,backgroundBend=0;
            for(int j=3;j<=12;j++){
                local+=jump[i-j]+jump[i+j];amp+=level[i-j]+level[i+j];
                backgroundBend+=bend[i-j]+bend[i+j];
            }
            // A small discontinuity can be hidden under a much louder note.
            // Test the change of slope separately from absolute amplitude.
            sharp=sharp&&bend[i]>.018+10*backgroundBend/20;
            edge=edge&&jump[i]>=.018+6*local/20&&(level[i]>=.03+3*amp/20||jump[i]>=.12);
            if(!sharp&&!edge)continue;
            int best=i*step;
            for(int j=best+1;j<(i+1)*step;j++){
                if(sharp?Bend(samples,j)>Bend(samples,best):
                    Math.Abs(samples[j]-samples[j-1])>Math.Abs(samples[best]-samples[best-1]))best=j;
            }
            candidates.Add(best);i+=19;
        }
        return candidates.ToArray();
    }
    static float Bend(float[] data,int j){
        return j<=0||j>=data.Length-1?0:Math.Abs(data[j-1]-2*data[j]+data[j+1]);
    }
    // Manual selection is a strong location hint. Search only the requested
    // range, independently of the conservative full-take marker thresholds.
    internal static bool LocateClick(float[] data,int a,int b,out int center){
        center=a+(b-a)/2;
        double top=0;
        for(int i=a;i<b;i+=48){
            int peak=i;float high=0;
            for(int j=i;j<Math.Min(b,i+48);j++){
                float d=Bend(data,j);
                if(d>high){high=d;peak=j;}
            }
            if(high<.0005)continue;
            double noise=0;int blocks=0;
            for(int k=-8;k<=8;k++){
                if(Math.Abs(k)<2)continue;
                int lo=peak+k*48-24;
                if(lo<1||lo+48>=data.Length)continue;
                float m=0;
                for(int j=lo;j<lo+48;j++)m=Math.Max(m,Bend(data,j));
                noise+=m;blocks++;
            }
            if(blocks<4)continue;
            double score=high/(.001+noise/blocks);
            if(score>top){top=score;center=peak;}
        }
        return top>=4;
    }
    // A single bad sample produces matching bends on either side. Avoid
    // replacing part of a sustained note with a much longer bridge.
    internal static bool SingleSpike(float[] data,int i){
        if(i<3||i+3>=data.Length)return false;
        float peak=Bend(data,i);
        if(peak<=0)return false;
        for(int side=-1;side<=1;side+=2){
            float ratio=Bend(data,i+side)/peak;
            if(ratio<.35f||ratio>.65f||Bend(data,i+2*side)>.15f*peak)return false;
        }
        return true;
    }
    WeakReference scannedWave=new WeakReference(null);
    int[] suspects=new int[0];
    async void ScanWave(float[] input){
        if(input==null||scannedWave.Target==input)return;
        var pending=new WeakReference(input);
        scannedWave=pending;suspects=new int[0];
        var found=await System.Threading.Tasks.Task.Run(()=>SuspectClicks(input));
        if(scannedWave!=pending)return;
        suspects=found;
        if(found.Length>0)Win.Dispatcher.BeginInvoke(new Action(()=>{
            if(scannedWave==pending&&Have&&!Recording)RedrawWave();
        }));
    }
    void FocusClick(double t){
        if(Locked||ToolsOpen||!Have)return;
        StopPlaying();if(stage!=null)stage.StopPreview();
        wave.Focus();position=t;pausedTake=true;viewSpan=Math.Min(seconds,.08);
        viewStart=Math.Max(0,Math.Min(seconds-SpanSeconds,t-.04));
        markStart=Math.Max(0,t-.0015);markEnd=Math.Min(seconds,t+.0015);
        RedrawWave();Refresh();
        Say("Possible vocal click. Listen first, then adjust the selection or choose Repair.");
    }
    void DrawWaveMarks(double height){
        if(!Have||Recording||height<14)return;
        double origin=VideoPosition(0);
        Action<double,double,PartRole,string> lyric=(start,end,role,text)=>{
            if(end<=origin+viewStart||start>=origin+viewStart+SpanSeconds)return;
            double x=Math.Max(0,WaveX(start-origin));
            double right=Math.Min(wave.ActualWidth,WaveX(end-origin));
            var line=new Border{Height=4,Width=Math.Max(1.5,right-x-1),CornerRadius=new CornerRadius(2),
                ToolTip=(role==PartRole.Me?"Me":"Second singer")+"  ·  "+text};
            line.SetResourceReference(Border.BackgroundProperty,LyricStage.SingerKey(role));
            Canvas.SetLeft(line,x);Canvas.SetTop(line,height-5);wave.Children.Add(line);
        };
        if(!WordsVisible&&recordParts!=null&&recordParts.Score!=null){
            var words=recordParts.Score.Words;
            for(int i=0;i<words.Length;){
                int start=i;var firstWord=words[i++];
                var role=Arrangement.RoleFor(firstWord.Role);double end=firstWord.End;
                while(i<words.Length&&!recordParts.Score.StartsLine(i)&&Arrangement.RoleFor(words[i].Role)==role&&words[i].Start-end<.35){
                    end=Math.Max(end,words[i].End);i++;
                }
                if(end<=origin+viewStart||firstWord.Start>=origin+viewStart+SpanSeconds)continue;
                var text=new System.Text.StringBuilder();
                for(int j=start;j<i;j++){if(j>start)text.Append(' ');text.Append(words[j].Text);}
                lyric(firstWord.Start,end,role,text.ToString());
            }
        }else if(!WordsVisible&&songProject!=null&&songProject.Lines!=null){
            double lead=stage!=null?3:0;
            foreach(var line in songProject.Lines)
                lyric(line.A+lead,line.B+lead,line.Singer==2?PartRole.Backing:PartRole.Me,line.Text);
        }
        ScanWave(selected==0?source:RenderInput);
        double previous=-12;
        foreach(int sample in suspects){
            if(selected!=0&&result!=null&&(sample<result.From||sample>=result.To))continue;
            double t=(sample-WaveOffset())/48000.0;
            double x=WaveX(t);if(x<0||x>wave.ActualWidth||x-previous<11)continue;
            previous=x;
            var flag=new Grid{Width=12,Height=13,Background=Brushes.Transparent,Cursor=Cursors.Hand,
                ToolTip="Possible vocal click at "+FineTime(t)+" · Click to zoom and listen before repairing"};
            flag.Children.Add(new Polygon{Fill=BrushFor("Coral"),Points=new PointCollection{new Point(1,1),new Point(11,1),new Point(6,9)}});
            flag.MouseLeftButtonDown+=(s,e)=>{e.Handled=true;FocusClick(t);};
            Canvas.SetLeft(flag,x-6);wave.Children.Add(flag);
        }
    }
    bool SelectionLooping{get{return play!=null&&play.RepeatingSelection;}}
    void StartSelectionLoop(){
        var loop=Get<ToggleButton>("LoopWave");
        if(!Marked||Locked||ToolsOpen||!Have||Samples(selected)==null){loop.IsChecked=false;return;}
        StopPlaying();BeforeRecordPlayback();
        position=MarkA;
        try{
            play=CreatePlayback((int)Math.Round(MarkB*Audio.Rate));
            play.Start();loop.IsChecked=true;ShowPosition();Refresh();
        }catch(Exception ex){StopPlaying();loop.IsChecked=false;Refresh();Alert(ex);}
    }
    void RestoreSelectionLoop(double start,double end){
        double offset=WaveOffset()/(double)Audio.Rate;
        markStart=Math.Max(0,start-offset);
        markEnd=Math.Min(seconds,end-offset);
        if(!Marked||markEnd<=markStart){
            markStart=markEnd=-1;StopSelectionLoop();UpdateEditor();return;
        }
        UpdateEditor();StartSelectionLoop();
    }
    void StopSelectionLoop(){
        if(play==null||!play.RepeatingSelection)return;
        StopPlaying();position=Math.Max(0,MarkA);pausedTake=true;
        ShowPosition();Refresh();
    }
    double listenEnd=-1;
    // Keep only sample ranges with each take. The source and parked audio
    // are immutable. Rebuild the processing input when a comp or edit changes.
    float[] RepairedInput(float[] raw){
        if(raw==null||activeTake==null||activeTake.Repairs.Count==0){
            repairBase=repairAudio=null;return raw;
        }
        if(raw==repairBase&&patchCount==activeTake.Repairs.Count)return repairAudio;
        var output=(float[])raw.Clone();
        foreach(var edit in activeTake.Repairs)edit.Apply(output);
        repairBase=raw;patchCount=activeTake.Repairs.Count;
        return repairAudio=output;
    }
    internal static void SmoothPatch(float[] data,int a,int b){
        if(a<0||b>data.Length||b<=a)return;
        double left=a==0?0:data[a-1],right=b==data.Length?0:data[b];
        // A raised cosine bridges small clicks. For longer noises, taper
        // the original signal to silence inside each boundary. A low tap
        // can ring much longer than its sharpest attack.
        int width=b-a+1;
        for(int j=a;j<b;j++){
            double phase=Math.PI*(j-a+1)/width;
            if(width<=384)data[j]=(float)(left+(right-left)*(.5-.5*Math.Cos(phase)));
            else{
                int fade=Math.Min(480,Math.Max(48,(b-a)/5));
                int d=Math.Min(j-a+1,b-j);
                data[j]=d>=fade?0:(float)(data[j]*(.5+.5*Math.Cos(Math.PI*d/fade)));
            }
        }
    }
    int WaveOffset(){
        if(selected==0||result==null)return 0;
        return selected==1?result.From:result.MixFrom-result.Shift;
    }
    bool SelectedVocal(out int a,out int b){
        int offset=WaveOffset();
        int lo=selected==0||result==null?0:result.From;
        int hi=selected==0||result==null?source.Length:Math.Min(source.Length,result.To);
        a=Math.Max(lo,offset+(int)Math.Round(MarkA*48000));
        b=Math.Min(hi,offset+(int)Math.Round(MarkB*48000));
        if(a<b)return true;
        Say("No recorded vocal here. Select a spot inside the vocal or switch to Original to see the whole take.");
        return false;
    }
    async void ApplyPatch(bool undo,bool normalize=false){
        if(!Have||Locked||activeTake==null||ToolsOpen||dragWave||panWave)return;
        var list=activeTake.Repairs;
        VocalEdit edit;
        if(undo){
            if(list.Count==0)return;
            edit=list[list.Count-1];list.RemoveAt(list.Count-1);
        }else{
            int a,b;
            if(!Marked||!SelectedVocal(out a,out b))return;
            if(!normalize&&b-a>48000&&MessageBox.Show(Win,"Fade the entire "+((b-a)/48000.0).ToString("0.00")+" second vocal selection to silence? This includes any singing in it. The separate backing will continue.","Repair selection",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            double gain=normalize?VocalEdit.MatchPeak(RenderInput,a,b):0;
            if(gain>=.9999){Say("This selection is already at or below the nearby vocal level. No change made.");return;}
            edit=new VocalEdit(a,b,gain);list.Add(edit);
        }
        repairBase=null;
        StopPlaying();CancelUpdate();
        var before=result;var oldDirty=dirty;int wanted=selected==2?2:1;
        double span=viewSpan,origin=viewStart+WaveOffset()/48000.0;
        double start=MarkA,end=MarkB;
        int originalOffset=WaveOffset(),version=selected;
        bool initial=result==null;
        try{
            // Existing takes can audition the edit through LiveFeed. Only a
            // take without a baseline needs a full initial render here.
            if(initial){dirty=true;await Render();}
            else EditSound();
            if(selected!=wanted)Choose(wanted);
            int offset=WaveOffset();
            markStart=(edit.Start-offset)/48000.0;markEnd=(edit.End-offset)/48000.0;
            if(!undo&&version==selected&&offset==originalOffset){
                markStart=start;markEnd=end;
            }
            markStart=Math.Max(0,markStart);markEnd=Math.Min(seconds,markEnd);
            if(markStart>=markEnd)markStart=markEnd=-1;
            position=Math.Max(0,markStart);pausedTake=true;
            viewSpan=span;
            double left=origin-offset/48000.0;
            if(undo&&(position<left||position>left+SpanSeconds))left=position-SpanSeconds*.45;
            viewStart=Math.Max(0,Math.Min(seconds-SpanSeconds,left));
            RedrawWave();ShowPosition();
            StoreEdits();
            string message=undo?(edit.Normalize?"Volume adjustment undone.":"Repair undone."):
                edit.Normalize?"Selected vocal peak lowered by "+(-20*Math.Log10(edit.Gain)).ToString("0.0")+" dB.":
                edit.End-edit.Start>=384?"Selected vocal faded.":"Vocal repaired.";
            Say(message+(initial?" Original unchanged.":" Listen now or Undo. Updating the full take in the background."));
        }catch(Exception ex){
            if(undo)list.Add(edit);else list.RemoveAt(list.Count-1);
            CancelUpdate();repairBase=null;result=before;dirty=oldDirty;Recover(ex);
        }finally{if(initial)busy=false;Refresh();}
    }
 }
}

