using System;
namespace VoiceRoom {
 internal static class VoiceRepair {
    // Only interpolate very short digital dropouts surrounded by periodic
    // singing. Estimate the period on BOTH sides, then check side agreement.
    internal static int RepairDropouts(float[] v,double blend){
        if(blend<=0)return 0;
        int fixes=0;
        for(int j=1600;j<v.Length-1600;j++){
            if(Math.Abs(v[j])>.00002)continue;
            int a=j;while(j<v.Length&&Math.Abs(v[j])<=.00002)j++;
            int n=j-a;
            if(n<20||n>576||j>=v.Length-1600)continue;
            double energy=0;
            for(int t=0;t<384;t+=4)energy+=v[a-1-t]*v[a-1-t]+v[j+t]*v[j+t];
            if(energy<.042)continue;
            int best=0;double score=.85;
            for(int lag=60;lag<=640;lag+=2){
                double dot=0,left=0,right=0;
                for(int t=0;t<384;t+=5){
                    double x=v[a-1-t],y=v[a-lag-1-t],u=v[j+t],w=v[j+lag+t];
                    dot+=x*y+u*w;left+=x*x+u*u;right+=y*y+w*w;
                }
                double r=dot/Math.Sqrt(1e-16+left*right);
                if(r>score){score=r;best=lag;}
            }
            if(best==0)continue;
            int step=best*((n+best-1)/best);
            double pow=0,error=0;
            for(int i=a;i<j;i++){
                double l=v[i-step],r=v[i+step];error+=(l-r)*(l-r);pow+=l*l+r*r;
            }
            if(pow<n*.00008||error>.18*pow)continue;
            for(int i=a;i<j;i++){
                double q=(i-a+.5)/n;
                double fill=(1-q)*v[i-step]+q*v[i+step];
                v[i]+=(float)(blend*(fill-v[i]));
            }
            fixes++;
        }
        return fixes;
    }
    // Match a single guide onset to a voiced phrase with quiet space on both
    // sides. Move it inside that space, keeping pitch and duration intact.
    internal static void AlignPhrases(float[] v,byte[] guide,int start,double amount,PartPlan plan=null){
        const int hop=480;
        int n=v.Length/hop;if(n<50||guide==null||amount<=0)return;
        double[] power=new double[n];double top=0;
        for(int k=0;k<n;k++){
            for(int i=k*hop;i<(k+1)*hop;i+=4)power[k]+=v[i]*v[i];
            top=Math.Max(top,power[k]);
        }
        double gate=Math.Max(.0015,top*.003);
        int lastEnd=0;
        for(int k=0;k<n;){
            if(power[k]<gate){k++;continue;}
            int first=k,last=k;
            while(k<n&&k-last<23){if(power[k]>=gate)last=k;k++;}
            int space=first-lastEnd;lastEnd=last+1;
            if(last-first<22||space<20||last+21>=n)continue;
            int target=(first*hop+start)/960,match=-1;
            for(int t=Math.Max(5,target-6);t<=Math.Min(guide.Length-5,target+6);t++){
                if(guide[t]==0||guide[t+1]==0||guide[t+2]==0||guide[t-1]!=0||guide[t-2]!=0||guide[t-3]!=0||guide[t-4]!=0)continue;
                if(match>=0){match=-1;break;}match=t;
            }
            if(match<0||plan!=null&&!plan.Mine(match*960))continue;
            int delta=match*960-start-first*hop;
            if(Math.Abs(delta)<1440||Math.Abs(delta)>5760)continue;
            int move=(int)Math.Round(Math.Max(-3600,Math.Min(3600,delta*amount*.72)));
            int a=(first-3)*hop,b=(last+4)*hop;
            if(a+move<0||b+move>v.Length||move==0)continue;
            Array.Copy(v,a,v,a+move,b-a);
            if(move>0)Array.Clear(v,a,move);else Array.Clear(v,b+move,-move);
            for(int i=0;i<480;i++){v[a+move+i]*=i/480f;v[b+move-i-1]*=i/480f;}
        }
    }
 }
}
