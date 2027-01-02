using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.IO;

namespace VoiceRoom {
 // Raw session audio is independent of both the mixed result and exports.
 internal sealed class KeptVocal : IDisposable {
    internal readonly List<VocalEdit> Repairs=new List<VocalEdit>();
    internal string Stored,Snapshot;
    internal int StoredLength,From=-1,To=-1;
    internal bool SaveFailed,Crop;
    internal float[] Raw;
    internal bool Recorded,Stitched,PunchClip;
    internal int CleanedFrom,BoostedFrom;
    internal TakeComp.Lane Analysis;
    WeakReference checkedAgainst;
    internal PlaybackCheck Leakage;
    bool inspectedWithSpeakers;
    internal void Inspect(PlaybackCheck.Reference reference,bool speakers=false){
        if(reference==null||!Recorded)return;
        if(checkedAgainst!=null&&checkedAgainst.Target==reference&&inspectedWithSpeakers==speakers)return;
        // Compare on the capture clock. Editing a take's sync must never
        // change which mic samples were recorded from the monitor.
        Leakage=PlaybackCheck.Scan(Raw??Read(0,Length),Start-Latency,reference,speakers);
        inspectedWithSpeakers=speakers;
        checkedAgainst=new WeakReference(reference);
    }
    internal bool Blocked(int from,int to){
        return Leakage!=null&&Leakage.Overlaps(from-Origin,to-Origin);
    }
    FileStream cache;
    internal int Length{get{return Raw!=null?Raw.Length:Stored!=null?StoredLength:(int)(cache.Length/4);}}
    internal bool Park(){
        if(Stored!=null||cache!=null){Raw=null;return true;}
        FileStream temp=null;
        try{
            temp=new FileStream(Path.Combine(Path.GetTempPath(),Path.GetRandomFileName()),
                FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,FileOptions.DeleteOnClose);
            var block=new byte[65536];
            for(int i=0;i<Raw.Length;){
                int n=Math.Min(Raw.Length-i,block.Length/4);
                Buffer.BlockCopy(Raw,i*4,block,0,n*4);
                temp.Write(block,0,n*4);i+=n;
            }
            temp.Flush();cache=temp;temp=null;Raw=null;return true;
        }catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
        finally{if(temp!=null)temp.Dispose();}
    }
    internal float[] Read(int start,int count){
        if(Stored!=null)return ProjectTakes.Read(this,start,count);
        var samples=new float[count];
        var block=new byte[65536];
        cache.Position=start*4L;
        for(int offset=0;offset<count*4;){
            int n=cache.Read(block,0,Math.Min(block.Length,count*4-offset));
            if(n==0)throw new EndOfStreamException();
            Buffer.BlockCopy(block,0,samples,offset,n);offset+=n;
        }
        return samples;
    }
    internal float[] Load(){return Raw??(Raw=Read(0,Length));}
    WeakReference shifted;
    int shiftedKey;
    internal float[] ForKey(int key){
        var raw=Load();
        if(key==Key)return raw;
        var cached=shifted==null?null:shifted.Target as float[];
        if(shiftedKey==key&&cached!=null)return cached;
        string temp=null;
        try{
            string path=Stored==null?null:Stored+".wav";
            if(path==null){
                temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".wav");
                Audio.Save(temp,raw,1);path=temp;
            }
            var samples=Audio.Decode(path,false,false,0,0,key-Key);
            if(Math.Abs(samples.Length-raw.Length)>Audio.Rate/5)
                throw new InvalidDataException("The shifted take did not keep its original duration.");
            if(samples.Length!=raw.Length)Array.Resize(ref samples,raw.Length);
            shiftedKey=key;shifted=new WeakReference(samples);
            return samples;
        }finally{if(temp!=null)Singlight.SafeFiles.Discard(temp);}
    }
    public void Dispose(){if(cache!=null)cache.Dispose();cache=null;Raw=null;Analysis=null;}
    internal string File;
    internal int Key,Start,Latency,Correction,Number;
    internal string CustomName;
    internal string DefaultName{get{return (PunchClip?"Punch clip ":Recorded?"Take ":"Import ")+Number+(Stitched?" · Punch-in":BoostedFrom>0?" · Processed":CleanedFrom>0?" · Clean":"");}}
    internal string DisplayName{get{return String.IsNullOrWhiteSpace(CustomName)?DefaultName:CustomName;}}
    internal void Rename(string value){
        string prior=CustomName;
        string label=value.Trim();
        CustomName=label.Length==0||label==DefaultName?null:label;
        try{if(Stored!=null)ProjectTakes.Update(this);}
        catch{CustomName=prior;throw;}
    }
    internal int Origin{get{return Start-Latency+Correction;}}
 }
 // One correction on the song clock. All bounds are exclusive at the right.
 // Both inputs are dry microphone samples, never headphone or mix audio.
 internal sealed class PunchSession {
    const int R=Audio.Rate,Step=R/100;
    internal readonly int Start,End,Origin;
    internal readonly bool Selection;
    readonly float[] original;
    internal PunchSession(float[] input,int origin,int start,int end,bool selection){
        original=input;Origin=origin;Start=start;End=end;Selection=selection;
    }
    internal int Cue{get{return Math.Max(0,Start-2*R);}}
    internal sealed class Join {
        internal int Origin,From,To;
        internal float[] Samples;
    }
    // Ignore short clicks and room noise when locating a pickup or release.
    static int Edge(double[] levels,double gate,bool reverse){
        int count=0;
        for(int i=0;i<levels.Length;i++){
            int k=reverse?levels.Length-1-i:i;
            count=levels[k]>=gate?count+1:0;
            if(count==4)return reverse?k+4:k-3;
        }
        return -1;
    }
    static double Level(float[] samples,int from,int to){
        from=Math.Max(0,from);to=Math.Min(samples.Length,to);
        var levels=new List<double>();
        for(int i=from;i+4*Step<=to;i+=4*Step){
            double sum=0;
            for(int j=i;j<i+4*Step;j+=4)sum+=samples[j]*samples[j];
            if(sum>.000009*Step)levels.Add(Math.Sqrt(sum/Step));
        }
        if(levels.Count<3)return 0;
        levels.Sort();return levels[levels.Count*2/3];
    }
    // A failed voice test must not lose the actual correction. Keep only
    // captured audio inside the punch range, never the count-in or overrun.
    internal KeptVocal Clip(float[] patch,int patchOrigin){
        int a=Math.Max(Start,patchOrigin),b=Math.Min(End,patchOrigin+patch.Length);
        if(b<=a)return null;
        int offset=a-patchOrigin;
        int i=offset;
        while(i<b-patchOrigin&&patch[i]==patch[offset])i++;
        if(i==b-patchOrigin)return null;
        // Stored take indexes require at least 8000 frames. Pad only at the end.
        var samples=new float[Math.Max(8000,b-a)];
        Array.Copy(patch,offset,samples,0,b-a);
        return new KeptVocal{Raw=samples,Start=a,Recorded=true,PunchClip=true};
    }
    internal Join Stitch(float[] patch,int patchOrigin){
        int a=Math.Max(Start,patchOrigin),b=Math.Min(End,patchOrigin+patch.Length);
        if(b-a<8*Step)return null;
        var levels=new double[(b-a)/Step];
        double top=0;
        for(int k=0;k<levels.Length;k++){
            int off=a-patchOrigin+k*Step;
            double power=0,dc=0;
            for(int j=0;j<Step;j++){
                double v=patch[off+j];power+=v*v;dc+=v;
            }
            levels[k]=Math.Sqrt(Math.Max(0,power/Step-dc*dc/(Step*Step)));
            top=Math.Max(top,levels[k]);
        }
        double gate=Math.Max(.0015,Math.Min(.005,.09*top));
        // If a lead-in is available, require a rise above its quieter moments.
        int count=Math.Min(150,(a-patchOrigin)/Step);
        if(count>=20){
            var room=new double[count];
            for(int k=0;k<count;k++){
                int off=a-patchOrigin-(k+1)*Step;
                for(int j=0;j<Step;j++)room[k]+=patch[off+j]*patch[off+j];
            }
            Array.Sort(room);
            // For quiet microphones use the measured lead-in floor instead
            // of rejecting every phrase below the fixed voice threshold.
            double floor=Math.Sqrt(room[count/5]/Step);
            if(top<.003&&top>4*floor)gate=Math.Max(.00025,.14*top);
            gate=Math.Max(gate,Math.Min(.012,2.5*floor));
        }
        int first=Edge(levels,gate,false),last=Edge(levels,gate,true);
        if(first<0||last-first<6)return null;
        if(!Selection){
            // Leave the old vocal in place while the singer waits or reaches for Stop.
            b=Math.Min(b,a+(last+16)*Step);
            a+=Math.Max(0,first-10)*Step;
        }
        int origin=Math.Min(Origin,a),length=Math.Max(Origin+original.Length,b)-origin;
        if(length>Audio.MaxSeconds*R)throw new InvalidOperationException("This correction would exceed the recording length limit.");
        double before=Level(original,a-Origin-R,b-Origin+R);
        double after=Level(patch,a-patchOrigin,b-patchOrigin);
        double gain=before>0&&after>0?Math.Max(.71,Math.Min(1.41,before/after)):1;
        var result=new float[length];
        Array.Copy(original,0,result,Origin-origin,original.Length);
        int fade=Math.Min(35*R/1000,(b-a)/4);
        for(int i=a;i<b;i++){
            double t=Math.Min(1,Math.Min(i-a,b-1-i)/(double)fade);
            double amount=t*t*(3-2*t);
            double sample=Math.Max(-1,Math.Min(1,gain*patch[i-patchOrigin]));
            result[i-origin]=(float)(result[i-origin]*(1-amount)+sample*amount);
        }
        return new Join{Samples=result,Origin=origin,From=a,To=b};
    }
 }
 internal static class TakeComp {
    const int Rate=48000,Hop=960;
    internal sealed class Selection {internal float[] Samples;internal int Replaced,Checked;}
    internal sealed class Lane {
        internal KeptVocal Take;
        internal double[] Rms,Note,Clip,Peak;
        internal double Average;
        internal Lane(KeptVocal take,float[] samples=null){
            Take=take;var x=samples??take.Raw??take.Read(0,take.Length);
            int n=x.Length/Hop;
            Rms=new double[n];Note=new double[n];Clip=new double[n];Peak=new double[n];
            var down=new float[x.Length/6];
            for(int j=0;j<down.Length;j++){
                double sum=0;
                for(int z=0;z<6;z++)sum+=x[j*6+z];
                down[j]=(float)(sum/6);
            }
            double[] corr=new double[114];
            for(int j=0;j<n;j++){
                double p=0;
                for(int i=j*Hop;i<(j+1)*Hop;i++){
                    double v=x[i];p+=v*v;Peak[j]=Math.Max(Peak[j],Math.Abs(v));if(Math.Abs(v)>.995)Clip[j]++;
                }
                Rms[j]=Math.Sqrt(p/Hop);
                if(Rms[j]<.002)continue;
                double hz=Pitch.Detect(down,j*160+80,corr);
                if(hz>0)Note[j]=69+12*Math.Log(hz/440,2);
            }
            var loud=Rms.Where(p=>p>.003).OrderBy(p=>p).ToArray();
            Average=loud.Length==0?.02:loud[loud.Length*2/3];
        }
        // Evaluate only the captured passage. Rests and the other singer's
        // lines do not count as missed notes. Allow singing in another octave.
        internal double Rating(byte[] melody,int origin,int from,int to){
            int begin=Math.Max(0,from)/Hop,end=to>from&&to>0?Math.Min(Note.Length,to/Hop):Note.Length;
            int voiced=0,matched=0,clipped=0,stable=0,overlap=0,close=0;
            double pitch=0,steady=0;
            bool guided=melody!=null&&melody.Length>0;
            for(int i=begin;i<end;i++){
                if(Note[i]==0||Rms[i]<Math.Max(.002,Average*.12))continue;
                voiced++;
                if(Clip[i]>0)clipped++;
                if(i>begin&&i+1<end&&Note[i-1]>0&&Note[i+1]>0&&Math.Abs(Note[i-1]-Note[i+1])<=1.5){
                    stable++;
                    // A smooth bend or vibrato has small local curvature.
                    double bend=Math.Abs(Note[i]-(Note[i-1]+Note[i+1])*.5);
                    steady+=Math.Exp(-Math.Max(0,bend-.15)*2);
                }
                if(!guided)continue;
                int j=i+(int)Math.Round(origin/(double)Hop);
                if(j<2||j+2>=melody.Length||melody[j]==0)continue;
                overlap++;
                // Avoid grading consonants and transitions in the reference.
                if(Math.Abs(melody[j-2]-melody[j])>3||Math.Abs(melody[j+2]-melody[j])>3||
                    melody[j-2]==0||melody[j+2]==0)continue;
                double d=Math.Abs(Math.IEEERemainder(Note[i]-(28+melody[j]*.25),12));
                // The guide resolves quarter semitones. Allow one step for
                // quantization and differences between pitch detectors.
                if(d<=.5)close++;
                d=Math.Max(0,d-.25);
                pitch+=1/(1+d*d);
                matched++;
            }
            if(voiced<80||stable<45||guided&&matched<45)return 0;
            double quality=steady/stable;
            if(guided)quality=.25*quality+.45*pitch/matched+.30*Math.Min(1,overlap/(voiced*.85));
            // When the vocal closely tracks the guide, its own ornamentation
            // is part of the performance. Do not penalize it again as wobble.
            if(guided&&pitch>=.99*matched&&close>=.97*matched&&overlap>=.85*voiced&&matched>=.4*overlap)quality=1;
            quality-=Math.Min(.25,2.0*clipped/voiced);
            return Math.Max(1,Math.Min(10,Math.Round(10*quality,1)));
        }
        // A late or missing first syllable barely moves a whole-line average.
        // Count real voiced frames at the pickup separately. A tap cannot win it.
        internal double Pickup(int first,int end,byte[] guide){
            int expected=0,covered=0,voiced=0;
            for(int t=first;t<Math.Min(end,first+14*Hop);t+=Hop){
                int j=(t-Take.Origin)/Hop;
                if(t<Take.Origin||j>=Note.Length)return 0;
                bool singing=Note[j]>0&&Rms[j]>=Math.Max(.002,Average*.10)&&Clip[j]==0;
                if(singing)voiced++;
                if(guide==null||t<0||t/Hop>=guide.Length||guide[t/Hop]==0)continue;
                expected++;
                if(singing)covered++;
            }
            // Tolerate unvoiced consonants and short errors in the guide.
            if(expected<4)return 0;
            return .20*Math.Min(1,(covered+.25*voiced)/Math.Max(3,expected*.6));
        }
        internal double Boundary(int frame,int keep){
            int k=(frame-Take.Origin)/Hop;
            double peak=0;
            for(int i=Math.Max(0,k-1);i<=k+1&&i<Rms.Length;i++)
                peak=Math.Max(peak,Rms[i]/Average+(Note[i]>0?1:0));
            // Leave space for the breath and keep isolated taps away from the splice.
            for(int i=Math.Max(0,k-(keep<0?10:1));i<=k+(keep>0?10:1)&&i<Rms.Length;i++)
                if(Peak[i]>Math.Max(Average*.25,5*Rms[i]))peak+=.15;
            return peak;
        }
        internal double Score(int first,int end,byte[] guide){
            double total=0,penalty=0;
            int count=0,active=0;
            for(int t=first;t<end;t+=Hop){
                int i=(t-Take.Origin)/Hop;
                if(t<Take.Origin||i>=Rms.Length)return -10;
                count++;
                bool expected=t>=0&&guide!=null&&t/Hop<guide.Length&&guide[t/Hop]>0;
                if(Rms[i]<Math.Max(.002,Average*.09)){
                    if(expected)penalty+=.7;
                    continue;
                }
                active++;
                total+=.48;
                if(Note[i]!=0){
                    total+=.28;
                    if(expected){
                        double d=Note[i]-(28+guide[t/Hop]*.25);
                        d-=12*Math.Round(d/12);
                        total+=.64*Math.Max(-.65,1-Math.Abs(d)*.74);
                    }
                }else if(expected)penalty+=.13;
                penalty+=Math.Min(1.3,Clip[i]*.09);
                if(Rms[i]>Average*3)penalty+=.08;
            }
            return active<Math.Max(3,count/6)?-5:(total-penalty)/Math.Max(1,count);
        }
    }
    // Put the entire crossfade in the quietest shared part of the gap.
    // The midpoint belongs to neither neighbour, even on a duet handoff.
    static int Edge(Lane a,Lane b,int cue,int room,int direction){
        int limit=Math.Min(room,28*Hop),offset=limit;
        double best=double.MaxValue;
        for(int d=3*Hop;d<=limit;d+=Hop){
            int frame=cue+direction*(d-Hop);
            double cost=Math.Max(a.Boundary(frame,direction),b.Boundary(frame,-direction));
            cost+=.12*Math.Abs(d-24*Hop)/(24*Hop);
            if(cost<best){best=cost;offset=d;}
        }
        return cue+direction*offset;
    }
    internal static Selection Combine(KeptVocal current,IEnumerable<KeptVocal> prior,Arrangement arrangement,byte[] guide,PlaybackCheck.Reference reference=null,bool speakers=false){
        current.Inspect(reference,speakers);
        var pool=prior.Where(p=>p.Raw!=current.Raw&&p.Key==current.Key&&String.Equals(p.File,current.File,StringComparison.OrdinalIgnoreCase)).Select(p=>p.Analysis??(p.Analysis=new Lane(p))).ToList();
        var baseline=current.Analysis??(current.Analysis=new Lane(current));
        var answer=new Selection{Samples=current.Leakage!=null&&current.Leakage.Found?
            current.Leakage.Protect(current.Raw):(float[])current.Raw.Clone()};
        var words=arrangement.Words;
        for(int i=0;i<words.Length;){
            int first=i++;
            if(Arrangement.RoleFor(words[first].Role)!=PartRole.Me)continue;
            // Never cut an uninterrupted word. Prefer silence or a line boundary.
            while(i<words.Length&&Arrangement.RoleFor(words[i].Role)==PartRole.Me&&
                  words[i].Start-words[i-1].End<.33&&(!arrangement.StartsLine(i)||words[i].Start-words[i-1].End<.085))i++;
            int a=(int)Math.Round(words[first].Start*Rate),b=(int)Math.Round(words[i-1].End*Rate);
            if(b-a<Hop*6||a<current.Origin||b>current.Origin+current.Raw.Length)continue;
            int left=first==0?28*Hop:Math.Max(0,(a-(int)Math.Round(words[first-1].End*Rate))/2);
            int right=i==words.Length?28*Hop:Math.Max(0,((int)Math.Round(words[i].Start*Rate)-b)/2);
            bool pickup=left>=8*Hop;
            var best=baseline;
            double score=current.Blocked(a,b)?-10:baseline.Score(a,b,guide)+.085+(pickup?baseline.Pickup(a,b,guide):0);
            int from=a,to=b;
            foreach(var item in pool){
                var take=item.Take;
                int start=Math.Max(current.Origin,take.Origin+Math.Max(0,take.From));
                int stop=Math.Min(current.Origin+current.Length,take.Origin+(take.To>take.From?take.To:take.Length));
                if(a-start<Math.Min(left,3*Hop)||stop-b<Math.Min(right,3*Hop))continue;
                double quality=item.Score(a,b,guide);
                if(quality<=.16)continue;
                if(pickup)quality+=item.Pickup(a,b,guide);
                if(quality<=score)continue;
                int begin=Edge(baseline,item,a,Math.Min(left,a-start),-1);
                int finish=Edge(baseline,item,b,Math.Min(right,stop-b),1);
                take.Inspect(reference,speakers);
                if(take.Blocked(begin,finish))continue;
                // Do not move a repair made on the current performance to a different voice.
                if(current.Repairs.Any(e=>current.Origin+e.Start<finish&&current.Origin+e.End>begin))continue;
                from=begin;to=finish;score=quality;best=item;
            }
            answer.Checked++;
            if(best==baseline)continue;
            double gain=Math.Max(.72,Math.Min(1.38,baseline.Average/best.Average));
            int fade=Math.Min(1680,(to-from)/4);
            int offset=from-best.Take.Origin;
            var samples=best.Take.Raw;
            if(best.Take.Repairs.Any(e=>e.Start<offset+to-from&&e.End>offset)){
                // Read a private copy only when a donor edit intersects this phrase.
                samples=samples==null?best.Take.Read(0,best.Take.Length):(float[])samples.Clone();
                foreach(var edit in best.Take.Repairs)edit.Apply(samples);
            }else if(samples==null){samples=best.Take.Read(offset,to-from);offset=0;}
            for(int t=from;t<to;t++){
                int j=t-current.Origin;
                double u=Math.Min(1,Math.Min(t-from,to-1-t)/(double)fade);
                u=u*u*(3-2*u);
                double sample=samples[offset+t-from]*gain;
                answer.Samples[j]=(float)(answer.Samples[j]*(1-u)+Math.Max(-1,Math.Min(1,sample))*u);
            }
            answer.Replaced++;
        }
        return answer;
    }
 }
 internal partial class Studio {
    const long SessionSamples=64000000L;
    readonly List<KeptVocal> keeps=new List<KeptVocal>();
    KeptVocal activeTake;
    float[] composite;
    // Comparing may find that this take already wins every phrase.
    bool bestUnchanged;
    bool BestActive{get{return composite!=null||bestUnchanged;}}
    float[] protectedSource;
    float[] RenderInput{get{return RepairedInput(composite??protectedSource??source);}}
    async Task ProtectMicrophone(){
        var take=activeTake;
        if(recordParts==null||take==null||!take.Recorded||take.Raw==null||protectedSource!=null)return;
        var audio=recordParts.Audio;var audible=source;
        if(audio==null)return;
        var clean=await Task.Run(()=>{
            take.Inspect(audio.PlaybackReference(take.Key),recordingWithSpeakers);
            return take.Leakage==null?audible:take.Leakage.Protect(audible);
        });
        if(activeTake==take&&source==audible)protectedSource=clean;
    }
    string PlaybackNotice{
        get{
            var t=activeTake;
            if(recordingWithSpeakers||!Have||Recording||t==null||t.Leakage==null||!t.Leakage.Found)return null;
            var at=Math.Max(0,t.Origin+t.Leakage.Ranges.First().From);
            return "Playback detected in "+t.DisplayName+" near "+Time(at/(double)Hz)+
                ". Excluded from the mix. Check Best take or punch in with headphones. Original is unchanged.";
        }
    }
    string TakeSong {
        get {
            if(!HasTrack)return "";
            if(recordParts!=null)return "live:"+recordParts.File;
            return songProject!=null?"project:"+songProject.PathFor("Song.singlight"):"track:"+backingPath;
        }
    }
    string TakeDirectory{
        get{return !HasTrack||songProject==null||String.IsNullOrEmpty(songProject.Folder)?null:
            Path.Combine(songProject.Folder,"Takes");}
    }
    bool TakeSaved{get{return activeTake!=null&&activeTake.Stored!=null&&!activeTake.SaveFailed;}}
    string TakeNotice{get{return TakeSaved?"Take saved in project. Ctrl + S exports the selected audio.":
        activeTake!=null&&activeTake.SaveFailed?"Auto-save failed. Export your audio before closing.":"Press Ctrl + S to keep this version after closing.";}}
    async Task ReadProjectTakes(){
        var dir=TakeDirectory;var file=TakeSong;
        if(dir==null)return;
        try{
            int skipped=0;
            var found=await Task.Run(()=>ProjectTakes.Find(dir,file,out skipped));
            if(!String.Equals(file,TakeSong,StringComparison.OrdinalIgnoreCase))return;
            var known=new HashSet<string>(keeps.Select(t=>t.Stored),StringComparer.OrdinalIgnoreCase);
            foreach(var item in found)if(known.Add(item.Stored))keeps.Add(item);
            if(skipped>0)Say("Could not open "+skipped+" saved take(s). Check the project’s Takes folder.");
        }catch(Exception ex){Say("Could not read project takes. "+ex.Message);}
    }
    void StoreEdits(){
        var take=activeTake;
        if(take==null||take.Stored==null)return;
        take.From=cutIn;take.To=cutOut;take.Crop=trimMusic;
        if(takeShift.HasValue)take.Correction=takeShift.Value*48;
        try{ProjectTakes.Update(take);take.SaveFailed=false;}
        catch(Exception ex){
            if(!take.SaveFailed)MessageBox.Show(Win,"The recording is still saved, but the latest edits could not be stored. Export your audio before closing.\n\n"+ex.Message,"Take edits",MessageBoxButton.OK,MessageBoxImage.Warning);
            take.SaveFailed=true;
        }
    }
    IEnumerable<KeptVocal> SongTakes(){
        string file=TakeSong;
        return keeps.Where(t=>String.Equals(t.File,file,StringComparison.OrdinalIgnoreCase));
    }
    // Comparisons and bulk removal stay scoped to the current singing key.
    IEnumerable<KeptVocal> AvailableTakes(){
        int key=HasTrack?sessionKey:0;
        return SongTakes().Where(t=>t.Key==key);
    }
    void RememberTake(KeptVocal restored,bool recorded){
        activeTake=restored;
        if(restored!=null)return;
        activeTake=new KeptVocal{Raw=source,File=TakeSong,Key=HasTrack?sessionKey:0,
            Start=takeStart,Latency=takeDelay,Recorded=recorded};
        activeTake.Number=SongTakes().Select(t=>t.Number).DefaultIfEmpty(0).Max()+1;keeps.Add(activeTake);
    }
    void EndTakeSession(){
        foreach(var take in keeps)take.Dispose();
        keeps.Clear();activeTake=null;protectedSource=null;composite=null;source=null;result=null;
    }
    // Reload older takes from project WAVs or a temporary solo recording cache.
    static void LimitTakeMemory(KeptVocal[] takes,KeptVocal current,long budget){
        long used=takes.Sum(t=>t.Raw==null?0L:t.Raw.Length);
        foreach(var take in takes){
            if(used<=budget)break;
            if(take==current||take.Raw==null)continue;
            int size=take.Length;
            if(take.Park())used-=size;
        }
    }
    int shownKey;
    KeptVocal[] shownTakes=new KeptVocal[0];
    KeptVocal highlighted;
    TextBlock playingMark;
    readonly Dictionary<KeptVocal,TextBlock> takeRatings=new Dictionary<KeptVocal,TextBlock>();
    bool ratingInProgress;
    async void RateTakes(){
        if(ratingInProgress)return;
        ratingInProgress=true;
        try{
            while(!Locked&&OnRecord){
                var item=shownTakes.FirstOrDefault(t=>t.Recorded&&t.Analysis==null&&
                    (t.Raw!=null||t.Stored!=null)&&takeRatings[t].Tag==null);
                if(item==null)break;
                var label=takeRatings[item];
                label.Tag=true;
                // Keep disk reads and pitch detection off the dispatcher. Use
                // the same unprocessed analysis as Best take, one take at a time.
                var raw=item.Raw;int length=item.Length;
                TakeComp.Lane lane;
                try{lane=await Task.Run(()=>new TakeComp.Lane(item,raw??ProjectTakes.Read(item,0,length)));}
                catch(InvalidDataException){continue;}
                catch(IOException){continue;}
                catch(UnauthorizedAccessException){continue;}
                if(!keeps.Contains(item))continue;
                if(item.Analysis==null)item.Analysis=lane;
                if(takeRatings.TryGetValue(item,out label))ShowRating(item,label);
            }
        }finally{ratingInProgress=false;}
    }
    void ShowRating(KeptVocal item,TextBlock label){
        if(item.Analysis==null)return;
        var recordedGuide=item.Key==sessionKey||guide==null?guide:SongKey.Guide(originalGuide,item.Key);
        double value=item.Analysis.Rating(recordedGuide,item.Origin,item.From,item.To);
        label.Text=value==0?"":value.ToString("0.#")+"/10";
        label.ToolTip=value==0?null:guide!=null&&guide.Length>0?
            "Estimated from pitch, timing, steadiness and clipping in this take’s recorded key.":
            "Estimated from pitch steadiness and clipping. No melody guide available.";
    }
    void RefreshComp(bool idle){
        var button=Get<CheckBox>("BestTake");
        button.Visibility=!Recording&&(composite!=null||CanCompare())?Visibility.Visible:Visibility.Collapsed;
        if(idle)button.IsChecked=BestActive;
        button.IsEnabled=idle&&!ToolsOpen;
        var rows=Get<StackPanel>("TakeRows");
        var items=SongTakes().Reverse().ToArray();
        var current=composite==null?activeTake:null;
        rows.IsEnabled=idle&&!ToolsOpen;
        Btn("ClearTakes").Visibility=cleaningTake==null?Visibility.Visible:Visibility.Collapsed;
        Btn("ClearTakes").IsEnabled=rows.IsEnabled&&items.Any(t=>t.Key==sessionKey)&&cleaningTake==null;
        Btn("CancelCleanup").Visibility=cleaningTake==null?Visibility.Collapsed:Visibility.Visible;
        Btn("CancelCleanup").IsEnabled=cleaningTake!=null&&!cleaningTake.IsCancellationRequested;
        Label("TakeHeader").Text=items.Length==0?"Takes":"Takes ("+items.Length+")";
        Label("NoTakes").Visibility=items.Length==0?Visibility.Visible:Visibility.Collapsed;
        if(items.Length==0)Label("NoTakes").Text=TakeDirectory!=null?"Takes save automatically in this project.":"Your takes will appear here.";
        if(shownKey!=sessionKey||highlighted!=current||!items.SequenceEqual(shownTakes)){
            shownKey=sessionKey;
            takeRatings.Clear();rows.Children.Clear();playingMark=null;highlighted=current;shownTakes=items;
            foreach(var item in items)rows.Children.Add(TakeRow(item,item==current));
        }
        if(idle&&OnRecord){
            foreach(var pair in takeRatings)ShowRating(pair.Key,pair.Value);
            RateTakes();
        }
        if(playingMark!=null)playingMark.Text=play!=null&&!Recording?"Ⅱ":"▶";
    }
    bool CanCompare(){
        return recordParts!=null&&Have&&activeTake!=null&&activeTake.Recorded&&
            !activeTake.PunchClip&&AvailableTakes().Contains(activeTake)&&AvailableTakes().Any(t=>t!=activeTake&&t.Recorded&&!t.PunchClip);
    }
    PunchSession punch;
    bool PunchArmed{get{return Have&&HasTrack&&activeTake!=null&&Get<CheckBox>("PunchIn").IsChecked==true;}}
    void InitPunch(){
        Get<CheckBox>("PunchIn").Click+=delegate{
            if(PunchArmed){
                if(play!=null)Listen();
                if(trackPreview!=null)StopTrackPreview(false);
                Say("Click where you want to sing or drag over a phrase. Press Punch in for a two-second lead-in.");
            }else Say("New take records a separate performance.");
            Refresh();
        };
    }
    PunchSession PreparePunch(){
        int shift=result!=null?result.Shift:takeStart-takeDelay+48*(takeShift??0);
        double from=Marked?VideoPosition(MarkA):
            trackPreview!=null?trackPreview.Seconds:
            play!=null?VideoPosition(play.Seconds):
            stage==null&&!TakeTimeline?trackTime:VideoPosition(position);
        int start=Math.Max(0,(int)Math.Round(from*Hz));
        int stop=Marked?Math.Min(back.Length/2,(int)Math.Round(VideoPosition(MarkB)*Hz)):back.Length/2;
        if(stop-start<Hz/10){
            Say("Choose a section of the song at least 0.1 seconds long.");
            return null;
        }
        return new PunchSession(RenderInput,shift,start,stop,Marked);
    }
    void CancelPunch(string message){
        if(punch!=null)position=TakePosition(punch.Start/(double)Hz);
        punch=null;pausedTake=true;
        if(Have&&Samples(selected)!=null)Draw(Samples(selected),Channels(selected));
        Say(message+" The previous take is unchanged.");
    }
    async Task FinishPunch(float[] raw,string inputError=null){
        var edit=punch;
        int origin=recordingStart-recordingDelay;
        var joined=inputError==null?await Task.Run(()=>edit.Stitch(raw,origin)):null;
        if(joined==null){
            var clip=await Task.Run(()=>edit.Clip(raw,origin));
            if(clip==null){
                CancelPunch(inputError??(origin+raw.Length<=edit.Start?
                    "Stopped during the lead-in. Wait for the punch point before singing.":
                    "No microphone signal in the punch range. Check your input level."));
                return;
            }
            clip.File=TakeSong;clip.Key=sessionKey;
            clip.Number=SongTakes().Select(t=>t.Number).DefaultIfEmpty(0).Max()+1;
            keeps.Add(clip);
            await SaveRecording(clip);
            string status=clip.Stored!=null?"Saved ":"Kept in this session only — ";
            CancelPunch((inputError??"Couldn’t confidently place the correction.")+" "+status+
                clip.DisplayName+" separately at "+FineTime(clip.Origin/(double)Hz)+".");
            return;
        }
        // Bake the current comp and repairs once into a new take. Keep the source
        // and its edit history in the list. Do not re-score the chosen performance.
        int lead=edit.Origin-joined.Origin;
        int left=cutIn,right=cutOut;bool crop=trimMusic;
        punch=null;
        Adopt(joined.Samples,Math.Max(0,-joined.Origin),Math.Max(0,joined.Origin));
        activeTake.Stitched=true;
        takeShift=0;
        if(left>=0&&right>left){
            cutIn=Math.Min(lead+left,joined.From-joined.Origin);
            cutOut=Math.Max(lead+right,joined.To-joined.Origin);
            trimMusic=crop;
            activeTake.From=cutIn;activeTake.To=cutOut;activeTake.Crop=trimMusic;
        }
        await PrepareTake();
        position=TakePosition(Math.Max(0,joined.From/(double)Hz-1));
        pausedTake=true;ShowPosition();
        if(stage!=null)stage.ShowFrame(VideoPosition(position));
        Say("Patched "+FineTime(joined.From/(double)Hz)+" – "+FineTime(joined.To/(double)Hz)+" in "+activeTake.DisplayName+". "+TakeNotice);
    }
    void InitComp(){
        InitPunch();
        Win.Closed+=delegate{EndTakeSession();};
        var best=Get<CheckBox>("BestTake");
        best.Click+=async delegate{
            if(ToolsOpen||Locked){best.IsChecked=BestActive;return;}
            bool use=best.IsChecked==true;
            if(!use&&bestUnchanged){bestUnchanged=false;Say("Using this take alone.");}
            else if(use!=BestActive)await CombineTakes();
            best.IsChecked=BestActive;
        };
        Btn("ClearTakes").Click+=delegate{ConfirmRemoval(null);};
        Btn("CancelCleanup").Click+=delegate{
            if(cleaningTake==null)return;
            cleaningTake.Cancel();Btn("CancelCleanup").IsEnabled=false;Say("Stopping take processing…");
        };
    }
    System.Threading.CancellationTokenSource cleaningTake;
    async Task CleanTakeCopy(KeptVocal item){
        if(Locked||ToolsOpen||!OnRecord||cleaningTake!=null)return;
        if((item!=activeTake||composite!=null)&&!await RestoreLane(item))return;
        var original=activeTake;
        if(Locked||ToolsOpen||!OnRecord||composite!=null||original==null||original.CleanedFrom!=0||
            original.Raw==null||!SongTakes().Contains(original))return;
        var job=cleaningTake=new System.Threading.CancellationTokenSource();
        int correction=takeShift.HasValue?takeShift.Value*48:original.Correction;
        const string status="Isolating vocals locally";
        try{
            BeforeRecordPlayback();Working("Cleaning take");Say(status+"…");
            Action<int> report=n=>Win.Dispatcher.BeginInvoke(new Action(()=>{
                if(cleaningTake!=job||job.IsCancellationRequested)return;
                Get<ProgressBar>("Progress").Value=n;
                Say(status+"   "+n+"%");
            }));
            var isolated=await Task.Run(()=>Instrumental.CleanTake(original.Raw,job.Token,report));
            job.Token.ThrowIfCancellationRequested();
            if(original!=activeTake||!SongTakes().Contains(original))return;
            cleaningTake=null;Btn("CancelCleanup").Visibility=Visibility.Collapsed;
            var copy=new KeptVocal{Raw=isolated,File=original.File,Key=original.Key,Recorded=original.Recorded,
                Start=original.Start,Latency=original.Latency,Correction=correction,
                Number=SongTakes().Max(t=>t.Number)+1,CleanedFrom=original.Number,
                From=cutIn,To=cutOut,Crop=trimMusic};
            copy.Repairs.AddRange(original.Repairs);
            var playback=await Task.Run(()=>copy.ForKey(sessionKey));
            string dir=TakeDirectory;
            if(dir!=null)await Task.Run(()=>ProjectTakes.SaveNew(dir,copy));
            int? manualShift=takeShift;
            keeps.Add(copy);
            Adopt(playback,copy.Latency,copy.Start,copy);
            takeShift=manualShift;
            cutIn=copy.From;cutOut=copy.To;trimMusic=copy.Crop;
            Choose(0);
            var all=keeps.ToArray();
            await Task.Run(()=>LimitTakeMemory(all,copy,SessionSamples));
            Say("Cleaned copy selected. The original is unchanged. "+TakeNotice);
        }catch(OperationCanceledException){Say("Cleanup cancelled. Your original is unchanged.");}
        catch(Exception ex){Alert(ex);}
        finally{cleaningTake=null;job.Dispose();busy=false;Refresh();}
    }
    void RenameTake(KeptVocal item){
        if(!RenameDialog("Rename take",item.DisplayName,64,"Leave blank to restore "+item.DefaultName+".",item.Rename))return;
        shownTakes=new KeptVocal[0];
        Refresh();
    }
    DockPanel TakeRow(KeptVocal item,bool current){
        var row=new DockPanel{Margin=new Thickness(0,0,0,4)};
        string name=item.DisplayName;
        string recordedKey=SongKey.Label(item.Key);
        var more=RowOptions("Take",name,32,0);
        var menu=more.ContextMenu;
        var rename=new MenuItem{Header="Rename take…",Foreground=BrushFor("UiText"),
            Template=(ControlTemplate)Win.Resources["CardOption"]};
        rename.Click+=delegate{RenameTake(item);};
        menu.Items.Add(rename);
        var clean=new MenuItem{Header="Clean take",Foreground=BrushFor("UiText"),
            Template=(ControlTemplate)Win.Resources["CardOption"],IsEnabled=item.Length>=Audio.Rate&&item.CleanedFrom==0,
            ToolTip="Isolate vocals locally and save a separate copy. The original stays unchanged."};
        clean.Click+=async delegate{await CleanTakeCopy(item);};
        menu.Items.Add(clean);
        var remove=new MenuItem{Header="Remove take…",Foreground=BrushFor("Danger"),
            Template=(ControlTemplate)Win.Resources["ProjectDelete"]};
        remove.Click+=delegate{ConfirmRemoval(item);};
        menu.Items.Add(remove);
        DockPanel.SetDock(more,Dock.Right);row.Children.Add(more);
        var content=new DockPanel();
        var mark=new TextBlock{Text="▶",Width=21,FontSize=12,VerticalAlignment=VerticalAlignment.Center};
        mark.SetResourceReference(TextBlock.ForegroundProperty,"SlUiSecond");
        if(current)playingMark=mark;
        content.Children.Add(mark);
        var time=new TextBlock{Text=Time(item.Length/48000.0),FontSize=12,VerticalAlignment=VerticalAlignment.Center};
        DockPanel.SetDock(time,Dock.Right);content.Children.Add(time);
        if(HasTrack){
            var keyLabel=new TextBlock{Text=recordedKey,FontSize=11,Margin=new Thickness(3,0,7,0),VerticalAlignment=VerticalAlignment.Center};
            keyLabel.SetResourceReference(TextBlock.ForegroundProperty,item.Key==sessionKey?"SlUiSubtle":"SlUiAccentText");
            DockPanel.SetDock(keyLabel,Dock.Right);content.Children.Add(keyLabel);
        }
        if(item.Recorded){
            var rating=new TextBlock{FontSize=11,Opacity=.78,Margin=new Thickness(4,0,10,0),VerticalAlignment=VerticalAlignment.Center};
            rating.SetResourceReference(TextBlock.ForegroundProperty,"SlUiSubtle");
            DockPanel.SetDock(rating,Dock.Right);content.Children.Add(rating);
            takeRatings[item]=rating;
        }
        content.Children.Add(new TextBlock{Text=name,FontSize=14,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
        var face=new Grid{Height=32};
        content.Margin=new Thickness(9,0,17,0);
        face.Children.Add(content);
        face.Children.Add(new ContentPresenter{Content=current,ContentTemplate=(DataTemplate)Win.Resources["StatusLight"],
            HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,5,5,0)});
        var listen=new Button{Content=face,Padding=new Thickness(0),Height=32,FontWeight=FontWeights.Normal,
            ToolTip=(current?"Play or pause "+name:"Select and play "+name)+(item.BoostedFrom>0?" · Processed copy of "+(item.Recorded?"Take ":"Import ")+item.BoostedFrom:item.CleanedFrom>0?" · Vocals isolated from "+(item.Recorded?"Take ":"Import ")+item.CleanedFrom:"")+(HasTrack?" · Recorded in "+recordedKey+" · Playing in "+SongKey.Label(sessionKey):"")+(item.Stored!=null?" · Saved in project":" · Session only")};
        listen.SizeChanged+=delegate{face.Width=Math.Max(40,listen.ActualWidth);};
        listen.SetResourceReference(Control.BackgroundProperty,"SlTray");
        System.Windows.Automation.AutomationProperties.SetItemStatus(listen,current?"Selected":"");
        System.Windows.Automation.AutomationProperties.SetName(listen,"Play or pause "+name+" "+time.Text);
        listen.Click+=async delegate{await ListenToTake(item);};
        row.Children.Add(listen);return row;
    }
    async Task ListenToTake(KeptVocal item){
        if(Locked||ToolsOpen||!OnRecord||!SongTakes().Contains(item))return;
        if(item!=activeTake||composite!=null){
            if(SelectionLooping){await SwitchLoopTake(item);return;}
            if(!await RestoreLane(item)||!OnRecord)return;
        }
        Listen();
    }
    async Task SwitchLoopTake(KeptVocal item){
        var player=play;
        int origin=selected==0||result==null?takeStart-takeDelay+(takeShift??0)*48:result.Shift;
        int delta=WaveOffset()+origin-item.Origin;
        int first=(int)Math.Round(MarkA*Audio.Rate)+delta;
        if(first<0||first>item.Length-player.LoopFrames){
            Say("That take doesn’t cover the full selection. The current take is still looping.");
            return;
        }
        busy=true;
        try{
            var raw=await Task.Run(()=>item.ForKey(sessionKey));
            if(play!=player||!OnRecord||!SongTakes().Contains(item))return;
            if(!player.SwitchLoopTake(raw,first))return;
            CancelUpdate();
            double left=viewStart,span=viewSpan;
            AdoptLane(item,raw);
            player.Volume=ListeningVolume();
            position=player.Seconds;
            waveVersion=selected;
            viewSpan=span;viewStart=span>0?left+delta/(double)Audio.Rate:0;
            markStart=first/(double)Audio.Rate;
            markEnd=(first+player.LoopFrames)/(double)Audio.Rate;
            Draw(raw,1);
            Say("Looping the same passage on "+item.DisplayName+".");
            var all=keeps.ToArray();
            await Task.Run(()=>LimitTakeMemory(all,item,SessionSamples));
        }catch(Exception ex){Say("Could not switch the looping take. "+ex.Message);}
        finally{busy=false;Refresh();}
    }
    // Always transpose from the immutable recording. No cumulative pitch
    // shifts, changes to saved audio, or reuse of a mix from the prior key.
    async Task<float[]> PrepareTakeKey(int key){
        if(activeTake==null||key==sessionKey||activeTake.File!=TakeSong)return null;
        var take=activeTake;
        return await Task.Run(()=>take.ForKey(key));
    }
    void UseTakeKey(float[] samples){
        if(samples==null)return;
        source=samples;protectedSource=composite=null;bestUnchanged=false;
        result=null;dirty=true;saved[1]=saved[2]=false;
        selected=0;position=Math.Min(position,source.Length/(double)Audio.Rate);
        Draw(source,1);
    }
    void AdoptLane(KeptVocal take,float[] raw){
        Adopt(raw,take.Latency,take.Start,take);
        takeShift=(int)Math.Round(take.Correction/48.0);
        cutIn=take.From;cutOut=take.To;trimMusic=take.Crop;
    }
    void ConfirmRemoval(KeptVocal item){
        if(Locked||ToolsOpen||!OnRecord)return;
        var items=(item==null?AvailableTakes():SongTakes().Where(t=>t==item)).ToArray();
        if(items.Length==0)return;
        string which=item==null?(items.Length==1?"the only take":"all "+items.Length+" takes")+" for this song and key":item.DisplayName;
        string scope=items.Any(t=>t.Stored!=null)?"Delete "+which+" from this project, including the auto-saved audio and edits?":"Remove "+which+" from this session?";
        if(RemovalPrompt("Remove takes?",scope,"This cannot be undone. Original imports and exported files stay on disk.","Remove").ShowDialog()==true)
            RemoveSessionTakes(items);
    }
    void RemoveSessionTakes(KeptVocal[] items){
        if(Locked||ToolsOpen||items.Length==0||items.Any(t=>!SongTakes().Contains(t)))return;
        var removed=new List<KeptVocal>();
        try{
            foreach(var item in items){ProjectTakes.Remove(item);removed.Add(item);}
        }catch(Exception ex){Alert(ex);}
        if(removed.Count==0)return;
        if(removed.Contains(activeTake)){
            ForgetRecognition();ClearPriorTake();
        }else if(composite!=null){
            StopPlaying();CancelUpdate();composite=null;result=null;dirty=true;
            saved[1]=saved[2]=false;Choose(0);
        }
        bestUnchanged=false;
        foreach(var item in removed){keeps.Remove(item);item.Dispose();}
        Refresh();Say("Removed "+removed.Count+" take(s). Exports are unchanged.");
    }


    async Task<bool> RestoreLane(KeptVocal take){
        if(Locked||!SongTakes().Contains(take))return false;
        Working("Restoring");
        try{
            var all=keeps.ToArray();
            var raw=await Task.Run(()=>{
                var samples=take.ForKey(sessionKey);
                LimitTakeMemory(all,take,SessionSamples);
                return samples;
            });
            AdoptLane(take,raw);
            Choose(0);Say((take.Key==sessionKey?"Original selected. ":"Playing in "+SongKey.Label(sessionKey)+" · Recorded in "+SongKey.Label(take.Key)+". ")+TakeNotice);return true;
        }catch(Exception ex){Recover(ex);return false;}finally{busy=false;Refresh();}
    }
    async Task SaveRecording(KeptVocal latest){
        string dir=TakeDirectory;
        if(dir!=null){
            try{await Task.Run(()=>ProjectTakes.SaveNew(dir,latest));}
            catch(Exception ex){
                latest.SaveFailed=true;
                MessageBox.Show(Win,"Could not auto-save this take. It is still in this session. Export your audio before closing.\n\n"+ex.Message,"Project takes",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
        }
    }
    async Task PrepareTake(){
        var latest=activeTake;var all=keeps.ToArray();
        await SaveRecording(latest);
        await Task.Run(()=>LimitTakeMemory(all,latest,SessionSamples));
        // Audition the saved recording without processing or combining it.
        if(!latest.Recorded){await Render();return;}
        Choose(0);Say(TakeNotice);
    }
    async Task CombineTakes(bool automatic=false){
        if((!automatic&&Locked)||!Have)return;
        if(composite==null&&!CanCompare())return;
        var previous=composite;var before=result;
        try{
            string message="Using this take alone.";
            if(previous==null){
                var raw=activeTake;var arrangement=recordParts.Score.Copy();var melody=guide;
                var choices=AvailableTakes().Where(t=>t!=raw&&t.Recorded&&!t.PunchClip).ToArray();
                Working("Comparing");Say("Checking entrances, pitch, phrase coverage and clipping…");
                var audio=recordParts.Audio;
                var picked=await Task.Run(()=>TakeComp.Combine(raw,choices,arrangement,melody,
                    audio==null?null:audio.PlaybackReference(raw.Key),recordingWithSpeakers));
                if(picked.Replaced==0){
                    bestUnchanged=picked.Checked>0;
                    if(PlaybackNotice!=null)Say(PlaybackNotice);else if(!automatic)Say(picked.Checked>0?"This take already has the strongest phrases.":"No complete Me phrases to compare in this recording.");
                    return;
                }
                composite=picked.Samples;
                message="Best takes used "+picked.Replaced+" of "+picked.Checked+" phrases from other takes. Original plays this take alone.";
            }else composite=null;
            result=null;dirty=true;await Render();Say(message);
        }catch(Exception ex){
            composite=previous;result=before;
            if(automatic)Say("Using this take alone. Could not compare earlier takes. "+ex.Message);
            else Recover(ex);
        }finally{if(!automatic){busy=false;Refresh();}}
    }
 }
}
