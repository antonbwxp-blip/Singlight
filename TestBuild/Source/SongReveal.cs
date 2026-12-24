using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace VoiceRoom {
 // A temporary layer inside the studio. No extra window or video assets.
 internal sealed class SongReveal:FrameworkElement {
    internal const int CoverMs=800,HoldMs=2300,ExitMs=1050;
    internal const int ExitAtMs=CoverMs+HoldMs,TotalMs=ExitAtMs+ExitMs;
    readonly Stopwatch clock=new Stopwatch();
    readonly TaskCompletionSource<bool> skip=new TaskCompletionSource<bool>();
    double exitAt=Double.PositiveInfinity;
    static double Ease(double t){
        t=Math.Max(0,Math.Min(1,t));return t*t*(3-2*t);
    }
    internal static double Fade(double ms,double exit){
        return Ease(ms/CoverMs)*(1-Ease((ms-exit)/ExitMs));
    }
    void Skip(){FinishTone.Stop();skip.TrySetResult(true);}
    void KeyPress(object sender,KeyEventArgs e){
        if(e.Key==Key.Escape||e.Key==Key.Space||e.Key==Key.Enter){e.Handled=true;Skip();}
    }
    void Frame(object sender,EventArgs e){
        double t=clock.Elapsed.TotalMilliseconds;
        Opacity=Fade(t,exitAt);InvalidateVisual();
    }
    internal static async Task Play(Window owner,Grid host,Func<Task> open){
        if(!SystemParameters.ClientAreaAnimation||SystemParameters.HighContrast||
           !host.IsVisible||owner.WindowState==WindowState.Minimized){
            open();return;
        }
        var veil=new SongReveal{ClipToBounds=true,Opacity=0,Cursor=Cursors.Hand,Focusable=true};
        Grid.SetRowSpan(veil,Math.Max(1,host.RowDefinitions.Count));
        Panel.SetZIndex(veil,Int32.MaxValue);
        veil.MouseDown+=(s,e)=>{e.Handled=true;veil.Skip();};
        veil.Unloaded+=delegate{veil.Skip();};
        host.Children.Add(veil);
        var keys=new KeyEventHandler(veil.KeyPress);
        owner.AddHandler(Keyboard.PreviewKeyDownEvent,keys,true);
        veil.clock.Start();
        CompositionTarget.Rendering+=veil.Frame;
        try{
            if(owner.IsActive)veil.Focus();
            await Task.WhenAny(veil.skip.Task,Task.Delay(CoverMs));
            if(!owner.IsLoaded)return;
            if(!veil.skip.Task.IsCompleted){
                veil.Opacity=1;
                // Present the opaque frame before opening Record.
                await Dispatcher.Yield(DispatcherPriority.Loaded);
            }
            if(!owner.IsLoaded)return;
            var ready=open();
            if(ready==null||veil.skip.Task.IsCompleted)return;
            // Loading audio overlaps the animation. Slow devices can finish
            // in Record with its usual progress indicator visible.
            var hold=Task.Delay(Math.Max(0,ExitAtMs-(int)veil.clock.ElapsedMilliseconds));
            await Task.WhenAny(veil.skip.Task,Task.WhenAll(hold,ready),Task.Delay(HoldMs+900));
            if(veil.skip.Task.IsCompleted)return;
            veil.exitAt=veil.clock.Elapsed.TotalMilliseconds;
            await Task.WhenAny(veil.skip.Task,Task.Delay(ExitMs));
        }finally{
            CompositionTarget.Rendering-=veil.Frame;
            owner.RemoveHandler(Keyboard.PreviewKeyDownEvent,keys);
            veil.clock.Stop();host.Children.Remove(veil);
        }
    }

    static Brush Halo(Color c){
        var b=new RadialGradientBrush(c,Color.FromArgb(0,c.R,c.G,c.B));b.Freeze();return b;
    }
    static Brush Gradient(Color a,Color b,Color c){
        var fill=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,.85)};
        fill.GradientStops.Add(new GradientStop(a,0));
        fill.GradientStops.Add(new GradientStop(b,.5));
        fill.GradientStops.Add(new GradientStop(c,1));
        fill.Freeze();return fill;
    }
    // Take one palette snapshot per reveal. Animation frames only read frozen brushes.
    readonly Brush Backdrop,CenterGlow,Tile,Bars,Ribbon,Glint;
    readonly Brush[] Ink=new Brush[4],Light=new Brush[4];
    internal SongReveal():this(role=>StudioColors.Snapshot(role).Color){}
    internal SongReveal(Func<string,Color> color){
        Color panel=color("Panel"),accent=color("Accent"),second=color("Second"),text=color("Text");
        Color mid=StudioColors.Blend(accent,second,.5);
        Backdrop=PaletteItem.Solid(panel);
        CenterGlow=Halo(color("Canvas"));
        var shades=new[]{accent,mid,second,StudioColors.Blend(accent,text,.65)};
        for(int i=0;i<shades.Length;i++){
            Light[i]=Halo(shades[i]);
            Ink[i]=PaletteItem.Solid(StudioColors.Blend(shades[i],text,.24));
        }
        Ribbon=Gradient(second,mid,accent);
        Tile=Gradient(StudioColors.Blend(second,accent,.42),second,StudioColors.Blend(second,text,.24));
        Bars=PaletteItem.Solid(color("OnSecond"));
        Glint=Bars;
    }
    static readonly double[] Heights={14,34,52,26,14};
    static readonly Geometry Star=MakeStar();
    static Geometry MakeStar(){
        var g=Geometry.Parse("M0,-1 Q.09,-.11 .82,0 Q.09,.11 0,1 Q-.09,.11 -.82,0 Q-.09,-.11 0,-1 Z");
        g.Freeze();return g;
    }
    void Spark(DrawingContext dc,Point p,double radius,int shade){
        if(radius<.25)return;
        dc.DrawEllipse(Light[shade],null,p,radius*1.75,radius*1.75);
        dc.PushTransform(new MatrixTransform(radius,0,0,radius,p.X,p.Y));
        dc.DrawGeometry(Ink[shade],null,Star);
        dc.PushTransform(new ScaleTransform(.54,.54));
        dc.DrawGeometry(Glint,null,Star);
        dc.Pop();dc.Pop();
    }
    const double Tau=Math.PI*2;
    static Point Orbit(double u,double span,int side){
        double angle=Tau*u;
        double x=span*Math.Cos(angle),y=span*.36*Math.Sin(angle);
        return new Point(.9*x-side*.43*y,side*.43*x+.9*y);
    }
    void Trail(DrawingContext dc,double t,double strength,int side){
        double head=side*.5+t*.65+(side>0?.16:.63);
        double radius=124+160*(1-Ease((t-.19)/.96));
        for(int j=0;j<3;j++){
            var curve=new StreamGeometry();
            using(var ctx=curve.Open()){
                for(int i=0;i<=60;i++){
                    double f=i/60.0;
                    var p=Orbit(head-(1-f)*.64,radius+(1-f)*(30+j*13),side);
                    if(i==0)ctx.BeginFigure(p,false,false);else ctx.LineTo(p,true,true);
                }
            }
            dc.PushOpacity(strength*(j==0?.72:.28));
            dc.DrawGeometry(null,new Pen(Ribbon,j==0?1.45:.82),curve);
            dc.Pop();
        }
        dc.PushOpacity(strength);
        Spark(dc,Orbit(head,radius,side),10,side>0?0:2);
        dc.Pop();
    }
    void Logo(DrawingContext dc,double t,double exit){
        double a=Ease((t-.55)/.49);
        if(a==0)return;
        double scale=(.36+.64*a+.10*Math.Sin(Math.PI*a))*(1-.26*exit);
        dc.PushOpacity(a*(1-exit));
        dc.PushTransform(new ScaleTransform(scale,scale));
        dc.PushTransform(new RotateTransform(-12*(1-a)));
        dc.DrawEllipse(Light[1],null,new Point(0,13),78,71);
        dc.DrawRoundedRectangle(Tile,new Pen(Glint,1.8),new Rect(-46,-46,92,92),27,27);
        for(int i=0;i<5;i++){
            double beat=Math.Max(0,t-.74-.058*i);
            double h=7+(Heights[i]-7)*Ease(beat/.27)+12*Math.Sin(beat*13)*Math.Exp(-beat*3.8);
            if(t>1.6)h+=3*Math.Sin(t*7-i*1.17)*Ease((t-1.6)/.26);
            dc.DrawRoundedRectangle(Bars,null,new Rect((i-2)*11.5-3.5,-h/2,7,h),3.5,3.5);
        }
        Spark(dc,new Point(37,-37),17*Ease((t-.86)/.2)*(.67+.33*Math.Cos((t-1.18)*6)),3);
        dc.Pop();dc.Pop();dc.Pop();
    }
    internal void Draw(DrawingContext dc,double width,double height,double t,double exit){
        // Stretch the entire choreography, including the orbit and the waveform beats.
        t*=1660.0/ExitAtMs;
        dc.DrawRectangle(Backdrop,null,new Rect(0,0,width,height));
        if(width<=0||height<=0||t<.10)return;
        double zoom=Math.Min(1.6,Math.Min(width/920,height/580));
        dc.PushTransform(new MatrixTransform(zoom,0,0,zoom,width*.5,height*.5));
        double rise=Ease((t-.1)/.52),bloom=Ease((t-.62)/.67);
        dc.PushOpacity(.40*rise*(1-exit));
        dc.DrawEllipse(Light[2],null,new Point(-150+70*bloom,24),326,186);
        dc.DrawEllipse(Light[0],null,new Point(150-70*bloom,-24),300,208);
        dc.DrawEllipse(Light[1],null,new Point(0,15),155,130);
        dc.Pop();
        dc.DrawEllipse(CenterGlow,null,new Point(),133,126);
        // Two filaments spiral into the waveform, then scatter on the downbeat.
        double trail=rise*(1-Ease((t-1.02)/.58))*(1-exit);
        if(trail>.002){Trail(dc,t,trail,1);Trail(dc,t,trail,-1);}
        for(int i=0;i<92;i++){
            double seed=i*.61803398875,phase=Tau*seed;
            double spread=.5+.5*Math.Sin(19.73*i+1);
            double depth=.5+.5*Math.Cos(9.37*i);
            double burst=Ease((t-.72-.22*depth)/.67);
            double r=50+(1-Ease((t-.08)/.82))*(245+spread*160)+burst*(25+157*spread)+exit*100;
            double angle=phase+t*(.26+.23*spread)+1.65*(1-burst)*(1-rise);
            var p=new Point(Math.Cos(angle)*r*1.22,Math.Sin(angle)*r*.80);
            double pulse=.56+.44*Math.Cos(phase+t*(4+depth*6));
            double size=rise*(1-exit)*(.34+.66*pulse)*(.52+.48*depth);
            if(i%6==0)Spark(dc,p,size*(7+11*spread),i/6%4);
            else{
                double d=size*(1.7+1.7*spread);
                if(d>.3)dc.DrawEllipse(Ink[i%4],null,p,d,d);
            }
        }
        Logo(dc,t,exit);
        dc.Pop();
    }

    protected override void OnRender(DrawingContext dc){
        double ms=clock.Elapsed.TotalMilliseconds;
        Draw(dc,ActualWidth,ActualHeight,ms/1000,Ease((ms-exitAt)/ExitMs));
    }
 }
}
