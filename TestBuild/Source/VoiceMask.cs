using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;

namespace VoiceRoom {
 // Offline 36-band soft masking. See Train.py for the synthetic training set and loss.
 internal sealed class VoiceMask {
    const int N=2048,H=512,K=36;
    readonly int[] edge=new int[K+1], rev=new int[N];
    readonly double[] cos=new double[N],sin=new double[N],win=new double[N];
    float[] w1,b1,w2,b2,w3,b3;
    static float[] Read(BinaryReader r,int n){var a=new float[n];for(int i=0;i<n;i++)a[i]=r.ReadSingle();return a;}
    public VoiceMask(){
        using(var r=new BinaryReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("VoiceMask.bin"))){
            for(int i=0;i<=K;i++)edge[i]=r.ReadInt32();
            w1=Read(r,288);b1=Read(r,24);w2=Read(r,288);b2=Read(r,12);w3=Read(r,12);b3=Read(r,1);
        }
        for(int i=0;i<N;i++){
            cos[i]=Math.Cos(2*Math.PI*i/N);sin[i]=-Math.Sin(2*Math.PI*i/N);
            win[i]=(.5-.5*Math.Cos(2*Math.PI*i/N));
            rev[i]=(rev[i>>1]>>1)|((i&1)<<10);
        }
    }
    internal void Fft(double[] re,double[] im,bool inverse){
        for(int i=0;i<N;i++){
            int j=rev[i];if(j<=i)continue;
            double t=re[i];re[i]=re[j];re[j]=t;t=im[i];im[i]=im[j];im[j]=t;
        }
        for(int h=1;h<N;h*=2){
            int step=N/(h*2);
            for(int l=0;l<N;l+=h*2)for(int a=l,k=0;a<l+h;a++,k+=step){
                int b=a+h;double c=cos[k],s=inverse?-sin[k]:sin[k];
                double x=re[b]*c-im[b]*s,y=re[b]*s+im[b]*c;
                re[b]=re[a]-x;im[b]=im[a]-y;re[a]+=x;im[a]+=y;
            }
        }
    }
    internal void Analyze(float[] v,int pos,double[] re,double[] im){
        Array.Clear(im,0,N);for(int j=0;j<N;j++){int q=pos+j;re[j]=q>=0&&q<v.Length?v[q]*win[j]:0;}
        Fft(re,im,false);
    }
    static void Layer(float[] input,float[] weights,float[] bias,float[] output){
        int n=bias.Length;Array.Copy(bias,output,n);
        int k=0;for(int i=0;i<input.Length;i++){
            float z=input[i];if(z==0){k+=n;continue;}
            for(int j=0;j<n;j++)output[j]+=z*weights[k++];
        }
        for(int j=0;j<n;j++)if(output[j]<0)output[j]=0;
    }
    static float Db(double e){return (float)(10*Math.Log10(1e-12+e));}
    internal sealed class Profile {
        public float[] Low,High;
    }
    public float[] Clean(float[] v,double amount,Action<int> progress,Profile profile=null,
            LyricGate gate=null,int origin=0,double micLevel=0){
        int m=(v.Length+N/2)/H+1;
        var tails=gate==null||micLevel<.0001?null:gate.HeldTails(origin,H,m);
        var db=new float[m*K];var crest=new float[m*K];var peak=new float[m];
        int jobs=Math.Max(1,Math.Min(6,Environment.ProcessorCount-1));
        Parallel.For(0,jobs,job=>{
            var re=new double[N];var im=new double[N];
            for(int t=m*job/jobs;t<m*(job+1)/jobs;t++){
                Analyze(v,t*H-N/2,re,im);
                float high=-200;
                double air=0;
                for(int k=0;k<K;k++){
                    double sum=0,top=0;
                    for(int i=edge[k];i<edge[k+1];i++){
                        double p=re[i]*re[i]+im[i]*im[i];sum+=p;if(p>top)top=p;
                    }
                    if(tails!=null&&edge[k]*Audio.Rate>=3000*N)air+=sum;
                    int p0=t*K+k;db[p0]=Db(sum/(edge[k+1]-edge[k]));
                    crest[p0]=Db(top)-db[p0];if(db[p0]>high)high=db[p0];
                }
                peak[t]=high;
                // A held vowel can keep the mic open over a quiet rustle.
                // Protect consonants by fading out the repair between -29 and
                // -21 dB relative to voice (one-sided Hann power = 3/16).
                if(tails!=null&&tails[t]>0){
                    double dbAir=Db(air/(.1875*N*N*micLevel*micLevel));
                    tails[t]*=(float)(Math.Max(0,Math.Min(1,(-21-dbAir)/8))*Math.Min(.88,amount*3));
                }
            }
        });
        progress(28);
        float[] low=new float[K],hi=new float[K],tmp=new float[m],sn=new float[m*K],gain=new float[m*K];
        for(int k=0;k<K;k++){
            if(profile!=null&&profile.Low!=null){
                low[k]=profile.Low[k];hi[k]=profile.High[k];
            }else{
                for(int t=0;t<m;t++)tmp[t]=db[t*K+k];Array.Sort(tmp);
                hi[k]=tmp[(int)(.9*m)];low[k]=Math.Min(tmp[(int)(.12*m)],hi[k]-4);
            }
            for(int t=0;t<m;t++)sn[t*K+k]=db[t*K+k]-low[k];
        }
        if(profile!=null&&profile.Low==null){profile.Low=low;profile.High=hi;}
        Parallel.For(0,jobs,job=>{
            var x=new float[12];var a=new float[24];var b=new float[12];
            for(int t=m*job/jobs;t<m*(job+1)/jobs;t++){
                float avg=0;for(int j=0;j<K;j++)avg+=sn[t*K+j];
                for(int k=0;k<K;k++){
                    int o=t*K+k;
                    x[0]=sn[o]/20;x[1]=(db[o]-hi[k])/25;x[2]=avg/(K*15);
                    x[3]=(db[o]-peak[t])/40;x[4]=crest[o]/8;
                    x[5]=sn[k==0?o:o-1]/20;x[6]=sn[k==K-1?o:o+1]/20;
                    x[7]=sn[Math.Max(0,t-4)*K+k]/20;x[8]=sn[Math.Min(m-1,t+4)*K+k]/20;
                    x[9]=sn[t==0?o:o-K]/20;x[10]=sn[t==m-1?o:o+K]/20;x[11]=(float)k/K;
                    for(int j=0;j<12;j++)x[j]=Math.Max(-3,Math.Min(3,x[j]));
                    Layer(x,w1,b1,a);Layer(a,w2,b2,b);float z=b3[0];
                    for(int j=0;j<12;j++)z+=b[j]*w3[j];
                    double pred=1/(1+Math.Exp(-z));
                    gain[o]=(float)(1-amount*(1-Math.Sqrt(pred)));
                    // Reduce diffuse treble, leaving the vowel and its peaks intact.
                    if(tails!=null&&tails[t]>0){
                        double hz=edge[k]*(double)Audio.Rate/N;
                        double treble=Math.Max(0,Math.Min(1,(hz-1450)/1550));
                        double diffuse=Math.Max(0,Math.Min(1,(12-crest[o])/4.0));
                        gain[o]*=(float)(1-tails[t]*diffuse*treble);
                    }
                }
            }
        });
        progress(49);
        var output=new float[v.Length];
        // Nonoverlapping frames in each pass write to disjoint output ranges.
        for(int phase=0;phase<4;phase++){
            Parallel.For(0,jobs,job=>{
                double[] re=new double[N],im=new double[N],smooth=new double[K];
                int begin=job*m/jobs;
                for(int t=begin+((phase-(begin%4)+4)%4);t<(job+1)*m/jobs;t+=4){
                    int pos=t*H-N/2;Analyze(v,pos,re,im);
                    for(int k=0;k<K;k++){
                        int o=t*K+k;
                        smooth[k]=.5*gain[o]+.25*(gain[t==0?o:o-K]+gain[t==m-1?o:o+K]);
                    }
                    for(int k=0;k<K;k++)for(int f=edge[k];f<edge[k+1];f++){
                        double u=(f+.5-edge[k])/(edge[k+1]-edge[k])-.5;
                        double g=smooth[k]*(1-Math.Abs(u))+Math.Abs(u)*smooth[Math.Max(0,Math.Min(K-1,u<0?k-1:k+1))];
                        re[f]*=g;im[f]*=g;
                        if(f>0&&f<N/2){re[N-f]=re[f];im[N-f]=-im[f];}
                    }
                    Fft(re,im,true);
                    for(int j=Math.Max(0,-pos);j<Math.Min(N,v.Length-pos);j++)output[pos+j]+=(float)(re[j]*win[j]/(1.5*N));
                }
            });
            progress(55+phase*6);
        }
        return output;
    }
 }
}
