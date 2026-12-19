using System;

namespace Singlight {
 public static partial class Lyrics {
    // Source times exclude the three-second video count-in. Pitch.Melody
    // stores one quarter-semitone value per 20 ms, with zero for unvoiced.
    // A shared tune supports a repeat. It cannot identify the words sung.
    internal static bool RepeatedVocal(Project p,double a,double b,double start,double stop){
        if(p==null||!(p.Duration>0&&p.Duration<=1197&&a>=0&&b<=p.Duration+.02&&
            start>=0&&stop<=p.Duration+.02&&(start>=b||a>=stop)))return false;
        double shorter=Math.Min(b-a,stop-start),longer=Math.Max(b-a,stop-start);
        if(!(shorter>=2.4&&longer<=60&&longer<=shorter*1.12))return false;
        byte[] guide=p.Guide();
        if(guide==null||Math.Abs(guide.Length-150-p.Duration*50)>55)return false;

        int n=(int)Math.Round(shorter*10);
        var x=VocalContour(guide,a,b,n);
        var y=VocalContour(guide,start,stop,n);
        if(x==null||y==null)return false;
        // Normalize the durations and allow up to 300 ms of onset error.
        // The key change must stay constant throughout the entire phrase.
        var offsets=new int[n];
        int limit=Math.Min(3,n/12);
        for(int lag=-limit;lag<=limit;lag++){
            int common=0,voiced=0;
            for(int i=0;i<n;i++){
                int j=i+lag;
                bool inY=j>=0&&j<n&&y[j]!=0;
                if(x[i]!=0||inY)voiced++;
                if(x[i]!=0&&inY){
                    offsets[i]=y[j]-x[i];common++;
                }else offsets[i]=Int32.MaxValue;
            }
            if(common<Math.Max(14,.32*n)||common<.60*voiced)continue;
            for(int shift=-16;shift<=16;shift+=2){
                int hits=0,motion=0,regions=0;
                for(int k=0;k<3;k++){
                    int seen=0,ok=0,changes=0;
                    for(int i=n*k/3;i<n*(k+1)/3;i++){
                        if(offsets[i]==Int32.MaxValue)continue;
                        seen++;
                        if(VocalDistance(offsets[i]-shift)>4)continue;
                        hits++;ok++;
                        // Count shared note changes over 300 ms. A drone,
                        // silence or a single sustained note is insufficient.
                        if(i>=3&&offsets[i-3]!=Int32.MaxValue&&VocalDistance(offsets[i-3]-shift)<=4&&
                           VocalDistance(x[i]-x[i-3])>=7&&VocalDistance(y[i+lag]-y[i+lag-3])>=7)changes++;
                    }
                    if(ok<Math.Max(3,n*.055)||ok<seen*.48)break;
                    motion+=changes;if(changes>0)regions++;
                    if(k==2&&hits>=common*(n<55?.76:.69)&&regions>=2&&motion>=Math.Max(3,.055*common))return true;
                }
            }
        }
        return false;
    }

    // Octave flips are common in vocal pitch detection and in duets.
    static int VocalDistance(int d){
        d=Math.Abs(d)%48;return Math.Min(d,48-d);
    }
    static int[] VocalContour(byte[] guide,double from,double to,int n){
        var notes=new int[n];var window=new int[5];int voiced=0;
        for(int i=0;i<n;i++){
            int center=150+(int)Math.Floor((from+(to-from)*(i+.5)/n)*50);
            int count=0;
            for(int j=Math.Max(150,center-2);j<=center+2&&j<guide.Length;j++){
                if(guide[j]>=32&&guide[j]<=240)window[count++]=guide[j];
            }
            if(count<3)continue;
            Array.Sort(window,0,count);
            notes[i]=window[count/2];voiced++;
        }
        return voiced>=.40*n?notes:null;
    }
 }
}
