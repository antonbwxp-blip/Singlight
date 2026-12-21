using System;
using System.Threading;

namespace VoiceRoom {
 // Compact 20 ms descriptors for the current song. There is no path from a
 // reference sample into the recorded vocal. The render reads only numbers.
 internal sealed class ReferenceSound {
    const int Hop=960;
    internal readonly float[] Level,Edge,Layers,Side,Room;
    readonly float[] lows,highs,full;
    readonly double typical;
    static double Clip(double x,double a,double b){return Math.Max(a,Math.Min(x,b));}
    static double Typical(float[] a){
        var tmp=(float[])a.Clone();Array.Sort(tmp);
        int i=0;while(i<tmp.Length&&tmp[i]<.0015)i++;
        return i==tmp.Length?.05:Math.Max(.003,tmp[i+(tmp.Length-i)*3/4]);
    }
    internal ReferenceSound(PartAudio src,CancellationToken cancel){
        int count=(src.Frames+Hop-1)/Hop;
        Level=new float[count];Edge=new float[count];Layers=new float[count];Side=new float[count];Room=new float[count];
        lows=new float[count];highs=new float[count];full=new float[count];
        double low=0,bright=0,prev=0,space=0;
        for(int k=0;k<count;k++){
            if((k&127)==0)cancel.ThrowIfCancellationRequested();
            double center=0,side=0,diff=0,m=0,b=0,h=0;
            int stop=Math.Min(src.Frames,(k+1)*Hop);
            for(int i=k*Hop;i<stop;i++){
                int p=i*2;
                double v=src.Lead[p],r=src.Lead[p+1],l=v+src.Backing[p],right=r+src.Backing[p+1];
                double voice=(v+r)*.5,s=(l-right)*.5;
                center+=voice*voice;side+=s*s;diff+=(voice-prev)*(voice-prev);prev=voice;
                double mix=src.Original==null?(src.Music[p]+src.Music[p+1]+l+right)*.5:(src.Original[p]+src.Original[p+1])*.5;
                low+=.029*(mix-low);bright+=.44*(mix-bright);
                m+=mix*mix;b+=low*low;h+=(mix-bright)*(mix-bright);
            }
            Level[k]=(float)Math.Sqrt(center/Hop);
            Edge[k]=(float)Math.Sqrt(diff/(center+1e-6));
            Side[k]=(float)Math.Sqrt(side/Hop);
            space+=.06*(Clip(Side[k]/(Level[k]+.009),0,1)-space);
            Room[k]=(float)space;
            full[k]=(float)(m/Hop);lows[k]=(float)(b/Hop);highs[k]=(float)(h/Hop);
        }
        typical=Typical(Level);
        for(int k=0;k<count;k++){
            double energy=0,width=0;int n=0;
            for(int j=Math.Max(0,k-15);j<=Math.Min(count-1,k+15);j++){energy+=Level[j];width+=Room[j];n++;}
            Layers[k]=(float)Clip((energy/(n*typical)-.38)*.92+width/n*1.15,0,1);
        }
    }
    internal bool Wide(int frame){
        int k=frame/Hop,ok=0;
        for(int j=Math.Max(0,k-3);j<=Math.Min(Level.Length-1,k+3);j++)
            if(Level[j]>.006&&Side[j]>.005&&Side[j]>Level[j]*.28)ok++;
        return ok>=4;
    }
    internal double LayerAt(int frame){
        if(frame<0||frame/Hop>=Layers.Length)return .45;
        return Layers[frame/Hop];
    }
    // Apply a bounded relative contour on top of the user's own envelope.
    // Silence, unreliable reference frames and the other part are neutral.
    internal void Shape(float[] voice,int origin,PartPlan plan,double amount,bool room){
        if(amount<=0)return;
        int n=(voice.Length+Hop-1)/Hop;
        var levels=new float[n];var edges=new float[n];double last=0;
        for(int j=0;j<n;j++){
            double p=0,d=0;
            for(int i=j*Hop;i<Math.Min(voice.Length,(j+1)*Hop);i++){
                double v=voice[i];p+=v*v;d+=(v-last)*(v-last);last=v;
            }
            levels[j]=(float)Math.Sqrt(p/Hop);edges[j]=(float)Math.Sqrt(d/(p+1e-6));
        }
        double gain=1,tilt=0,lp=0,air=0,echo=0;
        for(int j=0;j<n;j++){
            int frame=origin+j*Hop+Hop/2,k=frame/Hop;
            double target=1,tone=0,reflection=0;
            if(frame>=0&&k<Level.Length&&Level[k]>typical*.09&&levels[j]>.003&&(plan==null||plan.Mine(frame))){
                // Local normalization avoids both boosting breaths and copying
                // the record's absolute level. Ignore holes in either signal.
                double me=0,refLevel=0;int points=0;
                for(int z=-15;z<=15;z++){
                    if(j+z<0||j+z>=n||k+z<0||k+z>=Level.Length||levels[j+z]<.003||Level[k+z]<typical*.09)continue;
                    me+=levels[j+z];refLevel+=Level[k+z];points++;
                }
                if(points>=5){
                    double ratio=Level[k]*me/(refLevel*levels[j]);
                    target=1+amount*Clip(.55*Math.Log(ratio),-.30,.38);
                    tone=amount*Clip((Edge[k]-edges[j])*.85,-.19,.18);
                    if(room)reflection=amount*Room[k]*.09;
                }
            }
            for(int i=j*Hop;i<Math.Min(voice.Length,(j+1)*Hop);i++){
                gain+=.0011*(target-gain);tilt+=.0012*(tone-tilt);echo+=.0007*(reflection-echo);
                double sample=voice[i];lp+=.29*(sample-lp);
                air+=.34*((i>=1621?voice[i-1621]:0)-air);
                voice[i]=(float)(gain*(sample+tilt*(sample-lp))+echo*air);
            }
        }
    }
    // Compare the mix against the same part of the song. A slow, linked
    // correction preserves the stereo image and never chases individual hits.
    internal void Match(float[] stereo,int origin,double amount){
        if(amount<=0)return;
        double lb=0,rb=0,lh=0,rh=0,low=0,high=0,vol=0;
        double pm=0,pb=0,ph=0,rm=0,rbass=0,rhigh=0;
        for(int i=0;i<stereo.Length;i+=2){
            double l=stereo[i],r=stereo[i+1];
            lb+=.029*(l-lb);rb+=.029*(r-rb);lh+=.44*(l-lh);rh+=.44*(r-rh);
            double m=(l+r)*.5,b=(lb+rb)*.5,h=m-(lh+rh)*.5;
            int t=origin+i/2,k=t/Hop;
            if(t>=0&&k<full.Length){
                const double s=.000046;
                pm+=s*(m*m-pm);pb+=s*(b*b-pb);ph+=s*(h*h-ph);
                rm+=s*(full[k]-rm);rbass+=s*(lows[k]-rbass);rhigh+=s*(highs[k]-rhigh);
            }
            if(i%960==0){
                bool valid=t>=0&&k<full.Length&&rm>.00016&&pm>.00016;
                double ratio=valid?pm/rm:1;
                low+=.024*((valid?Clip(.31*Math.Log((rbass*ratio+1e-6)/(pb+1e-6)),-.14,.14):0)-low);
                high+=.024*((valid?Clip(.28*Math.Log((rhigh*ratio+1e-6)/(ph+1e-6)),-.15,.15):0)-high);
                vol+=.019*((valid?Clip(-.24*Math.Log(ratio),-.10,.10):0)-vol);
            }
            stereo[i]=(float)(l+amount*(low*lb+high*(l-lh)+vol*l));
            stereo[i+1]=(float)(r+amount*(low*rb+high*(r-rh)+vol*r));
        }
    }
 }
}
