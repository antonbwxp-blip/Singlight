using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using P=System.IntPtr;

// Streaming overlap-add for the 6144-point UVR-MDX-NET Inst HQ 3 model.
// This worker has an independent process lifetime, including its ONNX session.
class Separate {
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern P LoadLibraryW(string name);
 [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)] static extern P GetProcAddress(P lib,string name);
 delegate P GetBase();
 delegate P GetApi(int ver);
 delegate P ErrorText(P status);
 delegate P EnvironmentFn(int level,string tag,out P env);
 delegate P OptionsFn(out P options);
 delegate P SetFn(P options,int n);
 delegate P SessionFn(P env,[MarshalAs(UnmanagedType.LPWStr)]string path,P options,out P session);
 delegate P MemoryFn(int type,int memtype,out P info);
 delegate P TensorFn(P info,P data,P length,long[] shape,P rank,int type,out P tensor);
 delegate P RunFn(P session,P options,ref P inputName,ref P input,P inputCount,ref P outputName,P outputCount,ref P output);
 static P api,session,inp,outp,nam1,nam2;
 static RunFn run;
 static T Fn<T>(int index) where T:class {return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(api,index*P.Size),typeof(T));}
 static void Check(P st){if(st!=P.Zero)throw new Exception(Marshal.PtrToStringAnsi(Fn<ErrorText>(2)(st)));}
 const int N=6144,M=2048,H=1024,T=256,B=N/2,L=H*(T-1),S=H*200,R=L-S;
 static float[] X=new float[4*B*T], Y=new float[4*B*T], A=new float[4*B*T];
 static float[] c=new float[N],s=new float[N],w=new float[N],norm=new float[L+N];
 static int[] rev=new int[M];
 static void Setup(string path,int threads){
  P lib=LoadLibraryW(Path.Combine(Environment.SystemDirectory,"onnxruntime.dll"));
  if(lib==P.Zero)throw new Exception("Windows ONNX Runtime is missing. Update Windows 11 to use vocal removal.");
  P func=GetProcAddress(lib,"OrtGetApiBase");
  if(func==P.Zero)throw new Exception("This Windows ONNX Runtime is unsupported.");
  P table=((GetBase)Marshal.GetDelegateForFunctionPointer(func,typeof(GetBase)))();
  api=((GetApi)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table),typeof(GetApi)))(14);
  if(api==P.Zero)throw new Exception("ONNX Runtime 1.14 or later is required. Update Windows 11.");
  P env,opt,mem;
  Check(Fn<EnvironmentFn>(3)(3,"Singlight",out env));
  Check(Fn<OptionsFn>(10)(out opt));
  Check(Fn<SetFn>(24)(opt,threads));
  Check(Fn<SetFn>(23)(opt,99));
  Check(Fn<SessionFn>(7)(env,path,opt,out session));Check(Fn<MemoryFn>(69)(1,0,out mem));
  long[] shape={1,4,B,T};
  Check(Fn<TensorFn>(49)(mem,GCHandle.Alloc(X,GCHandleType.Pinned).AddrOfPinnedObject(),(P)(X.Length*4),shape,(P)4,1,out inp));
  Check(Fn<TensorFn>(49)(mem,GCHandle.Alloc(Y,GCHandleType.Pinned).AddrOfPinnedObject(),(P)(Y.Length*4),shape,(P)4,1,out outp));
  nam1=Marshal.StringToHGlobalAnsi("input");nam2=Marshal.StringToHGlobalAnsi("output");run=Fn<RunFn>(9);
  for(int i=0;i<N;i++){c[i]=(float)Math.Cos(2*Math.PI*i/N);s[i]=-(float)Math.Sin(2*Math.PI*i/N);w[i]=(1-c[i])/2;}
  for(int i=0;i<M;i++)rev[i]=(rev[i>>1]>>1)|((i&1)<<10);
  for(int j=0;j<T;j++)for(int k=0;k<N;k++)norm[j*H+k]+=w[k]*w[k];
 }
 // FFT of three interleaved subsequences, followed by a radix-3 butterfly.
 static void FFT(float[] re,float[] im,float[] u,float[] v){
  for(int t=0;t<3;t++){
   int a=t*M;
   for(int i=0;i<M;i++){int j=rev[i]*3+t;u[a+i]=re[j];v[a+i]=im[j];}
   for(int h=1;h<M;h*=2){
    int d=N/(2*h);
    for(int j=a;j<a+M;j+=h*2)for(int i=j,k=0;i<j+h;i++,k+=d){
     int p=i+h;float x=u[p]*c[k]-v[p]*s[k],y=v[p]*c[k]+u[p]*s[k];
     u[p]=u[i]-x;v[p]=v[i]-y;u[i]+=x;v[i]+=y;
    }
   }
  }
  for(int i=0;i<N;i++){
   int j=i%M,k=(2*i)%N;float a=u[j+M],b=v[j+M],d=u[j+2*M],e=v[j+2*M];
   re[i]=u[j]+a*c[i]-b*s[i]+d*c[k]-e*s[k];im[i]=v[j]+b*c[i]+a*s[i]+e*c[k]+d*s[k];
  }
 }
 static void Transform(float[] src,float[] dst,int channel,bool inv){
  var re=new float[N];var im=new float[N];var u=new float[N];var v=new float[N];
  for(int j=0;j<T;j++){
   int off=2*channel*B*T+j,h=j*H;
   if(!inv){
    for(int i=0;i<N;i++){re[i]=src[2*(h+i)+channel]*w[i];im[i]=0;}
    FFT(re,im,u,v);
    for(int i=3,k=off+3*T;i<B;i++,k+=T){X[k]=re[i];X[k+B*T]=im[i];}
   } else {
    for(int i=0,k=off;i<B;i++,k+=T){re[i]=A[k];im[i]=-A[k+B*T];if(i!=0){re[N-i]=re[i];im[N-i]=-im[i];}}
    re[B]=im[B]=im[0]=0;FFT(re,im,u,v);
    for(int i=0;i<N;i++)dst[2*(h+i)+channel]+=re[i]*w[i]/N;
   }
  }
 }
 static short Sample(float x){return (short)Math.Max(-32766,Math.Min(32766,Math.Round(x*29800)));}
 static void Process(string dir,bool hq,int threads){
  Setup(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"instrumental.onnx"),threads);
  using(var file=File.OpenRead(Path.Combine(dir,"mix.pcm")))
  using(var inst=new BinaryWriter(File.Create(Path.Combine(dir,"back.pcm"))))
  using(var vox=new BinaryWriter(File.Create(Path.Combine(dir,"voice.pcm")))){
   long len=file.Length/4;if(len<44100)throw new Exception("The audio is too short.");
   var src=new float[(L+N)*2];var dest=new float[src.Length];var tail=new float[2*R];var buf=new short[src.Length];var bytes=new byte[buf.Length*2];
   for(long pos=-R;pos<len;pos+=S){
    Array.Clear(src,0,src.Length);Array.Clear(dest,0,dest.Length);
    long begin=pos-B;file.Position=Math.Max(0,begin)*4;int pad=(int)Math.Max(0,-begin);
    int read=file.Read(bytes,0,bytes.Length-pad*4);Buffer.BlockCopy(bytes,0,buf,0,read);
    for(int i=0;i<read/2;i++)src[2*pad+i]=buf[i]/32768f;
    Parallel.For(0,2,ch=>Transform(src,dest,ch,false));
    Check(run(session,P.Zero,ref nam1,ref inp,(P)1,ref nam2,(P)1,ref outp));
    Buffer.BlockCopy(Y,0,A,0,Y.Length*4);
    if(hq){
     for(int i=0;i<X.Length;i++)X[i]=-X[i];
     Check(run(session,P.Zero,ref nam1,ref inp,(P)1,ref nam2,(P)1,ref outp));
     for(int i=0;i<X.Length;i++)A[i]=(A[i]-Y[i])*.5f;
    }
    Parallel.For(0,2,ch=>Transform(src,dest,ch,true));
    for(int j=0;j<L && pos+j<len;j++){
     if(pos+j<0)continue;
     float alpha=j<R?(float)(.5-.5*Math.Cos(Math.PI*j/(R-1))):1;
     for(int ch=0;ch<2;ch++){
      int k=(B+j)*2+ch;float val=dest[k]*1.035f/norm[B+j];
      if(j>=S){tail[(j-S)*2+ch]=val;continue;}
      if(j<R)val=alpha*val+(1-alpha)*tail[j*2+ch];
      inst.Write(Sample(val));vox.Write(Sample(src[k]-val));
     }
    }
    Console.WriteLine(Math.Min(100,100*(pos+S)/len));
   }
  }
 }
 public static int Main(string[] args){
  try{
   int threads=Math.Min(6,Math.Max(1,Environment.ProcessorCount-2)),wanted;
   if(args.Length>2&&int.TryParse(args[2],out wanted)&&wanted>0)threads=Math.Min(threads,wanted);
   Process(args[0],args.Length>1 && args[1]=="hq",threads);return 0;
  }
  catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
 }
}
