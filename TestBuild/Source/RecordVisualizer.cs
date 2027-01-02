using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VoiceRoom {
 // A short, nonblocking view of the samples already queued for the speakers.
 // The UI reads around the played cursor, not the end of the output queue.
 internal sealed class OutputWindow {
    const int Size=32768;
    readonly short[] pcm=new short[Size];
    readonly int channels,first;
    volatile int written;
    internal OutputWindow(int count,int start){
        channels=count;first=written=start;
    }
    internal void Write(byte[] bytes,int count){
        int at=written&(Size-1),n=Math.Min(count,2*(Size-at));
        Buffer.BlockCopy(bytes,0,pcm,2*at,n);
        if(count>n)Buffer.BlockCopy(bytes,n,pcm,0,count-n);
        written+=count/2;
    }
    internal void Read(int sample,float[] left,float[] right){
        int end=written,begin=Math.Max(first,end-Size);
        int k=sample-channels*(left.Length/2);
        for(int i=0;i<left.Length;i++,k+=channels){
            if(k<begin||k+channels>end){left[i]=right[i]=0;continue;}
            left[i]=pcm[k&(Size-1)]/32768f;
            right[i]=pcm[(k+channels-1)&(Size-1)]/32768f;
        }
    }
 }
 // Shared by both lyric displays. Analyze the actual stereo output,
 // including changes of arrangement or pitch and take playback.
 internal sealed class RecordSpectrum {
    const int N=2048;
    internal const int Bands=48;
    readonly float[] left=new float[N],right=new float[N];
    readonly double[] re=new double[N],im=new double[N],power=new double[N/2];
    readonly int[] edges=new int[Bands+1];
    readonly VoiceMask fft=new VoiceMask();
    internal readonly double[] Level=new double[Bands];
    internal double Bass,Intensity,Impact,Onset,Air;
    double sustained,bassFloor,floor;
    internal RecordSpectrum(){
        edges[0]=1;
        for(int i=1;i<=Bands;i++)
            edges[i]=Math.Max(edges[i-1]+1,(int)Math.Round(5*(Math.Pow(118,i/(double)Bands)-1)));
    }
    internal void Clear(){Array.Clear(Level,0,Bands);Bass=Intensity=sustained=Impact=Onset=Air=bassFloor=floor=0;}
    internal void Sample(OutputWindow source,int sample,double elapsed,double gain=1){
        source.Read(sample,left,right);
        fft.Analyze(left,0,re,im);
        for(int i=1;i<edges[Bands];i++)power[i]=re[i]*re[i]+im[i]*im[i];
        fft.Analyze(right,0,re,im);
        // A Hann window and a little more weight at the high end keep
        // quiet consonants, hats and bass notes legible at the same time.
        double total=0,mid=0,low=0,attack=1-Math.Exp(-elapsed/.024),release=1-Math.Exp(-elapsed/.106);
        for(int b=0;b<Bands;b++){
            double energy=0;
            for(int k=edges[b];k<edges[b+1];k++){
                double p=(power[k]+re[k]*re[k]+im[k]*im[k])/(.375*N*N);
                energy+=p;
                if(k<=6)low+=p;
                else if(k<=195)mid+=p;
            }
            total+=energy;
            double weight=1+2.8*b/(Bands-1);
            double value=Math.Min(1,Math.Log(1+47*weight*Math.Sqrt(energy))/2.35);
            Level[b]+=(value-Level[b])*(value>Level[b]?attack:release);
        }
        // Follow sustained musical energy at the playback cursor. Favor the
        // vocal range over isolated kick hits and compensate for preview volume.
        double strength=(.42*Math.Sqrt(total)+.58*Math.Sqrt(mid))/Math.Max(.02,gain);
        // Smooth before limiting. Compressed masters can have peaks at the
        // ceiling all through a verse while the mean still rises in the chorus.
        sustained+=(Math.Min(.42,strength)-sustained)*(1-Math.Exp(-elapsed/.34));
        double target=Math.Min(1,Math.Max(0,(sustained-.092)/.182));
        Intensity+=(target-Intensity)*(1-Math.Exp(-elapsed/(target>Intensity?.105:.44)));
        // Compare bass and overall energy with their recent levels. A sustained
        // note can open the background without retriggering a ring every frame.
        double volume=Math.Max(.02,gain);
        double kick=Math.Min(1,Math.Sqrt(low)*4.4/volume);
        double loud=Math.Min(1,strength*3.1);
        double crisp=Math.Min(1,Math.Sqrt(Math.Max(0,total-low-mid))*12/volume);
        Onset=Math.Max(0,Math.Min(1,(kick-bassFloor)*1.24+(loud-floor)*.63-.12));
        bassFloor+=(kick-bassFloor)*(1-Math.Exp(-elapsed/.20));
        floor+=(loud-floor)*(1-Math.Exp(-elapsed/.38));
        Impact+=(Onset-Impact)*(1-Math.Exp(-elapsed/(Onset>Impact?.045:.24)));
        Air+=(crisp-Air)*(1-Math.Exp(-elapsed/(crisp>Air?.08:.31)));
        double bass=Math.Min(1,Math.Sqrt(low)*4.2);
        Bass+=(bass-Bass)*(bass>Bass?attack:release);
    }
 }
 // The stage and MP4 encoder both supply an audio clock. No animation timer
 // or independent microphone feed is needed, including while recording.
 internal sealed class MusicBackdrop : FrameworkElement {
    internal const string EchoRings="Echo Rings";
    internal static readonly string[] Styles={"Off","Silk Waves","Starfield",EchoRings,"Northern Lights","Fireflies","Pulse Bars","Running Road","Shooting Stars"};
    const int Waves=1,Field=2,Rings=4,Northern=8,Flies=16,Bars=32,Road=64,Meteors=128,Landscape=256;
    int sceneId,density;
    double bass;
    ConcertScene scene;
#if PARTCHECK
    internal Vector Quake{get{return scene.Quake;}}
    internal double EyeGlow{get{return scene.EyeGlow;}}
#endif
    int previewLevel;
    internal int PreviewLevel{
        set{
            previewLevel=value;
            if(scene!=null)scene.PreviewLevel=value;
            UpdateScaling();
            InvalidateVisual();
        }
    }
    void UpdateScaling(){
        RenderOptions.SetBitmapScalingMode(this,previewLevel>0&&scene!=null?BitmapScalingMode.Linear:BitmapScalingMode.NearestNeighbor);
    }
    internal bool IsHellscape{get{return sceneId==ConcertScene.Hellscape;}}
    internal void SetHellscape(Vector offset,double glow){
        if(!IsHellscape||scene.Quake==offset&&scene.EyeGlow==glow)return;
        scene.Quake=offset;scene.EyeGlow=glow;InvalidateVisual();
    }
    const double RingStrength=.40;
    internal static int Parse(string names){
        int mask=0;
        foreach(string name in (names??"").Split('|')){
            int index=Array.IndexOf(Styles,name.Trim());
            if(index>0)mask|=1<<(index-1);
        }
        return mask;
    }
    bool Has(int flag){return (style&flag)!=0;}
    int layers;
    double blend;
    readonly BitmapSource[] veils=new BitmapSource[2],glints=new BitmapSource[2];
    readonly Pen[][] bars=new Pen[10][];
    readonly double[] levels=new double[RecordSpectrum.Bands];
    // Build the translucent fabric and the soft firefly cores just once per
    // palette. The frame loop only positions these small frozen textures.
    static BitmapSource Texture(Color c,Color other,bool veil,int variant,double opacity=1,bool preview=false){
        int w=veil?(preview?128:640):40,h=veil?(preview?52:260):40;
        var pixels=new byte[w*h*4];
        for(int x=0;x<w;x++){
            double u=(x+.5)/w;
            double p=Tau*u+variant*1.91;
            double bottom=.62+.14*Math.Sin(p*1.4)+.075*Math.Sin(p*2.7)+.023*Math.Cos(p*6.2);
            double folds=.68+.16*Math.Cos(5*p+2*Math.Sin(3*p))+.09*Math.Sin(31*p)+.055*Math.Sin(61*p);
            double taper=Math.Pow(Math.Sin(u*Math.PI),.68);
            for(int y=0;y<h;y++){
                double v=(y+.5)/h,alpha;
                Color ink;
                if(veil){
                    double d=bottom-v;
                    double rim=Math.Exp(-Math.Abs(d)*23);
                    alpha=opacity*taper*folds*(.46*Math.Exp(-Math.Abs(d)*(d<0?14:3.7))+.34*rim);
                    ink=Tint(c,other,.15+.3*u+.42*rim);
                }else{
                    double dist=(u-.5)*(u-.5)+(v-.5)*(v-.5);
                    double core=Math.Exp(-dist*280);
                    alpha=Math.Min(1,.26*Math.Exp(-dist*23)+.93*core);
                    ink=Tint(c,other,core*.86);
                }
                int at=4*(x+w*y);
                pixels[at]=(byte)(ink.B*alpha);pixels[at+1]=(byte)(ink.G*alpha);
                pixels[at+2]=(byte)(ink.R*alpha);pixels[at+3]=(byte)(255*alpha);
            }
        }
        var image=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,4*w);
        image.Freeze();return image;
    }
    const double Tau=2*Math.PI;
    const int Stars=234;
    readonly double[] phase=new double[Stars],dx=new double[Stars],dy=new double[Stars];
    readonly RotateTransform[] starAngle=new RotateTransform[Stars];
    readonly Brush[][] starlight=new Brush[6][],tails=new Brush[6][];
    readonly double[] ripples=new double[6];
    readonly Pen[][] strands=new Pen[12][],rings=new Pen[3][];
    Color baseLeft,baseRight;
    readonly StreamGeometry[] ribbons=new StreamGeometry[24];
    double center,radius,last=-1,travel,drive,beat,treble,lastRing;
    int style,head;
    Color a,b,overlayA,overlayB;
    bool paper;
    internal MusicBackdrop(){
        IsHitTestVisible=false;
        RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.NearestNeighbor);
        var seed=new Random(516);
        for(int i=0;i<Stars;i++){
            double angle=Tau*seed.NextDouble();
            dx[i]=Math.Cos(angle);dy[i]=Math.Sin(angle);phase[i]=seed.NextDouble();
        }
        for(int i=0;i<ribbons.Length;i++)ribbons[i]=new StreamGeometry();
        Restart();
    }
    internal void CenterOn(double y,double r){
        if(center==y&&radius==r)return;
        center=y;radius=r;
        if(style>0)InvalidateVisual();
    }
    internal void Restart(){
        last=-1;drive=beat=treble=travel=0;lastRing=-10;head=0;
        for(int i=0;i<ripples.Length;i++)ripples[i]=-10;
    }
    static Color Tint(Color x,Color y,double k){
        return Color.FromRgb((byte)(x.R+(y.R-x.R)*k),(byte)(x.G+(y.G-x.G)*k),(byte)(x.B+(y.B-x.B)*k));
    }
    // Opacity groups force software rendering to composite an extra surface
    // for each star or curve. Cache alpha on the strokes themselves instead.
    static Pen[] Stroke(Brush brush,double width){
        var p=new Pen(brush,width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
        p.Freeze();
        var ramp=new Pen[65];ramp[64]=p;return ramp;
    }
    static Pen Fade(Pen[] ramp,double value){
        int k=Math.Min(64,Math.Max(0,(int)(value*64+.5)));
        if(ramp[k]==null){
            var pen=ramp[64].Clone();
            pen.Brush.Opacity=k/64.0;
            pen.Freeze();ramp[k]=pen;
        }
        return ramp[k];
    }
    bool previewVeil;
    Color reflection;
    internal void Configure(string name,Color left,Color right,bool light,LinearGradientBrush sky,bool preview=false,int sceneIndex=0,int resolution=0){
        baseLeft=sky.GradientStops[0].Color;baseRight=sky.GradientStops[2].Color;
        int next=Parse(name)|(sceneIndex>0?Landscape:0);
        bool sceneChange=sceneId!=sceneIndex||density!=resolution;
        if(sceneChange){
            sceneId=sceneIndex;density=resolution;
            scene=sceneIndex==0?null:new ConcertScene(sceneIndex){PreviewLevel=resolution>0?0:previewLevel};
            UpdateScaling();
        }
        bool palette=reflection!=StudioColors.StageLight||a!=left||b!=right||paper!=light||(previewVeil&&!preview);
        // The app palette can change independently of the song and scene.
        var first=OverlayTint(StudioColors.Get("Accent").Color,light);
        var second=OverlayTint(StudioColors.Get("Second").Color,light);
        if(style==next&&!palette&&!sceneChange&&overlayA==first&&overlayB==second)return;
        reflection=StudioColors.StageLight;
        overlayA=first;overlayB=second;
        if(scene!=null){scene.OverlayA=first;scene.OverlayB=second;}
        if(style!=next||sceneChange)Restart();
        if(palette)previewVeil=preview;
        style=next;a=left;b=right;paper=light;
        layers=0;
        for(int bits=style;bits>0;bits>>=1)layers+=bits&1;
        blend=1/Math.Sqrt(1+.42*Math.Max(0,layers-1));
        Visibility=style==0?Visibility.Collapsed:Visibility.Visible;
        if(style==0){
            // Palette changes while disabled must also invalidate the cached art.
            if(palette){Array.Clear(veils,0,2);Array.Clear(glints,0,2);Array.Clear(strands,0,strands.Length);}
            return;
        }
        Color bright=paper?Colors.Black:reflection;
        if(Has(Road))PrepareRoad();
        if(Has(Meteors))PrepareMeteors();
        for(int side=0;side<2;side++){
            Color c=side==0?a:b;
            if(palette){veils[side]=null;glints[side]=null;}
            if(Has(Northern)&&veils[side]==null)veils[side]=Texture(c,side==0?b:a,true,side,paper?.34:.56,preview);
            if(Has(Flies)&&glints[side]==null)glints[side]=Texture(c,bright,false,side);
            if(!palette&&strands[side*6]!=null)continue;
            for(int j=0;j<5;j++)
                bars[side*5+j]=Stroke(new SolidColorBrush(Tint(c,side==0?b:a,j*.16)),3.2);
            for(int i=0;i<6;i++){
                Color tint=Tint(c,side==0?b:a,i*.095);
                var ink=new LinearGradientBrush(Tint(tint,bright,i==0?.49:.07),tint,side==0?0:180);
                ink.GradientStops.Add(new GradientStop(Tint(tint,bright,.28),.4));
                ink.GradientStops[1].Color=Color.FromArgb(0,c.R,c.G,c.B);
                strands[side*6+i]=Stroke(ink,i==0?2.2:i==5?7:1.3);
            }
            for(int i=0;i<3;i++){
                Color star=Tint(c,bright,i*.29);
                starlight[side*3+i]=StarInk(star);
                tails[side*3+i]=StarInk(star,true);
            }
        }
        for(int i=0;i<3;i++)
            rings[i]=Stroke(new SolidColorBrush(Tint(Tint(a,b,i==0?.23:i==1?.76:.5),bright,.18)),i==0?2.45:i==1?1.35:8);
        InvalidateVisual();
    }
    internal void Update(double seconds,RecordSpectrum s,LinearGradientBrush sky){
        if(style==0)return;
        // Tint only the existing edge stops. The center behind the text
        // stays the same shade, with no additional full-frame blend pass.
        double lift=(paper?.54:1)*(.11*s.Intensity+.075*s.Impact+.035*s.Air);
        sky.GradientStops[0].Color=Tint(baseLeft,a,lift);
        sky.GradientStops[2].Color=Tint(baseRight,b,lift);
        if(last==seconds)return;
        double dt=seconds-last;
        if(last<0||dt<0||dt>.15){
            Restart();travel=seconds*.37;dt=.02;
        }
        last=seconds;
        drive=s.Intensity;beat=s.Impact;treble=s.Air;
        // Integrate velocity rather than scaling absolute time by volume.
        // A drop accelerates the particles without teleporting them.
        travel+=dt*(.37+.94*drive+1.5*beat+.33*treble);
        bass=s.Bass;
        if(Has(Bars)||scene!=null)Array.Copy(s.Level,levels,levels.Length);
        if(Has(Rings)&&s.Onset>.28&&seconds-lastRing>.31){
            ripples[head]=lastRing=seconds;head=(head+1)%ripples.Length;
        }
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc){
        double w=ActualWidth,h=ActualHeight;
        if(style==0||w<2||h<2||last<0)return;
        double y=radius>0?center:h*.30;
        if(scene!=null)
            scene.Draw(dc,w,h,y,radius,last,bass,drive,levels,density,road:Has(Road),meteors:Has(Meteors));
        if(scene==null||!scene.Hardware){
            if(Has(Road))NeonRoad(dc,w,h,y);
            if(Has(Meteors))ShootingStars(dc,w,h,y);
        }
        if(Has(Northern))Lights(dc,w,h,y);
        if(Has(Rings))Echo(dc,w,h,y);
        if(Has(Waves))Silk(dc,w,h,y);
        if(Has(Field))Sky(dc,w,h,y);
        if(Has(Flies))Fireflies(dc,w,h);
        if(Has(Bars))Pulse(dc,w,h,y);
    }
    Pen[] horizon,roadBars,roadGlow;
    readonly Pen[][] roadLane=new Pen[21][],skyRay=new Pen[2][];
    LinearGradientBrush roadHaze;
    static Color Alpha(Color color,byte value){color.A=value;return color;}
    // Keep the two original hues, lifting very dark ink on a dark stage
    // and bringing pale ink down on a light one. Grays stay neutral.
    static Color OverlayTint(Color c,bool paper){
        double luma=(.2126*c.R+.7152*c.G+.0722*c.B)/255;
        if(paper&&luma>.46)return Tint(c,Colors.Black,1-.46/luma);
        if(!paper&&luma<.40)return Tint(c,StudioColors.StageLight,(.40-luma)/(1-luma));
        return c;
    }
    void PrepareRoad(){
        var left=overlayA;
        var right=overlayB;
        var center=Tint(Tint(left,right,.5),paper?Colors.Black:reflection,.48);
        var neon=new LinearGradientBrush(left,right,0);
        neon.GradientStops.Add(new GradientStop(center,.5));
        horizon=Stroke(neon,1.55);roadBars=Stroke(neon,1.05);roadGlow=Stroke(neon,4.25);
        roadHaze=new LinearGradientBrush(Alpha(left,0),Alpha(right,0),90);
        roadHaze.GradientStops.Add(new GradientStop(Alpha(center,54),.44));
        roadHaze.GradientStops.Add(new GradientStop(Alpha(center,22),.57));
        roadHaze.Freeze();
        // Vanishing lines fade underneath the lyrics. Cache all gradients
        // and pens here so that playback only moves the horizontal lines.
        for(int i=0;i<roadLane.Length;i++){
            // Beyond the central seven lanes the color is identical on each side.
            if(i>0&&i<=6){roadLane[i]=roadLane[0];continue;}
            if(i>14){roadLane[i]=roadLane[14];continue;}
            double t=(i-10)/10.0;
            Color side=Tint(center,t<0?left:right,Math.Min(1,Math.Abs(t)*3));
            var ink=new LinearGradientBrush(Alpha(center,0),Alpha(side,0),90);
            ink.GradientStops.Add(new GradientStop(Alpha(side,220),.17));
            ink.GradientStops.Add(new GradientStop(Alpha(side,105),.45));
            roadLane[i]=Stroke(ink,1.12);
        }
        for(int i=0;i<2;i++){
            Color c=i==0?right:left;
            skyRay[i]=Stroke(new LinearGradientBrush(c,Alpha(c,0),i==0?180:0),1.1);
        }
    }
    void NeonRoad(DrawingContext dc,double w,double h,double y){
        double line=Math.Min(h*.90,Math.Max(h*.24,y+(radius>0?radius*1.11:h*.13)));
        double depth=Math.Min(h*.34,h-line);
        double strength=blend*(paper?.74:1)*(.74+.14*drive+.12*beat);
        double mid=w*.5,near=h*.033;
        dc.DrawRectangle(roadHaze,null,new Rect(0,line-.044*h,w,.10*h));
        for(int side=0;side<2;side++){
            double direction=side==0?-1:1;
            for(int j=-1;j<=1;j+=2){
                double x=mid+direction*w*.14,top=y+j*.11*h;
                dc.DrawLine(Fade(skyRay[side],strength*.56),new Point(x,top),
                    new Point(x+direction*.30*w,top+j*.164*h));
            }
        }
        for(int i=0;i<roadLane.Length;i++){
            double slope=(i-10)*.64;
            if(Math.Abs(slope)*near>mid+1)continue;
            dc.DrawLine(Fade(roadLane[i],strength*.55),new Point(mid+slope*near,line),
                new Point(mid+slope*(near+depth),line+depth));
        }
        // Equal distances in world space project as 1/z. The audio clock
        // fixes the same grid position on seek, pause and offline export.
        double phase=last*.66;phase-=Math.Floor(phase);
        for(int i=1;i<=15;i++){
            double d=.46*h/(i+.5-phase)-near;
            if(d<=0||d>=depth)continue;
            double fade=strength*Math.Min(1,d/(h*.027))*Math.Pow(1-d/depth,1.7);
            // Skip invisible levels in the 64-step opacity ramp.
            if(fade*.77<.5/64)continue;
            if(fade*.12>=.5/64)
                dc.DrawRectangle(Fade(roadGlow,fade*.12).Brush,null,new Rect(0,line+d-2.125,w,4.25));
            dc.DrawRectangle(Fade(roadBars,fade*.77).Brush,null,new Rect(0,line+d-.525,w,1.05));
        }
        dc.DrawLine(Fade(roadGlow,strength*.28),new Point(0,line),new Point(w,line));
        dc.DrawLine(Fade(horizon,strength),new Point(0,line),new Point(w,line));
    }
    readonly Pen[][] meteorTail=new Pen[2][],meteorGlow=new Pen[2][];
    readonly Brush[] meteorHead=new Brush[2];
    void PrepareMeteors(){
        for(int i=0;i<2;i++){
            Color tint=i==0?overlayA:overlayB;
            var tip=Tint(tint,paper?Colors.Black:reflection,paper?.16:.58);
            var trail=new LinearGradientBrush(Alpha(tint,0),tip,new Point(0,1),new Point(1,0));
            trail.GradientStops.Add(new GradientStop(Alpha(tint,74),.58));
            trail.GradientStops.Add(new GradientStop(Alpha(tint,210),.91));
            meteorTail[i]=Stroke(trail,1.6);
            meteorGlow[i]=Stroke(trail,5.6);
            meteorHead[i]=PaletteItem.Solid(tip);
        }
    }
    void ShootingStars(DrawingContext dc,double w,double h,double y){
        // Match the orbit shader's ten paths and clock. Space them across
        // the visible width even in the narrow Record and Live split views.
        double unit=Math.Min(h,w*.84),speed=.05*unit;
        double span=w+.32*unit,tail=.24*unit;
        double intensity=blend*(paper?.70:1)*(.75+.18*drive+.07*treble);
        for(int i=0;i<10;i++){
            double x=(last*speed+i*.105*span)%span-.04*unit;
            double top=y+(.20-i*.04)*unit-(x-w*.5)*.42;
            if(x< -4||x-tail>w+4||top>h+4||top+tail*.42< -4)continue;
            int side=i/5;
            Point tip=new Point(x,top),end=new Point(x-tail,top+.42*tail);
            dc.DrawLine(Fade(meteorGlow[side],intensity*.21),end,tip);
            dc.DrawLine(Fade(meteorTail[side],intensity),end,tip);
            double size=(1.35+.4*drive)*Math.Sqrt(blend);
            dc.DrawEllipse(meteorHead[side],null,tip,size,size);
        }
    }
    void Lights(DrawingContext dc,double w,double h,double y){
        double strength=.75*drive+.25*treble;
        double span=Math.Min(h*.80,Math.Max(h*.34,y*1.55));
        for(int side=0;side<2;side++){
            double t=.36*travel+side*2.53;
            double height=span*(.78+.32*strength+.075*Math.Cos(1.37*t));
            double width=w*(.82+.095*Math.Cos(t));
            double x=(side==0?-.13*w:w*1.13-width)+.09*w*Math.Sin(t);
            double top=height*(-.26+.065*Math.Sin(t*1.47)+.09*strength-.15*(1-blend));
            dc.DrawImage(veils[side],new Rect(x,top,width,height));
        }
    }
    void Fireflies(DrawingContext dc,double w,double h){
        int count=previewLevel==2?23:previewLevel==1?35:layers<=2?66:42;
        double scale=Math.Max(.62,Math.Min(1.45,h/720))*(paper?.78:1);
        for(int i=0;i<count;i++){
            double z=phase[i]+travel*(.041+.008*(i%6));
            z-=Math.Floor(z);
            double flutter=Math.Sin(travel*(.57+phase[i])+i*3.79);
            double x=w*(.5+dx[i]*.442+.045*flutter);
            double y=h*(1.05-z*1.12)+12*Math.Cos(i+travel*.61);
            double size=(i%6==0?47:14+i%5*3)*scale*(.82+.27*flutter+.19*drive+.24*treble);
            size*=Math.Min(1,Math.Abs(dx[i])*2.6)*Math.Min(1,Math.Min(z,1-z)*11)*Math.Sqrt(blend);
            if(size<3||y+size<0||y-size>h)continue;
            dc.DrawImage(glints[i%2],new Rect(x-size*.5,y-size*.5,size,size));
        }
    }
    void Pulse(DrawingContext dc,double w,double h,double y){
        // Mirror the measured frequency bands along the outside edges,
        // leaving the center free for the two singer prompts and the lyrics.
        int n=Math.Max(12,Math.Min(48,(int)(h*.064)));
        double step=Math.Min(12,h*.52/n),mid=Math.Max(step*n*.5,y);
        double reach=Math.Min(w*.125,h*.22);
        for(int i=0;i<n;i++){
            int band=i*(levels.Length-1)/(n-1);
            double u=i/(double)(n-1),falloff=Math.Sin(Math.PI*(.04+.92*u));
            double energy=levels[band]*.78+.22*levels[Math.Min(levels.Length-1,band+1)];
            double span=reach*falloff*(.035+.83*energy+.085*drive+.13*beat*(1-u));
            double top=mid+step*((n-1)*.5-i);
            double alpha=blend*(paper?.72:1)*falloff*(.22+.41*energy+.18*beat+.15*drive);
            for(int side=0;side<2;side++){
                double x=w*side,sign=side==0?1:-1;
                var stroke=bars[side*5+(int)(u*4.99)];
                dc.DrawLine(Fade(stroke,alpha),new Point(x,top),new Point(x+sign*span,top));
                if(span>8&&alpha>.15){
                    double cap=x+sign*(span+4);
                    dc.DrawLine(Fade(stroke,Math.Min(1,alpha*1.48)),new Point(cap,top),new Point(cap+sign,top));
                }
            }
        }
    }
    void Silk(DrawingContext dc,double w,double h,double y){
        double strength=.70*drive+.30*beat;
        double rise=Math.Min(h*.26,w*.19)*(.42+.65*strength);
        for(int side=0;side<2;side++){
            double x=side*w,sign=side==0?1:-1;
            double t=travel*1.18+side*1.86;
            for(int i=0;i<12;i++){
                if(previewLevel==2&&i!=2&&i!=5&&i!=6&&i!=10)continue;
                if((previewLevel>0||layers>=3)&&i!=5&&i!=6&&i%2==1)continue;
                double f=(i-5.5)/5.5;
                double p=t+f*.74;
                double start=y+rise*(.93*Math.Sin(p)+.60*f+.15);
                double middle=y+rise*(.55*Math.Cos(t*.83+f*.9)-.24*f);
                var path=ribbons[side*12+i];
                using(var g=path.Open()){
                    g.BeginFigure(new Point(x-sign*8,start),false,false);
                    g.BezierTo(new Point(x+sign*w*.096,start+rise*Math.Cos(p)),
                        new Point(x+sign*w*.15,middle+rise*(.81*Math.Sin(p+.9)+f*.63)),
                        new Point(x+sign*w*.255,middle),true,true);
                    g.BezierTo(new Point(x+sign*w*.36,middle-rise*(.81*Math.Sin(p+.9)+f*.63)),
                        new Point(x+sign*w*.39,y+rise*(.48*f+.65*Math.Cos(t))),new Point(w*.5,y),true,true);
                }
                int pen=i==5?0:i==6?5:1+i%4;
                double alpha=(pen==0?.49:pen==5?.068:.21)*(1-.51*Math.Abs(f));
                dc.DrawGeometry(null,Fade(strands[side*6+pen],blend*alpha*(.65+1.12*strength)*(paper?.68:1)),path);
            }
        }
    }
    // A vector point with a tight core and a transparent fringe. Reuse the
    // same opacity levels for the point, streak and diffraction rays.
    static Brush[] StarInk(Color color,bool tail=false){
        var light=new RadialGradientBrush();
        if(tail)light.GradientOrigin=new Point(.88,.5);
        light.GradientStops.Add(new GradientStop(color,0));
        light.GradientStops.Add(new GradientStop(Alpha(color,219),.22));
        light.GradientStops.Add(new GradientStop(Alpha(color,72),.5));
        light.GradientStops.Add(new GradientStop(Alpha(color,0),1));
        light.Freeze();
        var ramp=new Brush[65];ramp[64]=light;return ramp;
    }
    static Brush StarAlpha(Brush[] ramp,double alpha){
        int k=Math.Min(64,Math.Max(0,(int)(alpha*64+.5)));
        if(ramp[k]==null){
            var brush=ramp[64].Clone();
            brush.Opacity=k/64.0;brush.Freeze();ramp[k]=brush;
        }
        return ramp[k];
    }
    void Sky(DrawingContext dc,double w,double h,double y){
        double distance=Math.Sqrt(w*w*.25+Math.Pow(Math.Max(y,h-y),2));
        int count=previewLevel==2?60:previewLevel==1?102:layers<=1?Stars:layers<=3?166:114;
        for(int i=0;i<count;i++){
            double z=phase[i]+travel*(.093+.021*(i%4));
            z-=Math.Floor(z);
            double r=radius+(distance-radius)*z*z;
            double x=w*.5+dx[i]*r,cy=y+dy[i]*r;
            if(x<0||x>w||cy<0||cy>h)continue;
            double dim=Math.Min(1,Math.Abs(dx[i]*r)*3/w);
            double alpha=(.39+.36*drive+.24*treble)*(.73+.27*Math.Sin(phase[i]*53+last*(2+i%3)));
            double streak=(.6+beat*beat*34+drive*5.6)*z*z;
            alpha*=blend*dim*Math.Min(1,z*4)*(paper?.78:1);
            if(alpha<.008)continue;
            int kind=i%7==0?2:i%3==0?1:0;
            int tint=(dx[i]>0?3:0)+kind;
            var light=starlight[tint];
            double size=1.95+1.07*kind;
            double tipX=x+dx[i]*streak,tipY=cy+dy[i]*streak;
            // Draw in radial coordinates with a cached rotation. Keep the
            // trail soft at both ends even when the beat lengthens it.
            if(streak>.5){
                if(starAngle[i]==null){
                    starAngle[i]=new RotateTransform(Math.Atan2(dy[i],dx[i])*360/Tau);
                    starAngle[i].Freeze();
                }
                dc.PushTransform(starAngle[i]);
                double cx=w*.5*dx[i]+y*dy[i]+r+streak*.5;
                double sy=y*dx[i]-w*.5*dy[i];
                double half=size+.5*streak;
                dc.DrawRectangle(StarAlpha(tails[tint],alpha*.83*Math.Min(1,streak/size)),null,
                    new Rect(cx-half,sy-size,2*half,2*size));
                dc.Pop();
            }
            dc.DrawRectangle(StarAlpha(light,alpha),null,new Rect(tipX-size,tipY-size,2*size,2*size));
            if(kind==2){
                double flare=Math.Min(1,alpha*4)*alpha;
                double reach=6+alpha*8;
                dc.DrawRectangle(StarAlpha(light,flare*.25),null,new Rect(tipX-reach,tipY-reach,2*reach,2*reach));
                var ray=StarAlpha(light,flare*.48);
                dc.DrawRectangle(ray,null,new Rect(tipX-reach,tipY-1.4,reach*2,2.8));
                dc.DrawRectangle(ray,null,new Rect(tipX-1.4,tipY-reach*1.25,2.8,reach*2.5));
            }
        }
    }
    void Echo(DrawingContext dc,double w,double h,double y){
        var origin=new Point(w*.5,y);
        double reach=Math.Max(radius+5,Math.Sqrt(w*w*.25+h*h*.18));
        // A soft harmonic around the artwork persists between drum hits.
        for(int i=0;i<5;i++){
            double t=(travel*.23+i*.2)%1;
            double r=radius*1.12+t*(reach-radius*1.12);
            double opacity=RingStrength*blend*(paper?.62:1)*(.094+.23*drive)*Math.Sin(Math.PI*t);
            if(opacity<.008)continue;
            dc.DrawEllipse(null,Fade(rings[1],opacity),origin,r,r*.78+radius*.22);
        }
        for(int i=0;i<ripples.Length;i++){
            double t=(last-ripples[i])/1.55;
            if(t<0||t>=1)continue;
            double r=radius*1.12+(reach-radius*1.12)*t*(1.8-.8*t);
            double fade=RingStrength*blend*Math.Min(1,t*12)*(1-t)*(1-t)*(paper?.68:1);
            for(int j=0;j<3;j++){
                if(layers>=3&&j>0)continue;
                double alpha=fade*(j==0?.59:j==1?.27:.135);
                if(alpha<.008)continue;
                double q=r-(j==1?9:j==2?2:0);
                if(q<=0)continue;
                dc.DrawEllipse(null,Fade(rings[j],alpha),origin,q,q*.78+radius*.22);
            }
        }
    }
 }
 // Retained vinyl, cover and glow. Only the spectrum, rotation and small
 // highlights need to move. The audio clock also controls pause and seek.
 internal sealed class SpinningRecord : FrameworkElement {
    const int Bars=RecordSpectrum.Bands*2;
    static readonly Point Center=new Point(0,0);
    const int DiscSize=860;
    static readonly byte[] grooveMap=Grooves();
    static readonly BitmapSource originalVinyl=TintVinyl(StudioColors.DefaultVinyl);
    BitmapSource vinyl=originalVinyl;
    Color vinylColor=StudioColors.DefaultVinyl;
    bool satinVinyl,redVinyl;
    static readonly Rect Face=new Rect(-100,-100,200,200);
    static readonly Rect Light=new Rect(-185,-185,370,370);
    readonly Geometry Label=new EllipseGeometry(Center,80,80);
    Pen bezel,hole,highlight;
    static readonly Pen Bezel=Stroke(Color.FromArgb(150,239,243,255),.64);
    static readonly Pen Hole=Stroke(Color.FromArgb(190,197,197,210),.65);
    static readonly Pen Highlight=Stroke(Color.FromArgb(164,255,255,255),.85);
    readonly RecordSpectrum spectrum=new RecordSpectrum();
    readonly RotateTransform spin=new RotateTransform();
    readonly RotateTransform orbit=new RotateTransform();
    readonly ScaleTransform size=new ScaleTransform();
    readonly TranslateTransform move=new TranslateTransform();
    readonly Pen[] bars=new Pen[Bars];
    readonly Point[] rays=new Point[Bars];
    readonly double[] height=new double[Bars];
    readonly Brush[] sparks=new Brush[Bars];
    readonly StreamGeometry[] tracks=new StreamGeometry[3];
    Pen rim,needle,trace;
    DrawingGroup printed;
    bool HasArtwork{get{return showPicture&&picture!=null&&picture.ImageSource!=null;}}
    BitmapSource halo;
    // Export uses WPF's CPU renderer. A group opacity around the record
    // creates a full off-screen surface for every frame. Apply alpha to
    // the brushes instead, leaving the cover and text at full quality.
    internal bool Exporting;
    ImageBrush bloomInk;
    DrawingGroup bloomLayer;
    ImageBrush picture;
    bool showPicture=true;
    // Toggling the label must leave the playback clock, spectrum and cached image intact.
    internal bool ShowPicture{
        get{return showPicture;}
        set{if(showPicture!=value){showPicture=value;InvalidateVisual();}}
    }
    Color primary,secondary,labelColor,markColor;
    bool light;
    double last=-10;
    internal SpinningRecord(){
        IsHitTestVisible=false;
        for(int i=0;i<Bars;i++){
            double a=2*Math.PI*(i+.5)/Bars;
            rays[i]=new Point(Math.Cos(a),Math.Sin(a));
        }
        tracks[0]=Arc(102,12,54);tracks[1]=Arc(102,62,69);tracks[2]=Arc(102,194,223);
    }
    internal void SetPicture(ImageBrush value){
        picture=value;last=-10;spin.Angle=0;orbit.Angle=0;spectrum.Clear();InvalidateVisual();
    }
    internal bool Lightweight;
    double barOpacity=1;
    internal void Palette(Color accent,Color alternate,bool paper,bool preview=false,Color? label=null,Color? logo=null,Color? disc=null){
        double opacity=disc.HasValue&&StudioColors.DimVinylBars?.58:1;
        if(barOpacity!=opacity){barOpacity=opacity;InvalidateVisual();}
        var tint=disc??StudioColors.DefaultVinyl;
        bool satin=disc.HasValue&&(StudioColors.RedHighlights||StudioColors.DimVinylBars);
        bool red=disc.HasValue&&StudioColors.RedHighlights;
        bool relight=red!=redVinyl;
        if(tint!=vinylColor||satin!=satinVinyl||relight){
            redVinyl=red;
            satinVinyl=satin;
            vinyl=!satin&&tint==StudioColors.DefaultVinyl?originalVinyl:TintVinyl(tint,satin,red);
            vinylColor=tint;InvalidateVisual();
        }
        Color stock=label??StudioColors.LabelPaper(accent,alternate,paper);
        Color mark=logo??StudioColors.LabelLogo(stock);
        if(printed==null||relight||stock!=labelColor||mark!=markColor){
            printed=PrintedLabel(stock,mark,red);labelColor=stock;markColor=mark;InvalidateVisual();
        }
        if(!relight&&halo!=null&&primary==accent&&secondary==alternate&&light==paper&&(preview||halo.PixelWidth==576))return;
        primary=accent;secondary=alternate;light=paper;
        var reflection=red?StudioColors.StageLight:Colors.White;
        bezel=red?Stroke(Color.FromArgb(150,208,31,25),.64):Bezel;
        hole=red?Stroke(Color.FromArgb(190,171,25,22),.65):Hole;
        highlight=red?Stroke(Color.FromArgb(164,reflection.R,reflection.G,reflection.B),.85):Highlight;
        halo=Bloom(accent,alternate,preview?96:576);
        {
            bloomInk=new ImageBrush(halo);
            bloomLayer=new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(bloomLayer,BitmapScalingMode.NearestNeighbor);
            using(var dc=bloomLayer.Open())dc.DrawRectangle(bloomInk,null,Light);
        }
        for(int i=0;i<Bars;i++){
            double t=.5+.5*rays[i].Y;
            Color shade=Blend(accent,alternate,t);
            bars[i]=Stroke(shade,2.02);
            sparks[i]=Stroke(Blend(shade,paper?Colors.Black:reflection,paper?.10:.55),1).Brush;
            if(Exporting){bars[i]=bars[i].Clone();sparks[i]=sparks[i].Clone();}
        }
        rim=Stroke(Blend(accent,alternate,.5),.64);
        needle=Stroke(Blend(accent,reflection,.36),1.38);
        trace=Stroke(Blend(alternate,reflection,.20),1.18);
        InvalidateVisual();
    }
    internal RecordSpectrum Spectrum{get{return spectrum;}}
    internal double Intensity{get{return spectrum.Intensity;}}
    internal void Update(double time,OutputWindow output,int sample,double gain=1){
        double dt=time-last;
        if(dt==0)return;
        last=time;
        spin.Angle=(time%24)*15;
        orbit.Angle=-(time%14)*360/14;
        if(output!=null){
            if(dt<=0||dt>.15)spectrum.Clear();
            spectrum.Sample(output,sample,dt<=0||dt>.15?.02:dt,gain);
        }
        else if(Math.Abs(dt)>.12||time<=0)spectrum.Clear();
        InvalidateVisual();
    }
    static Pen Stroke(Color color,double width){
        var pen=new Pen(new SolidColorBrush(color),width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
        pen.Freeze();return pen;
    }
    static StreamGeometry Arc(double radius,double a,double b){
        var geometry=new StreamGeometry();
        a*=Math.PI/180;b*=Math.PI/180;
        using(var line=geometry.Open()){
            line.BeginFigure(new Point(radius*Math.Cos(a),radius*Math.Sin(a)),false,false);
            line.ArcTo(new Point(radius*Math.Cos(b),radius*Math.Sin(b)),new Size(radius,radius),0,false,SweepDirection.Clockwise,true,true);
        }
        geometry.Freeze();return geometry;
    }
    static Color Blend(Color a,Color b,double t){
        return Color.FromRgb((byte)(a.R+(b.R-a.R)*t),(byte)(a.G+(b.G-a.G)*t),(byte)(a.B+(b.B-a.B)*t));
    }
    static BitmapSource Image(int dimension,int[] pixels){
        var result=BitmapSource.Create(dimension,dimension,96,96,PixelFormats.Pbgra32,null,pixels,dimension*4);
        result.Freeze();return result;
    }
    // Fixed paper fibers and a shallow pressed rim. Share the grain across
    // palettes and rotate the printed mark with the grooves.
    static readonly BitmapSource Grain=LabelGrain();
    static readonly Lazy<BitmapSource> RedGrain=new Lazy<BitmapSource>(()=>LabelGrain(true));
    static BitmapSource LabelGrain(bool red=false){
        const int n=192;
        var pixels=new int[n*n];
        var random=new Random(189);
        for(int y=0;y<n;y++)for(int x=0;x<n;x++){
            double u=(2*x+1-n)/(double)n,v=(2*y+1-n)/(double)n;
            double r=Math.Sqrt(u*u+v*v);
            if(r>1)continue;
            double shade=58*(random.NextDouble()-.5)+24*(random.NextDouble()-.5)-17*(u+v);
            if(r>.93)shade-=22;
            if(r>.86&&r<.89)shade+=32*(u+v);
            int a=(int)Math.Abs(shade);
            pixels[y*n+x]=(a<<24)|(shade>0?(red?(a<<16)|((a/8)*0x0101):a*0x010101):0);
        }
        return Image(n,pixels);
    }
    const double BarSpacing=9.5,BarWidth=5.7;
    static readonly double[] heights={4.75,14.25,21.85,10.45,4.75};
    internal string PickLabel(Point point){
        double scale=Math.Min(ActualWidth,ActualHeight)/200;
        if(scale<=0)return null;
        // Pick in the same coordinates as the rotating printed label.
        var offset=(point-new Point(ActualWidth/2,ActualHeight/2))/scale;
        if(offset.LengthSquared>100*100)return null;
        if(HasArtwork)offset*=31.0/80;
        if(offset.LengthSquared>31*31)return "Vinyl";
        if(HasArtwork)return null;
        var inverse=spin.Value;inverse.Invert();
        var local=inverse.Transform(offset);
        // The ink is a set of round-ended strokes. Gaps are exposed paper.
        for(int i=0;i<heights.Length;i++){
            double dx=local.X-(i-2)*BarSpacing;
            double dy=Math.Max(0,Math.Abs(local.Y)-heights[i]);
            if(dx*dx+dy*dy<=BarWidth*BarWidth/4)return "RecordLogo";
        }
        return "RecordPaper";
    }
    static DrawingGroup PrintedLabel(Color paper,Color logoColor,bool red){
        Color ink=red?StudioColors.StageLight:StudioColors.LabelInk(paper);
        var rule=Stroke(Blend(paper,ink,.52),.45);
        var logo=Stroke(logoColor,BarWidth);
        var label=new DrawingGroup();
        using(var dc=label.Open()){
            dc.DrawEllipse(new SolidColorBrush(paper),null,Center,31,31);
            dc.DrawImage(red?RedGrain.Value:Grain,new Rect(-31,-31,62,62));
            dc.DrawEllipse(null,rule,Center,28.6,28.6);
            // Center the five-bar Singlight mark on the spindle.
            for(int i=0;i<heights.Length;i++){
                double x=(i-2)*BarSpacing;
                dc.DrawLine(logo,new Point(x,-heights[i]),new Point(x,heights[i]));
            }
        }
        label.Freeze();return label;
    }
    static byte[] Grooves(){
        const int n=DiscSize;
        var pixels=new byte[n*n];
        for(int y=0;y<n;y++)for(int x=0;x<n;x++){
            double u=(2*x+1-n)/(double)n,v=(2*y+1-n)/(double)n,r=Math.Sqrt(u*u+v*v);
            if(r>1)continue;
            if(r<.30){pixels[y*n+x]=1;continue;}
            double sheen=Math.Abs((.806*u-.592*v)/r);
            double beam=Math.Pow(sheen,34),glint=Math.Pow(sheen,300);
            double groove=Math.Pow(.5+.5*Math.Cos(2*Math.PI*r*47),4);
            double gloss=10+34*beam+21*glint+10*Math.Pow(Math.Abs((.592*u+.806*v)/r),14);
            if(r>.814&&r<.983||r>.33&&r<.79)gloss+=groove*(39+33*beam);
            else if(r>.986&&r<.993||r>.805&&r<.811)gloss+=22+30*beam;
            pixels[y*n+x]=(byte)gloss;
        }
        return pixels;
    }
    // Reuse the groove geometry and only recolor it when the theme changes.
    static BitmapSource TintVinyl(Color tint,bool satin=false,bool red=false){
        var shades=new int[256];
        double light=Math.Max(tint.R,Math.Max(tint.G,tint.B))/255.0;
        double baseScale=1-.27*light*light;
        for(int i=1;i<shades.Length;i++){
            double shine=Math.Max(0,i-10)*(1-.46*light);
            // Keep the fine grooves visible while softening the brightest reflections.
            if(satin)shine*=.74/(1+shine*.005);
            int r=Math.Min(255,(int)Math.Round(tint.R*baseScale+shine));
            // Keep the original groove depths and attenuate only the cool reflections.
            if(red)shine*=.13;
            int g=Math.Min(255,(int)Math.Round(tint.G*baseScale+shine));
            int b=Math.Min(255,(int)Math.Round(tint.B*baseScale+shine));
            shades[i]=unchecked((int)0xff000000)|(r<<16)|(g<<8)|b;
            if(!satin&&tint==StudioColors.DefaultVinyl)shades[i]=i==1?unchecked((int)0xff0d0c14):unchecked((int)0xff000000)|(i<<16)|((i+2)<<8)|(i+10);
        }
        var pixels=new int[grooveMap.Length];
        for(int i=0;i<pixels.Length;i++)pixels[i]=shades[grooveMap[i]];
        return Image(DiscSize,pixels);
    }
    // A smooth, fixed subpixel falloff avoids a visible outer circle or
    // moving noise when the bass changes. Build once per theme.
    static BitmapSource Bloom(Color a,Color b,int n){
        var pixels=new int[n*n];var dither=new Random(347);
        for(int y=0;y<n;y++){
            double v=(2*y+1-n)*1.85/n;
            Color c=Blend(a,b,Math.Max(0,Math.Min(1,.5+.4*v)));
            for(int x=0;x<n;x++){
                double u=(2*x+1-n)*1.85/n;
                double r=Math.Sqrt(u*u+v*v);
                if(r>1.85||r<.90)continue;
                double d=Math.Max(0,r-.98);
                double tail=Math.Max(0,Math.Min(1,(1.85-r)/.42));
                double alpha=(.42*Math.Exp(-d*2.7)+.39*Math.Exp(-d*11))*tail*tail*(3-2*tail);
                double q=dither.NextDouble();
                pixels[y*n+x]=((int)(255*alpha+q)<<24)|((int)(c.R*alpha+q)<<16)|((int)(c.G*alpha+q)<<8)|(int)(c.B*alpha+q);
            }
        }
        return Image(n,pixels);
    }
    protected override void OnRender(DrawingContext dc){
        if(halo==null||ActualHeight<1||ActualWidth<1)return;
        move.X=ActualWidth*.5;move.Y=ActualHeight*.5;
        size.ScaleX=size.ScaleY=Math.Min(ActualWidth,ActualHeight)/200;
        dc.PushTransform(move);dc.PushTransform(size);
        double bass=spectrum.Bass;
        double average=0;
        for(int i=0;i<RecordSpectrum.Bands;i++)average+=spectrum.Level[i];
        average/=RecordSpectrum.Bands;
        double glow=(light?.34:.56)+bass*(light?.28:.44);
        if(barOpacity<1)glow*=.65;
        if(Exporting||Lightweight){bloomInk.Opacity=glow;dc.DrawDrawing(bloomLayer);}
        else{dc.PushOpacity(glow);dc.DrawImage(halo,Light);dc.Pop();}
        // Mirror each band left to right, from the low end to the highs.
        // Smooth neighboring heights and keep both the cue and the cover clear.
        for(int i=0;i<Bars;i++){
            int b=Math.Abs((i+Bars/4)%Bars-Bars/2);
            double level=spectrum.Level[Math.Min(RecordSpectrum.Bands-1,b)];
            double energy=Math.Max(0,Math.Min(1,level*1.60-average*.92));
            height[i]=2.2+energy*energy*(14+15*Math.Abs(rays[i].X))+.65*Math.Abs(rays[i].X);
        }
        double alpha=barOpacity*(.75+.24*bass);
        if(!Exporting)dc.PushOpacity(alpha);
        for(int i=0;i<Bars;i++){
            Point ray=rays[i];double h=104.5+.68*height[i]+.16*(height[(i+Bars-1)%Bars]+height[(i+1)%Bars]);
            var tip=new Point(h*ray.X,h*ray.Y);
            if(Exporting)bars[i].Brush.Opacity=alpha;
            dc.DrawLine(bars[i],new Point(105*ray.X,105*ray.Y),tip);
            if(h>112){
                double r=Math.Min(1.08,(h-112)*.19);
                if(Exporting)sparks[i].Opacity=alpha;
                dc.DrawEllipse(sparks[i],null,tip,r,r);
            }
        }
        if(!Exporting)dc.Pop();
        // Rotate the grooves and reflections, keeping the artwork upright.
        dc.PushTransform(spin);
        dc.DrawImage(vinyl,Face);
        dc.Pop();
        if(barOpacity<1)dc.PushOpacity(.36);
        dc.DrawEllipse(null,rim,Center,99.7,99.7);
        dc.PushTransform(orbit);
        dc.DrawGeometry(null,needle,tracks[0]);dc.DrawGeometry(null,highlight,tracks[1]);dc.DrawGeometry(null,trace,tracks[2]);
        dc.Pop();
        if(barOpacity<1)dc.Pop();
        double labelRadius=HasArtwork?80:31;
        if(HasArtwork)dc.DrawGeometry(picture,null,Label);
        else{
            dc.PushTransform(spin);
            dc.DrawDrawing(printed);
            dc.Pop();
        }
        if(barOpacity<1)dc.PushOpacity(.42);
        dc.DrawEllipse(null,bezel,Center,labelRadius,labelRadius);
        if(barOpacity<1)dc.Pop();
        if(!HasArtwork)dc.DrawEllipse(Brushes.Black,hole,Center,2.65,2.65);
        dc.Pop();dc.Pop();
    }
 }
}
