using System;
using System.Linq;
using System.Windows.Controls;
namespace VoiceRoom {
 // 0..11 major, 12..23 minor. Transposition preserves the mode.
 internal static class MusicalKey {
    static readonly string[] Major="C D♭ D E♭ E F F♯ G A♭ A B♭ B".Split(' ');
    static readonly string[] Minor="C C♯ D E♭ E F F♯ G G♯ A B♭ B".Split(' ');
    internal static int Valid(int k){return k>=0&&k<24?k:-1;}
    internal static int Move(int k,int steps){
        return Valid(k)<0?-1:(k/12)*12+((k%12+steps%12+12)%12);
    }
    internal static string Name(int k){
        return Valid(k)<0?"Unknown":k<12?Major[k]+" major":Minor[k-12]+" minor";
    }
    internal static string Note(double midi){
        int n=Math.Max(0,Math.Min(127,(int)Math.Round(midi)));
        return Major[n%12]+(n/12-1).ToString();
    }
    internal static string Target(int source,int offset){
        string steps=offset==0?"0":SongKey.Label(offset);
        return Valid(source)<0?(offset==0?"Original":steps+" semitones"):Name(Move(source,offset))+"  ("+steps+")";
    }
    internal static int FromFile(string path){
        try{return Estimate(Audio.Decode(path,false,false,0,90),1);}catch(Exception){return -1;}
    }
    // Hann-windowed spectra reduced to pitch classes. Score relative keys
    // separately, allowing persistent bass notes to help identify the tonic.
    const int N=4096,Decimation=6;
    static readonly double[] Window=Enumerable.Range(0,N).Select(i=>.5-.5*Math.Cos(2*Math.PI*i/(N-1))).ToArray();
    static void Transform(double[] x,double[] y){
        for(int i=1,j=0;i<N;i++){
            int bit=N>>1;
            for(; (j&bit)!=0;bit>>=1)j^=bit;
            j^=bit;
            if(i<j){double t=x[i];x[i]=x[j];x[j]=t;}
        }
        for(int half=1;half<N;half*=2){
            double dc=Math.Cos(Math.PI/half),ds=-Math.Sin(Math.PI/half);
            for(int pos=0;pos<N;pos+=2*half){
                double c=1,s=0;
                for(int i=pos;i<pos+half;i++){
                    int j=i+half;
                    double r=c*x[j]-s*y[j],v=c*y[j]+s*x[j];
                    x[j]=x[i]-r;y[j]=y[i]-v;x[i]+=r;y[i]+=v;
                    double next=c*dc-s*ds;s=s*dc+c*ds;c=next;
                }
            }
        }
    }
    static readonly double[][] shapes={
        new double[]{6.35,2.23,3.48,2.33,4.38,4.09,2.52,5.19,2.39,3.66,2.29,2.88},
        new double[]{6.33,2.68,3.52,5.38,2.60,3.53,2.54,4.75,3.98,2.69,3.34,3.17}
    };
    internal static int Estimate(float[] data,int channels){
        if(data==null||channels<1||channels>2)return -1;
        int size=data.Length/channels,span=N*Decimation,frames=Math.Min(160,size/(Audio.Rate/4));
        if(frames<6)return -1;
        var x=new double[N];var y=new double[N];var mag=new double[800];
        var chroma=new double[12];var bass=new double[12];var local=new double[12];
        int used=0;
        for(int f=0;f<frames;f++){
            int start=(int)((long)(size-span)*f/(frames-1))*channels;
            Array.Clear(y,0,N);
            double power=0;
            for(int i=0;i<N;i++){
                double val=0;
                for(int j=0;j<channels*Decimation;j++)val+=data[start++];
                val/=channels*Decimation;
                power+=val*val;x[i]=val*Window[i];
            }
            if(power<N*.00000025)continue;
            Transform(x,y);
            double peak=0;
            for(int i=22;i<mag.Length;i++){
                mag[i]=Math.Sqrt(x[i]*x[i]+y[i]*y[i]);peak=Math.Max(peak,mag[i]);
            }
            if(peak<.02)continue;
            Array.Clear(local,0,12);int bottom=-1;
            for(int i=23;i<mag.Length-1;i++){
                double a=mag[i-1],b=mag[i],c=mag[i+1];
                if(b<peak*.115||b<=a||b<c)continue;
                double frequency=(i+.5*(a-c)/(a+c-2*b))*8000.0/N;
                double note=69+12*Math.Log(frequency/440,2);
                int pc=(int)Math.Round(note)%12;
                if(Math.Abs(note-Math.Round(note))>.45)continue;
                if(bottom<0&&frequency<260&&b>.28*peak)bottom=pc;
                local[pc]+=Math.Sqrt(b/peak)*(frequency>850?.6:1);
            }
            double total=local.Sum();
            if(total<.1)continue;
            double weight=(f<frames*.07||f>frames*.92)?1.35:1;
            for(int k=0;k<12;k++)chroma[k]+=weight*local[k]/total;
            if(bottom>=0)bass[bottom]+=weight;
            used++;
        }
        if(used<5||chroma.Count(v=>v>chroma.Sum()*.052)<3)return -1;
        double center=chroma.Average(),norm=Math.Sqrt(chroma.Sum(v=>(v-center)*(v-center)));
        if(norm<.001)return -1;
        double best=-2,runner=-2;int winner=-1;
        for(int k=0;k<24;k++){
            var profile=shapes[k/12];double mean=profile.Average(),corr=0,scale=0;
            for(int i=0;i<12;i++){
                double w=profile[i]-mean;corr+=w*(chroma[(i+k)%12]-center);scale+=w*w;
            }
            double score=corr/(norm*Math.Sqrt(scale))+.21*bass[k%12]/used;
            if(score>best){runner=best;best=score;winner=k;}else runner=Math.Max(runner,score);
        }
        return best>=.54&&best-runner>=.045?winner:-1;
    }
 }
 internal sealed class KeyChoice {
    readonly ComboBox origin,target;
    readonly TextBlock originalLabel;
    int savedKey=-1;
    internal KeyChoice(TextBlock label,ComboBox to){
        originalLabel=label;target=to;
        Reset(-1,-1,0);
    }
    bool updating;
    internal bool Updating{get{return updating;}}
    internal int Detected=-1;
    internal int Manual{get{return origin==null?savedKey:MusicalKey.Valid(origin.SelectedIndex-1);}}
    internal int Original{get{return Manual<0?Detected:Manual;}}
    internal Action Changed;
    internal KeyChoice(ComboBox from,ComboBox to){
        origin=from;target=to;
        origin.SelectionChanged+=delegate{
            if(updating||origin.SelectedIndex<0)return;
            SetTargets(target.SelectedIndex-6);
            if(Changed!=null)Changed();
        };
        Reset(-1,-1,0,false);
    }
    void SetTargets(int offset){
        updating=true;
        try{
            target.ItemsSource=Enumerable.Range(-6,13).Select(n=>MusicalKey.Target(Original,n)).ToArray();
            target.SelectedIndex=SongKey.Clamp(offset)+6;
        }finally{updating=false;}
    }
    internal void Reset(int guess,int manual,int offset,bool pending=false){
        Detected=MusicalKey.Valid(guess);
        if(originalLabel!=null){
            savedKey=MusicalKey.Valid(manual);
            originalLabel.Text=Original<0?"Unknown":MusicalKey.Name(Original);
            SetTargets(offset);
            return;
        }
        string auto=pending?"Checking…":Detected<0?"Set key":"Auto · "+MusicalKey.Name(Detected);
        updating=true;
        try{
            origin.ItemsSource=new[]{auto}.Concat(Enumerable.Range(0,24).Select(MusicalKey.Name)).ToArray();
            origin.SelectedIndex=MusicalKey.Valid(manual)+1;
        }finally{updating=false;}
        SetTargets(offset);
    }
 }
}