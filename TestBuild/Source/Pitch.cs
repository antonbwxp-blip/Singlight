using System;
using System.Collections.Generic;

namespace VoiceRoom {
 // Monophonic, offline pitch correction. Estimate at 8 kHz and resynthesize at
 // the original sample rate. Only touch stable, periodic sections of the take.
 internal static class Pitch {
    const int Hop=480, R=48000;
    internal static double Detect(float[] x,int center,double[] corr,bool meter=false){
        const int width=224,maxLag=113;
        int start=center-(width+maxLag)/2;
        if(start<0||start+width+maxLag>x.Length)return 0;
        double p=0;
        for(int j=start;j<start+width;j++)p+=x[j]*x[j];
        // The live meter can follow a softer voice. Keep the stricter
        // defaults for pitch correction, guide creation and mastering.
        if(p<width*(meter?.00000144:.00000625))return 0;
        double q=p,peak=0;
        for(int d=1;d<=maxLag;d++){
            q+=x[start+width+d-1]*x[start+width+d-1]-x[start+d-1]*x[start+d-1];
            if(d<9)continue;
            double xy=0;
            for(int j=start;j<start+width;j++)xy+=x[j]*x[j+d];
            corr[d]=xy/Math.Sqrt(Math.Max(1e-18,p*q));
            if(d>9&&d<maxLag)peak=Math.Max(peak,corr[d]);
        }
        double gate=Math.Max(meter?.60:.76,.91*peak);
        for(int d=10;d<maxLag;d++){
            double a=corr[d-1],b=corr[d],c=corr[d+1];
            if(b>=gate&&b>a&&b>=c){
                double lag=d+.5*(a-c)/(a-2*b+c);
                return 8000.0/lag;
            }
        }
        return 0;
    }
    static double At(double[] a,double sample,int lo,int hi){
        double k=Math.Max(lo,Math.Min(hi-1,sample/Hop));
        int i=(int)k;return a[i]+(a[Math.Min(hi-1,i+1)]-a[i])*(k-i);
    }
    // Analyze the isolated singer once. The guide stores pitch values, never
    // waveform samples. Three seconds of empty guide match the video intro.
    public static byte[] Melody(string path,System.Threading.CancellationToken cancel){
        using(var r=new System.IO.BinaryReader(System.IO.File.OpenRead(path))){
            int count=(int)(r.BaseStream.Length/4);
            if(count>8000*1197)return null;
            var signal=new float[count];
            for(int i=0;i<count;i++)signal[i]=(r.ReadInt16()+r.ReadInt16())/65536f;
            var corr=new double[114];var data=new byte[150+count/160];int voiced=0;
            for(int j=150;j<data.Length;j++){
                cancel.ThrowIfCancellationRequested();
                double f=Detect(signal,(j-150)*160,corr);if(f==0)continue;
                double midi=69+12*Math.Log(f/440.0,2);
                data[j]=(byte)Math.Round((midi-28)*4);voiced++;
            }
            return voiced>=35?data:null;
        }
    }
    static double Reference(byte[] guide,int sample,double note,double follow){
        double nearest=Math.Round(note);
        if(guide==null||sample<0)return nearest;
        int center=sample/960;
        if(center<3||center>=guide.Length-3||guide[center]==0)return nearest;
        int count=0;double total=0,low=999,high=-999;
        for(int i=center-3;i<=center+3;i++){
            if(guide[i]==0)continue;
            double key=28+guide[i]/4.0;
            key+=12*Math.Round((note-key)/12);
            low=Math.Min(low,key);high=Math.Max(high,key);total+=key;count++;
        }
        if(count<5||high-low>1)return nearest;
        double average=total/count,goal=Math.Round(average);
        // The song may use a blue note or a subtle pitch bend. Ease toward
        // its measured center, keeping the singer's own octave and vibrato.
        if(Math.Abs(average-note)>1.35+.86*follow)return nearest;
        return goal+.84*follow*(average-goal);
    }
    public static void Correct(float[] x,double amount,byte[] guide=null,int start=0,double follow=0,PartPlan plan=null){
        if(amount<=0||x.Length<4800)return;
        var small=new float[x.Length/6];
        for(int i=0,k=0;i<small.Length;i++){
            double s=0;for(int j=0;j<6;j++)s+=x[k++];
            small[i]=(float)(s/6);
        }
        var notes=new double[x.Length/Hop];
        var corr=new double[114];
        for(int i=0;i<notes.Length;i++){
            double f=Detect(small,i*80,corr);
            if(f!=0)notes[i]=69+12*Math.Log(f/440.0,2);
        }
        var period=new double[notes.Length];var delta=new double[notes.Length];
        for(int i=0;i<notes.Length;){
            if(notes[i]==0){i++;continue;}
            int lo=i++;
            while(i<notes.Length&&notes[i]>0&&Math.Abs(notes[i]-notes[i-1])<1.05)i++;
            if(i-lo<9)continue;
            double change=0,peak=0;
            for(int j=lo;j<i;j++){
                // Estimate the center of a note over roughly a vibrato cycle.
                double sum=0,w=0;
                for(int k=Math.Max(lo,j-8);k<Math.Min(i,j+9);k++){
                    double d=Math.Abs(notes[k]-notes[j]);
                    if(d>.93)continue;
                    double weight=1-.065*Math.Abs(k-j);sum+=weight*notes[k];w+=weight;
                }
                int sample=j*Hop+start;
                bool mine=plan==null||plan.Mine(sample);
                double mean=sum/w,offset=Reference(mine?guide:null,sample,mean,mine?follow:0)-mean;
                int a=Math.Max(lo,j-6),b=Math.Min(i-1,j+6);
                double drift=Math.Abs(notes[b]-notes[a]),travel=0;
                for(int k=a+1;k<=b;k++)travel+=Math.Abs(notes[k]-notes[k-1]);
                // A continuous slide has little change of direction. A
                // vibrato has plenty. Correct only the center in either case.
                double slide=drift/Math.Max(.001,travel);
                double protect=Math.Min(1,Math.Max(0,(drift-.19)*2.4))*slide;
                double envelope=Math.Min(1,Math.Min(j-lo,i-1-j)/4.0);
                double desired=offset*amount*(1-.93*protect)*envelope;
                if(travel>.42&&slide<.55){
                    double wider=0;int points=0;
                    for(int k=Math.Max(lo,j-11);k<=Math.Min(i-1,j+11);k++)
                        if(Math.Abs(notes[k]-mean)<.72){wider+=notes[k];points++;}
                    if(points>=12)desired+=.65*amount*envelope*(mean-wider/points);
                }
                change+=.28*(desired-change);
                delta[j]=Math.Pow(2,-change/12);
                peak=Math.Max(peak,Math.Abs(change));
                period[j]=R/(440*Math.Pow(2,(notes[j]-69)/12));
            }
            if(peak>.014)Synthesize(x,lo,i,period,delta);
        }
    }
    // Re-synthesize pitched sections of the singer's own voice. Leave gaps
    // and consonants alone so that the extra parts do not double sibilants.
    internal static void Harmonize(float[] input,float[] stereo,int mode,int key,int amount){
        if(amount<=0||input.Length<4800)return;
        var small=new float[input.Length/6];var corr=new double[114];
        for(int j=0;j<small.Length;j++){
            double s=0;for(int k=0;k<6;k++)s+=input[6*j+k];
            small[j]=(float)(s/6);
        }
        int n=input.Length/Hop;
        var notes=new double[n];var periods=new double[n];var ratios=new double[n];
        for(int j=0;j<n;j++){
            double hz=Detect(small,j*80,corr);
            if(hz<=0)continue;
            notes[j]=69+12*Math.Log(hz/440,2);periods[j]=R/hz;
        }
        int voices=mode==2?2:1;
        for(int v=0;v<voices;v++){
            bool lower=mode==1||v==1;
            int delay=lower?1540:970;
            double volume=amount*.0043/(voices==2?1.42:1);
            var layer=(float[])input.Clone();
            for(int j=0;j<n;){
                if(notes[j]==0){j++;continue;}
                int first=j++;double center=notes[first];
                while(j<n&&notes[j]>0&&Math.Abs(notes[j]-center)<.92){
                    center+=.13*(notes[j]-center);j++;
                }
                if(j-first<7)continue;
                int interval=Performance.Third((int)Math.Round(center),key,lower);
                for(int k=first;k<j;k++)ratios[k]=Math.Pow(2,-interval/12.0);
                Synthesize(layer,first,j,periods,ratios);
                for(int k=first*Hop;k<j*Hop&&k+delay<stereo.Length/2;k++){
                    double env=Math.Min(1,Math.Min(k-first*Hop,j*Hop-k)/1440.0);
                    double sample=volume*layer[k]*env*env*(3-2*env);
                    stereo[2*(k+delay)]+=(float)(sample*(lower?.62:1));
                    stereo[2*(k+delay)+1]+=(float)(sample*(lower?1:.62));
                }
            }
        }
    }
    // Pitch-synchronous overlap-add. Reuse or skip whole cycles as needed,
    // using nearby input epochs to preserve formants and phrase duration.
    static void Synthesize(float[] x,int lo,int hi,double[] periods,double[] ratios){
        int begin=lo*Hop,end=hi*Hop,n=end-begin;
        var epochs=new List<double>();
        double first=begin;int limit=Math.Min(end,begin+(int)periods[lo]);
        for(int j=begin;j<limit;j++)if(x[j]>x[(int)first])first=j;
        for(double p=first;p<end;p+=At(periods,p,lo,hi))epochs.Add(p);
        if(epochs.Count<5)return;
        var sum=new float[n];var weight=new float[n];
        int k=0;
        for(double outAt=first;outAt<end;){
            while(k+1<epochs.Count&&Math.Abs(epochs[k+1]-outAt)<Math.Abs(epochs[k]-outAt))k++;
            double src=epochs[k],span=At(periods,src,lo,hi),diff=src-outAt;
            int shift=(int)Math.Floor(diff);double frac=diff-shift;
            int high=Math.Min(end,(int)(outAt+span)+1);
            for(int j=Math.Max(begin,(int)Math.Ceiling(outAt-span));j<high;j++){
                int a=j+shift;if(a<begin||a+1>=end)continue;
                float w=(float)(.5+.5*Math.Cos(Math.PI*(j-outAt)/span));
                sum[j-begin]+=w*(float)(x[a]+frac*(x[a+1]-x[a]));weight[j-begin]+=w;
            }
            outAt+=At(periods,outAt,lo,hi)*At(ratios,outAt,lo,hi);
        }
        for(int j=0;j<n;j++){
            if(weight[j]<.15f)continue;
            float t=Math.Min(1f,Math.Min(j,n-j-1)/1440f);
            t*=t*(3-2*t);
            x[begin+j]+=t*(sum[j]/weight[j]-x[begin+j]);
        }
    }
 }
}
