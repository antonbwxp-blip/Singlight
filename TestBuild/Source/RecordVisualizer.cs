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
    internal double Bass;
    internal RecordSpectrum(){
        edges[0]=1;
        for(int i=1;i<=Bands;i++)
            edges[i]=Math.Max(edges[i-1]+1,(int)Math.Round(5*(Math.Pow(118,i/(double)Bands)-1)));
    }
    internal void Clear(){Array.Clear(Level,0,Bands);Bass=0;}
    internal void Sample(OutputWindow source,int sample,double elapsed){
        source.Read(sample,left,right);
        fft.Analyze(left,0,re,im);
        for(int i=1;i<edges[Bands];i++)power[i]=re[i]*re[i]+im[i]*im[i];
        fft.Analyze(right,0,re,im);
        // A Hann window and a little more weight at the high end keep
        // quiet consonants, hats and bass notes legible at the same time.
        double low=0,attack=1-Math.Exp(-elapsed/.024),release=1-Math.Exp(-elapsed/.106);
        for(int b=0;b<Bands;b++){
            double energy=0;
            for(int k=edges[b];k<edges[b+1];k++){
                double p=(power[k]+re[k]*re[k]+im[k]*im[k])/(.375*N*N);
                energy+=p;
                if(k<=6)low+=p;
            }
            double weight=1+2.8*b/(Bands-1);
            double value=Math.Min(1,Math.Log(1+47*weight*Math.Sqrt(energy))/2.35);
            Level[b]+=(value-Level[b])*(value>Level[b]?attack:release);
        }
        double bass=Math.Min(1,Math.Sqrt(low)*4.2);
        Bass+=(bass-Bass)*(bass>Bass?attack:release);
    }
 }
 // Retained vinyl, cover and glow. Only the spectrum, rotation and small
 // highlights need to move. The audio clock also controls pause and seek.
 internal sealed class SpinningRecord : FrameworkElement {
    const int Bars=RecordSpectrum.Bands*2;
    static readonly Point Center=new Point(0,0);
    static readonly BitmapSource Vinyl=Grooves();
    static readonly Rect Face=new Rect(-100,-100,200,200);
    static readonly Rect Light=new Rect(-185,-185,370,370);
    static readonly Geometry Label=new EllipseGeometry(Center,80,80);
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
    Brush fallback;
    BitmapSource halo;
    ImageBrush picture;
    Color primary,secondary;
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
    internal void Palette(Color accent,Color alternate,bool paper){
        if(halo!=null&&primary==accent&&secondary==alternate&&light==paper)return;
        primary=accent;secondary=alternate;light=paper;
        halo=Bloom(accent,alternate);
        for(int i=0;i<Bars;i++){
            double t=.5+.5*rays[i].Y;
            Color shade=Blend(accent,alternate,t);
            bars[i]=Stroke(shade,2.02);
            sparks[i]=Stroke(Blend(shade,paper?Colors.Black:Colors.White,paper?.10:.55),1).Brush;
        }
        rim=Stroke(Blend(accent,alternate,.5),.64);
        needle=Stroke(Blend(accent,Colors.White,.36),1.38);
        trace=Stroke(Blend(alternate,Colors.White,.20),1.18);
        fallback=Stroke(Blend(accent,alternate,.32),4).Brush;
        InvalidateVisual();
    }
    internal void Update(double time,OutputWindow output,int sample){
        double dt=time-last;
        if(dt==0)return;
        last=time;
        spin.Angle=(time%24)*15;
        orbit.Angle=-(time%14)*360/14;
        if(output!=null&&Visibility==Visibility.Visible)
            spectrum.Sample(output,sample,dt<=0||dt>.15?1:dt);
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
    static BitmapSource Grooves(){
        const int n=860;
        var pixels=new int[n*n];
        for(int y=0;y<n;y++)for(int x=0;x<n;x++){
            double u=(2*x+1-n)/(double)n,v=(2*y+1-n)/(double)n,r=Math.Sqrt(u*u+v*v);
            if(r>1)continue;
            if(r<.79){pixels[y*n+x]=unchecked((int)0xff0d0c14);continue;}
            double sheen=Math.Abs((.806*u-.592*v)/r);
            double beam=Math.Pow(sheen,34),glint=Math.Pow(sheen,300);
            double groove=Math.Pow(.5+.5*Math.Cos(2*Math.PI*r*47),4);
            double gloss=10+34*beam+21*glint+10*Math.Pow(Math.Abs((.592*u+.806*v)/r),14);
            if(r>.814&&r<.983)gloss+=groove*(39+33*beam);
            else if(r>.986&&r<.993||r>.805&&r<.811)gloss+=22+30*beam;
            int value=(int)gloss;
            pixels[y*n+x]=unchecked((int)0xff000000)|(value<<16)|((value+2)<<8)|(value+10);
        }
        return Image(n,pixels);
    }
    // A smooth, fixed subpixel falloff avoids a visible outer circle or
    // moving noise when the bass changes. Build once per theme.
    static BitmapSource Bloom(Color a,Color b){
        const int n=576;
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
        dc.PushOpacity((light?.34:.56)+bass*(light?.28:.44));dc.DrawImage(halo,Light);dc.Pop();
        // Mirror each band left to right, from the low end to the highs.
        // Smooth neighboring heights and keep both the cue and the cover clear.
        for(int i=0;i<Bars;i++){
            int b=Math.Abs((i+Bars/4)%Bars-Bars/2);
            double level=spectrum.Level[Math.Min(RecordSpectrum.Bands-1,b)];
            double energy=Math.Max(0,Math.Min(1,level*1.60-average*.92));
            height[i]=2.2+energy*energy*(14+15*Math.Abs(rays[i].X))+.65*Math.Abs(rays[i].X);
        }
        dc.PushOpacity(.75+.24*bass);
        for(int i=0;i<Bars;i++){
            Point ray=rays[i];double h=104.5+.68*height[i]+.16*(height[(i+Bars-1)%Bars]+height[(i+1)%Bars]);
            var tip=new Point(h*ray.X,h*ray.Y);
            dc.DrawLine(bars[i],new Point(105*ray.X,105*ray.Y),tip);
            if(h>112){
                double r=Math.Min(1.08,(h-112)*.19);
                dc.DrawEllipse(sparks[i],null,tip,r,r);
            }
        }
        dc.Pop();
        // Rotate the grooves and reflections, keeping the artwork upright.
        dc.PushTransform(spin);
        dc.DrawImage(Vinyl,Face);
        dc.Pop();
        dc.DrawEllipse(null,rim,Center,99.7,99.7);
        dc.PushTransform(orbit);
        dc.DrawGeometry(null,needle,tracks[0]);dc.DrawGeometry(null,Highlight,tracks[1]);dc.DrawGeometry(null,trace,tracks[2]);
        dc.Pop();
        if(picture!=null)dc.DrawGeometry(picture,null,Label);
        else{
            dc.DrawEllipse(fallback,null,Center,80,80);
            for(int i=-3;i<=3;i++){
                double h=10+(3-Math.Abs(i))*8;
                dc.DrawRoundedRectangle(Brushes.Black,null,new Rect(i*10-3,-h,6,2*h),3,3);
            }
        }
        dc.DrawEllipse(null,Bezel,Center,80,80);
        if(picture==null)dc.DrawEllipse(Brushes.Black,Hole,Center,2.65,2.65);
        dc.Pop();dc.Pop();
    }
 }
}
