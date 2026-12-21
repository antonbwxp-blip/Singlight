using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Documents;

namespace VoiceRoom {
 internal sealed partial class LyricStage:Border {
    internal static Brush Ink(string color){
        var paint=(SolidColorBrush)new BrushConverter().ConvertFromString(color);paint.Freeze();return paint;
    }
    internal static readonly Brush[] ColorsByRole=Enumerable.Range(0,5).Select(i=>(Brush)StudioColors.Get("Part"+i)).ToArray();
    static readonly Brush[] darkRoles={Ink("#BFCCFF"),Ink("#D2B3FF"),Ink("#95CDFF"),Ink("#BEC1CF"),Ink("#FFD397")};
    Brush RoleInk(PartRole r){return (score.Color==0?ColorsByRole:darkRoles)[(int)r];}
    internal void ThemeChanged(){if(score!=null){Reset(score);Paint(lastTime);}}
    internal static readonly string[] Fonts={"Segoe UI","Georgia","Trebuchet MS","Arial"};
    static readonly Brush White=Ink("#F8FAFF");
    sealed class Cue:TextBlock {
        readonly DropShadowEffect halo=new DropShadowEffect{ShadowDepth=0};
        internal readonly TextBlock Count=new TextBlock{
            FontWeight=FontWeights.ExtraBold,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
        double[] entries=new double[0];
        int displayed;
        internal void Prepare(Arrangement song,PartRole role,bool enabled){
            Count.Visibility=Visibility.Collapsed;displayed=0;
            // Only count into a new turn or a real rest, never every word.
            var words=song.Words;
            entries=enabled?words.Where((w,i)=>Arrangement.RoleFor(w.Role)==role&&
                (i==0||Arrangement.RoleFor(words[i-1].Role)!=role||w.Start-words[i-1].End>=2))
                .Select(w=>w.Start).ToArray():new double[0];
        }
        internal void Countdown(double time,bool singing){
            int n=0;
            if(!singing){
                int i=Array.BinarySearch(entries,time);
                i=i<0?~i:i+1;
                if(i<entries.Length&&entries[i]-time<=8)n=(int)Math.Ceiling(entries[i]-time);
            }
            if(n==displayed)return;
            displayed=n;
            Count.Text=n>0?n.ToString():"";
            Count.Opacity=1;
            Count.Visibility=n>0?Visibility.Visible:Visibility.Collapsed;
        }
        internal Cue(){
            FontWeight=FontWeights.Bold;
            TextAlignment=TextAlignment.Center;
            HorizontalAlignment=HorizontalAlignment.Center;
            VerticalAlignment=VerticalAlignment.Center;
            IsHitTestVisible=false;
            Effect=halo;
        }
        // A separate wash adds light around the words without blurring the glyphs.
        internal readonly Border Aura=new Border{IsHitTestVisible=false,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        double intensity;
        internal void Tint(Brush color,bool lightTheme){
            intensity=lightTheme?.48:1;
            var tint=((SolidColorBrush)color).Color;
            var wash=new RadialGradientBrush();
            wash.GradientStops.Add(new GradientStop(Color.FromArgb(lightTheme?(byte)54:(byte)94,tint.R,tint.G,tint.B),0));
            wash.GradientStops.Add(new GradientStop(Color.FromArgb(lightTheme?(byte)30:(byte)55,tint.R,tint.G,tint.B),.48));
            wash.GradientStops.Add(new GradientStop(Color.FromArgb(0,tint.R,tint.G,tint.B),1));
            wash.Freeze();Aura.Background=wash;
            SetCountColor(color,lightTheme);
            Foreground=color;halo.Color=tint;
        }
        internal void SetCountColor(Brush color,bool paper){
            Count.Foreground=color;
            Count.Effect=new DropShadowEffect{ShadowDepth=0,Color=((SolidColorBrush)color).Color,
                BlurRadius=Count.FontSize*.42,Opacity=paper?.28:.85};
        }
        internal void Light(double amount){
            if(Aura.Opacity==amount&&Opacity==.46+.54*amount&&halo.Opacity==intensity*amount)return;
            Opacity=.46+.54*amount;
            Aura.Opacity=amount;
            halo.Opacity=intensity*amount;
        }
        internal void Fit(string label,double size){
            Text=label;FontSize=size;halo.BlurRadius=Math.Min(31,size*.52);
            Count.FontSize=size*1.75;
            if(Count.Effect!=null)((DropShadowEffect)Count.Effect).BlurRadius=Count.FontSize*.42;
            Count.RenderTransform=new TranslateTransform(0,(label.Contains("\n")?2.65:1.95)*size);
            Aura.Height=size*3.7;
            Aura.Width=size*(label.Contains("\n")?6:10.8);
        }
    }
    readonly Grid band=new Grid{VerticalAlignment=VerticalAlignment.Top,IsHitTestVisible=false};
    readonly Cue mine=new Cue(),second=new Cue(),solo=new Cue();
    readonly StackPanel lyricBlock=new StackPanel{Width=WidthUnits};
    readonly Grid countSlot=new Grid{Height=62,IsHitTestVisible=false};
    bool duet;
    // Use audio time, including on seeks. Bridge short breaths without
    // pulsing between words. Longer pauses leave both singers dim.
    static double Fade(double x){
        x=Math.Max(0,Math.Min(1,x));return x*x*(3-2*x);
    }
    void Illuminate(int id,double time){
        if(!duet){
            var word=score.Words[id];
            solo.Countdown(time,time>=word.Start&&time<word.End);
            return;
        }
        var words=score.Words;
        var w=words[id];
        var prev=id>0?words[id-1]:null;
        var next=id+1<words.Length?words[id+1]:null;
        // Hold the last singer until the next phrase, including across
        // changes of singer. Only longer gaps count as instrumental.
        const double phraseGap=5,hold=1.5,release=.45;
        double a=0,b=0;
        bool me=Arrangement.RoleFor(w.Role)==PartRole.Me;
        bool singing=time>=w.Start&&time<w.End;
        mine.Countdown(time,singing&&me);
        second.Countdown(time,singing&&!me);
        double attack=Math.Min(.12,(w.End-w.Start)*.45);
        if(prev!=null&&w.Start-prev.End<=phraseGap){
            bool same=Arrangement.RoleFor(prev.Role)==Arrangement.RoleFor(w.Role);
            a=same?1:Fade((time-w.Start+attack*.5)/Math.Max(.001,attack));
            b=1-a;
        }else{
            a=Fade((time-w.Start+attack*.5)/Math.Max(.001,attack));
            if(prev!=null&&time<w.Start&&time<prev.End+hold+release){
                double tail=1-Fade((time-prev.End-hold)/release);
                if(Arrangement.RoleFor(prev.Role)==Arrangement.RoleFor(w.Role))a=tail;else b=tail;
            }
        }
        if(next!=null&&next.Start-w.End<=phraseGap&&Arrangement.RoleFor(next.Role)!=Arrangement.RoleFor(w.Role)){
            double span=Math.Min(.12,(next.End-next.Start)*.45);
            double incoming=Fade((time-next.Start+span*.5)/Math.Max(.001,span));
            if(incoming>0){b=incoming;a=1-b;}
        }
        if(time>=w.End)a=1-Fade((time-w.End)/.14);
        mine.Light(me?a:b);second.Light(me?b:a);
    }
    // Keep the record and singer cues stationary. Four rows cover the outgoing
    // line, the completed line, the current line and the next preview.
    const double WidthUnits=646;
    // The canvas sets the resting layout. Only the outer stage clips motion.
    readonly Canvas lyrics=new Canvas{Width=WidthUnits,Height=180,IsHitTestVisible=false};
    double stageBottom=180,artworkEdge=0,outro;
    bool Animating{get{return progress<1||outro>0&&outro<1;}}
    sealed class Row {
        internal int First,Last;
        internal Run[] Words;
        internal readonly MatrixTransform Transform=new MatrixTransform();
        internal readonly TextBlock Line=new TextBlock{FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Center};
        internal double Zoom;
        internal void Position(double y,double zoom,double opacity){
            double z=zoom*Zoom;
            Transform.Matrix=new Matrix(z,0,0,z,(WidthUnits-Line.DesiredSize.Width*z)/2,y-Line.DesiredSize.Height*z/2);
            // Ease out the final few pixels before tiny glyphs alias into a dash.
            Line.Opacity=opacity*Fade(zoom/.135);
        }
    }
    Row leaving,finished,active,coming;
    internal static FontFamily Face(int index){return new FontFamily(Fonts[Math.Max(0,Math.Min(Fonts.Length-1,index))]);}
    FontFamily family;
    double progress=-1;
    DropShadowEffect glowEffect;
    readonly LinearGradientBrush bg=new LinearGradientBrush();
    readonly Viewbox holder=new Viewbox{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.Both};
    readonly Grid body=new Grid();
    internal bool LiveControls;
    readonly TranslateTransform recordOffset=new TranslateTransform();
    readonly SpinningRecord cover=new SpinningRecord{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top};
    readonly LinearGradientBrush sweep=new LinearGradientBrush();
    readonly GradientStop sung=new GradientStop(),pending=new GradientStop();
    double lastTime;
    Arrangement score;int previous=-1;
    Run[] runs;int left,right;
    internal static FlowDirection Flow(string line){return Regex.IsMatch(line??"",@"^[^\p{L}]*[\u0590-\u08FF]")?FlowDirection.RightToLeft:FlowDirection.LeftToRight;}
    public LyricStage(){
        CornerRadius=new CornerRadius(14);
        // Reserve the solo count-in even while hidden so the lyrics never jump.
        solo.Count.FontSize=46;
        solo.Count.FontWeight=FontWeights.ExtraBold;
        countSlot.Children.Add(solo.Count);
        lyricBlock.Children.Add(countSlot);lyricBlock.Children.Add(lyrics);
        holder.Child=lyricBlock;Background=bg;
        body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        body.RowDefinitions.Add(new RowDefinition());
        band.ColumnDefinitions.Add(new ColumnDefinition());
        band.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        band.ColumnDefinitions.Add(new ColumnDefinition());
        band.RenderTransform=recordOffset;
        Grid.SetColumn(cover,1);Grid.SetColumn(second,2);
        Grid.SetColumn(second.Aura,2);
        band.Children.Add(mine.Aura);band.Children.Add(second.Aura);
        Grid.SetColumn(second.Count,2);
        band.Children.Add(mine.Count);band.Children.Add(second.Count);
        band.Children.Add(mine);band.Children.Add(cover);band.Children.Add(second);
        body.Children.Add(band);Grid.SetRow(holder,1);body.Children.Add(holder);Child=body;
        holder.Margin=new Thickness(14,0,14,0);
        sweep.GradientStops.Add(sung);sweep.GradientStops.Add(pending);
        RenderOptions.SetBitmapScalingMode(cover,BitmapScalingMode.HighQuality);
        SizeChanged+=delegate{Place();};
        Unloaded+=delegate{StopMotion();};
    }
    internal void Artwork(Singlight.Project song){
        ImageBrush artwork=null;
        // The image is optional. Decode once per song and release the file
        // before playback so the project can still be moved or removed.
        try{
            string path=song.PathFor("Cover.png");
            if(File.Exists(path))using(var stream=File.OpenRead(path)){
                var image=new BitmapImage();
                image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;
                image.DecodePixelWidth=640;image.EndInit();image.Freeze();
                var brush=new ImageBrush(image){Stretch=Stretch.UniformToFill};brush.Freeze();
                artwork=brush;
            }
        }catch(Exception ex){
            if(ex is OutOfMemoryException||ex is AccessViolationException)throw;
        }
        cover.SetPicture(artwork);
        Place();
    }
    protected override Size ArrangeOverride(Size finalSize){
        Size result=base.ArrangeOverride(finalSize);
        if(score!=null&&band.Visibility==Visibility.Visible&&cover.RenderSize.Height>0){
            // Measure the lyric block after the Viewbox has scaled and centered
            // the text. Moving only the drawing keeps the lyric layout unchanged.
            double cue=lyricBlock.TranslatePoint(new Point(),body).Y;
            double diameter=cover.RenderSize.Height;
            double center=band.Margin.Top+diameter/2;
            double safeTop=LiveControls&&body.RenderSize.Width<1050?57:0;
            // The outer tips of the spectrum can reach 62% of the diameter.
            double target=Math.Max(safeTop+diameter*.62,cue*.5);
            recordOffset.Y=target-center;
        }
        // Convert the visible limits to lyric coordinates after layout.
        // The Viewbox may leave considerable space above and below the text.
        if(score!=null&&body.ActualHeight>0&&lyrics.ActualHeight>0){
            double origin=lyrics.TranslatePoint(new Point(),body).Y;
            double unit=(lyrics.TranslatePoint(new Point(0,180),body).Y-origin)/180;
            if(unit>.0001){
                double bottom=(body.ActualHeight-origin)/unit;
                double rim=band.Visibility==Visibility.Visible?
                    cover.TranslatePoint(new Point(0,cover.ActualHeight*1.10),body).Y:origin;
                double edge=Math.Min(0,(rim-origin)/unit);
                if(bottom!=stageBottom||edge!=artworkEdge){
                    stageBottom=bottom;artworkEdge=edge;
                    if(active!=null&&progress>=0)PositionRows();
                }
            }
        }
        return result;
    }
    void Place(){
        if(score==null)return;
        double w=ActualWidth,h=ActualHeight;
        body.Clip=new RectangleGeometry(new Rect(0,0,w,h),14,14);
        // Leave the upper-right controls clear in a narrow split pane.
        // On wider stages use the top margin for the spectrum itself.
        double buttons=LiveControls&&w<1050?57:8;
        double space=Math.Max(0,h-buttons);
        double side=Math.Floor(Math.Min(w*.56,Math.Min(h*.395,space*.46)));
        double slack=Math.Max(0,space-side*1.32-w*.33);
        double shift=(score.Height-50)*Math.Max(0,h-150)/100;
        double top=buttons+side*.137+slack*.34+Math.Max(0,shift);
        double gap=Math.Max(12,side*.14)+slack*.09;
        double bottom=Math.Max(6,h*.014)+slack*.57+Math.Max(0,-shift);
        double limit=Math.Max(0,(h-top-gap-bottom)*.53);
        side=Math.Floor(Math.Min(side,limit));
        band.Visibility=side>=62?Visibility.Visible:Visibility.Collapsed;
        band.Margin=new Thickness(0,top,0,gap);
        band.Height=side;
        cover.Width=cover.Height=side;
        // Reserve the spectrum tips on both sides, then center each cue
        // in the remaining space. The labels share one font size.
        double pad=Math.Ceiling(side*.13);
        cover.Margin=new Thickness(pad,0,pad,0);
        double width=Math.Max(1,(w-side-2*pad)*.5-16);
        mine.Aura.MaxWidth=second.Aura.MaxWidth=width+15;
        bool split=width<95;
        double font=Math.Max(1,Math.Min(Math.Max(15,side*.105*Math.Sqrt(scale)),width/(split?4:7.6)));
        mine.Fit(split?"Your\nturn":"Your turn",font);
        second.Fit(split?"Second\nsinger":"Second singer",font);
        holder.Margin=new Thickness(14,side>=62?0:buttons,14,bottom);
    }
    double scale=1;
    internal int DisplayPercent{get{return (int)Math.Round(scale*100);}}
    internal void SetScale(int percent){
        scale=Math.Max(.50,Math.Min(1.8,percent*.01));
        if(score!=null){Reset(score);Paint(lastTime);}
    }
    internal void Reset(Arrangement a){
        StopMotion();
        score=a;previous=-1;runs=null;
        family=Face(a.Font);
        duet=a.Words.Any(w=>Arrangement.RoleFor(w.Role)==PartRole.Me)&&
             a.Words.Any(w=>Arrangement.RoleFor(w.Role)==PartRole.Backing);
        mine.Prepare(a,PartRole.Me,duet);second.Prepare(a,PartRole.Backing,duet);
        countSlot.Visibility=duet?Visibility.Collapsed:Visibility.Visible;
        var only=a.Words.Length>0?Arrangement.RoleFor(a.Words[0].Role):PartRole.Me;
        solo.Prepare(a,only,!duet);

        mine.Aura.Visibility=second.Aura.Visibility=mine.Visibility=second.Visibility=duet?Visibility.Visible:Visibility.Collapsed;
        bool paper=a.Color==0&&StudioColors.Get("Panel").Color.R>145;
        solo.SetCountColor(RoleInk(only),paper);
        mine.Tint(RoleInk(PartRole.Me),paper);second.Tint(RoleInk(PartRole.Backing),paper);
        mine.Light(0);second.Light(0);
        bool themed=a.Color==0;
        var glow=themed?StudioColors.Get("Accent").Color:Colors.Lavender;
        cover.Palette(glow,themed?StudioColors.Get("Second").Color:Color.FromRgb(105,236,225),paper);
        glowEffect=a.Glow?new DropShadowEffect{Color=glow,Opacity=themed?.2:.32,ShadowDepth=0,BlurRadius=16}:null;
        if(glowEffect!=null)glowEffect.Freeze();
        lyrics.Children.Clear();leaving=finished=active=coming=null;
        string[] shades=new[]{"","4C2B42 302237 654738","1B3146 182031 244466","1A1B27 1C1E29 151620","244E50 202A43 453568"}[Math.Max(0,Math.Min(4,a.Color))].Split(' ');
        string[] palette={"AccentWash","Panel","SecondWash"};
        bg.GradientStops.Clear();
        for(int i=0;i<3;i++)bg.GradientStops.Add(new GradientStop(themed?StudioColors.Get(palette[i]).Color:(Color)ColorConverter.ConvertFromString("#"+shades[i]),i*.5));
        Place();
    }
    int StartOf(int word){
        while(word>0&&!score.StartsLine(word))word--;
        return word;
    }
    Row MakeRow(int first,bool complete){
        var words=score.Words;
        if(first<0||first>=words.Length)return null;
        int last=first;
        while(last+1<words.Length&&!score.StartsLine(last+1))last++;
        var row=new Row{First=first,Last=last,Words=new Run[last-first+1]};
        var line=row.Line;
        line.FontSize=Math.Max(12,Math.Min(130,score.Size*scale));
        if(LiveControls)line.FontWeight=FontWeights.Normal;
        // Let glyphs move through fractional pixels while the line grows.
        TextOptions.SetTextHintingMode(line,TextHintingMode.Animated);
        line.FontFamily=family;line.FlowDirection=Flow(words[first].Text);
        line.Foreground=score.Color==0?StudioColors.Get("Text"):White;
        for(int i=first;i<=last;i++){
            var word=new Run(words[i].Text);
            if(complete)word.Foreground=RoleInk(words[i].Role);
            row.Words[i-first]=word;line.Inlines.Add(word);
            if(i<last)line.Inlines.Add(new Run(" "));
        }
        line.RenderTransform=row.Transform;
        lyrics.Children.Add(line);
        var free=new Size(double.PositiveInfinity,double.PositiveInfinity);
        line.Measure(free);
        // Preserve the chosen size for short phrases. Very long lines
        // wrap as a unit so a word never moves when its color changes.
        if(line.DesiredSize.Width>WidthUnits*1.32){
            line.MaxWidth=Math.Max(WidthUnits,line.DesiredSize.Width*.58);
            line.TextWrapping=TextWrapping.Wrap;
            line.Measure(free);
        }
        row.Zoom=Math.Min(1,Math.Min((WidthUnits-12)/Math.Max(1,line.DesiredSize.Width),74/Math.Max(1,line.DesiredSize.Height)));
        return row;
    }
    void LoadRows(int word){
        StopMotion();
        left=StartOf(word);
        if(coming!=null&&coming.First==left){
            // Retain measured text, wrapping and transforms across the handoff.
            if(leaving!=null)lyrics.Children.Remove(leaving.Line);
            leaving=finished;finished=active;active=coming;
            finished.Line.Effect=null;
            for(int i=finished.First;i<=finished.Last;i++)
                finished.Words[i-finished.First].Foreground=RoleInk(score.Words[i].Role);
        }else{
            lyrics.Children.Clear();
            finished=MakeRow(StartOf(left-1),true);
            leaving=finished==null?null:MakeRow(StartOf(finished.First-1),true);
            active=MakeRow(left,false);
        }
        right=active.Last;runs=active.Words;
        coming=MakeRow(right+1,false);
        active.Line.Effect=glowEffect;
        previous=-1;progress=-1;
    }
    // Only interpolate the vertical movement. Word fill, singer cues and
    // playback position stay on the original device clock.
    Device moving;
    double clockOffset,renderTime,sampleTime,lastFrame,lastBuffer;
    readonly System.Diagnostics.Stopwatch frameClock=new System.Diagnostics.Stopwatch();
    internal void StopMotion(){
        if(moving!=null)CompositionTarget.Rendering-=RenderScroll;
        moving=null;frameClock.Reset();
    }
    void MoveRows(double seconds,Device playback){
        if(playback==null||playback.Ended||!IsVisible||(finished==null&&coming!=null)){
            StopMotion();Scroll(seconds);return;
        }
        if(moving==playback&&Math.Abs(seconds-renderTime)<.10)return;
        StopMotion();Scroll(seconds);
        if(!Animating)return;
        moving=playback;renderTime=seconds;sampleTime=playback.Seconds;
        clockOffset=seconds-sampleTime;lastFrame=lastBuffer=0;
        frameClock.Restart();
        CompositionTarget.Rendering+=RenderScroll;
    }
    void RenderScroll(object sender,EventArgs e){
        if(moving==null||moving.Ended||!IsVisible){StopMotion();return;}
        double sample=moving.Seconds;
        double elapsed=frameClock.Elapsed.TotalSeconds;
        if(sample!=sampleTime){sampleTime=sample;lastBuffer=elapsed;}
        if(elapsed-lastBuffer>.10){StopMotion();return;}
        // Move at display cadence. Correct slowly for buffer timing noise and
        // limit the prediction if the output device stops advancing.
        renderTime=NextFrame(renderTime,sample+clockOffset,elapsed-lastFrame);
        lastFrame=elapsed;
        Scroll(renderTime);
        if(!Animating)StopMotion();
    }
    static double NextFrame(double prior,double audio,double dt){
        double predicted=prior+dt;
        double error=audio-predicted;
        double drift=error>0?error:Math.Min(0,error+.020);
        double step=Math.Min(.08*dt,Math.Abs(drift)*Math.Min(1,dt*8));
        return Math.Max(prior,Math.Min(audio+.040,predicted+Math.Sign(drift)*step));
    }
    // Integrate a smooth speed ramp at each end. Speed and acceleration
    // both reach zero when a line settles, with a steady glide in between.
    internal static double Glide(double t){
        if(t<=0)return 0;
        if(t>=1)return 1;
        const double ramp=.32;
        double edge=Math.Min(t,1-t),x=edge/ramp;
        double distance=(x<1?ramp*x*x*x*(1-.5*x):edge-.5*ramp)/(1-ramp);
        return t<.5?distance:1-distance;
    }
    void Scroll(double seconds){
        double t=1;
        if(finished!=null){
            double began=score.Words[left-1].End;
            double span=Math.Min(1.28,Math.Max(.001,(score.Words[right].End-began)*.86));
            t=Glide((seconds-began)/span);
        }
        double tail=coming==null?Glide((seconds-score.Words[right].End-.18)/2.30):0;
        if(t==progress&&tail==outro)return;
        progress=t;outro=tail;
        PositionRows();
    }
    void PositionRows(){
        double t=progress;
        bool first=finished==null,second=!first&&leaving==null;
        double start=second?127:155;
        if(leaving!=null){
            // A solo count-in can occupy the path beneath the record.
            // Stop at its lower edge for the duration of that handoff.
            double gap=score.Words[left].Start-score.Words[left-1].End;
            double end=!duet&&gap>=2&&gap<=9.28?0:artworkEdge;
            leaving.Position(25+(end-25)*t,.61*(1-t),.76);
        }
        if(finished!=null){
            double from=second?62:90;
            double y=from+(25-from)*t;
            double depart=1-(1-outro)*(1-outro);
            finished.Position(y+(artworkEdge-y)*depart,(1-.39*t)*(1-depart),1-.24*t);
        }
        double focus=first?62:start+(90-start)*t;
        active.Position(focus+(artworkEdge-focus)*outro,(.68+.32*t)*(1-outro),.67+.33*t);
        if(coming!=null){
            // Begin with the entire measured row below the stage. The stage
            // clip reveals real glyphs, including wrapped and RTL previews.
            double entry=Math.Max(start+54,stageBottom+2+coming.Line.DesiredSize.Height*coming.Zoom*.34);
            coming.Position(first?127:155+(entry-155)*(1-t),.68,.67);
        }
    }
    internal void Paint(double seconds,Device playback=null){
        if(score==null)return;
        lastTime=seconds;
        cover.Update(seconds,playback==null?null:playback.Output,playback==null?0:playback.Samples);
        var all=score.Words;int id=score.At(seconds);var current=all[id];
        bg.StartPoint=new Point(.09+.09*Math.Cos(seconds*.3),.12+.12*Math.Sin(seconds*.22));
        bg.EndPoint=new Point(.9+.1*Math.Sin(seconds*.24),.9+.1*Math.Cos(seconds*.32));
        if(runs==null||id<left||id>right)LoadRows(id);
        MoveRows(seconds,playback);
        bool before=seconds<current.Start,after=seconds>=current.End;
        int state=id*3+(before?1:after?2:0);
        if(previous!=state){
            var baseInk=score.Color==0?StudioColors.Get("Text"):White;
            for(int i=left;i<=right;i++)
                runs[i-left].Foreground=i<id||after?RoleInk(all[i].Role):i==id&&!before?sweep:baseInk;
            sung.Color=((SolidColorBrush)RoleInk(current.Role)).Color;
            pending.Color=((SolidColorBrush)baseInk).Color;
            bool rtl=Flow(current.Text)==FlowDirection.RightToLeft;
            sweep.StartPoint=new Point(rtl?1:0,.5);sweep.EndPoint=new Point(rtl?0:1,.5);
            previous=state;
        }
        if(!before&&!after){
            // Only the active word changes. The audio position gives the same
            // fill on a seek, a paused frame and a continuous performance.
            double part=(seconds-current.Start)/Math.Max(.000001,current.End-current.Start);
            sung.Offset=Math.Max(0,part-.009);
            pending.Offset=Math.Min(1,part+.009);
        }
        Illuminate(id,seconds);
    }
 }
}
