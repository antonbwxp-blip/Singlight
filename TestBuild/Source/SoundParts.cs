using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace VoiceRoom {
 internal sealed class SoundParts {
    sealed class Phrase {
        internal int Start,Count,Group,Known;
        internal double[] Features;
        internal double Confidence;
    }
    internal readonly int[] Roles; // zero for uncertain, 1 for Me, 2 for Backing
    internal int Matched,Changed,Protected;
    SoundParts(int count){Roles=new int[count];}

    // Preserve the shape of the vocal spectrum across different pitches.
    // Analyze the isolated voice before any arrangement gains are applied.
    sealed class Listener {
        const int N=2048,Bands=26,Ceps=10;
        readonly VoiceMask fft=new VoiceMask();
        readonly double[] re=new double[N],im=new double[N],corr=new double[114];
        readonly double[] mel=new double[Bands],part=new double[350];
        readonly int[] bin=new int[350];
        readonly double[,] basis=new double[Ceps,Bands];
        internal Listener(){
            for(int i=0;i<bin.Length;i++){
                double pos=(Bands+1)*Math.Log(1+i*48000.0/N/700)/Math.Log(1+8000.0/700)-1;
                bin[i]=(int)Math.Floor(pos);part[i]=pos-bin[i];
            }
            for(int k=0;k<Ceps;k++)for(int j=0;j<Bands;j++)
                basis[k,j]=Math.Cos(Math.PI*(k+1)*(j+.5)/Bands)/Bands;
        }
        internal double[] Measure(PartAudio audio,PartWord[] words,int from,int until,CancellationToken cancel){
            int start=Math.Max(0,(int)(words[from].Start*Audio.Rate));
            int size=Math.Min(12*Audio.Rate,Math.Min(audio.Frames,(int)(words[until-1].End*Audio.Rate))-start);
            if(size<4800)return null;
            var mono=new float[size];var down=new float[size/6];
            double side=0,mid=0;
            for(int i=0,j=start*2;i<size;i++,j+=2){
                float l=audio.Lead[j]+audio.Backing[j],r=audio.Lead[j+1]+audio.Backing[j+1];
                mono[i]=(l+r)*.5f;
                mid+=(l+r)*(l+r);side+=(l-r)*(l-r);
                if(i%6==5)down[i/6]=(mono[i]+mono[i-1]+mono[i-2]+mono[i-3]+mono[i-4]+mono[i-5])/6;
            }
            if(mid<size*.000012)return null;
            var pitch=new List<double>();var power=new List<double>();
            double[] sum=new double[Ceps],squares=new double[Ceps];
            double periodic=0,total=0,previous=0;int frames=0,held=0,run=0;
            for(int t=N/2;t<=size-N/2;t+=960){
                cancel.ThrowIfCancellationRequested();
                Array.Clear(corr,0,corr.Length);
                double hz=Pitch.Detect(down,t/6,corr);
                double energy=0;
                for(int j=t-480;j<t+480;j++)energy+=mono[j]*mono[j];
                if(energy<.003||energy<.006*mid/size*240){run=0;continue;}
                double peak=0;for(int k=10;k<113;k++)peak=Math.Max(peak,corr[k]);
                periodic+=peak;frames++;power.Add(Math.Log(energy));
                bool voiced=hz>=74&&hz<=750;
                if(voiced){
                    double note=12*Math.Log(hz/220,2);pitch.Add(note);
                    run=Math.Abs(note-previous)<=.9?run+1:1;previous=note;
                    if(run>=6)held+=run==6?6:1;
                }else run=0;
                fft.Analyze(mono,t-N/2,re,im);Array.Clear(mel,0,Bands);
                double weight=voiced?1:.24;
                for(int j=3;j<bin.Length;j++){
                    double e=re[j]*re[j]+im[j]*im[j];int b=bin[j];
                    if(b>=0&&b<Bands)mel[b]+=(1-part[j])*e;
                    if(b+1< Bands)mel[b+1]+=part[j]*e;
                }
                for(int j=0;j<Bands;j++)mel[j]=Math.Log(mel[j]+.0001*energy);
                for(int k=0;k<Ceps;k++){
                    double c=0;
                    for(int j=0;j<Bands;j++)c+=basis[k,j]*mel[j];
                    sum[k]+=weight*c;squares[k]+=weight*c*c;
                }
                total+=weight;
            }
            if(frames<4||pitch.Count<2)return null;
            pitch.Sort();power.Sort();
            var f=new double[7+Ceps*2];
            f[0]=pitch[pitch.Count/2];f[1]=pitch[pitch.Count*4/5]-pitch[pitch.Count/5];
            f[2]=(pitch.Count+held)/(2.0*frames);f[3]=periodic/frames;
            f[4]=Math.Log(.002+side/mid);f[5]=power[frames*4/5]-power[frames/5];
            double units=0;
            for(int j=from;j<until;j++)units+=.65+.08*Math.Min(10,words[j].Text.Length);
            f[6]=Math.Log((units+.75)/(size/48000.0+.35));
            for(int k=0;k<Ceps;k++){
                double mean=sum[k]/total;f[7+k]=mean;
                f[7+Ceps+k]=Math.Sqrt(Math.Max(0,squares[k]/total-mean*mean));
            }
            return f;
        }
    }
    static double Distance(double[] a,double[] b){
        double sum=0;
        for(int i=0;i<a.Length;i++){double d=a[i]-b[i];sum+=d*d;}
        return sum;
    }
    static double[] Center(Phrase[] items){
        var c=new double[items[0].Features.Length];
        foreach(var p in items)for(int i=0;i<c.Length;i++)c[i]+=p.Features[i]/items.Length;
        return c;
    }
    static void Scale(Phrase[] rows){
        double[] floors={3,2,.10,.06,.55,.5,.27};
        double[] weights={1.06,.48,1.4,.82,.52,.5,1.55};
        for(int j=0;j<rows[0].Features.Length;j++){
            double mean=rows.Average(p=>p.Features[j]);
            double sigma=Math.Sqrt(rows.Average(p=>Math.Pow(p.Features[j]-mean,2)));
            double scale=(j<7?weights[j]:j<17?.51:.27)/Math.Max(sigma,j<7?floors[j]:j<17?.09:.065);
            foreach(var p in rows)p.Features[j]=Math.Max(-3.25,Math.Min(3.25,(p.Features[j]-mean)*scale));
        }
    }
    static int StrongerStem(PartAudio audio,PartWord word){
        int first=Math.Max(0,(int)(word.Start*Audio.Rate)),end=Math.Min(audio.Frames,(int)(word.End*Audio.Rate));
        double a=0,b=0;
        for(int k=first*2;k<end*2;k++){
            a+=audio.Lead[k]*audio.Lead[k];b+=audio.Backing[k]*audio.Backing[k];
        }
        if(Math.Max(a,b)<.00003*(end-first))return 0;
        return a>b*3?1:b>a*3?2:0;
    }
    static bool Classify(List<Phrase> phrases,Arrangement a,CancellationToken cancel,bool collaboration){
        var rows=phrases.ToArray();int n=rows.Length;
        if(n<2)return false;
        foreach(var p in rows){
            int vote=0;
            for(int k=p.Start;k<p.Start+p.Count;k++){
                var w=a.Words[k];
                if(w.Manual)vote+=w.Role==PartRole.Me?1:-1;
                else if(w.Voice!=null&&a.Lead!=null&&!SingerCredits.Shared(w.Voice))
                    vote+=String.Equals(w.Voice,a.Lead,StringComparison.OrdinalIgnoreCase)?1:-1;
            }
            p.Known=vote>0?1:vote<0?2:0;
        }
        Scale(rows);
        // A singer's dry verse and doubled hook can be farther apart in
        // timbre than either is from a guest. Look for a sustained-vs-spoken
        // contrast only if timing AND the pitched audio support it.
        var delivery=rows.Select(p=>.58*p.Features[2]+.24*p.Features[3]-p.Features[6]+.16*p.Features[0]).ToArray();
        var sustained=rows.Where((p,i)=>delivery[i]>.7).ToArray();
        var quick=rows.Where((p,i)=>delivery[i]<-.7).ToArray();
        bool contrasting=false;
        if(n>=10&&Math.Min(sustained.Length,quick.Length)>=n*.19){
            var x=Center(sustained);var y=Center(quick);
            double shape=0;for(int j=7;j<17;j++)shape+=Math.Pow(x[j]-y[j],2);
            contrasting=x[2]-y[2]>.60&&y[6]-x[6]>1.8&&shape>.44;
            if(contrasting)for(int i=0;i<n;i++)
                rows[i].Features=rows[i].Features.Concat(new[]{2.25*Math.Tanh(delivery[i])}).ToArray();
        }
        var me=rows.Where(p=>p.Known==1).ToArray();
        var back=rows.Where(p=>p.Known==2).ToArray();
        bool anchored=me.Length>0&&back.Length>0;
        if(!anchored&&n<4)return false;
        double best=0;double[] first=null,second=null;
        for(int seed=anchored?-1:0;seed<rows[0].Features.Length;seed++){
            cancel.ThrowIfCancellationRequested();
            var order=seed<0?null:rows.OrderBy(p=>p.Features[seed]).ToArray();
            var low=seed<0?Center(me):order[n/6].Features;
            var high=seed<0?Center(back):order[n-1-n/6].Features;
            if(anchored&&Distance(low,Center(me))>Distance(high,Center(me))){
                var swap=low;low=high;high=swap;
            }
            bool valid=true;
            for(int step=0;step<14;step++){
                bool changed=false;
                foreach(var p in rows){
                    int id=anchored&&p.Known!=0?p.Known:Distance(p.Features,low)<=Distance(p.Features,high)?1:2;
                    if(p.Group!=id)changed=true;
                    p.Group=id;
                }
                var l=rows.Where(p=>p.Group==1).ToArray();var h=rows.Where(p=>p.Group==2).ToArray();
                if(Math.Min(l.Length,h.Length)<(anchored?1:Math.Max(2,n*.08))){valid=false;break;}
                low=Center(l);high=Center(h);if(!changed)break;
            }
            if(!valid)continue;
            double between=Distance(low,high);
            double spread=rows.Average(p=>Distance(p.Features,p.Group==1?low:high));
            double ratio=between/Math.Max(.01,spread);
            double tone=0;for(int k=7;k<17;k++)tone+=Math.Pow(low[k]-high[k],2);
            // Do not split a soloist on register, loudness or pace alone.
            if(!anchored&&(between<2||tone<(collaboration?.60:.75)||ratio<(collaboration?1.2:2.55)))continue;
            if(ratio<=best)continue;
            best=ratio;first=low;second=high;
        }
        if(first==null)return false;
        double gap=Distance(first,second);
        var score=new double[n];
        for(int i=0;i<n;i++){
            var p=rows[i];
            double x=Distance(p.Features,first),y=Distance(p.Features,second);
            score[i]=(y-x)/Math.Max(.01,gap);
        }
        int forward=0;
        for(int i=0;i<n;i++){
            var p=rows[i];double s=score[i];
            if(i>0&&rows[i-1].Start+rows[i-1].Count==p.Start)s+=.15*Math.Max(-1,Math.Min(1,score[i-1]));
            if(i+1<n&&p.Start+p.Count==rows[i+1].Start)s+=.15*Math.Max(-1,Math.Min(1,score[i+1]));
            p.Group=s>=0?1:2;p.Confidence=Math.Abs(s);
            if(p.Known!=0)forward+=p.Known==p.Group?1:-1;
        }
        var initial=rows.FirstOrDefault(p=>p.Confidence>=.25);
        if(initial==null)return false;
        if(!anchored&&(forward<0||forward==0&&initial.Group==2))foreach(var p in rows)p.Group=3-p.Group;
        return true;
    }
    // Compare short windows on a common time scale. A sustained voice change
    // within a line should survive independently of the line's average.
    static void Refine(List<Phrase> phrases,PartAudio audio,Arrangement a,Listener listener,int[] roles,CancellationToken cancel){
        var windows=new List<Phrase>();
        foreach(var row in phrases){
            int stop=row.Start+row.Count;
            for(int i=row.Start;i<stop;){
                int end=i+1;
                while(end<stop&&a.Words[end-1].End-a.Words[i].Start<1.04&&
                    a.Words[end].Start-a.Words[end-1].End<.55)end++;
                if(end<stop&&a.Words[stop-1].End-a.Words[end].Start<.55)end=stop;
                var f=listener.Measure(audio,a.Words,i,end,cancel);
                if(f!=null&&a.Words[end-1].End-a.Words[i].Start>=.50){
                    int known=0;
                    for(int k=i;k<end;k++){
                        var w=a.Words[k];
                        if(w.Manual)known+=w.Role==PartRole.Me?1:-1;
                    }
                    windows.Add(new Phrase{Start=i,Count=end-i,Features=f,Confidence=row.Confidence,
                        Known=known!=0?(known>0?1:2):row.Confidence>=.55?row.Group:0});
                }
                i=end;
            }
        }
        var left=windows.Where(w=>w.Known==1).ToArray();
        var right=windows.Where(w=>w.Known==2).ToArray();
        if(Math.Min(left.Length,right.Length)<4)return;
        Scale(windows.ToArray());
        // Compare timbre and voicing. Word count is unreliable in short windows.
        foreach(var p in windows){p.Features[6]=0;p.Features[1]*=.5;}
        var examples=left.Take(150).Concat(right.Take(150)).ToArray();
        var x=Center(left);var y=Center(right);double gap=Distance(x,y);
        if(gap<1.5)return;
        foreach(var p in windows){
            cancel.ThrowIfCancellationRequested();
            double d1=Distance(x,p.Features),d2=Distance(y,p.Features);
            double margin=Math.Abs(d1-d2)/gap;
            if(margin<.34)continue;
            int group=d1<d2?1:2;
            // Require agreement between the voice average and nearby examples.
            var similar=examples.Where(w=>w!=p&&w.Known!=0).OrderBy(w=>Distance(p.Features,w.Features)).Take(5);
            int votes=similar.Count(w=>w.Known==group);
            int previous=roles[p.Start];
            if(previous==group||votes<3)continue;
            if(previous!=0){
                if(margin<1.12||votes<4||p.Confidence>.75)continue;
                var row=phrases.First(r=>r.Start<=p.Start&&p.Start<r.Start+r.Count);
                // Only split if another window in this line supports the original singer.
                if(!windows.Any(w=>w.Start>=row.Start&&w.Start<row.Start+row.Count&&w!=p&&
                   (Distance(x,w.Features)-Distance(y,w.Features))*(group==1?1:-1)>.6*gap))continue;
            }
            for(int i=p.Start;i<p.Start+p.Count;i++)roles[i]=group;
        }
    }
    // Use the two distinct verse performances as local examples. A repeated
    // hook can be doubled, sung solo, then doubled again in the same song.
    static int[] VerseEvidence(List<Phrase> phrases,Arrangement a){
        var rows=phrases.ToArray();
        if(rows.Length<12)return null;
        var keys=rows.Select(p=>String.Join(" ",a.Words.Skip(p.Start).Take(p.Count).Select(w=>SingerCredits.Key(w.Text)))).ToArray();
        var repeats=new HashSet<string>(keys.GroupBy(k=>k).Where(g=>g.Count()>1&&g.Key.Length>=8).Select(g=>g.Key));
        var verses=new List<Phrase[]>();
        for(int i=0;i<rows.Length;){
            if(repeats.Contains(keys[i])){i++;continue;}
            int start=i++;
            while(i<rows.Length&&!repeats.Contains(keys[i])&&rows[i].Start==rows[i-1].Start+rows[i-1].Count)i++;
            if(i-start>=4)verses.Add(rows.Skip(start).Take(i-start).ToArray());
        }
        if(verses.Count!=2||repeats.Count<2)return null;
        var width=rows.Select(p=>p.Features[4]).ToArray();
        Scale(rows);
        foreach(var p in rows)p.Features=p.Features.Skip(7).ToArray();
        var x=Center(verses[0]);var y=Center(verses[1]);
        double gap=Distance(x,y);
        if(gap<2||verses.Any(v=>v.Count(p=>Distance(p.Features,v==verses[0]?x:y)+.25*gap<Distance(p.Features,v==verses[0]?y:x))<.8*v.Length))return null;
        int first=1;
        var known=verses.SelectMany(v=>v).SelectMany(p=>a.Words.Skip(p.Start).Take(p.Count)).Where(w=>w.Manual).ToArray();
        if(known.Length>0)return null;
        var lead=verses[0].Select(p=>a.Words[p.Start].Voice).FirstOrDefault(v=>v!=null&&!SingerCredits.Shared(v));
        if(lead!=null&&a.Lead!=null&&!String.Equals(lead,a.Lead,StringComparison.OrdinalIgnoreCase))first=2;
        var evidence=new int[a.Words.Length];
        Action<Phrase,int> set=(p,id)=>{for(int k=p.Start;k<p.Start+p.Count;k++)evidence[k]=id;};
        foreach(var p in verses[0])set(p,first);
        foreach(var p in verses[1])set(p,3-first);
        // A solo reprise needs a pause, a narrower stereo image than the
        // earlier renditions and two consecutive lines voting for one voice.
        for(int i=1;i<rows.Length-1;i++){
            if(a.Words[rows[i].Start].Start-a.Words[rows[i].Start-1].End<3)continue;
            int end=i;double margin=0;
            while(end<rows.Length&&repeats.Contains(keys[end])){
                var prior=Enumerable.Range(0,i).Where(k=>keys[k]==keys[end]).ToArray();
                if(prior.Length<2||prior.Average(k=>width[k])-width[end]<1.2)break;
                double vote=Distance(rows[end].Features,y)-Distance(rows[end].Features,x);
                if(vote*margin<0)break;
                margin+=vote;end++;
            }
            if(end-i>=2&&Math.Abs(margin)>.10*gap*(end-i))
                for(int j=i;j<end;j++)set(rows[j],margin>0?first:3-first);
        }
        return evidence;
    }
    internal int[] VerseRoles;
    internal static SoundParts Analyze(PartAudio audio,Arrangement a,CancellationToken cancel,bool collaboration=false){
        var result=new SoundParts(a.Words.Length);
        cancel.ThrowIfCancellationRequested();
        int[] evidence=null;
        if(!audio.Shared){
            for(int i=0;i<a.Words.Length;i++){
                cancel.ThrowIfCancellationRequested();
                result.Roles[i]=StrongerStem(audio,a.Words[i]);
            }
        }else{
            var phrases=new List<Phrase>();var listener=new Listener();
            foreach(var row in a.Rows()){
                cancel.ThrowIfCancellationRequested();
                var features=listener.Measure(audio,a.Words,row.Offset,row.Offset+row.Count,cancel);
                if(features!=null)phrases.Add(new Phrase{Start=row.Offset,Count=row.Count,Features=features});
            }
            if(collaboration)evidence=VerseEvidence(phrases.Select(p=>new Phrase{Start=p.Start,Count=p.Count,Features=(double[])p.Features.Clone()}).ToList(),a);
            if(Classify(phrases,a,cancel,collaboration)){
                // A repeated lyric is only supporting evidence when both
                // performances sound alike and no clear example disagrees.
                var repeats=phrases.Where(p=>p.Count>=4).GroupBy(p=>String.Join(" ",Enumerable.Range(p.Start,p.Count).Select(i=>SingerCredits.Key(a.Words[i].Text))));
                foreach(var group in repeats){
                    cancel.ThrowIfCancellationRequested();
                    var clear=group.Where(p=>p.Confidence>=.45).ToArray();
                    if(clear.Length<2||clear.Any(p=>p.Group!=clear[0].Group))continue;
                    var typical=Center(clear);
                    foreach(var p in group)if(p.Confidence<.18&&p.Group==clear[0].Group&&Distance(p.Features,typical)<9)p.Confidence=.2;
                }
                foreach(var p in phrases)if(p.Confidence>=.18)
                    for(int i=p.Start;i<p.Start+p.Count;i++)result.Roles[i]=p.Group;
                Refine(phrases,audio,a,listener,result.Roles,cancel);
            }
        }
        if(a.Lead!=null&&a.Words.Any(w=>w.Voice!=null&&!SingerCredits.Shared(w.Voice)&&!String.Equals(w.Voice,a.Lead,StringComparison.OrdinalIgnoreCase))){
            for(int k=0;k<a.Words.Length;k++){
                var w=a.Words[k];if(w.Voice==null)continue;
                if(SingerCredits.Shared(w.Voice)){result.Roles[k]=0;continue;}
                result.Roles[k]=String.Equals(w.Voice,a.Lead,StringComparison.OrdinalIgnoreCase)?1:2;
            }
        }
        result.VerseRoles=evidence;
        if(evidence!=null)for(int i=0;i<evidence.Length;i++){
            var w=a.Words[i];
            if(evidence[i]!=0&&(w.Voice==null||SingerCredits.Shared(w.Voice)))result.Roles[i]=evidence[i];
        }
        if(audio.Shared)ReplyWords.Suggest(a,result.Roles);
        return result;
    }
    internal bool ApplyVerses(Arrangement a){
        if(VerseRoles==null||VerseRoles.Length!=a.Words.Length)return false;
        var responses=ReplyWords.Find(a,true);
        bool changed=false;
        for(int i=0;i<VerseRoles.Length;i++){
            int id=VerseRoles[i];var w=a.Words[i];
            if(responses[i]&&w.Voice==null)id=2;
            if(id==0||w.Manual||w.Cast!=null||w.Voice!=null&&!SingerCredits.Shared(w.Voice))continue;
            if(w.Voice!=null){
                var names=SingerCredits.Names(w.Voice);
                if(names.Length!=2||String.Equals(names[0],names[1],StringComparison.OrdinalIgnoreCase)||!names.Contains(a.Lead,StringComparer.OrdinalIgnoreCase))continue;
                w.Voice=id==1?a.Lead:names.First(v=>!String.Equals(v,a.Lead,StringComparison.OrdinalIgnoreCase));
            }
            w.Role=id==1?PartRole.Me:PartRole.Backing;
            w.Group=id;w.Sound=true;changed=true;
        }
        return changed;
    }
    internal void Apply(Arrangement a){
        Matched=Changed=Protected=0;
        var prior=a.Words.Select(w=>w.Role).ToArray();
        ApplyVerses(a);
        for(int i=0;i<Roles.Length;i++){
            var word=a.Words[i];
            if(word.Manual){Protected++;continue;}
            if(Roles[i]==0)continue;
            Matched++;
            var role=Roles[i]==1?PartRole.Me:PartRole.Backing;
            if(prior[i]!=role)Changed++;word.Role=role;
            if(word.Voice==null&&word.Cast==null)word.Group=Roles[i];
            word.Sound=word.Voice==null;
        }
    }
 }
 internal sealed partial class LiveLyricsPane {
    CancellationTokenSource recognizing;
    void StopRecognition(){
        var job=recognizing;recognizing=null;
        if(job!=null)job.Cancel();
    }
    async void Recognize(){
        if(recognizing!=null){StopRecognition();State();Status("Recognition canceled.");return;}
        if(book==null||inTake||audio==null||loading)return;
        Pause();
        if(lookup!=null){lookup.Cancel();lookup=null;}
        var target=A;var copy=A.Copy();var input=audio;
        var job=recognizing=new CancellationTokenSource();
        State();Status("Listening for different singers on this PC...");
        try{
            bool collaboration=SingerCredits.Names(project.Artist).Length>1||System.Text.RegularExpressions.Regex.IsMatch(project.Title??"",@"(?i)\b(feat|ft)\b");
            var found=await Task.Run(()=>SoundParts.Analyze(input,copy,job.Token,collaboration));
            if(job!=recognizing||!shown||ended||inTake||book==null||target!=A||input!=audio)return;
            found.Apply(copy);
            bool replacing=found.Protected==copy.Words.Length;
            if(replacing){
                // A hand-assigned song still has a useful recognition action.
                // Keep the existing mix unless the singer explicitly accepts.
                int count=0;
                for(int i=0;i<copy.Words.Length;i++){
                    var w=copy.Words[i];
                    if(found.Roles[i]==0||found.Roles[i]==(w.Role==PartRole.Me?1:2))continue;
                    w.Manual=false;count++;
                }
                if(count==0){Status("No clear changes detected. Your choices are unchanged.");return;}
                if(!Dialog("Apply detected parts?","Apply to "+count+" words",panel=>{
                    Caption(panel,"You already assigned every word. The voices and lyric patterns suggest changes to "+count+" words. Keep your current choices with Cancel, or apply the changes and use Undo to restore them.");
                },()=>null)){Status("Kept your manual choices.");return;}
                if(job!=recognizing||book==null||target!=A||input!=audio||inTake||ended)return;
                found.Apply(copy);
            }
            if(found.Matched==0){Status("I couldn't distinguish two singers reliably. Your choices are unchanged.");return;}
            if(found.Changed==0&&copy.Words.Select(w=>w.Group).SequenceEqual(target.Words.Select(w=>w.Group))){Status("The detected parts already match your arrangement. Manual choices are unchanged.");return;}
            Remember();book.Active=copy;RefreshParts();State();
            Status("Updated "+found.Changed+" singer assignments. "+(replacing?"":"Manual choices are unchanged. ")+"Ctrl+Z to undo.");
            Change(true);
        }catch(OperationCanceledException){}
        catch(Exception ex){if(job==recognizing){CrashReports.Log("Recognizing parts",ex);Status("Could not recognize the singers. You can still assign words by hand.");}}
        finally{if(job==recognizing){recognizing=null;State();}job.Dispose();}
    }
 }
}
