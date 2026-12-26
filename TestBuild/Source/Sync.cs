using System;
using System.Linq;
using System.Collections.Generic;

namespace Singlight {
 // The pitch guide is sampled every 20 ms and includes three seconds of
 // video count-in. Real song time always starts at frame 150 of this guide.
 internal static class AutoSync {
    internal static bool Align(Project p){
        if(p==null||p.Pending||p.Lines.Count<4||p.LyricSource=="Editor"||
            p.Lines.Any(l=>l.Check=="Edited"||l.Check=="Restored"))return false;
        var guide=p.Guide();
        if(guide==null||guide.Length<200)return false;
        var starts=new List<int>();int silence=30;
        for(int i=150;i<guide.Length-5;i++){
            if(guide[i]==0){silence++;continue;}
            if(silence>=11){
                int count=0;
                for(int k=0;k<6;k++)if(guide[i+k]!=0)count++;
                if(count>=4)starts.Add(i-150);
            }
            silence=0;
        }
        if(starts.Count<4)return false;
        var beats=new List<int>();
        foreach(var line in p.Lines){
            int at=(int)Math.Round(line.A*50);
            if(beats.Count==0||at-beats.Last()>40)beats.Add(at);
        }
        var offsets=new List<int>();int j=0;
        foreach(int beat in beats){
            while(j<starts.Count&&starts[j]<beat-75)j++;
            for(int k=j;k<starts.Count&&starts[k]<=beat+75;k++)offsets.Add(starts[k]-beat);
        }
        if(offsets.Count<4)return false;
        // Select a unique, consistent offset. Reject ambiguous musical repeats
        // and small differences between a consonant and the first pitched note.
        var votes=new int[151];
        foreach(int d in offsets)for(int k=Math.Max(-75,d-5);k<=Math.Min(75,d+5);k++)
            votes[75+k]+=6-Math.Abs(d-k);
        int best=Array.IndexOf(votes,votes.Max())-75;
        if(Math.Abs(best)<8||votes[75+best]<votes[75]+12)return false;
        for(int i=0;i<votes.Length;i++)if(Math.Abs(i-75-best)>10&&votes[i]>.74*votes[75+best])return false;
        var group=offsets.Where(x=>Math.Abs(x-best)<=5).OrderBy(x=>x).ToArray();
        if(group.Length<Math.Max(4,beats.Count*.32))return false;
        int delta=group[group.Length/2]-2;
        if(Math.Abs(delta)<7)return false;
        try{
            var moved=Timing.Shift(p.Lines,delta*.02,p.Duration);
            p.Lines=moved;
            p.Report="Lyrics synced to the vocals. "+p.Report;return true;
        }catch(ArgumentException){return false;}
    }
 }
 // Local 20 ms energy measurements. These are onset estimates, not a
 // transcription. No pitch or text changes, and no shift of line starts.
 internal static class VocalClock {
    internal static double[] Energy(VoiceRoom.PartAudio track,System.Threading.CancellationToken cancel){
        const int step=VoiceRoom.Audio.Rate/50*2;
        var bins=new double[Math.Min(track.Lead.Length,track.Backing.Length)/step];
        for(int i=0;i<bins.Length;i++){
            if(i%100==0)cancel.ThrowIfCancellationRequested();
            double sum=0;
            for(int k=i*step;k<(i+1)*step;k++){
                double x=track.Lead[k]+track.Backing[k];sum+=x*x;
            }
            bins[i]=Math.Sqrt(sum/step);
        }
        return bins;
    }
    internal static double[] RawLevels(string path,System.Threading.CancellationToken cancel){
        var levels=new List<double>();
        using(var stream=System.IO.File.OpenRead(path)){
            byte[] pcm=new byte[640];
            while(stream.Read(pcm,0,pcm.Length)==pcm.Length){
                if(levels.Count%100==0)cancel.ThrowIfCancellationRequested();
                double sum=0;
                for(int j=0;j<pcm.Length;j+=2){
                    double x=BitConverter.ToInt16(pcm,j)/32768.0;sum+=x*x;
                }
                levels.Add(Math.Sqrt(sum/320));
            }
        }
        return levels.ToArray();
    }
    // A late catalog cue may include the attack of the next line in the
    // previous one. Snap clear entrances first, then estimate individual words.
    internal static void SingerEntries(Project song,double[] e){
        if(song.LyricSource==null||!song.LyricSource.StartsWith("LRCLIB #")||e.Length<50)return;
        Line prior=null;
        foreach(var line in song.Lines){
            if(line.Check=="Synced"&&line.Marks==null){
                int at=(int)Math.Round(50*line.A),lo=Math.Max(12,at-21);
                int hi=Math.Min(e.Length-6,at+24);
                int best=-1;
                for(int j=lo;j<=hi;j++){
                    if(!Boundary(e,j,false)||e[j]<.012||e[j+1]<.012)continue;
                    int quiet=0;
                    for(int k=j-12;k<j;k++)if(e[k]<Math.Max(.009,e[j]*.13))quiet++;
                    if(quiet>=9&&(best<0||Math.Abs(j-at)<Math.Abs(best-at)))best=j;
                }
                if(best>=0){
                    double start=best*.02;
                    if(start<line.B-.45&&(prior==null||start>prior.B||prior.Check=="Synced"&&prior.Marks==null&&start>prior.A+.45)){
                        if(prior!=null&&prior.B>start)prior.B=start;
                        line.A=start;
                    }
                }
            }
            prior=line;
        }
    }
    internal static void Import(Project song,string path,System.Threading.CancellationToken cancel){
        var bins=RawLevels(path,cancel);
        SingerEntries(song,bins);
        foreach(var line in song.Lines){
            if(line.Marks!=null||line.Check=="Edited"||line.Check=="Restored")continue;
            var words=System.Text.RegularExpressions.Regex.Split(line.Text.Trim(),@"\s+");
            double[] times=Estimate(bins,line.A,line.B,words);
            if(times==null)continue;
            // Two sustained responses often have separate attacks. A uniform
            // split in the middle of the rest makes the second fill too early.
            if(words.Length==2&&Lyrics.NonLexical(line.Text)&&times[2]-line.A>1.1){
                int first=(int)Math.Round(line.A*50),end=(int)Math.Round(times[2]*50);
                int entry=-1;
                for(int i=first+15;i<end-12;i++){
                    if(bins[i]<.018||bins[i+1]<.02||bins[i+2]<.02)continue;
                    double after=(bins[i]+bins[i+1]+bins[i+2])/3;
                    if(bins[i-1]>.32*after||bins[i]<.18*after)continue;
                    int quiet=0;
                    for(int j=i-10;j<i;j++)if(bins[j]<Math.Max(.012,after*.18))quiet++;
                    if(quiet<8)continue;
                    if(entry>=0){if(i-entry<5)continue;entry=-1;break;}entry=i;
                }
                if(entry>0)times[1]=entry*.02;
            }
            line.B=times.Last();
            line.Marks=times.Take(words.Length).Select(t=>(t-line.A)/(line.B-line.A)).ToArray();
            line.EstimatedMarks=true;
        }
    }
    // Prefer a clear return of the voice near the proposed boundary. Require
    // quiet on one side and sustained audio on the other to reject clicks.
    static double Attack(double[] e,double guess,double radius,double gate,bool strict,bool requireEntry){
        int near=(int)Math.Round(guess*50),range=(int)(radius*50);
        double best=0,at=guess;
        for(int i=Math.Max(5,near-range);i<=Math.Min(e.Length-5,near+range);i++){
            double before=(e[i-1]+e[i-2]+e[i-3])/3;
            double after=(e[i]+e[i+1]+e[i+2]+e[i+3])/4;
            if(after<gate*2||before>after*(strict?.17:.48))continue;
            if(strict&&(before>gate||e[i-4]>gate||e[i-5]>gate||e[i+3]<gate))continue;
            bool entry=strict&&Boundary(e,i,false);
            if(requireEntry&&!entry)continue;
            double fit=(entry?.08:0)+(1-before/after)*(.6+.4*Math.Min(1,after/(gate*4)))-.49*Math.Abs(near-i)/Math.Max(1,range);
            if(fit>best){best=fit;at=i*.02;}
        }
        return at;
    }
    // Use the same sustained-attack test for the visible guides and word
    // calibration. A release is an attack in the reversed envelope.
    internal static bool Boundary(double[] e,int i,bool release){
        if(i<5||i>e.Length-5)return false;
        int d=release?-1:1,at=release?i-1:i;
        double before=(e[at-d]+e[at-2*d]+e[at-3*d])/3;
        double after=(e[at]+e[at+d]+e[at+2*d]+e[at+3*d])/4;
        return after>=.007&&before<=.17*after&&e[at]>=.22*after&&
            e[at+3*d]>=.15*after&&e[at-d]<e[at]*.65;
    }
    internal static double[] Estimate(double[] e,double start,double end,string[] words,double[] known=null){
        int n=words.Length,lo=(int)Math.Round(start*50),hi=Math.Min(e.Length,(int)Math.Round(end*50));
        if(n<2||lo<0||hi-lo<Math.Max(20,n*6)||hi-lo>1500)return null;
        var sorted=new double[hi-lo];Array.Copy(e,lo,sorted,0,sorted.Length);Array.Sort(sorted);
        double high=sorted[sorted.Length*9/10],gate=Math.Max(.002,high*.15);
        // A short gap between sustained words can occupy less than 10% of
        // a line. Keep the broad low-contrast guard for estimated lyrics.
        // For known times accept only nearby, sustained vocal entries.
        bool dense=sorted[sorted.Length/10]>high*.68;
        if(high<.009||dense&&known==null)return null;
        // Require a sustained foreground voice. Reverberation and the start
        // of the following line can otherwise stretch every word in this one.
        double tailGate=high*.28;
        int tail=hi-2;
        while(tail>lo+3&&(e[tail-1]<tailGate||e[tail-2]<tailGate||e[tail-3]<tailGate))tail--;
        if(known==null&&hi-tail>=16&&tail-lo>=Math.Max(n*7,(hi-lo)*.42)){
            // A sustained soft closing syllable is still singing.
            int soft=0;
            for(int i=tail;i<hi-2;i++)if(e[i]>=high*.18)soft++;
            if(soft<(hi-tail)*.32)end=Math.Min(end,tail*.02+.10);
        }
        var times=new double[n+1];times[0]=start;times[n]=end;
        // Count base letters only. Niqqud, vowel signs and punctuation do not
        // add sung syllables. Leave room for the often sustained final word.
        var weight=words.Select(t=>Math.Sqrt(Math.Max(2,t.Count(Char.IsLetterOrDigit)))).ToArray();
        weight[n-1]*=1.28;
        double total=weight.Sum(),sum=0;
        // Only replace the initial guess. Keep measured timestamps intact,
        // and let actual vocal attacks refine the blended estimate below.
        var learned=known==null?WordSpacing.Estimate(words,end-start):null;
        if(learned!=null){
            double scale=total/learned.Sum();
            double blend=WordSpacing.Blend(end-start,n);
            for(int k=0;k<n;k++)weight[k]=(1-blend)*weight[k]+blend*scale*learned[k];
        }
        for(int j=1;j<n;j++){
            sum+=weight[j-1];
            double guess=known==null?start+(end-start)*sum/total:known[j];
            double next=known==null?start+(end-start)*(sum+weight[j])/total:j==n-1?end:known[j+1];
            double range=Math.Min(known==null?.32:.17,.43*Math.Min(guess-times[j-1],next-guess));
            double t=range>=.04?Attack(e,guess,range,gate,known!=null,dense):guess;
            if(t-times[j-1]<.075||end-t<.075)return null;
            times[j]=t;
        }
        return times;
    }
    internal static int Calibrate(VoiceRoom.Arrangement copy,Project song,VoiceRoom.PartAudio track,System.Threading.CancellationToken cancel,System.Action<string> progress=null){
        if(song.LyricSource=="Editor")return 0;
        var baseline=VoiceRoom.Arrangement.Create(song);
        var locked=song.Lines.Where(l=>l.Check=="Edited"||l.Check=="Restored"||l.Check=="Publisher").Select(l=>l.A).ToArray();
        var words=copy.Words;
        var original=baseline.Words.ToLookup(w=>w.Row);
        var levels=Energy(track,cancel);
        var phrases=new Dictionary<double,Line>();
        var peaks=VocalAlignment.ForTrack(song,track,cancel,progress,levels,phrases);
        int count=locked.Length==0&&song.LyricSource!="Imported LRC"?VoiceRoom.ChorusTiming.Repair(copy,baseline,track,cancel):0;
        foreach(var row in words.GroupBy(w=>w.Row)){
            cancel.ThrowIfCancellationRequested();
            var part=row.ToArray();var src=original[row.Key].ToArray();
            if(src.Length!=part.Length||locked.Any(t=>Math.Abs(t-part[0].Start)<.002)||part.Where((w,j)=>w.TimingEdited||w.TextEdited||w.Text!=src[j].Text||
                Math.Abs(w.Start-src[j].Start)>.001||Math.Abs(w.End-src[j].End)>.001).Any())continue;
            bool estimated=part.All(w=>w.Estimate);
            if(!estimated&&song.LyricSource=="Imported LRC")continue;
            Line phrase;
            if(estimated&&phrases.TryGetValue(src[0].Start,out phrase)&&Timing.Valid(phrase,part.Length)){
                double span=phrase.B-phrase.A;
                bool moved=false;
                for(int j=0;j<part.Length;j++){
                    double start=phrase.A+span*phrase.Marks[j];
                    double end=j+1<part.Length?phrase.A+span*phrase.Marks[j+1]:phrase.B;
                    if(phrase.Releases!=null&&phrase.Releases.Length==part.Length){
                        double release=phrase.A+span*phrase.Releases[j];
                        if(release>start&&release<end)end=release;
                    }
                    if(Math.Abs(start-part[j].Start)>.001||Math.Abs(end-part[j].End)>.001)moved=true;
                    part[j].Start=start;part[j].End=end;
                }
                if(moved)count++;
                continue;
            }
            var text=part.Select(w=>w.Text).ToArray();
            var known=part.Select(w=>w.Start).Concat(new[]{part.Last().End}).ToArray();
            bool grid=VocalAlignment.Grid(known)&&song.Lines.Any(l=>l.Check=="Review"&&Math.Abs(l.A-known[0])<.002);
            var recovered=grid?VocalAlignment.Recover(levels,peaks,text,known):null;
            var times=recovered??Estimate(levels,part[0].Start,part.Last().End,text,estimated?null:known)??known;
            double[] ends;
            VocalAlignment.Refine(levels,recovered==null?peaks:null,text,times,estimated,out ends);
            for(int j=0;j<part.Length-1;j++)
                if(part[j].End<part[j+1].Start-.001&&part[j].End>times[j]+.05)
                    ends[j]=Math.Min(ends[j],part[j].End);
            if(!part.Where((w,j)=>Math.Abs(w.Start-times[j])>=.035||Math.Abs(w.End-ends[j])>=.035).Any())continue;
            for(int j=0;j<part.Length;j++){part[j].Start=times[j];part[j].End=ends[j];if(recovered!=null)part[j].Estimate=true;}
            count++;
        }
        return count;
    }
 }
}
