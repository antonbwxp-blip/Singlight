using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace VoiceRoom {
 // All timestamps are song seconds, including when the recorded view
 // begins mid-song. Keep timing edits separate from waveform repairs.
 internal static class WordTiming {
    internal static double Limit(double v,double lo,double hi){return Math.Max(lo,Math.Min(hi,v));}
    internal static bool Move(Arrangement score,int id,int edge,double delta,double duration){
        var words=score.Words;var target=words[id];
        var prev=id==0?null:words[id-1];var next=id+1==words.Length?null:words[id+1];
        double a=target.Start,b=target.End;
        double lo=prev==null?0:prev.Start+Math.Min(.04,(prev.End-prev.Start)*.5);
        double hi=next==null?duration:next.End-Math.Min(.04,(next.End-next.Start)*.5);
        double min=Math.Min(.04,(b-a)*.5);
        double lower=edge>0?a+min-b:lo-a,upper=edge<0?b-min-a:hi-b;
        if(lower>0||upper<0)return false;
        delta=Limit(delta,lower,upper);
        if(Math.Abs(delta)<.00001)return false;
        if(edge<=0){
            target.Start=a+delta;
            if(prev!=null&&(prev.End>target.Start||Math.Abs(prev.End-a)<.0001)){
                prev.End=target.Start;prev.TimingEdited=true;
            }
        }
        if(edge>=0){
            target.End=b+delta;
            if(next!=null&&(next.Start<target.End||Math.Abs(next.Start-b)<.0001)){
                next.Start=target.End;next.TimingEdited=true;
            }
        }
        target.TimingEdited=true;target.Estimate=false;return true;
    }
    internal static bool Same(Arrangement a,Arrangement b){
        return a!=null&&b!=null&&a.Words.Length==b.Words.Length&&a.Title==b.Title&&
            !a.Words.Where((v,i)=>v.Text!=b.Words[i].Text||v.Role!=b.Words[i].Role||
                v.Start!=b.Words[i].Start||v.End!=b.Words[i].End||v.TimingEdited!=b.Words[i].TimingEdited).Any();
    }
    internal static void Store(PartBook book,Arrangement before,Arrangement after){
        if(book==null||!Same(book.Active,before))
            throw new InvalidOperationException("The arrangement changed. Reopen the project before adjusting words.");
        var current=book.Active;var edit=current.Copy();
        for(int i=0;i<edit.Words.Length;i++){
            var w=edit.Words[i];var v=after.Words[i];
            w.Start=v.Start;w.End=v.End;w.TimingEdited=v.TimingEdited;w.Estimate=v.Estimate;
        }
        book.Active=edit;
        try{book.Save();}catch{book.Active=current;throw;}
    }
 }
 internal sealed partial class LiveLyricsPane {
    internal int StoreTiming(PartRequest current,Arrangement update){
        if(loading||book==null||inTake||!SongKey.SameFile(CurrentFile,current.File))
            throw new InvalidOperationException("Wait for Live lyrics to finish loading before adjusting words.");
        var original=A;
        WordTiming.Store(book,current.Score,update);
        undo.Add(original);if(undo.Count>50)undo.RemoveAt(0);redo.Clear();
        dirty=false;saveLater.Stop();Info("Saved","Saved");RefreshParts();Plan();State();
        return revision;
    }
 }
 internal partial class Studio {
    Canvas lane;
    Line laneCursor;
    double laneFrom,laneSpan;
    PartAudio laneAudio;
    Arrangement drawnScore,undoScore;
    readonly List<Arrangement> wordHistory=new List<Arrangement>();
    double drawnLeft,drawnSpan,drawnWidth;
    double[] energy;
    // A 5 ms envelope reveals soft consonants that disappear in the
    // 20 ms alignment frames. Bright bars have more high-frequency content.
    internal sealed class VocalDetail {
        internal readonly double[] Level,Air;
        internal VocalDetail(PartAudio audio,CancellationToken cancel){
            int n=Math.Min(audio.Lead.Length,audio.Backing.Length)/480;
            Level=new double[n];Air=new double[n];
            double previous=0;
            for(int i=0;i<n;i++){
                if(i%200==0)cancel.ThrowIfCancellationRequested();
                double power=0,change=0;
                for(int j=i*480;j<(i+1)*480;j+=2){
                    double v=.5*(audio.Lead[j]+audio.Backing[j]+audio.Lead[j+1]+audio.Backing[j+1]);
                    power+=v*v;change+=(v-previous)*(v-previous);previous=v;
                }
                Level[i]=Math.Sqrt(power/240);
                Air[i]=Math.Sqrt(change/240);
            }
        }
    }
    VocalDetail detail;
    double drawnHeight;
    readonly List<int> entries=new List<int>(),releases=new List<int>();
    CancellationTokenSource laneScan;
    bool WordsVisible{get{return lane!=null&&recordParts!=null&&!Recording&&Get<CheckBox>("ShowWords").IsChecked==true;}}
    double LaneLeft{get{return Have?VideoPosition(viewStart):laneFrom;}}
    double LaneLength{get{return Have?SpanSeconds:laneSpan>0?laneSpan:TrackSeconds;}}
    double LaneX(double songTime){return (songTime-LaneLeft)*lane.ActualWidth/Math.Max(.00001,LaneLength);}
    double LaneTime(double x){return LaneLeft+LaneLength*WordTiming.Limit(x/Math.Max(1,lane.ActualWidth),0,1);}
    void InitWordLane(){
        lane=Get<Canvas>("WordLane");
        var toggle=Get<CheckBox>("ShowWords");
        toggle.IsChecked=Preferences.Data.ShowWordLane;
        toggle.Click+=delegate{
            Preferences.Data.ShowWordLane=toggle.IsChecked==true;persist.Stop();persist.Start();
            drawnScore=null;Refresh();SizeWavePanel();RedrawWave();
        };
        Btn("UndoWord").Click+=async delegate{
            if(!Locked&&WordsVisible&&undoScore==recordParts.Score&&wordHistory.Count>0)
                await CommitTiming(wordHistory.Last(),true,Have?VideoPosition(position):trackTime);
        };
        lane.SizeChanged+=delegate{PaintLane();};
        lane.PreviewMouseWheel+=(s,e)=>{
            if(Locked||!WordsVisible||lane.IsMouseCaptured)return;
            ZoomWords(Math.Pow(2,-e.Delta/120.0),LaneTime(e.GetPosition(lane).X));e.Handled=true;
        };
        lane.MouseLeftButtonDown+=StartWord;
        lane.MouseMove+=MoveWord;
        lane.MouseLeftButtonUp+=FinishWord;
        lane.MouseRightButtonDown+=(s,e)=>{
            if(Locked||!WordsVisible||lane.IsMouseCaptured||ToolsOpen)return;
            panLeft=LaneLeft;downX=e.GetPosition(lane).X;wordPan=lane.CaptureMouse();e.Handled=true;
        };
        lane.MouseRightButtonUp+=(s,e)=>{if(wordPan){lane.ReleaseMouseCapture();e.Handled=true;}};
        lane.LostMouseCapture+=delegate{
            wordPan=false;wordId=-1;pendingWords=null;dragRequest=null;
            lane.Cursor=Cursors.Arrow;drawnScore=null;PaintLane();UpdateEditor();
        };
        lane.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape&&lane.IsMouseCaptured){lane.ReleaseMouseCapture();Refresh();e.Handled=true;}};
    }
    void RefreshWordLane(bool available,bool take){
        if(lane==null)return;
        var toggle=Get<CheckBox>("ShowWords");
        toggle.Visibility=available?Visibility.Visible:Visibility.Collapsed;
        bool show=WordsVisible;
        if(laneAudio!=(recordParts==null?null:recordParts.Audio)){
            if(laneScan!=null)laneScan.Cancel();
            laneAudio=recordParts==null?null:recordParts.Audio;
            laneFrom=laneSpan=0;energy=null;detail=null;entries.Clear();releases.Clear();drawnScore=null;
        }
        if(recordParts==null||undoScore!=recordParts.Score){wordHistory.Clear();undoScore=null;}
        Btn("UndoWord").Visibility=show&&wordHistory.Count>0?Visibility.Visible:Visibility.Collapsed;
        Grid.SetRowSpan(lane,take?1:2);lane.Height=take?60:Double.NaN;
        Panel.SetZIndex(lane,1);
        lane.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        if(!show){
            if(laneCursor!=null&&!take&&!Recording)Label("Clock").Text="00:00.0";
            lane.Children.Clear();laneCursor=null;drawnScore=null;
        }
        if(!take&&show){
            Get<StackPanel>("Hint").Visibility=Visibility.Collapsed;
            Label("Length").Text="";
        }
        foreach(var id in new[]{"HealWave","NormalizeWave","UndoWave","HearWave"})Btn(id).Visibility=take?Visibility.Visible:Visibility.Collapsed;
        Get<CheckBox>("PlayOnWaveClick").Visibility=take?Visibility.Visible:Visibility.Collapsed;
        foreach(var id in new[]{"WaveFit","WaveIn","WaveOut"})Btn(id).Visibility=take||show?Visibility.Visible:Visibility.Collapsed;
        if(!take){
            Label("WaveInfo").Text="";
            Label("WaveHelp").Visibility=show?Visibility.Visible:Visibility.Collapsed;
            Label("WaveHelp").Text=lane.ActualWidth<620?"Click a word to zoom":"Wheel to zoom  ·  Drag words or edges  ·  Shift skips snap";
            Btn("WaveFit").IsEnabled=Btn("WaveOut").IsEnabled=laneSpan>0;
            Btn("WaveIn").IsEnabled=LaneLength>.011;
        }
        if(lastLaneVisible!=show||lastLaneTake!=take){
            lastLaneVisible=show;lastLaneTake=take;
            if(OnRecord)LayoutWorkspace();
            SizeWavePanel();
        }
        if(show){
            if(energy==null&&laneScan==null&&laneAudio!=null)ScanVocals(laneAudio);
            PaintLane();
        }
    }
    async void ScanVocals(PartAudio track){
        var job=laneScan=new CancellationTokenSource();
        try{
            VocalDetail fine=null;
            var bins=await Task.Run(()=>{
                fine=new VocalDetail(track,job.Token);
                return Singlight.VocalClock.Energy(track,job.Token);
            });
            if(job.IsCancellationRequested||track!=laneAudio)return;
            energy=bins;detail=fine;
            for(int i=5;i<=bins.Length-5;i++){
                if(Singlight.VocalClock.Boundary(bins,i,false))entries.Add(i);
                if(Singlight.VocalClock.Boundary(bins,i,true))releases.Add(i);
            }
            drawnScore=null;PaintLane();
        }catch(OperationCanceledException){}
        catch(Exception ex){CrashReports.Log("Vocal guide unavailable",ex);Say("Vocal guide unavailable. You can still move words manually.");}
        finally{
            laneScan=null;
            if(job.IsCancellationRequested&&WordsVisible&&laneAudio!=null)ScanVocals(laneAudio);
            job.Dispose();
        }
    }
    void ZoomWords(double scale,double anchor){
        if(!WordsVisible||Locked)return;
        if(Have){ZoomWave(scale,anchor-VideoPosition(0));return;}
        double length=LaneLength;if(length<=0)return;
        double next=WordTiming.Limit(length*scale,.01,TrackSeconds);
        double fraction=anchor<LaneLeft||anchor>LaneLeft+length?.5:(anchor-LaneLeft)/length;
        SetWordsView(anchor-fraction*next,next);
    }
    void SetWordsView(double left,double span){
        if(Have){
            viewSpan=span>=seconds?0:span;
            viewStart=WordTiming.Limit(left-VideoPosition(0),0,seconds-SpanSeconds);RedrawWave();
        }else{
            laneSpan=span>=TrackSeconds?0:span;laneFrom=WordTiming.Limit(left,0,TrackSeconds-LaneLength);
            Btn("WaveFit").IsEnabled=Btn("WaveOut").IsEnabled=laneSpan>0;
            Btn("WaveIn").IsEnabled=LaneLength>.011;PaintLane();
        }
    }
    void WordCursor(double songTime){
        if(laneCursor!=null&&lane.Visibility==Visibility.Visible){
            laneCursor.X1=laneCursor.X2=LaneX(songTime);
            if(!Have)Label("Clock").Text=FineTime(songTime);
        }
    }
    void PaintLane(){
        if(!WordsVisible||lane.ActualWidth<1||LaneLength<=0||lane.Visibility!=Visibility.Visible)return;
        var score=pendingWords??recordParts.Score;
        double left=LaneLeft,length=LaneLength,width=lane.ActualWidth;
        double height=lane.ActualHeight;
        if(height<1)return;
        if(drawnHeight==height&&drawnScore==score&&drawnLeft==left&&drawnSpan==length&&drawnWidth==width)return;
        drawnHeight=height;drawnScore=score;drawnLeft=left;drawnSpan=length;drawnWidth=width;
        lane.Children.Clear();
        bool overview=length>width/22;
        lane.ToolTip=overview?"Original vocal · Click a word to zoom in":"Original vocal · Bright bars show sharper sounds. Top ticks suggest starts, bottom ticks suggest ends. Click to seek or right-drag to pan.";
        if(detail!=null){
            var body=new StreamGeometry();var air=new StreamGeometry();
            double mid=(height+24)*.5,range=Math.Max(1,mid-28);
            double peak=.055;
            int first=Math.Max(0,(int)Math.Floor(left*200)),last=Math.Min(detail.Level.Length,(int)Math.Ceiling((left+length)*200));
            for(int i=first;i<last;i++)peak=Math.Max(peak,detail.Level[i]);
            using(var basePath=body.Open())
            using(var brightPath=air.Open()){
                for(int x=0;x<width;x+=2){
                    int a=Math.Max(0,(int)Math.Floor(LaneTime(x)*200)),b=Math.Min(detail.Level.Length,(int)Math.Ceiling(LaneTime(x+2)*200));
                    double level=0,high=0;
                    for(int j=a;j<b;j++){
                        level=Math.Max(level,detail.Level[j]);high=Math.Max(high,detail.Air[j]);
                    }
                    double h=Math.Max(.45,range*Math.Pow(Math.Min(1,level/peak),.73));
                    var ctx=level>.0025&&high>.21*level?brightPath:basePath;
                    ctx.BeginFigure(new Point(x+1,mid-h),false,false);ctx.LineTo(new Point(x+1,mid+h),true,false);
                }
            }
            body.Freeze();air.Freeze();
            lane.Children.Add(new Path{Data=body,Stroke=BrushFor("Subtle"),StrokeThickness=1.35,Opacity=.8,IsHitTestVisible=false});
            lane.Children.Add(new Path{Data=air,Stroke=BrushFor("Accent"),StrokeThickness=1.6,IsHitTestVisible=false});
            if(!overview){
                foreach(int i in entries)Guide(i*.02,true);
                foreach(int i in releases)Guide(i*.02,false);
            }
        }
        for(int i=0;i<score.Words.Length;i++){
            var word=score.Words[i];
            if(word.End<=left||word.Start>=left+length)continue;
            double x=LaneX(word.Start),end=LaneX(word.End);
            double x1=Math.Max(0,x),x2=Math.Min(width,end),w=Math.Max(1,x2-x1-1);
            bool active=wordId==i,small=overview||end-x<24;
            string key=LyricStage.SingerKey(word.Role);
            var block=new Border{Tag=i,Width=w,Height=23,CornerRadius=new CornerRadius(small?2:5),
                BorderThickness=new Thickness(active?1:0,active?1:0,active?1:0,small?0:2),
                Cursor=small?Cursors.Hand:Cursors.SizeAll,ClipToBounds=true,
                ToolTip=word.Text+"   "+FineTime(word.Start)+" – "+FineTime(word.End)+"\n"+
                    (small?"Click to zoom in":"Drag to move · Drag either edge to resize · Hold Shift to skip snapping")};
            block.SetResourceReference(Border.BackgroundProperty,key+(active?38:small?60:15));
            block.SetResourceReference(Border.BorderBrushProperty,key);
            if(w>=Math.Min(55,9+word.Text.Length*7))block.Child=new TextBlock{Text=word.Text,FontWeight=FontWeights.SemiBold,FontSize=13,
                HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center,FlowDirection=LyricStage.Flow(word.Text),
                IsHitTestVisible=false,TextTrimming=TextTrimming.CharacterEllipsis};
            if(block.Child!=null)((TextBlock)block.Child).SetResourceReference(TextBlock.ForegroundProperty,small?"SlText":key);
            Canvas.SetLeft(block,x1);Canvas.SetTop(block,1);lane.Children.Add(block);
            if(!overview){
                if(x>=0)BoundaryLine(x,key,active);
                if(active||i+1==score.Words.Length||score.Words[i+1].Start>word.End+.001)
                    BoundaryLine(end,key,active);
            }
        }
        laneCursor=new Line{Y1=0,Y2=height-1,Stroke=coral,StrokeThickness=1.6,IsHitTestVisible=false};
        lane.Children.Add(laneCursor);WordCursor(Have&&trackPreview==null?VideoPosition(position):trackTime);
    }
    void BoundaryLine(double x,string key,bool active){
        if(x<0||x>lane.ActualWidth)return;
        var line=new Line{X1=x,X2=x,Y1=23,Y2=lane.ActualHeight-2,Opacity=active?1:.47,
            StrokeThickness=active?2:1,IsHitTestVisible=false};
        line.SetResourceReference(Line.StrokeProperty,key);lane.Children.Add(line);
    }
    void Guide(double t,bool attack){
        double x=LaneX(t);if(x<0||x>lane.ActualWidth)return;
        var line=new Line{X1=x,X2=x,Y1=attack?26:lane.ActualHeight-9,Y2=attack?35:lane.ActualHeight-1,
            StrokeThickness=2,IsHitTestVisible=false};
        line.SetResourceReference(Line.StrokeProperty,attack?"SlAccentText":"SlSecond");lane.Children.Add(line);
    }
    int wordId=-1,wordEdge;
    bool wordPan,lastLaneVisible,lastLaneTake;
    double downX,panLeft;
    Arrangement pendingWords;
    PartRequest dragRequest;
    int HitEdge(int id,double x){
        var word=recordParts.Score.Words[id];
        double a=LaneX(word.Start),b=LaneX(word.End);
        return b-a<24||LaneLength>lane.ActualWidth/22?2:x-a<6?-1:b-x<7?1:0;
    }
    void StartWord(object sender,MouseButtonEventArgs e){
        if(!WordsVisible||Locked||ToolsOpen||lane.IsMouseCaptured)return;
        e.Handled=true;lane.Focus();
        double x=e.GetPosition(lane).X;
        var block=e.OriginalSource as Border;
        if(block==null||!(block.Tag is int)){
            if(Have)ClickWave(LaneTime(x)-VideoPosition(0));else SeekTrack(LaneTime(x),false);
            return;
        }
        int id=(int)block.Tag;
        if(id<0||id>=recordParts.Score.Words.Length)return;
        var word=recordParts.Score.Words[id];int edge=HitEdge(id,x);
        if(play!=null)position=play.Seconds;
        StopPlaying();pausedTake=Have;Refresh();
        if(edge==2||e.ClickCount==2){
            double span=Math.Min(Have?seconds:TrackSeconds,Math.Max(.12,Math.Min(5,(word.End-word.Start)*7)));
            if(Have)Seek(word.Start-VideoPosition(0),false);else SeekTrack(word.Start,false);
            SetWordsView((word.Start+word.End-span)*.5,span);
            return;
        }
        if(!lane.CaptureMouse())return;
        wordId=id;wordEdge=edge;downX=x;dragRequest=recordParts;
        lane.Cursor=edge==0?Cursors.SizeAll:Cursors.SizeWE;
    }
    internal static double SnapTime(double t,List<int> guides,double tolerance){
        int i=guides.BinarySearch((int)Math.Round(t*50));
        if(i<0)i=~i;
        double nearest=t;
        for(int j=Math.Max(0,i-1);j<=Math.Min(i+1,guides.Count-1);j++){
            double diff=Math.Abs(guides[j]*.02-t);
            if(diff<=tolerance){nearest=guides[j]*.02;tolerance=diff;}
        }
        return nearest;
    }
    void MoveWord(object sender,MouseEventArgs e){
        if(!WordsVisible||Locked||ToolsOpen)return;
        double x=e.GetPosition(lane).X;
        if(wordPan){SetWordsView(panLeft+(downX-x)*LaneLength/Math.Max(1,lane.ActualWidth),LaneLength);return;}
        if(wordId<0){
            var block=e.OriginalSource as Border;
            if(block!=null&&block.Tag is int){
                int action=HitEdge((int)block.Tag,x);
                block.Cursor=action==2?Cursors.Hand:action==0?Cursors.SizeAll:Cursors.SizeWE;
            }
            return;
        }
        PreviewMove(x,(Keyboard.Modifiers&ModifierKeys.Shift)!=0);
    }
    void PreviewMove(double x,bool free){
        if(wordId<0||recordParts!=dragRequest)return;
        var original=dragRequest.Score;var old=original.Words[wordId];
        double scale=LaneLength/Math.Max(1,lane.ActualWidth);
        double delta=Math.Round((x-downX)*scale,3);
        double edge=wordEdge==1?old.End:old.Start;
        double snap=free?0:SnapTime(edge+delta,wordEdge==1?releases:entries,Math.Min(.045,scale*7))-(edge+delta);
        var candidate=original.Copy();
        if(Math.Abs(x-downX)<1.5||!WordTiming.Move(candidate,wordId,wordEdge,delta+snap,recordParts.Song.Duration)){
            pendingWords=null;PaintLane();Label("WaveInfo").Text="";return;
        }
        pendingWords=candidate;PaintLane();
        var moved=candidate.Words[wordId];
        var actual=wordEdge==1?moved.End:moved.Start;
        Label("WaveHelp").Visibility=Visibility.Collapsed;
        Label("WaveInfo").Text=FineTime(actual)+"  "+((actual-edge)*1000).ToString("+0;-0;0")+" ms"+
            (Math.Abs(snap)>.00001&&Math.Abs(actual-edge-delta-snap)<.00001?" · snap":"");
        recordDisplay.Paint(actual);
    }
    async void FinishWord(object sender,MouseButtonEventArgs e){
        if(wordId<0)return;
        e.Handled=true;
        int id=wordId,edge=wordEdge;
        bool valid=WordsVisible&&!Locked&&!ToolsOpen&&recordParts==dragRequest;
        if(valid)PreviewMove(e.GetPosition(lane).X,(Keyboard.Modifiers&ModifierKeys.Shift)!=0);
        var update=pendingWords;
        lane.ReleaseMouseCapture();
        if(!valid)return;
        if(update==null){
            double start=recordParts.Score.Words[id].Start;
            if(Have)Seek(start-VideoPosition(0),false);else SeekTrack(start,false);
            UpdateEditor();return;
        }
        await CommitTiming(update,false,edge==1?update.Words[id].End:update.Words[id].Start);
    }
    async Task CommitTiming(Arrangement update,bool undo,double cue){
        if(recordParts==null||Locked||ToolsOpen)return;
        var prior=recordParts;
        int wanted=selected;
        double left=LaneLeft,span=viewSpan;
        bool stored=false;
        Working("Saving word timing");
        try{
            // Build new plans and gates from the new timing, never reuse a
            // cached microphone gate or plan from the previous arrangement.
            var next=new PartRequest{Score=update,Audio=prior.Audio,Song=prior.Song,File=prior.File,
                Mode=prior.Mode,FinalMode=prior.FinalMode};
            var monitor=back;var output=MixMusic;
            if(next.Mode==0||next.FinalMode==0){
                await Task.Run(()=>{
                    if(next.Mode==0)monitor=next.Render(sessionKey);
                    if(next.FinalMode==0)output=next.Mode==0?monitor:next.FinalAudio(sessionKey,monitor);
                });
            }
            if(recordParts!=prior)return;
            if(livePane!=null&&SongKey.SameFile(livePane.CurrentFile,prior.File))
                next.Revision=livePane.StoreTiming(prior,update);
            else WordTiming.Store(PartBook.Read(prior.Song,prior.File),prior.Score,update);
            stored=true;
            Singlight.OnsetNet.Edited(prior.Song,prior.Audio,update,prior.Score);
            if(undo)wordHistory.RemoveAt(wordHistory.Count-1);
            else{
                wordHistory.Add(prior.Score);
                if(wordHistory.Count>50)wordHistory.RemoveAt(0);
            }
            undoScore=update;
            recordParts=next;back=monitor;finalAudio=output;
            recordDisplay.Reset(update,next.Mode);
            if(Have){
                if(next.FinalMode==0||Get<CheckBox>("MuteBetweenLyrics").IsChecked==true){
                    ClearSmart();dirty=true;saved[1]=saved[2]=false;
                    await Render();
                    if(selected!=wanted&&Samples(wanted)!=null)Choose(wanted);
                }
                viewSpan=span;viewStart=WordTiming.Limit(left-VideoPosition(0),0,Math.Max(0,seconds-SpanSeconds));
                position=WordTiming.Limit(cue-VideoPosition(0),0,seconds);pausedTake=true;
                RedrawWave();ShowPosition();
            }else trackTime=WordTiming.Limit(cue,0,TrackSeconds);
            Say(undo?"Word timing restored.":"Timing saved in Live lyrics. Your original recording is unchanged.");
        }catch(Exception ex){
            CrashReports.Log("Word timing",ex);
            Say((stored?"Timing saved. Rebuild the mix before listening. ":"Timing was not saved. ")+ex.Message);
        }finally{busy=false;Refresh();}
    }
 }
}

