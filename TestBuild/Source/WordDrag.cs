using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VoiceRoom {
 internal sealed partial class LiveLyricsPane {
    sealed class WordTarget {
        internal int First,Last;internal bool Section;
        internal WordTarget(int first,int last,bool section){First=first;Last=last;Section=section;}
    }
    Rect[] dragWords;
    int dragStart;
    bool draggingRange,dragExtend;
    WordTarget dragTarget;
    Point dragOrigin;
    void InitDrag(){
        var rows=UI<StackPanel>("Rows");
        rows.PreviewMouseLeftButtonDown+=(sender,e)=>{
            if(!shown||inTake||book==null||chips.Count==0)return;
            var at=e.GetPosition(rows);
            var item=e.OriginalSource as DependencyObject;
            WordTarget target=null;
            int id=-1;
            while(item!=null&&item!=rows){
                var element=item as FrameworkElement;
                if(element!=null){
                    target=element.Tag as WordTarget;
                    if(target!=null)break;
                    if(element.Tag is int){id=(int)element.Tag;break;}
                }
                item=item is Visual?VisualTreeHelper.GetParent(item):null;
            }
            rows.Focus();e.Handled=true;
            if(e.ClickCount==2&&id>=0){
                EndDrag();Select(id,id);
                try{Edit();}catch(Exception ex){Status(ex.Message);}
                return;
            }
            var rects=WordBounds(rows);
            if(rects==null)return;
            if(id<0)id=target==null?Closest(rects,at):target.First;
            if(!Mouse.Capture(rows,CaptureMode.SubTree))return;
            BeginWords(id,at,rects,target,Keyboard.Modifiers==ModifierKeys.Shift);
        };
        rows.PreviewMouseMove+=(sender,e)=>{
            if(!dragging)return;
            if(e.LeftButton!=MouseButtonState.Pressed){EndDrag();return;}
            MoveWords(e.GetPosition(rows));e.Handled=true;
        };
        rows.PreviewMouseLeftButtonUp+=(sender,e)=>{
            if(!dragging)return;
            e.Handled=true;
            MoveWords(e.GetPosition(rows));
            FinishWords();
        };
        rows.LostMouseCapture+=delegate{if(!rows.IsMouseCaptured)EndDrag();};
        timer.Tick+=delegate{
            if(!dragging||!draggingRange)return;
            if(Mouse.LeftButton!=MouseButtonState.Pressed){EndDrag();return;}
            var scroll=UI<ScrollViewer>("Scroll");
            double y=Mouse.GetPosition(scroll).Y;
            double step=y<20?y-20:y>scroll.ActualHeight-20?y-scroll.ActualHeight+20:0;
            if(step==0)return;
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset+Math.Max(-38,Math.Min(38,step)));
            MoveWords(Mouse.GetPosition(rows));
        };
    }
    // Keep rectangles in content coordinates. Scrolling moves the pointer
    // relative to these rectangles, including when it passes a blank margin.
    Rect[] WordBounds(StackPanel rows){
        if(!rows.IsArrangeValid)rows.UpdateLayout();
        var result=new Rect[chips.Count];
        for(int i=0;i<chips.Count;i++){
            var chip=chips[i];
            if(!chip.IsLoaded||!chip.IsArrangeValid||!rows.IsAncestorOf(chip))return null;
            result[i]=chip.TransformToAncestor(rows).TransformBounds(new Rect(chip.RenderSize));
        }
        return result;
    }
    static int Closest(Rect[] bounds,Point p){
        // Choose the nearest visual row first, then its nearest word. This
        // handles wrapped lines and right-to-left word order without guessing.
        int id=0;double bestY=double.MaxValue,bestX=double.MaxValue;
        for(int i=0;i<bounds.Length;i++){
            var r=bounds[i];
            double y=Math.Max(0,Math.Max(r.Top-p.Y,p.Y-r.Bottom));
            if(y>bestY)continue;
            double x=Math.Max(0,Math.Max(r.Left-p.X,p.X-r.Right));
            if(y<bestY||x<bestX){bestY=y;bestX=x;id=i;}
            if(x==0&&y==0)break;
        }
        return id;
    }
    void BeginWords(int id,Point at,Rect[] rects,WordTarget target,bool extend){
        dragging=true;timer.Start();draggingRange=false;dragExtend=extend;
        dragOrigin=at;dragWords=rects;dragTarget=target;
        dragStart=extend?anchor:id;
        int last=id;
        if(target!=null&&(!extend||id>=anchor)){
            last=target.Last;
            if(target.Section)while(last+1<A.Words.Length&&!A.Words[last+1].BreakBefore&&
                A.Words[last+1].Section==A.Words[id].Section&&A.Words[last+1].Label()==A.Words[id].Label())last++;
        }
        Select(dragStart,last);
    }
    void MoveWords(Point at){
        if(!dragging||dragWords==null)return;
        if(!draggingRange&&Math.Abs(at.X-dragOrigin.X)<SystemParameters.MinimumHorizontalDragDistance&&
           Math.Abs(at.Y-dragOrigin.Y)<SystemParameters.MinimumVerticalDragDistance)return;
        draggingRange=true;
        int id=Closest(dragWords,at);
        if(id!=tip||anchor!=dragStart)Select(dragStart,id);
    }
    void FinishWords(){
        var target=dragTarget;
        bool single=dragging&&!draggingRange&&!dragExtend;
        EndDrag();
        if(!single||inTake||!shown||book==null)return;
        if(target==null)Seek(A.Words[L].Start,speaker!=null);
        else if(!target.Section)Seek(Math.Max(0,A.Words[target.First].Start-.16),true);
    }
    void EndDrag(){
        dragging=false;if(speaker==null)timer.Stop();dragWords=null;dragTarget=null;
        var rows=UI<StackPanel>("Rows");
        if(rows.IsMouseCaptured)rows.ReleaseMouseCapture();
    }
 }
}
