using System;
using System.Linq;
using System.Threading;
using System.Collections.Generic;

namespace VoiceRoom {
 // A gap followed by a burst of implausibly short lines can mean that
 // alignment skipped from one occurrence of a hook to the next.
 internal static class ChorusTiming {
    const int Rate=2000;
    sealed class Line {
        internal int First,Count;
        internal double Start,End;
        internal string Key;
    }
    static Line[] Lines(PartWord[] words){
        var rows=new List<Line>();
        for(int i=0;i<words.Length;){
            int j=i+1;
            while(j<words.Length&&words[j].Row==words[i].Row)j++;
            rows.Add(new Line{First=i,Count=j-i,Start=words[i].Start,End=words[j-1].End,
                Key=String.Join(" ",new ArraySegment<PartWord>(words,i,j-i).Select(w=>SingerCredits.Key(w.Text)))});
            i=j;
        }
        return rows.ToArray();
    }
    // Average stereo vocals down to 2 kHz and remove slow changes in level.
    static float[] Voice(PartAudio audio,CancellationToken token){
        int step=2*Audio.Rate/Rate;
        int n=Math.Min(audio.Lead.Length,audio.Backing.Length)/step;
        var x=new float[n];float prior=0;
        for(int i=0;i<n;i++){
            if(i%8192==0)token.ThrowIfCancellationRequested();
            float sum=0;
            for(int j=i*step;j<(i+1)*step;j++)sum+=audio.Lead[j]+audio.Backing[j];
            sum/=step;prior+=.09f*(sum-prior);x[i]=sum-prior;
        }
        return x;
    }
    static double Correlate(float[] x,int start,int lag,int count,int stride){
        if(start<0||start+lag<0||start+count>x.Length||start+lag+count>x.Length)return 0;
        double aa=0,bb=0,ab=0;
        for(int i=start;i<start+count;i+=stride){
            double a=x[i],b=x[i+lag];aa+=a*a;bb+=b*b;ab+=a*b;
        }
        if(Math.Min(aa,bb)<.000004*count/stride)return 0;
        return ab/Math.Sqrt(aa*bb);
    }
    static double Match(float[] x,Line source,Line dest,double span,CancellationToken token,out double offset){
        int start=(int)Math.Round(source.Start*Rate),guess=(int)Math.Round((dest.Start-source.Start)*Rate);
        int length=(int)(span*Rate);
        int best=0;double top=.34;
        offset=0;
        // Find one constant delay, then validate it with disjoint windows.
        for(int lag=guess-3*Rate;lag<=guess+3*Rate;lag++){
            if(lag%128==0)token.ThrowIfCancellationRequested();
            double score=Correlate(x,start+length/8,lag,Rate,8)+Correlate(x,start+length*5/8,lag,Rate,8);
            if(score>2*top){top=score*.5;best=lag;}
        }
        if(best==0)return 0;
        double total=0;
        for(int i=0;i<5;i++){
            double score=Correlate(x,start+length*i/5,best,length/5,1);
            if(score<.37)return 0;
            total+=score;
        }
        offset=(double)best/Rate;
        return total/5;
    }
    // Only operate on a detached snapshot. Never change the number, order,
    // text, paragraph breaks or singer assignments of any words.
    internal static int Repair(Arrangement a,Arrangement original,PartAudio audio,CancellationToken token){
        if(audio==null||audio.Lead==null||audio.Backing==null)return 0;
        var w=a.Words;var rows=Lines(w);
        var known=original.Words.ToLookup(v=>v.Row);
        float[] x=null;int changed=0,scans=0;
        for(int gap=1;gap<rows.Length;gap++){
            token.ThrowIfCancellationRequested();
            if(rows[gap].Start-rows[gap-1].End<3.5)continue;
            int source=-1,dest=-1,count=0;double delay=0,quality=.45;
            for(int other=1;other<rows.Length;other++){
                if(Math.Abs(other-gap)<4||rows[other].Key!=rows[gap].Key||rows[other].Start-rows[other-1].End>1.5)continue;
                int lo=0,hi=1;
                while(lo<gap&&lo<other&&lo<12&&rows[gap-lo-1].Key==rows[other-lo-1].Key)lo++;
                while(gap+hi<rows.Length&&other+hi<rows.Length&&hi<14&&rows[gap+hi].Key==rows[other+hi].Key)hi++;
                int length=hi+lo;
                if(lo<1||hi<2||length<4||length>Math.Abs(other-gap))continue;
                int s=other-lo,d=gap-lo;
                double span=rows[s+length-1].End-rows[s].Start;
                double targetSpan=rows[d+length-1].End-rows[d].Start;
                if(span<7||span>55||Math.Abs(span-targetSpan)>span*.25)continue;
                int compressed=0;bool safe=true;
                for(int k=0;k<length;k++){
                    var u=rows[s+k];var v=rows[d+k];
                    if(u.Count!=v.Count||u.End-u.Start<.14*u.Count||k>0&&u.Start-rows[s+k-1].End>2){safe=false;break;}
                    if(v.End-v.Start<(u.End-u.Start)*.45)compressed++;
                    var baseLine=known[w[v.First].Row].ToArray();
                    if(baseLine.Length!=v.Count){safe=false;break;}
                    for(int j=0;j<v.Count;j++){
                        var current=w[v.First+j];
                        if(current.TimingEdited||w[u.First+j].TimingEdited||current.TextEdited||w[u.First+j].TextEdited||Math.Abs(current.Start-baseLine[j].Start)>.001||
                            Math.Abs(current.End-baseLine[j].End)>.001)safe=false;
                    }
                }
                if(!safe||compressed<2||scans>=16)continue;
                if(x==null)x=Voice(audio,token);
                scans++;
                double offset;
                double fit=Match(x,rows[s],rows[d],span,token,out offset);
                if(fit<=quality)continue;
                double lower=d==0?0:rows[d-1].End;
                double upper=d+length==rows.Length?audio.Frames/(double)Audio.Rate:rows[d+length].Start;
                if(rows[s].Start+offset<lower||rows[s+length-1].End+offset>upper)continue;
                // The copied lyric must actually occupy the suspected gap.
                if(rows[other].Start+offset>rows[gap].Start-1.5)continue;
                source=s;dest=d;count=length;delay=offset;quality=fit;
            }
            if(source<0)continue;
            for(int k=0;k<count;k++){
                var from=rows[source+k];var to=rows[dest+k];
                for(int j=0;j<to.Count;j++){
                    var originalWord=w[from.First+j];var word=w[to.First+j];
                    word.Start=originalWord.Start+delay;word.End=originalWord.End+delay;
                    word.Estimate=originalWord.Estimate;
                }
                to.Start=w[to.First].Start;to.End=w[to.First+to.Count-1].End;
            }
            changed+=count;gap=dest+count-1;
        }
        return changed;
    }
 }
}