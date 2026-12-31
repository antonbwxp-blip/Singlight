using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VoiceRoom {
 // Each display owns its bitmap. The GL context is shared by the dispatcher,
 // including off-screen exports. It never owns a playback clock or a timer.
 internal sealed class ConcertScene {
    internal static readonly string[] Names={"Studio background","Neon Road","Midnight City","Solar Eclipse","Golden Peaks","Meteor Orbit","Frozen Peaks","Aurora Tide","Dark Red"};
    internal const int Hellscape=8;
    static readonly string[] Colors={"","29F3E6 FC5748 42F9E7 2B333F","8764FF EB68BC FFC376 312D45","ED3613 FF8F39 FFAC52 362D31",
        "FA903E FF603B FFDC72 33394A","9870FF EA60BA 64EEFF 332C45","79AADE 8A96CE A0EDFF 2A313B","20DDB2 9B45F4 75FFB0 2A343E","EE1807 FF5812 771A11 210000"};
    internal static string LyricEffect(int scene){
        switch(Names[scene]){
            case "Neon Road":return "Neon Pulse";
            case "Midnight City":return "Prism";
            case "Solar Eclipse":return "Phoenix";
            case "Golden Peaks":return "Liquid Light";
            case "Meteor Orbit":return "Starlight";
            case "Frozen Peaks":return "Quicksilver";
            case "Aurora Tide":return "Aurora";
            case "Dark Red":return "Lava";
            default:return null;
        }
    }
    internal static int Index(string name){return Math.Max(0,Array.IndexOf(Names,name));}
    internal static Color Tone(int n,int k){return (Color)ColorConverter.ConvertFromString("#"+Colors[n].Split(' ')[k]);}
    [ThreadStatic] static SceneGL renderer;
    [ThreadStatic] static bool unavailable;
    readonly int scene;
    internal Color OverlayA,OverlayB;
    readonly byte[] bands=new byte[RecordSpectrum.Bands];
    readonly Pen line,orbit;
    readonly Brush cue;
    WriteableBitmap bitmap;
    BitmapSource still;
    internal bool Hardware{get{return bitmap!=null;}}
    internal ConcertScene(int n){
        scene=n;
        OverlayA=Tone(n,0);OverlayB=Tone(n,1);
        cue=new SolidColorBrush(Tone(n,2));cue.Freeze();
        line=new Pen(new SolidColorBrush(Tone(n,2)),1.4);line.Freeze();
        orbit=new Pen(new SolidColorBrush(Color.FromArgb(65,232,241,255)),.9);orbit.Freeze();
    }
    internal void Draw(DrawingContext dc,double w,double h,double y,double radius,double seconds,double bass,double power,double[] spectrum,int density,bool forceFallback=false,bool road=false,bool meteors=false){
        if(w<2||h<2)return;
        // Fit the celestial disc to the record slot, including tall split views.
        double unit=radius>0?Math.Min(radius/.147,Math.Min(h*1.54,w*1.73)):Math.Min(h,w*1.6);
        unit=Math.Max(1,unit);
        if(!unavailable&&!forceFallback){
            try{
                if(renderer==null)renderer=new SceneGL();
                double scale=density>0?density:Math.Min(1,Math.Min(1920/w,1080/h));
                int width=Math.Max(2,(int)Math.Round(w*scale)),height=Math.Max(2,(int)Math.Round(h*scale));
                if(bitmap==null||bitmap.PixelWidth!=width||bitmap.PixelHeight!=height)
                    // The shader always outputs alpha 1. UHD pixels are already premultiplied.
                    bitmap=new WriteableBitmap(width,height,96,96,density==2?PixelFormats.Pbgra32:PixelFormats.Bgra32,null);
                for(int i=0;i<bands.Length;i++)bands[i]=(byte)(255*Math.Max(0,Math.Min(1,spectrum[i])));
                renderer.Draw(scene,bitmap,(float)(y*scale),(float)(unit*scale),(float)seconds,(float)bass,(float)power,bands,road,meteors,OverlayA,OverlayB);
                dc.DrawImage(bitmap,new Rect(0,0,w,h));
                if(scene==Hellscape)Embers(dc,w,h,y,unit,seconds,power);
                return;
            }catch(Exception ex){
                System.Diagnostics.Trace.WriteLine("Using offline concert artwork: "+ex.Message);
                // Keep every frame on the same renderer. A failed worker restarts
                // the export on the main dispatcher with the usual fallback.
                if(StudioColors.RenderingMovie)throw;
                unavailable=true;
                if(renderer!=null){renderer.Dispose();renderer=null;}
            }
        }
        bitmap=null;
        if(still==null){
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Concert.bin"))
            using(var data=new BinaryReader(stream)){
                for(int i=1;i<scene;i++)stream.Seek(data.ReadInt32(),SeekOrigin.Current);
                using(var source=new MemoryStream(data.ReadBytes(data.ReadInt32()))){
                    still=BitmapFrame.Create(source,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);still.Freeze();
                }
            }
        }
        // No GL driver (e.g. Remote Desktop). Preserve the scene, animate
        // the spectrum, orbit and lights with ordinary WPF drawing calls.
        double widthArt=unit*16/9,top=y-unit*.264;
        var rect=new Rect((w-widthArt)*.5,top,widthArt,unit);
        var paint=new ImageBrush(still){Viewport=rect,ViewportUnits=BrushMappingMode.Absolute,TileMode=TileMode.FlipXY};
        dc.DrawRectangle(paint,null,new Rect(0,0,w,h));
        if(scene==Hellscape){
            Embers(dc,w,h,y,unit,seconds,power);
            return;
        }
        var c=new Point(w*.5,y);
        double r=.202*unit;
        dc.DrawEllipse(null,orbit,c,r,r);
        dc.DrawEllipse(cue,null,new Point(c.X+r*Math.Cos(.206*seconds),c.Y+r*Math.Sin(.206*seconds)),unit*.003,unit*.003);
        for(int i=0;i<144;i++){
            double angle=i*Math.PI/72;
            var v=new Vector(Math.Sin(angle),-Math.Cos(angle));
            double energy=spectrum[Math.Min(spectrum.Length-1,Math.Abs(i-72)*spectrum.Length/72)];
            dc.DrawLine(line,c+v*(.133*unit),c+v*((.136+.05*energy)*unit));
        }
    }

    // OpenGL 3.3 via the Windows display driver. No runtime download or
    // external GL package. All names and resources belong to this context.
    static readonly Brush[] sparks=SparkBrushes();
    static Brush[] SparkBrushes(){
        var brushes=new Brush[32];
        for(int i=0;i<brushes.Length;i++){
            var glow=new RadialGradientBrush{Opacity=i/31.0};
            glow.GradientStops.Add(new GradientStop(Color.FromRgb(255,174,63),0));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(220,255,71,5),.21));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(38,255,29,1),.52));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(0,255,18,0),1));
            glow.Freeze();brushes[i]=glow;
        }
        return brushes;
    }
    // Analytic positions make paused frames and out-of-order export identical.
    static void Embers(DrawingContext dc,double w,double h,double y,double unit,double t,double power){
        for(int i=0;i<108;i++){
            double age=t*(.055+.008*(i%9))+i*.618034;
            age-=Math.Floor(age);
            double s=Math.Sin(i*81.72);
            double x=w*(.5+.49*s+.012*Math.Sin(age*8+i*7.1)+.04*age*Math.Sin(i*2.7));
            double cy=y+unit*(.21+.21*Math.Abs(s)-age*(.46+i%7*.06));
            if(cy<0||cy>=h)continue;
            double amount=Math.Sin(Math.PI*age)*(.62+.32*power)*(.74+.26*Math.Sin(3*t+i*5));
            amount*=Math.Min(1,Math.Abs(x/w-.5)*5);
            int key=Math.Max(0,Math.Min(31,(int)(31*amount+.5)));
            if(key==0)continue;
            double size=Math.Max(2,unit*(.003+.00082*(i%6)));
            dc.DrawRectangle(sparks[key],null,new Rect(x-size,cy-size*1.35,2*size,size*2.7));
        }
    }
    sealed class SceneGL:IDisposable {
        const string GL="opengl32.dll";
        [StructLayout(LayoutKind.Sequential,Size=40)]
        struct PixelFormatInfo{internal ushort size,version;internal uint flags;internal byte type,bits;}
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr CreateWindowEx(int styles,string cls,string name,int style,int x,int y,int w,int h,IntPtr owner,IntPtr menu,IntPtr module,IntPtr arg);
        [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr window,IntPtr dc);
        [DllImport("user32.dll")]static extern bool DestroyWindow(IntPtr window);
        [DllImport("gdi32.dll")]static extern int ChoosePixelFormat(IntPtr dc,ref PixelFormatInfo fmt);
        [DllImport("gdi32.dll")]static extern bool SetPixelFormat(IntPtr dc,int n,ref PixelFormatInfo fmt);
        [DllImport(GL)]static extern IntPtr wglCreateContext(IntPtr dc);
        [DllImport(GL)]static extern bool wglMakeCurrent(IntPtr dc,IntPtr ctx);
        [DllImport(GL)]static extern IntPtr wglGetCurrentDC();
        [DllImport(GL)]static extern IntPtr wglGetCurrentContext();
        [DllImport(GL)]static extern bool wglDeleteContext(IntPtr ctx);
        [DllImport(GL,ExactSpelling=true)]static extern IntPtr wglGetProcAddress(string name);
        [DllImport(GL)]static extern void glViewport(int x,int y,int w,int h);
        [DllImport(GL)]static extern void glGenTextures(int n,out uint texture);
        [DllImport(GL)]static extern void glBindTexture(uint type,uint texture);
        [DllImport(GL)]static extern void glTexParameteri(uint type,uint pname,int param);
        [DllImport(GL)]static extern void glTexImage2D(uint type,int level,int format,int w,int h,int border,uint pixels,uint kind,byte[] bytes);
        [DllImport(GL)]static extern void glTexSubImage2D(uint type,int level,int x,int y,int w,int h,uint pixels,uint kind,byte[] bytes);
        [DllImport(GL)]static extern void glReadPixels(int x,int y,int w,int h,uint format,uint kind,IntPtr pixels);
        [DllImport(GL)]static extern void glDrawArrays(uint mode,int first,int count);
        [DllImport(GL)]static extern uint glGetError();
        delegate void Id(uint id);
        delegate uint NewShader(uint type);
        delegate uint NewProgram();
        delegate void Source(uint shader,int count,ref IntPtr code,IntPtr length);
        delegate void Check(uint obj,uint pname,out int value);
        delegate void Pair(uint a,uint b);
        delegate void Gen(int count,out uint id);
        delegate void Attach(uint target,uint attachment,uint type,uint tex,int level);
        delegate int Location(uint program,string name);
        delegate void IntUniform(int loc,int value);
        delegate void FloatUniform(int loc,float value);
        delegate void RGB(int loc,float r,float g,float b);
        delegate void Box(int loc,float x,float y,float z,float w);
        static T Load<T>(string name) where T:class{
            IntPtr p=wglGetProcAddress("gl"+name);
            if(p.ToInt64()>=-1&&p.ToInt64()<4)throw new NotSupportedException(name);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(p,typeof(T));
        }
        const uint Tex=0x0DE1,Unit=0x84C0,FB=0x8D40,Red=0x1903,RGBA=0x1908,Byte=0x1401;
        IntPtr hwnd,dc,ctx;
        uint output,noise,spectrum,frame;
        int width,height,lastScene;
        readonly uint[] programs=new uint[Names.Length];
        Id active,use;
        Location get;
        FloatUniform value;
        Box box;
        RGB rgb;
        int clock,low,loud,layout,roadFlag,meteorFlag,firstTint,secondTint;
        internal SceneGL(){
            var old=wglGetCurrentContext();var prior=wglGetCurrentDC();
            try{
                hwnd=CreateWindowEx(0,"STATIC","",unchecked((int)0x80000000),0,0,1,1,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
                if(hwnd==IntPtr.Zero)throw new NotSupportedException("Offscreen surface");
                dc=GetDC(hwnd);
                var format=new PixelFormatInfo{size=40,version=1,flags=0x24,bits=32};
                int n=ChoosePixelFormat(dc,ref format);
                if(n==0||!SetPixelFormat(dc,n,ref format))throw new NotSupportedException("Pixel format");
                ctx=wglCreateContext(dc);
                if(ctx==IntPtr.Zero||!wglMakeCurrent(dc,ctx))throw new NotSupportedException("Graphics context");
                active=Load<Id>("ActiveTexture");use=Load<Id>("UseProgram");get=Load<Location>("GetUniformLocation");
                value=Load<FloatUniform>("Uniform1f");box=Load<Box>("Uniform4f");
                Load<Gen>("GenFramebuffers")(1,out frame);Load<Pair>("BindFramebuffer")(FB,frame);
                var random=new byte[512*512];new Random(761).NextBytes(random);
                noise=Texture(0,512,512,Red,random);spectrum=Texture(1,RecordSpectrum.Bands,1,Red,null);
                output=Texture(2,2,2,RGBA,null);
                Load<Attach>("FramebufferTexture2D")(FB,0x8CE0,Tex,output,0);
                System.Windows.Threading.Dispatcher.CurrentDispatcher.ShutdownStarted+=Shutdown;
            }catch{
                wglMakeCurrent(prior,old);Dispose();throw;
            }finally{wglMakeCurrent(prior,old);}
        }
        uint Texture(uint slot,int w,int h,uint format,byte[] bytes){
            uint tex;active(Unit+slot);glGenTextures(1,out tex);glBindTexture(Tex,tex);
            glTexParameteri(Tex,0x2801,0x2601);glTexParameteri(Tex,0x2800,0x2601);
            glTexImage2D(Tex,0,(int)format,w,h,0,format,Byte,bytes);return tex;
        }
        void Shader(uint program,uint kind,string code){
            uint shader=Load<NewShader>("CreateShader")(kind);
            var ptr=Marshal.StringToHGlobalAnsi(code);
            try{Load<Source>("ShaderSource")(shader,1,ref ptr,IntPtr.Zero);}
            finally{Marshal.FreeHGlobal(ptr);}
            Load<Id>("CompileShader")(shader);
            int ok;Load<Check>("GetShaderiv")(shader,0x8B81,out ok);
            if(ok==0)throw new NotSupportedException("Scene shader");
            Load<Pair>("AttachShader")(program,shader);
            Load<Id>("DeleteShader")(shader);
        }
        void Select(int n){
            uint p=programs[n];
            if(p==0){
                p=Load<NewProgram>("CreateProgram")();
                Shader(p,0x8B31,"#version 330\nvoid main(){gl_Position=vec4(vec2((gl_VertexID<<1)&2,gl_VertexID&2)*2.-1.,0.,1.);}");
                Shader(p,0x8B30,Fragment.Replace("@N@",n.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                Load<Id>("LinkProgram")(p);
                int ok;Load<Check>("GetProgramiv")(p,0x8B82,out ok);
                if(ok==0)throw new NotSupportedException("Scene program");
                programs[n]=p;
            }
            use(p);
            var sample=Load<IntUniform>("Uniform1i");sample(get(p,"tex0"),0);sample(get(p,"sp"),1);
            rgb=Load<RGB>("Uniform3f");
            firstTint=get(p,"overlayA");secondTint=get(p,"overlayB");
            var names=new[]{"a","b","ink","sky"};
            for(int i=0;i<4;i++){
                Color c=Tone(n,i);rgb(get(p,names[i]),c.R/255f,c.G/255f,c.B/255f);
            }
            clock=get(p,"tm");low=get(p,"bass");loud=get(p,"power");layout=get(p,"layoutPx");
            roadFlag=get(p,"showRoad");meteorFlag=get(p,"showMeteors");lastScene=n;
        }
        internal void Draw(int n,WriteableBitmap target,float cy,float unit,float seconds,float bass,float power,byte[] bands,bool road,bool meteors,Color first,Color second){
            var old=wglGetCurrentContext();var prior=wglGetCurrentDC();
            if(!wglMakeCurrent(dc,ctx))throw new NotSupportedException("Graphics session");
            try{
                if(lastScene!=n)Select(n);
                if(width!=target.PixelWidth||height!=target.PixelHeight){
                    width=target.PixelWidth;height=target.PixelHeight;
                    active(Unit+2);glBindTexture(Tex,output);
                    glTexImage2D(Tex,0,(int)RGBA,width,height,0,RGBA,Byte,null);glViewport(0,0,width,height);
                }
                active(Unit+1);glBindTexture(Tex,spectrum);
                glTexSubImage2D(Tex,0,0,0,bands.Length,1,Red,Byte,bands);
                value(clock,seconds);value(low,bass);value(loud,power);box(layout,width,height,cy,unit);
                value(roadFlag,road?1:0);value(meteorFlag,meteors?1:0);
                if(road||meteors){
                    rgb(firstTint,first.R/255f,first.G/255f,first.B/255f);
                    rgb(secondTint,second.R/255f,second.G/255f,second.B/255f);
                }
                glDrawArrays(4,0,3);
                target.Lock();
                try{
                    glReadPixels(0,0,width,height,0x80E1,Byte,target.BackBuffer);
                    if(glGetError()!=0)throw new NotSupportedException("Drawing scene");
                    target.AddDirtyRect(new Int32Rect(0,0,width,height));
                }finally{target.Unlock();}
            }finally{wglMakeCurrent(prior,old);}
        }
        void Shutdown(object sender,EventArgs e){Dispose();}
        public void Dispose(){
            System.Windows.Threading.Dispatcher.CurrentDispatcher.ShutdownStarted-=Shutdown;
            if(ctx!=IntPtr.Zero){wglDeleteContext(ctx);ctx=IntPtr.Zero;}
            if(dc!=IntPtr.Zero){ReleaseDC(hwnd,dc);dc=IntPtr.Zero;}
            if(hwnd!=IntPtr.Zero){DestroyWindow(hwnd);hwnd=IntPtr.Zero;}
        }
        const string Fragment=@"#version 330
#define TRACK @N@
uniform float tm,bass,power,showRoad,showMeteors;
uniform sampler2D tex0,sp;
uniform vec3 a,b,ink,sky,overlayA,overlayB;
uniform vec4 layoutPx;
out vec4 frag;
#define PI 3.14159265
#define TAU 6.28318531
float noise(vec2 p){return textureLod(tex0,(p+.5)/512.,0.).r;}
float fb(vec2 p){return .52*noise(p)+.27*noise(p*2.15+3.)+.14*noise(p*4.7+9.)+.07*noise(p*9.4);}
float sat(float x){return clamp(x,0.,1.);}
float band(float x,float w){return 1.-smoothstep(w,w+.00065,abs(x));}
float glow(float x,float w){return exp(-abs(x)*w);}
float pulse(float t,float k){return abs(fract(t*k)-.5);}
float stars(vec2 v,float size,float thresh){
 vec2 p=v*size;vec2 id=floor(p);vec2 point=fract(p)-.16-.68*vec2(noise(id),noise(-id+70.));
 float r=noise(id*7.13+80.);float d=length(point);
 return step(thresh,r)*(.55+.45*sin(70.*r+tm*(.3+r)))*(.62*glow(d,30.)+.80*(1.-smoothstep(.003,.036,d)));
}
void main(){
 float t=tm; vec2 uv=gl_FragCoord.xy/layoutPx.xy;
 vec2 v=vec2(.5+(gl_FragCoord.x-layoutPx.x*.5)/(1.77777778*layoutPx.w),.264+(gl_FragCoord.y-layoutPx.z)/layoutPx.w);
 vec2 p=(v-vec2(.5,.264))*vec2(1.77777778,1);
 float x=p.x, y=p.y;
 float r=length(p); float an=atan(p.y,p.x);float theta=an/TAU+.5;
 float meter=texture(sp,vec2(.013+.964*abs(fract(theta+.25)*2.-1.),.5)).r;
 float hole=.120+.004*bass;
 float haze=fb(p*vec2(3.,3.7)+vec2(-t*.021,t*.017));float cloud=fb(p*vec2(8.,5.)+haze*2.+vec2(t*.029,0.));
 vec3 col=sky;
 float sun=.44+.32*power;
 col+=mix(a,b,sat(.5+x*.85+.3*sin(.34*t+p.y*3.)))*(.10+.25*haze)*(.35+.65*cloud)*glow(y-.02,3.);
 col+=a*glow(r,7.)*(.26+.3*cloud);
 col+=b*glow(y-.137,24.)*(.06+.14*cloud);
 float s=stars(p+vec2(t*.002,0.),42.,.84)+stars(p*2.02+vec2(0,t*.004),43.,.93)*.45;
 col+=mix(a,vec3(1),.67)*s*(.43+.47*haze);
 // Layered, audio-reactive night landscapes
 #if TRACK==8
 // Dark Red. Light from the lava catches the undersides of drifting clouds.
 // Keep their profiles fixed in world space while smoke and magma move.
 vec3 coal=vec3(.039,.009,.017),fire=vec3(1.,.109,.012),hot=vec3(1.,.46,.105);
 float smoke=fb(p*vec2(6.,8.)+cloud*3.+vec2(-t*.025,t*.058));
 float ash=fb(p*vec2(21.,32.)+vec2(t*.07,t*.11)+smoke*4.);
 float vapour=.6*smoke+.4*ash;
 float plume=fb(p*vec2(13.,4.)+vec2(.04*t,.18*t)+vapour*2.);
 float horizon=y-.152+.086*(plume-.5);
 float valley=glow(x,2.4);
 float light=glow(horizon,5.)*(.48+.63*valley+.13*power);
 col=coal+fire*(.084+light)*pow(vapour*1.67,2.);
 col+=fire*glow(horizon,13.)*(.38+.25*valley+.11*bass);
 col+=hot*glow(horizon,22.)*(.21+.38*plume)*valley;
 for(int k=0;k<4;k++){
  float z=float(k);
  float u=x*(4.+z)+z*31.;
  float slope=abs(x);
  float ridge=fb(vec2(u,32.+z))-.5;
  float spire=abs(noise(vec2(u*4.8,21.+z))-.5);
  float h=.145+.061*z-slope*(.24+.019*z)+(.13+.19*slope)*ridge-.075*spire;
  h+=.009*(noise(vec2(u*35.,z))-.5)+.076*glow(x,6.);
  float d=y-h;
  vec3 rock=coal*(1.4-.22*z)+fire*(.31-.08*z)*(.58+.54*vapour);
  float seam=fb(vec2(u*9.+y*19.,y*11.+z*4.));
  rock+=fire*(.25+.61*glow(d,15.))*pow(seam,4.);
  rock+=fire*(.17*glow(d,45.)+.39*glow(d,510.))*(.6+.48*ash);
  col=mix(col,rock,smoothstep(-.0008,.0008,d));
 }
 // Broken ribbons of lava flow between plates of cooled rock.
 float bed=y-.178;
 if(bed>0.){
  float depth=1./(.13+bed);
  vec2 ground=vec2(x*depth,depth)*vec2(3.,2.);
  float drift=fb(ground*.7+vec2(.0,t*.044));
  float crust=fb(ground*2.3+drift*3.+vec2(.0,t*.12));
  float fissure=abs(fb(ground+drift*2.+crust*.38)-.49);
  float lava=glow(fissure,23.)*smoothstep(.26,.7,drift)*(.57+.35*power);
  vec3 floorCol=coal+fire*(.06+lava*1.32+.34*glow(bed,12.))+hot*lava*lava;
  col=mix(col,floorCol,smoothstep(0.,.016,bed));
 }
 #elif TRACK==2
 float skyline=y-.117;
 for(int i=0;i<3;i++){
   float row=floor((x+float(i)*.07)*43.);
   float h=noise(vec2(row,30+i))*2.-1.;
   float ht=.035+.076*h+.07*abs(x)+.046*float(2-i);
   float top=skyline+ht*smoothstep(.10,.45,abs(x))-.033*float(i);
   float win=step(.78,noise(vec2(floor(x*230.),floor(y*166.))+float(i)));
   if(top>0.){
     col=mix(sky,b,.12-.048*float(i))*(.75+.35*h);
     col+=mix(b,ink,.65)*win*step(.18,pulse(x,230.))*step(.16,pulse(y,166.))*(.17+.20*glow(top,18.));
   }else col+=b*.083*glow(top,150.);
 }
 if(skyline>.089)col+=b*.16*glow(x,2.)*glow(skyline-.089,12.)*(.4+.6*noise(vec2(x*22.,y*420.-t)));
 #elif TRACK==3
 vec2 q=mat2(.97,-.243,.243,.97)*p;float d=length(q*vec2(.68,7.));
 float whirl=fb(vec2(12.*d-t*.8,q.y*46.+t*.24));
 col+=mix(b,a,sat(whirl*1.6))*glow(d-.139,6.)*(.25+whirl*.68);
 col+=b*(glow(q.y,38.)*.82+glow(q.y,750.)*.83)*glow(q.x,2.8);
 col+=ink*glow(d-.145,.5*240.)*whirl;
 col+=b*stars(p*vec2(1.1,.75)+vec2(-.006*t,.032*t),29.,.95);
 #elif TRACK==4 || TRACK==6
 float sunY=.146;
 col+=mix(a,b,.62)*(.40+.54*cloud)*glow(y-.06,9.);
 for(int k=0;k<5;k++){
  float z=float(k);
  float u=x*4.+z*35.+.034*sin(.1*t+z);
  float hill=fb(vec2(u,24.+z))-.5;
  float peak=abs(noise(vec2(u*6.,z*40.))-.5)*.023;
  float h=hill*(.20+.2*abs(x))+.032*z+.058-abs(x)*.22+peak+.07*glow(x,7.);
  #if TRACK==6
  h-=.048*abs(sin(9.*u))+.051*glow(x-.5,6.);
  #endif
  if(y>h)col=mix(sky*.53,mix(a,b,.37),(.32-z*.068)*(.66+.34*glow(x,3.)))+a*(.11*glow(y-h,31.)+.11*glow(y-h,420.))*(1.-z*.20);
 }
 #elif TRACK==5
 float orbit=length(mat2(.92,-.39,.39,.92)*p*vec2(.78,3.45));
 col+=mix(b,ink,haze)*(.08*glow(orbit-.6,4.)+.45*band(orbit-.62,.0006)+.15*glow(orbit-.62,115.));
 col+=mix(ink,b,.4)*pow(cloud,4.)*.83;
 #elif TRACK==7
 for(int j=0;j<3;j++){
  float z=float(j);float w=y+.01-.10*sin(x*5.2+.49*t+z*1.5)-.042*sin(x*11.-t*.22+z);
  float waves=.45+.55*sin(570.*w+sin(x*15.+z)*6.);
  col+=mix(a,b,.5+.5*cos(x*4.+z))*(.065+.25*waves)*glow(w,27.)*(.48+.5*cloud);
  col+=ink*.40*band(w,.00054);
 }
 #endif
 // Shared scene layers stay behind the disc, spectrum and lyric fade.
 if(showRoad>.5){
  float road=y-.138;
  if(road>0.){
   float distanceZ=road+.033,depth=1./distanceZ;
   float dx=pulse(x*depth,1.3)*distanceZ;
   float dy=pulse(.46*depth+.66*t,1.)*distanceZ*distanceZ;
   vec3 neon=mix(overlayA,overlayB,sat(.42+1.4*x));
   #if TRACK==1
   col=mix(sky*.6,neon*.14,.23+.47*glow(x,7.));
   #endif
   col+=neon*(band(dx,.0005)+band(dy,.00065))*.36*smoothstep(.0,.04,road);
   col+=neon*.12*(glow(dx,300.)+glow(dy,150.));
   col+=neon*glow(x,4.)*glow(road,10.)*.26;
  }
  col+=mix(overlayA,overlayB,sat(.52+x))*(band(road,.00038)*.85+glow(road,150.)*.36);
  for(int i=0;i<4;i++){
   float q=abs(x)+.09*y-.25-float(i)*.148;
   float side=abs(y+.018)-.035-.3*abs(x);
   float dist=abs(q)+abs(side)*.62;
   col+=mix(overlayB,overlayA,step(0.,x))*.095*glow(dist,33.);
   col+=mix(overlayB,overlayA,step(0.,x))*.46*band(side,.00048)*smoothstep(.0,.11,.14-abs(q))*step(.24,abs(x));
  }
 }
 if(showMeteors>.5){
  // The ten parallel trails are .04 apart. At half that distance
  // the next trail contributes less than 1/16000 of a color channel.
  float lane=.20-y-x*.42;
  float z=floor(lane*25.+.5);
  float d=abs(z*.04-lane);
  if(z>=0.&&z<10.&&d<.019){
   float behind=mod(t*.05+z*.142,1.35)-.63-x;
   if(behind>=0.)col+=mix(overlayA,overlayB,step(5.,z))*exp(-490.*d-12.*behind)*.84;
  }
 }
 #if TRACK==8
 // Preserve the dark lyric area while the lava continues along the edges.
 col*=1.-.91*smoothstep(.16,.37,y)*(1.-smoothstep(.25,.49,abs(uv.x-.5)));
 frag=vec4(col,1.);
 return;
 #endif
 // Celestial core, individually shaded and surrounded by a live spectrum
 vec3 edge=mix(a,b,.5+.5*sin(an+tm*.22));
 col+=edge*(.4+.22*bass)*glow(r-hole,46.);
 if(r<hole){
  float g=r/hole;
  vec3 core=mix(sky*.65,a*.29,pow(g,4.))+.018*cloud;
  #if TRACK==1
   float scan=pulse(y+.0008*sin(t*.81),140.);
   core+=mix(a,b,sat(.5+4.*y))*(.8+.19*power)*smoothstep(.075,.11,scan)*smoothstep(-.13,.115,y);
   core*=.65+.35*smoothstep(.0,.3,scan);
   core+=mix(a,b,.6)*.12*glow(y,19.);
  #elif TRACK==2
   float phase=length(p+vec2(.038,-.026))-.116;
   core=mix(core*.7,mix(ink,vec3(1.),.66)*(.84+.18*haze),smoothstep(-.0009,.0009,phase));
   core+=ink*.36*glow(phase,80.);
  #elif TRACK==3
   core=sky*.12+b*glow(r-hole,90.)*.27;
   core+=ink*glow(r-hole,800.)*1.5;
  #elif TRACK==4
   core=mix(vec3(1.,.96,.78),b*1.2,sat(.38+y*4.))*(.87+.22*cloud);
   core*=.86+.14*sin((y+cloud*.003)*270.);
  #elif TRACK==5
   core+=mix(a,b,.6)*(.02+.6*pow(fb(p*20.+haze*3.+.06*t),3.));
   core+=ink*(glow(y+.42*x,180.)*.65+glow(x-.42*y,250.)*.45)*glow(r,33.);
  #elif TRACK==6
   core=vec3(.75,.82,.92)*(.34+.45*cloud+.24*haze)*smoothstep(-.125,.065,-x-y*.38+.03*haze);
   core+=a*glow(r-hole,170.)*.3;
  #else
   core+=mix(b,a,haze)*(.24+.85*glow(r-hole*.67-.021*sin(3.*an+t),63.)+.29*glow(r-hole*.4-.009*cos(2.*an-t),94.));
   core*=.38+.93*g;
  #endif
  col=core;
 }
 col+=mix(edge,ink,.51)*band(r-hole,.00066)*1.08;
 float freq=abs(fract(theta*156.+.5)-.5);
 float outer=hole+.012;
 float level=.0028+pow(sat(meter),1.85)*.055;
 float bars=(1.-smoothstep(.20,.35,freq))*smoothstep(outer,outer+.0008,r)*(1.-smoothstep(outer+level,outer+level+.0007,r));
 col+=mix(edge,vec3(1.),.39)*bars*(.66+.34*power);
 col+=edge*(.31*band(r-.202,.00028)+.13*band(r-.207,.00032))*(.38+.6*step(.13,pulse(theta*3.+.028*t,1.)));
 float orbitDot=length(p-.202*vec2(cos(t*.206),sin(t*.206)));
 col+=ink*(.99*band(orbitDot,.0026)+.62*glow(orbitDot,160.));
 float fade=smoothstep(.431,.63,v.y);
 col=mix(col,sky*.48+mix(a,b,uv.x)*.023,fade*.935);
 col+=mix(a,b,uv.x)*.06*glow(uv.y-.98,6.)*(.42+.72*cloud);
 col*=1.-.34*pow(abs(2.*uv.x-1.),3.);
 col*=1.-.44*(1.-smoothstep(.02,.18,v.y))*smoothstep(.15,.69,abs(x));
 frag=vec4(col,1.);
}";
    }
 }
}
