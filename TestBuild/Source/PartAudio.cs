using System;
using System.IO;
using System.Linq;
using System.Threading;
using Singlight;

namespace VoiceRoom {
 // Look for overlapping voices that continue after the final sung word.
 // A printed response is itself a lyric, never a backing-only passage.
 internal static class ChoirReplies {
    internal sealed class Tail {
        internal Line Source;
        internal double A,B,WordStart;
    }
    internal static Tail[] Find(Project song){
        var lines=song.Lines;
        if(lines==null)return new Tail[0];
        var tails=new System.Collections.Generic.List<Tail>();
        for(int i=0;i<lines.Count;i++){
            var line=lines[i];
            if(line.Marks==null||line.Marks.Length<3||String.IsNullOrWhiteSpace(line.Text)||
               Lyrics.NonLexical(line.Text)||line.B<=line.A||line.A<0||line.B>song.Duration+.05)continue;
            double last=line.A+line.Marks.Last()*(line.B-line.A);
            double next=i+1<lines.Count?lines[i+1].A:song.Duration;
            double start=last+.32,stop=Math.Min(next-.13,Math.Min(line.B+.12,last+6));
            if(start>=0&&stop-start>=1.55)tails.Add(new Tail{A=start,B=stop,WordStart=last,Source=line});
        }
        // A short cluster distinguishes repeated answers from an isolated
        // sustained last syllable in a verse.
        return tails
            .Where(t=>tails.Count(u=>Math.Abs(t.A-u.A)<15)>=3).ToArray();
    }
    internal static void Release(Project song,Tail tail,double stop){
        var line=tail.Source;
        int last=line.Marks.Length-1;
        if(line.Releases==null||line.Releases.Length!=last+1)
            line.Releases=line.Marks.Skip(1).Concat(new[]{1.0}).ToArray();
        double end=(stop-line.A)/(line.B-line.A);
        if(line.Releases[last]<=line.Marks[last]||line.Releases[last]>end)line.Releases[last]=end;
        song.HarmonyStops=(song.HarmonyStops??new double[0]).Concat(new[]{line.A+line.Releases[last]*(line.B-line.A)}).ToArray();
    }
    // Inspect overlapping windows for two distinct sung pitches. A single
    // held note and its octave harmonics are not evidence of a choir.
    internal static bool Blend(float[] bed,float[] voices,int first,int end,int rate){
        double stop;
        return Blend(bed,voices,first,end,rate,out stop);
    }
    internal static bool Blend(float[] bed,float[] voices,int first,int end,int rate,out double stop){
        stop=0;
        end=Math.Min(end,Math.Min(bed.Length,voices.Length)/2);
        if(end-first<rate)return false;
        var fft=new VoiceMask();
        var re=new double[2048];var im=new double[2048];
        var mono=new float[2048];
        int hop=rate/10,step=Math.Max(1,rate/8000);
        double bin=rate/(2048.0*step);
        int hits=0,begin=-1,finish=-1,attack=first;
        for(int at=first+hop;at<end;at+=hop){
            double mid=0,side=0;
            for(int i=0;i<mono.Length;i++){
                int k=at+(i-1024)*step;
                double l=0,r=0;
                if(k>=first&&k+step<=end){
                    for(int j=0;j<step;j++){l+=voices[2*(k+j)];r+=voices[2*(k+j)+1];}
                }
                mono[i]=(float)((l+r)/(2*step));
                mid+=(l+r)*(l+r);side+=(l-r)*(l-r);
            }
            if(mid<.16*step*step)continue;
            fft.Analyze(mono,0,re,im);
            int peak=0;
            for(int k=1;k<1024;k++){
                re[k]=re[k]*re[k]+im[k]*im[k];
                if(k*bin>80&&(peak==0||re[k]>re[peak]))peak=k;
            }
            // Wait for the final consonants and bright lead syllables to clear.
            if(at-first<rate*1.15){
                double high=0,total=0;
                for(int k=1;k<1024;k++){
                    total+=re[k];if(k*bin>1050)high+=re[k];
                }
                if(high>total*.029)attack=at+hop;
            }
            if(side<.045*mid||peak*bin<155||peak*bin>700)continue;
            bool pair=false;
            for(int k=(int)(110/bin);k*bin<850;k++){
                if(re[k]<re[peak]*.035||re[k]<=re[k-1]||re[k]<re[k+1])continue;
                double ratio=Math.Max(k,peak)/(double)Math.Min(k,peak);
                if(ratio<1.12||ratio>1.43)continue;
                // A strong lower fundamental suggests the lead is still present.
                int lower=Math.Min(k,peak);
                bool solo=false;
                for(int j=(int)(75/bin);j<lower*.81;j++)if(re[j]>.12*re[peak]){solo=true;break;}
                if(!solo){pair=true;break;}
            }
            if(!pair)continue;
            if(begin<0)begin=at;
            finish=at;hits++;
        }
        if(hits<6||finish-begin<rate*.65||hits*hop<(end-first)*.34)return false;
        first=Math.Max(attack,begin-hop);
        end=Math.Min(end,finish+2*hop);
        if(end-first<rate*.7)return false;
        stop=(double)first/rate;
        // Let the lead trail off naturally, leaving a steady middle even on short replies.
        float duration=(end-first)/(float)rate;
        float rise=Math.Min(.75f,duration*.44f),fall=Math.Min(.50f,duration*.28f);
        // Ease the upper harmonics in later to suppress trailing consonants.
        var low=new float[8];
        float alpha=(float)(1-Math.Exp(-2*Math.PI*1000/rate));
        for(int i=first;i<end;i++){
            float elapsed=(i-first)/(float)rate;
            float envelope=SingerAttack.Ease(Math.Min(1,Math.Min(elapsed/rise,(end-1-i)/(rate*fall))));
            float bright=SingerAttack.Ease(Math.Min(1,Math.Max(0,(elapsed-.20f)/.35f)));
            for(int ch=0;ch<2;ch++){
                int j=2*i+ch;
                float v=voices[j];
                if(bright<1){
                    for(int k=ch;k<8;k+=2)v=low[k]+=alpha*(v-low[k]);
                    v+=(voices[j]-v)*bright;
                }
                bed[j]=Math.Max(-1,Math.Min(1,bed[j]+.90f*envelope*v));
            }
        }
        return true;
    }
 }
 // All inputs start at song time zero. No video preroll or separate media clocks.
 internal sealed class PartAudio {
    // Share prepared stereo sources across monitor requests for this song only.
    internal readonly System.Collections.Generic.List<PartRequest.Prepared> Mixes=
        new System.Collections.Generic.List<PartRequest.Prepared>();
    readonly System.Collections.Generic.Dictionary<double,double> harmony=new System.Collections.Generic.Dictionary<double,double>();
    internal void AddHarmonyStop(double wordStart,double stop){harmony[wordStart]=stop;}
    internal bool ApplyStops(PartBook book){
        bool changed=false;
        foreach(var version in book.Versions)changed|=ApplyStops(version);
        return changed;
    }
    internal bool ApplyStops(Arrangement version){
        bool changed=false;
        foreach(var item in harmony){
            var w=version.Words.FirstOrDefault(x=>Math.Abs(x.Start-item.Key)<.002);
            if(w==null||w.TimingEdited||w.End<item.Value-.01)continue;
            w.End=Math.Min(w.End,item.Value);
            w.HarmonyAfter=true;changed=true;
        }
        return changed;
    }
    internal float[] Music,Lead,Backing,Original;
    internal string Info;
    internal bool Shared;
    internal ReferenceSound Shape;
    PlaybackCheck.Reference playback;
    int playbackKey;
    internal PlaybackCheck.Reference PlaybackReference(int key){
        if(Lead==null&&Original==null)return null;
        lock(carryCache){
            if(playback==null||key!=playbackKey){
                playback=new PlaybackCheck.Reference(this,key);
                playbackKey=key;
            }
            return playback;
        }
    }
    internal byte[] KeyNotes;
    PartAudio Analyzed(Project song,int key,CancellationToken token){
        Shape=new ReferenceSound(this,token,song);
        if(key==0)KeyNotes=SongKey.RecoverNotes(song,Lead,Shape.Level,token);
        return this;
    }
    internal int Frames{get{return Music.Length/2;}}
    internal static float[] Read(string path,int size,int key){
        if(String.IsNullOrEmpty(path)||!File.Exists(path)||!new[]{".wav",".flac",".mp3",".m4a",".ogg"}.Contains(Path.GetExtension(path).ToLowerInvariant()))
            throw new IOException("Choose a local song-length audio track starting at time zero.");
        var samples=Audio.Decode(path,true,false,0,0,key);
        if(Math.Abs(samples.Length-size)>Audio.Rate*.28)throw new InvalidDataException("The tracks differ by more than 140 ms. Use stems from the same recording with the same start time.");
        if(samples.Length!=size)Array.Resize(ref samples,size);
        return samples;
    }
    internal static PartAudio Load(Project song,PartBook book,int key,CancellationToken token){
        if(song.Duration>Audio.MaxSeconds)throw new InvalidDataException("The live player supports songs up to 20 minutes.");
        string instrument=song.ForListening(song.KeepVocals?"Backing.singlight.mp3":"Instrumental.mp3");
        if(!File.Exists(instrument))throw new IOException("This project has no instrumental track. Create a live project from the original MP3 or WAV.");
        int size=2*(int)Math.Round(song.Duration*Audio.Rate);
        var music=Read(instrument,size,key);token.ThrowIfCancellationRequested();
        var result=new PartAudio{Music=music};
        string solo=song.PathFor("ACappella.mp3"),original=song.PathFor(song.KeepVocals?"Instrumental.mp3":"Original.singlight.mp3");
        bool explicitLead=!String.IsNullOrEmpty(book.LeadFile),explicitBack=!String.IsNullOrEmpty(book.BackingFile);
        if(explicitLead&&explicitBack){
            result.Lead=Read(book.LeadFile,size,key);result.Backing=Read(book.BackingFile,size,key);
            result.Info="Separate lead and second singer tracks";return result.Analyzed(song,key,token);
        }
        // On a shared track keep the original PCM for the Backing passages.
        // The vocal estimate is only for listening to isolated channels.
        result.Shared=!explicitBack&&!explicitLead;
        if(result.Shared&&File.Exists(original)){
            try{result.Original=Read(original,size,key);}
            catch(IOException){if(!File.Exists(solo))throw;}
            catch(InvalidDataException){if(!File.Exists(solo))throw;}
        }
        float[] voices;
        if(File.Exists(solo)){voices=Read(solo,size,key);result.Info="Isolated vocals";}
        else if(File.Exists(original)){
            voices=result.Original==null?Read(original,size,key):(float[])result.Original.Clone();
            for(int i=0;i<size;i++)voices[i]-=music[i];
            result.Info="Vocals from original mix";
        }else throw new IOException("The original mix and vocal MP3 are missing. Open a project that includes vocals.");
        token.ThrowIfCancellationRequested();
        if(explicitBack){
            result.Backing=Read(book.BackingFile,size,key);result.Info="Imported second singer vocals";
        }else if(explicitLead){
            result.Lead=Read(book.LeadFile,size,key);result.Backing=voices;
            for(int i=0;i<size;i++)voices[i]-=result.Lead[i];
            result.Info="Imported lead vocal";return result.Analyzed(song,key,token);
        }else{
            // Older projects retain their original files. Add the replies
            // only to the instrumental layer, never to the pitch reference.
            if(!song.LeadLyricsOnly&&!song.SkipHarmonies&&!song.HarmonyBed&&result.Original!=null&&File.Exists(solo)){
                foreach(var line in ChoirReplies.Find(song)){
                    token.ThrowIfCancellationRequested();
                    double stop;
                    if(ChoirReplies.Blend(music,voices,(int)(line.A*Audio.Rate),(int)(line.B*Audio.Rate),Audio.Rate,out stop))
                        result.AddHarmonyStop(line.WordStart,stop);
                }
            }
            result.Backing=EstimateBacking(voices,token);result.Info+="  /  Stereo estimate";
        }
        result.Lead=voices;
        for(int i=0;i<size;i++)voices[i]-=result.Backing[i];
        return result.Analyzed(song,key,token);
    }
    // Estimate wide harmonies in four complementary frequency bands. A mono
    // duet cannot be separated by panning. Never synthesize a second singer.
    internal static float[] EstimateBacking(float[] voice,CancellationToken token){
        var output=new float[voice.Length];var mid=new float[3];var side=new float[3];
        var centerPower=new float[4];var sidePower=new float[4];var weights=new float[4];
        float[] freq={.035f,.125f,.416f};
        for(int i=0;i<voice.Length;i+=2){
            if((i&65535)==0)token.ThrowIfCancellationRequested();
            float m=(voice[i]+voice[i+1])*.5f,s=(voice[i]-voice[i+1])*.5f;
            float prevM=0,prevS=0,keepM=0,keepS=0;
            for(int k=0;k<4;k++){
                float lowM=k==3?m:(mid[k]+=(m-mid[k])*freq[k]);
                float lowS=k==3?s:(side[k]+=(s-side[k])*freq[k]);
                float cm=lowM-prevM,sd=lowS-prevS;prevM=lowM;prevS=lowS;
                centerPower[k]+=(cm*cm-centerPower[k])*.0014f;
                sidePower[k]+=(sd*sd-sidePower[k])*.0014f;
                float weight=Math.Min(1f,sidePower[k]*1.6f/(sidePower[k]+centerPower[k]+.00000001f));
                weights[k]+=(weight-weights[k])*.0018f;
                keepM+=cm*weights[k];keepS+=sd*(.48f+.52f*weights[k]);
            }
            output[i]=keepM+keepS;output[i+1]=keepM-keepS;
        }
        return output;
    }
    // A shared vocal stem can contain a note already sounding before the
    // assigned entrance. Keep a short, centered correction for that note.
    // Analysis happens only when the arrangement changes, never in Mix.
    readonly System.Collections.Generic.Dictionary<long,float[]> carryCache=new System.Collections.Generic.Dictionary<long,float[]>();
    int cacheSamples;
    internal float[] Carryover(int cue,int length){
        if(Original==null||length<360*48)return null;
        long key=((long)cue<<32)|(uint)length;
        lock(carryCache){
            float[] correction;
            if(carryCache.TryGetValue(key,out correction))return correction;
            correction=HeldVoice.Analyze(this,cue,length);
            if(cacheSamples>Audio.Rate*60||carryCache.Count>=256){carryCache.Clear();cacheSamples=0;}
            if(correction!=null)cacheSamples+=correction.Length;
            carryCache[key]=correction;
            return correction;
        }
    }
    void MixVocals(int start,float[] buffer,int frames){
        for(int i=0,s=start*2;i<frames*2;i++,s++)buffer[i]=Lead[s]+Backing[s];
    }
    internal float[] Reference(int mode){
        if(mode==3)return Music;
        if(mode==1&&Original!=null)return Original;
        if(mode!=1&&mode!=2)throw new ArgumentOutOfRangeException("mode");
        var data=new float[Music.Length];
        if(mode==2)MixVocals(0,data,Frames);
        else for(int i=0;i<data.Length;i++)data[i]=Music[i]+Lead[i]+Backing[i];
        return data;
    }
    internal float[] Render(PartPlan plan){
        var pcm=new float[Music.Length];
        Mix(0,pcm,Frames,plan);return pcm;
    }
    internal void Mix(int start,float[] buffer,int frames,PartPlan plan){
        // Both voices without the instrumental, even when an original mix is available.
        if(plan.VocalsOnly){MixVocals(start,buffer,frames);return;}
        int next=Array.BinarySearch(plan.Starts,start);
        next=next>=0?next+1:~next;
        for(int i=0;i<frames;i++){
            int frame=start+i;
            while(next<plan.Starts.Length&&frame>=plan.Starts[next])next++;
            int prev=Math.Max(0,next-1);
            float lead=plan.Main[prev],back=plan.Harmony[prev];
            if(next>1&&frame<plan.Stops[prev]){
                float a=(frame-plan.Starts[prev])/(float)(plan.Stops[prev]-plan.Starts[prev]);a=SingerAttack.Ease(a);
                lead=plan.Main[prev-1]+a*(lead-plan.Main[prev-1]);
                back=plan.Harmony[prev-1]+a*(back-plan.Harmony[prev-1]);
            }
            var guard=plan.Guards[prev];
            if(guard!=null&&frame<guard.End){
                float level=guard.Gain(frame);
                lead*=level;back*=level;
            }
            int s=frame*2,d=i*2;
            if(Original!=null&&lead==back){
                float held=guard==null||lead==0?0:guard.Held(frame);
                for(int k=0;k<2;k++){
                    float bed=Music[s+k];
                    buffer[d+k]=lead==1&&held==0?Original[s+k]:lead==0?bed:bed+(Original[s+k]-bed-held)*lead;
                }
            }else for(int k=0;k<2;k++)buffer[d+k]=Music[s+k]+Lead[s+k]*lead+Backing[s+k]*back;
            float joint=plan.JointLevel(prev,frame)*(1-back);
            if(joint>0&&Backing!=null){
                float side=(Backing[s]-Backing[s+1])*.5f;
                buffer[d]+=joint*(Shared?side:Backing[s]);
                buffer[d+1]+=joint*(Shared?-side:Backing[s+1]);
            }
        }
    }
 }
 // Suppress only persistent narrow peaks of the centered vocal difference.
 // The stereo side, music, and everything outside the overlap stay intact.
 internal static class HeldVoice {
    const int N=2048,ms=Audio.Rate/1000;
    static double Power(double a,double b){return a*a+b*b;}
    internal static float[] Analyze(PartAudio source,int cue,int length){
        const int lead=145*ms;
        if(cue<lead||length+cue>source.Frames)return null;
        var center=new float[length+lead];
        for(int i=0,j=(cue-lead)*2;i<center.Length;i++,j+=2)
            center[i]=.5f*((source.Original[j]-source.Music[j])+(source.Original[j+1]-source.Music[j+1]));
        var fft=new VoiceMask();
        var re=new double[N];var im=new double[N];
        var total=new double[140];var least=new double[140];var earlier=new double[140];
        double sum=0;
        // Seven windows straddle the cut. A new syllable, a breath or
        // an isolated peak cannot qualify on just one side of the cue.
        for(int step=0;step<7;step++){
            fft.Analyze(center,lead+(40*step-100)*ms-N/2,re,im);
            double energy=0;
            for(int k=2;k<600;k++){
                double value=Power(re[k],im[k]);energy+=value;
                if(k<total.Length){total[k]+=value;if(step<3)earlier[k]+=value/3;}
            }
            if(energy<360)return null;
            sum+=energy;
            for(int k=8;k<total.Length-2;k++){
                double share=(Power(re[k-1],im[k-1])+Power(re[k],im[k])+Power(re[k+1],im[k+1]))/energy;
                least[k]=step==0?share:Math.Min(share,least[k]);
            }
        }
        int peak=0;double best=0;
        for(int k=8;k<total.Length-2;k++){
            double portion=(total[k-1]+total[k]+total[k+1])/sum;
            if(least[k]<.035||portion<.13||portion>.88)continue;
            if(total[k]>=total[k-1]&&total[k]>total[k+1]&&portion>best){peak=k;best=portion;}
        }
        if(peak==0)return null;
        // A single sustained singer can also have several strong harmonics.
        // Require new sound outside the carried pitch in at least two later
        // frames before applying anything more than the ordinary fade.
        int arrivals=0;
        for(int offset=65*ms;offset+N/2<length&&offset<580*ms;offset+=75*ms){
            fft.Analyze(center,lead+offset-N/2,re,im);
            for(int k=6;k<114;k++){
                if(Math.Abs(k-peak)<=3)continue;
                double prior=earlier[k-1]+earlier[k]+earlier[k+1];
                double now=Power(re[k-1],im[k-1])+Power(re[k],im[k])+Power(re[k+1],im[k+1]);
                if(now>4*prior&&now>.035*sum/7){arrivals++;break;}
            }
            if(arrivals==2)break;
        }
        if(arrivals<2)return null;
        var removed=new float[length];var band=new float[center.Length];
        for(int k=8;k<total.Length-2;k++){
            if(k!=peak){
                // Only follow strong overtones of the same held voice.
                double ratio=k/(double)peak;
                if(Math.Abs(k-peak)<4||least[k]<.009||total[k]<total[k-1]||total[k]<=total[k+1]||
                    Math.Abs(ratio*2-Math.Round(ratio*2))>.085||total[k]<.015*sum)continue;
            }
            double bin=k+(total[k+1]-total[k-1])/(total[k-1]+total[k]+total[k+1]);
            double hz=bin*Audio.Rate/N;
            Array.Copy(center,band,center.Length);
            // Matching forward and backward passes keep the original phase
            // and align the correction to the same frame even on a seek.
            BandPass(band,hz,1);BandPass(band,hz,-1);
            int stop=length,quiet=0;
            double reference=0;
            for(int j=lead-90*ms;j<lead+60*ms;j++)reference+=band[j]*band[j];
            reference*=.036*40/150;
            for(int i=0;i+40*ms<length;i+=40*ms){
                double p=0;
                for(int j=lead+i;j<lead+i+40*ms;j++)p+=band[j]*band[j];
                quiet=p<reference?quiet+1:0;
                if(quiet==3){stop=i;break;}
            }
            int fade=Math.Min(125*ms,stop/2);
            float depth=k==peak?.71f:.50f;
            for(int j=0;j<stop;j++){
                float edge=j<30*ms?SingerAttack.Ease(j/(30f*ms)):j>=stop-fade?SingerAttack.Ease((stop-j)/(float)fade):1;
                removed[j]+=band[lead+j]*edge*depth;
            }
        }
        return removed;
    }
    static void BandPass(float[] samples,double hz,int step){
        double omega=2*Math.PI*hz/Audio.Rate;
        double width=Math.Max(48,Math.Min(112,hz*.086));
        double alpha=Math.Sin(omega)*width/(2*hz);
        double gain=alpha/(1+alpha),a=2*Math.Cos(omega)/(1+alpha),b=(1-alpha)/(1+alpha);
        double x1=0,x2=0,y1=0,y2=0;
        for(int i=step==1?0:samples.Length-1;i>=0&&i<samples.Length;i+=step){
            double x=samples[i],y=gain*(x-x2)+a*y1-b*y2;
            samples[i]=(float)y;x2=x1;x1=x;y2=y1;y1=y;
        }
    }
 }
 internal sealed class PartPlan {
    internal static bool PlaysSecondSinger(int mode,bool theirWord){
        return mode==0?theirWord:mode==1||mode==2||mode==4;
    }
    internal readonly bool VocalsOnly;
    internal int[] Starts,Stops;
    bool[] mine;
    internal bool Mine(int frame){
        int i=Array.BinarySearch(Starts,frame);
        return mine[i>=0?i:Math.Max(0,~i-1)];
    }
    // Joint lines must be explicitly marked. For an estimated shared
    // stem use only a verified stereo difference, never its centered lead.
    int[] jointEnd;
    bool[] joint;
    internal float JointLevel(int i,int frame){
        if(!joint[i]||frame>=jointEnd[i])return 0;
        return SingerAttack.Ease(Math.Max(0,Math.Min(1,Math.Min(frame-jointStart[i],jointEnd[i]-frame)/1920f)));
    }
    int[] jointStart;
    internal float[] Main,Harmony;
    internal int[] MyEntries,Overlaps;
    internal SingerAttack[] Guards;
    internal PartPlan(Arrangement arrangement,int mode=0,bool sharedVocal=false,PartAudio audio=null,bool preserveReplies=false){
        VocalsOnly=mode==2;
        var words=arrangement.Words;
        // A centered duet cannot be split by stereo width. Use the assigned
        // passages when available, but let an imported singer stem play in full.
        bool assignedSecond=mode==4&&sharedVocal&&
            words.Any(w=>Arrangement.RoleFor(w.Role)==PartRole.Backing);
        var entries=new System.Collections.Generic.List<int>();
        var overlaps=new System.Collections.Generic.List<int>();
        mine=new bool[words.Length];joint=new bool[words.Length];
        jointStart=new int[words.Length];jointEnd=new int[words.Length];
        Starts=new int[words.Length];Stops=new int[words.Length];
        Main=new float[words.Length];Harmony=new float[words.Length];
        Guards=new SingerAttack[words.Length];
        const int ms=Audio.Rate/1000;
        for(int i=0;i<words.Length;i++){
            var w=words[i];
            bool backing=Arrangement.RoleFor(w.Role)==PartRole.Backing;
            mine[i]=!backing;
            if(mode==0&&!backing&&audio!=null&&audio.Backing!=null&&
               (w.Group==3||SingerCredits.Shared(w.Label()))){
                int mid=(int)((w.Start+w.End)*.5*Audio.Rate);
                joint[i]=!sharedVocal||audio.Shape!=null&&audio.Shape.Wide(mid);
                jointStart[i]=(int)(w.Start*Audio.Rate);jointEnd[i]=(int)(w.End*Audio.Rate);
            }
            Main[i]=(mode==0||assignedSecond)?(backing&&sharedVocal?1:0):(mode==1||VocalsOnly||mode==5?1:0);
            Harmony[i]=(assignedSecond?backing:PlaysSecondSinger(mode,backing))?1:0;
            if(i==0)continue;
            int cue=(int)Math.Ceiling(w.Start*Audio.Rate);
            int start=cue,stop=cue;
            if(Harmony[i]==Harmony[i-1]){
                // A new line, word or paragraph by the same singer is continuous.
                Guards[i]=Guards[i-1];
            }else{
                var before=words[i-1];
                int edge=(int)Math.Ceiling(before.End*Audio.Rate);
                // Fade the voice only, entirely on the Backing side of a
                // touching pair. Adjacent words of one singer share a ramp,
                // so short syllables cannot turn a long handoff into a cut.
                if(preserveReplies&&mode==0){
                    // Cross the entrance at partial gain. A fade ending at the
                    // cue can bring the outgoing lead back at full volume.
                    // Size the ramp for the reply as a whole so it continues
                    // across short syllables and leaves a full-level sustain.
                    if(backing){
                        int last=i;
                        while(last+1<words.Length&&Arrangement.RoleFor(words[last+1].Role)==PartRole.Backing&&
                              words[last+1].Start-words[last].End<.25)last++;
                        int span=Math.Max(0,(int)(words[last].End*Audio.Rate)-cue);
                        start=Math.Max(0,cue-180*ms);
                        stop=cue+Math.Min(220*ms,span/2);
                    }else{
                        start=edge;
                        int next=i+1;
                        while(next<words.Length&&Arrangement.RoleFor(words[next].Role)==PartRole.Me)next++;
                        int space=next==words.Length?int.MaxValue:(int)(words[next].Start*Audio.Rate)-edge;
                        stop=edge+Math.Min(235*ms,Math.Max(0,space*3/5));
                        entries.Add(cue);
                    }
                }else if((assignedSecond||mode==0&&sharedVocal)&&cue-edge>=200*ms){
                    // Put the fade inside the gap, preserving the attack and tail.
                    start=backing?cue-120*ms:edge+60*ms;
                    stop=start+60*ms;
                    if(!backing)entries.Add(cue);
                }else if(backing){
                    float amount=audio==null?0:SingerAttack.Sustain(audio,cue,sharedVocal);
                    if(amount>.35f)overlaps.Add(cue);
                    int last=i;
                    while(amount>0&&last+1<words.Length&&words[last].End<w.Start+2.5&&
                              words[last+1].Start-words[last].End<.18&&
                          Arrangement.RoleFor(words[last+1].Role)==PartRole.Backing)last++;
                    int span=(int)((words[last].End-w.Start)*Audio.Rate);
                    int width=Math.Max(1,Math.Min((int)((38+192*amount)*ms),(int)(span*(.30+.12*amount))));
                    start=Math.Max(edge,cue-8*ms);stop=cue+width;
                    if(audio!=null)Guards[i]=SingerAttack.Backing(audio,cue,sharedVocal,amount,cue+span);
                }else{
                    float amount=audio==null?0:Math.Max(SingerAttack.Sustain(audio,edge,sharedVocal),
                        SingerAttack.Sustain(audio,edge-60*ms,sharedVocal,true));
                    int width=Math.Max(1,Math.Min((int)((26+119*amount)*ms),(int)((before.End-before.Start)*Audio.Rate*(.25+.14*amount))));
                    stop=Math.Min(cue,edge+8*ms);start=edge-width;
                    entries.Add(cue);
                    Guards[i]=Guards[i-1];
                }
            }
            Starts[i]=Math.Max(Stops[i-1],start);
            Stops[i]=Math.Max(Starts[i],stop);
        }
        for(int i=1;i<words.Length;i++)if(joint[i]&&joint[i-1]&&jointStart[i]-jointEnd[i-1]<4800)
            jointStart[i]=jointStart[i-1];
        for(int i=words.Length-2;i>=0;i--)if(joint[i]&&joint[i+1]&&jointStart[i]==jointStart[i+1])
            jointEnd[i]=jointEnd[i+1];
        MyEntries=entries.ToArray();Overlaps=overlaps.ToArray();
    }
 }
 // Short, stereo-linked gain correction for unusually hard vocal entries.
 // Detection is done when preparing a plan or a mix, never on the output thread.
 internal sealed class SingerAttack {
    const int ms=Audio.Rate/1000;
    internal int End;
    int peak,hold,rise=12*ms;
    float depth;
    SingerAttack transient;
    int cueFrame;
    float[] held;
    internal float Held(int frame){
        int at=frame-cueFrame;
        return held!=null&&at>=0&&at<held.Length?held[at]:0;
    }
    int Begin{get{return peak-rise;}}
    internal static float Ease(float x){return x*x*(3-2*x);}
    internal float Gain(int frame){
        int delta=frame-peak;
        float level=1;
        if(delta>-rise&&frame<End){
            float distance=delta<0?-delta/(float)rise:Math.Max(0,delta-hold)/(float)(End-peak-hold);
            level=1-depth*(1-Ease(distance));
        }
        return transient==null?level:Math.Min(level,transient.Gain(frame));
    }
    // Require sustained AC energy on both sides of a handoff. Four
    // independent windows reject isolated clicks, DC and fresh onsets.
    static double Floor(float[] pcm,int channels,int cue,float[] other=null,int sign=1){
        const int size=30*ms;
        if(cue<2*size||cue+2*size>pcm.Length/channels)return 0;
        double floor=double.MaxValue;
        for(int k=-2;k<2;k++){
            double power=0;
            for(int c=0;c<channels;c++){
                double sum=0,squares=0;
                int first=(cue+k*size)*channels+c;
                for(int p=first;p<first+size*channels;p+=channels){
                    double v=pcm[p]+(other==null?0:sign*other[p]);
                    sum+=v;squares+=v*v;
                }
                power+=Math.Max(0,squares-sum*sum/size);
            }
            floor=Math.Min(floor,power/(channels*size));
        }
        return Math.Sqrt(floor);
    }
    internal static float Sustain(PartAudio source,int cue,bool shared,bool outgoing=false){
        double voice=shared&&source.Original!=null?Floor(source.Original,2,cue,source.Music,-1):
            Floor(source.Backing,2,cue,shared?source.Lead:null);
        if(voice<=.015)return 0;
        double bed=Floor(source.Music,2,cue);
        double threshold=Math.Max(.015,(outgoing?.08:.14)*bed);
        return Ease((float)Math.Min(1,Math.Max(0,(voice-threshold)/Math.Max(.055,(outgoing?.23:.36)*bed))));
    }
    // Follow an unusually loud overlap until the next natural drop in
    // vocal level. Only inspect a bounded prefix of this Backing passage.
    static int Carry(PartAudio source,int cue,bool shared,int last){
        int span=0,below=0;
        bool difference=shared&&source.Original!=null;
        var pcm=difference?source.Original:source.Backing;
        var other=difference?source.Music:shared?source.Lead:null;
        int stop=Math.Min(Math.Min(cue+2160*ms,last),source.Frames);
        const int block=120*ms;
        for(int i=cue;i+block<=stop;i+=block){
            double voice=0,bed=0;
            for(int j=i*2;j<(i+block)*2;j+=16)for(int c=j;c<=j+1;c++){
                double value=pcm[c]+(other==null?0:difference?-other[c]:other[c]);
                voice+=value*value;bed+=source.Music[c]*source.Music[c];
            }
            if(voice<Math.Max(.0081*(block/4),.28*bed)){
                if(++below>=2)break;
            }else{
                span=i+block-cue;below=0;
            }
        }
        return span>=3*block?span:0;
    }
    internal static SingerAttack Backing(PartAudio source,int cue,bool shared,float sustain,int last){
        var click=shared&&source.Original!=null?Find(source.Original,2,cue,source.Music,-1):
            Find(source.Backing,2,cue,shared?source.Lead:null,1);
        if(sustain<=0)return click;
        // A loud note was already in progress when the singer came in.
        // Ease just the vocal difference back to unity, never duck the bed.
        int loud=Carry(source,cue,shared,last);
        int hold=Math.Max(0,loud-290*ms);
        var held=shared&&loud>0&&sustain>.5f?source.Carryover(cue,Math.Min(last-cue,loud+150*ms)):null;
        return new SingerAttack{peak=cue+35*ms,rise=55*ms,hold=hold,End=cue+hold+650*ms,
            depth=(held!=null?.25f:loud>0?.36f:.25f)*sustain,transient=click,cueFrame=cue,held=held};
    }
    static SingerAttack Find(float[] pcm,int channels,int cue,float[] other,int sign){
        int frames=pcm.Length/channels;
        if(cue<0||cue>=frames)return null;
        int first=Math.Max(0,cue-6*ms),last=Math.Min(frames,cue+56*ms);
        int tail=Math.Min(frames,cue+134*ms);
        double peak=0,sum=0;int at=cue;
        for(int i=first;i<tail;i++){
            double framePeak=0;
            for(int c=0;c<channels;c++){
                int p=i*channels+c;
                framePeak=Math.Max(framePeak,Math.Abs(pcm[p]+(other==null?0:sign*other[p])));
            }
            if(i<last){
                if(framePeak>peak){peak=framePeak;at=i;}
            }else sum+=framePeak*framePeak;
        }
        if(peak<.065||tail-last<10*ms)return null;
        // A steady singer stays at unity. Ease into at most 3.5 dB of
        // attenuation when the leading peak towers over the following vowel.
        double normal=Math.Max(.065,3.6*Math.Sqrt(sum/(tail-last)));
        if(peak<=normal)return null;
        return new SingerAttack{peak=at,End=at+68*ms,depth=(float)(.33*Ease((float)Math.Min(1,peak/normal-1)))};
    }
    internal static SingerAttack[] ForTake(float[] voice,int channels,int[] cues,int origin,int[] overlaps=null,Arrangement replies=null,float replyMix=1){
        if((cues==null||cues.Length==0)&&(overlaps==null||overlaps.Length==0)&&replies==null)return null;
        var attacks=new System.Collections.Generic.List<SingerAttack>();
        if(cues!=null)foreach(int cue in cues){
            var attack=Find(voice,channels,cue-origin,null,0);
            if(attack!=null)attacks.Add(attack);
        }
        // A recorded note may also carry into that same backing entry.
        // Shape its tail only if it is still present, only in the final mix.
        if(overlaps!=null)foreach(int cue in overlaps){
            int at=cue-origin;
            double rms=Floor(voice,channels,at);
            if(rms<=.018)continue;
            int end=at+255*ms;
            if(cues!=null){
                int next=Array.BinarySearch(cues,cue);
                if(next<0)next=~next;
                if(next<cues.Length)end=Math.Min(end,cues[next]-origin);
            }
            if(end-at<35*ms)continue;
            attacks.Add(new SingerAttack{peak=at+Math.Min(75*ms,(end-at)/3),rise=Math.Min(75*ms,(end-at)/3),
                End=end,depth=.16f*Ease((float)Math.Min(1,(rms-.018)/.08))});
        }
        // Ease the end of the recorded lead into a preserved choir. Anchor to
        // song time so preview pages and punch-ins follow the same curve.
        var words=replies==null?null:replies.Words;
        if(words!=null&&replyMix>0)for(int i=0;i<words.Length;i++){
            var w=words[i];
            if(!w.HarmonyAfter||w.End<=w.Start)continue;
            int at=(int)Math.Round(w.End*Audio.Rate)-origin;
            int gap=i+1<words.Length?(int)Math.Round((words[i+1].Start-w.End)*Audio.Rate):2500*ms;
            if(gap<700*ms)continue;
            int before=Math.Min(280*ms,(int)((w.End-w.Start)*Audio.Rate*.55));
            int after=Math.Min(690*ms,gap*2/5);
            int end=at+Math.Min(2200*ms,gap-120*ms);
            if(end<=0||at-before>=voice.Length/channels)continue;
            int recover=Math.Min(740*ms,(end-at-after)/2);
            attacks.Add(new SingerAttack{peak=at+after,rise=before+after,
                hold=end-at-after-recover,End=end,depth=.51f*replyMix});
        }
        if(attacks.Count==0)return null;
        attacks.Sort((a,b)=>a.Begin.CompareTo(b.Begin));
        return attacks.ToArray();
    }
    internal static float TakeGain(SingerAttack[] attacks,ref int index,int frame){
        if(attacks==null)return 1;
        while(index<attacks.Length&&attacks[index].End<=frame)index++;
        float level=1;
        for(int i=index;i<attacks.Length&&frame>=attacks[i].Begin;i++)
            level=Math.Min(level,attacks[i].Gain(frame));
        return level;
    }
 }
 internal sealed class PartPipe {
    readonly PartAudio audio;internal volatile PartPlan Plan;
    PartPlan last;readonly float[] scratch=new float[4096],prior=new float[4096];
    internal int Stop;
    internal PartPipe(PartAudio source,PartPlan plan,int until){audio=source;last=Plan=plan;Stop=Math.Min(until,source.Frames);}
    internal InstrumentalSkips.PreviewMap Preview;
    // Shifted editor previews replace only the stereo source. Keep the
    // current audio device, source clock and any in-progress skip fade.
    internal volatile float[] Stereo;
    float[] lastStereo;
    float[] incoming;
    internal PartPipe(float[] backing,InstrumentalSkips.PreviewMap map){
        lastStereo=Stereo=backing;Stop=backing.Length/2;Preview=map;
    }
    void Fill(int start,float[] dst,int count,PartPlan plan,float[] stereo){
        if(audio==null)Array.Copy(stereo,2*start,dst,0,2*count);
        else audio.Mix(start,dst,count,plan);
    }
    void Mix(int start,float[] dst,int count,PartPlan plan,int jump,int phase,float[] stereo){
        Fill(start,dst,count,plan,stereo);
        if(jump==0)return;
        if(incoming==null)incoming=new float[scratch.Length];
        Fill(start+jump,incoming,count,plan,stereo);
        for(int i=Math.Max(0,-phase);i<count;i++){
            int t=phase+i;
            float mix=t>=2*Audio.Rate?1:InstrumentalSkips.FadeWeight(t,2*Audio.Rate);
            for(int j=i*2;j<i*2+2;j++)dst[j]=dst[j]*(1-mix)+incoming[j]*mix;
        }
    }
    internal int Read(int offset,byte[] bytes,float gain){
        int count=Math.Min(Stop-offset,Math.Min(bytes.Length/4,scratch.Length/2));if(count<=0)return 0;
        int jump=0,phase=0;
        if(Preview!=null){
            offset=Preview.Source(offset,count,Preferences.Data.SkipLongInstrumentals,out jump,out phase);
            count=Math.Min(count,Stop-offset);if(count<=0)return 0;
        }
        var current=Plan;var stereo=Stereo;
        Mix(offset,scratch,count,current,jump,phase,stereo);
        if(last!=current||lastStereo!=stereo){
            Mix(offset,prior,count,last,jump,phase,lastStereo);
            for(int i=0;i<count*2;i++)scratch[i]=prior[i]+(scratch[i]-prior[i])*(i/2+1)/(float)count;
            last=current;lastStereo=stereo;
        }
        return Audio.Pack(scratch,0,bytes,gain,count*2);
    }
 }
}
