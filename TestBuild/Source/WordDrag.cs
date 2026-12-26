using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VoiceRoom {
 internal sealed partial class LiveLyricsPane {
    Rect[] dragWords;
    int dragStart;
    bool draggingRange,dragExtend;
    Point dragOrigin;
    void WordMenu(object sender,MouseButtonEventArgs e){
        if(!shown||!CanStyle||dragging)return;
        var chip=(FrameworkElement)sender;
        int id=(int)chip.Tag;
        if(id<0||id>=chips.Count||chips[id]!=chip)return;
        e.Handled=true;
        UI<StackPanel>("Rows").Focus();
        if(id<L||id>R)Select(id,id);
        var menu=DeletionMenu(id);
        menu.PlacementTarget=chip;
        menu.Placement=System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen=true;
    }
    ContextMenu DeletionMenu(int id){
        var song=A;
        var menu=new ContextMenu{FontFamily=Win.FontFamily,FontSize=14,Template=(ControlTemplate)Win.Resources["ProjectMenu"]};
        Action<string,int,int> add=(label,first,last)=>{
            var item=new MenuItem{Header=label,Template=(ControlTemplate)Win.Resources["ProjectDelete"],
                Foreground=StudioColors.Get("Danger"),IsEnabled=last-first+1<song.Words.Length};
            item.Click+=delegate{
                if(!shown||!CanStyle||A!=song)return;
                var copy=song.Copy();
                if(!copy.DeleteWords(first,last))return;
                Remember();book.Active=copy;anchor=tip=-1;
                RefreshParts();Change(true);
                if(!dirty)Status("Lyrics removed. Press Ctrl+Z to undo.");
            };
            menu.Items.Add(item);
        };
        if(L>=0&&L<R&&L<=id&&id<=R)add("Delete selected words",L,R);
        else add("Delete word",id,id);
        int start=id,end=id;
        while(start>0&&!song.StartsLine(start))start--;
        while(end+1<song.Words.Length&&!song.StartsLine(end+1))end++;
        if(start!=end&&(start!=L||end!=R))add("Delete line",start,end);
        return menu;
    }
    void InitDrag(){
        var rows=UI<StackPanel>("Rows");
        var viewport=UI<ScrollViewer>("Scroll");
        viewport.PreviewMouseLeftButtonDown+=(sender,e)=>{
            if(!shown||inTake||book==null||chips.Count==0)return;
            var at=e.GetPosition(rows);
            var item=e.OriginalSource as DependencyObject;
            int id=-1;
            while(item!=null&&item!=rows&&item!=viewport){
                if(item is System.Windows.Controls.Primitives.ScrollBar)return;
                var element=item as FrameworkElement;
                if(element!=null){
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
            if(!rows.CaptureMouse())return;
            BeginWords(id,at,rects,Keyboard.Modifiers==ModifierKeys.Shift);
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
        rows.UpdateLayout();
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
    void BeginWords(int id,Point at,Rect[] rects,bool extend){
        extend=extend&&anchor>=0;
        dragging=true;timer.Start();draggingRange=false;dragExtend=extend;
        dragOrigin=at;dragWords=rects;
        if(id<0){
            // A click in whitespace clears the range. Only a drag selects the nearest word.
            dragStart=extend?anchor:Closest(rects,at);
            ClearSelection();
            return;
        }
        dragStart=extend?anchor:id;
        Select(dragStart,id);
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
        bool single=dragging&&!draggingRange&&!dragExtend;
        EndDrag();
        if(!single||L<0||inTake||!shown||book==null)return;
        Seek(A.Words[L].Start,speaker!=null||followingRecord);
    }
    void EndDrag(){
        dragging=false;if(speaker==null)timer.Stop();dragWords=null;
        var rows=UI<StackPanel>("Rows");
        if(rows.IsMouseCaptured)rows.ReleaseMouseCapture();
    }
 }
}
