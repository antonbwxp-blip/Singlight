using System;
using System.IO;

namespace VoiceRoom {
 // Immutable song-frame windows shared by full renders and live preview pages.
 internal sealed class LyricGate {
    const int Ms=Audio.Rate/1000,Attack=40*Ms,Release=70*Ms;
    readonly int[] windows;
    LyricGate(int[] pairs){windows=pairs;}
    internal static LyricGate Create(Arrangement score,int mode){
        if(score==null||score.Words==null||score.Words.Length==0)return null;
        var pairs=new System.Collections.Generic.List<int>();
        bool duet;
        foreach(var word in LyricStage.ShownLyrics(score,mode,out duet).Words){
            if(!(word.Start>=0&&word.End>word.Start&&word.End<=(int.MaxValue/Audio.Rate)-1))continue;
            // Preserve soft consonants, natural releases and quick breaths.
            int first=(int)Math.Round(word.Start*Audio.Rate)-140*Ms;
            int last=(int)Math.Round(word.End*Audio.Rate)+240*Ms;
            int n=pairs.Count;
            if(n>0&&first<=pairs[n-1])pairs[n-1]=Math.Max(pairs[n-1],last);
            else{pairs.Add(first);pairs.Add(last);}
        }
        return pairs.Count==0?null:new LyricGate(pairs.ToArray());
    }
    static void Ramp(float[] audio,int channels,int first,int length,bool up){
        int end=Math.Min(audio.Length/channels,first+length);
        for(int i=Math.Max(0,first);i<end;i++){
            float t=(float)(i-first)/length;
            if(!up)t=1-t;
            float gain=t*t*(3-2*t);
            for(int c=0;c<channels;c++)audio[i*channels+c]*=gain;
        }
    }
    internal void Apply(float[] audio,int channels,int origin,int margin=0){
        int count=audio.Length/channels,cursor=0;
        for(int k=0;k<windows.Length;k+=2){
            int first=windows[k]-origin-margin,last=windows[k+1]-origin+margin;
            if(last<=0)continue;
            if(first>=count)break;
            while(k+2<windows.Length&&windows[k+2]-origin-margin<=last){
                k+=2;last=windows[k+1]-origin+margin;
            }
            if(first>cursor)Array.Clear(audio,cursor*channels,(first-cursor)*channels);
            Ramp(audio,channels,first,Attack,true);
            Ramp(audio,channels,last-Release,Release,false);
            cursor=Math.Min(count,last);
            if(cursor==count)break;
        }
        if(cursor<count)Array.Clear(audio,cursor*channels,(count-cursor)*channels);
    }
 }

 internal class Settings {
    internal LyricGate Lyrics;
    public bool Trim=true,TrimMusic,AutoTiming;
    public int CutIn=-1,CutOut=-1;
    public bool Bypass;
    public int Tune=60;
    public Performance Study;
    public SingerProfile Personal;
    internal ReferenceSound Shape;
    internal PartPlan Parts;
    internal bool FixedTiming;
    public byte[] SongGuide;
    public byte[] Guide;
    public int GuideOffset;
    internal int[] SingerEntries,BackingOverlaps;
    internal int SongOrigin;
    // Round-trip delay in 48 kHz frames for this take. Delay is the
    // independent manual adjustment, in milliseconds.
    public int MicDelay;
    // Song frame at microphone start. Keep the raw take short and retain
    // the whole accompaniment for export, even after a late punch-in.
    internal int TakeStart;
    internal int CaptureOrigin{get{return TakeStart-MicDelay;}}
    public Effects Fx=Effects.Preset(0);
    public Settings Copy(){var s=(Settings)MemberwiseClone();s.Fx=Fx.Copy();return s;}
    // Keep the preset intact. The preview and final render consume the
    // same effective settings, including effects with automatic defaults.
    public Settings ForPlayback(){
        var s=Copy();var f=s.Fx;
        if(!f.AnyGroup)s.Bypass=true;
        if(!f.EssentialsOn){
            f.Wet=100;f.Fix=f.Rebuild=f.Follow=f.Reverb=f.Blend=s.Reduction=s.Tune=0;
        }
        if(!f.HarmoniesOn)f.Harmony=0;
        if(!f.MicrophoneOn){f.AutoEq=f.SmartEq=f.Adapt=f.Declip=0;s.Personal=null;}
        if(!f.DynamicsOn)f.Body=f.Clarity=f.Air=f.Comp=f.Ess=f.Level=0;
        if(!f.SpaceOn){f.Drive=f.Width=f.Echo=0;f.Decay=110;f.Time=240;}
        return s;
    }
    public int Voice=100;
    public int Reduction=68,Music=65,Delay=0;
 }
 internal class Result {
    public int From,To,MixFrom,Shift,VocalChannels=1,DetectedFrom,DetectedTo;
    public double Peak;
    public bool Quiet;
    internal LyricGate Lyrics;
    internal int LyricDelay;
    public byte[] ReferenceGuide;
    public TakeAnalysis Analysis;
    public Performance Study;
    public double MatchDry=1,MatchWet=1;
    public double InputGain=1,OutputGain=1,MusicGain=1;
    public int GuideNudge,AutoShift;
    public TakeAnalysis Profile;
    public VoiceMask.Profile NoiseProfile=new VoiceMask.Profile();
    public float[] Vocal,Mix;
 }
 internal static class Master {
    const int R=Audio.Rate,B=480;
    static double Limit(double a,double min,double max){return Math.Min(max,Math.Max(min,a));}
    static double[] Levels(float[] v,int step){
        var rms=new double[(v.Length+step-1)/step];for(int j=0;j<rms.Length;j++){
            double sum=0;int end=Math.Min(v.Length,(j+1)*step);
            for(int i=j*step;i<end;i++)sum+=v[i]*v[i];
            rms[j]=Math.Sqrt(sum/step);
        }
        return rms;
    }
    internal static double RefLevel(float[] v){
        var levels=Levels(v,2400);Array.Sort(levels);int above=Array.BinarySearch(levels,levels[levels.Length-1]*.035);
        if(above<0)above=~above;
        return Math.Max(.00001,levels[Math.Min(levels.Length-1,above+(int)((levels.Length-above)*.76))]);
    }
    // A run of energy is required at either boundary. A stray impulse is insufficient.
    static int FindEdge(double[] a,double gate,bool reverse){
        int n=a.Length;
        for(int i=0;i<n;i++){
            if(a[reverse?n-1-i:i]<gate)continue;
            int on=0;for(int j=i;j<Math.Min(n,i+14);j++)if(a[reverse?n-1-j:j]>=gate)on++;
            if(on>=8){
                int start=i;
                for(int j=i-1;j>=Math.Max(0,i-28);j--){
                    if(a[reverse?n-1-j:j]<gate*.52)break;start=j;
                }
                // Protect breaths, soft attacks and the last syllable. Still stop at
                // an isolated loud click instead of pulling it into the vocal.
                int pad=reverse?50:30;
                for(int j=start-1;j>=Math.Max(0,start-pad);j--){
                    if(a[reverse?n-1-j:j]>gate*1.5)return j+1;
                }
                return Math.Max(0,start-pad);
            }
        }
        return -1;
    }
    internal static Result Bounds(float[] v,bool trim){
        var r=new Result{To=v.Length};
        var a=Levels(v,B);var ranked=(double[])a.Clone();Array.Sort(ranked);
        foreach(float s in v)r.Peak=Math.Max(r.Peak,Math.Abs(s));
        double top=ranked[Math.Max(0,Math.Min(a.Length-1,(int)(a.Length*.985)))];
        double background=ranked[a.Length/8];
        double gate=Math.Max(.00065,Math.Max(top*.028,Math.Min(background*2.4,top*.63)));
        if(top<.001&&ranked[a.Length-1]>.001)gate=Math.Max(.00065,ranked[a.Length-1]*.02);
        int left=FindEdge(a,gate,false),right=FindEdge(a,gate,true);
        r.Quiet=left<0||right<0||r.Peak<.002;
        if(!r.Quiet&&trim&&v.Length-(left+right)*B>R*.10){
            r.From=left*B;r.To=v.Length-right*B;
        }
        return r;
    }
    static void Fade(float[] x,int channels){
        int n=x.Length/channels,l=Math.Min(n/2,720),r=Math.Min(n/2,1920);
        for(int i=0;i<l;i++)for(int k=0;k<channels;k++)x[i*channels+k]*=(float)(.5-.5*Math.Cos(Math.PI*i/l));
        for(int i=0;i<r;i++)for(int k=0;k<channels;k++)x[(n-i-1)*channels+k]*=(float)(.5-.5*Math.Cos(Math.PI*i/r));
    }
    // Look ahead in 5 ms blocks and keep a smooth release. Linked channels preserve the stereo image.
    static void Finish(float[] x,int ch,double gain){
        int step=240*ch;double[] peaks=new double[(x.Length+step-1)/step+1];
        for(int b=0;b<peaks.Length-1;b++){
            double p=0;for(int i=b*step;i<Math.Min(x.Length,(b+1)*step);i++)p=Math.Max(p,Math.Abs(x[i]));peaks[b]=p;
        }
        double g=Math.Min(gain,.875/(peaks[0]+1e-9));
        for(int j=0;j<peaks.Length-1;j++){
            double desired=Math.Min(gain,.875/(Math.Max(peaks[j],peaks[j+1])+1e-9));
            double to=desired<g?desired:g+.048*(desired-g);
            for(int i=0;i<step&&j*step+i<x.Length;i++)x[j*step+i]*=(float)(g+(to-g)*(i/ ch+1)/(step/ch));
            g=to;
        }
        Fade(x,ch);
    }
    // The guide has one pitch sample per 20 ms, including the video count-in.
    // Estimate consistent lead/lag only, never stretch an individual syllable.
    internal static int GuideShift(float[] input,byte[] guide,int delay){
        if(guide==null||input.Length<3*R)return 0;
        var energy=Levels(input,960);
        double gate=Math.Max(.001,RefLevel(input)*.22);
        int best=0,blocks=(int)Math.Round(delay/960.0);double peak=0,baseline=0;
        for(int shift=-8;shift<=8;shift++){
            double common=0,v=0,g=0;int starts=0;
            for(int k=2;k<energy.Length;k++){
                int t=k+shift+blocks;
                if(t<2||t>=guide.Length)continue;
                bool sung=energy[k]>gate,reference=guide[t]!=0;
                if(sung)v++;if(reference)g++;
                if(sung&&reference)common++;
                if(reference&&guide[t-1]==0&&guide[t-2]==0)starts++;
            }
            if(starts<4||Math.Min(g,v)<60)continue;
            double score=2*common/(v+g);
            if(shift==0)baseline=score;
            if(score>peak){peak=score;best=shift;}
        }
        return peak>.55&&peak-baseline>.035?best*960:0;
    }
    static void BlendDry(float[] wet,float[] dry,double ratio){
        for(int i=0;i<wet.Length;i++)wet[i]=(float)(dry[i]+ratio*(wet[i]-dry[i]));
    }
    public static Result Render(float[] raw,float[] backing,Settings settings,Action<int> progress,Result reference=null,int clock=0){
        bool preview=reference!=null;
        settings=settings.ForPlayback();
        settings.GuideOffset+=settings.CaptureOrigin;
        double wet=settings.Bypass?0:Limit(settings.Fx.Wet*.01,0,1);
        bool dryOnly=wet==0;
        if(raw.Length<R/6)throw new Exception("This take is too short. Record for at least a second.");
        var fx=settings.Fx;var analysis=new TakeAnalysis();
        // GuideOffset already includes the aligned page start during streaming.
        int lyricOrigin=settings.GuideOffset+settings.Delay*48;
        var gate=settings.Lyrics;
        if(gate!=null){
            raw=(float[])raw.Clone();
            // Keep room for the automatic timing correction before it is known.
            // Remove waiting noise before trim, voice analysis and effects.
            gate.Apply(raw,1,lyricOrigin,settings.AutoTiming&&!preview?160*48:0);
        }
        var filtered=dryOnly?raw:(float[])raw.Clone();
        double rescue=dryOnly?0:Limit(Math.Max(fx.Fix,fx.Rebuild)*.01,0,1);
        double follow=dryOnly||settings.Shape==null&&settings.SongGuide==null&&settings.Guide==null?0:Limit(fx.Follow*.01,0,1);
        if(rescue>0)VoiceRepair.RepairDropouts(filtered,rescue);
        if(!dryOnly)Smart.Repair(filtered,fx.Declip,analysis);double lp=0,lp2=0;
        if(!dryOnly&&fx.MicrophoneOn)for(int i=0;i<raw.Length;i++){
            lp+=.0072*(filtered[i]-lp);double s=filtered[i]-lp;lp2+=.0072*(s-lp2);filtered[i]=(float)(s-lp2);
        }
        var r=Bounds(filtered,true);r.Lyrics=gate;r.LyricDelay=settings.Delay;r.Peak=0;
        r.DetectedFrom=r.From;r.DetectedTo=r.To;
        if(!settings.Trim){r.From=0;r.To=raw.Length;}
        else if(settings.CutIn>=0&&settings.CutOut>settings.CutIn&&settings.CutOut<=raw.Length){
            r.From=settings.CutIn;r.To=settings.CutOut;
        }
        foreach(var s in raw)r.Peak=Math.Max(r.Peak,Math.Abs(s));
        progress(8);
        r.Analysis=dryOnly?null:analysis;r.Profile=analysis;
        int reduction=preview?Smart.ApplyProfile(reference.Profile,fx,settings.Reduction,analysis):
            r.Quiet?settings.Reduction:Smart.Inspect(filtered,r.From,r.To,fx,settings.Reduction,analysis);
        if(!dryOnly&&settings.Personal!=null)settings.Personal.Apply(fx,analysis);
        double strength=reduction*.01;
        double wetNoise=settings.Reduction==0?0:fx.NoiseWet*.01;
        float[] cleaned=!dryOnly&&strength>0&&wetNoise>0?new VoiceMask().Clean(filtered,strength,progress,preview&&reference.NoiseProfile.Low!=null?reference.NoiseProfile:r.NoiseProfile):filtered;
        if(cleaned!=filtered&&wetNoise<1)BlendDry(cleaned,filtered,wetNoise);
        r.ReferenceGuide=settings.SongGuide??settings.Guide;
        r.Study=preview?reference.Study:settings.Study??Performance.Listen(raw,settings.SongGuide??settings.Guide,settings.GuideOffset);
        // Correct only a steady lead/lag supported independently by voice
        // onsets and the melody guide. Never transfer a prior take's offset.
        if(!preview&&backing!=null&&r.ReferenceGuide!=null){
            r.GuideNudge=GuideShift(filtered,r.ReferenceGuide,settings.GuideOffset);
            r.AutoShift=48*MixAdvice.Timing(r.Study,r.GuideNudge,0);
        }
        int nudge=settings.AutoTiming&&settings.Delay==0?r.AutoShift:0;
        var part=new float[r.To-r.From];Array.Copy(cleaned,r.From,part,0,part.Length);
        lyricOrigin+=r.From+nudge;
        if(gate!=null&&settings.AutoTiming&&!preview)gate.Apply(part,1,lyricOrigin);
        progress(76);
        if(dryOnly){r.Vocal=part;if(!preview)r.InputGain=Limit(.13/RefLevel(part),.06,15);}
        else{
            int songAt=r.From+settings.Delay*48+settings.GuideOffset+nudge;
            double pitchWet=settings.Tune==0?0:fx.TuneWet*.01;
            if(preview?!reference.Quiet:!r.Quiet)Smart.Equalize(part,fx,analysis);
            byte[] melody=settings.Guide;
            if(follow>0&&!settings.FixedTiming&&settings.Delay==0){
                var timing=settings.SongGuide??melody;
                if(timing!=null)VoiceRepair.AlignPhrases(part,timing,songAt,follow,settings.Parts);
            }
            if(pitchWet>0){
                var before=pitchWet<1?(float[])part.Clone():null;
                Pitch.Correct(part,settings.Tune*.01,melody,songAt,follow,settings.Parts);
                if(before!=null)BlendDry(part,before,pitchWet);
            }
            if(rescue>0&&fx.DynamicsOn){
                // Level uneven phrases, control bright consonants, and balance low mids.
                var before=(float[])part.Clone();
                var correct=new Effects{Level=64,Comp=36,Ess=48,Body=-1,Clarity=1};
                VocalProcessor.Tone(part,correct,1);
                BlendDry(part,before,rescue);
            }
            r.InputGain=preview?reference.InputGain:Limit(.13/RefLevel(part),.06,15);
            VocalProcessor.Tone(part,fx,r.InputGain);
            if(follow>0&&settings.Shape!=null)settings.Shape.Shape(part,songAt,settings.Parts,follow,fx.Reverb>0);
            Fade(part,1);
            progress(81);
            r.Vocal=VocalProcessor.Space(part,fx,out r.VocalChannels,clock,preview,settings.Shape,songAt);
            if(fx.Harmony>0&&r.Study!=null)Pitch.Harmonize(part,r.Vocal,fx.HarmonyMode,r.Study.Key,fx.Harmony);
            r.OutputGain=preview?reference.OutputGain:Limit(.149/RefLevel(r.Vocal),.12,4);
            Finish(r.Vocal,r.VocalChannels,r.OutputGain);
            if(wet<1){
                // Parallel bus. The dry take is mono and time-aligned, with
                // silence under any wet reverb tail. Never blend the backing.
                for(int i=0;i<r.Vocal.Length;i++){
                    int t=r.From+i/r.VocalChannels;
                    double original=t<r.To?raw[t]:0;
                    r.Vocal[i]=(float)(original*(1-wet)+wet*r.Vocal[i]);
                }
            }
        }
        // Catch the parallel dry path and fade out long echo/reverb tails.
        if(gate!=null&&!dryOnly)gate.Apply(r.Vocal,r.VocalChannels,lyricOrigin,80*48);
        // Preview matching can only turn the louder signal down.
        // Compare the same trimmed passage and link stereo channels.
        if(!preview&&!dryOnly&&!r.Quiet){
            double dry=0,wetPower=0;
            for(int i=r.From;i<r.To;i++){
                dry+=raw[i]*raw[i];
                for(int c=0;c<r.VocalChannels;c++){
                    double sample=r.Vocal[(i-r.From)*r.VocalChannels+c];wetPower+=sample*sample/r.VocalChannels;
                }
            }
            if(dry>1e-6&&wetPower>1e-6){
                r.MatchDry=Math.Min(1,Math.Sqrt(wetPower/dry));r.MatchWet=Math.Min(1,Math.Sqrt(dry/wetPower));
            }
        }
        progress(89);
        if(backing!=null){
            int shift=(int)(settings.Delay*(R/1000.0))+nudge+settings.CaptureOrigin;
            int at=r.From+shift;
            int musicFrames=Math.Min(backing.Length/2,raw.Length+settings.TakeStart);
            int voiceFrames=r.Vocal.Length/r.VocalChannels;
            int frames=Math.Max(musicFrames,voiceFrames+at);
            int begin=0,end=musicFrames;
            if(settings.Trim){
                // Preserve instrumental intros, breaks and outros. Drop empty track padding.
                while(begin<end&&Math.Max(Math.Abs(backing[begin*2]),Math.Abs(backing[begin*2+1]))<.00055)begin++;
                while(end>begin&&Math.Max(Math.Abs(backing[end*2-2]),Math.Abs(backing[end*2-1]))<.00055)end--;
                begin=Math.Max(0,Math.Min(at,begin-4800));frames=Math.Max(at+voiceFrames,Math.Min(musicFrames,end+7200));
            }
            if(settings.Trim&&settings.TrimMusic&&settings.CutIn>=0){
                begin=Math.Max(0,at);frames=Math.Max(begin+1,r.To+shift);
            }
            r.MixFrom=begin;r.Shift=shift;
            frames=Math.Max(frames,begin+1);r.Mix=new float[(frames-begin)*2];
            r.MusicGain=preview?reference.MusicGain:Limit(.14/RefLevel(backing),.14,4);
            double mg=r.MusicGain*settings.Music/80.0;
            double blend=wet*fx.Blend*.01,voicePower=0,musicPower=0,adapt=1;
            double[] bass=new double[2],roomL=new double[1397],roomR=new double[1699];
            // Only the mixed vocal gets this correction. Keep the original
            // take, the separate mastered vocal and the instrumental intact.
            var attacks=SingerAttack.ForTake(r.Vocal,r.VocalChannels,settings.SingerEntries,settings.SongOrigin+at,settings.BackingOverlaps);
            int entry=0;
            for(int j=begin;j<frames;j++){
                float switchGain=SingerAttack.TakeGain(attacks,ref entry,j-at);
                // Stereo-linked envelopes keep the vocal image centered. Corrections
                // are bounded and slow so that phrase dynamics remain intact.
                if(blend>0&&j%240==0){
                    double target=Limit(Math.Sqrt((musicPower+.0018)/(voicePower+.002)),.57,1.23);
                    adapt+=.04*(target-adapt);
                }
                for(int ch=0;ch<2;ch++){
                    double voice=j>=at&&j-at<voiceFrames?r.Vocal[(j-at)*r.VocalChannels+(r.VocalChannels==1?0:ch)]:0;
                    double music=j<musicFrames?mg*backing[2*j+ch]:0;
                    if(blend>0){
                        voicePower+=.000075*(voice*voice-voicePower);
                        musicPower+=.000053*(music*music-musicPower);
                        bass[ch]+=.033*(voice-bass[ch]);
                        double[] room=ch==0?roomL:roomR;int k=j%room.Length;
                        double reflection=room[k];room[k]=(voice-bass[ch])+.24*reflection;
                        double amount=Math.Min(1,musicPower*62);
                        voice+=blend*((adapt-1)*voice-.145*amount*bass[ch]+.085*reflection);
                    }
                    r.Mix[(j-begin)*2+ch]=(float)(voice*switchGain*settings.Voice*.01+music);
                }
            }
            if(blend>0&&settings.Shape!=null&&settings.Music>0&&settings.Voice>0)
                settings.Shape.Match(r.Mix,begin+settings.SongOrigin,blend);
            Finish(r.Mix,2,.91);
        }
        progress(96);return r;
    }
 }
}
