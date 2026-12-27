using System;
using System.Collections.Generic;

namespace VoiceRoom {
 // A song contributes statistics, never samples, to the trained weights.
 // The trainer and renderer use exactly the same feature extraction.
 internal static class VocalMaster {
    internal const int Bands=22,Inputs=Bands+3,Outputs=5;
    internal static readonly double[] Centers={180,460,1200,3100,7600};
    internal const double Q=.95;
    const int N=2048;
    internal static double Frequency(int b){return 100*Math.Pow(2,b/3.0);}
    static double Bound(double v,double a,double b){return Math.Max(a,Math.Min(b,v));}
    internal sealed class Passage {
        internal double[] Spectrum;
        internal double MedianDb,UpperDb,Confidence;
        internal int Frames;
    }
    // Limit the FFT work even for a long take. Reject gaps, bright noise,
    // near-pure tones and frames with little energy in the vocal range.
    internal static Passage Measure(float[] x,int start,int length){
        int count=Math.Min(720,length/2400);
        if(count<40)return null;
        var positions=new int[count];var levels=new double[count];
        for(int k=0;k<count;k++){
            int pos=positions[k]=start+(int)((long)(length-N)*k/(count-1));
            double energy=0;
            for(int i=pos;i<pos+N;i++)energy+=x[i]*x[i];
            levels[k]=energy/N;
        }
        var sorted=(double[])levels.Clone();Array.Sort(sorted);
        double top=sorted[count*95/100];
        if(top<1e-5)return null;
        var fft=new VoiceMask();var re=new double[N];var im=new double[N];
        var bucket=new int[560];var part=new double[560];
        for(int i=4;i<bucket.Length;i++){
            double idx=Bound(3*Math.Log(i*(Audio.Rate/(double)N)/100,2),0,Bands-1.000001);
            bucket[i]=(int)idx;part[i]=idx-bucket[i];
        }
        var spectrum=new double[Bands];var active=new List<double>();
        for(int k=0;k<count;k++){
            if(levels[k]<top*.016)continue;
            fft.Analyze(x,positions[k],re,im);
            double sum=0,body=0,upper=0,peak=0;
            for(int i=4;i<bucket.Length;i++){
                double e=re[i]*re[i]+im[i]*im[i];re[i]=e;sum+=e;
                if(i<50)body+=e;
                if(i>185)upper+=e;
                peak=Math.Max(peak,e);
            }
            if(sum<1e-8||body<sum*.12||body>sum*.9997||upper>sum*.35||peak<sum*.045)continue;
            active.Add(10*Math.Log10(levels[k]));
            for(int i=4;i<bucket.Length;i++){
                double p=re[i]/sum;
                spectrum[bucket[i]]+=p*(1-part[i]);
                spectrum[bucket[i]+1]+=p*part[i];
            }
        }
        int n=active.Count;
        if(n<32)return null;
        int occupied=0;
        for(int b=0;b<Bands;b++){
            spectrum[b]/=n;
            if(spectrum[b]>1e-4)occupied++;
        }
        if(occupied<10)return null;
        active.Sort();
        double median=active[n/2];
        return new Passage{Spectrum=spectrum,Frames=n,MedianDb=median,UpperDb=active[n*9/10]-median,
            Confidence=Math.Min(1,n/100.0)*Math.Min(1,occupied/16.0)};
    }
    internal static double[] Features(double[] spectrum){
        var x=new double[Inputs];double center=0;
        for(int i=0;i<Bands;i++){
            x[i]=10*Math.Log10(spectrum[i]+.00001);center+=x[i]/Bands;
        }
        for(int i=0;i<Bands;i++)x[i]-=center;
        // The distribution of the fundamental helps distinguish high voices
        // from an attenuated bass range without tuning the singer.
        double low=0;
        for(int i=0;i<7;i++)low+=spectrum[i];
        for(int i=0;i<3;i++)x[Bands+i]=(spectrum[2*i]+spectrum[2*i+1])/(low+.001);
        return x;
    }
    internal sealed class Model {
        internal double[] Mean,Scale,Weights;
        internal double UpperLimit;
        internal double[] Predict(double[] features){
            var gain=new double[Outputs];
            for(int j=0;j<Inputs;j++){
                double value=Bound((features[j]-Mean[j])/Scale[j],-3,3);
                for(int o=0;o<Outputs;o++)gain[o]+=value*Weights[j*Outputs+o];
            }
            return gain;
        }
    }
    internal sealed class Plan {
        internal double[] Gains;
        internal double Threshold,Strength;
        internal double Largest;
    }
    internal static Plan Estimate(Passage p,Model model){
        if(p==null)return null;
        var features=Features(p.Spectrum);
        // Back away from unfamiliar vocal registers. In particular, a low
        // fundamental is not evidence that the singer needs thinner bass.
        double distance=0;
        for(int i=Bands;i<Inputs;i++)
            distance=Math.Max(distance,Math.Abs(features[i]-model.Mean[i])/model.Scale[i]);
        double certainty=Bound((4.5-distance)/2,0,1)*p.Confidence;
        if(certainty<=0)return null;
        var gains=model.Predict(features);
        double largest=0;
        for(int i=0;i<Outputs;i++){
            // Avoid chasing small differences or reconstructing absent highs.
            double db=Math.Sign(gains[i])*Math.Max(0,Math.Abs(gains[i])-.3);
            int band=(int)Math.Round(3*Math.Log(Centers[i]/100,2));
            if(db>0&&p.Spectrum[band]<1e-4)db=0;
            // Protect the chest register and limit upper boosts on bright mics.
            gains[i]=Bound(db,i==0?-.65:-1.65,i>=3?.65:1.65)*certainty;
            largest=Math.Max(largest,Math.Abs(gains[i]));
        }
        double excess=Math.Max(0,p.UpperDb-model.UpperLimit);
        return new Plan{Gains=gains,Largest=largest,Threshold=Math.Pow(10,p.MedianDb/10),
            Strength=certainty*Bound(excess/Math.Max(1,p.UpperDb),0,.32)};
    }
    // One plan per take, also reused across live preview pages. The slow
    // envelope only attenuates strong notes. It never turns up a rest.
    internal static void Apply(float[] x,Plan plan,int amount,double dynamics=1){
        if(plan==null||amount<=0)return;
        double wet=Math.Min(1,amount*.01);
        for(int i=0;i<Outputs;i++){
            double gain=plan.Gains[i]*wet;
            if(Math.Abs(gain)<.02)continue;
            var filter=new VocalProcessor.Band(Centers[i],gain,Q);
            for(int j=0;j<x.Length;j++)x[j]=(float)filter.Tick(x[j]);
        }
        if(plan.Strength<.01)return;
        double power=0,g=1,aim=1;
        for(int j=0;j<x.Length;j++){
            power+=.00055*(x[j]*x[j]-power);
            if(j%240==0){
                double db=10*Math.Log10(Math.Max(1,power/plan.Threshold));
                aim=Math.Pow(10,-wet*dynamics*Math.Min(1.8,plan.Strength*db)/20);
            }
            g+=(aim-g)*(aim<g?.001:.00018);
            x[j]*=(float)g;
        }
    }
 }
}
