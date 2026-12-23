using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Singlight {
 internal sealed class VideoPalette {
  internal readonly string Name;
  internal readonly Color Canvas,Accent,Glow,Light,Dim,Wave,PartB,Both;
  internal readonly bool Classic,Paper;
  static Color Parse(string hex){return ColorTranslator.FromHtml("#"+hex);}
  internal VideoPalette(string name,string tones,bool classic=false,bool paper=false){
   Name=name;Classic=classic;Paper=paper;
   var c=tones.Split(' ').Select(Parse).ToArray();
   Canvas=c[0];Accent=c[1];Glow=c[2];Light=c[3];Dim=c[4];Wave=c[5];PartB=c[6];Both=c[7];
  }
  internal Color Voice(int singer){return Classic?Video.Part(singer):singer==2?PartB:singer==3?Both:Accent;}
 }
 public static class Video {
  // Preserve the original backgrounds and duet colors in existing projects.
  internal static readonly VideoPalette[] Palettes={
   new VideoPalette("Aurora",   "0A0D18 64F3D0 9164FC F8FAFF A6B1C8 444F65 FF96CB FFD271",true),
   new VideoPalette("Amber",    "0A0D18 FFC364 9164FC F8FAFF A6B1C8 444F65 FF96CB FFD271",true),
   new VideoPalette("Orchid",   "0A0D18 F59EF2 9164FC F8FAFF A6B1C8 444F65 FF96CB FFD271",true),
   new VideoPalette("Coast",    "061731 6CCBFF 10DCC6 F4FBFF B1D2ED 3D647C FFB1B3 FFE587"),
   new VideoPalette("Sunset",   "240E22 FFAD66 FA386F FFF7F0 D9B8C2 81445E FF98CF 8EF6D9"),
   new VideoPalette("Sakura",   "251126 FF99BB B38CFB FFF8FA E2C1D6 794864 B0E5FF FFE599"),
   new VideoPalette("Juniper",  "071F1D BAEE72 08C9AF F8FFF0 B3D2C2 43695A FFAC95 82EBFF"),
   new VideoPalette("Electric", "100B38 FFE43F 884CFF F8F5FF C5B9ED 51428A 7EF7FF FF86D4"),
   new VideoPalette("Porcelain","FFF6E8 007B71 FFA284 201C34 565064 C6AFA3 AB2451 4941B5",false,true),
   new VideoPalette("Bloom",    "FFF1F6 B3175A FF897B 36132A 704052 D0A5B7 244C97 00604F",false,true),
   new VideoPalette("Seafoam",  "E8FFF0 006F5C 64DDE5 102937 305964 86BBAA A72155 473CA4",false,true),
   new VideoPalette("Wisteria", "F5EEFF 6630AE FB92CC 261B37 544064 B6A3CF 006C69 AC2D1D",false,true),
   new VideoPalette("Sorbet",   "FFF6D6 B13C09 FFB339 391B1C 704433 D1AA7A 00665E 6732A3",false,true),
   new VideoPalette("Glacier",  "EFF8FF 095CB6 78E1ED 0B2039 395571 89ABC6 9B2052 00634D",false,true)
  };
  internal static VideoPalette Palette(string name){return Palettes.FirstOrDefault(x=>x.Name==name)??Palettes[0];}
  public static Color Part(int singer){
   return singer==2?Color.FromArgb(255,150,203):singer==3?Color.FromArgb(255,210,113):Color.FromArgb(100,243,208);
  }
  public static Color Accent(string theme){return Palette(theme).Accent;}
  static Color Shade(Color a,double amount){return Color.FromArgb((int)(a.R*amount),(int)(a.G*amount),(int)(a.B*amount));}
  // Bake the blurred light fields once, before drawing the cover and type.
  // Keep fractional colour through compositing. A fixed dither breaks up
  // quantisation contours without adding frame-to-frame flicker.
  struct Bloom {
   double cx,cy,ix,iy;
   public Color Tint;
   public Bloom(double x,double y,double w,double h,Color tint){
    cx=x+w*.5;cy=y+h*.5;ix=2/w;iy=2/h;Tint=tint;
   }
   public double Weight(double x,double y){
    double u=(x-cx)*ix,v=(y-cy)*iy,r=u*u+v*v;
    if(r>=1)return 0;
    double edge=1-r;
    return edge*edge/(1+1.18*r);
   }
  }
  static byte Channel(double v){return (byte)Math.Max(0,Math.Min(255,(int)(v+.5)));}
  static void PaintLights(Bitmap image,Color accent,bool moving,VideoPalette palette=null){
   var blooms=moving?new[]{new Bloom(0,0,1460,1300,Color.FromArgb(80,accent))}:new[]{
    new Bloom(-520,-660,2280,1310,palette.Classic?Shade(accent,.29):Color.FromArgb(54,accent)),
    new Bloom(630,-730,1830,1490,palette.Classic?Color.FromArgb(63,48,108):Color.FromArgb(82,palette.Glow)),
    new Bloom(220,750,1520,660,palette.Classic?Color.FromArgb(22,27,51):Color.FromArgb(30,palette.Glow)),
    new Bloom(-940,295,1640,1280,Color.FromArgb(94,accent)),
    new Bloom(1210,245,1590,1130,palette.Classic?Color.FromArgb(119,127,90,234):Color.FromArgb(119,palette.Glow)),
    new Bloom(510,-163,900,900,Color.FromArgb(108,accent)),
    new Bloom(680,7,560,560,Color.FromArgb(195,accent))};
   int width=image.Width,height=image.Height;
   double sx=1920.0/width,sy=1080.0/height;
   var data=image.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,image.PixelFormat);
   try{
    int stride=data.Stride;
    var pixels=new byte[stride*height];
    System.Threading.Tasks.Parallel.For(0,height,y=>{
     var rng=new Random(731+y*7919);
     int pos=stride*y;
     for(int x=0;x<width;x++){
      double grain=rng.NextDouble()-rng.NextDouble();
      if(moving){
       double a=80*blooms[0].Weight(x+.5,y+.5);
       pixels[pos++]=accent.B;pixels[pos++]=accent.G;pixels[pos++]=accent.R;
       pixels[pos++]=Channel(a+grain*Math.Min(1.0,a));
      }else{
       double r=palette.Canvas.R,g=palette.Canvas.G,b=palette.Canvas.B;
       for(int i=0;i<blooms.Length;i++){
        var c=blooms[i].Tint;
        double a=blooms[i].Weight((x+.5)*sx,(y+.5)*sy)*c.A/255;
        r+=(c.R-r)*a;g+=(c.G-g)*a;b+=(c.B-b)*a;
       }
       double d=grain*2.4;
       pixels[pos++]=Channel(b+d);pixels[pos++]=Channel(g+d);pixels[pos++]=Channel(r+d);
      }
     }
    });
    System.Runtime.InteropServices.Marshal.Copy(pixels,0,data.Scan0,pixels.Length);
   }finally{image.UnlockBits(data);}
  }
  public static void Label(Graphics g,string text,int x,int y,int max,int size,Color color,bool right){
   using(var f0=new Font("Segoe UI",size,FontStyle.Bold,GraphicsUnit.Pixel)){
    float width=g.MeasureString(text,f0).Width;
    using(var f=new Font("Segoe UI",Math.Max(12,size*Math.Min(1,max/Math.Max(1,width))),FontStyle.Bold,GraphicsUnit.Pixel))
    using(var brush=new SolidBrush(color))using(var fmt=new StringFormat{Alignment=right?StringAlignment.Far:StringAlignment.Near,LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap}){
     g.DrawString(text,f,brush,new RectangleF(right?x-max:x,y-size,max,2*size),fmt);
    }
   }
  }
  static string Escape(string t){return t.Replace('\\','／').Replace('{','(').Replace('}',')').Replace('\n',' ').Replace('\r',' ').Trim();}
  static string Stamp(double a){int v=(int)Math.Round(a*100);return (v/360000)+":"+((v/6000)%60).ToString("00")+":"+((v/100)%60).ToString("00")+"."+(v%100).ToString("00");}
  static string Hex(Color c){return "&H"+c.B.ToString("X2")+c.G.ToString("X2")+c.R.ToString("X2")+"&";}
  static void Show(StringBuilder b,int layer,double a,double end,string cmd,string text){
   if(end-a<.01)return;
   b.AppendLine("Dialogue: "+layer+","+Stamp(a)+","+Stamp(end)+",Lyric,,0,0,0,,{"+cmd+"}"+text);
  }
  static int Fit(Graphics g,string s,int max){
   using(var f=new Font("Segoe UI",100,FontStyle.Bold,GraphicsUnit.Pixel)){
    float w=g.MeasureString(s,f,10000,StringFormat.GenericTypographic).Width;
    return (int)Math.Min(max,Math.Max(11,100*2000/Math.Max(1,w)));
   }
  }
  static string Format(int y,int size,Color c){return @"\an5\pos(960,"+y+@")\fs"+size+@"\1c"+Hex(c);}
  static string Clip(int x,int y,int r,int bottom){return @"\clip("+x+","+y+","+r+","+bottom+")";}
  static string TimeTag(double t){int v=(int)t;return v/60+":"+(v%60).ToString("00");}
  static void LightLayer(string work,string name,Color color){
   using(var layer=new Bitmap(1460,1300,PixelFormat.Format32bppArgb))
   {
    PaintLights(layer,color,true);
    layer.Save(Path.Combine(work,name+".png"),ImageFormat.Png);
   }
  }
  static void Rim(string work,Color color){
   using(var layer=new Bitmap(520,520,PixelFormat.Format32bppArgb))
   using(var g=Graphics.FromImage(layer)){
    g.Clear(Color.Transparent);g.SmoothingMode=SmoothingMode.AntiAlias;
    for(int i=0;i<2;i++){
     float start=-72+i*180;
     for(int n=42;n>=1;n--)using(var pen=new Pen(Color.FromArgb((int)Math.Round(7*Math.Exp(-n*n/480.0)),color),n*2)){
      pen.StartCap=pen.EndCap=LineCap.Round;g.DrawArc(pen,48,48,424,424,start,96);
     }
     using(var pen=new Pen(color,4)){
      pen.StartCap=pen.EndCap=LineCap.Round;g.DrawArc(pen,48,48,424,424,start,96);
      g.DrawArc(pen,48,48,424,424,start+102,5);
     }
    }
    layer.Save(Path.Combine(work,"rim.png"),ImageFormat.Png);
   }
  }
  internal static void Sample(Bitmap image,VideoPalette palette){
   PaintLights(image,palette.Accent,false,palette);
   using(var g=Graphics.FromImage(image)){
    g.ScaleTransform(image.Width/1920f,image.Height/1080f);
    DrawStage(g,new Project{Title="Afterglow",Artist="Singlight Studio",Duration=198},palette,false,true);
    Label(g,"1:21",92,963,95,29,palette.Dim,false);
   }
  }
  static StringBuilder DrawStage(Graphics g,Project p,VideoPalette palette,bool duet,bool preview){
    const int w=1920;
    var color=palette.Accent;var dim=palette.Dim;var light=palette.Light;
    g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
    var random=new Random(12);
    using(var pen=new Pen(Color.FromArgb(29,color),1.5f)){
     for(int i=0;i<15;i++){
      float k=i*7;g.DrawBeziers(pen,new PointF[]{new PointF(-50,260+k),new PointF(430,430+k*1.55f),new PointF(550,75+k*.72f),new PointF(950,274+k),new PointF(1240,440+k*1.25f),new PointF(1530,98+k*.55f),new PointF(2010,266+k)});
     }
    }
    for(int i=0;i<240;i++){int x=random.Next(w),y=random.Next(515);using(var brush=new SolidBrush(Color.FromArgb(random.Next(28,106),light)))g.FillEllipse(brush,x,y,2,2);}
    Label(g,p.Title,92,78,645,40,light,false);Label(g,p.Artist,93,130,636,28,dim,false);
    Label(g,"K A R A O K E",1827,82,370,27,color,true);

    if(duet){
     Label(g,"VOICE A",1510,144,160,27,palette.Voice(1),true);
     Label(g,"VOICE B",1670,144,160,27,palette.Voice(2),true);
     Label(g,"BOTH",1827,144,135,27,palette.Voice(3),true);
    }
    using(var b=new SolidBrush(color)){int[] levels={10,22,32,17,25,12};for(int j=0;j<levels.Length;j++)g.FillRectangle(b,1590+j*7,83-levels[j]/2,4,levels[j]);}
    g.FillEllipse(Brushes.Black,748,75,424,424);
    for(int i=0;i<19;i++){int d=418-i*5;using(var pen=new Pen(Color.FromArgb(i%2==0?46:26,Color.FromArgb(248,250,255)),1.6f))g.DrawEllipse(pen,960-d/2,287-d/2,d,d);}
    using(var path=new GraphicsPath()){
     path.AddEllipse(798,125,324,324);g.SetClip(path);
     using(var b=new SolidBrush(palette.Paper?palette.Canvas:Shade(color,.33)))g.FillPath(b,path);
     string coverPath=preview?null:YouTube.ProjectCover(p);
     if(File.Exists(coverPath)){using(var art=Image.FromFile(coverPath))g.DrawImage(art,798,125,324,324);}
     else{using(var b=new SolidBrush(color))for(int i=0;i<15;i++){int hh=30+random.Next(160);g.FillRectangle(b,843+i*16,287-hh/2,9,hh);}}
     g.ResetClip();
    }
    string wave=preview?null:p.ForListening("Wave.dat");byte[] peaks=File.Exists(wave)?File.ReadAllBytes(wave):new byte[0];
    var bars=new StringBuilder();
    for(int i=0;i<220;i++){
     int x=190+i*7,n=peaks.Length==220?2+(int)(peaks[i]*.13):random.Next(4,25);
     using(var b=new SolidBrush(preview&&i<90?color:palette.Wave))g.FillRectangle(b,x,963-n,4,2*n);
     bars.AppendFormat("m {0} {1} l {2} {1} {2} {3} {0} {3} ",x,963-n,x+4,963+n);
    }
    Label(g,TimeTag(Math.Round(p.Duration)),1829,963,95,29,dim,true);
    return bars;
  }
  public static void Design(Project p,string work){
   const int w=1920,h=1080;double total=p.Duration+3;
   var palette=Palette(p.Theme);var color=palette.Accent;var dim=palette.Dim;var light=palette.Light;
   var ass=new StringBuilder(@"[Script Info]
ScriptType: v4.00+
PlayResX: 1920
PlayResY: 1080
WrapStyle: 2
ScaledBorderAndShadow: yes
YCbCr Matrix: TV.709

[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: Lyric,Segoe UI,100,&H00FFFFFF,&H00FFFFFF,&H00070A13,&H00000000,-1,0,0,0,100,100,0,0,1,0,0,5,0,0,0,1

[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
");
   using(var bg=new Bitmap(w,h,PixelFormat.Format24bppRgb)){
    PaintLights(bg,color,false,palette);
    using(var g=Graphics.FromImage(bg)){
    LightLayer(work,"aura",color);LightLayer(work,"violet",palette.Glow);Rim(work,color);
    bool duet=p.Lines.Any(x=>x.Singer>1);
    var bars=DrawStage(g,p,palette,duet,false);
    Show(ass,0,3,total,@"\an7\pos(0,0)\p1\1c"+Hex(color)+Clip(0,910,190,1010)+@"\t(0,"+(int)(1000*p.Duration)+","+Clip(0,910,1730,1010)+")",bars.ToString());
    for(int n=0;n<p.Duration;n++)Show(ass,1,3+n,Math.Min(total,4+n),@"\an4\pos(92,963)\fs37\1c"+Hex(dim),TimeTag(n));
    double firstStart=p.Lines.Count==0?p.Duration+6:3+p.Lines[0].A;
    double intro=Math.Min(firstStart-1.6,Math.Max(1.4,firstStart-3));
    Show(ass,1,0,intro,Format(631,Fit(g,p.Title,145),light)+@"\fad(180,200)",Escape(p.Title));
    Show(ass,1,0,intro,Format(774,Fit(g,p.Artist,66),color)+@"\fad(180,200)",Escape(p.Artist));
    for(int i=0;i<p.Lines.Count;i++){
     var l=p.Lines[i];var next=i+1<p.Lines.Count?p.Lines[i+1]:null;
     if(duet)color=palette.Voice(l.Singer);
     double a=3+l.A,b=3+l.B,prev=i==0?intro:3+p.Lines[i-1].B,gap=a-prev;
     double count=i==0?intro:(gap<1.3?a:Math.Max(prev,a-3));
     bool rest=(i==0?l.A:l.A-p.Lines[i-1].B)>=Timing.InstrumentalGap;
     double show=rest?Math.Max(count,a-Timing.LyricLead):count;
     if(rest&&i>0)
      Show(ass,0,prev,show,Format(630,67,dim)+@"\fad(240,240)\fsp5","INSTRUMENTAL");
     if(gap>=1.3)for(int k=3;k>=1;k--)Show(ass,2,Math.Max(count,a-k),a-k+1,Format(537,49,color),k.ToString());
     string line=Escape(l.Text);int size=Fit(g,line,124);
     string cmd=Format(633,size,light);
     if(show<a)Show(ass,1,show,a,Format(633,size,dim),line);
     int ms=(int)Math.Round(1000*(b-a));
     if(Regex.IsMatch(line,@"[\u0590-\u08ff]")){
      Show(ass,1,a,b,cmd,line);
      int half;
      using(var f=new Font("Segoe UI",size*.76f,FontStyle.Bold,GraphicsUnit.Pixel))half=(int)Math.Ceiling(g.MeasureString(line,f).Width*.5);
      Show(ass,2,a,b,Format(633,size,color)+Clip(960+half,520,1920,730)+@"\t(0,"+ms+","+Clip(960-half,520,1920,730)+")",line);
     }else{
      var sweep=new StringBuilder();int wordIndex=0;
      int[] ticks=Timing.Centiseconds(l,line);
      foreach(Match word in Regex.Matches(line,@"\S+\s*")){
       sweep.Append(@"{\kf"+ticks[wordIndex++]+"}"+word.Value);
      }
      Show(ass,1,a,b,Format(633,size,color)+@"\2c"+Hex(light),sweep.ToString());
     }
     double stop=next==null?Math.Min(total,b+.35):(next.A-l.B<1.3?3+next.A:b);
     if(stop>b)Show(ass,1,b,stop,Format(633,size,color),line);
     if(duet)Show(ass,1,show,stop,Format(865,35,color)+@"\fsp4",l.Singer==2?"VOICE B":l.Singer==3?"BOTH":"VOICE A");
     if(next!=null && next.A-l.B<Timing.InstrumentalGap)Show(ass,1,show,stop,Format(770,Fit(g,next.Text,80),duet?Shade(palette.Voice(next.Singer),.77):dim),Escape(next.Text));
     if(next==null && stop<total){
      Show(ass,1,stop,total,Format(630,Fit(g,p.Title,123),light)+@"\fad(300,420)",Escape(p.Title));
      Show(ass,1,stop,total,Format(765,Fit(g,p.Artist,65),color)+@"\fad(300,420)",Escape(p.Artist));
     }
    }
    bg.Save(Path.Combine(work,"background.png"),ImageFormat.Png);
   }
   }
   File.WriteAllText(Path.Combine(work,"words.ass"),ass.ToString(),new UTF8Encoding(false));
  }
 }
}
