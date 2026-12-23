using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using P=System.IntPtr;

// Streaming overlap-add for the 6144-point UVR-MDX-NET Inst HQ 3 model.
// This worker has an independent process lifetime, including its ONNX session.
class Separate {
 [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)] static extern P GetProcAddress(P lib,string name);
 delegate P GetBase();
 delegate P GetApi(int ver);
 delegate P ErrorText(P status);
 delegate P EnvironmentFn(int level,string tag,out P env);
 delegate P DisableFn(P options);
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
 // Ask for the API used by the actual separator. Windows file versions
 // can include OS build suffixes, so don't parse the file name or version.
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
 static extern P LoadLibraryExW(string file,P reserved,uint flags);
 static bool Supports(int level){
  P func=GetProcAddress(module,"OrtGetApiBase");
  if(func==P.Zero)return false;
  P table=((GetBase)Marshal.GetDelegateForFunctionPointer(func,typeof(GetBase)))();
  if(table==P.Zero||Marshal.ReadIntPtr(table)==P.Zero)return false;
  api=((GetApi)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table),typeof(GetApi)))(level);
  return api!=P.Zero;
 }
 static P module;
 static int Runtime(){
  string system=Path.Combine(Environment.SystemDirectory,"onnxruntime.dll");
#if TEST_MISSING_RUNTIME
  system=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"missing-for-test.dll");
#endif
  module=LoadLibraryExW(system,P.Zero,0x800); // system dependencies only
  if(module!=P.Zero&&Supports(14))return 0;
  int reason=module!=P.Zero?15:File.Exists(system)?16:14;
  string local=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"onnxruntime.dll");
  if(!File.Exists(local))return reason;
  using(var stream=File.Open(local,FileMode.Open,FileAccess.Read,FileShare.Read))
  using(var hash=System.Security.Cryptography.SHA256.Create()){
   if(stream.Length!=20602168||BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","")!="348C3D29D6995EEE37E3451825EADDB7EA7400BE3AFDA6CA2286B12BC775F042")return 17;
   module=LoadLibraryExW(local,P.Zero,0x800);
   return module!=P.Zero&&Supports(14)?0:16;
  }
 }
 static P OpenModel(string path,int threads,bool gpu){
  if(Runtime()!=0)throw new Exception("Vocal separation needs ONNX Runtime 1.14 or newer. Restart Singlight for setup help.");
  P env,opt,mem;
  Check(Fn<EnvironmentFn>(3)(3,"Singlight",out env));
  Check(Fn<OptionsFn>(10)(out opt));
  Check(Fn<SetFn>(24)(opt,threads));
  Check(Fn<SetFn>(23)(opt,99));
  if(gpu){
   P add=GetProcAddress(module,"OrtSessionOptionsAppendExecutionProvider_DML");
   if(add==P.Zero)throw new Exception("No DirectML provider.");
   Check(Fn<SetFn>(13)(opt,0));Check(Fn<DisableFn>(17)(opt));
   Check(((SetFn)Marshal.GetDelegateForFunctionPointer(add,typeof(SetFn)))(opt,0));
  }
  Check(Fn<SessionFn>(7)(env,path,opt,out session));Check(Fn<MemoryFn>(69)(1,0,out mem));
  run=Fn<RunFn>(9);
  return mem;
 }
 // Read mono PCM in 10 s blocks. Context on both sides prevents clipped
 // consonants at the seam. Each output frame covers a 320 sample stride.
 static void WordScores(int threads,bool hebrew,string verifiedPath=null){
  int labels=hebrew?31:32;
  const int stride=320,frames=500,pad=50,n=(frames+2*pad)*stride+80;
  var model=verifiedPath??Path.Combine(AppDomain.CurrentDomain.BaseDirectory,hebrew?"words-he.onnx":"words.onnx");
  P mem=OpenModel(model,threads,false);
  float[] pcm=new float[n],scores=new float[(frames+2*pad)*labels];
  Check(Fn<TensorFn>(49)(mem,GCHandle.Alloc(pcm,GCHandleType.Pinned).AddrOfPinnedObject(),(P)(pcm.Length*4),new long[]{1,n},(P)2,1,out inp));
  Check(Fn<TensorFn>(49)(mem,GCHandle.Alloc(scores,GCHandleType.Pinned).AddrOfPinnedObject(),(P)(scores.Length*4),new long[]{1,frames+2*pad,labels},(P)3,1,out outp));
  nam1=Marshal.StringToHGlobalAnsi("input_values");nam2=Marshal.StringToHGlobalAnsi("logits");
  using(var file=File.OpenRead("speech.raw"))
  using(var output=new BinaryWriter(File.Create("words.f32"))){
   if(file.Length>16000L*2*3600||file.Length%2!=0)throw new InvalidDataException();
   int length=(int)(file.Length/2);
   var bytes=new byte[n*2];
   for(int start=0;start<length;start+=frames*stride){
    int at=start-pad*stride,first=Math.Max(0,-at),last=Math.Min(n,length-at);
    file.Position=(at+first)*2L;
    int p=first*2;
    while(p<last*2){int read=file.Read(bytes,p,last*2-p);if(read==0)throw new EndOfStreamException();p+=read;}
    double sum=0,power=0;
    for(int i=first;i<last;i++){
     double a=BitConverter.ToInt16(bytes,2*i)/32768.0;sum+=a;power+=a*a;
    }
    double mean=sum/(last-first),scale=1/Math.Sqrt(Math.Max(0,power/(last-first)-mean*mean)+1e-7);
    for(int i=0;i<n;i++)pcm[i]=i<first||i>=last?0:(float)((BitConverter.ToInt16(bytes,2*i)/32768.0-mean)*scale);
    Check(run(session,P.Zero,ref nam1,ref inp,(P)1,ref nam2,(P)1,ref outp));
    int take=Math.Min(frames,(length-start+stride-1)/stride);
    for(int i=0;i<take*labels;i++)output.Write(scores[pad*labels+i]);
    Console.WriteLine(start/stride+take);
   }
  }
 }
 static void Setup(string path,int threads,bool gpu){
  P mem=OpenModel(path,threads,gpu);
  long[] shape={1,4,B,T};
  Check(Fn<TensorFn>(49)(mem,GCHandle.Alloc(X,GCHandleType.Pinned).AddrOfPinnedObject(),(P)(X.Length*4),shape,(P)4,1,out inp));
  Check(Fn<TensorFn>(49)(mem,GCHandle.Alloc(Y,GCHandleType.Pinned).AddrOfPinnedObject(),(P)(Y.Length*4),shape,(P)4,1,out outp));
  nam1=Marshal.StringToHGlobalAnsi("input");nam2=Marshal.StringToHGlobalAnsi("output");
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
 // Average opposite polarities before any mask decisions. In Ultra, run
 // another pair half a hop later with the stereo channels interchanged.
 static void Infer(bool pair){
  Check(run(session,P.Zero,ref nam1,ref inp,(P)1,ref nam2,(P)1,ref outp));
  Buffer.BlockCopy(Y,0,A,0,Y.Length*4);
  if(!pair)return;
  for(int i=0;i<X.Length;i++)X[i]=-X[i];
  Check(run(session,P.Zero,ref nam1,ref inp,(P)1,ref nam2,(P)1,ref outp));
  for(int i=0;i<X.Length;i++){A[i]=(A[i]-Y[i])*.5f;X[i]=-X[i];}
 }
 // Compare each stereo time/frequency cell with the original. Keep the
 // model's phase. No original samples are pasted into vocal-shaped holes.
 static double Clip01(double x){return Math.Max(0,Math.Min(1,x));}
 static void Restore(bool ultra){
  const int D=B*T;
  Parallel.For(3,B,b=>{
   double last=0,gain=1;
   for(int t=0;t<T;t++){
    int k=b*T+t;
    double left=A[k],li=A[k+D],right=A[k+2*D],ri=A[k+3*D];
    double ml=X[k],mi=X[k+D],mr=X[k+2*D],mj=X[k+3*D];
    double mid=(left+right)*(left+right)+(li+ri)*(li+ri);
    double side=(left-right)*(left-right)+(li-ri)*(li-ri);
    double power=(mid+side)*.5,full=ml*ml+mi*mi+mr*mr+mj*mj;
    double common=left*ml+right*mr+li*mi+ri*mj;
    double retained=Math.Sqrt(power/(full+1e-8));
    double similarity=common/Math.Sqrt(power*full+1e-16);
    double attack=Math.Max(0,(power-2*last)/(power+2*last+1e-6));
    last+=.42*(power-last);
    double stable=Math.Max(0,Math.Min(1,(similarity-.68)*4))*Math.Min(1,retained*1.9);
    double residual=Math.Max(0,full-2*common+power);
    double rejected=(ml-left+mr-right)*(ml-left+mr-right)+(mi-li+mj-ri)*(mi-li+mj-ri);
    double center=Clip01((rejected/(residual+1e-8)-1.15)*1.65);
    double ratio=residual/(power+residual+1e-7);
    // Restore only small losses where little was rejected. Strong rejected
    // centers are probable vocals and must never receive make-up gain.
    double weight=b<14?.46:b>1500?.26:.035;
    double lift=Math.Min(.055,Math.Max(0,.96-retained)*(weight+.28*attack+.14*side/(side+mid+1e-8)))*stable
        *Clip01(1-9*ratio)*(1-.85*center);
    double target=1+lift;
    gain+=(target-gain)*(.34+.45*attack);
    double vocalBand=Clip01((b-12)/12.0)*Clip01((1710-b)/560.0);
    double focus=mid/(mid+1.55*side+1e-8);
    double suppress=ultra?.75*ratio*ratio*(.35+.65*center)*focus*vocalBand*(1-.64*attack):0;
    float g=(float)gain;
    float maskR=(float)(.5*suppress*(left+right)),maskI=(float)(.5*suppress*(li+ri));
    A[k]=g*A[k]-maskR;A[k+D]=g*A[k+D]-maskI;
    A[k+2*D]=g*A[k+2*D]-maskR;A[k+3*D]=g*A[k+3*D]-maskI;
   }
  });
 }
 static void Estimate(float[] src,float[] dest,bool hq,bool ultra){
  Array.Clear(dest,0,dest.Length);
  Parallel.For(0,2,ch=>Transform(src,dest,ch,false));
  Infer(hq);
  if(hq)Restore(ultra);
  Parallel.For(0,2,ch=>Transform(src,dest,ch,true));
 }
 static void Process(string dir,bool hq,int threads,bool ultra,bool gpu){
  Setup(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"instrumental.onnx"),threads,gpu);
  using(var file=File.OpenRead(Path.Combine(dir,"mix.pcm")))
  using(var inst=new BinaryWriter(File.Create(Path.Combine(dir,"back.pcm"))))
  using(var vox=new BinaryWriter(File.Create(Path.Combine(dir,"voice.pcm")))){
   double power=0,output=0;
   long len=file.Length/4;if(len<44100)throw new Exception("The audio is too short.");
   var src=new float[(L+N)*2];var dest=new float[src.Length];var tail=new float[2*R];var buf=new short[src.Length];var bytes=new byte[buf.Length*2];
   float[] shift=ultra?new float[src.Length]:null,alt=ultra?new float[src.Length]:null;
   for(long pos=-R;pos<len;pos+=S){
    Array.Clear(src,0,src.Length);Array.Clear(dest,0,dest.Length);
    long begin=pos-B;file.Position=Math.Max(0,begin)*4;int pad=(int)Math.Max(0,-begin);
    int read=file.Read(bytes,0,bytes.Length-pad*4);Buffer.BlockCopy(bytes,0,buf,0,read);
    for(int i=0;i<read/2;i++)src[2*pad+i]=buf[i]/32768f;
    Estimate(src,dest,hq,ultra);
    if(ultra){
     for(int i=0;i<src.Length-H;i++)shift[i]=src[(i+H)^1];
     Estimate(shift,alt,true,true);
    }
    for(int j=0;j<L && pos+j<len;j++){
     if(pos+j<0)continue;
     float alpha=j<R?(float)(.5-.5*Math.Cos(Math.PI*j/(R-1))):1;
     for(int ch=0;ch<2;ch++){
      int k=(B+j)*2+ch;float val=dest[k]*1.035f/norm[B+j];
      if(ultra){
       float second=alt[(k-H)^1]*1.035f/norm[B+j-H/2];
       val=(val+second)*.5f;
      }
      if(j>=S){tail[(j-S)*2+ch]=val;continue;}
      if(j<R)val=alpha*val+(1-alpha)*tail[j*2+ch];
      if(float.IsNaN(val)||float.IsInfinity(val))throw new InvalidDataException("The separation returned invalid audio.");
      if(gpu){power+=src[k]*src[k];output+=val*val;}
      inst.Write(Sample(val));vox.Write(Sample(src[k]-val));
     }
    }
    Console.WriteLine(Math.Min(100,100*(pos+S)/len));
   }
   if(gpu&&power>1&&output<1e-8)throw new InvalidDataException("Empty GPU result.");
  }
 }
 public static int Main(string[] args){
  try{
   if(args.Length==1&&args[0]=="--check-onnx")return Runtime();
   int threads=Math.Min(6,Math.Max(1,Environment.ProcessorCount-2)),wanted;
   if(args.Length>2&&int.TryParse(args[2],out wanted)&&wanted>0)threads=Math.Min(threads,wanted);
   if(args.Length==2&&args[0]=="--words-he"){WordScores(threads,true,args[1]);return 0;}
   if(args.Length==1&&(args[0]=="--words"||args[0]=="--words-he")){WordScores(threads,args[0]=="--words-he");return 0;}
   bool ultra=args.Length>1&&args[1]=="ultra";
   Process(args[0],ultra||args.Length>1&&args[1]=="hq",threads,ultra,args.Length>3&&args[3]=="gpu");return 0;
  }
  catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
 }
}
