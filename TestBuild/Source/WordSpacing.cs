using System;
using System.Linq;
using System.Text;
namespace Singlight {
 // Predict relative word duration only when we know both phrase boundaries.
 // Words share a 17-input, 14-unit scorer and are normalized together.
 internal static partial class WordSpacing {
    static double Cap(double x){return Math.Max(-2,Math.Min(2,x));}
    internal static double[] Estimate(string[] words,double span){
        int n=words.Length;
        if(n<3||n>16||span/n<.14||span/n>.85||span>9)return null;
        var lengths=new int[n];var vowels=new int[n];
        for(int i=0;i<n;i++){
            bool vowel=false;
            foreach(char c in words[i].ToLowerInvariant().Normalize(NormalizationForm.FormD)){
                if(!Char.IsLetterOrDigit(c))continue;
                if(c<'a'||c>'z')return null;
                lengths[i]++;
                bool v="aeiouy".IndexOf(c)>=0;
                if(v&&!vowel)vowels[i]++;
                vowel=v;
            }
            if(lengths[i]==0)return null;
        }
        return Predict(lengths,vowels,span);
    }
    // Slow phrases leave more room for holds. On quick runs the old
    // length-based estimate is a useful regularizer.
    internal static double Blend(double span,int count){
        return .35+.5*Math.Min(1,Math.Max(0,(span/count-.35)/.2));
    }
    internal static double[] Predict(int[] lengths,int[] vowels,double span){
        int n=lengths.Length;
        var size=lengths.Select(l=>Cap(Math.Log(l/4.0))).ToArray();
        var groups=vowels.Select(v=>Cap(v-1)).ToArray();
        var scores=new double[n];
        double tempo=Cap(Math.Log(span/n/.32));
        double syllables=vowels.Sum(v=>Math.Max(1,v));
        double pace=Cap(Math.Log(span/syllables/.29)),density=Cap(Math.Log(syllables/n));
        for(int i=0;i<n;i++){
            double[] x={1,size[i],groups[i],i==0?0:size[i-1],i+1<n?size[i+1]:0,i+1<n?groups[i+1]:0,
                i==0?1:0,i==n-1?1:0,i==n-2?1:0,(double)i/(n-1),tempo,Cap(Math.Log(n/6.0)),
                pace,density,i==0?0:groups[i-1],i==1?1:0,i==n-3?1:0};
            double score=0;
            for(int j=0;j<Weights.Length;j+=18){
                double z=0;
                for(int k=0;k<x.Length;k++)z+=Weights[j+k]*x[k];
                score+=Math.Tanh(z)*Weights[j+x.Length];
            }
            scores[i]=Math.Exp(score);
        }
        return scores;
    }
 }
}

