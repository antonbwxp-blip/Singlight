using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Singlight;
using System.Collections.Generic;
namespace VoiceRoom {
 internal class PartChecks {
    internal static void Must(bool b,string what){if(!b)throw new Exception(what);}
    internal static string[] files;
    static string[] search(string path){return Directory.GetFiles(path,"*.singlight",SearchOption.AllDirectories);}
    static void Text(){
        var map=SingerCredits.Align("north of home I see the stars we can fly again".Split(' '),"[Verse 1: Ana]\nnorth of home I see the stars\n[Chorus: Ben & Ana]\nwe can fly again");
        Must(map!=null&&map.Names[2]=="Ana"&&map.Names[7]=="Ben & Ana"&&map.Named==11,"section alignment");
        map=SingerCredits.Align("בוא נצא ביחד כי שמש בחוץ ועכשיו הזמן".Split(' '),"[בית 1: רון]\nבוא נצא ביחד כי שמש בחוץ\n[פזמון: דנה]\nועכשיו הזמן");
        Must(map!=null&&map.Names[0]=="רון"&&map.Names[7]=="דנה","Hebrew");
        map=SingerCredits.Align("we go home then we go home tomorrow".Split(' '),"[A]\nwe go home then\n[B]\nwe go home tomorrow");
        Must(map!=null&&map.Names[0]=="A"&&map.Names[4]=="B","independent repeated lines");
        Must(SingerCredits.Align("we go home then we go home tomorrow".Split(' '),"[Wrong]\nwrong song we are alone") == null,"wrong song");
        var replies=Lyrics.GatherCredits(new Project{Artist="Ana/Ben",Title="R.I.P. (feat. Ben)",Duration=200},CancellationToken.None,(url,ct)=>{
            if(url.Contains("/Ana-rip-lyrics"))return "<div data-lyrics-container='true'>(Verse: Ana)<br>we go home then<br>[Chorus: Ben]<br>we go home tomorrow</div>";
            if(url.Contains("lirik.web.id"))return "<h1>Lirik Lagu Ana R I P</h1>[Verse: Ana]<br>we go home then<br>[Chorus: Ben]<br>we go home tomorrow</article>";
            throw new IOException();
        });
        Must(replies.Length==2&&SingerCredits.Best("we go home then we go home tomorrow".Split(' '),replies).Named==8,"deep lookup fallback");
        string raw=Lyrics.GeniusRaw("<div data-lyrics-container=\"true\"><b>[Verse 1: Ana]</b><br/>we go home then<br/>[Verse 2: Ben]<br/>we go home tomorrow</div>");
        map=SingerCredits.Align("we go home then we go home tomorrow".Split(' '),raw);
        Must(map!=null&&map.Names[4]=="Ben","Genius parser");
        var a=Arrangement.Create(new Project{Duration=8,Lines=new List<Line>{new Line(0,2,"we go home"),new Line(2,4,"send us away"),new Line(4,6,"we go home")}});
        Must(a.Assign(1,1,PartRole.Backing)==1&&a.Words[7].Role==PartRole.Me&&a.Words[4].Role==PartRole.Me,"repeated words remain independent");
        a.Edit(1,"get back",.5,1.5,8);Must(a.Words.Length==10&&a.Words[1].End==1&&a.Words[3].Start==1.5,"word edit");
        var full=new PartAudio{Music=Enumerable.Repeat(.04f,96000*8).ToArray(),Lead=Enumerable.Repeat(.4f,96000*8).ToArray(),Backing=Enumerable.Repeat(.1f,96000*8).ToArray()};
        a.Words[3].Role=PartRole.Muted;a.Words[4].Role=PartRole.Together;
        var pcm=full.Render(new PartPlan(a,0,true));Must(Math.Abs(pcm[6000]-.04)<.001&&Math.Abs(pcm[75000]-.54)<.001&&Math.Abs(pcm[170000]-.04)<.001&&Math.Abs(pcm[211000]-.54)<.001,"mix levels");
        Must(Arrangement.RoleFor(PartRole.Muted)==PartRole.Me&&Arrangement.RoleFor(PartRole.Original)==PartRole.Backing&&Arrangement.RoleFor(PartRole.Together)==PartRole.Backing,"legacy mapping");
        foreach(var word in a.Words.Where(w=>Arrangement.RoleFor(w.Role)==PartRole.Me))
            for(int i=(int)Math.Ceiling(word.Start*Audio.Rate);i<word.End*Audio.Rate;i++)Must(pcm[i*2]==.04f,"vocals inside Me");
        var broken=a.Copy();broken.Words[1].BreakBefore=true;
        Must(broken.Rows().Count()==4&&broken.Rows().First().Count==1,"split line");
        broken.Edit(1,"get up",.50,1.0,8);
        Must(broken.Words[1].BreakBefore&&!broken.Words[2].BreakBefore,"break duplication");
        for(int i=1;i<pcm.Length;i++)Must(Math.Abs(pcm[i]-pcm[i-1])<.002,"ramp discontinuity");
        a.Words[0].Role=PartRole.Backing;
        var voicesOnly=new PartPlan(a,0,true);var independent=new PartPlan(a,0,false);
        Must(voicesOnly.Main[0]==1&&voicesOnly.Harmony[0]==1&&independent.Main[0]==0&&independent.Harmony[0]==1,"native backing balance");
        var pipe=new PartPipe(full,new PartPlan(a),2000);
        Must(pipe.Read(0,new byte[1920],1)==1920&&pipe.Read(1910,new byte[1920],1)==360&&pipe.Read(2000,new byte[1920],1)==0,"sample-accurate range");
        Console.WriteLine("PASS singer labels, Hebrew, repeats, word edits, smooth transitions and role levels");
    }
    static void SwitchChecks(){
        const int ms=Audio.Rate/1000;
        var song=Arrangement.Create(new Project{Duration=2,Lines=new List<Line>{
            new Line(0,.5,"alpha"),new Line(.5,.7,"beta"),new Line(.7,1,"gamma"),new Line(1,2,"delta")}});
        song.Assign(1,2,PartRole.Backing);
        var bed=Enumerable.Repeat(.04f,Audio.Rate*4).ToArray();
        var original=Enumerable.Repeat(.10f,bed.Length).ToArray();
        var source=new PartAudio{Music=bed,Original=original,Shared=true};
        var steady=new PartPlan(song,0,true,source);
        Must(steady.MyEntries.SequenceEqual(new[]{1000*ms})&&steady.Guards.All(g=>g==null),"steady vocal modified");
        var output=source.Render(steady);
        for(int i=0;i<source.Frames;i++){
            if(i<500*ms||i>=1000*ms)Must(output[2*i]==bed[2*i],"Me changed");
            if(i>=538*ms&&i<=974*ms)Must(output[2*i]==original[2*i],"fade during one singer");
            if(i>0)Must(Math.Abs(output[2*i]-output[2*i-2])<.00009,"hard boundary");
        }
        Must(Math.Abs(output[2*519*ms]-.07)<.00001&&Math.Abs(output[2*987*ms]-.07)<.00001,"fade lengths");
        int spike=544*ms;
        original[spike*2]=.64f;
        var guarded=new PartPlan(song,0,true,source);
        output=source.Render(guarded);
        var excerpt=new float[4096];source.Mix(spike-1400,excerpt,2048,guarded);
        Must(excerpt.SequenceEqual(output.Skip(2*(spike-1400)).Take(excerpt.Length)),"seek envelope mismatch");
        double ratio=(output[2*spike]-.04)/.60;
        Must(Math.Abs(ratio-.67)<.001&&Math.Abs((output[2*spike+1]-.04)/.06-ratio)<.001,"stereo-linked backing attack");
        Must(output[2*630*ms]==original[2*630*ms],"backing release");
        var stems=new PartAudio{Music=bed,Lead=new float[bed.Length],Backing=original.Select(x=>x-.04f).ToArray()};
        var separate=stems.Render(new PartPlan(song,0,false,stems));
        Must(Math.Abs(separate[spike*2]-output[spike*2])<.00001,"stem attack");
        var take=Enumerable.Repeat(.04f,2*Audio.Rate).ToArray();
        int at=1025*ms;take[at]=.55f;take[1450*ms]=.55f;
        var untouched=(float[])take.Clone();
        var config=new Settings{Bypass=true,Trim=false,Delay=15,Music=0,Voice=100};
        var plain=Master.Render(take,bed,config,p=>{});
        config.SingerEntries=guarded.MyEntries;
        var mixed=Master.Render(take,bed,config,p=>{});
        int p0=(at+15*ms)*2,p1=(1450+15)*ms*2;
        double micRatio=mixed.Mix[p0]/plain.Mix[p0];
        Must(Math.Abs(micRatio-.67)<.001&&plain.Mix[p1]==mixed.Mix[p1],"take attack and timing");
        Must(take.SequenceEqual(untouched)&&mixed.Vocal.SequenceEqual(plain.Vocal),"recording modified");
        config.SongOrigin=300*ms;config.Delay=0;
        var page=Master.Render(take.Skip(285*ms).ToArray(),bed.Skip(600*ms).ToArray(),config,p=>{},plain);
        Must(Math.Abs(page.Mix[p0-600*ms]-mixed.Mix[p0])<.00001,"preview origin");
        Console.WriteLine("PASS 38/26 ms fades, seek, separate stems and reduction at test peaks {0:F2} / {1:F2} dB",20*Math.Log10(ratio),20*Math.Log10(micRatio));
    }
    static void SustainChecks(){
        int r=Audio.Rate;
        var song=Arrangement.Create(new Project{Duration=4,Lines=new List<Line>{
            new Line(0,1,"before"),new Line(1,2,"during"),new Line(2,3,"again"),new Line(3,4,"after")}});
        song.Assign(1,2,PartRole.Backing);
        var voice=Enumerable.Range(0,r*4).Select(i=>(float)(.20*Math.Sin(i*2*Math.PI*180/r))).ToArray();
        var bed=Enumerable.Repeat(.04f,r*8).ToArray();
        var songMix=bed.Select((v,i)=>v+voice[i/2]).ToArray();
        var audio=new PartAudio{Music=bed,Original=songMix,Shared=true};
        var plan=new PartPlan(song,0,true,audio);
        var output=audio.Render(plan);
        Must(plan.Overlaps.SequenceEqual(new[]{r})&&plan.Stops[1]-r>=r*.15,"sustained handoff");
        Must(plan.Starts[3]<3*r-r*.08&&plan.Stops[3]==3*r,"smooth release");
        Must(output.Take(2*r).All(v=>v==.04f)&&output.Skip(6*r).All(v=>v==.04f),"bleed into Me");
        int at=r+r/4+35;
        Must(Math.Abs((output[2*at]-.04)/voice[at]-.64)<.001,"controlled vocal overlap");
        var block=new float[4096];audio.Mix(r+2311,block,2048,plan);
        Must(block.SequenceEqual(output.Skip(2*(r+2311)).Take(block.Length)),"handoff seek");
        var config=new Settings{Trim=false,Bypass=true,Music=0,Voice=100};
        var raw=Master.Render(voice,bed,config,n=>{});
        config.BackingOverlaps=plan.Overlaps;config.SingerEntries=plan.MyEntries;
        var smooth=Master.Render(voice,bed,config,n=>{});
        int entry=r+75*48+20;
        Must(Math.Abs(smooth.Mix[2*entry]/raw.Mix[2*entry]-.84)<.001&&smooth.Vocal.SequenceEqual(raw.Vocal),"mic overlap");
        Must(smooth.Mix.Take(2*r).SequenceEqual(raw.Mix.Take(2*r))&&smooth.Mix.Skip(3*r).SequenceEqual(raw.Mix.Skip(3*r)),"unrelated audio");
        Array.Clear(songMix,0,2*r);
        Must(new PartPlan(song,0,true,audio).Overlaps.Length==0,"fresh singer onset");
        Console.WriteLine("PASS sustained overlap, release, mic tail, protection of unrelated audio");
    }
    static void IntroChecks(){
        const int r=Audio.Rate;
        Must(Studio.IntroCue(false,19,25)==0&&Studio.IntroCue(true,9.9,20)==0&&Studio.IntroCue(true,100,17)==0,"intro bypass");
        Must(Studio.IntroCue(true,10,20,3)==9*r&&Studio.IntroCue(true,12.25,18)==8*r+r/4,"intro cue");
        var voice=new float[2*r];voice[r]=.13f;
        var bed=Enumerable.Repeat(.04f,r*2*10).ToArray();
        var cfg=new Settings{Bypass=true,Trim=false,TakeStart=6*r,MicDelay=480,Delay=5,Music=0};
        var test=Master.Render(voice,bed,cfg,n=>{});
        int mark=7*r-240;
        Must(test.MixFrom==0&&test.Shift==6*r-240&&test.Mix.Length==16*r&&test.Vocal.Length==voice.Length,"take duration");
        Must(test.Mix[mark*2]>.1f&&test.Mix[(mark-1)*2]==0,"mic sample offset");
        cfg.Voice=0;cfg.Music=80;
        var whole=Master.Render(voice,bed,cfg,n=>{});
        Must(whole.Mix[r/5]>0&&whole.Mix[whole.Mix.Length-r/5]==whole.Mix[r/5],"intro or end of backing lost");
        cfg.Trim=true;cfg.TrimMusic=true;cfg.CutIn=r/2;cfg.CutOut=3*r/2;
        var clipped=Master.Render(voice,bed,cfg,n=>{});
        Must(clipped.MixFrom==clipped.From+test.Shift&&clipped.Mix.Length==2*(clipped.To-clipped.From),"explicit trim");
        Console.WriteLine("PASS intro opt-in, cue, video countdown, calibration, timeline, preserved music and manual trim");
    }
    static void SpectrumChecks(){
        var levels=new RecordSpectrum();
        var left=new float[2048];var right=new float[2048];
        var ring=new OutputWindow(2,200000);
        var bytes=new byte[3840];
        for(int j=0;j<26;j++){
            for(int i=0;i<960;i++){
                int time=i+j*960;
                short x=(short)(14000*Math.Sin(2*Math.PI*time*(j<20?70:5700)/48000));
                bytes[i*4]=(byte)x;bytes[i*4+1]=(byte)(x>>8);
                bytes[i*4+2]=(byte)(-x);bytes[i*4+3]=(byte)((-x)>>8);
            }
            ring.Write(bytes,bytes.Length);
        }
        int cursor=200000+1920*18;
        ring.Read(cursor,left,right);
        Must(left.Any(v=>v>.4)&&left.Zip(right,(l,r)=>l+r).All(x=>x==0),"stereo ring wrap");
        levels.Sample(ring,cursor,1);
        Must(levels.Bass>.9&&levels.Level.Take(6).Max()>.85&&levels.Level.Skip(20).Max()<.02,"bass vs queued treble");
        levels.Sample(ring,200000+1920*23,1);
        Must(levels.Bass<.01&&levels.Level.Skip(32).Max()>.85,"treble on the played frame");
        levels.Sample(new OutputWindow(1,0),0,2);
        Must(levels.Level.Max()<.001,"silent playback");
        Console.WriteLine("PASS spectrum timing, wrapped output, stereo phase, bass, treble and silence");
    }
    static void OverlapChecks(){
        int r=Audio.Rate;
        var words=Arrangement.Create(new Project{Duration=4,Lines=new List<Line>{
            new Line(0,1,"first"),new Line(1,1.06,"a"),new Line(1.06,2.2,"longer"),
            new Line(2.2,2.9,"phrase"),new Line(2.9,3.1,"switch"),new Line(3.1,3.16,"short"),new Line(3.16,4,"last")}});
        words.Assign(1,3,PartRole.Backing);words.Assign(5,5,PartRole.Backing);
        var bed=new float[8*r];var song=new float[bed.Length];
        for(int i=0;i<4*r;i++){
            double t=i*2*Math.PI/r;
            float shared=(float)(.20*Math.Sin(t*880)+.105*Math.Sin(t*(i<r?390:320)));
            float side=(float)(.04*Math.Sin(t*740));
            bed[2*i]=bed[2*i+1]=(float)(.08*Math.Sin(t*95));
            song[2*i]=bed[2*i]+shared+side;song[2*i+1]=bed[2*i]+shared-side;
        }
        var source=new PartAudio{Original=song,Music=bed,Shared=true};
        var plan=new PartPlan(words,0,true,source);
        var output=source.Render(plan);
        Must(plan.Stops[1]-r>r*.20&&plan.Stops[5]-plan.Starts[5]<=r*.03,"ramp through continuation or isolated word");
        double old=0,fresh=0;
        for(int i=r+r/2;i<2*r;i++){
            double t=i*2*Math.PI/r;
            double voice=(output[2*i]+output[2*i+1])*.5-bed[2*i];
            old+=voice*Math.Sin(t*880);fresh+=voice*Math.Sin(t*320);
            double wanted=(song[2*i]-song[2*i+1])*plan.Guards[1].Gain(i);
            Must(Math.Abs(output[2*i]-output[2*i+1]-wanted)<.00001,"side affected by held-note correction");
        }
        Must(old*4/r<.080&&fresh*4/r>.07,"held note vs new voice "+old*4/r+"/"+fresh*4/r);
        var piece=new float[8192];source.Mix(r+18742,piece,4096,plan);
        Must(piece.SequenceEqual(output.Skip(2*(r+18742)).Take(piece.Length)),"held voice seek");
        Must(source.Render(new PartPlan(words,0,true,source)).SequenceEqual(output),"repeated playback");
        Must(source.Reference(1).SequenceEqual(song),"reference intact");
        for(int i=0;i<4*r;i++)if(i<r||i>=3.16*r||i>=2.9*r&&i<3.1*r)
            Must(output[2*i]==bed[2*i]&&output[2*i+1]==bed[2*i+1],"unexpected backing on Me");
        var solo=new float[bed.Length];
        for(int i=0;i<4*r;i++){
            double t=i*2*Math.PI/r;
            solo[i*2]=solo[i*2+1]=bed[i*2]+(float)(.19*Math.Sin(t*440)+.11*Math.Sin(t*880));
        }
        Must(HeldVoice.Analyze(new PartAudio{Music=bed,Original=solo,Shared=true},r,r)==null,"steady solo incorrectly treated as a duet");
        Console.WriteLine("PASS held note vs new syllable, solo harmonics, cache, short words, seek and reference");
    }
    static void SignalChecks(){
        SwitchChecks();SustainChecks();OverlapChecks();SpectrumChecks();IntroChecks();
        {
        var syncGuide=new byte[150+50*30];var p=new Project{Duration=30,LyricSource="Imported LRC"};
        foreach(int time in new[]{2,5,10,14,20,24}){
            p.Lines.Add(new Line(time,time+2,"test word"){Marks=new[]{0.0,.4},Singer=2});
            for(int j=0;j<43;j++)syncGuide[150+time*50+22+j]=128;
        }
        p.PitchGuide=Convert.ToBase64String(syncGuide);
        Must(AutoSync.Align(p)&&Math.Abs(p.Lines.First().A-2.4)<.001&&p.Lines.All(l=>l.Marks[1]==.4&&l.Singer==2),"automatic sync");
        Must(!AutoSync.Align(p),"double offset");p.LyricSource="Editor";
        p.Lines=Timing.Shift(p.Lines,-.4,p.Duration);Must(!AutoSync.Align(p),"manual timing");
        p.LyricSource="Imported LRC";p.PitchGuide=Convert.ToBase64String(new byte[syncGuide.Length]);
        Must(!AutoSync.Align(p),"silence adjustment");
        Console.WriteLine("PASS automatic lyric sync, count-in, marks, silent vocals, editor protection and no drift");
        }
        // Six clearly separated starts 140 ms behind the reference.
        const int rate=48000;
        var take=new float[rate*10];var bed=new float[take.Length*2];var guide=new byte[500];
        for(int j=0;j<6;j++){
            int at=33+j*70;
            for(int k=0;k<33;k++)guide[at+k]=116;
            for(int k=0;k<33*960;k++)take[(at+7)*960+k]=(float)(.1*Math.Sin(k*220.0*2*Math.PI/rate));
        }
        take[5]=.9f;take[take.Length-5]=-.88f;
        var original=(float[])take.Clone();
        var options=new Settings{Trim=true,Bypass=true,AutoTiming=true,SongGuide=guide};
        var result=Master.Render(take,bed,options,n=>{});
        Must(result.From>0&&result.To<take.Length&&original.SequenceEqual(take),"auto trim clicks and silence non-destructively");
        Must(result.Shift==-140*48,"guided timing "+result.Shift+" nudge "+result.GuideNudge+" entry "+result.Study.EntryMs);
        options.AutoTiming=false;options.Delay=55;options.CutIn=0;options.CutOut=take.Length;
        var manual=Master.Render(take,bed,options,n=>{});
        Must(manual.Shift==55*48&&manual.From==0&&manual.To==take.Length&&take.SequenceEqual(original),"manual timing and keep all");
        Console.WriteLine("PASS automatic edge cleanup, 140 ms timing correction and manual override");
        // One tone per phrase, alternating vocal register and harmonics.
        var song=new Project{Duration=8,Lines=Enumerable.Range(0,8).Select(i=>new Line(i,i+.92,"sample")).ToList()};
        var a=Arrangement.Create(song);
        var music=new PartAudio{Music=new float[rate*16],Lead=new float[rate*16],Backing=new float[rate*16],Shared=true};
        var silence=SoundParts.Analyze(music,a,CancellationToken.None);
        Must(silence.Roles.All(x=>x==0),"invented roles for silence");
        for(int i=0;i<8;i++)for(int k=0;k<rate;k++){
            double phase=(i%2==0?128:270)*k*2*Math.PI/rate;
            float sample=(float)(.09*Math.Sin(phase)+.05*Math.Sin((i%2==0?3:8)*phase));
            var track=i%2==0?music.Lead:music.Backing;
            int offset=(i*rate+k)*2;track[offset]=track[offset+1]=sample;
        }
        var identified=SoundParts.Analyze(music,a,CancellationToken.None);
        Must(identified.Roles.SequenceEqual(new[]{1,2,1,2,1,2,1,2}),"two acoustic groups "+String.Join(",",identified.Roles));
        a.Assign(1,1,PartRole.Me);a.Words[5].BreakBefore=true;
        identified.Apply(a);
        Must(a.Words[1].Role==PartRole.Me&&a.Words[3].Role==PartRole.Backing&&a.Words[5].BreakBefore&&identified.Changed==3,"manual protection");
        music.Shared=false;
        var isolated=SoundParts.Analyze(music,a,CancellationToken.None);
        Must(isolated.Roles.SequenceEqual(identified.Roles),"separate stems");
        var stop=new CancellationTokenSource();stop.Cancel();
        try{SoundParts.Analyze(music,a,stop.Token);throw new Exception("cancel ignored");}catch(OperationCanceledException){}
        Console.WriteLine("PASS two-voice audio, separate stems, silent input, cancellation and manual overrides");
    }
    static void ReadOne(string path){
        var song=Project.Open(path);var book=PartBook.Read(song,path);var a=book.Active;
        var watch=System.Diagnostics.Stopwatch.StartNew();
        var source=PartAudio.Load(song,book,0,CancellationToken.None);
        Must(source.Frames>0&&a.Words.Length>3,"audio");
        for(int i=0;i<a.Words.Length;i++){
            var w=a.Words[i];
            Must(w.End>w.Start&&w.End<=song.Duration+.0001&&a.At((w.Start+w.End)*.5)==i,"clock");
        }
        var pcm=new float[2400];double energy=0,rebuild=0;
        var livePlan=new PartPlan(a,0,source.Shared,source);
        var live=source.Render(livePlan);int meFrames=0;
        foreach(var word in a.Words.Where(w=>w.Role==PartRole.Me)){
            int end=Math.Min(source.Frames,(int)Math.Ceiling(word.End*Audio.Rate));
            for(int i=(int)Math.Ceiling(word.Start*Audio.Rate);i<end;i++){
                int p=i*2;
                if(live[p]!=source.Music[p]||live[p+1]!=source.Music[p+1])throw new Exception("Me bleed at "+i);
                meFrames++;
            }
        }
        int originalFrames=0;
        int index=0;
        foreach(var word in a.Words.Where(w=>w.Role==PartRole.Backing&&source.Original!=null)){
            int end=Math.Min(source.Frames,(int)Math.Floor(word.End*Audio.Rate));
            for(int i=(int)Math.Ceiling(word.Start*Audio.Rate);i<end;i++){
                while(index+1<livePlan.Starts.Length&&i>=livePlan.Starts[index+1])index++;
                if(i<livePlan.Stops[index]||livePlan.Guards[index]!=null&&livePlan.Guards[index].Gain(i)<1)continue;
                if(live[i*2]!=source.Original[i*2]||live[i*2+1]!=source.Original[i*2+1])throw new Exception("original mix changed "+i/(double)Audio.Rate+" on "+word.Start+".."+word.End);
                originalFrames++;
            }
        }
        Console.WriteLine("PASS "+meFrames+" instrumental and "+originalFrames+" original stereo frames");

        var plan=new PartPlan(a,1);
        for(int k=0;k<source.Frames-1200;k+=58000){
            source.Mix(k,pcm,1200,plan);
            for(int i=0;i<2400;i+=3){
                double target=source.Original!=null?source.Original[k*2+i]:source.Music[k*2+i]+source.Lead[k*2+i]+source.Backing[k*2+i];energy+=target*target;
                rebuild+=Math.Pow(pcm[i]-target,2);
            }
        }
        Must(energy>10&&rebuild/energy<1e-10,"rebuild");
        Console.WriteLine("PASS "+song.Title+" / "+a.Words.Length+" words / "+a.Words.Count(w=>w.Estimate)+" estimated / "+watch.ElapsedMilliseconds+"ms");
    }
    static void DiagnosticTest(bool leaveOpen){
        var dir=Path.GetFullPath(Path.Combine("qa","report-probe"));
        CrashReports.Begin(dir);
        Must(CrashReports.Available,"missing marker");
        if(leaveOpen){
            CrashReports.Mark(Activity.PlayingLyrics,83.5,117,486,true);
            Thread.Sleep(2350);
            Console.WriteLine("PASS left an active checkpoint for the next process");
            return; // Simulate Windows ending the process without a clean close.
        }
        Must(CrashReports.Recovered,"missed interrupted playback");
        Must(Directory.GetFiles(dir,"Singlight-*.txt").Select(File.ReadAllText).Any(line=>
            line.Contains("Unexpected exit")&&line.Contains("PlayingLyrics (full screen)")&&
            line.Contains("Time since UI tick")&&line.Contains("Windows job at startup")&&line.Contains("Playback seconds  83")&&line.Contains("118 of 486")),"incorrect playback information");
        try{throw new InvalidOperationException("TEST_PRIVATE "+Environment.CurrentDirectory);}
        catch(Exception e){Must(CrashReports.Log("Playback test",e),"could not log");}
        var reports=Directory.GetFiles(dir,"Singlight-*.txt").Select(File.ReadAllText).ToArray();
        Must(reports.Any(line=>line.Contains("System.InvalidOperationException")&&line.Contains("DiagnosticTest"))&&
             reports.All(line=>!line.Contains("TEST_PRIVATE")&&!line.Contains(Environment.CurrentDirectory)),"exception privacy");
        for(int i=0;i<14;i++)CrashReports.Log("Test rotation",new IOException("TEST_PRIVATE"));
        Must(Directory.GetFiles(dir,"Singlight-*.txt").Length==12,"retention limit");
        CrashReports.Close();
        Must(!Directory.GetFiles(dir,"*.pending").Any(),"stale marker");
        CrashReports.Begin(dir);
        Must(!CrashReports.Recovered,"false crash");
        Must(CrashReports.Log("Test terminal",new Exception(),true)&&!CrashReports.Available,"terminal cleanup");
        Console.WriteLine("PASS interrupted playback, private exception reports, rotation and clean shutdown");
    }
    [STAThread] public static int Main(string[] args){
        try{
            if(CrashReports.Observe(args))return 0;
            if(args.Length==1&&args[0]=="--qa-report"){
                var probe=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"CrashReports");
                Must(Directory.Exists(probe)&&Directory.GetFiles(probe,"*.pending.exit").Length==1,"missing test data");
                CrashReports.Begin(probe);
                Must(CrashReports.Recovered&&Directory.GetFiles(probe,"*.txt").Select(File.ReadAllText)
                    .Any(report=>report.Contains("0x00000025")&&report.Contains("AssignSecond")&&report.Contains("SaveDone")),"exit history");
                CrashReports.Close();
                Console.WriteLine("PASS exit code, action history and recovery on restart");
                return 0;
            }
            if(args.Length==1&&args[0]=="--qa-observer"){
                // Run from an isolated test directory only.
                var probe=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"CrashReports");
                if(Directory.Exists(probe))throw new Exception("use an isolated empty directory");
                CrashReports.Begin(probe);CrashReports.StartObserver();
                CrashReports.UiTick();CrashReports.Mark(Activity.PlayingLyrics,64,172,417);
                CrashReports.Note(CrashReports.Step.AssignSecond,5);
                CrashReports.Note(CrashReports.Step.SaveDone,12);
                Thread.Sleep(5500);
                return 37;
            }
            PartBook.Storage=Path.Combine(Environment.CurrentDirectory,"qa",Guid.NewGuid().ToString("N"));
            if(args.Length>1&&(args[1]=="interrupt"||args[1]=="diagnostic")){DiagnosticTest(args[1]=="interrupt");return 0;}
            files=search(args[0]);Text();
            if(args.Length>1&&args[1]=="signals"){SignalChecks();Studio31Checks.Run();return 0;}
            if(args.Length>1&&args[1]=="saved"){
                PartBook.Storage=Path.GetFullPath("qa-replay");
                Studio.TestRecovery(args[0],files);
                foreach(var file in files){ReadOne(file);GC.Collect();}
                Console.WriteLine("PASS saved arrangements");return 0;
            }
            if(args.Length==1){
                foreach(var file in files){ReadOne(file);GC.Collect();}
                Console.WriteLine("PASS all "+files.Length+" existing projects");return 0;
            }
            Preferences.Data.LiveEditorPercent=55;Preferences.Data.LiveWordSize=17;
            Preferences.Data.DataRoot=null;Preferences.Data.Appearance="Wisteria";Preferences.Data.FontPercent=100;
            Preferences.Data.RecentVideos=files.OrderByDescending(f=>f.Contains("DArkSide")).ToArray();Preferences.Data.RecentsInitialized=true;
            CrashReports.Begin(Path.Combine(PartBook.Storage,"reports"));
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var s=new Studio(null);s.Win.WindowState=WindowState.Normal;s.Win.ShowInTaskbar=false;s.Win.Opacity=0;
            app.DispatcherUnhandledException+=(o,e)=>{Console.WriteLine("FAIL dispatcher "+e.Exception);e.Handled=true;app.Shutdown(3);};
            s.Win.Loaded+=async delegate{
                try{if(args[1]=="convert")await s.TestLiveImport();else await s.TestParts(files);Console.WriteLine("PASS UI");app.Shutdown(0);}
                catch(Exception ex){Console.WriteLine("FAIL "+ex);app.Shutdown(2);}
            };
            s.Win.Show();try{return app.Run();}finally{CrashReports.Close();}
        }catch(Exception ex){Console.WriteLine("FAIL "+ex);return 1;}
    }
 }
 internal sealed partial class LyricStage {
    static void CheckRecordSpin(){
        var disc=new SpinningRecord();
        disc.Palette(Colors.Coral,Colors.Lavender,false);
        var label=BitmapSource.Create(2,2,96,96,PixelFormats.Bgra32,null,
            new uint[]{0xffff0000,0xff0000ff,0xff00ff00,0xffffffff},8);
        disc.SetPicture(new ImageBrush(label));
        Func<double,int[]> frame=seconds=>{
            disc.Update(seconds,null,0);
            disc.Measure(new Size(200,200));disc.Arrange(new Rect(0,0,200,200));disc.UpdateLayout();
            var bmp=new RenderTargetBitmap(200,200,96,96,PixelFormats.Pbgra32);
            bmp.Render(disc);
            var pixels=new int[40000];bmp.CopyPixels(pixels,800,0);return pixels;
        };
        int[] start=frame(0),turn=frame(6);
        int changed=0;
        for(int i=0;i<start.Length;i++){
            int x=i%200-100,y=i/200-100,r2=x*x+y*y;
            if(r2<75*75&&start[i]!=turn[i])throw new Exception("cover rotated with record");
            if(r2>84*84&&r2<96*96&&start[i]!=turn[i])changed++;
        }
        PartChecks.Must(start[60*200+60]!=start[60*200+140]&&changed>200,"stationary picture with moving vinyl");
        PartChecks.Must(turn.SequenceEqual(frame(6))&&start.SequenceEqual(frame(0)),"pause and seek restore record");
        Console.WriteLine("PASS upright picture with spinning vinyl, pause and seek");
    }
    internal static void CheckCues(){
        var stage=new LyricStage();
        var song=Arrangement.Create(new Project{Duration=10,Lines=new List<Line>{
            new Line(1,3,"Start"),new Line(3,5,"Reply"),new Line(7,9,"Again") }});
        stage.Reset(song);stage.Paint(1.5);
        PartChecks.Must(stage.mine.Visibility==Visibility.Collapsed&&stage.second.Visibility==Visibility.Collapsed,"solo cues");
        stage.Paint(.2);
        PartChecks.Must(stage.solo.Count.Text=="1"&&stage.solo.Count.Visibility==Visibility.Visible,"solo intro");
        stage.Paint(1);
        PartChecks.Must(stage.solo.Count.Visibility==Visibility.Collapsed,"solo entry");
        stage.Paint(5.2);
        PartChecks.Must(stage.solo.Count.Text=="2","solo rest");
        stage.Paint(3);
        PartChecks.Must(stage.solo.Count.Visibility==Visibility.Collapsed,"solo backward seek");
        song.Assign(1,1,PartRole.Backing);stage.Reset(song);stage.Paint(.2);
        PartChecks.Must(stage.countSlot.Visibility==Visibility.Collapsed,"no center countdown in duet");
        PartChecks.Must(stage.mine.Visibility==Visibility.Visible&&stage.second.Visibility==Visibility.Visible&&
            stage.mine.Opacity==stage.second.Opacity&&stage.mine.Opacity<.7,"instrumental intro");
        PartChecks.Must(stage.mine.Count.Text=="1"&&stage.second.Count.Text=="3","independent countdowns");
        stage.Paint(3);
        PartChecks.Must(stage.second.Count.Visibility==Visibility.Collapsed&&stage.mine.Count.Text=="4","count at handoff");
        stage.Paint(6.5);
        PartChecks.Must(stage.mine.Count.Text=="1"&&stage.second.Count.Visibility==Visibility.Collapsed,"last entry");
        stage.Paint(2);
        PartChecks.Must(stage.mine.Count.Visibility==Visibility.Collapsed&&stage.second.Count.Text=="1","countdown seek");
        PartChecks.Must(stage.mine.Opacity==1&&stage.second.Opacity<.7&&stage.mine.Aura.Opacity==1&&stage.second.Aura.Opacity==0,"your turn");
        song.Words[1].Row=song.Words[0].Row;
        stage.Reset(song);stage.Paint(2.97);
        PartChecks.Must(stage.mine.Opacity>stage.second.Opacity&&stage.second.Aura.Opacity>0,"lead into word change");
        stage.Paint(3);
        PartChecks.Must(Math.Abs(stage.mine.Opacity-stage.second.Opacity)<.001&&stage.mine.Opacity>.7,"smooth handoff");
        stage.Paint(4);
        PartChecks.Must(stage.mine.Opacity<.7&&stage.second.Opacity==1,"second singer");
        stage.Paint(9.5);
        PartChecks.Must(stage.mine.Opacity==stage.second.Opacity&&stage.mine.Opacity<.7,"duet outro");
        stage.Paint(6);
        PartChecks.Must(stage.second.Opacity==1&&stage.mine.Opacity<.7,"hold second singer until handoff");
        stage.Paint(7.2);
        PartChecks.Must(stage.mine.Opacity==1,"next singer enters");
        song.Assign(2,2,PartRole.Backing);stage.Reset(song);
        stage.Paint(6.98);
        PartChecks.Must(stage.second.Opacity==1,"hold same singer between sentences");
        song.Words[2].Start=11;song.Words[2].End=13;stage.Reset(song);
        stage.Paint(8);
        PartChecks.Must(stage.mine.Opacity==stage.second.Opacity&&stage.mine.Opacity<.7,"instrumental gap");
        song.Words[2].Start=7;song.Words[2].End=9;song.Assign(2,2,PartRole.Me);stage.Reset(song);
        stage.Paint(2);
        PartChecks.Must(stage.mine.Opacity==1,"seek to first singer");
        foreach(var size in new[]{new Size(378,740),new Size(650,435),new Size(1720,900),new Size(2524,1290)}){
            stage.Measure(size);stage.Arrange(new Rect(size));stage.UpdateLayout();
            double mid=stage.cover.TranslatePoint(new Point(0,stage.cover.ActualHeight/2),stage).Y;
            foreach(var cue in new[]{stage.mine,stage.second}){
                var pos=cue.TranslatePoint(new Point(cue.ActualWidth/2,cue.ActualHeight/2),stage);
                PartChecks.Must(Math.Abs(mid-pos.Y)<1&&Math.Abs(pos.X-size.Width/2)>stage.cover.ActualWidth*.62+cue.ActualWidth/2-1,"singer cue clearance "+size);
            }
        }
        song.Assign(0,2,PartRole.Backing);stage.Reset(song);stage.Paint(2);
        PartChecks.Must(stage.mine.Visibility==Visibility.Collapsed&&stage.second.Visibility==Visibility.Collapsed,"single other singer");
        PartChecks.Must(stage.mine.Count.Visibility==Visibility.Collapsed&&stage.second.Count.Visibility==Visibility.Collapsed,"hide solo countdowns");
        var late=Arrangement.Create(new Project{Duration=18,Lines=new List<Line>{new Line(10,12,"First"),new Line(15,17,"Next")}});
        stage.Reset(late);stage.Paint(1.9);
        PartChecks.Must(stage.solo.Count.Visibility==Visibility.Collapsed,"before eight seconds");
        stage.Paint(2);
        PartChecks.Must(stage.solo.Count.Text=="8","eight second solo");
        late.Assign(1,1,PartRole.Backing);stage.Reset(late);stage.Paint(7);
        PartChecks.Must(stage.mine.Count.Text=="3"&&stage.second.Count.Text=="8","overlapping duet count-ins");
        Console.WriteLine("PASS solo, duet, instrumental, fade, seek and cue placement");
    }
    internal static void CheckRecordPosition(){
        CheckRecordSpin();
        CheckCues();
        var stage=new LyricStage();
        var song=Arrangement.Create(new Project{Duration=5,Lines=new List<Line>{new Line(0,5,"First verse")}});
        foreach(bool live in new[]{true,false}){
            stage.LiveControls=live;
            foreach(Size size in new[]{new Size(1630,1178),new Size(378,740),new Size(650,435),new Size(1720,900),new Size(2524,1290)}){
                foreach(int position in new[]{85,50,15}){
                    song.Height=position;
                    stage.Reset(song);stage.Paint(1);
                    stage.Measure(size);stage.Arrange(new Rect(size));stage.UpdateLayout();
                    var disc=stage.cover;
                    double cy=disc.TranslatePoint(new Point(0,disc.ActualHeight*.5),stage).Y;
                    double cue=stage.lyricBlock.TranslatePoint(new Point(),stage).Y;
                    double clearance=(live&&size.Width<1050?57:0)+disc.ActualHeight*.62;
                    PartChecks.Must(Math.Abs(cy-Math.Max(clearance,cue/2))<1,"record centered above cue "+size+" / "+position+" at "+cy+" cue "+cue);
                    PartChecks.Must(cy+disc.ActualHeight*.61<=cue+1,"record clears lyric block "+size);
                }
            }
        }
        Console.WriteLine("PASS record centered above lyrics at 30 pane sizes, positions and control layouts");
    }
    static void CheckCarousel(){
        var stage=new LyricStage();
        var song=Arrangement.Create(new Project{Duration=15,Lines=new List<Line>{
            new Line(0,3,"Starting out"),new Line(3,6,"Second phrase"),
            new Line(6,9,"Moving upwards"),new Line(9,12,"הנה אנחנו ממשיכים לשיר את המילים בשורה ארוכה במיוחד") }});
        song.Assign(2,3,PartRole.Backing);
        foreach(bool live in new[]{true,false}){
            stage.LiveControls=live;
            foreach(var size in new[]{new Size(378,740),new Size(650,435),new Size(1720,900)}){
                foreach(int height in new[]{15,50,85}){
                    song.Height=height;stage.Reset(song);stage.Paint(6);
                    stage.Measure(size);stage.Arrange(new Rect(size));stage.UpdateLayout();
                    var preview=stage.coming;
                    double top=preview.Line.TranslatePoint(new Point(),stage).Y;
                    PartChecks.Must(top>=size.Height-.01&&preview.Line.Opacity>.6,"preview starts outside stage at "+size+" / "+height);
                    double old=stage.leaving.Transform.Matrix.M11;
                    double y=stage.leaving.Transform.Matrix.OffsetY+stage.leaving.Line.DesiredSize.Height*old/2;
                    for(int frame=1;frame<=32;frame++){
                        stage.Paint(6+frame*.04);
                        var matrix=stage.leaving.Transform.Matrix;
                        double next=matrix.OffsetY+stage.leaving.Line.DesiredSize.Height*matrix.M11/2;
                        double incoming=preview.Line.TranslatePoint(new Point(),stage).Y;
                        PartChecks.Must(matrix.M11<old&&next<y&&incoming<top,"continuous carousel travel");
                        old=matrix.M11;y=next;top=incoming;
                    }
                    PartChecks.Must(old==0&&Math.Abs(y-stage.artworkEdge)<.001&&top<size.Height,"shrink to record");
                    stage.Paint(9);
                    PartChecks.Must(preview==stage.active&&stage.active.Line.FlowDirection==FlowDirection.RightToLeft,"RTL handoff");
                    stage.Paint(14.9);
                    PartChecks.Must(stage.active.Transform.Matrix.M11==0&&stage.finished.Transform.Matrix.M11==0,"final line exit");
                }
            }
        }
        song.Assign(0,song.Words.Length-1,PartRole.Me);
        song.Words[4].Start=8.1;song.Words[4].End=8.5;song.Words[5].Start=8.5;
        stage.Reset(song);stage.Paint(6.64);
        PartChecks.Must(stage.solo.Count.Visibility==Visibility.Visible&&stage.leaving.Transform.Matrix.OffsetY>=0,"clear solo countdown");
        Console.WriteLine("PASS bottom entry, RTL handoff, shrinking exit, outro and solo countdown clearance");
    }
    internal static void CheckScroll(){
        CheckCarousel();
        var stage=new LyricStage();
        var song=Arrangement.Create(new Project{Duration=8,Lines=new List<Line>{
            new Line(0,2,"Start"),new Line(2,4,"Here"),new Line(4,6,"מחר"),new Line(6,8,"End")}});
        song.Assign(1,2,PartRole.Backing);stage.Reset(song);stage.Paint(2.1);
        var offset=stage.active.Transform.Matrix.OffsetY;
        PartChecks.Must(stage.progress>0&&stage.progress<.01,"gentle initial acceleration");
        stage.Paint(2.64);
        PartChecks.Must(Math.Abs(stage.progress-.5)<.001,"gradual line motion");
        stage.Paint(3.29);
        PartChecks.Must(stage.progress==1,"settled line");
        double frame=0;
        for(int i=1;i<=120;i++){
            double audio=Math.Floor(i*1000.0/120/20)*.020;
            double next=NextFrame(frame,audio,1.0/120);
            PartChecks.Must(Math.Abs((next-frame)*120-1)<.01,"continuous motion between audio buffers");
            frame=next;
        }
        stage.Paint(2.3);
        PartChecks.Must(stage.active.Transform.Matrix.OffsetY<offset&&stage.finished.Words[0].Foreground==stage.RoleInk(PartRole.Me),"upward transition");
        stage.Paint(3);
        PartChecks.Must(stage.coming.First==2&&stage.sweep.StartPoint.X==0&&Math.Abs(stage.sung.Offset-.491)<.001,"word sweep and preview");
        stage.Paint(5.5);
        PartChecks.Must(stage.sweep.StartPoint.X==1&&Math.Abs(stage.sung.Offset-.741)<.001,"RTL sweep");
        stage.Paint(2.1);
        PartChecks.Must(Math.Abs(stage.active.Transform.Matrix.OffsetY-offset)<.0001,"seek reset");
        stage.Paint(8);
        PartChecks.Must(stage.coming==null&&stage.runs.Last().Foreground==stage.RoleInk(song.Words.Last().Role),"outro");
        Console.WriteLine("PASS timed color, RTL, scroll, completed words, seek and outro");
    }
 }
 internal sealed partial class LiveLyricsPane {
    internal void Shot(string path){
        var target=(FrameworkElement)Win.Content;target.UpdateLayout();
        var image=new RenderTargetBitmap((int)target.ActualWidth,(int)target.ActualHeight,96,96,PixelFormats.Pbgra32);
        image.Render(target);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using(var f=File.Create(path))encoder.Save(f);
    }
    internal void ClickEditor(string id){
        var button=B(id);if(!button.IsVisible||!button.IsEnabled)throw new Exception("unavailable "+id);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    void CheckPanes(){
        var grid=UI<Grid>("Body");
        double total=grid.ColumnDefinitions.Sum(c=>c.ActualWidth);
        if(Math.Abs(grid.ActualWidth-total)>2||UI<Grid>("PreviewPane").ActualWidth<431||UI<Border>("EditPanel").ActualWidth<495)
            throw new Exception("overfull "+total+" vs "+grid.ActualWidth);
        var preview=UI<Grid>("PreviewPane");var editor=UI<Border>("EditPanel");
        if(editor.TranslatePoint(new Point(),preview).X<preview.ActualWidth+14||
           Math.Abs(Pick("Songs").TranslatePoint(new Point(),editor).X)>1||
           Math.Abs(Pick("Songs").ActualWidth-editor.ActualWidth)>1)throw new Exception("pane order or song picker alignment");
        TestSpacing();
    }
    void TestSpacing(){
        var pane=UI<Grid>("PreviewPane");
        var buttons=UI<StackPanel>("Transport");
        var offset=buttons.TranslatePoint(new Point(),pane);
        var sliders=UI<Grid>("PlaybackSliders");
        var pos=sliders.TranslatePoint(new Point(),pane);
        if(offset.X<0||Math.Abs(2*offset.X+buttons.ActualWidth-pane.ActualWidth)>2||
           offset.Y<UI<Grid>("Stage").ActualHeight||pos.Y<offset.Y+buttons.ActualHeight||
           pos.X<0||pos.X+sliders.ActualWidth>pane.ActualWidth+1||Slide("Timeline").ActualWidth<120||
           Slide("Volume").TranslatePoint(new Point(),pane).X+Slide("Volume").ActualWidth>pane.ActualWidth+1)
            throw new Exception("preview transport layout "+pane.ActualWidth+" / "+buttons.ActualWidth+" / "+Slide("Timeline").ActualWidth);
        var row=new[]{"Start","Play","RecordHere","First"};
        for(int k=1;k<row.Length;k++){
            var a=B(row[k-1]);var b=B(row[k]);
            var p=b.TranslatePoint(new Point(),a);
            if(!a.IsVisible||!b.IsVisible||p.X-a.ActualWidth<11||Math.Abs(p.Y)>.5)
                throw new Exception("transport spacing "+row[k]);
        }
        if(B("Expand").TranslatePoint(new Point(),B("Style")).X-B("Style").ActualWidth<11)
            throw new Exception("stage button spacing");
    }
    async Task CreditChecks(){
        var old=ReadCredits;
        var original=A.Copy();
        int split=A.Words.Length/2;
        var sample="[Verse 1: Ana]\n"+String.Join(" ",A.Words.Take(split).Select(w=>w.Text))+
            "\n[Verse 2: Ben]\n"+String.Join(" ",A.Words.Skip(split).Select(w=>w.Text));
        Select(0,0);Assign(PartRole.Backing);
        ReadCredits=(p,t)=>new[]{sample};
        ClickEditor("CheckCredits");
        for(int i=0;i<200&&lookup!=null;i++)await Task.Delay(25);
        if(lookup!=null||A.Words[1].Voice!="Ana"||A.Words.Last().Voice!="Ben"||
             !A.Words[0].Manual||A.Words[0].Role!=PartRole.Backing||A.Words.Last().Role!=PartRole.Backing||dirty||
             PartBook.Read(project,files[index]).Active.Words.Last().Voice!="Ben")throw new Exception("lookup and autosave");
        ClickEditor("Undo");ClickEditor("Undo");
        ReadCredits=(p,t)=>new string[0];ClickEditor("CheckCredits");
        for(int i=0;i<200&&lookup!=null;i++)await Task.Delay(25);
        if(lookup!=null||A.Words[0].Manual||!A.Words.Select(w=>w.Voice).SequenceEqual(original.Words.Select(w=>w.Voice)))throw new Exception("no-match changes");
        ReadCredits=(p,t)=>{t.WaitHandle.WaitOne(1000);t.ThrowIfCancellationRequested();return new[]{sample};};
        ClickEditor("CheckCredits");ClickEditor("CheckCredits");await Task.Delay(60);ReadCredits=old;
        if(lookup!=null||!A.Words.Select(w=>w.Role).SequenceEqual(original.Words.Select(w=>w.Role)))throw new Exception("late credits");
        Console.WriteLine("PASS online button with simulated provider, named sections, protection, autosave, undo, no-match and cancel");
    }
    async Task TestControls(){
        TestSpacing();
        if(new[]{"Import","Suggest","Find","Original","Together","Muted","Voices","Singer","Keep","Credits","WordActions","Selection","Mixer","Open","Versions","Duplicate","Preview","Loop","Mirror","Whole","Edit","AssignSinger"}.Any(id=>View.FindName(id)!=null))throw new Exception("redundant singer buttons");
        var grip=UI<GridSplitter>("EditorGrip");
        var editor=UI<Border>("EditPanel");
        var original=editor.ActualWidth;
        foreach(var routed in new[]{Keyboard.KeyDownEvent,Keyboard.KeyUpEvent})
            grip.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(grip),0,Key.Right){RoutedEvent=routed});
        await Task.Delay(100);
        if(editor.ActualWidth>=original-4||Preferences.Load().LiveEditorPercent>=55)throw new Exception("handle "+original+" / "+editor.ActualWidth);
        if(Math.Abs(editor.ActualWidth-Pick("Songs").ActualWidth)>1)throw new Exception("picker does not follow resize");
        var savedWidth=editor.ActualWidth;
        Select(1,3);ClickEditor("WordsUp");ClickEditor("WordsUp");
        if(L!=1||R!=3||((TextBlock)chips[2].Child).FontSize!=19||Preferences.Load().LiveWordSize!=19)throw new Exception("font change");
        ClickEditor("WordsDown");if(wordSize!=18)throw new Exception("smaller font");
        ClickEditor("WordsSize");
        if(wordSize!=17)throw new Exception("reset size");
        Expand();await Task.Delay(120);
        TestSpacing();
        if(grip.IsVisible||editor.ActualWidth>0&&editor.IsVisible||!B("RecordHere").IsVisible)throw new Exception("full screen recording");
        Expand();await Task.Delay(130);
        if(Math.Abs(editor.ActualWidth-savedWidth)>9)throw new Exception("full screen width "+editor.ActualWidth+" was "+savedWidth);
        grip.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Control.MouseDoubleClickEvent});
        await Task.Delay(70);
        if(Preferences.Load().LiveEditorPercent!=55||Math.Abs(editor.ActualWidth-original)>3)throw new Exception("reset handle");
        Console.WriteLine("PASS resize, font changes, reset, saved layout and full screen");
    }
    internal void TestRecordingDisplayFault(){
        var words=A.Words;
        try{A.Words=new PartWord[0];FollowTake(.4,0);}
        finally{A.Words=words;}
        if(!tracking||!redrawFailed||!B("RecordHere").IsEnabled)throw new Exception("recording interrupted by lyric error");
        Console.WriteLine("PASS recording stays active after an interrupted lyric redraw");
    }
    internal async Task Test(){
        Win.Width=1410;Win.Height=882;await Task.Delay(150);
        for(int i=0;i<300&&audio==null;i++)await Task.Delay(80);
        if(View.FindName("Paragraph")!=null||View.FindName("CheckCredits")==null||((TextBlock)chips[0].Child).FontWeight!=FontWeights.Normal||((TextBlock)chips[0].Child).FontFamily.Source!=LyricStage.Face(A.Font).Source)throw new Exception("word toolbar");
        if(audio==null)throw new Exception("Player failed "+UI<TextBlock>("Status").Text);
        if(timer.IsEnabled)throw new Exception("idle playback timer");
        await TestControls();await CreditChecks();Select(0,0);Seek(A.Words[3].Start+.01,false);Shot("qa-live.png");
        var list=UI<StackPanel>("Rows");
        var rects=WordBounds(list);int endWord=Array.FindLastIndex(A.Words,w=>w.Row==A.Words[0].Row+5);
        if(endWord<5||rects==null)throw new Exception("drag fixture");
        BeginWords(0,rects[0].TopLeft,rects,null,false);
        MoveWords(new Point(list.ActualWidth-1,rects[endWord].Top+4));EndDrag();
        if(L!=0||R!=endWord)throw new Exception("cross-line drag "+L+".."+R+" expected "+endWord);
        BeginWords(endWord,rects[endWord].BottomRight,rects,null,false);
        MoveWords(new Point(0,rects[0].Top+5));EndDrag();
        if(L!=0||R!=endWord)throw new Exception("reverse drag");
        ClickEditor("Backing");
        if(dirty||UI<TextBlock>("Saved").Text!="Saved"||PartBook.Read(Project.Open(files[index]),files[index]).Active.Words.Take(endWord+1).Any(w=>!w.Manual||w.Role!=PartRole.Backing))throw new Exception("immediate autosave");
        using(var hold=new FileStream(book.FileName,FileMode.Open,FileAccess.Read,FileShare.Read)){
            var watch=System.Diagnostics.Stopwatch.StartNew();
            ClickEditor("Undo");
            if(dirty||watch.ElapsedMilliseconds>=1500||!File.Exists(book.FileName+".next"))throw new Exception("blocked autosave");
            if(PartBook.Read(project,files[index]).Active.Words[0].Manual)throw new Exception("pending undo did not reload");
        }
        book.Save();
        if(File.Exists(book.FileName+".next")||PartBook.Read(project,files[index]).Active.Words[0].Manual)throw new Exception("undo did not save");
        Console.WriteLine("PASS six-line drag both ways, blank margins, immediate autosave and undo");
        Select(1,2);ClickEditor("Backing");History(undo,redo);History(redo,undo);
        if(A.Words[1].Role!=PartRole.Backing)throw new Exception("history");
        if(!Save()||PartBook.Read(project,files[index]).Active.Words[1].Role!=PartRole.Backing)throw new Exception("saving");
        Slide("Volume").Value=0;Play(now);await Task.Delay(240);
        if(speaker==null||speaker.Seconds<=from)Console.WriteLine("AUDIO DEVICE "+UI<TextBlock>("Status").Text);else Console.WriteLine("PASS advancing silent waveOut clock");
        BeginWords(8,rects[8].TopLeft,rects,null,false);FinishWords();
        await Task.Delay(140);
        if(speaker==null||from!=A.Words[8].Start||speaker.Seconds<=from)throw new Exception("word seek");
        var output=speaker;
        BeginWords(0,rects[0].TopLeft,rects,null,false);MoveWords(rects[8].TopLeft);FinishWords();
        BeginWords(2,rects[2].TopLeft,rects,null,true);FinishWords();
        if(speaker!=output)throw new Exception("selection interrupted playback");
        Pause();BeginWords(3,rects[3].TopLeft,rects,null,false);FinishWords();
        if(speaker!=null||now!=A.Words[3].Start)throw new Exception("paused word seek");
        Toggle();await Task.Delay(120);
        Console.WriteLine("PASS word seek during playback, paused seek, drag and Shift-click");
        if(!Save())throw new Exception("prepare playback fault test");
        var words=A.Words;
        try{A.Words=new PartWord[0];PlaybackTick();}
        finally{A.Words=words;}
        if(speaker!=null||!redrawFailed||!Directory.GetFiles(CrashReports.Folder,"*.txt").Select(File.ReadAllText).Any(text=>text.Contains("Live playback stopped")&&text.Contains("PlayingLyrics")))
            throw new Exception("missed playback fault or no report");
        Toggle();await Task.Delay(220);
        if(speaker==null||redrawFailed||speaker.Seconds<=from)throw new Exception("could not resume after playback error");
        Console.WriteLine("PASS interrupted lyric redraw pauses playback and resumes in the same editor");
        Pause();Win.Width=1024;Win.Height=680;await Task.Delay(150);Shot("qa-small.png");
        Expand();await Task.Delay(110);Shot("qa-full.png");Expand();
        if(book.Versions.Count==1){var copy=A.Copy();copy.Title="Alternate";book.Versions.Add(copy);book.Current=1;ResetArrangement();}
        Select(0,4);Assign(PartRole.Backing);
        if(!Save()||PartBook.Read(project,files[index]).Active.Words[0].Role!=PartRole.Backing||book.Versions[0].Words[1].Role!=PartRole.Backing)
            throw new Exception("alternate arrangement");
        Console.WriteLine("PASS full screen and independent arrangements");
        var initialRowCount=A.Rows().Count();
        var originalWords=A.Words.Select(w=>new{w.Start,w.End,w.Role,w.Text}).ToArray();
        Select(1,1);ToggleParagraph();
        await Task.Delay(70);
        if(!A.Words[1].BreakBefore||A.Rows().Count()!=initialRowCount+1||!Save()||!PartBook.Read(project,files[index]).Active.Words[1].BreakBefore)throw new Exception("paragraph saving");
        ClickEditor("Undo");if(A.Words[1].BreakBefore)throw new Exception("paragraph undo");
        ClickEditor("Redo");ToggleParagraph();
        if(A.Words[1].BreakBefore||!A.Words.Select(w=>new{w.Start,w.End,w.Role,w.Text}).SequenceEqual(originalWords))throw new Exception("paragraph changed word audio or timings");
        var rows=UI<StackPanel>("Rows");
        if(rows.Focus()){
            foreach(var key in new[]{Key.Return,Key.Back}){
                rows.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(rows),0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent});
                if(A.Words[1].BreakBefore!=(key==Key.Return))throw new Exception("paragraph keyboard shortcut "+key);
            }
            Console.WriteLine("PASS paragraph keyboard shortcuts");
        }else Console.WriteLine("No keyboard focus for hidden window");
        int first=Array.FindIndex(A.Words,w=>w.Row!=A.Words[0].Row);
        Select(first,first);ToggleParagraph();
        if(!A.Words[first].BreakBefore||A.Rows().Count()!=initialRowCount)throw new Exception("paragraph before existing line");
        ClickEditor("Undo");
        Console.WriteLine("PASS paragraph split, join, persistence and undo without retiming");
        var changedWord=Win.Dispatcher.BeginInvoke(new Action(()=>{
            var form=Win.OwnedWindows.OfType<Window>().Single();
            form.Opacity=0;
            var contents=(StackPanel)form.Content;
            contents.Children.OfType<TextBox>().First().Text="Example";
            contents.Children.OfType<StackPanel>().Last().Children.OfType<Button>().Single(button=>button.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }));
        Select(1,1);Edit();await changedWord.Task;
        if(PartBook.Read(project,files[index]).Active.Words[1].Text!="Example")throw new Exception("word editing");
        ClickEditor("Undo");Select(1,1);ClickEditor("Me");ToggleParagraph();
        if(A.Words[1].Role!=PartRole.Me)throw new Exception("manual assignment");
        Pick("Mode").SelectedIndex=1;
        if(NewPlan().Main[1]!=1||NewPlan().Harmony[1]!=1||Request(null,true).Mode!=1)
            throw new Exception("full vocals recording mode");
        Custom();ClickEditor("Recognize");
        for(int i=0;i<200&&recognizing!=null;i++)await Task.Delay(70);
        if(recognizing!=null||!A.Words[1].Manual||A.Words[1].Role!=PartRole.Me||!A.Words[1].BreakBefore)throw new Exception("recognition lost manual assignments");
        Console.WriteLine("PASS sound recognition preserves manual decisions and paragraph breaks");
        Seek(A.Words[1].Start+.03,false);
        await Task.Delay(100);Shot("qa-para.png");
        ToggleParagraph();
        Preferences.Data.LiveEditorPercent=5;ApplyWidth();WordSize(29,true);
        await Task.Delay(90);Shot("qa-min.png");
        CheckPanes();
        Preferences.Data.LiveEditorPercent=95;ApplyWidth();
        await Task.Delay(90);Shot("qa-wide.png");CheckPanes();WordSize(17,true);
        Preferences.Data.LiveEditorPercent=55;ApplyWidth();StoreLayout();
        Console.WriteLine("PASS two-role editor, word edits, manual assignments and undo");
        Win.Width=1440;Win.Height=903;await Task.Delay(120);
    }
 }
 internal sealed partial class KaraokePane {
    internal void Offline(){onlineLyrics=false;}
    internal async Task LiveImportTest(){
        auto.IsChecked=false;
        string scratch=Path.Combine(Environment.CurrentDirectory,"qa",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(scratch);
        destination=scratch;
        onlineLyrics=false;
        detectDuets=false;
        foreach(var id in new[]{"Web","Review","Duet"})if(View.FindName(id)!=null)throw new Exception("Unexpected checkbox "+id);
        owner.Width=1250;owner.Height=815;await Task.Delay(200);
        var shot=(FrameworkElement)owner.Content;shot.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)shot.ActualWidth,(int)shot.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(shot);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using(var f=File.Create("qa-maker.png"))png.Save(f);
        if(VideoMask!=0||!CreatingLive||Get<Grid>("VideoSettings").IsEnabled||View.FindName("Sync")!=null||View.FindName("ReadySound")!=null)throw new Exception("output defaults");
        if(owner.FindName("ReadySound")==null)throw new Exception("missing ready preference");
        Get<CheckBox>("CreateLive").IsChecked=true;
        CompletedSound=null;string file=null;
        LiveOpen=f=>file=f;
        Open(Path.GetFullPath("test-parts.mp3"));lrc=Path.Combine(scratch,"input.lrc");
        File.WriteAllText(lrc,"[Verse 1: Ana]\n[00:00.20]We are up early\n[00:02.45]Sun in the sky\n[Verse 2: Ben]\n[00:05.25]Time to go now\n[00:08.50]See you tomorrow");
        Start();
        for(int i=0;i<600&&Busy;i++)await Task.Delay(100);
        if(file==null||!File.Exists(file))throw new Exception("conversion failed or timed out");
        var p=Singlight.Project.Open(file);
        if(!p.LiveAudio||p.HasVideos||Directory.GetFiles(p.Folder,"*.mp4").Any()||Directory.GetFiles(p.Folder,"*.mp3").Length!=3)throw new Exception("wrong output files");
        var book=PartBook.Read(p,file);
        if(book.Active.Words[0].Voice!="Ana"||book.Active.Words.Last().Voice!="Ben")throw new Exception("lost singer labels");
        var mix=PartAudio.Load(p,book,0,CancellationToken.None);
        if(mix.Frames<440000)throw new Exception("audio files");
        Console.WriteLine("PASS live-only conversion, 3 MP3s, no video, both singer labels retained");
        // Re-export the test song in a new folder. The live-only copy must
        // remain playable and the video selection must be independent of stems.
        string oldFile=file;file=null;
        for(int k=1;k<videoMasks.Length;k++){
            Choice("VideoVersions").SelectedIndex=k;
            if(VideoMask!=videoMasks[k]||!Choice("Theme").IsEnabled||!Choice("Resolution").IsEnabled||!Btn("PreviewColors").IsEnabled)throw new Exception("video selector");
        }
        Choice("VideoVersions").SelectedIndex=0;
        var live=Get<CheckBox>("CreateLive");
        live.IsChecked=false;OutputChanged();
        if(Btn("Go").IsEnabled||Choice("Resolution").IsEnabled||Choice("Theme").IsEnabled||Btn("PreviewColors").IsEnabled||Yes("CreateLive"))throw new Exception("invalid empty output");
        live.IsChecked=true;Choice("VideoVersions").SelectedIndex=2;
        Choice("Resolution").SelectedIndex=1;Start();
        for(int i=0;i<1200&&Busy;i++)await Task.Delay(100);
        if(Busy||file==null||file==oldFile)throw new Exception("combined live/video output: "+Label("Status").Text);
        var both=Project.Open(file);
        if(both.Versions!=2||!both.LiveAudio||!both.HasVideos||!both.KeepVocals||Directory.GetFiles(both.Folder,"*.mp4").Length!=1||Directory.GetFiles(both.Folder,"*.mp3").Length!=3)throw new Exception("wrong combined output");
        if(PartAudio.Load(both,PartBook.Read(both,file),0,CancellationToken.None).Original==null||Directory.GetFiles(p.Folder,"*.mp4").Length!=0)throw new Exception("live source changed");
        Console.WriteLine("PASS dropdown, disabled settings, live lyrics + one full vocal MP4, source intact");
        var firstHash=Singlight.Studio.Hash(both.PathFor("Karaoke.mp4"));
        file=null;live.IsChecked=false;Choice("VideoVersions").SelectedIndex=1;
        Start();
        for(int i=0;i<1200&&Busy;i++)await Task.Delay(100);
        if(Busy||file!=null||Song==null||Song.LiveAudio||!Song.VideoOnly||Song.Versions!=1||!Song.HasVideos||Directory.GetFiles(Song.Folder,"*.mp4").Length!=1)throw new Exception("video only: "+Label("Status").Text);
        if(Singlight.Studio.Hash(both.PathFor("Karaoke.mp4"))!=firstHash)throw new Exception("prior video changed");
        Console.WriteLine("PASS video only, no Live lyrics activation, previous video verified");

    }
 }
 internal partial class Studio {
    internal static void TestRecovery(string root,string[] files){
        var list=Existing(new string[0],true,root);
        foreach(var file in files.Take(12)){
            if(!list.Any(x=>SongKey.SameFile(x.FileName,file)))throw new Exception("Missing recent project "+Path.GetFileName(Path.GetDirectoryName(file)));
            var song=Project.Open(file,true);
            if(!File.Exists(song.PathFor("Karaoke.mp4"))&&!PlayAsLyrics(song))throw new Exception("Unavailable live recording");
        }
        Console.WriteLine("PASS recovered "+list.Count+" recent projects from disk");
    }
    internal async Task TestLiveImport(){await maker.LiveImportTest();}
    internal async Task TestParts(string[] files){
        maker.Offline();LyricStage.CheckScroll();LyricStage.CheckRecordPosition();
        if(pages.Items.Count!=3)throw new Exception("tab count");
        OpenParts(files.First(f=>f.Contains("DArkSide")));
        if(!OnLive||livePane==null||Application.Current.Windows.Count!=1)throw new Exception("tab integration");
        var d=livePane;
        await d.Test();
        foreach(var look in StudioColors.All){
            Pick("AppColors").SelectedItem=look.Item;
            await Task.Delay(25);
            if(((SolidColorBrush)d.View.Background).Color!=look.Colors["Canvas"])throw new Exception("theme "+look.Item.Name);
            if(look.Item.Name=="Studio")d.Shot("qa-dark.png");
        }
        Pick("AppColors").SelectedIndex=8;await Task.Delay(90);
        Console.WriteLine("PASS three tabs, all "+StudioColors.All.Length+" themes and phrase assignments");
        Slide("Monitor").Value=0;
#if PARTCHECK
        var skip=Get<CheckBox>("SkipLongIntros");
        skip.IsChecked=true;skip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!Preferences.Load().SkipLongIntros)throw new Exception("intro preference");
        d.ClickEditor("RecordHere");await SettleRecord();
        if(recordingStart<=0||Math.Abs(recordingStart/(double)Audio.Rate+4-recordParts.Score.Words[0].Start)>.001||
            play==null||play.Seconds<recordingStart/(double)Audio.Rate)throw new Exception("editor intro cue");
        if(!takingInEditor||!OnLive||!Recording||play==null||play.Seconds<=0||play.Volume!=0||Get<TabItem>("RecordTab").IsEnabled||recordParts==null||recordParts.Score.Words[1].Role!=PartRole.Me)throw new Exception("record directly");
        d.Shot("qa-capture.png");
        d.ClickEditor("Expand");await Task.Delay(80);
        d.TestRecordingDisplayFault();
        d.ClickEditor("RecordHere");await SettleRecord();
        if(!Have||!OnLive||!NeedsSave||takingInEditor||rec!=null||result==null||result.Mix==null||!Get<TabItem>("LiveTab").IsEnabled)throw new Exception("review take after stop");
        if(takeStart!=recordingStart||Math.Abs(VideoPosition(position)-takeStart/48000.0)>.001||Config().TakeStart!=recordingStart)
            throw new Exception("late take timeline "+takeStart+"/"+recordingStart+" cursor "+position+" length "+seconds+" video "+VideoPosition(position)+" mixFrom "+result.MixFrom);
        skip.IsChecked=false;skip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(RecordCue()!=0||Config().TakeStart!=takeStart)throw new Exception("intro toggle changed previous take");
        Console.WriteLine("PASS delayed start in Live lyrics, playback aligned and intro preference saved");
        var unsavedTake=source;
        d.ClickEditor("PreviewTake");await Task.Delay(100);
        if(!d.IsPlaying||!OnLive||source!=unsavedTake)throw new Exception("Live take preview");
        d.ClickEditor("PreviewTake");
        if(d.IsPlaying||!NeedsSave)throw new Exception("Live take pause");
        pages.SelectedIndex=1;await SettleRecord();
        pages.SelectedIndex=2;await Task.Delay(95);d.ClickEditor("RecordHere");await SettleRecord();
        if(Recording||source!=unsavedTake||!NeedsSave||takingInEditor)throw new Exception("unsaved confirmation");
        ClearPriorTake();Track();
        Console.WriteLine("PASS simulated capture from Live lyrics, full screen stop, review and unsaved take guard");
#endif
        pages.SelectedIndex=1;
        await SettleRecord();
        if(recordDisplay==null||back==null||back.Length<10000||!Btn("Record").IsEnabled||Pick("BackingMode").Items.Count!=4)throw new Exception("transfer to recording");
        if(Btn("Track").IsVisible||Win.FindName("ReplaceSinger")!=null||Win.FindName("Trim")!=null||Slide("Shift").IsVisible)throw new Exception("record clutter");
        if(!Btn("RecordSize").IsVisible)throw new Exception("missing lyric size");
        Btn("RecordSize").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Btn("RecordLarger").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(Preferences.Load().RecordLyricPercent!=110||recordDisplay.DisplayPercent!=110)throw new Exception("record zoom");
        if(guide==null||Math.Abs(guide.Length-50*recordParts.Song.Duration)>2)throw new Exception("video count-in in live timing");
        d.Shot("qa-record.png");
        Btn("RecordSmaller").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(recordDisplay.DisplayPercent!=100)throw new Exception("smaller lyrics");
        Console.WriteLine("PASS recording lyric zoom and saved size");
#if PARTCHECK
        Preferences.Data.SkipLongIntros=true;
        await RunRecorder(false);
        if(!Recording||recordingStart<=0||play==null||play.Seconds<recordingStart/48000.0)throw new Exception("Record tab cue");
        await RunRecorder(false);
        if(!Have||result==null||takeStart!=recordingStart||Math.Abs(VideoPosition(position)-takeStart/48000.0)>.001)throw new Exception("Record take timeline");
        ClearPriorTake();Preferences.Data.SkipLongIntros=false;
        Console.WriteLine("PASS delayed start and review in Record");
#endif
        SeekTrack(15,true);await Task.Delay(270);
        if(trackPreview==null||trackPreview.Seconds<=15||Recording||rec!=null||Have)throw new Exception("isolated preview");
        var baseline=back;var firstAudio=recordParts.Audio;
        foreach(int mode in new[]{1,2,3,0}){
            double before=trackPreview.Seconds;
            Pick("BackingMode").SelectedIndex=mode;
            await SettleRecord();
            if(recordParts==null||recordParts.Mode!=mode||trackPreview==null||trackPreview.Seconds<before-.05||rec!=null||Have)throw new Exception("change mode "+mode);
            for(int i=0;i<back.Length;i+=331){
                float expected=mode==0?baseline[i]:mode==3?firstAudio.Music[i]:mode==1&&firstAudio.Original!=null?firstAudio.Original[i]:firstAudio.Lead[i]+firstAudio.Backing[i]+(mode==1?firstAudio.Music[i]:0);
                if(Math.Abs(back[i]-expected)>.00001)throw new Exception("wrong audio for mode "+mode);
            }
            Console.WriteLine("PASS "+PartRequest.Modes[mode]+" at "+trackPreview.Seconds);
        }
        ToggleTrackPreview();if(trackPreview!=null||trackTime<15)throw new Exception("pause");
        Slide("TrackSeek").Value=25;ToggleTrackPreview();await Task.Delay(170);
        if(trackPreview==null||trackPreview.Seconds<25)throw new Exception("seek");
        pages.SelectedIndex=2;await Task.Delay(120);
        if(trackPreview!=null||d!=livePane||d.CurrentFile!=recordParts.File)throw new Exception("switch history");
        pages.SelectedIndex=1;await SettleRecord();
        await LoadTrack(backingPath,songProject,false,1,false,recordParts);
        if(recordDisplay==null||sessionKey!=1)throw new Exception("key change");
        Track();if(recordDisplay!=null)throw new Exception("cleanup");
        var old=Project.Open(files.First(f=>f.Contains("Bunker")));
        await LoadTrack(old.PathFor("Karaoke.mp4"),old,true);
        if(stage==null||Pick("BackingMode").Items.Count!=3)throw new Exception("legacy modes");
        stage.PlayFrom(20);await Task.Delay(180);
        Pick("BackingMode").SelectedIndex=2;await SettleRecord();
        if(alternate!=2||stage==null||!stage.Previewing||stage.PreviewTime<19.9)throw new Exception("legacy vocal playback");
        Console.WriteLine("PASS legacy a cappella derived from two MP3s");
        Track();
        await LoadTrack(Path.Combine(Environment.CurrentDirectory,"test-parts.mp3"),null,false,null,true);
        if(fileOriginal==null||Pick("BackingMode").Items.Count!=3||fileMusic!=null)throw new Exception("single audio setup");
        SeekTrack(2,true);
        Pick("BackingMode").SelectedIndex=1;await SettleRecord();
        if(fileMode!=1||fileVocal!=back||fileMusic==null||trackPreview==null||trackPreview.Seconds<1.95||Recording||Have)throw new Exception("local split "+Label("Status").Text);
        var bed=fileMusic;
        for(int i=0;i<back.Length;i+=101)if(Math.Abs(back[i]+bed[i]-fileOriginal[i])>.00001)throw new Exception("single file mix");
        Pick("BackingMode").SelectedIndex=2;await SettleRecord();
        if(back!=bed)throw new Exception("cached instrumental");
        Pick("BackingKey").SelectedIndex=7;await SettleRecord();
        if(fileMode!=2||sessionKey!=1||back==bed||fileMusic!=bed)throw new Exception("transposed single audio");
        Pick("BackingKey").SelectedIndex=6;await SettleRecord();
        Pick("BackingMode").SelectedIndex=0;await SettleRecord();
        if(back!=fileOriginal||fileMusic!=bed||fileMode!=0)throw new Exception("original mix");
        StopTrackPreview(true);
        var testTake=Enumerable.Range(0,2*Audio.Rate).Select(i=>(float)(Math.Sin(i*2*Math.PI*220/Audio.Rate)*.1)).ToArray();
        var safety=(float[])testTake.Clone();
        Adopt(testTake);await UpdateBackingMix();
        if(result==null||result.Mix==null||!NeedsSave)throw new Exception("initial take");
        var initialMix=result.Mix;
        SeekTrack(1.5,true);
        Pick("BackingMode").SelectedIndex=2;await SettleRecord();
        if(!Have||!NeedsSave||source!=testTake||!source.SequenceEqual(safety)||back!=bed||result.Mix==initialMix||result.Mix==null||dirty||trackPreview==null||Recording)
            throw new Exception("preview changed the take");
        pages.SelectedIndex=2;await Task.Delay(100);pages.SelectedIndex=1;await SettleRecord();
        if(trackPreview!=null||back!=bed||source!=testTake||!NeedsSave)throw new Exception("auto transfer over an unsaved take");
        Console.WriteLine("PASS source take preserved during preview, mix changes and tab switches");
        OpenCut();if(!Slide("Shift").IsVisible)throw new Exception("missing trim timing");
        if(!Config().Trim||!Config().AutoTiming)throw new Exception("automatic timing off");
        Slide("Shift").Value=75;SetRange(500,source.Length-600);
        livePane.Shot("qa-trim.png");CloseTools();
        if(takeShift!=null||cutIn!=-1)throw new Exception("timing should cancel");
        OpenCut();Slide("Shift").Value=-55;SetRange(450,source.Length-500);CommitEdges();
        if(Config().Delay!=-55||Config().AutoTiming||cutIn!=450||cutOut!=source.Length-500)throw new Exception("manual timing lost");
        OpenCut();Btn("AutoTiming").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));CommitEdges();
        if(!Config().AutoTiming||Config().Delay!=0||!source.SequenceEqual(safety))throw new Exception("timing reset");
        Console.WriteLine("PASS Adjust trim apply, cancel, automatic reset and intact source");
        ClearPriorTake();
        Track();if(fileOriginal!=null||fileMusic!=null||fileVocal!=null)throw new Exception("single file cleanup");
        Console.WriteLine("PASS standalone MP3, local separation, pitch and cache");
        pages.SelectedIndex=0;
        if(!livePane.Close())throw new Exception("save on exit");
    }
    async Task SettleRecord(){
        await Task.Delay(90);
        for(int n=0;busy&&n<340;n++)await Task.Delay(80);
        if(busy)throw new Exception("slow recording load");
        await Task.Delay(100);
    }
 }
}
