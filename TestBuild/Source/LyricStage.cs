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
    internal string ReferenceName;
    internal static Brush Ink(string color){
        var paint=(SolidColorBrush)new BrushConverter().ConvertFromString(color);paint.Freeze();return paint;
    }
    internal static readonly Brush[] ColorsByRole=Enumerable.Range(0,5).Select(i=>(Brush)StudioColors.Get("Part"+i)).ToArray();
    static readonly Brush[] darkRoles={Ink("#85EAC0"),Ink("#D2B3FF"),Ink("#95CDFF"),Ink("#BEC1CF"),Ink("#FFD397")};
    Brush RoleInk(PartRole r){return (score.Color==0?ColorsByRole:darkRoles)[(int)r];}
    internal void ThemeChanged(){if(score!=null){Reset(score);Paint(lastTime);}}
    internal static readonly string[] Fonts={"Segoe UI","Georgia","Trebuchet MS","Arial"};
    static readonly Brush White=Ink("#F8FAFF");
    readonly TextBlock role=new TextBlock{FontSize=16,FontWeight=FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Center};
    // Keep the cover and singer cue still. Four rows cover the outgoing
    // line, the completed line, the current line and the next preview.
    const double WidthUnits=646;
    readonly Canvas lyrics=new Canvas{Width=WidthUnits,Height=180,ClipToBounds=true};
    sealed class Row {
        internal int First,Last;
        internal Run[] Words;
        internal readonly MatrixTransform Transform=new MatrixTransform();
        internal readonly TextBlock Line=new TextBlock{FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Center};
        internal double Zoom;
        internal void Position(double y,double zoom,double opacity){
            double z=zoom*Zoom;
            Transform.Matrix=new Matrix(z,0,0,z,(WidthUnits-Line.DesiredSize.Width*z)/2,y-Line.DesiredSize.Height*z/2);
            Line.Opacity=opacity;
        }
    }
    Row leaving,finished,active,coming;
    FontFamily family;
    double progress=-1;
    DropShadowEffect glowEffect;
    readonly LinearGradientBrush bg=new LinearGradientBrush();
    readonly Viewbox holder=new Viewbox{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.Both};
    readonly Grid body=new Grid();
    readonly LinearGradientBrush edges=new LinearGradientBrush{StartPoint=new Point(.5,0),EndPoint=new Point(.5,1)};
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
        var stack=new StackPanel{Width=WidthUnits};
        role.Margin=new Thickness(0,0,0,6);
        stack.Children.Add(role);stack.Children.Add(lyrics);
        // Feather only the two edges where rows enter and leave the clip.
        var mask=edges;
        mask.GradientStops.Add(new GradientStop(Colors.Transparent,0));
        mask.GradientStops.Add(new GradientStop(Colors.Black,.045));
        mask.GradientStops.Add(new GradientStop(Colors.Black,.955));
        mask.GradientStops.Add(new GradientStop(Colors.Transparent,1));
        mask.Freeze();
        holder.Child=stack;Background=bg;
        body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        body.RowDefinitions.Add(new RowDefinition());
        cover.RenderTransform=recordOffset;
        body.Children.Add(cover);Grid.SetRow(holder,1);body.Children.Add(holder);Child=body;
        holder.Margin=new Thickness(14,0,14,0);
        sweep.GradientStops.Add(sung);sweep.GradientStops.Add(pending);
        RenderOptions.SetBitmapScalingMode(cover,BitmapScalingMode.HighQuality);
        SizeChanged+=delegate{Place();};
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
        if(score!=null&&cover.Visibility==Visibility.Visible&&cover.RenderSize.Height>0){
            // Measure the stationary cue after the Viewbox has scaled and centered
            // the text. Moving only the drawing keeps the lyric layout unchanged.
            double cue=role.TranslatePoint(new Point(),body).Y;
            double diameter=cover.RenderSize.Height;
            double center=cover.Margin.Top+diameter/2;
            double safeTop=LiveControls&&body.RenderSize.Width<1050?57:0;
            // The outer tips of the spectrum can reach 62% of the diameter.
            double target=Math.Max(safeTop+diameter*.62,cue*.5);
            recordOffset.Y=target-center;
        }
        return result;
    }
    void Place(){
        if(score==null)return;
        double w=ActualWidth,h=ActualHeight;
        role.FontSize=Math.Max(16*Math.Sqrt(scale),Math.Min(23,13*WidthUnits/Math.Max(1,w-28)));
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
        cover.Visibility=side>=62?Visibility.Visible:Visibility.Collapsed;
        cover.Width=cover.Height=side;
        cover.Margin=new Thickness(0,top,0,gap);
        holder.Margin=new Thickness(14,side>=62?0:buttons,14,bottom);
    }
    double scale=1;
    internal int DisplayPercent{get{return (int)Math.Round(scale*100);}}
    internal void SetScale(int percent){
        scale=Math.Max(.50,Math.Min(1.8,percent*.01));
        role.FontSize=16*Math.Sqrt(scale);
        if(score!=null){Reset(score);Paint(lastTime);}
    }
    internal void Reset(Arrangement a){
        score=a;previous=-1;runs=null;
        family=new FontFamily(Fonts[Math.Max(0,Math.Min(Fonts.Length-1,a.Font))]);
        bool themed=a.Color==0;
        var glow=themed?StudioColors.Get("Accent").Color:Colors.Lavender;
        cover.Palette(glow,themed?StudioColors.Get("Second").Color:Color.FromRgb(105,236,225),themed&&StudioColors.Get("Panel").Color.R>145);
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
        lyrics.Children.Clear();
        left=StartOf(word);
        finished=MakeRow(StartOf(left-1),true);
        leaving=finished==null?null:MakeRow(StartOf(finished.First-1),true);
        active=MakeRow(left,false);
        right=active.Last;runs=active.Words;
        coming=MakeRow(right+1,false);
        active.Line.Effect=glowEffect;
        previous=-1;progress=-1;
    }
    void Scroll(double seconds){
        // Positions are a pure function of audio time. Pause, seek and
        // resuming a take never leave a queued animation running.
        double t=1;
        if(finished!=null){
            double began=score.Words[left-1].End;
            double span=Math.Min(.42,Math.Max(.001,(score.Words[right].End-began)*.68));
            t=Math.Min(1,Math.Max(0,(seconds-began)/span));t=t*t*(3-2*t);
        }
        if(t==progress)return;
        progress=t;
        lyrics.OpacityMask=t<1?edges:null;
        bool first=finished==null,second=!first&&leaving==null;
        if(leaving!=null)leaving.Position(25-42*t,.61-.1*t,.76*Math.Pow(1-t,3));
        if(finished!=null){
            double from=second?62:90;
            finished.Position(from+(25-from)*t,1-.39*t,1-.24*t);
        }
        double start=second?127:155;
        active.Position(first?62:start+(90-start)*t,.68+.32*t,.67+.33*t);
        if(coming!=null)coming.Position(first?127:201-46*t,.58+.1*t,.67*t*t);
    }
    internal void Paint(double seconds,Device playback=null){
        if(score==null)return;
        lastTime=seconds;
        cover.Update(seconds,playback==null?null:playback.Output,playback==null?0:playback.Samples);
        var all=score.Words;int id=score.At(seconds);var current=all[id];
        bg.StartPoint=new Point(.09+.09*Math.Cos(seconds*.3),.12+.12*Math.Sin(seconds*.22));
        bg.EndPoint=new Point(.9+.1*Math.Sin(seconds*.24),.9+.1*Math.Cos(seconds*.32));
        if(runs==null||id<left||id>right)LoadRows(id);
        Scroll(seconds);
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
        string label=current.Role==PartRole.Me?"Your turn":current.Cast??current.Voice??"Backing singer";
        if(!String.IsNullOrEmpty(ReferenceName))label=ReferenceName;
        if(before&&current.Start-seconds>=.4)label+="   ·   in "+Math.Ceiling(current.Start-seconds)+" s";
        role.Text=after?"Outro":label;role.Foreground=RoleInk(current.Role);
    }
 }
}
