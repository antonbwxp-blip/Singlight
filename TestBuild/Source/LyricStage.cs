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
 internal enum VideoStyle { Karaoke, Lyrics, NoLyrics }

 internal sealed class SheetTypeface {
        public string Name{get;private set;}
        public System.Windows.Media.FontFamily Face{get;private set;}
        public FontWeight Weight{get;private set;}
        readonly int lightAt;
        internal readonly double Scale,Space;
        internal SheetTypeface(string name,double scale,double space,int lightAt=99,FontWeight? small=null){
            Name=name;Scale=scale;Space=space;this.lightAt=lightAt;
            Weight=small??FontWeights.Normal;
            Face=name=="Match Record"?new System.Windows.Media.FontFamily("Segoe UI"):
                new System.Windows.Media.FontFamily(System.IO.Packaging.PackUriHelper.Create(new Uri("application:///")),"./lyricfonts/#"+name);
        }
        internal FontWeight At(int size){
            if(Name=="Grenze Gotisch")return FontWeights.SemiBold;
            if(size>=lightAt)return FontWeights.Light;
            return size<=20?Weight:FontWeights.Normal;
        }
        public override string ToString(){return Name;}
    // Normalize apparent height and word space. Use lighter cuts only at display sizes.
    internal static readonly SheetTypeface[] All={
        new SheetTypeface("Assistant",1,.24,34),
        new SheetTypeface("Heebo",.96,.25,30),
        new SheetTypeface("Rubik",.97,.24,28),
        new SheetTypeface("Alef",1,.23),
        new SheetTypeface("Miriam Libre",.94,.23),
        new SheetTypeface("Frank Ruhl Libre",1.06,.245,99,FontWeights.Medium),
        new SheetTypeface("Match Record",1,.24)
    };
 }
 internal sealed class LyricFontChoice {
    public string Name{get;private set;}
    public FontFamily Face{get;private set;}
    public FontFamily PreviewFace{get{return Face??SystemFonts.MessageFontFamily;}}
    public string Example{get;private set;}
    public bool StartsOtherFonts{get;private set;}
    internal SheetTypeface Bundled{get;private set;}
    internal string Key{get{return Face==null?"":Name;}}
    public override string ToString(){return Name;}
    static readonly Lazy<LyricFontChoice[]> choices=new Lazy<LyricFontChoice[]>(Build);
    internal static LyricFontChoice[] All{get{return choices.Value;}}
    internal static LyricFontChoice Resolve(string key){
        if(string.IsNullOrWhiteSpace(key))return null;
        return All.FirstOrDefault(f=>string.Equals(key,f.Key,StringComparison.OrdinalIgnoreCase));
    }
    internal static LyricFontChoice Current{get{return Resolve(Preferences.Data.ActiveLyricFont);}}
    static LyricFontChoice[] Build(){
        var list=new System.Collections.Generic.List<LyricFontChoice>();
        list.Add(new LyricFontChoice{Name="Use song font",Example=""});
        foreach(var f in SheetTypeface.All.Where(x=>x.Name!="Match Record"))
            list.Add(new LyricFontChoice{Name=f.Name,Face=f.Face,Bundled=f,Example="Sing  שיר"});
        var gothic=new SheetTypeface("Grenze Gotisch",1.12,.23);
        list.Add(new LyricFontChoice{Name=gothic.Name,Face=gothic.Face,Bundled=gothic,Example="Sing"});
        int next=list.Count;
        foreach(var family in System.Windows.Media.Fonts.SystemFontFamilies.OrderBy(x=>x.Source,StringComparer.CurrentCultureIgnoreCase)){
            var name=family.Source;
            if(list.Any(f=>String.Equals(f.Key,name,StringComparison.OrdinalIgnoreCase))||string.IsNullOrWhiteSpace(name)||name.StartsWith("@")||
                name=="Segoe UI Emoji"||name=="Segoe UI Symbol"||name=="Cambria Math")continue;
            try{
                GlyphTypeface glyphs;
                var font=new Typeface(family,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
                if(!font.TryGetGlyphTypeface(out glyphs)||glyphs.Symbol)continue;
                var map=glyphs.CharacterToGlyphMap;
                bool hebrew="אבגדהוזחטיכלמנסעפצקרשת".All(c=>map.ContainsKey(c));
                bool latin=map.ContainsKey('A')&&map.ContainsKey('a');
                if(!latin&&!hebrew)continue;
                list.Add(new LyricFontChoice{Name=name,Face=family,Example=latin?"Sing":"שיר"});
            }catch(System.IO.IOException){}catch(UnauthorizedAccessException){}catch(FormatException){}catch(ArgumentException){}catch(InvalidOperationException){}catch(NotSupportedException){}
        }
        if(next>1&&next<list.Count)list[next].StartsOtherFonts=true;
        return list.ToArray();
    }
 }
 internal sealed partial class LyricStage:Border {
    internal static Brush Ink(string color){
        var paint=(SolidColorBrush)new BrushConverter().ConvertFromString(color);paint.Freeze();return paint;
    }
    internal static string SingerKey(PartRole role){
        return Arrangement.RoleFor(role)==PartRole.Me?"SlRecordMe":"SlRecordSecond";
    }
    SolidColorBrush myInk,secondInk,unsungInk;
    SolidColorBrush RoleInk(PartRole role){
        return Arrangement.RoleFor(role)==PartRole.Me?myInk:secondInk;
    }
    static SolidColorBrush StageInk(PartRole role,bool lighten){
        var ink=StudioColors.Snapshot(Arrangement.RoleFor(role)==PartRole.Me?"RecordMe":"RecordSecond");
        if(!lighten||StudioColors.Customized(Arrangement.RoleFor(role)==PartRole.Me?"RecordMe":"RecordSecond"))return ink;
        // Custom stage backgrounds are dark even in a light studio theme.
        // Tint the scheme's ink toward white without changing its hue.
        var c=ink.Color;
        return PaletteItem.Solid(Color.FromRgb((byte)(153+.4*c.R),(byte)(153+.4*c.G),(byte)(153+.4*c.B)));
    }
    internal void RefreshShake(){
        if(active!=null&&runs!=null&&Karaoke)PaintInk(inkTime);
    }
    internal void RefreshCueBall(){
        if(!Preferences.Data.VocalCueBeta){
            if(active!=null)active.RestWord();
            MoveRecord(new Vector());
        }
        lightCue.InvalidateVisual();
    }
    internal void ThemeChanged(){if(score!=null){Reset(score,mixMode);Paint(lastTime);}}
    internal static readonly string[] Fonts={"Segoe UI","Georgia","Trebuchet MS","Arial"};
    static readonly Brush White=Ink("#F8FAFF");
    const double CountInSeconds=8;
    const string InstrumentalDots="•••";
    sealed class Cue:TextBlock {
        readonly DropShadowEffect halo=new DropShadowEffect{ShadowDepth=0};
        internal readonly TextBlock Count=new TextBlock{
            FontWeight=FontWeights.ExtraBold,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
        double[] entries=new double[0];
        int displayed;
        internal void Prepare(Arrangement song,PartRole role,bool enabled){
            Count.Visibility=Visibility.Collapsed;displayed=0;Count.Text="";
            System.Windows.Automation.AutomationProperties.SetName(Count,"");
            // Index by the current or next word on the full song clock. A short
            // breath must block a later countdown even when it has no cue.
            var words=song.Words;
            entries=new double[enabled?words.Length:0];
            double next=double.PositiveInfinity;
            for(int i=entries.Length-1;i>=0;i--){
                var w=words[i];
                if(Arrangement.RoleFor(w.Role)==role){
                    bool entrance=i==0||Arrangement.RoleFor(words[i-1].Role)!=role||
                        w.Start-words[i-1].End>=ShortRest;
                    next=entrance?w.Start:double.PositiveInfinity;
                }
                entries[i]=next;
            }
        }
        internal void Countdown(int id,double time,bool instrumental){
            if(instrumental){
                // Follow the playback clock so pausing and seeking freeze the pulse.
                if(displayed!=-1){
                    displayed=-1;Count.Text=InstrumentalDots;
                    Count.Visibility=Visibility.Visible;
                    System.Windows.Automation.AutomationProperties.SetName(Count,"Instrumental");
                }
                Count.Opacity=.65+.22*Math.Sin(time*Math.PI);
                return;
            }
            int n=0;
            double remaining=entries[id]-time;
            if(remaining>0&&remaining<=CountInSeconds+1e-8)
                n=Math.Max(1,(int)Math.Ceiling(remaining-1e-8));
            if(n==displayed)return;
            if(displayed==-1)System.Windows.Automation.AutomationProperties.SetName(Count,"");
            displayed=n;
            Count.Text=n>0?n.ToString():"";
            Count.Opacity=1;
            Count.Visibility=n>0?Visibility.Visible:Visibility.Collapsed;
        }
        internal bool RoomBadge;
        static readonly Brush badgeBrush=PaletteItem.Solid(Color.FromArgb(229,50,35,30));
        internal void Badge(bool enabled){
            RoomBadge=enabled;
            Background=enabled?badgeBrush:null;
            RoundBadge();
        }
        void RoundBadge(){
            Clip=RoomBadge?new RectangleGeometry(new Rect(RenderSize),FontSize*.3,FontSize*.3):null;
        }
        internal Cue(){
            SizeChanged+=delegate{RoundBadge();};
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
            if(Aura.Opacity==amount&&Opacity==(RoomBadge?.78+.22*amount:.46+.54*amount)&&halo.Opacity==intensity*amount)return;
            Opacity=RoomBadge?.78+.22*amount:.46+.54*amount;
            Aura.Opacity=amount;
            halo.Opacity=intensity*amount;
        }
        internal void Fit(string label,double size){
            Text=label;FontSize=size;halo.BlurRadius=Math.Min(31,size*.52);
            Aura.Height=size*3.7;
            Aura.Width=size*(label.Contains("\n")?6:10.8);
        }
    }
    readonly Grid band=new Grid{VerticalAlignment=VerticalAlignment.Top,IsHitTestVisible=false};
    readonly Cue mine=new Cue(),second=new Cue(),solo=new Cue();
    readonly StackPanel lyricBlock=new StackPanel{Width=WidthUnits};
    // The Viewbox scales this small spot with the TV image. Keep the tape
    // texture and scanlines above the softly focused lettering.
    sealed class TapeInk:ShaderEffect {
        static readonly DependencyProperty InputProperty=RegisterPixelShaderSamplerProperty(
            "Input",typeof(TapeInk),0,SamplingMode.Bilinear);
        static readonly DependencyProperty DriftProperty=DependencyProperty.Register(
            "Drift",typeof(double),typeof(TapeInk),new UIPropertyMetadata(0.0,PixelShaderConstantCallback(0)));
        static readonly DependencyProperty FocusProperty=DependencyProperty.Register(
            "Focus",typeof(double),typeof(TapeInk),new UIPropertyMetadata(1.0,PixelShaderConstantCallback(1)));
        internal double Focus{get{return (double)GetValue(FocusProperty);}set{SetValue(FocusProperty,value);}}
        static readonly PixelShader shader=LoadInk();
        static PixelShader LoadInk(){
            var shader=new PixelShader();
            using(var stream=typeof(TapeInk).Assembly.GetManifestResourceStream("TapeInk.ps"))
                shader.SetStreamSource(stream);
            shader.Freeze();return shader;
        }
        public TapeInk(){
            PixelShader=shader;
            UpdateShaderValue(InputProperty);UpdateShaderValue(DriftProperty);UpdateShaderValue(FocusProperty);
        }
        internal void At(double seconds){SetValue(DriftProperty,seconds*.48%1);}
    }
    TapeInk tubeInk;
    static readonly BlurEffect fineFocus=TubeFocus(1.75);
    static BlurEffect TubeFocus(double radius){
        var blur=new BlurEffect{Radius=radius,KernelType=KernelType.Gaussian};
        blur.Freeze();return blur;
    }
    void TelevisionInk(bool visible){
        // Give small captions a narrower beam to keep their counters open.
        bool detail=visible&&!leanTV;
        holder.OpacityMask=band.OpacityMask=tape.Captions.OpacityMask=detail?tape.Texture:null;
        band.Effect=detail?fineFocus:null;
        if(visible&&tubeInk==null)tubeInk=new TapeInk();
        if(visible)tubeInk.Focus=textSize<30?.76:1;
        lyricBlock.Effect=detail?tubeInk:null;
        lyrics.Opacity=visible?.83:1;
        // The optional per-word glow already supplies its own light.
        if(!detail||outerGlow){lyrics.Effect=null;return;}
        var wash=lyrics.Effect as DropShadowEffect;
        if(wash!=null&&wash.Color==unsungInk.Color)return;
        wash=new DropShadowEffect{Color=unsungInk.Color,Direction=0,ShadowDepth=1.1,BlurRadius=8,Opacity=.29};
        wash.Freeze();lyrics.Effect=wash;
    }
    readonly Grid countSlot=new Grid{Height=62,IsHitTestVisible=false};
    bool duet;
    // Use audio time, including on seeks. Bridge short breaths without
    // pulsing between words. Longer pauses leave both singers dim.
    static double Fade(double x){
        x=Math.Max(0,Math.Min(1,x));return x*x*(3-2*x);
    }
    void Illuminate(int id,double time,bool instrumental){
        if(!duet){
            solo.Countdown(id,time,instrumental);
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
        mine.Countdown(id,time,instrumental&&me);
        second.Countdown(id,time,instrumental&&!me);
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
    // Scroll the lyrics independently of the artwork. Four rows cover the outgoing
    // line, the completed line, the current line and the next preview.
    const double WidthUnits=646;
    // The canvas sets the resting layout. Only the outer stage clips motion.
    readonly Canvas lyrics=new Canvas{Width=WidthUnits,Height=180,IsHitTestVisible=false};
    double stageBottom=180,artworkEdge=0,outro;
    bool Animating{get{return progress<1||outro>0&&outro<1;}}
    // A row keeps its shape as the carousel moves and the colors change.
    // Sample its glyphs once, then composite a single transparent outline
    // over the live text. The alpha mask also supplies the ball's surface.
    sealed class LetterTops:FrameworkElement {
        double[][] profile;
        double lineHeight,step;
        internal BitmapSource Outline;
        internal Point[] Gems;
        // Reuse the two large scratch buffers. Only frozen overlays stay
        // with the visible rows after their masks have been sampled.
        [ThreadStatic] static uint[] maskPixels,edgePixels;
        Rect area;
        static int EdgeAlpha(uint[] mask,int k,int width,int radius){
            if(radius==0)return 0;
            int down=radius*width,diag=Math.Max(1,(radius*71+50)/100),d=diag*width;
            uint m=Math.Max(Math.Max(mask[k-radius],mask[k+radius]),Math.Max(mask[k-down],mask[k+down]));
            m=Math.Max(m,Math.Max(Math.Max(mask[k-d-diag],mask[k-d+diag]),Math.Max(mask[k+d-diag],mask[k+d+diag])));
            return (int)(m>>24);
        }
        internal void Prepare(TextBlock line,double zoom,bool effects,bool cue,Rect[] gems,Row row,LyricStage stage){
            var drawing=VisualTreeHelper.GetDrawing(line);
            if(drawing==null||drawing.Children.Count==0)return;
            double scale=Math.Min((effects?2.65:1.5)*zoom,Math.Min(2350/Math.Max(1,Width),540/Math.Max(1,Height)));
            if(scale<=0)return;
            int radius=Math.Max(1,(int)Math.Round(line.FontSize*scale*.0195));
            int pad=radius*4+2;
            int width=(int)Math.Ceiling(Width*scale)+2*pad,height=(int)Math.Ceiling(Height*scale)+2*pad;
            step=1/scale;
            area=new Rect(-pad*step,-pad*step,width*step,height*step);
            var source=new DrawingVisual();
            TextOptions.SetTextHintingMode(source,TextHintingMode.Animated);
            using(var dc=source.RenderOpen()){
                dc.PushTransform(new MatrixTransform(scale,0,0,scale,pad,pad));
                DrawText(dc,drawing);
                dc.Pop();
            }
            var mask=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            mask.Render(source);
            if(stage!=null)row.Halo=new OuterLight(row,stage,mask,area);
            if(!effects&&!cue)return;
            int length=width*height;
            if(maskPixels==null||maskPixels.Length<length)maskPixels=new uint[length+8192];
            var alpha=maskPixels;
            mask.CopyPixels(alpha,width*4,0);
            if(cue){
                lineHeight=double.IsNaN(line.LineHeight)?line.DesiredSize.Height:line.LineHeight;
                lineHeight=Math.Max(1,lineHeight);
                int lines=Math.Min(16,Math.Max(1,(int)Math.Round(line.DesiredSize.Height/lineHeight)));
                profile=new double[lines][];
                for(int n=0;n<lines;n++){
                    var columns=profile[n]=new double[width];
                    int top=pad+(int)Math.Round(n*lineHeight*scale);
                    int bottom=Math.Min(height,pad+(int)Math.Round((n+1)*lineHeight*scale));
                    for(int x=0;x<width-pad;x++){
                        int y=top;
                        while(y<bottom&&alpha[y*width+pad+x]<0x48000000u)y++;
                        columns[x]=y<bottom?(y-pad)*step:double.PositiveInfinity;
                    }
                }
            }
            if(!effects)return;
            if(gems!=null){
                Gems=new Point[gems.Length];
                for(int i=0;i<gems.Length;i++){
                    var box=gems[i];if(box.IsEmpty||box.Width<=0)continue;
                    // Pick a solid stroke near the center of the word. The
                    // light stays pinned to it as the carousel rises.
                    double target=box.X+box.Width*(.32+.09*(i%5));
                    int x0=pad+(int)(target*scale),y0=pad+(int)((box.Top+box.Height*.55)*scale);
                    int lo=Math.Max(0,pad+(int)(box.Left*scale)),hi=Math.Min(width-1,pad+(int)(box.Right*scale));
                    int reach=(int)Math.Ceiling(box.Height*scale*.35);
                    for(int j=0;j<=reach&&Gems[i].X==0;j++){
                        int y=y0+(j%2==0?j/2:-(j+1)/2);
                        if(y<0||y>=height)continue;
                        for(int dx=0;dx<2*(hi-lo);dx++){
                            int x=x0+(dx%2==0?dx/2:-(dx+1)/2);
                            if(x>=lo&&x<=hi&&alpha[y*width+x]>=0xec000000u){
                                Gems[i]=new Point((x-pad)*step,(y-pad)*step);break;
                            }
                        }
                    }
                }
            }
            if(edgePixels==null||edgePixels.Length<length)edgePixels=new uint[length+8192];
            else Array.Clear(edgePixels,0,length);
            var pixels=edgePixels;
            // Underpaint the silhouette. This mask is sampled at a different
            // scale from the live glyphs, so a cutout can leave a hairline gap.
            int thickness=radius*Math.Max(0,Math.Min(200,Preferences.Data.LetterOutlinePercent));
            int inner=thickness/100,outer=(thickness+99)/100,fraction=thickness%100;
            int margin=outer*(width+1);
            for(int k=margin;k<length-margin;k++){
                int a=(int)(alpha[k]>>24);
                if(outer>0){
                    int m=EdgeAlpha(alpha,k,width,outer);
                    if(fraction>0)m=(m*fraction+EdgeAlpha(alpha,k,width,inner)*(100-fraction))/100;
                    m=Math.Max(m,inner>0?a:a*fraction/100);
                    if(m!=0)pixels[k]=(uint)(m*225/255)<<24;
                }

            }
            Outline=BitmapSource.Create(width,height,96,96,PixelFormats.Pbgra32,null,pixels,width*4);
            Outline.Freeze();
        }
        static void DrawText(DrawingContext dc,Drawing drawing){
            var group=drawing as DrawingGroup;
            if(group!=null){
                if(group.Transform!=null)dc.PushTransform(group.Transform);
                foreach(var child in group.Children)DrawText(dc,child);
                if(group.Transform!=null)dc.Pop();
            }else{
                var glyph=drawing as GlyphRunDrawing;
                if(glyph!=null)dc.DrawGlyphRun(Brushes.White,glyph.GlyphRun);
            }
        }
        TranslateTransform ripple;
        Geometry fixedInk,movingInk;
        internal void FollowWord(Rect box,TranslateTransform offset){
            if(Outline==null)return;
            ripple=offset;
            fixedInk=movingInk=null;
            if(offset!=null){
                // Split the cached outline inside the spaces around this word.
                box.Inflate(box.Height*.075,0);
                box.Intersect(area);
                movingInk=new RectangleGeometry(box);
                fixedInk=new GeometryGroup{FillRule=FillRule.EvenOdd,
                    Children={new RectangleGeometry(area),movingInk}};
                fixedInk.Freeze();
            }
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc){
            if(Outline==null)return;
            if(ripple==null){dc.DrawImage(Outline,area);return;}
            dc.PushClip(fixedInk);dc.DrawImage(Outline,area);dc.Pop();
            dc.PushTransform(ripple);dc.PushClip(movingInk);
            dc.DrawImage(Outline,area);dc.Pop();dc.Pop();
        }

        internal Point Touch(Rect word,double x){
            if(profile==null)return new Point(x,word.Top);
            int line=(int)Math.Round(word.Top/lineHeight);
            double top=word.Top+word.Height*.445;
            if(line<0||line>=profile.Length)return new Point(x,top);
            // Smooth out gaps between strokes without pulling the cue sideways.
            var columns=profile[line];
            int first=Math.Max(0,(int)Math.Ceiling(Math.Max(word.Left,x-word.Height*.4)/step));
            int last=Math.Min(columns.Length-1,(int)Math.Floor(Math.Min(word.Right,x+word.Height*.4)/step));
            for(int k=first;k<=last;k++){
                double dx=k*step-x;
                top=Math.Min(top,columns[k]+dx*dx/(word.Height*.19));
            }
            return new Point(x,top);
        }
    }
    // Blur a downsampled copy of the lettering just once per row. The overlay
    // stays behind the text, so even the brightest beat cannot wash out a word.
    sealed class OuterLight:FrameworkElement {
        readonly Row row;
        readonly LyricStage stage;
        readonly Brush mask;
        static readonly SolidColorBrush embers=PaletteItem.Solid(Color.FromRgb(246,51,9));
        readonly Rect area;
        readonly LinearGradientBrush beam=new LinearGradientBrush{MappingMode=BrushMappingMode.Absolute};
        readonly GradientStop baseLight=new GradientStop(),peak=new GradientStop(),end=new GradientStop();
        readonly double margin;
        int index=-1;
        double clock,fraction,power;
        bool reversed;
        internal OuterLight(Row r,LyricStage owner,BitmapSource bitmap,Rect bounds){
            row=r;stage=owner;
            Width=r.Line.DesiredSize.Width;Height=r.Line.DesiredSize.Height;
            RenderTransform=r.Transform;FlowDirection=r.Line.FlowDirection;IsHitTestVisible=false;
            margin=r.Line.FontSize*.32;
            area=new Rect(-margin,-margin,Width+2*margin,Height+2*margin);
            double scale=Math.Min(1.1*r.Zoom,960/area.Width);
            int w=Math.Max(1,(int)Math.Ceiling(area.Width*scale)),h=Math.Max(1,(int)Math.Ceiling(area.Height*scale));
            var soft=new DrawingVisual{Effect=new BlurEffect{Radius=Math.Max(2,margin*scale*.95),KernelType=KernelType.Gaussian}};
            using(var dc=soft.RenderOpen()){
                dc.DrawImage(bitmap,new Rect((bounds.X+margin)*scale,(bounds.Y+margin)*scale,bounds.Width*scale,bounds.Height*scale));
            }
            // Reinforce the translucent fringe in the cache, never per frame.
            var root=new DrawingVisual();
            var glow=new VisualBrush(soft){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,w,h)};
            using(var dc=root.RenderOpen()){
                dc.DrawRectangle(glow,null,new Rect(0,0,w,h));
                dc.DrawRectangle(glow,null,new Rect(0,0,w,h));
            }
            var image=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            image.Render(root);image.Freeze();
            mask=new ImageBrush(image){ViewportUnits=BrushMappingMode.Absolute,Viewport=area};
            mask.Freeze();
            baseLight.Offset=0;peak.Offset=.76;end.Offset=1;
            beam.GradientStops.Add(baseLight);beam.GradientStops.Add(peak);beam.GradientStops.Add(end);
        }
        internal void Follow(int word,double time,double progress,double strength,bool rtl){
            index=word-row.First;fraction=progress;
            clock=SystemParameters.ClientAreaAnimation?time:0;
            power=SystemParameters.ClientAreaAnimation?strength:0;
            reversed=rtl!=(FlowDirection==FlowDirection.RightToLeft);
            InvalidateVisual();
        }
        // Lava has one light source across all singers. Paint its blurred
        // glyph mask in one pass, so two translucent edges never meet at a
        // word boundary. The leading edge travels through half the space
        // on either side, even if the next word has a different duration.
        bool DrawLava(DrawingContext dc){
            var boxes=row.Boxes;
            var current=boxes[index];
            if(reversed||current.IsEmpty||current.Width<=0)return false;
            // Mixed-direction runs may be disjoint. Retain per-word lighting
            // for those runs rather than illuminating unsung text.
            for(int i=1;i<boxes.Length;i++){
                if(boxes[i].IsEmpty||boxes[i-1].IsEmpty)return false;
                if(Math.Abs(boxes[i].Top-boxes[i-1].Top)<1&&boxes[i].Left<boxes[i-1].Left)return false;
            }
            double start=current.Left,stop=current.Right;
            if(index>0&&Math.Abs(boxes[index-1].Top-current.Top)<1)
                start=(start+boxes[index-1].Right)*.5;
            if(index+1<boxes.Length&&Math.Abs(boxes[index+1].Top-current.Top)<1)
                stop=(stop+boxes[index+1].Left)*.5;
            else stop+=margin;
            double front=start+(stop-start)*fraction;
            double pulse=.5+.5*Math.Cos(clock*4.1-front*.018);
            double brightness=stage.outerGlow?.90*(stage.paperInk?.40:1)*(.63+.32*pulse+.54*power):stage.paperInk?.17:.48;
            brightness*=1-Fade((clock-stage.display.Words[row.Last].End)/.32);
            if(index==0)brightness*=Fade(fraction*12);
            beam.StartPoint=new Point(front-margin*(2.7+power*2.2),0);
            beam.EndPoint=new Point(front+margin*.65,0);
            var c=embers.Color;
            baseLight.Color=Color.FromArgb(180,c.R,c.G,c.B);
            peak.Color=Color.FromRgb(255,85,12);
            end.Color=Color.FromArgb(0,c.R,c.G,c.B);
            beam.Opacity=Math.Min(1,brightness);
            double top=area.Top,bottom=area.Bottom;
            // On wrapped exports divide only in the empty interline space.
            for(int i=0;i<boxes.Length;i++){
                if(boxes[i].Top<current.Top-1)top=(boxes[i].Bottom+current.Top)*.5;
                if(boxes[i].Top>current.Top+1){bottom=(current.Bottom+boxes[i].Top)*.5;break;}
            }
            if(top>area.Top){
                dc.PushOpacity(Math.Min(1,brightness*.70));
                dc.DrawRectangle(embers,null,new Rect(area.X,area.Y,area.Width,top-area.Y));
                dc.Pop();
            }
            dc.DrawRectangle(beam,null,new Rect(area.X,top,area.Width,bottom-top));
            return true;
        }
        protected override void OnRender(DrawingContext dc){
            if(index<0)return;
            dc.PushOpacityMask(mask);
            bool lava=stage.effect=="Lava";
            if(lava&&DrawLava(dc)){dc.Pop();return;}
            for(int i=0;i<=index;i++){
                var box=row.Boxes[i];
                if(box.IsEmpty||box.Width<=0)continue;
                var word=stage.display.Words[row.First+i];
                var ink=lava?embers:stage.RoleInk(word.Role);
                // Divide adjacent words at the center of the space between them.
                double x=box.Left-margin,z=box.Right+margin;
                if(i>0&&Math.Abs(row.Boxes[i-1].Top-box.Top)<1&&row.Boxes[i-1].Right<=box.Left)
                    x=Math.Max(x,(box.Left+row.Boxes[i-1].Right)*.5);
                if(i+1<row.Boxes.Length&&Math.Abs(row.Boxes[i+1].Top-box.Top)<1&&box.Right<=row.Boxes[i+1].Left)
                    z=Math.Min(z,(box.Right+row.Boxes[i+1].Left)*.5);
                var region=new Rect(x,box.Top-margin*.5,z-x,box.Height+margin);
                double pulse=.5+.5*Math.Cos(clock*4.1-i*1.26);
                double brightness=(stage.paperInk?.40:1)*(.63+.32*pulse+.54*power);
                double decay=1-Fade((clock-stage.display.Words[row.Last].End)/.32);
                // Lava gives off a low, steady light. Outer glow adds the wider
                // beat-driven pulse. Both use the same cached glyph mask.
                if(lava)brightness=stage.outerGlow?.90*brightness:stage.paperInk?.17:.48;
                brightness*=decay;
                if(i==index&&fraction<1){
                    double sign=reversed?-1:1;
                    double front=box.Left+box.Width*(reversed?1-fraction:fraction);
                    beam.StartPoint=new Point(front-sign*margin*(2.7+power*2.2),0);
                    beam.EndPoint=new Point(front+sign*margin*.65,0);
                    var c=ink.Color;
                    // Ease the moving glow into the uniform ember halo at the word boundary.
                    double settle=lava?Fade((fraction-.88)/.12):0;
                    baseLight.Color=Color.FromArgb(lava?(byte)(180+72*settle):(byte)128,c.R,c.G,c.B);
                    peak.Color=lava?Blend(Color.FromRgb(255,85,12),c,settle):Blend(c,StudioColors.StageLight,.17+.22*power);
                    end.Color=Color.FromArgb((byte)(252*settle),c.R,c.G,c.B);
                    beam.Opacity=Math.Min(1,brightness*Fade(fraction*12));
                    dc.DrawRectangle(beam,null,region);
                }else{
                    double age=Math.Max(0,clock-word.End);
                    double tail=Math.Exp(-age*2.8);
                    dc.PushOpacity(Math.Min(1,brightness*(lava?.70+.29*tail:.52+.45*tail)));
                    dc.DrawRectangle(ink,null,region);
                    dc.Pop();
                }
            }
            dc.Pop();
        }
    }

    sealed class Row {
        internal OuterLight Halo;
        internal LetterTops Tops;
        internal int First,Last;
        internal Run[] Words;
        internal DrawingBrush[] LavaWords;
        internal Rect[] Boxes;
        internal readonly MatrixTransform Transform=new MatrixTransform();
        internal readonly TextBlock Line=new TextBlock{FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Center};

        internal bool MeasureBox(int i){
            var run=Words[i];
            if(!Line.IsArrangeValid||!run.ContentStart.HasValidLayout)return false;
            var a=run.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            var b=run.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            if(a.IsEmpty||b.IsEmpty||Math.Abs(a.Y-b.Y)>1)return false;
            Boxes[i]=new Rect(a.TopLeft,b.BottomRight);
            return true;
        }
        internal void PrepareInk(){
            // Foreground changes invalidate WPF layout briefly, even though
            // the glyph positions are fixed for the whole life of this row.
            Boxes=new Rect[Words.Length];
            for(int i=0;i<Words.Length;i++)MeasureBox(i);
        }
        int shaking=-1;
        TranslateTransform ripple,outlineMotion;
        internal void RestWord(){
            if(shaking<0)return;
            Words[shaking].ClearValue(TextElement.TextEffectsProperty);
            ripple=outlineMotion=null;
            if(Tops!=null)Tops.FollowWord(Rect.Empty,null);
            shaking=-1;
        }
        internal void MoveWord(int index,Vector offset){
            if(offset.X==0&&offset.Y==0){RestWord();return;}
            if(index!=shaking){
                RestWord();
                var box=Boxes[index];
                if(box.IsEmpty||box.Width<=0)return;
                shaking=index;
                ripple=new TranslateTransform();
                Words[index].TextEffects=new TextEffectCollection{new TextEffect(ripple,null,null,0,int.MaxValue)};
                // WPF draws the text effect in glyph coordinates. Only the
                // outline bitmap is mirrored by the row's flow direction.
                outlineMotion=Line.FlowDirection==FlowDirection.RightToLeft?new TranslateTransform():ripple;
                if(Tops!=null)Tops.FollowWord(box,outlineMotion);
            }
            ripple.X=offset.X;ripple.Y=offset.Y;
            if(outlineMotion!=ripple){outlineMotion.X=-offset.X;outlineMotion.Y=offset.Y;}
        }
        internal double Zoom,ContentHeight,CueOpacity;
        internal void Position(double y,double zoom,double opacity,double maxTextOpacity=1){
            double z=zoom*Zoom;
            Transform.Matrix=new Matrix(z,0,0,z,(WidthUnits-Line.DesiredSize.Width*z)/2,y-ContentHeight*z/2);
            // Ease out the final few pixels before tiny glyphs alias into a dash.
            CueOpacity=opacity*Fade(zoom/.135);
            Line.Opacity=Math.Min(CueOpacity,maxTextOpacity);
            if(Tops!=null)Tops.Opacity=Line.Opacity;
            if(Halo!=null)Halo.Opacity=Line.Opacity;
        }
    }
    // One unfilled, continuous stroke leaves the five crossings visible.
    internal static DrawingImage Pentagram(Color ink){
        var star=new StreamGeometry();
        using(var path=star.Open()){
            for(int i=0;i<5;i++){
                double angle=Math.PI*(.5+.8*i);
                var p=new Point(Math.Cos(angle),Math.Sin(angle));
                if(i==0)path.BeginFigure(p,false,true);
                else path.LineTo(p,true,false);
            }
        }
        var art=new DrawingGroup();
        using(var dc=art.Open()){
            var glow=new RadialGradientBrush();
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(148,255,58,0),0));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(85,255,44,0),.64));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(0,255,36,0),1));
            dc.DrawEllipse(glow,null,new Point(),1.50,1.50);
            var rim=new SolidColorBrush(Blend(ink,Color.FromRgb(255,87,17),.76));
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(211,32,1,0)),new Pen(rim,.092),new Point(),1.04,1.04);
            var hot=new LinearGradientBrush(Blend(ink,Color.FromRgb(255,216,111),.85),rim.Color,90);
            dc.DrawGeometry(null,new Pen(new SolidColorBrush(Color.FromArgb(108,255,48,0)),.31){LineJoin=PenLineJoin.Round},star);
            dc.DrawGeometry(null,new Pen(hot,.148){LineJoin=PenLineJoin.Round},star);
            // One hotter point makes the rotation legible at cue size.
            var spark=new Point(0,1);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(120,255,91,12)),null,spark,.33,.33);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(255,229,139)),null,spark,.175,.175);
        }
        var image=new DrawingImage(art);
        image.Freeze();
        return image;
    }
    // The overlay follows the actual typeset runs, including RTL, word wrap,
    // and the carousel's current scale. It never contributes to line layout.
    sealed class CueLight:FrameworkElement {
        readonly LyricStage stage;
        Brush tint,glass,mist,softShadow;
        DrawingImage pentagram;
        Pen filament,reflection,halo;
        // Two broken filaments wind around the core. The bends travel along
        // the wire independently of the tips. No random jumps between frames.
        sealed class Filament {
            // Shorten only the repeating strand cycle, independent of song timing.
            const int Frames=208;
            static readonly Lazy<Filament[]>[] cycle=Enumerable.Range(0,Frames).Select(i=>
                new Lazy<Filament[]>(()=>new[]{new Filament(i,1),new Filament(i,-1)})).ToArray();
            internal static Filament[] At(double seconds){
                return cycle[(int)Math.Floor(Math.Max(0,seconds)*60+.5)%Frames].Value;
            }
            readonly StreamGeometry wire,tip;
            readonly Point head;
            Filament(int frame,int direction){
                double phase=frame*2*Math.PI/Frames;
                double spin=direction*(direction>0?4:5)*phase+.36*Math.Sin(5*phase+direction)+direction*1.6;
                wire=new StreamGeometry();tip=new StreamGeometry();
                using(var g=wire.Open())
                using(var h=tip.Open()){
                    for(int i=0;i<=15;i++){
                        double wave=Math.Sin(i*1.73+phase*11*direction);
                        double kink=Math.Cos(i*2.61-phase*7+direction);
                        double angle=spin-direction*(i*.359+.13*wave+.09*kink);
                        double reach=.68+.19*wave+.12*kink+(i%2==0?.105:-.105);
                        if(i==0)reach=.89+.10*wave;
                        if(i>=13)reach*=(16-i)/4.0;
                        var p=new Point(reach*Math.Cos(angle),reach*Math.Sin(angle));
                        if(i==0){
                            head=p;g.BeginFigure(p,false,false);h.BeginFigure(p,false,false);
                        }else{
                            g.LineTo(p,true,false);
                            if(i<=5)h.LineTo(p,true,false);
                        }
                    }
                }
                wire.Freeze();tip.Freeze();
            }
            internal void Draw(DrawingContext dc,Pen ink,Pen shine,Pen bloom,Brush glow){
                dc.DrawGeometry(null,bloom,wire);
                dc.DrawGeometry(null,ink,wire);
                dc.DrawGeometry(null,shine,tip);
                dc.DrawEllipse(glow,null,head,.32,.32);
                dc.DrawEllipse(shine.Brush,null,head,.116,.116);
            }
        }
        internal CueLight(LyricStage owner){
            stage=owner;IsHitTestVisible=false;
        }
        Color tintColor,reflectionColor;
        void Tint(SolidColorBrush ink){
            if(tint==ink&&tintColor==ink.Color&&reflectionColor==StudioColors.StageLight)return;
            reflectionColor=StudioColors.StageLight;
            tintColor=ink.Color;
            pentagram=null;
            tint=ink;var c=ink.Color;
            var ball=new RadialGradientBrush{GradientOrigin=new Point(.30,.23),Center=new Point(.47,.42),RadiusX=.58,RadiusY=.58};
            ball.GradientStops.Add(new GradientStop(reflectionColor,0));
            ball.GradientStops.Add(new GradientStop(reflectionColor,.16));
            ball.GradientStops.Add(new GradientStop(c,.72));
            ball.GradientStops.Add(new GradientStop(Color.FromRgb((byte)(c.R*.63),(byte)(c.G*.63),(byte)(c.B*.63)),1));
            ball.Freeze();glass=ball;
            mist=null;
        }
        void PrepareExpression(){
            if(mist!=null)return;
            var c=tintColor;
            // Dark singer inks need some reflected light on hairline strokes.
            if(c.R*.299+c.G*.587+c.B*.114<74)
                c=StudioColors.RedHighlights?Blend(c,reflectionColor,.49):Color.FromRgb((byte)(99+.60*c.R),(byte)(99+.60*c.G),(byte)(99+.60*c.B));
            var feather=new RadialGradientBrush();
            feather.GradientStops.Add(new GradientStop(reflectionColor,0));
            feather.GradientStops.Add(new GradientStop(c,.44));
            feather.GradientStops.Add(new GradientStop(Color.FromArgb(0,c.R,c.G,c.B),1));
            feather.Freeze();mist=feather;
            // A feathered ink shadow keeps even very pale singer colors legible on paper.
            var shadow=new RadialGradientBrush();
            var baseInk=Blend(tintColor,Colors.Black,.70);
            shadow.GradientStops.Add(new GradientStop(baseInk,0));
            shadow.GradientStops.Add(new GradientStop(baseInk,.57));
            shadow.GradientStops.Add(new GradientStop(Color.FromArgb(0,baseInk.R,baseInk.G,baseInk.B),1));
            shadow.Freeze();softShadow=shadow;
            var shade=(c.R*.299+c.G*.587+c.B*.114)>156
                ?Color.FromRgb((byte)(c.R*.54),(byte)(c.G*.54),(byte)(c.B*.54)):reflectionColor;
            halo=new Pen(new SolidColorBrush(Color.FromArgb(35,c.R,c.G,c.B)),.23){LineJoin=PenLineJoin.Round};halo.Freeze();
            filament=new Pen(new SolidColorBrush(c),.105){LineJoin=PenLineJoin.Round};filament.Freeze();
            reflection=new Pen(new SolidColorBrush(shade),.081){LineJoin=PenLineJoin.Round};reflection.Freeze();
        }
        void DrawBall(DrawingContext dc,Point center,double rx,double ry,double soft,double strands,double time,double turn){
            if(rx<=0||ry<=0)return;
            if(stage.backdrop.IsHellscape){
                if(pentagram==null)pentagram=Pentagram(tintColor);
                // Use a fixed artwork scale so doubling the slider doubles the star.
                // Keep the lower rim on the same contact point as the round cue.
                const double scaleFactor=2.48;
                double x=rx*scaleFactor,y=ry*scaleFactor;
                center.Y+=ry-y*1.08;
                if(strands>0){
                    PrepareExpression();
                    double reach=1+.55*Fade(strands/.86);
                    dc.PushOpacity(Fade(strands/.64));
                    dc.PushTransform(new MatrixTransform(x*reach,0,0,y*reach,center.X,center.Y));
                    foreach(var strand in Filament.At(time))strand.Draw(dc,filament,reflection,halo,mist);
                    dc.Pop();dc.Pop();
                }
                dc.PushOpacity(1-.38*soft);
                // Use the song clock so seeks and exports match playback. Rotate before
                // applying the landing squash so the rim never wobbles.
                var pose=Matrix.Identity;
                pose.Rotate(turn);
                pose.Scale(x,y);
                pose.Translate(center.X,center.Y);
                dc.PushTransform(new MatrixTransform(pose));
                dc.DrawImage(pentagram,new Rect(-1.5,-1.5,3,3));
                dc.Pop();dc.Pop();
                return;
            }
            if(soft==0&&strands==0){dc.DrawEllipse(glass,null,center,rx,ry);return;}
            PrepareExpression();
            // The strands emerge from the glass. Increase their reach at
            // small ball sizes so the stroke survives the TV and its softening.
            double small=Fade((1-Preferences.Data.CueBallPercent*.01)/.5);
            double spread=Fade(strands/.86);
            double scale=1+(1.23+1.08*small)*spread;
            // Ease the outer strands down by up to 8% on the strongest notes.
            scale*=1-.08*Fade(2*spread-1);
            double core=1-.30*spread;
            center.Y-=ry*(scale-1);
            if(soft>0){
                dc.PushOpacity((stage.paperInk?.40:.50)*soft);
                dc.DrawEllipse(stage.paperInk?softShadow:mist,null,center,rx*1.31,ry*1.31);dc.Pop();
            }
            double fade=stage.paperInk?.42:.87;
            dc.PushOpacity((1-fade*soft)*(1-.15*strands));
            dc.DrawEllipse(glass,null,center,rx*core,ry*core);dc.Pop();
            if(strands<=0)return;
            var strandsAtTime=Filament.At(time);
            dc.PushOpacity(Fade(strands/.64));
            dc.PushTransform(new MatrixTransform(rx*scale,0,0,ry*scale,center.X,center.Y));
            foreach(var strand in strandsAtTime)strand.Draw(dc,filament,reflection,halo,mist);
            dc.Pop();dc.Pop();
        }
        internal bool Target(int index,out Rect bounds){
            bounds=Rect.Empty;
            var row=index>stage.right?stage.coming:stage.active;
            if(row==null||index<row.First||index>row.Last)return false;
            int i=index-row.First;
            if(row.Boxes[i].Width==0&&!row.MeasureBox(i))return false;
            var box=row.Boxes[i];
            bounds=new Rect(row.Line.TranslatePoint(box.TopLeft,stage.lyrics),row.Line.TranslatePoint(box.BottomRight,stage.lyrics));
            return bounds.Width>.01&&bounds.Height>.01;
        }
        internal static double Fraction(PartWord w,double time){
            return Math.Max(0,Math.Min(1,(time-w.Start)/Math.Max(.000001,w.End-w.Start)));
        }
        // A steady spin plus a bounded roll as the cue crosses each word.
        // Keep the phase continuous even when a word is very short.
        internal static double Roll(PartWord word){
            return Math.Max(0,Math.Min(128,(word.End-word.Start)*160));
        }
        internal static double Angle(PartWord word,double now,double prior,bool rtl){
            double turn=180*now+prior+Roll(word)*Fraction(word,now);
            return (rtl?-1:1)*(turn%360);
        }
        internal static double WordX(PartWord w,Rect box,double time,bool rtl){
            double f=Fraction(w,time);
            return rtl?box.Right-box.Width*f:box.Left+box.Width*f;
        }
        internal static double Bounce(double t){
            return .5-.5*Math.Cos(t*2*Math.PI);
        }
        // Power reinforces a rough vocal, but even a loud clean note cannot
        // trigger vibration by itself. Anchor the cue on the glyph at contact.
        internal static double ShakeEnergy(double intensity,double strands){
            return Fade((strands+.23*Math.Max(0,intensity)-.46)/.37);
        }
        // Give the ground a slower rhythm within the word's travel budget.
        // The envelope is continuous even at the bottom of a cue hop.
        internal static Vector Quake(double now,double wordTravel){
            double ratio=Math.Max(0,Math.Min(100,Preferences.Data.EarthquakePercent))*.01;
            if(ratio==0||wordTravel<=0)return new Vector();
            double rate=Math.Max(25,Math.Min(150,Preferences.Data.ShakeRatePercent))*.01;
            double t=now*rate*2*Math.PI;
            var ground=new Vector(.55*Math.Sin(3.7*t)+.22*Math.Sin(7.33*t+.4),
                .68*Math.Sin(5.2*t+.8)+.32*Math.Sin(9.4*t));
            return ground*(ratio*wordTravel/Math.Max(1,ground.Length));
        }
        internal static double ShakeRange(double radius){return Math.Min(2.35,radius*1.30);}
        internal static Vector Tremor(double now,double intensity,double strands,double flight,double radius){
            double energy=ShakeEnergy(intensity,strands);
            if(energy==0||flight<=0||radius<=0)return new Vector();
            double amplitude=energy*Fade(flight/.35)*ShakeRange(radius);
            // All three layers sample the same song clock. Only the vibration rate changes.
            double speed=Math.Max(25,Math.Min(150,Preferences.Data.ShakeRatePercent))*.01;
            double phase=2.19765*now*(DefaultShakeRate*speed);
            return new Vector(amplitude*(.76*Math.Sin(51*phase)+.24*Math.Sin(76*phase)),
                amplitude*.55*Math.Sin(65*phase));
        }
        internal double SungArc(Row row,int i,Rect box,double now,out bool depart){
            var words=stage.display.Words;
            var w=words[i];
            Rect a,b;
            bool arrive=i>row.First&&w.Start-words[i-1].End<.35&&Target(i-1,out a)&&Math.Abs(a.Top-box.Top)<1;
            depart=i<row.Last&&words[i+1].Start-w.End<.35&&Target(i+1,out b)&&Math.Abs(b.Top-box.Top)<1;
            return WordBounce(w,now,arrive,depart);
        }
        // The word clock keeps bounces stable across seeks.
        internal static double WordBounce(PartWord w,double now,bool arrive,bool depart){
            double duration=w.End-w.Start;
            double start=arrive?Math.Min(.11,duration*.42):0;
            double end=duration-(depart?Math.Min(.11,duration*.42):0);
            double t=now-w.Start;
            int hops=(int)Math.Round((end-start)/.48);
            if(hops==0&&arrive&&depart){
                double u=Math.Abs(2*t/duration-1);
                return u*(2-u);
            }
            if(t<start)return 1-Math.Pow(t/start,2);
            if(t>end)return 1-Math.Pow((duration-t)/(duration-end),2);
            if(hops<1){if(arrive||depart)return 0;hops=1;}
            double phase=hops*(t-start)/(end-start);
            double u0=phase-Math.Floor(phase);
            return 4*u0*(1-u0)*Math.Min(.88,(end-start)/hops*2);
        }
        internal Point Aim(Row row,int index,Rect box,double time,bool rtl){
            var w=stage.display.Words[index];
            double x=WordX(w,box,time,rtl);
            if(row.Tops==null)return new Point(x,box.Top);
            var local=row.Boxes[index-row.First];
            double f=(x-box.Left)/box.Width;
            if(row.Line.FlowDirection==FlowDirection.RightToLeft)f=1-f;
            var surface=row.Tops.Touch(local,local.Left+local.Width*f);
            return new Point(x,row.Line.TranslatePoint(surface,stage.lyrics).Y);
        }
        // The hop is vertical while letters are filling. Only cross the
        // space between words when there is an actual gap in their timing.
        internal static double HopTime(PartWord w){
            return Math.Min(.16,(w.End-w.Start)*.46);
        }
        static readonly Geometry star=Star();
        static Geometry Star(){
            var g=Geometry.Parse("M 0,-1 Q .07,-.1 .77,0 Q .07,.1 0,1 Q -.07,.1 -.77,0 Q -.07,-.1 0,-1 Z");
            g.Freeze();return g;
        }
        void Twinkle(DrawingContext dc,Row row,double time){
            if(row.Tops==null||row.Tops.Gems==null)return;
            var words=stage.display.Words;
            int tick=(int)Math.Floor(time/.47);
            for(int k=tick-1;k<=tick;k++){
                double born=k*.47,age=(time-born)/.78;
                if(age<=0||age>=1||born<words[row.First].End)continue;
                int last=Math.Min(row.Last,stage.display.At(born)-1);
                if(last<row.First)continue;
                int count=Math.Min(5,last-row.First+1);
                int index=last-(k*7%count);
                var a=row.Tops.Gems[index-row.First];if(a.X==0)continue;
                var p=row.Line.TranslatePoint(a,stage.lyrics);
                double shine=Math.Sin(Math.PI*age);
                double size=Math.Min(6.6,row.Line.FontSize*row.Transform.Matrix.M22*.17)*shine;
                dc.PushOpacity(row.Line.Opacity*shine);
                dc.PushTransform(new MatrixTransform(size,0,0,size,p.X,p.Y));
                dc.DrawGeometry(Brushes.LightGoldenrodYellow,null,star);
                dc.Pop();dc.Pop();
            }
        }
        protected override void OnRender(DrawingContext dc){
            var s=stage;
            if(s.active==null||s.lyrics.Visibility!=Visibility.Visible)return;
            var words=s.display.Words;
            double now=s.inkTime;
            int i=s.inkWord;
            var row=s.active;
            var w=words[i];
            double lead=w.Start-now;
            if(s.starry&&SystemParameters.ClientAreaAnimation&&now<w.End&&lead<=0)Twinkle(dc,row,now);
            if(!s.showBall)return;
            Rect box;
            if(i<row.First||i>row.Last||row.Line.Opacity<=0||now>=w.End||lead>Singlight.Timing.LyricLead||now<s.revealAt[i]||!Target(i,out box))return;
            Tint(s.RoleInk(w.Role));
            bool motion=SystemParameters.ClientAreaAnimation;
            double ballScale=(s.backdrop.IsHellscape?Preferences.Data.StarSize:Preferences.Data.CueBallPercent)*.01;
            double em=box.Height*.77,r=Math.Max(1.85,Math.Min(3.55,em*.086))*ballScale;
            bool rtl=s.sweep.StartPoint.X==1;
            var aim=Aim(row,i,box,now,rtl);
            double cx=aim.X,cy=box.Top-r-1;
            double arc=0,amount=1;
            if(motion&&lead>0){
                Rect a;
                if(i>row.First&&w.Start-words[i-1].End<.35&&Target(i-1,out a)&&Math.Abs(a.Top-box.Top)<1){
                    var prior=words[i-1];
                    double t=Fade(lead/Math.Max(.001,w.Start-prior.End));
                    bool reverse=Flow(prior.Text)==FlowDirection.RightToLeft;
                    cx+=(WordX(prior,a,prior.End,reverse)-cx)*t;
                    arc=1;
                }else{
                    double beat=lead*3/Singlight.Timing.LyricLead;
                    arc=Bounce(beat-Math.Floor(beat));
                    double beside=(rtl?box.Right:box.Left)+(rtl?1:-1)*r*(1.6+.6*Math.Cos(Math.PI*beat));
                    cx+=(beside-cx)*Fade(beat);
                    aim.Y+=(box.Top-aim.Y)*Fade(beat);
                    amount=Fade((Singlight.Timing.LyricLead-lead)*5);
                }
            }else if(motion){
                bool depart;
                arc=SungArc(row,i,box,now,out depart);
                double span=Math.Max(.001,HopTime(w));
                if(!depart)amount=Fade((w.End-now)/Math.Min(.085,span));
            }
            cx=Math.Max(r+1,Math.Min(WidthUnits-r-1,cx));
            // Keep the arc in the clear space between lines, even mid-scroll.
            // Preview the attack on approach. Keep the time and contact of every bounce.
            double intensity=0,strands=0;
            if(Preferences.Data.VocalCueBeta&&s.VocalGuide!=null){
                // Ease into the upcoming attack during count-in. A short
                // gap between words must not jump the envelope to a new time.
                double at=now+.06+Math.Max(0,lead-.06)*Fade((lead-.06)/.40);
                intensity=s.VocalGuide.VocalIntensity(at);
                // Don't jump directly to the next attack when switching words.
                strands=s.VocalGuide.VocalTexture(now+.06);
            }
            double soft=Fade((-intensity-.07)/.89)*(1-strands),hard=Fade((intensity-.09)/.83);
            double lift=Math.Min(13,r*2.25*(1+.22*hard-.28*soft));
            var above=s.finished;
            if(box.Top>row.Transform.Matrix.OffsetY+box.Height*.5){
                r=Math.Min(r,box.Height*.064*ballScale);
                cy=box.Top+box.Height*.07-r;
                lift=Math.Min(lift,box.Height*.12);
            }else if(above!=null){
                var m=above.Transform.Matrix;
                double floor=m.OffsetY+above.ContentHeight*m.M22;
                cy+=box.Height*.065;
                double space=Math.Max(0,cy-r-floor);
                lift=Math.Min(lift,space);
                if(space<2)r=Math.Min(r,Math.Max(1.5,(box.Top-floor)*.36));
            }
            double impact=!motion?0:lead<=0?1-Fade(arc/.34):1-Fade(Math.Abs(lead)/.075);
            r*=amount;
            double ry=r*(1+.04*arc-.16*impact);
            double contact=aim.Y-ry;
            double flight=lead<=0?arc:1-(1-arc)*(1-arc);
            cy=contact+(cy-lift-contact)*flight;
            if(motion&&strands>0){
                var offset=Tremor(now,intensity,strands,flight,r);
                cx+=offset.X;cy+=offset.Y;
            }
            dc.PushOpacity(row.CueOpacity);
            DrawBall(dc,new Point(cx,cy),r*(1-.04*arc+.15*impact),ry,soft,strands,motion?now:0,
                motion&&s.backdrop.IsHellscape?Angle(w,now,s.rollBefore[i],rtl):0);
            dc.Pop();
        }
    }
    internal ReferenceSound VocalGuide;
    readonly CueLight lightCue;
    Row leaving,finished,active,coming,prepared;
    bool preparationQueued;
    internal static FontFamily Face(int index){
        var shared=LyricFontChoice.Current;
        return shared!=null?shared.Face:new FontFamily(Fonts[Math.Max(0,Math.Min(Fonts.Length-1,index))]);
    }
    FontFamily family;
    double progress=-1;
    readonly LinearGradientBrush bg=new LinearGradientBrush();
    readonly TranslateTransform lyricOffset=new TranslateTransform();
    readonly Viewbox holder=new Viewbox{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.Both};
    readonly Grid body=new Grid();
    // Keep the original photo shared by the preview and parallel UHD renderers.
    // The flat record turns in its own plane. Project it onto the photographed
    // platter only after rotation, keeping the spindle, stylus and lighting fixed.
    static class Pressing {
        static readonly Geometry deckMask=Mask("M1572,722 L1579,722 L1579,732 L1572,732 Z M1620,727 L1690,715 L1690,726 L1654,735 L1635,736 L1633,741 L1619,741 L1619,736 L1624,734 Z");
        static readonly Geometry cabinetMask=Mask("M874,242 L884,242 L884,257 L874,257 Z M973,260 L1027,240 L1076,205 L1076,230 L1035,257 L1021,277 L1009,274 L991,289 L976,287 L977,270 L973,268 Z");
        static Geometry Mask(string path){
            var g=Geometry.Parse("F0 M0,0 H1774 V887 H0 Z "+path);
            g.Freeze();return g;
        }
        static readonly DrawingImage disc=MakeDisc();
        static DrawingImage MakeDisc(){
            var group=new DrawingGroup();
            var gold=PaletteItem.Solid(Color.FromRgb(255,220,150));
            var cocoa=PaletteItem.Solid(Color.FromRgb(62,35,24));
            using(var d=group.Open()){
                // Preserve the fixed reflections from the room through the lacquer.
                d.DrawEllipse(PaletteItem.Solid(Color.FromArgb(67,10,8,8)),null,new Point(),112,112);
                var grooves=new Pen(PaletteItem.Solid(Color.FromArgb(28,230,206,173)),.6);
                for(double r=46;r<111;r+=2.3)d.DrawEllipse(null,grooves,new Point(),r,r);
                var texture=new Random(33);
                for(int i=0;i<160;i++){
                    double a=texture.NextDouble()*Math.PI*2,r=45+texture.NextDouble()*64;
                    d.DrawEllipse(PaletteItem.Solid(Color.FromArgb((byte)texture.Next(20,92),255,227,187)),null,
                        new Point(r*Math.Cos(a),r*Math.Sin(a)),.7,.7);
                }
                // A few uneven bands make the movement visible at small sizes.
                for(int i=0;i<3;i++){
                    d.PushTransform(new RotateTransform(i==0?0:i==1?156:253));
                    double width=i==0?14:i==1?7:4;
                    var glow=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
                    glow.GradientStops.Add(new GradientStop(Color.FromArgb(0,255,235,200),0));
                    glow.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(i==0?68:48),255,235,200),.5));
                    glow.GradientStops.Add(new GradientStop(Color.FromArgb(0,255,235,200),1));
                    d.DrawRectangle(glow,null,new Rect(44,-width,65,width*2));
                    d.Pop();
                }
                d.DrawEllipse(null,new Pen(cocoa,1),new Point(),34,34);
                d.DrawEllipse(null,new Pen(gold,1.3),new Point(),32,32);
                // Offset logo and catalogue stripes make a full revolution legible.
                for(int i=-2;i<=2;i++){
                    double len=12-3.5*Math.Abs(i);
                    d.DrawRoundedRectangle(cocoa,null,new Rect(i*4.6-1.65,-16-len,3.3,len*2),1.65,1.65);
                }
                d.DrawRectangle(cocoa,null,new Rect(-13,15,26,3));
                d.DrawRectangle(cocoa,null,new Rect(-8,20,16,2));
            }
            var image=new DrawingImage(group);image.Freeze();return image;
        }
        internal static void Draw(DrawingContext dc,double seconds,bool television){
            dc.PushClip(television?deckMask:cabinetMask);
            dc.PushTransform(television?new MatrixTransform(1,0,0,.143,1575.5,731.3):
                new MatrixTransform(1.65,0,0,.37,879,256));
            const double secondsPerTurn=10.0;
            dc.PushTransform(new RotateTransform((seconds%secondsPerTurn)*360/secondsPerTurn));
            dc.DrawImage(disc,new Rect(-112,-112,224,224));
            dc.Pop();dc.Pop();dc.Pop();
        }
    }

    // Both layouts use the coordinates of the original room. Cache the static
    // lighting once, leaving the live film, lyrics, needles and disc above it.
    static class RoomLights {
        static RadialGradientBrush Pool(double x,double y,double rx,double ry,Color center,Color edge){
            return new RadialGradientBrush(center,edge){
                MappingMode=BrushMappingMode.Absolute,Center=new Point(x,y),
                GradientOrigin=new Point(x,y),RadiusX=rx,RadiusY=ry
            };
        }
        static void DistantLight(DrawingContext dc,int x,int y,double r,Color tint){
            var glow=Pool(x,y,r,r,tint,Color.FromArgb(0,tint.R,tint.G,tint.B));
            tint.A=(byte)(tint.A*.65);
            glow.GradientStops.Add(new GradientStop(tint,.52));
            dc.DrawEllipse(glow,null,new Point(x,y),r,r);
        }
        static Geometry LampShape(bool tv){
            var lamp=Geometry.Parse(tv?
                "M52,632 V430 A73.5,73.5 0 0 1 199,430 V599 L186,603 V646 L158,649 V672 H150 V689 Q37,693 37,677 V637 Z":
                "M51,391 V141 A89,86 0 0 1 229,141 V246 H226 V390 C216,409 66,410 51,391 Z");
            lamp.Freeze();return lamp;
        }
        static readonly Geometry tvLamp=LampShape(true),deckLamp=LampShape(false);
        internal static bool HitsLamp(Point point,Rect frame,bool tv){
            if(frame.Width<=0||frame.Height<=0||!frame.Contains(point))return false;
            var p=new Point((point.X-frame.X)*1774/frame.Width,(point.Y-frame.Y)*887/frame.Height);
            return (tv?tvLamp:deckLamp).FillContains(p);
        }
        // Light the wires, glass and surrounding surfaces separately. The
        // photographs stay registered when the filament switches on and off.
        internal static BitmapSource Illuminate(BitmapSource image,bool tv,bool night){
            var layer=new DrawingVisual();
            var bounds=new Rect(0,0,image.PixelWidth,image.PixelHeight);
            double x=tv?125:136,y=tv?462:187;
            using(var dc=layer.RenderOpen()){
                dc.DrawImage(image,bounds);
                var spill=Pool(x,y,night?375:204,night?355:225,
                    Color.FromArgb((byte)(night?86:48),255,164,65),Color.FromArgb(0,255,143,46));
                spill.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(night?34:17),255,158,63),.45));
                dc.DrawRectangle(spill,null,bounds);
                dc.DrawRectangle(Pool(x,tv?639:358,95,22,Color.FromArgb(88,255,183,85),
                    Color.FromArgb(0,255,167,77)),null,bounds);
                dc.DrawRectangle(Pool(x,tv?699:411,156,36,Color.FromArgb((byte)(night?58:31),255,169,62),
                    Color.FromArgb(0,255,142,51)),null,bounds);
                dc.DrawRectangle(Pool(x,y,92,126,Color.FromArgb(160,255,179,65),
                    Color.FromArgb(0,255,133,23)),null,bounds);
                dc.DrawRectangle(Pool(x,y,42,84,Color.FromArgb(252,255,246,184),
                    Color.FromArgb(0,255,184,60)),null,bounds);
                var wires=Geometry.Parse(tv?
                    "M110,426 L113,497 L119,426 L123,497 L128,426 L132,497 L139,426":
                    "M120,151 L123,225 L130,151 L135,225 L140,151 L145,225 L151,151");
                dc.DrawGeometry(null,new Pen(PaletteItem.Solid(Color.FromArgb(69,255,190,76)),7){LineJoin=PenLineJoin.Round},wires);
                dc.DrawGeometry(null,new Pen(PaletteItem.Solid(Color.FromArgb(185,255,218,128)),3.5){LineJoin=PenLineJoin.Round},wires);
                dc.DrawGeometry(null,new Pen(PaletteItem.Solid(Color.FromRgb(255,255,229)),1.7){LineJoin=PenLineJoin.Round},wires);
            }
            return Render(image,layer);
        }
        internal static BitmapSource Night(BitmapImage image,bool tv,BitmapImage unlit){
            var bounds=new Rect(0,0,image.PixelWidth,image.PixelHeight);
            var layer=new DrawingVisual();
            using(var dc=layer.RenderOpen()){
                dc.DrawImage(image,bounds);
                double x=tv?128:150,y=tv?500:215;
                // Blend the dome and its reflection into the night plate.
                var mask=tv?Pool(132,521,239,236,Colors.Black,Colors.Transparent):
                    Pool(110,199,320,326,Colors.Black,Colors.Transparent);
                mask.GradientStops.Add(new GradientStop(Colors.Black,.84));
                dc.PushOpacityMask(mask);
                dc.DrawImage(unlit,bounds);
                dc.Pop();
                // Keep the receiver meters backlit.
                if(!tv)dc.PushClip(Geometry.Parse("F0 M0,0 H1774 V887 H0 Z M286,270 H414 V305 H286 Z"));

                var shadow=Pool(x,y,tv?1490:1330,tv?700:660,
                    Color.FromArgb(118,30,10,3),Color.FromArgb(202,4,4,10));
                shadow.GradientStops.Add(new GradientStop(Color.FromArgb(144,17,6,5),.32));
                shadow.GradientStops.Add(new GradientStop(Color.FromArgb(182,7,4,9),.65));
                if(tv)shadow.GradientStops.Add(new GradientStop(Color.FromArgb(185,6,4,8),.80));
                // Let a little reflected light pick out the tonearm and platter.
                if(tv)dc.PushOpacityMask(Pool(1560,737,356,246,Color.FromArgb(154,0,0,0),Colors.Black));
                dc.DrawRectangle(shadow,null,bounds);
                if(tv)dc.Pop();
                // Moonlight at the window falls away toward the warm interior.
                var moon=Pool(tv?25:1774,60,tv?430:580,tv?600:470,
                    Color.FromArgb(225,10,19,42),Color.FromArgb(0,12,17,38));
                moon.GradientStops.Add(new GradientStop(Color.FromArgb(163,9,15,33),.49));
                dc.DrawRectangle(moon,null,bounds);
                // Outside lights stay behind the window muntins and the lamp.
                var amber=Color.FromArgb(145,255,179,100);
                var blue=Color.FromArgb(104,152,196,255);
                if(tv){
                    var pane=new LinearGradientBrush(Color.FromArgb(0,9,17,37),Color.FromArgb(212,9,17,37),90);
                    pane.GradientStops.Add(new GradientStop(Color.FromArgb(205,9,17,37),.49));
                    dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude,
                        new RectangleGeometry(bounds),tvLamp));
                    dc.DrawGeometry(pane,null,Geometry.Parse("M0,142 H183 L178,599 H162 L139,644 L66,671 L0,699 Z"));
                    dc.Pop();
                    DistantLight(dc,22,272,7,blue);
                    DistantLight(dc,95,255,12,amber);
                    DistantLight(dc,114,260,7,amber);
                    DistantLight(dc,159,221,9,blue);
                    DistantLight(dc,137,333,5,amber);
                }else{
                    DistantLight(dc,1657,214,8,blue);
                    DistantLight(dc,1703,182,11,amber);
                    DistantLight(dc,1723,187,6,amber);
                    DistantLight(dc,1766,140,9,blue);
                }
                if(!tv)dc.Pop();
                dc.DrawRectangle(Pool(x,y,440,400,Color.FromArgb(92,10,12,24),
                    Color.FromArgb(0,10,12,24)),null,bounds);
                if(!tv)dc.DrawRectangle(Pool(349,286,146,60,Color.FromArgb(54,255,177,56),
                    Color.FromArgb(0,255,155,37)),null,bounds);
            }
            return Render(image,layer);
        }
        static BitmapSource Render(BitmapSource image,DrawingVisual layer){
            var result=new RenderTargetBitmap(image.PixelWidth,image.PixelHeight,96,96,PixelFormats.Pbgra32);
            result.Render(layer);result.Freeze();return result;
        }
    }
    // Coordinates are measured on the 1774 x 887 plate. The same transform
    // positions the photo, the live WPF controls and the tape overlay.
    sealed class Television:FrameworkElement {
        // Each independently encoded JPEG is addressable by song time. Keep only
        // a short window of decoded frames shared by preview and export workers.
        internal sealed class SummerFilm {
            readonly int fps;
            readonly int[] offsets,lengths;
            readonly BitmapImage[] cache=new BitmapImage[12];
            readonly int[] keys=new int[12];
            readonly object[] gates=new object[12];
            static Stream Open(){return typeof(SummerFilm).Assembly.GetManifestResourceStream("Yesterday.bin");}
            internal SummerFilm(){
                using(var reader=new BinaryReader(Open())){
                    fps=reader.ReadInt32();
                    int count=reader.ReadInt32();
                    offsets=new int[count];lengths=new int[count];
                    for(int i=0;i<count;i++){
                        int bytes=lengths[i]=reader.ReadInt32();
                        offsets[i]=(int)reader.BaseStream.Position;
                        reader.BaseStream.Seek(bytes,SeekOrigin.Current);
                    }

                }
                for(int i=0;i<gates.Length;i++)gates[i]=new object();
            }
            internal int At(double time){return (int)(Math.Max(0,time)*fps%offsets.Length);}
            internal BitmapImage Frame(int index){
                int slot=index%cache.Length;
                lock(gates[slot]){
                    if(cache[slot]!=null&&keys[slot]==index)return cache[slot];
                    byte[] bytes;
                    using(var reader=new BinaryReader(Open())){
                        reader.BaseStream.Position=offsets[index];
                        bytes=reader.ReadBytes(lengths[index]);
                    }
                    var frame=new BitmapImage();
                    using(var data=new MemoryStream(bytes,false)){
                        frame.BeginInit();frame.CacheOption=BitmapCacheOption.OnLoad;
                        frame.StreamSource=data;frame.EndInit();frame.Freeze();
                    }
                    cache[slot]=frame;keys[slot]=index;
                    return frame;
                }
            }
            internal void Prime(object current){
                Frame(((int)current+1)%offsets.Length);
            }
        }
        static readonly Lazy<SummerFilm> summer=new Lazy<SummerFilm>(()=>new SummerFilm());
        static readonly Brush vignette=Vignette();
        static Brush Vignette(){
            var shade=new RadialGradientBrush{Center=new Point(.5,.5),GradientOrigin=new Point(.5,.5),RadiusX=.67,RadiusY=.67};
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(0,9,6,5),.40));
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(27,9,6,5),.60));
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(86,9,6,5),.78));
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(174,9,6,5),1));
            shade.Freeze();return shade;
        }
        static readonly Brush exposure=Exposure();
        static Brush Exposure(){
            var shade=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(54,25,15,12),0));
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(133,22,14,15),.42));
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(159,22,14,15),.72));
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(54,25,15,12),1));
            shade.Freeze();return shade;
        }
        BitmapImage filmFrame;
        int filmIndex=-1;
        internal void Project(double time,bool enabled,bool exporting){
            int index=enabled?summer.Value.At(time):-1;
            if(index==filmIndex)return;
            filmFrame=enabled?summer.Value.Frame(index):null;
            filmIndex=index;
            if(enabled&&!exporting)System.Threading.ThreadPool.QueueUserWorkItem(summer.Value.Prime,index);
            InvalidateVisual();
        }
        static readonly RoomPhotos photos=new RoomPhotos(true);
        static readonly Geometry glass=Glass();
        internal bool SimpleGlass;
        static readonly Lazy<Drawing> dayEdge=new Lazy<Drawing>(()=>GlassEdge(false));
        static readonly Lazy<Drawing> nightEdge=new Lazy<Drawing>(()=>GlassEdge(true));
        // The cabinet shades the tube most at the lip. A broad reflection
        // from the window or lamp follows the curved shoulder of the glass.
        static Drawing GlassEdge(bool night){
            var edge=new DrawingVisual();
            using(var dc=edge.RenderOpen()){
                dc.PushTransform(new TranslateTransform(-370,-60));
                var lip=new RadialGradientBrush(Color.FromArgb(171,10,12,14),Color.FromArgb(0,10,12,14));
                dc.PushTransform(new RotateTransform(4,390,199));
                dc.DrawEllipse(lip,null,new Point(390,199),10,95);
                dc.Pop();
                dc.PushClip(glass);
                for(int i=15;i>0;i--){
                    double depth=1+i*i*.117;
                    byte alpha=(byte)(7+66*Math.Exp(-i*.31));
                    dc.DrawGeometry(null,new Pen(PaletteItem.Solid(Color.FromArgb(alpha,5,5,7)),2*depth),glass);
                }
                var light=night?Color.FromRgb(255,195,135):Color.FromRgb(241,242,239);
                var shine=new RadialGradientBrush{Center=new Point(.061,.107),GradientOrigin=new Point(.061,.107),RadiusX=.37,RadiusY=.58};
                shine.GradientStops.Add(new GradientStop(Color.FromArgb(night?(byte)4:(byte)6,light.R,light.G,light.B),0));
                shine.GradientStops.Add(new GradientStop(Color.FromArgb(0,light.R,light.G,light.B),1));
                for(int i=1;i<=12;i++)dc.DrawGeometry(null,new Pen(shine,9+i*i*.52),glass);
                // Reflections narrow as the glass turns away from the light.
                // Keep the bright arc inside the lip, with a softer return opposite it.
                var arc=Geometry.Parse("M 395,249 C 402,116 414,103 511,96 Q 600,88 729,84 Q 614,89 513,100 C 424,110 407,121 395,249 Z");
                var reflection=new RadialGradientBrush{Center=new Point(.16,.20),GradientOrigin=new Point(.16,.20),RadiusX=.68,RadiusY=.76};
                reflection.GradientStops.Add(new GradientStop(Color.FromArgb(night?(byte)12:(byte)16,light.R,light.G,light.B),0));
                reflection.GradientStops.Add(new GradientStop(Color.FromArgb(0,light.R,light.G,light.B),1));
                for(int i=-4;i<=10;i++){
                    double offset=i<0?i*.72:i*.47+i*i*.095;
                    dc.PushTransform(new TranslateTransform(offset,offset));
                    dc.DrawGeometry(reflection,null,arc);
                    dc.Pop();
                }
                dc.PushTransform(new MatrixTransform(-1,0,0,-1,1782,804));
                for(int i=0;i<5;i++){
                    dc.PushTransform(new TranslateTransform(i*1.6,i*1.6));
                    dc.DrawGeometry(reflection,null,arc);
                    dc.Pop();
                }
                dc.Pop();
                // Keep the narrow contact shadow inside the glass, leaving the casing crisp.
                for(int i=1;i<=4;i++)
                    dc.DrawGeometry(null,new Pen(PaletteItem.Solid(Color.FromArgb(48,7,6,7)),i*1.25),glass);
                dc.Pop();
                dc.DrawGeometry(null,new Pen(PaletteItem.Solid(Color.FromArgb(160,8,8,9)),1.55),glass);
                dc.Pop();
            }
            // Cache just the glass bounds at twice the room's native scale.
            var bitmap=new RenderTargetBitmap(2080,1360,192,192,PixelFormats.Pbgra32);
            bitmap.Render(edge);bitmap.Freeze();
            var result=new ImageDrawing(bitmap,new Rect(370,60,1040,680));
            result.Freeze();return result;
        }
        // Combine the static scanlines, shading and reflections once. The
        // tracking streaks, counter, spectrum and record still animate.
        static readonly Lazy<Drawing> dayGlass=new Lazy<Drawing>(()=>GlassPlate(false));
        static readonly Lazy<Drawing> nightGlass=new Lazy<Drawing>(()=>GlassPlate(true));
        static Drawing GlassPlate(bool night){
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen()){
                dc.PushTransform(new TranslateTransform(-364,-54));
                dc.PushClip(glass);
                dc.DrawGeometry(vignette,null,glass);
                dc.DrawRectangle(scan,null,new Rect(368,62,1040,688));
                dc.Pop();
                dc.DrawDrawing((night?nightEdge:dayEdge).Value);
                dc.Pop();
            }
            var bitmap=new RenderTargetBitmap(1056,696,96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual);bitmap.Freeze();
            var result=new ImageDrawing(bitmap,new Rect(364,54,1056,696));result.Freeze();return result;
        }
        static Geometry Glass(){
            var g=Geometry.Parse("M 466,91 Q 891,45 1316,91 C 1371,97 1383,110 1389,178 Q 1413,402 1389,626 C 1383,694 1371,707 1316,713 Q 891,759 466,713 C 411,707 399,694 393,626 Q 369,402 393,178 C 399,110 411,97 466,91 Z");
            g.Freeze();return g;
        }
        internal static Rect Frame(double w,double h,bool export=false){
            // Reserve a little headroom above the TV and extend the cabinet below
            // for 16:9 exports. Keep the lamp, deck and all overlays at one scale.
            double scale=export?Math.Max(w/1774,h/957):Math.Min(w/1774,h/887);
            return new Rect((w-1774*scale)*.5,(h-887*scale)*(export?.30:.5),1774*scale,887*scale);
        }
        static readonly Brush surround=PaletteItem.Solid(Color.FromRgb(28,26,24));
        static readonly Brush smokedGlass=PaletteItem.Solid(Color.FromArgb(70,60,24,18));
        static readonly Brush pilot=PaletteItem.Solid(Color.FromRgb(251,184,126));
        // The corner readout sits beneath the darkest part of the glass.
        static readonly Brush ink=PaletteItem.Solid(Color.FromArgb(224,255,211,178));
        static readonly Pen noise=new Pen(PaletteItem.Solid(Color.FromArgb(53,255,231,200)),1);
        static Television(){noise.Freeze();clockReflection.Freeze();}
        static readonly Brush scan=Scan();
        static Brush Scan(){
            var lines=new DrawingGroup();
            using(var dc=lines.Open()){
                dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,6,6));
                dc.DrawRectangle(PaletteItem.Solid(Color.FromArgb(17,10,6,4)),null,new Rect(0,0,6,1.5));
            }
            var b=new DrawingBrush(lines){Viewport=new Rect(0,0,6,6),ViewportUnits=BrushMappingMode.Absolute,TileMode=TileMode.Tile};
            b.Freeze();return b;
        }
        static readonly LinearGradientBrush roll=Roll();
        static LinearGradientBrush Roll(){
            var b=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0,255,202,161),0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(14,255,202,161),.92));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0,255,202,161),1));
            b.Freeze();return b;
        }
        // One low-contrast luminance pattern for all TV lettering. Only its
        // phase moves, so the letter contours and word timing stay intact.
        const int grainWidth=256,grainHeight=160;
        static readonly Lazy<BitmapSource> grain=new Lazy<BitmapSource>(MakeGrain);
        static BitmapSource MakeGrain(){
            var noise=new Random(448);
            var pixels=new uint[grainWidth*grainHeight];
            for(int y=0;y<grainHeight;y++){
                double d=(y-grainHeight*.5)/6;
                double band=10*Math.Exp(-d*d)+noise.Next(5);
                double streak=0;
                for(int x=0;x<grainWidth;x++){
                    streak=noise.Next(42)==0?noise.Next(7,15):streak*.88;
                    int dim=(int)Math.Min(24,band+streak+noise.Next(7));
                    pixels[y*grainWidth+x]=(uint)(255-dim)<<24;
                }
            }
            var bitmap=BitmapSource.Create(grainWidth,grainHeight,96,96,PixelFormats.Pbgra32,null,pixels,grainWidth*4);
            bitmap.Freeze();return bitmap;
        }
        ImageBrush texture;
        internal ImageBrush Texture{
            get{
                if(texture==null){
                    texture=new ImageBrush(grain.Value){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,
                        Viewport=new Rect(0,0,grainWidth,grainHeight),Transform=new TranslateTransform()};
                }
                return texture;
            }
        }
        static readonly Typeface mono=new Typeface("Consolas");
        static FormattedText Stamp(string s){
            return new FormattedText(s,System.Globalization.CultureInfo.InvariantCulture,System.Windows.FlowDirection.LeftToRight,mono,31,ink);
        }
        // Keep the two corner captions in focus with the singer labels,
        // without softening the glass, scanlines or turntable above them.
        internal sealed class Readout:FrameworkElement {
            internal bool Export;
            internal readonly DrawingGroup Text=new DrawingGroup();
            protected override void OnRender(DrawingContext dc){
                var r=Frame(ActualWidth,ActualHeight,Export);
                if(r.Width<=0||r.Height<=0)return;
                dc.PushTransform(new MatrixTransform(r.Width/1774,0,0,r.Height/887,r.Left,r.Top));
                dc.DrawDrawing(Text);
                dc.Pop();
            }
        }
        internal readonly Readout Captions;
        internal bool Export;
        int stamp=-1;
        double clock;
        readonly bool front;
        internal bool Night,LampOff;
        internal Television(bool overlay){
            front=overlay;IsHitTestVisible=false;Visibility=Visibility.Collapsed;
            if(front)Captions=new Readout{Effect=fineFocus,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
        }
        // Advance the readout independently of layout and the repeating film.
        bool playing;
        RecordSpectrum recordingBands;
        Spectrogram strip;
        internal void Deck(bool active,RecordSpectrum bands){
            if(active==playing&&bands==recordingBands)return;
            playing=active;recordingBands=bands;
            strip=bands==null?null:new Spectrogram();
            InvalidateVisual();
        }
        static readonly Brush panel=Ink("#95100F0D"),scopePanel=Ink("#CA0B0811");
        static readonly Pen clockGlow=Beam("#0EFF8D41",5.2),clockSoft=Beam("#2AF8A453",2.65),
            clockLine=Beam("#68FFD29D",1.26),clockOff=Beam("#0CD29967",1.35);
        static Pen Beam(string color,double width){
            var pen=new Pen(Ink(color),width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
            pen.Freeze();return pen;
        }
        static double Bow(double x){return (x-152)*(x-152)*.00023;}
        static readonly Brush deckGlass=DeckGlass();
        static Brush DeckGlass(){
            var brush=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(110,5,4,6),0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(12,225,211,196),.22));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0,160,130,95),.53));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(88,6,4,5),1));
            brush.Freeze();return brush;
        }
        // One six-second history of the existing stereo FFT. The picture
        // advances on the song clock and never queues work on the audio thread.
        internal sealed class Spectrogram {
            const int Width=192,Height=RecordSpectrum.Bands;
            const double Rate=32;
            readonly int[] pixels=new int[Width*Height];
            readonly WriteableBitmap image=new WriteableBitmap(Width,Height,96,96,PixelFormats.Bgr32,null);
            static readonly int[] palette=Palette();
            static readonly Geometry aperture=Aperture();
            static Geometry Aperture(){
                var g=new RectangleGeometry(new Rect(71,720.5,162,22),2,2);g.Freeze();return g;
            }
            static int[] Palette(){
                int[] stops={0x0B0811,0x190E2C,0x3C1B62,0x74297F,0xAE3F80,0xDF615D,0xFFAC66};
                var colors=new int[256];
                for(int i=0;i<colors.Length;i++){
                    double x=i*(stops.Length-1)/255.0;
                    int j=Math.Min((int)x,stops.Length-2);
                    for(int shift=0;shift<24;shift+=8){
                        int a=(stops[j]>>shift)&255,b=(stops[j+1]>>shift)&255;
                        colors[i]|=(int)Math.Round(a+(b-a)*(x-j))<<shift;
                    }
                }
                return colors;
            }
            double phase;
            bool started;
            internal void Step(double dt,double[] levels){
                bool reset=!started||dt<0||dt>.45;
                if(reset){
                    phase=0;started=true;
                    for(int i=0;i<pixels.Length;i++)pixels[i]=palette[0];
                }else phase+=dt*Rate;
                int n=reset?1:(int)phase;
                if(n<1)return;
                if(!reset)phase-=n;
                Array.Copy(pixels,n,pixels,0,pixels.Length-n);
                double peak=0;
                for(int b=0;b<Height;b++)peak=Math.Max(peak,levels[b]);
                double gain=1/Math.Max(.27,peak);
                for(int b=0;b<Height;b++){
                    int k=(Height-1-b)*Width+Width-n;
                    double v=Math.Max(0,levels[b]*gain-.10)/.90;
                    int color=palette[Math.Min(255,(int)(255*v*(.48+.52*v)))];
                    for(int i=0;i<n;i++)pixels[k+i]=color;
                }
                image.WritePixels(new Int32Rect(0,0,Width,Height),pixels,4*Width,0);
            }
            internal void Draw(DrawingContext dc,bool night){
                dc.PushClip(aperture);
                dc.PushOpacity(night?.66:.79);
                double pitch=162.0/(Width-1);
                dc.DrawImage(image,new Rect(71-phase*pitch,720.5,Width*pitch,22));
                dc.Pop();dc.Pop();
            }
        }
        static readonly Geometry playIcon=Geometry.Parse("M131.5,772.6 L138.6,775.9 L131.5,779.1 Z");
        static readonly Brush playLens=PlayLens(),recordLens=RecordLens();
        static Brush PlayLens(){
            var light=new LinearGradientBrush(Color.FromArgb(205,255,215,154),Color.FromArgb(150,230,153,73),90);
            light.Freeze();return light;
        }
        static Brush RecordLens(){
            var light=new RadialGradientBrush{GradientOrigin=new Point(.43,.38)};
            light.GradientStops.Add(new GradientStop(Color.FromArgb(230,255,102,69),0));
            light.GradientStops.Add(new GradientStop(Color.FromArgb(212,237,52,30),.53));
            light.GradientStops.Add(new GradientStop(Color.FromArgb(0,178,29,18),1));
            light.Freeze();return light;
        }
        static readonly int[] digits={63,6,91,79,102,109,125,7,127,111};
        static readonly Rect[] segments={new Rect(1,0,8,1.6),new Rect(8.5,1,1.5,7),
            new Rect(8.5,9,1.5,7),new Rect(1,15.5,8,1.6),new Rect(0,9,1.5,7),
            new Rect(0,1,1.5,7),new Rect(1,7.8,8,1.5)};
        static void Digit(StreamGeometryContext path,int value,double x){
            for(int i=0;i<segments.Length;i++){
                if((digits[value]&(1<<i))==0)continue;
                Rect s=segments[i];s.Offset(x,722.7+Bow(x+5));
                double dx=s.Width>s.Height?s.Width*.39:0,dy=dx==0?s.Height*.39:0;
                double cx=s.X+s.Width*.5,cy=s.Y+s.Height*.5;
                path.BeginFigure(new Point(cx-dx,cy-dy),false,false);
                path.LineTo(new Point(cx+dx,cy+dy),true,false);
            }
        }
        static Geometry CounterGlass(int sec,bool unlit=false){
            var time=new StreamGeometry();
            using(var path=time.Open()){
                Digit(path,unlit?8:sec/3600%10,110);
                Digit(path,unlit?8:sec/600%6,132);Digit(path,unlit?8:sec/60%10,147);
                Digit(path,unlit?8:sec/10%6,169);Digit(path,unlit?8:sec%10,184);
                for(int x=126;x<=163;x+=37)
                    for(int y=728;y<=734;y+=6){
                        path.BeginFigure(new Point(x,y),false,false);
                        path.LineTo(new Point(x,y+.52),true,false);
                    }
            }
            time.Freeze();return time;
        }
        static readonly TranslateTransform clockReflection=new TranslateTransform(.68,.46);
        static readonly Geometry unlitDigits=CounterGlass(0,true);
        Geometry deckTime;
        void DrawDeck(DrawingContext dc){
            if(!playing)return;
            dc.DrawRoundedRectangle(recordingBands==null?panel:scopePanel,null,new Rect(67,719,170,25),3,3);
            if(recordingBands!=null){
                // The two room photos have slightly different lens diameters.
                double radius=Night?3.6:4.7;
                dc.DrawEllipse(recordLens,null,Night?new Point(247.5,776):new Point(248,775.5),radius,radius);
                strip.Draw(dc,Night);
            }else{
                dc.DrawGeometry(playLens,null,playIcon);
                if(deckTime==null)deckTime=CounterGlass(Math.Max(0,stamp));
                dc.PushOpacity(Night?.81:.96);
                dc.DrawGeometry(null,clockOff,unlitDigits);
                dc.DrawGeometry(null,clockGlow,deckTime);
                dc.DrawGeometry(null,clockSoft,deckTime);
                dc.DrawGeometry(null,clockLine,deckTime);
                dc.PushTransform(clockReflection);
                dc.PushOpacity(.18);
                dc.DrawGeometry(null,clockLine,deckTime);
                dc.Pop();dc.Pop();
                dc.Pop();
            }
            dc.DrawRoundedRectangle(deckGlass,null,new Rect(67,719,170,25),3,3);
        }
        internal void SetCounter(double time){
            int second=(int)Math.Max(0,time);
            if(!front||second==stamp)return;
            var counter=Stamp(String.Format("{0}:{1:00}:{2:00}",second/3600,second/60%60,second%60));
            var speed=Stamp("SP");
            using(var dc=Captions.Text.Open()){
                dc.PushOpacity(.10);
                dc.DrawText(speed,new Point(450,118));
                dc.DrawText(counter,new Point(1202,118));
                dc.Pop();
                dc.DrawText(speed,new Point(448,118));
                dc.DrawText(counter,new Point(1200,118));
            }
            stamp=second;
            deckTime=null;
            if(playing&&recordingBands==null)InvalidateVisual();
        }
        internal void Tick(double time){
            if(strip!=null)strip.Step(time-clock,recordingBands.Level);
            clock=Math.Max(0,time);
            if(texture!=null){
                var shift=(TranslateTransform)texture.Transform;
                double phase=SystemParameters.ClientAreaAnimation?clock:0;
                shift.X=phase*56%grainWidth;
                shift.Y=phase*18%grainHeight;
            }
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc){
            if(ActualWidth<=0||ActualHeight<=0)return;
            var r=Frame(ActualWidth,ActualHeight,Export);
            if(!front){
                dc.DrawRectangle(surround,null,new Rect(RenderSize));
                var photo=photos.Get(Night,LampOff);
                if(Export&&r.Top>0){
                    // Continue only the outer shelf and wood grain beyond the photo.
                    double k=r.Height/887;
                    double top=r.Top+25*k,bottom=r.Bottom-42*k;
                    dc.PushClip(new RectangleGeometry(new Rect(0,0,ActualWidth,top+1)));
                    dc.DrawImage(photo,new Rect(r.Left,0,r.Width,top*887/25));
                    dc.Pop();
                    double extended=(ActualHeight-bottom)*887/42;
                    dc.PushClip(new RectangleGeometry(new Rect(0,bottom-1,ActualWidth,ActualHeight-bottom+1)));
                    dc.DrawImage(photo,new Rect(r.Left,ActualHeight-extended,r.Width,extended));
                    dc.Pop();
                    dc.PushClip(new RectangleGeometry(new Rect(0,top,ActualWidth,bottom-top)));
                    dc.DrawImage(photo,r);
                    dc.Pop();
                }else dc.DrawImage(photo,r);
                dc.PushTransform(new MatrixTransform(r.Width/1774,0,0,r.Height/887,r.Left,r.Top));
                dc.DrawGeometry(smokedGlass,null,glass);
                if(filmFrame!=null){
                    dc.PushClip(glass);
                    dc.PushOpacity(.83);
                    dc.DrawImage(filmFrame,new Rect(365,55,1040,694));
                    dc.Pop();
                    dc.DrawGeometry(exposure,null,glass);
                    dc.Pop();
                }
                dc.DrawEllipse(pilot,null,new Point(1355,781.5),3.6,3.6);
                dc.Pop();
                return;
            }
            dc.PushTransform(new MatrixTransform(r.Width/1774,0,0,r.Height/887,r.Left,r.Top));
            Pressing.Draw(dc,clock,true);
            DrawDeck(dc);
            dc.PushClip(glass);
            // Light from the film, lettering and clock passes through the same glass.
            if(!SimpleGlass){
                dc.DrawGeometry(vignette,null,glass);
                dc.DrawRectangle(scan,null,new Rect(368,62,1040,688));
            }
            dc.DrawRectangle(roll,null,new Rect(368,clock*92%928-170,1040,216));
            // Short tracking streaks near the bottom of the tape, not on the words.
            for(int i=0;i<14;i++){
                double x=385+(i*177+Math.Floor(clock*22)*(17+i*13))%1010;
                double y=692+8*Math.Sin(clock*7+i*41);
                dc.DrawLine(noise,new Point(x,y),new Point(x+14+i*4,y));
            }
            dc.Pop();
            dc.DrawDrawing((SimpleGlass?(Night?nightGlass:dayGlass):(Night?nightEdge:dayEdge)).Value);
            dc.Pop();
        }
    }
    readonly Television tv=new Television(false),tape=new Television(true);

    sealed class RoomPhotos {
        readonly Lazy<BitmapImage> unlit;
        readonly Lazy<BitmapSource> day,night,nightOff;
        internal RoomPhotos(bool tv){
            string dark=tv?"ListeningTV.png":"ListeningRoom.png";
            unlit=new Lazy<BitmapImage>(()=>RoomStage.Load(tv?"ListeningDayTV.jpg":"ListeningDay.jpg"));
            day=new Lazy<BitmapSource>(()=>RoomLights.Illuminate(unlit.Value,tv,false));
            nightOff=new Lazy<BitmapSource>(()=>RoomLights.Night(RoomStage.Load(dark),tv,unlit.Value));
            night=new Lazy<BitmapSource>(()=>RoomLights.Illuminate(nightOff.Value,tv,true));
        }
        internal BitmapSource Get(bool dark,bool off){
            if(dark)return (off?nightOff:night).Value;
            return off?unlit.Value:day.Value;
        }
    }
    sealed class RoomStage:FrameworkElement {
        static readonly RoomPhotos photos=new RoomPhotos(false);
        internal bool Night,LampOff;
        internal static Rect Frame(double w,double h){
            double k=Math.Max(w/1774,h/887);
            return new Rect((w-1774*k)*.5,(h-887*k)*.5,1774*k,887*k);
        }
        internal static BitmapImage Load(string name){
            using(var stream=typeof(RoomStage).Assembly.GetManifestResourceStream(name)){
                var image=new BitmapImage();
                image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;
                image.EndInit();image.Freeze();return image;
            }
        }
        static readonly Brush walnut=PaletteItem.Solid(Color.FromArgb(94,29,17,16));
        readonly Pen needle=new Pen(new SolidColorBrush(Color.FromArgb(205,72,33,15)),1.6);
        double left,right,clock;
        internal RoomStage(){
            Visibility=Visibility.Collapsed;IsHitTestVisible=false;
            needle.Freeze();
        }
        internal void Tick(double t,RecordSpectrum spectrum){
            left=spectrum.Intensity;right=spectrum.Bass;clock=Math.Max(0,t);
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc){
            double w=ActualWidth,h=ActualHeight;
            if(w<=0||h<=0)return;
            var image=photos.Get(Night,LampOff);
            var frame=Frame(w,h);
            double k=frame.Width/1774;
            dc.PushTransform(new MatrixTransform(k,0,0,k,frame.X,frame.Y));
            dc.DrawImage(image,new Rect(0,0,image.PixelWidth,image.PixelHeight));
            // Both photos share the same cabinet lip, dial positions and spindle.
            dc.DrawRectangle(walnut,null,new Rect(0,463,image.PixelWidth,image.PixelHeight-463));
            // The two backlit gauges on the receiver track level and bass.
            dc.DrawLine(needle,new Point(309,304),new Point(298+22*left,284));
            dc.DrawLine(needle,new Point(375,304),new Point(364+22*right,284));
            Pressing.Draw(dc,clock,false);
            dc.Pop();

        }
    }
    readonly RoomStage room=new RoomStage();
    readonly MusicBackdrop backdrop=new MusicBackdrop();
    internal bool LiveControls,RecordViewer;
    double textSize,extraHeight;
    FontWeight lineWeight;
    bool[] phraseStart;
    bool[] measured;
    double audienceZoom;
    double[] audienceWidths;
    void PrepareAudience(){
        // Choose one scale for the entire movie, including exceptional single
        // words that cannot be broken. Use the same metrics on every worker.
        audienceZoom=.78*Math.Min(1,74/(textSize*family.LineSpacing));
        var face=new Typeface(family,FontStyles.Normal,lineWeight,FontStretches.Normal);
        audienceWidths=new double[display.Words.Length];
        for(int i=0;i<audienceWidths.Length;i++){
            string text=display.Words[i].Text;
            var run=new FormattedText(text+" ",System.Globalization.CultureInfo.CurrentCulture,
                Flow(text),face,textSize,Brushes.Black);
            double width=run.WidthIncludingTrailingWhitespace;
            audienceWidths[i]=width;
            audienceZoom=Math.Min(audienceZoom,(WidthUnits-14)/Math.Max(1,width));
        }
    }
    // Measure a source row only when it enters the carousel. These breaks
    // belong to the viewer, never to the arrangement or its timing data.
    void MeasurePhrases(int word){
        if((!RecordViewer&&style!=VideoStyle.Lyrics)||word<0||word>=display.Words.Length||measured[word])return;
        int first=word,end=word+1;
        while(first>0&&!StartsRow(first))first--;
        while(end<display.Words.Length&&!StartsRow(end))end++;
        var face=new Typeface(family,FontStyles.Normal,lineWeight,FontStretches.Normal);
        var widths=new double[end-first];
        double remaining=0;
        for(int i=first;i<end;i++){
            if(style==VideoStyle.Lyrics)widths[i-first]=audienceWidths[i]*audienceZoom;
            else{
                string text=display.Words[i].Text;
                var run=new FormattedText(text+" ",System.Globalization.CultureInfo.CurrentCulture,
                    Flow(text),face,textSize,Brushes.Black);
                widths[i-first]=run.WidthIncludingTrailingWhitespace;
            }
            remaining+=widths[i-first];
            measured[i]=true;
        }
        // Balance adjacent phrases instead of leaving a single trailing word.
        const double limit=WidthUnits-14;
        if(style==VideoStyle.Lyrics){
            // Prefer a nearby punctuation or pause boundary over stranding
            // the first short word of the next clause at the end of a line.
            while(remaining>limit&&first+1<end){
                double target=remaining/Math.Ceiling(remaining/limit);
                double width=0,best=double.MaxValue,chosen=0;
                int cut=first+1;
                for(int i=first;i<end-1;i++){
                    width+=audienceWidths[i]*audienceZoom;
                    if(width>limit+.001)break;
                    var prior=display.Words[i];
                    bool pause=display.Words[i+1].Start-prior.End>=.20||
                        ",.:;!?…،，。".IndexOf(prior.Text.LastOrDefault())>=0;
                    double cost=Math.Abs(width-target)-(pause?limit*.14:0);
                    if(cost<best){best=cost;cut=i+1;chosen=width;}
                }
                phraseStart[cut]=true;
                first=cut;remaining-=chosen;
            }
            return;
        }
        double used=0;
        for(int i=first;i<end;i++){
            double w=widths[i-first];
            double target=remaining/Math.Max(1,Math.Ceiling(remaining/limit));
            if(used>0&&(used+w>limit||remaining>limit&&used+w*.5>target&&remaining-used<=limit)){
                phraseStart[i]=true;
                remaining-=used;used=0;
            }
            used+=w;
        }
    }
    readonly TranslateTransform recordOffset=new TranslateTransform();
    // Calibrated at 149% travel and 140% of the previous shake rate.
    const double DefaultShakeAmount=1.49,DefaultShakeRate=1.19*1.40;
    const double ArtworkShakeRatio=.60;
    double lyricUnit;
    readonly TranslateTransform recordTremor=new TranslateTransform();
    void MoveRecord(Vector offset){
        // The cover sits outside the lyric Viewbox. Convert glyph travel to stage units
        // after font fitting and row zoom, so the ratio survives resizing and export.
        double scale=cover.Visibility==Visibility.Visible&&active!=null?
            lyricUnit*active.Transform.Matrix.M11*ArtworkShakeRatio:0;
        if(recordTremor.X!=offset.X*scale)recordTremor.X=offset.X*scale;
        if(recordTremor.Y!=offset.Y*scale)recordTremor.Y=offset.Y*scale;
    }
    readonly SpinningRecord cover=new SpinningRecord{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top};
    readonly LinearGradientBrush sweep=new LinearGradientBrush();
    readonly GradientStop trail=new GradientStop(),bloom=new GradientStop(),glint=new GradientStop(),rim=new GradientStop();
    readonly GradientStop sung=new GradientStop(),pending=new GradientStop();
    readonly GradientStop surge=new GradientStop(),core=new GradientStop();
    static Color Blend(Color a,Color b,double weight){
        return Color.FromRgb((byte)(a.R+(b.R-a.R)*weight),(byte)(a.G+(b.G-a.G)*weight),(byte)(a.B+(b.B-a.B)*weight));
    }
    // A vertical band gives the colored strokes a luminous center. Layer the
    // timed sweep over that same ink so the trailing letters keep their depth.
    // Two seamless, translucent layers inside the ink. Build the tiles once,
    // then slide them at different speeds using song time, including on seeks.
    static readonly BitmapSource ripples=Water(false),bubbles=Water(true);
    static BitmapSource Water(bool flecks){
        const int width=384,height=128;
        var pixels=new uint[width*height];
        var random=new Random(32);
        if(flecks){
            for(int n=0;n<145;n++){
                double cx=random.NextDouble()*width,cy=height*(.27+.48*random.NextDouble());
                double r=n%8==0?1.85:1.05;
                for(int y=(int)cy-5;y<=(int)cy+5;y++)for(int x=(int)cx-5;x<=(int)cx+5;x++){
                    double dx=x-cx,dy=y-cy,d=(dx*dx+dy*dy)/(r*r);
                    double a=.75*Math.Exp(-d)+.20*Math.Exp(-d*.12);
                    int index=y*width+(x+width)%width;
                    pixels[index]=Math.Max(pixels[index],((uint)(255*a)<<24)|0xFFFFFFu);
                }
            }
        }else{
            for(int x=0;x<width;x++){
                double p=2*Math.PI*x/width;
                double crest=.40+.056*Math.Sin(p*2)+.024*Math.Cos(p*5);
                double wake=.68+.040*Math.Cos(p*3+.7)+.023*Math.Sin(p*6);
                for(int y=0;y<height;y++){
                    double v=(double)y/height;
                    double a=v-crest,b=v-wake;
                    double light=.64*Math.Exp(-a*a*370)+.24*Math.Exp(-a*a*61)
                        +.79*Math.Exp(-b*b*640)+.34*Math.Exp(-b*b*82);
                    light*=.75+.24*Math.Cos(3*p+v*9);
                    pixels[y*width+x]=((uint)(255*Math.Min(1,light))<<24)|0xFFFFFFu;
                }
            }
        }
        var image=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);
        image.Freeze();return image;
    }
    // Tile the light patterns seamlessly. Their pixels are shared between
    // stages. Only the phase and intensity change with playback.
    static readonly Lazy<BitmapSource> curtains=new Lazy<BitmapSource>(()=>Sky(false));
    static readonly Lazy<BitmapSource> stars=new Lazy<BitmapSource>(()=>Sky(true));
    static BitmapSource Sky(bool starry){
        const int width=320,height=112;
        var pixels=new uint[width*height];
        if(starry){
            var random=new Random(150);
            for(int n=0;n<96;n++){
                int x=random.Next(width),y=random.Next(24,89);
                bool bright=n%6==0;
                int reach=bright?9:3;
                for(int a=-reach;a<=reach;a++)for(int b=-reach;b<=reach;b++){
                    double r2=a*a+b*b;
                    double light=bright?.52*Math.Exp(-r2*.065)+.9*Math.Exp(-Math.Min(a*a,b*b)*1.7-r2*.042):.86*Math.Exp(-r2*.56);
                    uint color=bright?0xFFFFD6u:0xF1F8FFu;
                    int k=(y+b)*width+(x+a+width)%width;
                    pixels[k]=Math.Max(pixels[k],((uint)(255*Math.Min(1,light))<<24)|color);
                }
            }
        }else{
            for(int x=0;x<width;x++){
                double p=2*Math.PI*x/width;
                double crest=.49+.13*Math.Sin(p)+.06*Math.Sin(3*p+.9);
                for(int y=0;y<height;y++){
                    double v=(double)y/height;
                    double h=v-crest;
                    double ray=.77+.13*Math.Cos(13*p+v*4)+.10*Math.Cos(25*p+v*8);
                    double alpha=.86*Math.Exp(-h*h*41)+.60*Math.Exp(-h*h*1100)+.53*Math.Exp(-(h-.23)*(h-.23)*58);
                    var c=Blend(Color.FromRgb(148,94,255),Color.FromRgb(85,255,222),.5+.5*Math.Cos(p*2+v*5));
                    c=Blend(c,Colors.White,.61*Math.Exp(-h*h*1250));
                    pixels[y*width+x]=((uint)(255*Math.Min(1,alpha*ray))<<24)|((uint)c.R<<16)|((uint)c.G<<8)|c.B;
                }
            }
        }
        var image=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);
        image.Freeze();return image;
    }
    static ImageBrush Stream(BitmapSource source){
        return new ImageBrush(source){TileMode=TileMode.Tile,Stretch=Stretch.Fill};
    }
    readonly ImageBrush currentFlow=Stream(ripples),glimmers=Stream(bubbles);
    readonly RectangleGeometry tile=new RectangleGeometry(new Rect(0,0,1,1));
    void LavaAt(ImageBrush flow,ImageBrush cracks,Row row,double time,double force){
        // Use the row direction for the whole line. Punctuation or a change
        // of script in the next word must not reverse the texture clock.
        double phase=SystemParameters.ClientAreaAnimation?.65*time*(row!=null&&row.Line.FlowDirection==FlowDirection.RightToLeft?-1:1):0;
        double t=Math.Abs(phase);
        flow.Viewport=new Rect((phase*.073)%1,.045*Math.Sin(t*1.22),1,1);
        cracks.Viewport=new Rect((-phase*.041)%1,-(t*.056)%1,1,1);
        flow.Opacity=(paperInk?.56:.86)+.12*force;
        cracks.Opacity=(paperInk?.32:.53)+.12*force;
    }
    void FlowInk(double time,double force,bool rtl){
        double direction=rtl?-1:1;
        double phase=SystemParameters.ClientAreaAnimation?direction*time:0;
        if(effect=="Prism"||effect=="Quicksilver"||effect=="Neon Pulse"||effect=="Phoenix"){
            bool fire=effect=="Phoenix",pulse=effect=="Neon Pulse",metal=effect=="Quicksilver";
            double speed=fire?.19:pulse?.26:metal?.13:.10;
            double drift=fire?.068:metal?.048:.023;
            currentFlow.Viewport=new Rect((phase*speed)%1,drift*Math.Sin(Math.Abs(phase)*speed*15),1,1);
            glimmers.Viewport=new Rect((phase*(metal?.33:fire?.31:pulse?-.17:.24))%1,fire?-(Math.Abs(phase)*.25)%1:0,1,1);
            currentFlow.Opacity=(paperInk?.46:.83)+.15*force;
            glimmers.Opacity=(paperInk?.42:1)*(pulse?.22+.31*force:fire?.48+.37*force:.67+.22*force);
            return;
        }
        if(effect=="Aurora"){
            currentFlow.Viewport=new Rect((phase*.19)%1,.062*Math.Sin(phase*2.6),1,1);
            glimmers.Viewport=new Rect((-phase*.31)%1,.055*Math.Cos(phase*2),1,1);
            currentFlow.Opacity=paperInk?.60:.94+.06*force;
            glimmers.Opacity=.25+.13*force;
            return;
        }
        if(effect=="Starlight"){
            currentFlow.Viewport=new Rect((phase*.10)%1,.036*Math.Sin(phase*2),1,1);
            glimmers.Viewport=new Rect((-phase*.24)%1,.046*Math.Cos(phase*1.8),1,1);
            currentFlow.Opacity=.88+.11*Math.Sin(phase*6);
            glimmers.Opacity=.35+.17*Math.Cos(phase*5);
            return;
        }
        currentFlow.Viewport=new Rect((phase*.42)%1,.043*Math.Sin(phase*3.2),1,1);
        glimmers.Viewport=new Rect((phase*.67)%1,.024*Math.Sin(phase*4.3),1,1);
        currentFlow.Opacity=paperInk?.22:.48+.13*force;
        glimmers.Opacity=paperInk?.21:.43+.18*force;
    }
    bool paperInk;
    LinearGradientBrush mineGlass,secondGlass;
    Brush mineLit,secondLit,mineDone,secondDone;
    Brush Settled(PartRole role){
        // Plain lyric videos still use the stage's singer colors, without a moving fill.
        if(style==VideoStyle.Lyrics)return RoleInk(role);
        if(!Karaoke)return unsungInk;
        return Arrangement.RoleFor(role)==PartRole.Me?mineDone:secondDone;
    }
    static Brush StillInk(Brush brush,LinearGradientBrush glass){
        if(glass==null)return brush;
        var still=glass.CloneCurrentValue();still.Freeze();return still;
    }
    readonly GeometryDrawing underlay=new GeometryDrawing();
    readonly DrawingBrush litSweep=new DrawingBrush();
    readonly DrawingBrush plainSweep=new DrawingBrush();
    DrawingBrush WordPaint{get{return effects?litSweep:plainSweep;}}
    // A Run can produce several glyph runs around punctuation. Relative
    // brushes restart on every piece, so use one viewport in line coordinates.
    void PlaceSweep(Row row,int index){
        PlaceInk(WordPaint,row,index);
    }
    static void PlaceInk(DrawingBrush brush,Row row,int index){
        Rect box=row.Boxes[index];
        if(box.Width<=0||box.Height<=0){
            brush.ViewportUnits=BrushMappingMode.RelativeToBoundingBox;
            brush.Viewport=new Rect(0,0,1,1);
            return;
        }
        if(row.Line.FlowDirection==FlowDirection.RightToLeft)
            box.X=row.Line.RenderSize.Width-box.Right;
        brush.ViewportUnits=BrushMappingMode.Absolute;
        brush.Viewport=box;
    }
    Brush Lit(PartRole role){return Arrangement.RoleFor(role)==PartRole.Me?mineLit:secondLit;}
    // Completed words need exactly the same viewport as the fill brush.
    // Otherwise WPF remaps the molten seams to each individual glyph run.
    Brush SungWord(Row row,int i){
        var ink=Lit(display.Words[i].Role);
        if(effect!="Lava")return ink;
        int k=i-row.First;
        if(row.LavaWords==null)row.LavaWords=new DrawingBrush[row.Words.Length];
        if(row.LavaWords[k]==null){
            var brush=new DrawingBrush(new GeometryDrawing(ink,null,tile)){TileMode=TileMode.FlipXY};
            PlaceInk(brush,row,k);
            row.LavaWords[k]=brush;
        }
        return row.LavaWords[k];
    }
    void FinishRow(Row row){
        if(!effects||effect!="Lava"){
            for(int i=row.First;i<=row.Last;i++)
                row.Words[i-row.First].Foreground=Settled(display.Words[i].Role);
            return;
        }
        // Take one snapshot per singer, shared by all the word viewports.
        // Keep the pattern during the exit without animating a cached line.
        var flow=Stream((BitmapSource)currentFlow.ImageSource);
        var cracks=Stream((BitmapSource)glimmers.ImageSource);
        LavaAt(flow,cracks,row,display.Words[row.Last].End,0);
        DrawingBrush lead=null,reply=null;
        for(int i=row.First;i<=row.Last;i++){
            bool me=Arrangement.RoleFor(display.Words[i].Role)==PartRole.Me;
            var ink=me?lead:reply;
            if(ink==null){
                ink=LayeredInk(me?mineDone:secondDone,flow,cracks);
                ink.Freeze();
                if(me)lead=ink;else reply=ink;
            }
            var brush=new DrawingBrush(new GeometryDrawing(ink,null,tile)){TileMode=TileMode.FlipXY};
            PlaceInk(brush,row,i-row.First);
            brush.Freeze();
            row.Words[i-row.First].Foreground=brush;
        }
        row.LavaWords=null;
    }
    static Color Saturate(Color color){
        double low=Math.Min(color.R,Math.Min(color.G,color.B));
        double high=Math.Max(color.R,Math.Max(color.G,color.B));
        if(high-low<12)return color;
        double scale=255/(high-low);
        return Color.FromRgb((byte)Math.Round((color.R-low)*scale),
            (byte)Math.Round((color.G-low)*scale),(byte)Math.Round((color.B-low)*scale));
    }
    Brush LitInk(SolidColorBrush ink,bool paper,out LinearGradientBrush glass){
        glass=null;
        if(!effects)return ink;
        var c=ink.Color;
        var edge=Blend(c,Saturate(c),paper?.11:.32);
        if(effect=="Starlight")edge=Blend(edge,Color.FromRgb(72,39,175),.53);
        if(effect=="Aurora")edge=Blend(edge,Color.FromRgb(69,95,229),.21);
        var depth=Blend(edge,Colors.Black,.035);
        var luminous=Color.FromRgb((byte)Math.Sqrt(edge.R*255),(byte)Math.Sqrt(edge.G*255),(byte)Math.Sqrt(edge.B*255));
        glass=new LinearGradientBrush{StartPoint=new Point(.5,0),EndPoint=new Point(.5,1)};
        glass.GradientStops.Add(new GradientStop(Blend(c,Colors.Black,paper?.07:.14),.20));
        glass.GradientStops.Add(new GradientStop(edge,.38));
        glass.GradientStops.Add(new GradientStop(depth,.50));
        glass.GradientStops.Add(new GradientStop(paper?c:Blend(c,luminous,.32),.65));
        glass.GradientStops.Add(new GradientStop(starry?Blend(c,Color.FromRgb(255,230,143),.8):Blend(c,StudioColors.StageLight,paper?.12:.29),.79));
        glass.GradientStops.Add(new GradientStop(edge,.88));
        return LayeredInk(glass,currentFlow,glimmers);
    }
    DrawingBrush LayeredInk(Brush glass,ImageBrush flow,ImageBrush cracks){
        var layers=new DrawingGroup();
        layers.Children.Add(new GeometryDrawing(glass,null,tile));
        layers.Children.Add(new GeometryDrawing(flow,null,tile));
        layers.Children.Add(new GeometryDrawing(cracks,null,tile));
        return new DrawingBrush(layers);
    }
    int lastStrength=-1;
    void LightBand(double force){
        // Ease the luminous center wider across already sung strokes as well.
        // Quantize the slow response to avoid repainting settled rows on jitter.
        int strength=(int)Math.Round(force*40);
        if(!effects||strength==lastStrength)return;
        lastStrength=strength;
        double spread=strength*.002;
        double lift=strength*(paperInk?.001:.0025);
        SetBand(mineGlass,spread,lift);
        SetBand(secondGlass,spread,lift);
    }
    static void SetBand(LinearGradientBrush ink,double spread,double lift){
        var depth=Blend(ink.GradientStops[1].Color,Colors.Black,.035);
        ink.GradientStops[2].Color=Blend(depth,StudioColors.StageLight,lift);
        ink.GradientStops[1].Offset=.38-spread;
        ink.GradientStops[3].Offset=.65+spread;
    }
    // Paint only the foreground of the active run. The bright center sits
    // between a saturated trail and a contrasting edge against the next letter.
    void FillColors(Color color,Color text){
        trail.Color=sung.Color=color;
        pending.Color=text;
        if(!effects){
            surge.Color=bloom.Color=glint.Color=core.Color=rim.Color=color;
            return;
        }
        if(room.Visibility==Visibility.Visible||tv.Visibility==Visibility.Visible){
            // Continue the same singer hue right to the sweep boundary.
            trail.Color=Color.FromArgb(0,color.R,color.G,color.B);
            surge.Color=bloom.Color=glint.Color=core.Color=sung.Color=rim.Color=color;
            return;
        }
        if(effect=="Lava"){
            // Reveal the moving texture directly up to the unsung letters.
            trail.Color=surge.Color=bloom.Color=glint.Color=core.Color=sung.Color=rim.Color=Color.FromArgb(0,text.R,text.G,text.B);
            return;
        }
        bool dark=score.Color!=0||StudioColors.Get("Panel").Color.R<=145;
        surge.Color=Blend(color,Saturate(color),dark?.98:.62);
        trail.Color=Color.FromArgb(0,surge.Color.R,surge.Color.G,surge.Color.B);
        bloom.Color=Blend(surge.Color,StudioColors.StageLight,dark?.61:.41);

        if(effect=="Phoenix")bloom.Color=Color.FromRgb(255,173,55);
        if(effect=="Neon Pulse")bloom.Color=Color.FromRgb(58,245,255);
        if(effect=="Prism")bloom.Color=Color.FromRgb(255,166,242);
        if(effect=="Quicksilver")bloom.Color=Color.FromRgb(218,236,255);
        if(effect=="Starlight")bloom.Color=Color.FromRgb(255,219,124);
        if(effect=="Aurora")bloom.Color=Color.FromRgb(117,255,237);
        glint.Color=core.Color=dark?StudioColors.StageLight:Blend(surge.Color,StudioColors.StageLight,.88);
        // A thin, dark leading edge separates the light from unsung text.
        sung.Color=rim.Color=Blend(surge.Color,Colors.Black,dark?.72:.80);
    }
    double lastTime;
    Arrangement score,display;int previous=-1,mixMode;
    Run[] runs;int left,right;
    internal static FlowDirection Flow(string line){return Regex.IsMatch(line??"",@"^[^\p{L}]*[\u0590-\u08FF]")?FlowDirection.RightToLeft:FlowDirection.LeftToRight;}
    public LyricStage(){
        CornerRadius=new CornerRadius(14);
        // Reserve the same row above the lyrics for every arrangement.
        // One cue centers itself. Overlapping cues follow the singer labels.
        var counts=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,
            FlowDirection=FlowDirection.LeftToRight};
        foreach(var cue in new[]{solo,mine,second}){
            cue.Count.FontSize=46;
            cue.Count.Margin=new Thickness(16,0,16,0);
            counts.Children.Add(cue.Count);
        }
        countSlot.Children.Add(counts);
        var layers=new Grid();
        lightCue=new CueLight(this);
        layers.Children.Add(lyrics);layers.Children.Add(lightCue);
        lyricBlock.Children.Add(countSlot);lyricBlock.Children.Add(layers);
        holder.Child=lyricBlock;holder.RenderTransform=lyricOffset;Background=bg;
        body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        body.RowDefinitions.Add(new RowDefinition());
        band.ColumnDefinitions.Add(new ColumnDefinition());
        band.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        band.ColumnDefinitions.Add(new ColumnDefinition());
        band.RenderTransform=recordOffset;
        cover.RenderTransform=recordTremor;
        Grid.SetColumn(cover,1);Grid.SetColumn(second,2);
        Grid.SetColumn(second.Aura,2);
        band.Children.Add(mine.Aura);band.Children.Add(second.Aura);
        band.Children.Add(mine);band.Children.Add(cover);band.Children.Add(second);
        Grid.SetRowSpan(tv,2);body.Children.Add(tv);
        Grid.SetRowSpan(room,2);body.Children.Add(room);
        Grid.SetRowSpan(backdrop,2);body.Children.Add(backdrop);
        body.Children.Add(band);Grid.SetRow(holder,1);body.Children.Add(holder);
        Grid.SetRowSpan(tape.Captions,2);body.Children.Add(tape.Captions);
        Grid.SetRowSpan(tape,2);body.Children.Add(tape);
        Child=body;
        holder.Margin=new Thickness(14,0,14,0);
        sweep.GradientStops.Add(trail);sweep.GradientStops.Add(surge);sweep.GradientStops.Add(bloom);
        sweep.GradientStops.Add(glint);sweep.GradientStops.Add(core);
        sweep.GradientStops.Add(sung);sweep.GradientStops.Add(rim);sweep.GradientStops.Add(pending);
        tile.Freeze();
        underlay.Geometry=tile;
        var layersOfInk=new DrawingGroup();
        layersOfInk.Children.Add(underlay);
        layersOfInk.Children.Add(new GeometryDrawing(sweep,null,tile));
        litSweep.Drawing=layersOfInk;
        plainSweep.Drawing=new GeometryDrawing(sweep,null,tile);
        plainSweep.TileMode=litSweep.TileMode=TileMode.FlipXY;
        RenderOptions.SetBitmapScalingMode(cover,BitmapScalingMode.HighQuality);
        SizeChanged+=delegate{Place();};
        Unloaded+=delegate{StopMotion();};
    }
    internal void Artwork(Singlight.Project song,int decodeWidth=640){
        ImageBrush artwork=null;
        // The image is optional. Decode once per song and release the file
        // before playback so the project can still be moved or removed.
        try{
            string path=Singlight.YouTube.ProjectCover(song);
            if(File.Exists(path))using(var stream=File.OpenRead(path)){
                var image=new BitmapImage();
                image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;
                image.DecodePixelWidth=decodeWidth;image.EndInit();image.Freeze();
                var brush=new ImageBrush(image){Stretch=Stretch.UniformToFill};brush.Freeze();
                artwork=brush;
            }
        }catch(Exception ex){
            if(ex is OutOfMemoryException||ex is AccessViolationException)throw;
        }
        cover.SetPicture(artwork);backdrop.Restart();
        Place();
    }
    protected override Size ArrangeOverride(Size finalSize){
        Size result=base.ArrangeOverride(finalSize);
        if(score!=null&&tv.Visibility!=Visibility.Visible&&band.Visibility==Visibility.Visible&&cover.RenderSize.Height>0){
            // Measure the lyric block after the Viewbox has scaled and centered
            // the text. Moving only the drawing keeps the lyric layout unchanged.
            double cue=style==VideoStyle.NoLyrics?body.RenderSize.Height:lyricBlock.TranslatePoint(new Point(),body).Y-lyricOffset.Y;
            double diameter=cover.RenderSize.Height;
            double center=band.Margin.Top+diameter/2;
            double safeTop=LiveControls&&body.RenderSize.Width<1050?57:0;
            // The outer tips of the spectrum can reach 62% of the diameter.
            double target=Math.Max(safeTop+diameter*.62,cue*.5);
            recordOffset.Y=target-center;
            backdrop.CenterOn(target,diameter*.5);
        }
        // Convert the visible limits to lyric coordinates after layout.
        // The Viewbox may leave considerable space above and below the text.
        if(score!=null&&body.ActualHeight>0&&lyrics.ActualHeight>0){
            double origin=lyrics.TranslatePoint(new Point(),body).Y;
            double unit=(lyrics.TranslatePoint(new Point(0,180),body).Y-origin)/180;
            lyricUnit=unit;
            if(unit>.0001){
                double limit=body.ActualHeight;
                // Translate after the Viewbox has fit the text. Both zoom and
                // the background anchor stay fixed while the slider moves.
                origin-=lyricOffset.Y;
                double shift=0;
                if(tv.Visibility!=Visibility.Visible&&style!=VideoStyle.NoLyrics){
                    double down=Math.Max(0,limit-origin-lyrics.Height*unit);
                    double up=Math.Max(0,origin-(Karaoke?62:0)*unit);
                    double fraction=Math.Max(-1,Math.Min(1,(score.Height-50)/45));
                    shift=fraction*(fraction<0?Math.Min(up,limit*.44):down);
                }
                lyricOffset.Y=shift;
                origin+=shift;
                if(tv.Visibility==Visibility.Visible){
                    // Clip incoming lines at the glass, even during a rapid seek.
                    var screen=Television.Frame(body.ActualWidth,body.ActualHeight,tv.Export);
                    limit=screen.Top+.80*screen.Height;
                    double y=holder.TranslatePoint(new Point(),body).Y;
                    holder.Clip=new RectangleGeometry(new Rect(0,screen.Top+.18*screen.Height-y,holder.ActualWidth,.62*screen.Height));
                }else holder.Clip=null;
                double bottom=(limit-origin)/unit;
                double rim=band.Visibility==Visibility.Visible?
                    cover.TranslatePoint(new Point(0,cover.ActualHeight*1.10-recordTremor.Y),body).Y:origin;
                double edge=Math.Min(0,(rim-origin)/unit);
                if(bottom!=stageBottom||edge!=artworkEdge){
                    stageBottom=bottom;artworkEdge=edge;
                    if(active!=null&&progress>=0)PositionRows();
                }
            }
        }
        return result;
    }
    internal void RepositionLyrics(){
        if(tv.Visibility==Visibility.Visible)Place();
        InvalidateArrange();
    }
    internal void RefreshLineSpacing(){
        if(active==null||progress<0)return;
        PositionRows();
        lightCue.InvalidateVisual();
    }
    void Place(){
        if(score==null)return;
        double w=ActualWidth,h=ActualHeight;
        body.Clip=new RectangleGeometry(new Rect(0,0,w,h),CornerRadius.TopLeft,CornerRadius.TopLeft);
        if(tv.Visibility==Visibility.Visible){
            var r=Television.Frame(w,h,tv.Export);
            double left=r.Left+r.Width*.235;
            double right=w-r.Right+r.Width*.235;
            recordOffset.Y=0;
            band.Visibility=duet?Visibility.Visible:Visibility.Collapsed;
            band.Height=r.Height*.11;
            band.Margin=new Thickness(left,r.Top+r.Height*.195,right,0);
            cover.Width=cover.Height=0;cover.Margin=new Thickness(0);
            double tvFont=Math.Max(1,Math.Min(r.Width*.026,r.Height*.055));
            mine.Fit("Your turn",tvFont);second.Fit("Second singer",tvFont);
            mine.Aura.MaxWidth=second.Aura.MaxWidth=r.Width*.23;
            double tvShift=(score.Height-50)*r.Height*.002;
            double tvTop=(duet?.32:.22)+tvShift/Math.Max(1,r.Height);
            holder.Margin=new Thickness(left,r.Top+r.Height*tvTop,right,h-r.Bottom+r.Height*.22-tvShift);
            backdrop.CenterOn(r.Top+r.Height*.45,r.Height*.3);
            return;
        }
        if(style==VideoStyle.NoLyrics){
            // Center both the record and the origin of the background effects.
            double diameter=Math.Floor(.67*Math.Min(w,h));
            band.Visibility=Visibility.Visible;
            band.Height=cover.Width=cover.Height=diameter;
            band.Margin=new Thickness(0,(h-diameter)/2,0,0);
            cover.Margin=new Thickness(0);
            return;
        }
        // Leave the upper-right controls clear in a narrow split pane.
        // On wider stages use the top margin for the spectrum itself.
        double buttons=LiveControls&&w<1050?57:8;
        double space=Math.Max(0,h-buttons);
        double side=Math.Floor(Math.Min(w*.56,Math.Min(h*.395,space*.46)));
        // Make room above tall lines without letting the Viewbox undo
        // the requested zoom on a short, wide viewer.
        if(RecordViewer)side*=Math.Max(.66,1-extraHeight*.004);
        double available=w;
        if(duet)side=Math.Min(side,Math.Max(64,Math.Floor((available-152)/1.26)));
        double slack=Math.Max(0,space-side*1.32-w*.33-2*extraHeight*available/WidthUnits);
        double top=buttons+side*.137+slack*.34;
        double gap=Math.Max(12,side*.14)+slack*.09;
        double bottom=Math.Max(6,h*.014)+slack*.57;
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
        double width=Math.Max(1,(available-side-2*pad)*.5-6);
        mine.Aura.MaxWidth=second.Aura.MaxWidth=width+15;
        double desired=Math.Max(20,side*.145*Math.Sqrt(scale));
        bool split=width<Math.Min(180,desired*6.7);
        double font=Math.Max(1,Math.Min(desired,width/(split?3.65:7.2)));
        mine.Fit(split?"Your\nturn":"Your turn",font);
        second.Fit(split?"Second\nsinger":"Second singer",font);
        const double margin=14;
        holder.Margin=new Thickness(margin,side>=62?0:buttons,margin,bottom);
    }
    double scale=1;
    internal int DisplayPercent{get{return (int)Math.Round(scale*100);}}
    internal static int SizeButtons(Button smaller,Button larger,int percent){
        percent=Math.Max(50,Math.Min(180,percent));
        smaller.IsEnabled=percent>50;
        larger.IsEnabled=percent<180;
        string info=" ("+percent+"%)"+(smaller.ContextMenu==null?"":"\nRight-click for song appearance");
        smaller.ToolTip="Smaller lyrics"+info;
        larger.ToolTip="Larger lyrics"+info;
        return percent;
    }
    VideoStyle style;
    bool Karaoke{get{return style==VideoStyle.Karaoke;}}
    int sceneDensity;
    internal void PrepareExport(VideoStyle choice=VideoStyle.Karaoke,int density=1){
        sceneDensity=density;
        cover.Exporting=true;
        tv.Export=tape.Export=tape.Captions.Export=true;
        style=choice;
    }
    internal void SetScale(int percent){
        scale=Math.Max(.50,Math.Min(1.8,percent*.01));
        if(score!=null){Reset(score,mixMode);Paint(lastTime);}
    }
    // Keep both singers on the cue clock. Only the carousel uses this view,
    // so skipped words never enter the preview, history or text measurement.
    internal static Arrangement ShownLyrics(Arrangement a,int mode,out bool duet){
        duet=a.Words.Any(w=>Arrangement.RoleFor(w.Role)==PartRole.Me)&&
             a.Words.Any(w=>Arrangement.RoleFor(w.Role)==PartRole.Backing);
        return duet&&PartPlan.PlaysSecondSinger(mode,true)?MyLines(a):a;
    }
    static Arrangement MyLines(Arrangement song){
        var words=new System.Collections.Generic.List<PartWord>();
        bool skipped=false;
        foreach(var w in song.Words){
            if(Arrangement.RoleFor(w.Role)!=PartRole.Me){skipped=true;continue;}
            var token=w;
            if(skipped&&words.Count>0&&words[words.Count-1].Row==w.Row){
                // A reply inside a shared line must keep its own entrance.
                token=w.Copy();token.BreakBefore=true;
            }
            words.Add(token);skipped=false;
        }
        return new Arrangement{Words=words.ToArray()};
    }
    internal void SetMode(int mode){
        if(mode!=mixMode&&score!=null)Reset(score,mode);
    }
    // Render the small repeating patterns once. Playback only moves the brushes.
    static double Stripe(double d,double width){
        double n=d/width;
        return Math.Exp(-n*n);
    }
    static BitmapSource Pattern(string name){
        const int width=320,height=112;
        var pixels=new uint[width*height];
        for(int x=0;x<width;x++){
            double u=(x+.5)/width,p=2*Math.PI*u;
            double wave=.51+.079*Math.Sin(2*p)+.045*Math.Sin(5*p+.2)+.018*Math.Sin(13*p);
            double bar=(Math.Floor(u*24)+.5)*2*Math.PI/24;
            double amplitude=.06+.16*Math.Abs(Math.Cos(3*bar)+.36*Math.Cos(8*bar));
            for(int y=0;y<height;y++){
                double v=(y+.5)/height,alpha;
                Color c;
                switch(name){
                case "Prism":
                    // Periwinkle, opal and rose facets with slanted cuts.
                    double a=u*5+v*.79,b=u*3-v*1.42;
                    double cut=a-Math.Floor(a),fold=b-Math.Floor(b);
                    double hue=p+v*1.25+(cut>fold?.44:-.44);
                    c=Blend(Color.FromRgb(148,116,255),Color.FromRgb(85,252,255),.5+.5*Math.Cos(hue));
                    c=Blend(c,Color.FromRgb(255,130,221),.5+.5*Math.Sin(hue));
                    c=Blend(c,Colors.White,.72*Stripe(cut-.06,.057)+.2*fold);
                    alpha=.39+.45*(cut>fold?1-cut:fold);
                    break;
                case "Lava":
                case "Fissures":
                    // Periodic warped contours keep both seams of each tile invisible.
                    double r=2*Math.PI*v;
                    double xw=p+.17*Math.Sin(3*p+2*r)+.055*Math.Cos(9*p-3*r);
                    double yw=r+.39*Math.Sin(3*p-r)+.16*Math.Cos(8*p+3*r);
                    double d=Math.Sin(4*xw+yw)+.72*Math.Cos(2*yw-xw)+.31*Math.Sin(9*xw-2*yw);
                    // Bake a gradual red falloff and a fine amber core into the
                    // tile. Nothing luminous is attached to the advancing edge.
                    double molten=Stripe(d,.65),seam=Stripe(d,.21);
                    c=Blend(Color.FromRgb(111,12,5),Color.FromRgb(235,55,4),molten);
                    c=Blend(c,Color.FromRgb(255,151,31),seam);
                    alpha=.48+.52*molten;
                    if(name=="Fissures"){
                        double crack=Math.Sin(6*xw-yw)+.81*Math.Cos(yw+3*xw);
                        double core=Stripe(crack,.13);
                        c=Blend(Color.FromRgb(241,42,4),Color.FromRgb(255,135,18),core);
                        alpha=.58*core+.42*Stripe(crack,.38);
                    }
                    break;
                case "Phoenix":
                    // Amber tongues curl up from the baseline.
                    double q=p+.36*Math.Sin(p*3+v*6)+.18*Math.Cos(5*p-v*4);
                    double heat=v+.11*Math.Sin(q*4)+.055*Math.Cos(q*9)+.035*Math.Sin(q*15);
                    c=Blend(Color.FromRgb(255,58,59),Color.FromRgb(255,166,17),Fade((heat-.28)*3.5));
                    c=Blend(c,Color.FromRgb(255,255,202),Fade((heat-.58)*4.1));
                    alpha=.9*Fade((heat-.18)*3.2);
                    break;
                case "Neon Pulse":
                    // A fine trace across a moving bank of luminous bars.
                    double h=v-wave;
                    double bars=Fade((amplitude-Math.Abs(v-.52))*48)*Fade((.44-Math.Abs(u*24%1-.5))*12);
                    c=Blend(Color.FromRgb(85,62,230),Color.FromRgb(8,242,254),bars);
                    c=Blend(c,Colors.White,.75*Stripe(h,.023)+.23*Stripe(h,.08));
                    alpha=.36+.36*bars+.56*Stripe(h,.045);
                    break;
                case "Quicksilver":
                    // Two curved reflections with a fine bright horizon.
                    double t=v+.071*Math.Sin(p*2+v*3)+.035*Math.Cos(3*p-v*5);
                    double light=.91*Stripe(t-.44,.076)+.60*Stripe(t-.69,.113);
                    c=Blend(Color.FromRgb(44,62,102),Color.FromRgb(240,251,255),Math.Min(1,light));
                    alpha=.18+.53*Stripe(t-.44,.095)+.48*Stripe(t-.535,.04)+.31*Stripe(t-.73,.125);
                    break;
                default:
                    // A separate pair of moving highlights for reflective finishes.
                    double line=Math.Sin((p-v*1.1)*.5);
                    c=Colors.White;
                    alpha=.89*Stripe(line,.086)+.24*Stripe(line,.32)+.49*Stripe(line-.31,.055);
                    break;
                }
                pixels[y*width+x]=((uint)(255*Math.Min(1,alpha))<<24)|((uint)c.R<<16)|((uint)c.G<<8)|c.B;
            }
        }
        var image=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);
        image.Freeze();return image;
    }
    static readonly Lazy<BitmapSource> fissures=new Lazy<BitmapSource>(()=>Pattern("Fissures"));
    static readonly Lazy<BitmapSource> sheen=new Lazy<BitmapSource>(()=>Pattern("Sheen"));
    internal sealed class FillOption {
        public string Name{get;private set;}
        public string Hint{get;private set;}
        readonly Lazy<BitmapSource> texture;
        public BitmapSource Texture{get{return texture.Value;}}
        internal FillOption(string name,string hint,Func<BitmapSource> make=null){
            Name=name;Hint=hint;texture=new Lazy<BitmapSource>(make??(()=>Pattern(name)));
        }
        public override string ToString(){return Name;}
    }
    internal static readonly FillOption[] FillOptions={
        new FillOption("Simple","Plain timed color without shading or sparkles.",()=>null),
        new FillOption("Liquid Light","Flowing light and fine bubbles.",()=>ripples),
        new FillOption("Aurora","Soft curtains of turquoise and violet.",()=>curtains.Value),
        new FillOption("Starlight","Small golden stars that twinkle inside the letters.",()=>stars.Value),
        new FillOption("Prism","Opal facets with a traveling flash of light."),
        new FillOption("Phoenix","Flame and golden embers that rise with the music."),
        new FillOption("Neon Pulse","A bright waveform gliding over electric blue bars."),
        new FillOption("Quicksilver","Polished silver reflections tinted by the singer’s color."),
        new FillOption("Lava","Slow currents of molten rock with deep amber seams.")
    };
    internal static readonly string[] FillStyles=FillOptions.Select(o=>o.Name).ToArray();

    // The audio clock and words are never throttled. Only decorative layers
    // respond to sustained missed presentation intervals. Ignore stalls on
    // first layout, seeks, resizing or resuming from a minimized window.
    internal sealed class PreviewBudget {
        internal int Level{get;private set;}
        readonly int floor;
        double span,headroom,deadline;
        int frames;
        internal PreviewBudget(int initial){floor=Level=initial;}
        internal void Restart(){span=deadline=0;frames=0;}
        internal bool Observe(double elapsed){
            if(elapsed<=0||elapsed>.25){Restart();headroom=0;return false;}
            span+=elapsed;frames++;
            if(span<.85||frames<6)return false;
            double mean=span/frames;
            int next=Level;
            if(mean>.026&&Level<2)next=mean>.042?2:Level+1;
            if(mean<.019&&Level>floor){
                headroom+=span;
                if(headroom>7)next--;
            }else headroom=0;
            span=0;frames=0;
            if(next==Level)return false;
            Level=next;headroom=deadline=0;return true;
        }
        internal bool SceneDue(double time){
            if(Level==0)return true;
            double step=Level==1?1.0/30:1.0/24;
            if(deadline>0&&time<deadline-.001&&time>deadline-step-.001)return false;
            deadline=deadline>0&&time>=deadline-.001&&time<deadline+step?deadline+step:time+step;
            return true;
        }
    }
    PreviewBudget previewBudget;
    bool leanTV,coveredSky;
    void ApplyBudget(){
        int level=previewBudget.Level;
        backdrop.PreviewLevel=level;
        bool software=RenderOptions.ProcessRenderMode==System.Windows.Interop.RenderMode.SoftwareOnly||(RenderCapability.Tier>>16)==0;
        // Never put the glyphs or cue in a reduced resolution bitmap.
        double k=level==2?.58:level==1?.78:1;
        cover.CacheMode=software?null:new BitmapCache(Math.Max(.8,k));
        backdrop.CacheMode=software||level>0&&Preferences.Data.ActiveScene>0?null:new BitmapCache(k);
        RenderOptions.SetBitmapScalingMode(cover,level==0?BitmapScalingMode.HighQuality:BitmapScalingMode.Linear);
        // Caching a changing layer in software adds a full-screen copy.
        cover.Lightweight=level>0;
        leanTV=level==2;
        tape.SimpleGlass=level>0;
        tape.InvalidateVisual();
        if(tv.Visibility==Visibility.Visible)TelevisionInk(true);
    }
    bool effects,showBall,starry,outerGlow;
    string effect;
    internal void Reset(Arrangement a,int mode=0){
        DeckOff();
        StopMotion();
        MoveRecord(new Vector());
        backdrop.SetHellscape(new Vector(),0);
        score=a;previous=-1;runs=null;
        var option=FillOptions.FirstOrDefault(o=>o.Name==Preferences.Data.ActiveEffect)??FillOptions[1];
        effect=option.Name;
        outerGlow=Karaoke&&Preferences.Data.OuterGlow;
        currentFlow.ImageSource=option.Texture;
        glimmers.ImageSource=effect=="Lava"?fissures.Value:effect=="Prism"||effect=="Quicksilver"?sheen.Value:bubbles;
        effects=Karaoke&&effect!="Simple";
        showBall=Karaoke&&!Preferences.Data.HideCueBall;
        starry=effects&&effect=="Starlight";
        lightCue.Visibility=showBall||starry?Visibility.Visible:Visibility.Collapsed;
        family=Face(a.Font);
        mixMode=mode;
        // The lyric video is for the audience, so keep the replies too.
        // Never edit the arrangement used to render the soundtrack.
        duet=false;
        display=Karaoke?ShownLyrics(a,mode,out duet):a;
        var choice=LyricFontChoice.Current;
        var font=choice==null?null:choice.Bundled;
        double size=score.Size*scale;
        double faceScale=font==null?1:font.Scale;
        textSize=Math.Max(12,Math.Min(130,size*faceScale));
        lineWeight=font!=null?font.At((int)Math.Round(size)):LiveControls?FontWeights.Normal:FontWeights.SemiBold;
        if(RecordViewer||style==VideoStyle.Lyrics){
            phraseStart=new bool[display.Words.Length];
            measured=new bool[display.Words.Length];
            if(style==VideoStyle.Lyrics)PrepareAudience();
        }
        if(RecordViewer){
            if(!cover.Exporting){
                int tier=RenderCapability.Tier>>16;
                bool software=RenderOptions.ProcessRenderMode==System.Windows.Interop.RenderMode.SoftwareOnly;
                previewBudget=new PreviewBudget(software||tier==0?2:tier==1?1:0);
                ApplyBudget();
            }
            // The record, Viewbox and both row centers use the song's 100%
            // layout. Only the glyphs and their word wrapping follow +/-.
            double baseSize=Math.Max(12,Math.Min(130,score.Size*faceScale));
            double maxSize=Math.Min(130,baseSize*1.8);
            // The normal pitch is 65 units. Reserve enough for descenders
            // above the next line's capitals even at maximum magnification.
            extraHeight=Math.Max(0,Math.Max(baseSize*family.LineSpacing-54,maxSize*1.08-65));
            // Leave half a maximum-size line below the lower center, even
            // with the position slider all the way down. The two rows then
            // stay the same size through a handoff, including after reflow.
            double maxLine=maxSize*family.LineSpacing;
            lyrics.Height=Math.Max(186+2*extraHeight,155+1.5*extraHeight+maxLine*.5+1);
        }
        holder.Visibility=style==VideoStyle.NoLyrics?Visibility.Collapsed:Visibility.Visible;
        countSlot.Visibility=Karaoke?Visibility.Visible:Visibility.Collapsed;
        if(style!=VideoStyle.NoLyrics)PrepareEntrances();
        mine.Prepare(a,PartRole.Me,duet);second.Prepare(a,PartRole.Backing,duet);
        var only=a.Words.Length>0?Arrangement.RoleFor(a.Words[0].Role):PartRole.Me;
        solo.Prepare(a,only,!duet);
        
        mine.Aura.Visibility=second.Aura.Visibility=mine.Visibility=second.Visibility=duet?Visibility.Visible:Visibility.Collapsed;
        ApplyInk(a,only,false);
        mine.Light(0);second.Light(0);
        lyrics.Children.Clear();leaving=finished=active=coming=prepared=null;
        Place();
        InvalidateArrange();
    }
    internal void PreviewPalette(bool preview=true){
        if(score==null)return;
        bool hadTV=tv.Visibility==Visibility.Visible;
        ApplyInk(score,score.Words.Length>0?Arrangement.RoleFor(score.Words[0].Role):PartRole.Me,preview);
        if(hadTV!=(tv.Visibility==Visibility.Visible))Place();
        backdrop.Update(lastTime,cover.Spectrum,bg);
        if(active==null)return;
        // Reuse the measured words, letter outlines and playback clock.
        foreach(var row in new[]{leaving,finished,active,coming,prepared}){
            if(row==null)continue;
            row.Line.Foreground=unsungInk;
            row.LavaWords=null;
            if(style==VideoStyle.Lyrics||(Karaoke&&(row==leaving||row==finished)))FinishRow(row);
            if(row.Halo!=null)row.Halo.InvalidateVisual();
        }
        previous=-1;
        countInInk.Color=Blend(muted,unsungInk.Color,readiness);
        PaintInk(moving==null?lastTime:renderTime);
    }
    bool Inside(FrameworkElement element,Point point){
        return element.Visibility==Visibility.Visible&&element.Opacity>0&&
            new Rect(element.RenderSize).Contains(TranslatePoint(point,element));
    }
    internal string PickPreview(Point point){
        if(score==null||!new Rect(RenderSize).Contains(point))return null;
        if(cover.Visibility==Visibility.Visible&&Inside(cover,point))return cover.PickLabel(TranslatePoint(point,cover));
        if(!Karaoke)return null;
        // Hit the transformed runs directly, even when a glow or scene covers the text.
        foreach(var row in new[]{active,coming,finished,leaving}){
            if(row==null||row.Line.Opacity<=0||row.Line.Visibility!=Visibility.Visible)continue;
            var local=TranslatePoint(point,row.Line);
            int nearest=-1;
            double distance=row.Line.FontSize*.28;
            for(int k=0;k<row.Words.Length;k++){
                if(row.Boxes[k].Width<=0&&!row.MeasureBox(k))continue;
                var bounds=row.Boxes[k];
                if(local.Y<bounds.Top||local.Y>bounds.Bottom)continue;
                double gap=Math.Max(bounds.Left-local.X,local.X-bounds.Right);
                if(gap>=distance)continue;
                distance=gap;nearest=k;
                if(gap<=0)break;
            }
            if(nearest<0)continue;
            int i=row.First+nearest;
            var box=row.Boxes[nearest];
            double x=Math.Max(0,Math.Min(1,(local.X-box.Left)/Math.Max(.01,box.Width)));
            if(Flow(display.Words[i].Text)==FlowDirection.RightToLeft)x=1-x;
            if(row==coming)return "PendingInk";
            if(row==active&&(i>inkWord||i==inkWord&&x>CueLight.Fraction(display.Words[i],inkTime)))
                return readiness<.5&&row.Words[nearest].Foreground==countInInk?"LeadIn":"PendingInk";
            return Arrangement.RoleFor(display.Words[i].Role)==PartRole.Me?"RecordMe":"RecordSecond";
        }
        return null;
    }
    internal string PickInk(Point point){
        string preview=PickPreview(point);
        if(preview!=null||Inside(cover,point))return preview;
        foreach(var cue in new[]{mine,second,solo}){
            if(cue!=solo&&Inside(cue,point))return cue==mine?"RecordMe":"RecordSecond";
            if(Inside(cue.Count,point))return StudioColors.BrushRole(cue.Count.Foreground);
        }
        if(score==null||score.Color!=0)return null;
        var axis=bg.EndPoint-bg.StartPoint;
        var relative=new Point(point.X/Math.Max(1,ActualWidth),point.Y/Math.Max(1,ActualHeight));
        double f=Vector.Multiply(relative-bg.StartPoint,axis)/Math.Max(.001,axis.LengthSquared);
        return f<.25?"AccentWash":f>.75?"SecondWash":"Panel";
    }
    void ApplyInk(Arrangement a,PartRole only,bool preview){
        int scene=Preferences.Data.ActiveScene;
        bool listening=Preferences.Data.RoomShow;
        bool themed=listening||(a.Color==0&&scene==0),light=!listening&&StudioColors.Get("Panel").Color.R>145;
        bool paper=themed&&light;
        // Leave headroom for the white core on dark stages.
        unsungInk=themed?StudioColors.Snapshot("PendingInk"):(SolidColorBrush)White;
        // A white fill on a gray stage needs distinct unsung text even in Simple mode.
        if(Karaoke&&StudioColors.PendingInk.HasValue&&(themed||scene>0||StudioColors.Customized("PendingInk")))unsungInk=PaletteItem.Solid(StudioColors.PendingInk.Value);
        else if(effects&&!paper)unsungInk=PaletteItem.Solid(Blend(unsungInk.Color,Colors.Black,.17));
        muted=themed?StudioColors.Get("LeadIn").Color:Color.FromRgb(208,208,208);
        myInk=StageInk(PartRole.Me,!themed&&light);
        secondInk=StageInk(PartRole.Backing,!themed&&light);
        if(!listening&&Preferences.Data.RoomTheme&&paper){
            // On the ordinary ivory stage use the deeper studio counterparts.
            if(!StudioColors.Customized("RecordMe"))myInk=StudioColors.Snapshot("AccentText");
            if(!StudioColors.Customized("RecordSecond"))secondInk=StudioColors.Snapshot("SheetSecond");
            if(!StudioColors.Customized("PendingInk"))unsungInk=StudioColors.Snapshot("Subtle");
            if(!StudioColors.Customized("LeadIn"))muted=StudioColors.Get("Text").Color;
        }
        bool television=listening&&!Preferences.Data.HideRoomTV&&style!=VideoStyle.NoLyrics;
        if(tv.Night!=Preferences.Data.NightRoom||tv.LampOff!=Preferences.Data.RoomLampOff){
            tape.Night=tv.Night=room.Night=Preferences.Data.NightRoom;
            tv.LampOff=room.LampOff=Preferences.Data.RoomLampOff;
            tv.InvalidateVisual();room.InvalidateVisual();
        }
        tv.Visibility=tape.Visibility=tape.Captions.Visibility=television?Visibility.Visible:Visibility.Collapsed;
        // holder includes the countdown and lyrics. The duet labels live in band.
        TelevisionInk(television);
        room.Visibility=listening&&!television?Visibility.Visible:Visibility.Collapsed;
        Grid.SetRow(holder,television?0:1);Grid.SetRowSpan(holder,television?2:1);
        tv.Project(lastTime,television&&!Preferences.Data.HideSummerFilm,cover.Exporting);
        if(television){tape.SetCounter(lastTime);tape.Tick(lastTime);}
        cover.Visibility=listening||Preferences.Data.Hellscape?Visibility.Hidden:Visibility.Visible;
        backdrop.Opacity=listening?(tv.Night?.065:.16):1;
        bool artwork=scene==0?!Preferences.Data.HideStudioArtwork:Preferences.Data.SceneArtwork;
        cover.ShowPicture=artwork&&!Preferences.Data.Hellscape;
        if(scene>0){
            // A saved singer color remains authoritative when promoted to a preset.
            myInk=StudioColors.Snapshot("RecordMe");
            if(!Preferences.Data.Hellscape&&!StudioColors.Customized("RecordSecond"))secondInk=PaletteItem.Solid(Blend(ConcertScene.Tone(scene,1),Colors.White,.38));
        }
        // Fade the line's opacity without changing its hue unless a separate lead-in was chosen.
        if(StudioColors.Customized("LeadIn"))muted=StudioColors.Get("LeadIn").Color;
        else if(StudioColors.Customized("PendingInk")||Preferences.Data.ThemeScene>0)muted=unsungInk.Color;
        paperInk=paper;
        mineLit=LitInk(myInk,paper,out mineGlass);
        secondLit=LitInk(secondInk,paper,out secondGlass);
        // Keep the singer's glass shading on prior lines but detach their
        // glyphs from the animation clock as soon as the line is complete.
        mineDone=StillInk(mineLit,mineGlass);secondDone=StillInk(secondLit,secondGlass);
        lastStrength=-1;
        solo.SetCountColor(RoleInk(only),paper);
        foreach(var cue in new[]{mine,second}){
            cue.Badge(listening&&(!television||!Preferences.Data.HideSummerFilm));
            cue.Padding=listening?new Thickness(8,3,8,3):new Thickness(0);
        }
        mine.Tint(RoleInk(PartRole.Me),paper);second.Tint(RoleInk(PartRole.Backing),paper);
        var glow=myInk.Color;
        Color label=themed||StudioColors.Customized("RecordPaper")?StudioColors.Get("RecordPaper").Color:
            StudioColors.LabelPaper(glow,secondInk.Color,paper);
        Color logo=themed||StudioColors.Customized("RecordLogo")?StudioColors.Get("RecordLogo").Color:StudioColors.LabelLogo(label);
        // The second singer may need an additional cue color on monochrome artwork.
        var reflection=Preferences.Data.ThemeBasis==ArtistColors.Name?StudioColors.Get("Second").Color:secondInk.Color;
        cover.Palette(glow,reflection,paper,preview,label,logo,StudioColors.Get("Vinyl").Color);
        lightCue.InvalidateVisual();
        string[] shades=new[]{"","4C2B42 302237 654738","1B3146 182031 244466","1A1B27 1C1E29 151620","244E50 202A43 453568"}[Math.Max(0,Math.Min(4,a.Color))].Split(' ');
        string[] palette={"AccentWash","Panel","SecondWash"};
        bg.GradientStops.Clear();
        for(int i=0;i<3;i++)bg.GradientStops.Add(new GradientStop(scene>0?ConcertScene.Tone(scene,3):themed?StudioColors.Get(palette[i]).Color:(Color)ColorConverter.ConvertFromString("#"+shades[i]),i*.5));
        backdrop.Configure(Preferences.Data.ActiveOverlays(),glow,reflection,paper,bg,preview,scene,sceneDensity);
        // Room photos and concert scenes are opaque across the entire frame.
        coveredSky=RecordViewer&&!cover.Exporting&&(listening||scene>0);
        Background=coveredSky?(Brush)Brushes.Transparent:bg;
    }
    // Measure rests on the complete score. Filtering out the other singer
    // must not turn a sung verse into an instrumental break.
    double[] revealAt,rollBefore;
    double[] fadeLead;
    double WaitingOpacity{get{return room.Visibility==Visibility.Visible||tv.Visibility==Visibility.Visible?.48:.15;}}
    const double ShortRest=1.5,LongLead=4;
    readonly SolidColorBrush countInInk=new SolidColorBrush();
    Color muted;
    double readiness=1;
    void PrepareEntrances(){
        revealAt=new double[display.Words.Length];
        fadeLead=new double[revealAt.Length];
        rollBefore=new double[revealAt.Length];
        for(int i=1;i<rollBefore.Length;i++)
            rollBefore[i]=(rollBefore[i-1]+CueLight.Roll(display.Words[i-1]))%360;
        int visible=0;
        double priorEnd=0,shownEnd=0,earliest=double.NegativeInfinity;
        foreach(var w in score.Words){
            bool hidden=display!=score&&Arrangement.RoleFor(w.Role)!=PartRole.Me;
            double gap=w.Start-priorEnd;
            bool rest=gap>=Singlight.Timing.InstrumentalGap;
            if(rest)earliest=w.Start-(hidden?0:Singlight.Timing.LyricLead);
            priorEnd=w.End;
            if(hidden)continue;
            // A long second-singer verse is a wait for the reader even though
            // vocals continue. Leave both singer cues on the full score.
            if(w.Start-shownEnd>=CountInSeconds){
                earliest=w.Start-LongLead;
                fadeLead[visible]=LongLead;
            }else if(visible>0&&display.Words[visible-1].HarmonyAfter&&!rest&&w.Start-shownEnd<Singlight.Timing.InstrumentalGap){
                // Keep the following line readable across short harmony replies.
                earliest=double.NegativeInfinity;
            }else if(rest||(gap>=ShortRest&&display.StartsLine(visible)))
                fadeLead[visible]=Math.Min(gap,Singlight.Timing.LyricLead);
            revealAt[visible++]=earliest;
            shownEnd=w.End;earliest=double.NegativeInfinity;
        }
    }
    bool StartsSection(int word){
        return word<revealAt.Length&&!double.IsNegativeInfinity(revealAt[word]);
    }
    bool StartsRow(int word){return display.StartsLine(word)||StartsSection(word)||(RecordViewer||style==VideoStyle.Lyrics)&&phraseStart[word];}
    int StartOf(int word){
        MeasurePhrases(word);
        while(word>0&&!StartsRow(word))word--;
        return word;
    }
    Row MakeRow(int first,bool complete,bool recent=false){
        var words=display.Words;
        if(first<0||first>=words.Length)return null;
        MeasurePhrases(first);
        int last=first;
        while(last+1<words.Length&&!StartsRow(last+1))last++;
        var row=new Row{First=first,Last=last,Words=new Run[last-first+1]};
        var line=row.Line;
        line.FontSize=textSize;
        line.FontWeight=lineWeight;
        // Let glyphs move through fractional pixels while the line grows.
        TextOptions.SetTextHintingMode(line,TextHintingMode.Animated);
        line.FontFamily=family;line.FlowDirection=Flow(words[first].Text);
        line.Foreground=unsungInk;
        for(int i=first;i<=last;i++){
            var word=new Run(words[i].Text);
            if(complete||style==VideoStyle.Lyrics)word.Foreground=Settled(words[i].Role);
            row.Words[i-first]=word;line.Inlines.Add(word);
            if(i<last)line.Inlines.Add(new Run(" "));
        }
        line.RenderTransform=row.Transform;
        lyrics.Children.Add(line);
        var free=new Size(double.PositiveInfinity,double.PositiveInfinity);
        line.Measure(free);
        // Only karaoke movies wrap. Record and lyrics-only movies have
        // already broken long lines into phrases on timed word boundaries.
        if(Karaoke&&!RecordViewer&&line.DesiredSize.Width>WidthUnits*1.32){
            line.MaxWidth=Math.Max(WidthUnits,line.DesiredSize.Width*.58);
            line.TextWrapping=TextWrapping.Wrap;
            // Leave a narrow landing lane above the next visual line.
            line.LineHeight=line.FontSize*1.78;
            line.Measure(free);
        }

        line.Arrange(new Rect(line.DesiredSize));
        row.PrepareInk();
        if(complete&&effects&&effect=="Lava")FinishRow(row);
        row.ContentHeight=line.DesiredSize.Height;
        if(line.TextWrapping==TextWrapping.Wrap)
            row.ContentHeight-=Math.Max(0,line.LineHeight-line.FontFamily.LineSpacing*line.FontSize);
        double lineCapacity=RecordViewer?74+Math.Max(0,textSize*family.LineSpacing-54):74;
        row.Zoom=Math.Min(1,Math.Min((WidthUnits-12)/Math.Max(1,line.DesiredSize.Width),lineCapacity/Math.Max(1,row.ContentHeight)));
        if(style==VideoStyle.Lyrics){
            row.Zoom=audienceZoom;
            // Align fallback fonts and mixed scripts to the same baseline.
            if(!double.IsNaN(line.BaselineOffset))
                row.ContentHeight=2*line.BaselineOffset+textSize*(family.LineSpacing-2*family.Baseline);
        }
        if(effects||showBall||outerGlow&&!complete){
            row.Tops=new LetterTops{Width=line.DesiredSize.Width,Height=line.DesiredSize.Height,
                RenderTransform=row.Transform,FlowDirection=line.FlowDirection,IsHitTestVisible=false};
            bool glow=!complete&&(outerGlow||(effects&&effect=="Lava"));
            if(recent&&effects&&effect=="Lava"&&lastTime<words[last].End+.32)glow=true;
            row.Tops.Prepare(line,row.Zoom,effects,showBall,starry?row.Boxes:null,row,glow?this:null);
            if(row.Halo!=null)lyrics.Children.Insert(lyrics.Children.Count-1,row.Halo);
            if(effects)lyrics.Children.Insert(lyrics.Children.Count-1,row.Tops);
        }
        return row;
    }
    // Prepare just one extra row between frames. Glyph masks require the WPF
    // dispatcher, but do not have to be built in the presentation callback.
    void PrepareFollowing(){
        if(coming==null||prepared!=null)return;
        int first=coming.Last+1;
        if(first>=display.Words.Length||StartsSection(first))return;
        prepared=MakeRow(first,false);
        lyrics.Children.Remove(prepared.Line);
        if(prepared.Tops!=null)lyrics.Children.Remove(prepared.Tops);
        if(prepared.Halo!=null)lyrics.Children.Remove(prepared.Halo);
    }
    void QueueFollowing(){
        if(preparationQueued||prepared!=null||coming==null||coming.Last+1>=display.Words.Length||StartsSection(coming.Last+1))return;
        preparationQueued=true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{
            preparationQueued=false;
            if(animateScene&&moving!=null&&IsVisible)PrepareFollowing();
        }));
    }
    void LoadRows(int word){
        if(active!=null)active.RestWord();
        left=StartOf(word);
        if(coming!=null&&coming.First==left){
            // Retain measured text, wrapping and transforms across the handoff.
            if(leaving!=null){lyrics.Children.Remove(leaving.Line);if(leaving.Tops!=null)lyrics.Children.Remove(leaving.Tops);}
            if(finished!=null&&finished.Halo!=null){lyrics.Children.Remove(finished.Halo);finished.Halo=null;}
            if(active.Halo!=null&&effect!="Lava"){lyrics.Children.Remove(active.Halo);active.Halo=null;}
            leaving=finished;finished=active;active=coming;
            // The completed text no longer changes. Scale a single raster as it
            // recedes, avoiding glyph re-hinting at every intermediate size.
            if(RecordViewer&&moving!=null&&lyrics.IsDescendantOf(this)){
                var map=lyrics.TransformToAncestor(this);
                double scale=Math.Abs(map.Transform(new Point(1,0)).X-map.Transform(new Point()).X);
                finished.Line.CacheMode=new BitmapCache(Math.Max(1,Math.Min(4,scale*finished.Zoom)));
                RenderOptions.SetBitmapScalingMode(finished.Line,BitmapScalingMode.Linear);
            }
            FinishRow(finished);
        }else{
            lyrics.Children.Clear();
            finished=StartsSection(left)?null:MakeRow(StartOf(left-1),true,true);
            leaving=finished==null||StartsSection(finished.First)?null:MakeRow(StartOf(finished.First-1),true);
            active=MakeRow(left,false);
        }
        right=active.Last;runs=active.Words;
        if(prepared!=null&&prepared.First==right+1){
            coming=prepared;
            if(coming.Halo!=null)lyrics.Children.Add(coming.Halo);
            if(effects&&coming.Tops!=null)lyrics.Children.Add(coming.Tops);
            lyrics.Children.Add(coming.Line);
        }else coming=StartsSection(right+1)?null:MakeRow(right+1,false);
        prepared=null;
        if(animateScene)QueueFollowing();
        previous=-1;progress=-1;
    }
    // Interpolate between completed audio buffers. Evaluate the row, word,
    // ball and fill together, including the frame that changes lines.
    bool CueMoving(double seconds){
        return SystemParameters.ClientAreaAnimation&&seconds<display.Words[right].End&&
            seconds>=display.Words[left].Start-Math.Max(fadeLead[left],Singlight.Timing.LyricLead)&&active.Line.Opacity>0;
    }
    Device moving;
    // Smooth displacement over three frames. A single dropped refresh is
    // absorbed over three steps, while word timing always uses the audio clock.
    struct ScrollClock {
        double older,prior;
        internal void Reset(double now){older=prior=now;}
        internal double Advance(double now){
            if(now<prior||now-prior>.06)Reset(now);
            double result=Math.Max(now-.024,(older+prior+now)/3);
            older=prior;prior=now;
            return result;
        }
    }
    ScrollClock scrollClock;
    TimeSpan? lastPresentation;
    double clockOffset,renderTime,sampleTime,lastFrame,lastBuffer;
    readonly System.Diagnostics.Stopwatch frameClock=new System.Diagnostics.Stopwatch();
    internal void StopMotion(){
        if(moving!=null)CompositionTarget.Rendering-=RenderScroll;
        moving=null;animateScene=false;lastPresentation=null;frameClock.Reset();
    }
    bool animateScene;
    void MoveRows(double seconds,Device playback,double deviceAtTick,bool scene){
        bool show=style!=VideoStyle.NoLyrics;
        if(playback==null||playback.Ended||!IsVisible||(!scene&&lyrics.Visibility!=Visibility.Visible)){
            StopMotion();
            if(show)Scroll(seconds);
            return;
        }
        if(moving==playback&&Math.Abs(seconds-renderTime)<.10)return;
        StopMotion();
        if(show)Scroll(seconds);
        if(!scene&&(!show||!Animating&&!CueMoving(seconds)))return;
        animateScene=scene;
        if(scene&&show)QueueFollowing();
        scrollClock.Reset(seconds);
        moving=playback;renderTime=seconds;sampleTime=deviceAtTick;
        clockOffset=seconds-sampleTime;lastFrame=lastBuffer=0;
        frameClock.Restart();
        if(previewBudget!=null)previewBudget.Restart();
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
        double dt=elapsed-lastFrame;
        var frame=e as RenderingEventArgs;
        if(RecordViewer&&frame!=null){
            // Dispatcher work can run early or late within the same display frame.
            // Advance once per presentation and keep the device as the sync reference.
            if(lastPresentation==frame.RenderingTime)return;
            if(lastPresentation.HasValue&&frame.RenderingTime>lastPresentation.Value)
                dt=(frame.RenderingTime-lastPresentation.Value).TotalSeconds;
            lastPresentation=frame.RenderingTime;
        }
        if(previewBudget!=null&&lastFrame>0&&previewBudget.Observe(elapsed-lastFrame))ApplyBudget();
        renderTime=NextFrame(renderTime,sample+clockOffset,dt,RecordViewer);
        lastFrame=elapsed;
        if(animateScene){
            // The output cursor advances in chunks. Use the same interpolated
            // display time for both layers, even between sung phrases.
            if(previewBudget==null||previewBudget.SceneDue(renderTime))DrawScene(renderTime,moving,null);
            if(style==VideoStyle.NoLyrics)return;
        }
        SelectRow(renderTime);
        Scroll(RecordViewer?scrollClock.Advance(renderTime):renderTime);
        PaintInk(renderTime);
        if(!animateScene&&!Animating&&!CueMoving(renderTime))StopMotion();
    }
    internal static double NextFrame(double prior,double audio,double dt,bool record=false){
        double predicted=prior+dt;
        double error=audio-predicted;
        double drift=error>0?error:Math.Min(0,error+.020);
        double step=Math.Min(.08*dt,Math.Abs(drift)*Math.Min(1,dt*8));
        if(Math.Abs(error)>.060)return Math.Max(prior,audio);
        // Leave one extra buffer of headroom for paired device callbacks.
        // Still correct toward the normal 20 ms window on every frame.
        double limit=audio+(record?.040:.020);
        return Math.Max(prior,Math.Min(limit,predicted+Math.Sign(drift)*step));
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
    bool RiseFromFloor{get{return RecordViewer&&backdrop.IsHellscape&&style==VideoStyle.Karaoke;}}
    void Scroll(double seconds){
        if(style==VideoStyle.Lyrics){
            // Cut directly between adjacent phrases, with a short fade
            // only at a rest. No blank frame or double exposure on a cut.
            double entry=StartsSection(left)?Glide((seconds-revealAt[left])/.28):1;
            double exit=coming==null?Glide((seconds-display.Words[right].End)/.38):0;
            double opacity=entry*(1-exit);
            if(progress!=opacity){progress=opacity;PositionRows();}
            return;
        }
        double t=1;
        if(finished!=null){
            double began=display.Words[left-1].End;
            double span=Math.Min(RecordViewer?1.44:1.28,Math.Max(.001,(display.Words[right].End-began)*(RecordViewer?.92:.86)));
            if(display.Words[left-1].HarmonyAfter)span=Math.Min(1.85,Math.Max(span,display.Words[left].Start-began));
            t=Glide((seconds-began)/span);
        }else if(StartsSection(left)){
            t=Glide((seconds-revealAt[left])/(fadeLead[left]==LongLead?1.4:.65));
        }else if(left==0&&RiseFromFloor&&display.Words[0].Start>=.35){
            // Even a short intro can have an entrance. Never delay the first word.
            t=Glide(seconds/Math.Min(.82,display.Words[0].Start));
        }
        double tail=0;
        if(coming==null){
            double start=display.Words[right].End+.18;
            double span=StartsSection(right+1)?Math.Min(2.30,Math.Max(.1,revealAt[right+1]-start)):2.30;
            if(display.Words[right].HarmonyAfter){start=display.Words[right].End;span=1.25;}
            tail=Glide((seconds-start)/span);
        }
        // Spread long entrances over the whole count-in. Keep the quicker
        // final rise for short pauses. The ball still cues the last two seconds.
        double lead=fadeLead[left];
        double ready=lead>0?Fade(1-(display.Words[left].Start-seconds)/lead):1;
        if(lead<LongLead)ready*=ready;
        if(t==progress&&tail==outro&&ready==readiness)return;
        progress=t;outro=tail;readiness=ready;
        if(lead>0)countInInk.Color=Blend(muted,unsungInk.Color,ready);
        PositionRows();
    }
    void PositionRows(){
        double t=progress;
        // Move the row centers, never the font or its measured wrapping.
        // Keep the lower row on screen even in very wide previews.
        double spacing=.65*(Math.Max(60,Math.Min(140,Preferences.Data.LineSpacingPercent))-100);
        double lower=Math.Min(spacing*.5,Math.Max(0,stageBottom-lyrics.Height));
        double upper=lower-spacing;
        if(style==VideoStyle.Lyrics){
            double y=67+upper;
            if(leaving!=null)leaving.Position(y,1,0);
            if(finished!=null)finished.Position(y,1,0);
            active.Position(y,1,t);
            if(coming!=null)coming.Position(y,1,0);
            return;
        }
        bool first=finished==null,second=!first&&leaving==null;
        // On Record, the next phrase slides into focus at the same size.
        // Otherwise a new line break can make a larger setting look smaller.
        double center=90+extraHeight*.5+upper,opening=62+extraHeight*.5+upper;
        double start=(second?127:155)+1.5*extraHeight+lower;
        double history=.61*54/(54+extraHeight);
        double previewScale=RecordViewer?1:.68;
        // In Record and karaoke exports a sung phrase recedes during the handoff.
        // Keep the row objects for layout continuity, but never bring a
        // completed phrase back on the next handoff or after a seek.
        bool singleExit=RecordViewer||(cover.Exporting&&Karaoke);
        if(leaving!=null&&singleExit)leaving.Position(0,0,0);
        else if(leaving!=null){
            // Keep departing words below a visible count-in.
            double gap=display.Words[left].Start-display.Words[left-1].End;
            bool counting=duet?(mine.Count.Visibility==Visibility.Visible||this.second.Count.Visibility==Visibility.Visible):
                solo.Count.Visibility==Visibility.Visible;
            double end=counting||(gap>=2&&gap<=CountInSeconds+1.28)?0:artworkEdge;
            leaving.Position(25+(end-25)*t,history*(1-t),.76);
        }
        if(finished!=null){
            double from=second?opening:center;
            if(display.Words[left-1].HarmonyAfter){
                // Rise toward the disc with the incoming row, fading before the next lead.
                double fade=1-Fade(t/.78);
                finished.Position(from*(1-t),1-.62*t,fade);
            }else if(singleExit){
                double remaining=1-t;
                finished.Position(from*remaining,remaining,remaining);
            }else{
                double y=from+(25-from)*t;
                double depart=1-(1-outro)*(1-outro);
                finished.Position(y+(artworkEdge-y)*depart,(1-(1-history)*t)*(1-depart),1-.24*t);
            }
        }
        // The first two lines enter together, including after an instrumental.
        double travel=first&&RiseFromFloor?Math.Max(0,stageBottom+4+active.ContentHeight*active.Zoom*.5-opening):16;
        double focus=first?opening+travel*(1-t):start+(center-start)*t;
        double brightness=WaitingOpacity+(1-WaitingOpacity)*readiness;
        active.Position(focus+(artworkEdge-focus)*outro,(previewScale*(1-t)+t)*(1-outro),.67+.33*t,brightness);
        if(coming!=null){
            // Begin with the entire measured row below the stage. The stage
            // clip reveals real glyphs, including wrapped and RTL previews.
            double entry=Math.Max(start+54,stageBottom+2+coming.Line.DesiredSize.Height*coming.Zoom*previewScale*.5);
            double target=(first?127:155)+1.5*extraHeight+lower;
            if(first&&RiseFromFloor)entry=Math.Max(entry,target+travel);
            // Match the first frame of a short rest so the preview never flashes
            // bright and then dims again as it moves into the singing position.
            double preview=fadeLead[coming.First]>0?WaitingOpacity:.67;
            coming.Position(target+(entry-target)*(1-t),previewScale,Math.Min(preview,.67*brightness));
        }
    }
    void DrawScene(double seconds,Device playback,OutputWindow exportAudio){
        cover.Update(seconds,playback==null?exportAudio:playback.Output,
            playback==null?(int)(seconds*Audio.Rate)*2:playback.Samples,playback==null?1:playback.Volume);
        DrawBackdrop(seconds);
    }
    internal void DeckOff(){tape.Deck(false,null);}
    internal void SyncCounter(double seconds){
        if(tape.Visibility==Visibility.Visible)tape.SetCounter(seconds);
    }
    internal void Paint(double seconds,Device playback=null,OutputWindow exportAudio=null,bool directClock=false,bool recording=false,double clockOrigin=0){
        if(score==null)return;
        // Record and backing preview already pass an absolute device position.
        // Sampling again after layout can bake a whole audio buffer into the offset.
        double deviceAtTick=directClock?seconds-clockOrigin:playback==null?0:playback.Seconds;
        lastTime=seconds;
        bool active=cover.Exporting||(playback!=null&&!playback.Ended);
        tape.Deck(active,active&&recording?cover.Spectrum:null);
        SyncCounter(seconds);
        bool scene=recording&&RecordViewer&&playback!=null&&!playback.Ended&&IsVisible;
        if(moving!=null&&(moving!=playback||playback.Ended||animateScene!=scene||Math.Abs(seconds-renderTime)>=.10))StopMotion();
        if(!scene||moving==null)DrawScene(seconds,playback,exportAudio);
        if(style==VideoStyle.NoLyrics&&!scene)return;
        if(moving==null&&style!=VideoStyle.NoLyrics)SelectRow(seconds);
        MoveRows(seconds,playback,deviceAtTick,scene);
        if(style==VideoStyle.NoLyrics)return;
        if(moving==null||previous<0||inkTime!=renderTime)PaintInk(moving==null?seconds:renderTime);
    }
    void DrawBackdrop(double seconds){
        if(tv.Visibility==Visibility.Visible){
            tv.Project(seconds,!Preferences.Data.HideSummerFilm,cover.Exporting);
            tape.Tick(seconds);
            if(tubeInk!=null&&lyricBlock.Effect==tubeInk)tubeInk.At(SystemParameters.ClientAreaAnimation?seconds:0);
        }
        if(room.Visibility==Visibility.Visible)room.Tick(seconds,cover.Spectrum);
        backdrop.Update(seconds,cover.Spectrum,bg);
        if(coveredSky)return;
        bg.StartPoint=new Point(.09+.09*Math.Cos(seconds*.3),.12+.12*Math.Sin(seconds*.22));
        bg.EndPoint=new Point(.9+.1*Math.Sin(seconds*.24),.9+.1*Math.Cos(seconds*.32));
    }
    void SelectRow(double seconds){
        int cue=score.At(seconds);
        int next=display==score?cue:display.At(seconds);
        bool waiting=seconds<revealAt[next];
        int id=waiting&&next>0?next-1:next;
        lyrics.Visibility=waiting&&next==0?Visibility.Hidden:Visibility.Visible;
        if(runs==null||id<left||id>right)LoadRows(id);
        if(Karaoke)Illuminate(cue,seconds,score.Words[cue].Start-seconds>CountInSeconds);
    }
    double inkTime;
    int inkWord;
    // Both foreground and ball sample this frame, including intermediate
    // device frames. Keep the current row until the carousel hands it off.
    void PaintInk(double seconds){
        if(!Karaoke)return;
        var all=display.Words;
        int id=Math.Max(left,Math.Min(right,display.At(seconds)));
        if(id>left&&seconds<revealAt[id])id--;
        inkTime=seconds;inkWord=id;
        var current=all[id];
        bool before=seconds<current.Start,after=seconds>=current.End;
        int state=id*3+(before?1:after?2:0);
        if(previous!=state){
            for(int i=left;i<=right;i++){
                var ink=i<id||after?SungWord(active,i):i==id&&!before?(Brush)WordPaint:readiness<1?countInInk:unsungInk;
                if(runs[i-left].Foreground!=ink)runs[i-left].Foreground=ink;
            }
            PlaceSweep(active,id-left);
            underlay.Brush=Lit(current.Role);
            FillColors(RoleInk(current.Role).Color,unsungInk.Color);
            bool rtl=Flow(current.Text)==FlowDirection.RightToLeft;
            sweep.StartPoint=new Point(rtl?1:0,.5);sweep.EndPoint=new Point(rtl?0:1,.5);
            previous=state;
        }
        if(finished!=null&&finished.Halo!=null){
            if(seconds>=all[finished.Last].End+.32||!SystemParameters.ClientAreaAnimation){
                lyrics.Children.Remove(finished.Halo);finished.Halo=null;
            }else finished.Halo.Follow(finished.Last,seconds,1,0,false);
        }
        if(active.Halo!=null)
            active.Halo.Follow(id,seconds,CueLight.Fraction(current,seconds),
                Fade(.53*cover.Intensity+.90*cover.Spectrum.Impact),sweep.StartPoint.X==1);
        if(effects&&effect=="Lava"){
            // Follow one continuous clock through word gaps. Ease to the still
            // layer at the exact time used to snapshot the outgoing line.
            double strength=Fade(cover.Intensity)*Fade((all[right].End-seconds)/.16);
            LightBand(strength);
            LavaAt(currentFlow,glimmers,active,seconds,strength);
        }else if(effects&&(before||after)){
            // A seek into a gap should show the same finish as continuous playback.
            LightBand(0);
            FlowInk(before?current.Start:current.End,0,sweep.StartPoint.X==1);
        }
        Vector artworkShake=new Vector(),quake=new Vector();
        double eyeGlow=0;
        if(before||after)active.RestWord();
        else{
            // Only the active word changes. The audio position gives the same
            // fill on a seek, a paused frame and a continuous performance.
            double part=CueLight.Fraction(current,seconds);
            Rect bounds;
            bool measured=lightCue.Target(id,out bounds);
            if(measured&&showBall&&Preferences.Data.VocalCueBeta&&VocalGuide!=null&&SystemParameters.ClientAreaAnimation){
                // Use the ball's phase, with much less travel. Ease both ends
                // of the word so the vibration never jumps across the space.
                Vector tremor=new Vector();
                double movement=Math.Max(0,Math.Min(200,Preferences.Data.ShakeAmountPercent))*.01;
                double strength=VocalGuide.VocalTexture(seconds+.06);
                if(movement>0&&strength>.23){
                    bool depart;
                    double arc=lightCue.SungArc(active,id,bounds,seconds,out depart);
                    double edgeFade=Fade(Math.Min(seconds-current.Start,current.End-seconds)/.07);
                    double intensity=VocalGuide.VocalIntensity(seconds+.06);
                    double travel=edgeFade*(DefaultShakeAmount*movement)*Math.Min(.568974,active.Line.FontSize*.0192717);
                    tremor=CueLight.Tremor(seconds,intensity,strength,arc,1)*travel;
                    if(backdrop.IsHellscape){
                        eyeGlow=edgeFade*CueLight.ShakeEnergy(intensity,strength);
                        double wordTravel=travel*CueLight.ShakeRange(1)*lyricUnit*active.Transform.Matrix.M11;
                        quake=CueLight.Quake(seconds,wordTravel*CueLight.ShakeEnergy(intensity,strength));
                    }else artworkShake=CueLight.Tremor(seconds*ArtworkShakeRatio,intensity,strength,arc,1)*travel;
                }
                active.MoveWord(id-left,tremor);
            }else active.RestWord();
            double scale=measured?bounds.Height/bounds.Width:.5;
            double width=Math.Max(.024,Math.Min(.23,.24*scale));
            double force=effects?Fade(cover.Intensity):0;
            if(effects&&effect!="Lava"){
                LightBand(force);
                FlowInk(seconds,force,sweep.StartPoint.X==1);
            }
            width*=(1+.52*force)*(.60+.40*Fade((1-part)*7));
            double edge=part;
            bool band=effects&&effect!="Lava";
            double shine=band?Math.Min(Math.Min(part,1-part),Math.Min(.105,scale*(.032+.008*force))):0;
            // The moving edge is independent of the outline around each letter.
            double border=band?Math.Min(.0125,.005*scale):0;
            trail.Offset=Math.Max(0,edge-width*2.6);
            surge.Offset=Math.Max(0,edge-width*1.35);
            bloom.Offset=Math.Max(0,edge-Math.Max(shine,width*.48));
            glint.Offset=edge-shine;
            core.Offset=edge+shine;
            sung.Offset=Math.Min(1,core.Offset+border*.30);
            rim.Offset=Math.Min(1,sung.Offset+border);
            pending.Offset=Math.Min(1,rim.Offset+(band?border*.44:.009));
        }
        MoveRecord(artworkShake);
        backdrop.SetHellscape(quake,eyeGlow);
        if(showBall||starry)lightCue.InvalidateVisual();
    }
 }
}
