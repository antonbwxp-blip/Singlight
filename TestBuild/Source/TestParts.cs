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
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool DrawIconEx(IntPtr dc,int x,int y,IntPtr icon,int w,int h,uint frame,IntPtr brush,uint flags);
    static void CheckTaskbarColor(int size,string name){
        var cursor=TaskbarCursor.LoadHand(size,name);
        Must(cursor!=IntPtr.Zero,"load full-color taskbar cursor");
        try{
            using(var bitmap=new System.Drawing.Bitmap(size,size,System.Drawing.Imaging.PixelFormat.Format24bppRgb)){
                using(var g=System.Drawing.Graphics.FromImage(bitmap)){
                    g.Clear(System.Drawing.Color.FromArgb(35,29,29));
                    var dc=g.GetHdc();
                    try{Must(DrawIconEx(dc,0,0,cursor,size,size,0,IntPtr.Zero,3),"draw taskbar cursor");}
                    finally{g.ReleaseHdc(dc);}
                }
                int red=0,peak=0;
                for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                    var pixel=bitmap.GetPixel(x,y);
                    peak=Math.Max(peak,(int)pixel.R);
                    if(pixel.R>100&&pixel.R>pixel.G*1.4)red++;
                }
                Must(peak>=175&&peak<=200&&red>size*size/10&&bitmap.GetPixel(0,size-1).R==35,"subdued red hand and transparent corners");
            }
        }finally{TaskbarCursor.DestroyCursor(cursor);}
    }
    static void ChorusEndChecks(){
        var p=new Project{Duration=50,LyricSource="Automatic transcription"};
        foreach(double a in new[]{1.0,11,21}){
            var l=new Line(a,a+3,"Through the night we fly"){EstimatedMarks=true,Marks=new[]{0.0,.2,.3,.4,.6}};
            p.Lines.Add(l);
        }
        var late=p.Lines[2];
        late.B=25;late.Marks=new[]{0.0,.15,.225,.3,.96};
        var peaks=new[]{new VocalAlignment.Peak{Letter='F',Time=22.88,Confidence=.92},
            new VocalAlignment.Peak{Letter='L',Time=23,Confidence=.85}};
        var levels=new double[2500];
        for(int k=1138;k<1180;k++)levels[k]=.13;
        late.Check="Edited";
        Must(VocalAlignment.ReviewChorusEnds(p,peaks,levels)==0,"leave edited repeats alone");
        late.Check="Synced";
        Must(VocalAlignment.ReviewChorusEnds(p,peaks.Take(1).ToArray(),levels)==0,"require local word evidence");
        Must(VocalAlignment.ReviewChorusEnds(p,peaks,levels)==1&&Math.Abs(late.A+late.Marks[4]*(late.B-late.A)-22.8)<.001&&
            Math.Abs(late.B-23.65)<.001,"move late word to matching chorus and stop before rest");
        foreach(double a in new[]{31.0,41})p.Lines.Add(new Line(a,a+5,"Over the night we fly"){
            EstimatedMarks=true,Marks=new[]{0.0,.12,.18,.24,.36}});
        for(int k=1750;k<1875;k++)levels[k]=.15;
        for(int k=2250;k<2350;k++)levels[k]=.15;
        var extra=peaks.Concat(new[]{new VocalAlignment.Peak{Letter='B',Time=46.25,Confidence=.85}}).ToArray();
        Must(VocalAlignment.ReviewChorusEnds(p,extra,levels)==1&&Math.Abs(p.Lines[3].B-37.55)<.001&&
            Math.Abs(p.Lines[3].Marks[4]*6.55-1.8)<.001&&p.Lines[4].B==46&&
            VocalAlignment.ReviewChorusEnds(p,extra,levels)==0,"follow held note through release, preserve new consonants");
        Console.WriteLine("PASS chorus ending evidence, holds, rests and protected edits");
    }
    static void LeadChecks(){
        ChorusEndChecks();
        var p=new Project{Duration=10,LyricSource="Automatic transcription"};
        var l=new Line(1,3,"High in the air"){EstimatedMarks=true,Marks=new[]{0.0,.6,.7,.8}};
        var m=new Line(4,6,"Take an SOS"){EstimatedMarks=true,Marks=new[]{0.0,.26,.34}};
        p.Lines.Add(l);p.Lines.Add(m);
        var h="HAXIKINAS".Select((a,i)=>new VocalAlignment.Peak{Letter=a,Confidence=.9,
            Time=new[]{1.08,1.65,1.77,2.27,4.22,4.30,4.34,4.60,4.64}[i]}).ToArray();
        var file=Path.GetTempFileName();
        try{
            Action<double> tone=at=>{
                using(var f=new BinaryWriter(File.Create(file)))for(int i=0;i<48000;i++)
                    f.Write((short)(5200*Math.Sin(2*Math.PI*(i<at*16000?550:150)*i/16000)));
            };
            tone(0);
            Must(VocalAlignment.ReviewLead(p,h,file)==1&&l.A==1&&m.Marks[1]<.14&&m.Marks[2]==.26,"hold real onset, unmerge article");
            tone(1.62);l.Check="Edited";
            Must(VocalAlignment.ReviewLead(p,h,file)==0,"lead edit retained");
            l.Check="Aligned";
            Must(VocalAlignment.ReviewLead(p,h,file)==1&&l.A==1.6&&Math.Abs(l.A+l.Marks[1]*(l.B-l.A)-2.2)<.0001&&
                VocalAlignment.ReviewLead(p,h,file)==0,"separate high intro, preserve following words");
        }finally{File.Delete(file);}
        Console.WriteLine("PASS vocal register transition and article before letter names");
        p.Lines.Clear();
        var guide=new Line(1,5,"We could hold it still"){EstimatedMarks=true,Marks=new[]{0.0,.125,.25,.375,.50}};
        var copy=new Line(6,10,"We could hold it still"){EstimatedMarks=true,Marks=new[]{0.0,.125,.25,.375,.825}};
        p.Lines.Add(guide);p.Lines.Add(copy);
        var sample=Path.GetTempFileName();
        try{
            var levels=Enumerable.Repeat(.1,500).ToArray();
            var random=new Random(7);
            var sound=Enumerable.Range(0,80000).Select(i=>(short)random.Next(-5000,5001)).ToArray();
            using(var stream=new BinaryWriter(File.Create(sample))){
                foreach(short v in sound)stream.Write(v);
                foreach(short v in sound)stream.Write((short)random.Next(-5000,5001));
            }
            Must(VocalAlignment.ReviewHeldSamples(p,levels,sample)==0,"same words alone are insufficient");
            using(var stream=new BinaryWriter(File.Create(sample))){
                foreach(short v in sound)stream.Write(v);
                foreach(short v in sound)stream.Write((short)-v);
            }
            copy.Check="Edited";
            Must(VocalAlignment.ReviewHeldSamples(p,levels,sample)==0,"preserve edited repeat");
            copy.Check="Aligned";
            Must(VocalAlignment.ReviewHeldSamples(p,levels,sample)==1&&copy.Marks.Last()==.5&&
                VocalAlignment.ReviewHeldSamples(p,levels,sample)==0,"borrow the repeated sample's held note once");
        }finally{File.Delete(sample);}
        Console.WriteLine("PASS repeated vocal samples, protected edits and held note timing");
        p.Lines.Clear();
        var e=new double[600];
        for(int j=0;j<2;j++){
            int k=50+250*j;
            p.Lines.Add(new Line(k*.02,k*.02+2.84,"In the air"){Marks=new[]{0.0,.2,.35},EstimatedMarks=true});
            for(int i=k;i<k+135;i++)e[i]=.08;
            for(int i=0;i<3;i++)e[k+108+i*9]=.005;
        }
        e[408]=.08;
        Must(VocalAlignment.ReviewTails(p,e).Count==0,"single stutter is insufficient");
        e[408]=.005;
        Must(VocalAlignment.ReviewTails(p,e).Count==2&&Math.Abs(p.Lines[0].B-3.17)<.001&&
            VocalAlignment.ReviewTails(p,e).Count==0,"separate matching gated repeats once");
        Must(HellscapeCursor.FrameHit(2)&&HellscapeCursor.FrameHit(15)&&!HellscapeCursor.FrameHit(1),"non-client cursor only");
        Console.WriteLine("PASS repeated gated vocal effects and Hellscape window frame");
        p.Lines.Clear();
        e=Enumerable.Repeat(.1,600).ToArray();
        var gaps=new List<VocalAlignment.Peak>();
        for(int i=0;i<3;i++){
            p.Lines.Add(new Line(i*3,i*3+2,"In a moment"){Marks=new[]{0.0,.3,.48},EstimatedMarks=true});
            e[i*150+25]=.02;
            gaps.Add(new VocalAlignment.Peak{Letter='|',Time=i*3+.5,Confidence=.8});
        }
        Must(VocalAlignment.ReviewLead(p,gaps.ToArray(),null,e)==3&&p.Lines.All(r=>Math.Abs(2*r.Marks[2]-.53)<.001)
            &&VocalAlignment.ReviewLead(p,gaps.ToArray(),null,e)==0,"repeat-specific pickup");
        Console.WriteLine("PASS repeated short articles follow each performance");
    }
    static void OnsetChecks(){
        LeadChecks();
        var p=new Project{Hash=new string('A',64),Duration=5};
        var e=Enumerable.Range(0,250).Select(i=>i%25<12?.01:.10).ToArray();
        var track=OnsetNet.Extract(p,e,new[]{1.0},true);
        Must(track!=null&&track.Frames.Length==45&&OnsetNet.Fit(new List<OnsetNet.Track>{track},null)==null,"tiny timing corpus stays inactive");
        var line=new Line(1,3,"One two three"){Marks=new[]{0.0,.25,.75},EstimatedMarks=true,Check="Edited"};
        p.Lines.Add(line);
        var w=new double[277];w[w.Length-1]=1;
        OnsetNet.Track sample;
        var peaks=new[]{new VocalAlignment.Peak{Time=1.55,Letter='T',Confidence=.99}};
        Must(VocalAlignment.NeuralTiming(p,e,peaks,w,out sample)==0&&line.Marks.Last()==.75,"manual timestamps are immutable");
        line.Check="Aligned";
        Must(VocalAlignment.NeuralTiming(p,e,peaks,w,out sample)==1&&line.A==1&&line.B==3&&line.Marks[1]==.25&&
            Math.Abs(line.Marks[2]-.79)<.0001,"preserve strong phonemes and bound neural shifts");
        Must(!OnsetNet.Improves(new OnsetNet.State(),w),"no weights accepted without validation");
        var home=Path.Combine(Environment.CurrentDirectory,"qa",Guid.NewGuid().ToString("N"));
        var folder=Directory.CreateDirectory(Path.Combine(home,"Arrangements"));
        var profile=Path.Combine(home,"user");
        var portable=Path.Combine(folder.FullName,"onsets-v1.json");
        Must(OnsetNet.LearningPath(home,profile)==Path.Combine(profile,"Singlight Studio","onsets-v1.json"),"preserve default timing store");
        File.WriteAllText(portable,"{}");
        Must(OnsetNet.LearningPath(home,profile)==portable,"honor existing portable timing store");
        Console.WriteLine("PASS portable and default timing data paths");
        Console.WriteLine("PASS neural timing boundaries, evidence, edit and validation guards");
    }
    static void RepeatedWordChecks(){
        var p=new Project{Duration=16};
        var e=new double[800];
        var rng=new Random(327);
        for(int k=0;k<100;k++)e[50+k]=e[300+k]=e[550+k]=.05+.14*rng.NextDouble();
        for(int i=0;i<3;i++){
            double a=1+i*5;
            p.Lines.Add(new Line(a,a+2,"if you can hear me"){
                Marks=i==0?new[]{0,.07,.16,.24,.60}:new[]{0,.07,.34,.56,.60},EstimatedMarks=true,
                Releases=i==0?null:new[]{.07,.34,.56,.60,1.0}});
        }
        var hits=new[]{new VocalAlignment.Peak{Letter='H',Time=6.54,Confidence=.9}};
        var row=p.Lines[1];var ct=CancellationToken.None;
        row.Check="Edited";
        Must(VocalAlignment.CheckVocalEdges(p,e,hits,ct)==0,"manual repeated pair");
        row.Check="Aligned";row.Releases[2]=.42;
        Must(VocalAlignment.CheckVocalEdges(p,e,hits,ct)==0,"protected rest");
        row.Releases[2]=.56;
        Must(VocalAlignment.CheckVocalEdges(p,e,hits,ct)==1&&Math.Abs(row.Marks[3]-.23)<.001&&
             Math.Abs(row.Marks[2]-.16)<.001&&p.Lines[2].Marks[3]==.56&&
             VocalAlignment.CheckVocalEdges(p,e,hits,ct)==0,"repeat pair requires a local attack and is stable");
        p.Lines.Clear();
        for(int i=0;i<3;i++){
            double a=1+i*5,b=i==1?a+.5:a;
            p.Lines.Add(new Line(a-1,b,"tell you"){EstimatedMarks=true,Marks=new[]{0,.60/(b-a+1)}});
            p.Lines.Add(new Line(b,a+2,"how it ends"){EstimatedMarks=true,Marks=new[]{0,(a+.7-b)/(a+2-b),(a+1.3-b)/(a+2-b)}});
        }
        p.ParagraphTimes=new[]{6.5};
        Must(VocalAlignment.CheckVocalEdges(p,e,hits,ct)==0,"keep existing consonant");
        hits[0].Time=6.08;
        Must(VocalAlignment.CheckVocalEdges(p,e,hits,ct)==1&&p.Lines[2].B==6&&p.Lines[3].A==6&&
            p.ParagraphTimes[0]==6&&Math.Abs(p.Lines[2].Marks[1]-.60)<.001&&
            VocalAlignment.CheckVocalEdges(p,e,hits,ct)==0,"pickup repair keeps adjoining words and paragraph aligned");
        var held=new Project{Duration=12,ParagraphTimes=new[]{.6}};
        var first=new Line(.6,5,"waiting for you"){EstimatedMarks=true,Marks=new[]{0,2.9/4.4,3.5/4.4}};
        var second=new Line(6,12,"oh my dear"){EstimatedMarks=true,Marks=new[]{0,.1,.7}};
        held.Lines.Add(first);held.Lines.Add(second);
        var sustained=Enumerable.Repeat(.12,600).ToArray();
        var cues=new[]{new VocalAlignment.Peak{Time=9.45,Letter='O',Confidence=.8},
            new VocalAlignment.Peak{Time=9.8,Letter='|',Confidence=.8},
            new VocalAlignment.Peak{Time=10.2,Letter='D',Confidence=.9}};
        first.Check="Edited";
        Must(VocalAlignment.CheckVocalEdges(held,sustained,cues,ct)==1&&first.A==.6&&
            Math.Abs(second.Marks[1]*6-3.84)<.001,"held vowel ends at word break, edited start protected");
        first.Check="Synced";
        Must(VocalAlignment.CheckVocalEdges(held,sustained,cues,ct)==1&&first.A==0&&held.ParagraphTimes[0]==0&&
            Math.Abs(first.Marks[1]*5-3.5)<.001&&VocalAlignment.CheckVocalEdges(held,sustained,cues,ct)==0,
            "sustained first attack recovered without moving later cues");
        Console.WriteLine("PASS repeated word timing, local evidence, manual edits, rests and pickups");
    }
    static void AfterBreakChecks(){
        var p=new Project{Duration=12,ParagraphTimes=new[]{6.4}};
        p.Lines.Add(new Line(1,5.4,"you and me"));
        var l=new Line(6.4,8.4,"slow down now"){Marks=new[]{0,.15,.45},EstimatedMarks=true};
        p.Lines.Add(l);
        var levels=Enumerable.Repeat(.10,600).ToArray();
        var hits=new[]{new VocalAlignment.Peak{Letter='S',Time=6.04,Confidence=.75},
            new VocalAlignment.Peak{Letter='L',Time=6.12,Confidence=.7},
            new VocalAlignment.Peak{Letter='W',Time=6.57,Confidence=.8},
            new VocalAlignment.Peak{Letter='D',Time=6.77,Confidence=.8}};
        Func<int> check=()=>VocalAlignment.CheckVocalEdges(p,levels,hits,CancellationToken.None);
        Must(check()==0,"no attack after break");
        levels[298]=levels[299]=.03;
        l.Check="Edited";Must(check()==0,"keep edited entrance");
        l.Check="Aligned";p.LyricSource="Imported LRC";Must(check()==0,"keep supplied timestamps");
        p.LyricSource=null;hits[3].Letter='X';Must(check()==0,"require second word");
        hits[3].Letter='D';hits[1].Letter='X';Must(check()==0,"ignore unrelated attack");
        hits[1].Letter='L';
        Must(check()==1&&l.A==6&&p.ParagraphTimes[0]==6&&Math.Abs(l.A+l.Marks[1]*(l.B-l.A)-6.7)<.00001&&
            Math.Abs(l.A+l.Marks[2]*(l.B-l.A)-7.3)<.00001&&check()==0,"stable first word after break");
        Console.WriteLine("PASS post-break pickup, paragraph, later cues and protected timing");
    }
    static void FalseStartChecks(){
        var p=new Project{Duration=16,ParagraphTimes=new[]{5.0}};
        p.Lines.Add(new Line(1,3,"let me go again"){EstimatedMarks=true,Marks=new[]{0,.15,.4,.64}});
        var row=new Line(5,8,"let me go"){EstimatedMarks=true,Marks=new[]{0,.5,2.0/3}};
        p.Lines.Add(row);
        var levels=Enumerable.Repeat(.1,800).ToArray();
        levels[308]=levels[309]=.012;
        var hits=new[]{new VocalAlignment.Peak{Time=6.41,Letter='T',Confidence=.62},
                       new VocalAlignment.Peak{Time=6.53,Letter='|',Confidence=.91}};
        Func<int> check=()=>VocalAlignment.CheckVocalEdges(p,levels,hits,CancellationToken.None);
        Must(check()==0,"a single repeat is insufficient");
        p.Lines.Add(new Line(10,12,"let me go"){EstimatedMarks=true,Marks=new[]{0,.17,.42}});
        row.Check="Edited";Must(check()==0,"keep manual start");
        row.Check="Aligned";row.Releases=new[]{.20,.65,1};Must(check()==0,"keep genuine rest");
        row.Releases=null;levels[309]=.10;Must(check()==0,"protect held opening");
        levels[309]=.012;hits[0].Letter='P';Must(check()==0,"require ending sound");
        hits[0].Letter='T';
        Must(check()==1&&row.A==6.2&&p.ParagraphTimes[0]==6.2&&Math.Abs(row.A+row.Marks[1]*(row.B-row.A)-6.5)<.00001&&
             Math.Abs(row.A+row.Marks[2]*(row.B-row.A)-7)<.00001&&check()==0,"skip echo and keep later words anchored");
        Console.WriteLine("PASS repeated opening across different line breaks, held note and edit protection");
    }
    static void RepeatChecks(){
        RepeatedWordChecks();
        AfterBreakChecks();
        FalseStartChecks();
        var test=new Project{Duration=15,LyricSource="Aligned"};
        foreach(int first in new[]{1,5,9}){
            test.Lines.Add(new Line(first,first+3,"the day is here now"){
                EstimatedMarks=true,Marks=new[]{0,.1,first==1?.30:.20,.36,.60}});
        }
        var volume=Enumerable.Repeat(.2,750).ToArray();
        for(int i=166;i<200;i++)volume[i]=.023;
        var hits=new[]{new VocalAlignment.Peak{Time=1.68,Letter='I',Confidence=.9},
            new VocalAlignment.Peak{Time=3,Letter='N',Confidence=.9}};
        var firstLine=test.Lines[0];
        firstLine.Check="Edited";
        Must(VocalAlignment.CheckVocalEdges(test,volume,hits,CancellationToken.None)==0,"protect edits");
        firstLine.Check="Aligned";
        Must(VocalAlignment.CheckVocalEdges(test,volume,hits,CancellationToken.None)==1&&
            Math.Abs(firstLine.Marks[2]*(firstLine.B-1)-.6)<.001&&Math.Abs(firstLine.B-3.42)<.001&&
            test.Lines[1].B==8&&VocalAlignment.CheckVocalEdges(test,volume,hits,CancellationToken.None)==0,
            "repeat cue with vocal support, residual tail, sustained note and second pass");
        Console.WriteLine("PASS repeated cues and vocal tails");
        OnsetChecks();
        var song=new Project{Duration=60};
        var energy=new double[3000];var random=new Random(76);
        for(int i=0;i<200;i++)energy[200+i]=energy[1200+i]=.01+.14*random.NextDouble();
        for(int i=0;i<3;i++){
            double a=4+20*i;
            song.Lines.Add(new Line(i==2?a-10:a,a+4,"three short words"){Check="Review",EstimatedMarks=true,Marks=new[]{0.0,.3,.7}});
            song.Lines.Add(new Line(a+4,a+6,"one two three four"){EstimatedMarks=true,Marks=new[]{0.0,.25,.50,.75}});
            song.Lines.Add(new Line(a+6,a+8,"a very short ending"){EstimatedMarks=true,Marks=new[]{0.0,.25,.50,.75}});
        }
        Must(VocalAlignment.RepeatRepair(song,energy)==0,"different vocal rejects timing transfer");
        Array.Copy(energy,200,energy,2200,200);
        song.Lines[6].Check="Edited";
        Must(VocalAlignment.RepeatRepair(song,energy)==0,"do not retime edited chorus");
        song.Lines[6].Check="Review";
        Must(VocalAlignment.RepeatRepair(song,energy)==1&&Math.Abs(song.Lines[6].A-44)<.01&&VocalAlignment.RepeatRepair(song,energy)==0,"match both halves of a stretched chorus once");
        Must(WordSpacing.Blend(1,5)==.35&&WordSpacing.Blend(4,5)==.85,"tempo weighting limits");
        var sampleWords=new[]{"Go","through","the","opening"};
        var learned=WordSpacing.Estimate(sampleWords,2);
        Must(learned!=null&&learned.All(v=>v>0&&v<100)&&learned.Last()>learned[2],"learned relative duration");
        Must(WordSpacing.Estimate(new[]{"one","two","שלום"},2)==null&&WordSpacing.Estimate(sampleWords,10)==null,"untrained language and tempo fallback");
        var clock=new[]{0.0,.21,1.03,1.21,2};
        Must(VocalClock.Estimate(Enumerable.Repeat(.15,110).ToArray(),0,2,sampleWords,clock).SequenceEqual(clock),"known timing stays untouched");
        Console.WriteLine("PASS neural spacing, known boundaries and unsupported language fallback");
        var hook=new Project{Duration=36};
        var signal=new double[1800];
        foreach(double t in new[]{2.0,8,20,26,30}){
            double duration=t==8?9:t==30?5:3;
            hook.Lines.Add(new Line(t,t+duration,"Echo the sound"){EstimatedMarks=true,Marks=
                t==8?new[]{0.0,.73,.78}:new[]{0.0,.18,.28}});
        }
        for(int frame=0;frame<90;frame++){
            double value=.01+.2*random.NextDouble();
            foreach(int at in new[]{2,8,20,26})signal[at*50-12+frame]=value;
        }
        Must(VocalAlignment.LearnHooks(hook,signal,false,CancellationToken.None)==0,"do not invent a silent repeat");
        Array.Copy(signal,88,signal,688,90);
        hook.Lines[2].Check="Edited";
        Must(VocalAlignment.LearnHooks(hook,signal,false,CancellationToken.None)==0,"preserve manual hook");
        hook.Lines[2].Check="Aligned";
        Must(VocalAlignment.LearnHooks(hook,signal,false,CancellationToken.None)>0&&
            hook.Lines.Select(l=>l.A).SequenceEqual(new[]{2.0,8,14,20,26})&&
            VocalAlignment.LearnHooks(hook,signal,false,CancellationToken.None)==0,"locate skipped repeat by sound exactly once");
        Console.WriteLine("PASS automatic hook timing, silent gaps and protected lines");
        Console.WriteLine("PASS stretched chorus, acoustic veto and manual edits");
    }
    static void PhraseChecks(){
        RepeatChecks();
        const string alphabet="----|ETAONIHSRDLUMWCFGYPBVK'XJQZ";
        string[] words={"see","the","little","bell","in","snow"};
        var starts=new[]{8,28,44,66,77,94};
        var song=new Project{Duration=40,LyricSource="Imported LRC"};
        for(int i=0;i<5;i++)song.Lines.Add(new Line(i*8,i*8+7,String.Join(" ",words)){
            Check=i==3?"Edited":"Synced",EstimatedMarks=i!=4,Marks=new[]{0.0,.16,.31,.48,.66,.82}});
        string path=Path.GetTempFileName();
        try{
            var e=new double[2000];var random=new Random(31);
            var frames=new int[e.Length];
            for(int i=0;i<350;i++){
                e[i]=e[400+6+i]=e[1200+i]=e[1600+i]=.02+.15*random.NextDouble();
                e[800+i]=.02+.15*random.NextDouble();
            }
            for(int i=0;i<words.Length;i++){
                int frame=starts[i];
                foreach(char c in words[i].ToUpperInvariant()){
                    frames[frame]=frames[1200+frame]=frames[1600+frame]=alphabet.IndexOf(c);frame+=2;
                }
                frames[frame]=4;
            }
            using(var writer=new BinaryWriter(File.Create(path)))
                foreach(int label in frames)for(int k=0;k<alphabet.Length;k++)writer.Write(k==label?9f:-9f);
            var before=song.Lines[0].Marks;
            var detached=new Dictionary<double,Line>();
            VocalAlignment.TimePhrases(song,"en",path,e,CancellationToken.None,detached);
            Must(detached.Count==2&&song.Lines.All(l=>l.Marks.SequenceEqual(before)),"calibration must be detached");
            Must(VocalAlignment.TimePhrases(song,"en",path,e,CancellationToken.None)==2,"phrase and matched repeat only");
            for(int i=0;i<2;i++)for(int j=1;j<words.Length;j++)
                Must(Math.Abs(song.Lines[i].Marks[j]*7-(starts[j]*.02-.07+i*.12))<.03,"sustained final note or shifted repeat");
            Must(song.Lines.Skip(2).All(l=>l.Marks.SequenceEqual(before)),"unrelated audio, edited and word-timed lyrics");
            Must(VocalAlignment.TimePhrases(song,"en",path,e,CancellationToken.None)==0,"timing stability");
            File.WriteAllBytes(path,new byte[8]);
            Must(VocalAlignment.TimePhrases(song,"en",path,e,CancellationToken.None)==0,"ignore truncated output");
            Console.WriteLine("PASS held vowels, repeated letters, masked vocal repeat, timing stability and protected edits");
        }finally{File.Delete(path);}
    }
    static void CheckDisplacedHebrew(){
        var p=new Project{Duration=24,LyricSource="Pasted lyrics",ParagraphTimes=new[]{2.0}};
        var first=new Line(2,5,"אור נעים בבית"){Check="Review",EstimatedMarks=true,Marks=new[]{0,.3,.6}};
        p.Lines.Add(first);
        p.Lines.Add(new Line(15,17,"ערב טוב"){Check="Edited",Marks=new[]{0,.5}});
        p.Lines.Add(new Line(20,22,"סוף היום"){Check="Edited",Marks=new[]{0,.5}});
        const string alphabet="תטעךקצפכיח'זףגרהדשמאבץסןנםו|ל?-";
        var scores=Enumerable.Repeat(-16f,1200*alphabet.Length).ToArray();
        var energy=new double[1200];
        for(int i=0;i<1200;i++)scores[(i+1)*alphabet.Length-1]=0;
        Must(VocalAlignment.ReviewTiming(p,scores,energy,true,CancellationToken.None)==0,"no evidence in instrumental");
        int frame=456;
        foreach(char c in "אור|נעים|בבית"){
            scores[(frame+1)*alphabet.Length-1]=-16;
            scores[frame*alphabet.Length+alphabet.IndexOf(c)]=0;
            for(int i=frame-3;i<frame+9;i++)energy[i]=.15;
            frame+=8;
        }
        Must(VocalAlignment.ReviewTiming(p,scores,energy,true,CancellationToken.None)==1&&
            Math.Abs(first.A-9.05)<.01&&p.ParagraphTimes[0]==9.05&&p.Lines[1].A==15&&
            VocalAlignment.ReviewTiming(p,scores,energy,true,CancellationToken.None)==0,"Hebrew line after instrumental");
        Console.WriteLine("PASS displaced Hebrew entrance, stable edits and paragraph");
    }
    static void TranscriptChecks(){
        PhraseChecks();
        CheckDisplacedHebrew();
        var song=new Project{Title="Test Tune (Official HD Music Video) [4K]",Artist="Example",Duration=39,LyricSource="Automatic transcription",Lines=new List<Line>()};
        Must(Lyrics.Queries(song).First().EndsWith("artist_name=Example&track_name=Test%20Tune"),"video tags leaked into lookup");
        Must(Lyrics.BaseTitle("Tune (Live) [Official Music Video]")=="Tune (Live)"&&
            Lyrics.BaseTitle("Tune (Acoustic)")=="Tune (Acoustic)","wrong edition");
        string[] lines={"open up the window","birds fly past the station","walking in the morning","green leaves touch the river","someone meets the sunrise","let the sunlight through"};
        for(int i=0;i<lines.Length;i++)song.Lines.Add(new Line(2+6*i,6+6*i,i==2?"walking invented phrase in the morning":lines[i]));
        var a=Arrangement.Create(song);var original=a.Copy();
        Must(LiveLyricsPane.CanRestore(song,a,original),"rough transcript");
        var trimmed=a.Copy();int first=Array.FindIndex(trimmed.Words,w=>w.Text=="invented");
        trimmed.Words[first].BreakBefore=true;
        trimmed.Words[first+2].Role=PartRole.Backing;
        Must(trimmed.DeleteWords(first,first+1)&&trimmed.Words[first].Text=="in"&&
            trimmed.Words[first].BreakBefore&&trimmed.Words[first].Role==PartRole.Backing&&
            trimmed.Words[first].Start==original.Words[first+2].Start&&trimmed.Words[first-1].End==original.Words[first-1].End&&
            !LiveLyricsPane.CanRestore(song,trimmed,original),"remove extra words without changing timing");
        Must(!trimmed.DeleteWords(0,trimmed.Words.Length-1)&&trimmed.DeleteWords(0,first-1)&&
            !trimmed.Words[0].BreakBefore&&trimmed.DeleteWords(1,trimmed.Words.Length-1)&&
            trimmed.Words.Length==1&&!trimmed.DeleteWords(0,0),"preserve at least one timed word");
        Console.WriteLine("PASS lyric deletion, paragraph boundaries, timing and singer ownership");
        a.Words[0].Manual=true;Must(!LiveLyricsPane.CanRestore(song,a,original),"manual singer");
        a=original.Copy();a.Words[0].TextEdited=true;Must(!LiveLyricsPane.CanRestore(song,a,original),"manual text");
        a=original.Copy();a.Words[3].BreakEdited=true;Must(!LiveLyricsPane.CanRestore(song,a,original),"manual paragraph");
        var data=new SingerCredits.Evidence();string body=String.Join("\n",lines);
        data.Add("first",body);data.Add("first",body+" ");
        Must(data.Recover(song,CancellationToken.None)==null,"one untimed site voted twice");
        data.Add("other",body);
        var result=data.Recover(song,CancellationToken.None);
        Must(result!=null&&result.Lines.Select(l=>l.Text).SequenceEqual(lines)&&song.Lines[2].Text.Contains("invented"),"full transcript recovery");
        var rebuilt=LiveLyricsPane.Restored(original,result);
        Must(rebuilt.Words.Length==original.Words.Length-2&&!LiveLyricsPane.CanRestore(song,rebuilt,original),"stale recheck");
        Console.WriteLine("PASS cleaned video titles, version guards, whole-phrase recovery and manual edits");
        var repeated=new List<Line>{new Line(0,1,"A"+new string('h',32)),new Line(2,4,"first clear line")};
        for(int i=0;i<10;i++)repeated.Add(new Line(5+i,6+i,"Oh, oh oh! oh oh oh oh oh oh oh oh"));
        repeated.Add(new Line(15,17,"another clear line"));
        var regions=Lyrics.VocalLoops(repeated).ToArray();
        Must(regions.Length==2&&regions[0].Item2==0&&regions[1].Item1==2&&regions[1].Item2==11,"cross-row vocal loop detection");
        var draft=new Project{Duration=18,Draft=repeated};
        Must(!Lyrics.PrepareAutomatic(draft,false)&&draft.ReviewRequired&&draft.Draft==repeated&&draft.Lines.Count==0,"never publish unverified loops");
        Must(!Lyrics.PrepareAutomatic(draft,false)&&draft.ReviewRequired,"automatic second pass cannot bypass review");
        Lyrics.AcceptTimingPreview(draft);
        Must(!draft.ReviewRequired&&draft.Lines.Count==13,"explicit preview acceptance");
        var timed=new Project{Duration=18,Draft=repeated,TimingPreview=repeated,VocalReview=true};
        Must(Lyrics.PrepareAutomatic(timed,false)&&timed.Lines==repeated&&!timed.Pending,"timed sheet bypasses speech-only guard");
        var chorus=Enumerable.Range(0,6).Select(i=>new Line(i*6,i*6+5,"oh oh oh oh come back home")).ToList();
        Must(!Lyrics.VocalLoops(chorus).Any(),"keep ordinary repeated chorus");
        var plausible=new Project{Duration=36,Draft=chorus};
        Must(!Lyrics.PrepareAutomatic(plausible,false)&&plausible.ReviewRequired,"never silently accept fluent guesses");
        Lyrics.RequireVerification(plausible,false);
        var saved=Singlight.Studio.Json().Deserialize<Project>(Singlight.Studio.Json().Serialize(plausible));
        Must(saved.ReviewRequired&&saved.VerificationIssue!=null&&!Lyrics.PrepareAutomatic(saved,false),"retain reason after reopening");
        Lyrics.RequireVerification(saved,true);
        Must(saved.VerificationIssue!=plausible.VerificationIssue,"distinguish source mismatch from missing lyrics");
        var pitch=new byte[150+39*50];
        for(int i=0;i<6;i++)for(int t=0;t<120;t++)pitch[150+(2+6*i)*50+t]=60;
        var vocal=new Project{Duration=39,Title="Test Tune",Artist="Example",PitchGuide=Convert.ToBase64String(pitch)};
        var exact=new Lyrics.Record{artistName="Example",trackName="Test Tune",duration=39,
            syncedLyrics=String.Join("\n",lines.Select((row,i)=>"["+Singlight.Studio.Clock(2+6*i)+"]"+row))};
        var sheet=Lyrics.ExactClock(vocal,new[]{exact});
        Must(sheet!=null&&sheet.Lines.Select(l=>l.Text).SequenceEqual(lines),"correct sheet without recognized words");
        var alternate=new Lyrics.Record{artistName=exact.artistName,trackName=exact.trackName,duration=39};
        string originalSheet=exact.syncedLyrics;
        exact.syncedLyrics=originalSheet.Replace(lines[1],lines[1]+" (yeah)");
        alternate.syncedLyrics=originalSheet.Replace(lines[1],lines[1]+" (yes)");
        var picked=Lyrics.ExactClock(vocal,new[]{exact,alternate});
        Must(picked!=null&&picked.Lines[1].Text==lines[1]+" (yeah)","keep one intact sheet for equivalent backing cues");
        alternate.syncedLyrics=originalSheet.Replace(lines[1],lines[1]+" (oh, oh-oh)");
        Must(Lyrics.ExactClock(vocal,new[]{exact,alternate})!=null,"short parenthetical vocalizations");
        alternate.syncedLyrics=originalSheet.Replace(lines[1],lines[1]+" (different words)");
        Must(Lyrics.ExactClock(vocal,new[]{exact,alternate})==null,"real backing lyric disagreement");
        alternate.syncedLyrics=exact.syncedLyrics.Replace("birds","trains");
        Must(Lyrics.ExactClock(vocal,new[]{exact,alternate})==null,"conflicting lead word");
        var later=picked.Lines.Select(l=>new Line(l.A+2,l.B+2,l.Text)).ToList();
        later[1].Text=lines[1]+" (yes)";
        Must(!Lyrics.SameLead(picked.Lines,later),"different clock despite equivalent ad libs");
        exact.syncedLyrics=originalSheet;
        Console.WriteLine("PASS short backing cues, disputed wording and edition timing");
        vocal.Lines.Add(new Line(2,3,"completely unrelated words"));
        Must(Lyrics.ExactClock(vocal,new[]{exact}).Lines.Select(l=>l.Text).SequenceEqual(lines),"speech must never supply words");
        exact.trackName="Test Tune (Live)";
        Must(Lyrics.ExactClock(vocal,new[]{exact})==null,"wrong version");
        exact.trackName="Test Tune";exact.duration=45;
        Must(Lyrics.ExactClock(vocal,new[]{exact})==null,"wrong duration");
        exact.duration=39;vocal.PitchGuide=Convert.ToBase64String(new byte[pitch.Length]);
        Must(Lyrics.ExactClock(vocal,new[]{exact})==null,"silent recording");
        Console.WriteLine("PASS catalog words, independent timing, mismatched editions and unverified draft persistence");
        var timedRows=Enumerable.Range(0,20).Select(i=>new Line(2+i*5+(i>=10?6:0),6+i*5+(i>=10?6:0),"one two three four five "+i)).ToList();
        var extraRow=new Line(52,56,"another short disputed line here");
        var withExtra=timedRows.ToList();withExtra.Insert(10,extraRow);
        var support=Enumerable.Range(0,20).SelectMany(i=>Enumerable.Range(0,12).Select(j=>new VocalAlignment.Peak{Time=timedRows[i].A+j*.16,Letter='A',Confidence=.8})).ToArray();
        Must(!Lyrics.SparseSounds(support,2,5)&&Lyrics.SparseSounds(support,52,55),"distinguish sustained sound from many onsets");
        var sustain=support.Concat(Enumerable.Range(0,9).Select(i=>new VocalAlignment.Peak{
            Letter=i%3==0?'|':'A',Time=130+i*.92,Confidence=.7})).ToArray();
        Must(Lyrics.SparseSounds(sustain,130,138.4)&&!Lyrics.SparseSounds(sustain,130,132.9),
            "judge weak boundaries by density over the gap");
        Must(Lyrics.UnsupportedExtra(withExtra,timedRows,support)&&!Lyrics.UnsupportedExtra(timedRows,withExtra,support),"only reject unsupported extra words");
        Must(!Lyrics.UnsupportedExtra(withExtra,timedRows,null),"no tiebreak without acoustic data");
        var competing=timedRows.Select(l=>new Line(l.A,l.B,l.Text)).ToList();
        competing[1].Text="different edition with changed wording";
        Must(!Lyrics.UnsupportedExtra(withExtra,competing,support),"conflicting editions need stronger evidence");
        var burst=Enumerable.Range(0,24).Select(i=>new VocalAlignment.Peak{Time=52+i*.12,Letter='B',Confidence=.85});
        Must(!Lyrics.UnsupportedExtra(withExtra,timedRows,support.Concat(burst).OrderBy(x=>x.Time).ToArray()),"keep recorded passage");
        Console.WriteLine("PASS distinguish held notes from missing words and compare conflicting editions");
        var gapSong=new Project{Duration=75};
        var activity=new byte[150+75*50];
        for(int i=0;i<12;i++){
            gapSong.Lines.Add(new Line(38.45+i*1.35,39.45+i*1.35,"sample phrase"));
            for(int j=0;j<36;j++)activity[150+(int)((38.45+i*1.35)*50)+j]=62;
        }
        var gapSheet=new List<Line>{new Line(34,38.45,"first line"),new Line(55.26,59,"following line")};
        gapSong.PitchGuide=Convert.ToBase64String(activity);
        Must(Lyrics.SkipsVocals(gapSong,gapSheet),"missed singing between 38.45 and 55.26");
        Must(!Lyrics.SkipsVocals(gapSong,gapSong.Lines),"complete vocal coverage");
        gapSong.PitchGuide=Convert.ToBase64String(new byte[activity.Length]);
        Must(!Lyrics.SkipsVocals(gapSong,gapSheet),"real instrumental gap");
        Console.WriteLine("PASS missed vocal section and instrumental break");
        repeated.ForEach(l=>l.Check="Edited");
        Must(!Lyrics.VocalLoops(repeated).Any(),"skip manual corrections");
        Console.WriteLine("PASS repeated syllables, sustained letters, review and ordinary choruses");
    }
    static void Text(){
        TranscriptChecks();
        var duetText="red blue green gold dusk dawn light glow".Split(' ');
        var ru=SingerCredits.Align(duetText,"Первый куплет: Юля\nred blue\nПрипев: Юля\ngreen gold\n[Второй куплет: Max]\ndusk dawn\nПрипев: Юля и Max (х4)\nlight glow");
        Must(SingerCredits.Names("Юля; Max").Length==2&&ru!=null&&ru.Names[4]=="Max"&&ru.Names[7]=="Юля и Max","Russian singer headings");
        var duo=new Arrangement{Words=duetText.Select(t=>new PartWord{Text=t}).ToArray()};
        duo.Words[1].Manual=true;duo.Words[1].Role=PartRole.Backing;
        duo.Credits(ru);
        Must(duo.Lead=="Юля"&&duo.Words[4].Role==PartRole.Backing&&duo.Words[1].Role==PartRole.Backing&&duo.Words[7].Group==3,"solo, manual and shared singers");
        var reprise=SoundParts.Analyze(new PartAudio{Shared=true,Lead=new float[1],Music=new float[1],Backing=new float[1]},duo,CancellationToken.None);
        reprise.VerseRoles=new[]{0,1,0,0,0,0,2,0};
        Must(reprise.ApplyVerses(duo)&&duo.Words[6].Voice=="Max"&&duo.Words[6].Role==PartRole.Backing&&duo.Words[7].Group==3&&duo.Words[1].Manual,"solo reprise within a shared chorus");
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
        Must(test.MixFrom==0&&test.Shift==6*r-240&&test.Mix.Length==bed.Length&&test.Vocal.Length==voice.Length,"short take retains entire song");
        Must(test.Mix[mark*2]>.1f&&test.Mix[(mark-1)*2]==0,"mic sample offset");
        cfg.Voice=0;cfg.Music=80;
        var whole=Master.Render(voice,bed,cfg,n=>{});
        Must(whole.Mix[r/5]>0&&whole.Mix[whole.Mix.Length-r/5]==whole.Mix[r/5],"intro or end of backing lost");
        cfg.Trim=true;
        var faded=(float[])bed.Clone();
        for(int i=16*r;i<faded.Length;i++)faded[i]=.00025f;
        var automatic=Master.Render(voice,faded,cfg,n=>{});
        Must(automatic.MixFrom==0&&automatic.Mix.Length==bed.Length&&automatic.Mix[18*r]>0,"quiet outro after mic stops");
        var live=new LiveFeed(voice,faded,automatic,true,9*r);
        var page=live.Process(9*r,cfg,automatic);
        Must(page.At(9*r,0)>0&&Math.Abs(page.At(9*r,0)-automatic.Mix[18*r])<1e-6,"live edit in outro");
        live.Close();
        cfg.CutIn=r/2;cfg.CutOut=3*r/2;
        var vocalOnly=Master.Render(voice,bed,cfg,n=>{});
        Must(vocalOnly.Mix.Length==bed.Length&&vocalOnly.Vocal.SequenceEqual(voice),"manual mix trim preserves mastered vocal and backing");
        cfg.TrimMusic=true;
        var clipped=Master.Render(voice,bed,cfg,n=>{});
        Must(clipped.MixFrom==clipped.From+test.Shift&&clipped.Mix.Length==2*(clipped.To-clipped.From),"explicit trim");
        cfg.TrimMusic=false;cfg.CutIn=0;cfg.CutOut=voice.Length;
        var restored=Master.Render(voice,bed,cfg,n=>{});
        Must(restored.Mix.SequenceEqual(whole.Mix)&&restored.Vocal.SequenceEqual(voice),"restore full song and take");
        Console.WriteLine("PASS intro cue, calibration, short take, live outro, explicit crop and full restore");
        var take=new float[4*r];var backing=new float[8*r];
        for(int i=r;i<3*r;i++)take[i]=(float)(.12*Math.Sin(i*2*Math.PI*230/r));
        take[r/4]=.20f;take[4*r-r/4]=.22f;
        var options=new Settings{Bypass=true,Trim=true,Music=0};
        var auto=Master.Render(take,backing,options,n=>{});
        Must(auto.From>r/4&&auto.To<4*r-r/4&&auto.Vocal.SequenceEqual(take)&&auto.Mix[r/2]==0&&auto.Mix[8*r-r/2]==0,
            "automatic cuts remove edge clicks from Mix alone");
        options.CutIn=r;options.CutOut=3*r;
        var trimmed=Master.Render(take,backing,options,n=>{});
        var solo=new LiveFeed(take,backing,trimmed,false,0);
        Must(solo.Frames==take.Length&&solo.Offset==0&&solo.Process(0,options,trimmed).At(r/4,0)==take[r/4]&&
            solo.Process(7*r/2,options,trimmed).At(4*r-r/4,0)==take[4*r-r/4],"mastered keeps both edges during edits");
        solo.Close();
        var onBed=new LiveFeed(take,backing,trimmed,true,0);
        Must(onBed.Process(0,options,trimmed).At(r/4,0)==0,"mix preview respects cut");
        onBed.Close();
        options.Bypass=false;options.Reduction=0;options.TrimMusic=true;
        options.Fx.Echo=18;options.Fx.Time=310;
        var cutWet=Master.Render(take,backing,options,n=>{});
        options.Trim=false;
        var fullWet=Master.Render(take,backing,options,n=>{});
        Must(cutWet.Vocal.SequenceEqual(fullWet.Vocal)&&cutWet.Vocal.Length>=take.Length*cutWet.VocalChannels&&
            cutWet.MixFrom==r&&cutWet.Mix.Length==4*r&&fullWet.MixFrom==0,"wet master unchanged by cropped mix");
        Console.WriteLine("PASS Mastered keeps both edges with automatic and manual mix trim, effects and live preview");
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
        Must(levels.Onset>.7,"bass entry launches a ripple");
        Must(levels.Bass>.9&&levels.Level.Take(6).Max()>.85&&levels.Level.Skip(20).Max()<.02,"bass vs queued treble");
        levels.Sample(ring,200000+1920*23,1);
        Must(levels.Air>.8,"treble lights starfield");
        Must(levels.Bass<.01&&levels.Level.Skip(32).Max()>.85,"treble on the played frame");
        levels.Sample(new OutputWindow(1,0),0,2);
        Must(levels.Level.Max()<.001,"silent playback");
        levels.Clear();
        var notes=new OutputWindow(1,0);
        var note=new byte[4096];
        for(int i=0;i<2048;i++){
            short sample=(short)(13000*Math.Sin(2*Math.PI*i*440/48000));
            note[2*i]=(byte)sample;note[2*i+1]=(byte)(sample>>8);
        }
        notes.Write(note,note.Length);
        levels.Sample(notes,1024,.02);
        Must(levels.Intensity<.08,"no flash on a single transient");
        for(int i=0;i<85;i++)levels.Sample(notes,1024,.02);
        Must(levels.Intensity>.95,"sustained chorus energizes the fill");
        levels.Sample(new OutputWindow(1,0),0,.15);
        Must(levels.Intensity>.70&&levels.Intensity<.99,"smooth decay between notes");
        Must(levels.Onset==0&&levels.Impact<.01,"sustained note does not retrigger a drop");
        levels.Clear();Must(levels.Impact==0&&levels.Air==0&&levels.Intensity==0,"new song clears intensity");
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
    static void CheckWaveBars(){
        foreach(double scale in new[]{.9,1,1.1,1.25,1.5,1.75,2,2.8})
        foreach(double width in new[]{372.4,811,1657,1658}){
            double origin=scale==1?0:.375;
            var grid=new Studio.WaveBarGrid(width,scale,origin);
            var drawing=new DrawingVisual();
            using(var dc=drawing.RenderOpen()){
                dc.PushTransform(new MatrixTransform(scale,0,0,1,origin,0));
                var pen=new Pen(Brushes.Black,grid.Thickness);
                for(int k=0;k<grid.Count;k++){
                    double x=grid.First+k*grid.Step;
                    dc.DrawLine(pen,new Point(x,0),new Point(x,6));
                }
                dc.Pop();
            }
            int pixels=(int)Math.Ceiling(width*scale+origin);
            var image=new RenderTargetBitmap(pixels,6,96,96,PixelFormats.Pbgra32);
            image.Render(drawing);
            var row=new byte[pixels*4];
            image.CopyPixels(new Int32Rect(0,3,pixels,1),row,row.Length,0);
            int pitch=(int)Math.Round(grid.Step*scale),bar=(int)Math.Round(grid.Thickness*scale);
            int left=(int)Math.Round(origin+(grid.First-grid.Thickness/2)*scale);
            int end=left+(grid.Count-1)*pitch+bar;
            Must(left>=0&&end<=pixels&&pitch>bar&&bar>0&&Math.Abs(left-(pixels-end))<=2,"centered waveform");
            if(scale==1&&width==1657)Must(grid.Count==552&&bar==2&&pitch==3,"overview density");
            for(int i=0;i<pixels;i++){
                bool ink=i>=left&&i<end&&(i-left)%pitch<bar;
                Must(ink?row[4*i+3]>=250:row[4*i+3]<=5,"waveform pixel "+i+" at "+width+" x "+scale);
            }
        }
        Console.WriteLine("PASS uniform waveform bars at fractional widths and 90-280% scales");
    }
    static void IntroAndRepeatChecks(){
        var p=new Project{Duration=30,LyricSource="Acoustic edition",ParagraphTimes=new[]{1.0}};
        var l=new Line(1,6,"You and I run free"){EstimatedMarks=true,Marks=new[]{0,.8,.84,.9,.95}};
        p.Lines.Add(l);
        var levels=new double[1500];
        for(int i=244;i<300;i++)levels[i]=.25;
        var peaks=new[]{new VocalAlignment.Peak{Time=2,Letter='O',Confidence=.48},
            new VocalAlignment.Peak{Time=5.07,Letter='A',Confidence=.95},
            new VocalAlignment.Peak{Time=5.57,Letter='R',Confidence=.9}};
        var ct=CancellationToken.None;
        levels[160]=.20;
        Must(VocalAlignment.CheckVocalEdges(p,levels,peaks,ct)==0,"keep earlier singing");
        levels[160]=0;
        Must(VocalAlignment.CheckVocalEdges(p,levels,peaks.Take(2).ToArray(),ct)==0,"require later anchor");
        l.Check="Edited";
        Must(VocalAlignment.CheckVocalEdges(p,levels,peaks,ct)==0,"honor edited lead");
        l.Check="Aligned";
        Must(VocalAlignment.CheckVocalEdges(p,levels,peaks,ct)==1&&l.A==4.88&&p.ParagraphTimes[0]==l.A&&
            Math.Abs(l.A+(l.B-l.A)*l.Marks[1]-5)<.0001&&VocalAlignment.CheckVocalEdges(p,levels,peaks,ct)==0,
            "quiet intro before merged pickup");
        var a=new Line(10,13,"I follow the river"){EstimatedMarks=true,Marks=new[]{0,.1,.5,.88}};
        var b=new Line(20,23,a.Text){EstimatedMarks=true,Marks=new[]{0,.1,.4,.5}};
        p.Lines.Add(a);p.Lines.Add(b);
        var breaks=new[]{11.2325,11.5125}.Select(t=>new VocalAlignment.Peak{Time=t,Letter='|',Confidence=.9}).ToArray();
        Must(VocalAlignment.CheckVocalEdges(p,levels,breaks.Take(1).ToArray(),ct)==0,"reject lone break");
        Must(VocalAlignment.CheckVocalEdges(p,levels,breaks,ct)==1&&Math.Abs(3*a.Marks[2]-1.22)<.001&&
            Math.Abs(3*a.Marks[3]-1.5)<.001&&VocalAlignment.CheckVocalEdges(p,levels,breaks,ct)==0,
            "restore final word from local breaks with repeat support");
        Console.WriteLine("PASS silent intro, weak ghost vowels, user edits, repeat endings and stable timing");
    }
    static void TimelineChecks(){
        IntroAndRepeatChecks();
        CheckWaveBars();
        var vocal=Enumerable.Repeat(.12f,72000).ToArray();
        vocal[36000]=.9f;vocal[35000]=.95f;
        var rawPeak=(float[])vocal.Clone();
        var gain=VocalEdit.MatchPeak(vocal,35500,36500);
        new VocalEdit(35500,36500,gain).Apply(vocal);
        Must(vocal[36000]>.2f&&vocal[36000]<.24f&&vocal[35000]==.95f,"selected peak softened, adjacent peak preserved");
        Must(vocal.Take(35500).SequenceEqual(rawPeak.Take(35500))&&vocal.Skip(36500).SequenceEqual(rawPeak.Skip(36500)),"selection boundaries");
        Must(vocal[35500]>.119f&&vocal[36499]>.119f&&VocalEdit.MatchPeak(vocal,35750,35790)==1,"smooth edges and no gain boost");
        Must(VocalEdit.MatchPeak(new float[10],0,10)==1&&VocalEdit.MatchPeak(new float[]{1},0,1)<1,"silence and single sample");
        var snap=new Slider{Minimum=-500,Maximum=500,TickFrequency=5,IsSnapToTickEnabled=true};
        PointerBars.SetFraction(snap,.371);Must(snap.Value==-130,"signed drag snap");
        PointerBars.SetFraction(snap,0);Must(snap.Value==-500,"slider left edge");
        PointerBars.SetFraction(snap,1);Must(snap.Value==500,"slider right edge");
        PointerBars.Adjust(snap,1);Must(snap.Value==500,"wheel upper limit");
        var seek=new Slider{Maximum=60,SmallChange=1,Value=8.5};
        Must(PointerBars.WheelSteps(snap,-60)==0&&PointerBars.WheelSteps(seek,120)==1,"independent wheel deltas");
        PointerBars.Adjust(snap,PointerBars.WheelSteps(snap,-60));Must(snap.Value==495,"precision wheel tick");
        PointerBars.Adjust(seek,1);Must(seek.Value==9.5,"one second wheel seek");
        PointerBars.Adjust(seek,-12);Must(seek.Value==0,"wheel lower limit");
        snap.IsSnapToTickEnabled=false;PointerBars.SetFraction(snap,.371);
        Must(Math.Abs(snap.Value+129)<1e-6,"continuous seek");
        float[] clip=new float[8000];
        clip[2400]=1;clip[2398]=-.01f;clip[2402]=.01f;
        var clicks=Studio.SuspectClicks(clip);
        Must(clicks.Length==1&&Math.Abs(clicks[0]-2400)<=1,"isolated click marker");
        var tone=Enumerable.Range(0,48000).Select(i=>(float)(.35*Math.Sin(.05*i))).ToArray();
        Must(Studio.SuspectClicks(tone).Length==0,"no markers on steady tone");
        int hit;
        Must(!Studio.LocateClick(tone,8000,34000,out hit),"clean tone should require confirmation");
        tone[17000]+=.006f;
        Must(Studio.SuspectClicks(tone).Length==0,"quiet click fixture stays below global threshold");
        Must(Studio.LocateClick(tone,8000,34000,out hit)&&hit==17000,"manual range finds quiet unmarked click");
        Must(Studio.SingleSpike(tone,hit),"single noisy sample under singing");
        var fixedTone=(float[])tone.Clone();
        Studio.SmoothPatch(fixedTone,hit,hit+1);
        Must(Math.Abs(fixedTone[hit]-.35*Math.Sin(.05*hit))<.0005,"quiet spike restored");
        tone[38500]+=.035f;
        Must(Studio.SuspectClicks(tone).Any(n=>Math.Abs(n-38500)<=1),"detect click under loud note");
        Must(Studio.LocateClick(tone,8000,34000,out hit)&&hit==17000,"ignore louder click outside selection");
        Studio.SmoothPatch(clip,2399,2402);
        Must(Studio.SuspectClicks(clip).Length==0,"repaired click clears marker");
        Must(Math.Abs(clip[2400])<1e-6&&clip[2398]==-.01f&&clip[2402]==.01f,"isolated click repair");
        var noise=Enumerable.Repeat(.25f,6000).ToArray();
        Studio.SmoothPatch(noise,500,5300);
        Must(noise[499]==.25f&&noise[5300]==.25f&&noise[550]>.1&&noise[2000]==0&&noise[5299]>.24,"noise fades");
        var taps=new float[48000];
        for(int i=0;i<taps.Length;i++){
            taps[i]=.01f;
            foreach(int tapStart in new[]{10560,30720,38400})
                if(i>=tapStart&&i<tapStart+3400)taps[i]+=(float)(.6*Math.Sin(.025*(i-tapStart))*Math.Exp(-(i-tapStart)/1250.0));
        }
        Studio.SmoothPatch(taps,4800,43200);
        Must(taps[4799]==.01f&&taps[43200]==.01f&&taps.Skip(5280).Take(37440).All(n=>n==0),"manual selection removes whole cluster of ringing taps");
        Studio.SmoothPatch(noise,0,6001);Must(noise[0]==.25f,"reject invalid range");
        Studio.SmoothPatch(noise,0,2);Studio.SmoothPatch(noise,5998,6000);
        Must(noise.All(n=>n>=0&&n<=.25f),"boundary repair");
        Console.WriteLine("PASS timeline precision, isolated clicks, noise fades, length limit and edge edits");
    }
    static void WordLaneChecks(){
        var song=new Project{Duration=4};
        song.Lines.Add(new Line(0,4,"one two"){Marks=new[]{0.0,.5}});
        var a=Arrangement.Create(song);
        var voice=new float[4*96000];
        for(int i=0;i<voice.Length;i++)if(i<96000*1.84||i>=96000*2.10)voice[i]=.16f;
        var reference=new PartAudio{Lead=voice,Backing=new float[voice.Length],Music=new float[voice.Length]};
        var cancel=System.Threading.CancellationToken.None;
        var e=VocalClock.Energy(reference,cancel);
        Must(VocalClock.Boundary(e,105,false)&&VocalClock.Boundary(e,92,true),"sustained attack and release");
        var guides=new List<int>{105,142};
        Must(Math.Abs(Studio.SnapTime(2.085,guides,.02)-2.1)<.0001&&Studio.SnapTime(2.05,guides,.02)==2.05,"local snap only");
        var noise=new double[20];noise[10]=.8;
        Must(!VocalClock.Boundary(noise,10,false),"reject impulse as a word");
        var flat=Enumerable.Repeat(.2,200).ToArray();
        var known=new[]{0.0,2.0,4.0};
        Must(VocalClock.Estimate(flat,0,4,new[]{"one","two"},known).SequenceEqual(known),"steady voice is not a boundary");
        var detached=a.Copy();
        Must(VocalClock.Calibrate(detached,song,reference,cancel)>0&&Math.Abs(detached.Words[1].Start-2.1)<.025,"auto calibration follows vocal onset");
        var move=a.Copy();
        Must(WordTiming.Move(move,1,-1,.0005,4)&&move.Words[0].End==move.Words[1].Start&&move.Words[1].End==4,"retime shared edge");
        Must(VocalClock.Calibrate(move,song,reference,cancel)==0&&move.Words[1].Start==2.0005,"protect sub-millisecond manual edit");
        Must(WordTiming.Move(move,1,-1,-4,4)&&move.Words[0].End>.03&&move.Words[1].Start==move.Words[0].End,"preserve neighbor");
        Must(WordTiming.Move(move,1,1,-5,4)&&move.Words[1].End>move.Words[1].Start+.03,"positive word length");
        Must(WordTiming.Move(move,1,0,9,4)&&move.Words[1].End<=4.00001,"keep within song");
        Console.WriteLine("PASS word timing, shared edges, snap, calibration and manual timing protection");
    }
    static void PositionChecks(){
        string dir=Path.Combine(Path.GetTempPath(),"SinglightPosition-"+Guid.NewGuid().ToString("N"));
        var target=new PartBook{FileName=Path.Combine(dir,"height.json")};
        var saved=new Arrangement{Words=new[]{new PartWord{Text="test",Start=1,End=3}}};
        target.Versions.Add(saved);
        var audio=new PartAudio();
        audio.AddHarmonyStop(1,2.26);
        var request=new PartRequest{Audio=audio,Score=saved.Copy()};
        Must(audio.ApplyStops(request.Score)&&request.Score.Words[0].End==2.26,"playback releases early for harmony");
        try{
            foreach(double height in new[]{67.0,25.0,50.0}){
                request.Score.Height=height;
                LiveLyricsPane.SavePosition(target,request);
                var loaded=Singlight.Studio.Json().Deserialize<PartBook>(File.ReadAllText(target.FileName));
                Must(loaded.Active.Height==height&&loaded.Active.Words[0].End==3&&!loaded.Active.Words[0].HarmonyAfter&&
                    request.Score.Words[0].End==2.26,"save position without baking in harmony stops");
            }
            target.Active.Words[0].TimingEdited=true;
            request.Score.Height=70;
            bool rejected=false;
            try{LiveLyricsPane.SavePosition(target,request);}catch(InvalidOperationException){rejected=true;}
            Must(rejected&&target.Active.Height==50,"position protects newer manual timing");
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
        Console.WriteLine("PASS lyric position survives automatic harmony releases and reset");
    }
    static void StoredTakeChecks(){
        string dir=Path.Combine(Path.GetTempPath(),"Singlight-TakeCheck-"+Guid.NewGuid().ToString("N"));
        string file="live:"+Path.Combine(dir,"Song.singlight");
        var raw=Enumerable.Range(0,48000).Select(i=>(float)(.23*Math.Sin(.025*i))).ToArray();
        var take=new KeptVocal{File=file,Raw=raw,Key=-2,Start=1000,Latency=180,Number=2,Recorded=true};
        ProjectTakes.SaveNew(dir,take);
        take.Repairs.Add(new VocalEdit(6000,6300));
        take.Repairs.Add(new VocalEdit(12000,12900,.65));
        take.Correction=-240;take.From=50;take.To=47000;
        ProjectTakes.Update(take);
        int skipped;
        var copy=ProjectTakes.Find(dir,file,out skipped).Single();
        Must(copy.DisplayName=="Take 2","default take name");
        copy.Rename("  Verse / 2  ");
        copy=ProjectTakes.Find(dir,file,out skipped).Single();
        Must(copy.DisplayName=="Verse / 2"&&copy.Stored==take.Stored,"rename saved take");
        copy.Rename(" ");
        copy=ProjectTakes.Find(dir,file,out skipped).Single();
        Must(copy.DisplayName=="Take 2","reset take name");
        Must(skipped==0&&copy.Raw==null&&copy.Key==-2&&copy.Origin==580&&copy.Recorded&&copy.Number==2,"stored take index");
        Must(copy.From==50&&copy.To==47000&&copy.Repairs.Count==2&&copy.Repairs.Last().Gain==.65,"stored take edits");
        Must(copy.Read(123,444).SequenceEqual(raw.Skip(123).Take(444))&&copy.Load().SequenceEqual(raw),"lossless take");
        Must(copy.Park()&&copy.Raw==null&&copy.Load().SequenceEqual(raw),"reload project take");
        copy.PunchClip=true;ProjectTakes.Update(copy);
        copy=ProjectTakes.Find(dir,file,out skipped).Single();
        Must(copy.PunchClip&&copy.DisplayName=="Punch clip 2"&&copy.Read(0,raw.Length).SequenceEqual(raw),"reopen punch clip");
        copy.PunchClip=false;copy.Stitched=true;ProjectTakes.Update(copy);
        copy=ProjectTakes.Find(dir,file,out skipped).Single();
        Must(copy.Stitched&&!copy.PunchClip&&copy.DisplayName.Contains("Punch-in")&&copy.From==50&&copy.To==47000,"reopen patched take");
        Must(ProjectTakes.Find(dir,file.Replace("Song.","Song (2)."),out skipped).Count==0,"project isolation");
        ProjectTakes.Remove(copy);
        Must(ProjectTakes.Find(dir,file,out skipped).Count==0,"take removal");
        Directory.Delete(dir,false);
        Console.WriteLine("PASS project take persistence, lossless reload, edits, isolation and removal");
    }
    static void ProjectNameChecks(){
        string root=Path.Combine(Path.GetTempPath(),"SinglightName-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try{
            var song=new Project{Folder=root,Duration=16,Title="Original",Artist="Artist",Hash="id",AudioStem="Stem"};
            song.Lines.Add(new Line{A=1.23456789012345,B=2.7,Text="Test",Marks=new[]{0.0,.4825678234667824}});
            string file=song.PathFor("Song.singlight"),other=Path.Combine(root,"Song (2).singlight");
            string raw=Singlight.Studio.Json().Serialize(song);
            File.WriteAllText(file,raw);File.WriteAllText(other,raw);
            File.WriteAllBytes(song.PathFor("Instrumental.mp3"),new byte[]{1,2,3});
            Project.RenameProject(other,"Original","  Mix / ניסיון  ");
            var read=Project.Open(other);
            Must(read.DisplayName=="Mix / ניסיון"&&read.Title=="Original"&&read.Artist=="Artist"&&read.ProjectCopy==2&&
                File.ReadAllText(file)==raw&&read.Lines[0].Marks.SequenceEqual(song.Lines[0].Marks)&&read.Lines[0].A==song.Lines[0].A,
                "project alias and sibling isolation");
            bool rejected=false;
            try{Project.RenameProject(other,"Original","Stale");}catch(IOException){rejected=true;}
            Must(rejected,"stale rename");
            Project.RenameProject(other,read.DisplayName,"  ");
            Must(Project.Open(other).DisplayName=="Original","reset display name");
            Console.WriteLine("PASS project rename, reset, exact cues and sibling isolation");
        }finally{Directory.Delete(root,true);}
    }
    static void CoverChecks(){
        string root=Path.Combine(Path.GetTempPath(),"SinglightArt-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try{
            var project=new Project{Folder=root,Duration=5,Title="Test picture"};
            string file=project.PathFor("Song.singlight");
            string audio=project.PathFor("Instrumental.mp3");
            File.WriteAllBytes(audio,new byte[]{3,2,1});
            File.WriteAllText(file,Singlight.Studio.Json().Serialize(project));
            string original=project.PathFor("Cover.png");
            var pixels=new byte[1600*800*4];
            for(int i=0;i<1600*800;i++){
                pixels[4*i+(i%1600<800?0:2)]=250;pixels[4*i+3]=255;
            }
            var bmp=BitmapSource.Create(1600,800,96,96,PixelFormats.Bgra32,null,pixels,6400);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
            using(var f=new MemoryStream()){
                png.Save(f);
                var job=new Singlight.Studio{Song=project,ImportedCover=f.ToArray()};
                Must(job.SaveImportedCover()&&!job.SaveImportedCover()&&YouTube.ProjectCover(Project.Open(file))==original,
                    "imported cover persists and never overwrites existing art");
            }
            var untouched=File.ReadAllBytes(original);
            var input=CoverEditor.Read(original);
            var left=CoverEditor.Crop(input,0,0);var right=CoverEditor.Crop(input,1,0);
            Must(left.PixelWidth==800&&left.PixelHeight==800,"crop geometry");
            CoverEditor.Save(project,left);
            string custom=project.PathFor(project.CustomCoverName);
            var first=File.ReadAllBytes(custom);
            CoverEditor.Save(project,right);
            var reopened=Project.Open(file);
            Must(YouTube.ProjectCover(reopened)==custom&&CoverEditor.Read(custom).PixelWidth==640&&
                !first.SequenceEqual(File.ReadAllBytes(custom)),"crop and replace cover");
            var sibling=Project.Open(file);sibling.ProjectCopy=2;
            Must(YouTube.ProjectCover(sibling)==original,"sibling artwork");
            var stage=new LyricStage();stage.Artwork(reopened);
            CoverEditor.Save(reopened,null);
            Must(!File.Exists(custom)&&YouTube.ProjectCover(reopened)==original&&
                untouched.SequenceEqual(File.ReadAllBytes(original))&&File.ReadAllBytes(audio).SequenceEqual(new byte[]{3,2,1}),"restore original");
            File.Delete(original);
            CoverEditor.Save(reopened,right);CoverEditor.Save(reopened,null);
            Must(YouTube.ProjectCover(reopened)==null,"restore empty cover");
            Console.WriteLine("PASS cover crop, replacement, reload, sibling projects, artwork reset and audio preservation");
        }finally{Directory.Delete(root,true);}
    }
    static void ThemeChecks(){
        Func<Color,StudioColors.Look> swatch=c=>ArtistColors.FromImage(BitmapSource.Create(1,1,96,96,PixelFormats.Bgra32,null,new byte[]{c.B,c.G,c.R,c.A},4));
        var sunset=swatch(Colors.OrangeRed).Colors;
        var ocean=swatch(Colors.LightSkyBlue).Colors;
        Must(sunset["Accent"].R>sunset["Accent"].B&&ocean["Accent"].B>ocean["Accent"].R,"artwork hue");
        Must(sunset["Panel"].R<145&&ocean["Panel"].R>145,"artwork light and dark");
        foreach(var colors in new[]{sunset,ocean,swatch(Colors.Black).Colors,swatch(Colors.White).Colors}){
            double ratio=ThemePalette.Luminance(colors["Panel"])/ThemePalette.Luminance(colors["Text"]);
            Must(Math.Max(ratio,1/ratio)>4.5&&colors["Accent"]!=colors["Second"],"artist contrast");
        }
        Must(ThemePalette.Read(ArtistColors.Load(null,null)).SequenceEqual(ThemePalette.Read(swatch(Colors.Transparent))),"artist reset");
        var filigree=new byte[320*320*4];
        for(int i=0;i<320*320;i++){
            var pixel=i%7==0?Color.FromRgb(201,148,53):Color.FromRgb(19,18,29);
            filigree[4*i]=pixel.B;filigree[4*i+1]=pixel.G;filigree[4*i+2]=pixel.R;filigree[4*i+3]=255;
        }
        var detail=ArtistColors.FromImage(BitmapSource.Create(320,320,96,96,PixelFormats.Bgra32,null,filigree,1280)).Colors;
        Must(detail["Panel"].B>detail["Panel"].R&&detail["Accent"].R-detail["Accent"].B>130&&
            detail["UiSecond"].G>detail["UiSecond"].B&&detail["RecordSecond"]!=detail["RecordMe"],"fine accent, dark field, separate singer");
        Console.WriteLine("PASS Artist Colors contrast, hue and fallback");
        var logo=StudioColors.All.Single(x=>x.Item.Name=="Studio").Colors;
        using(var stream=typeof(StudioColors).Assembly.GetManifestResourceStream("Room.ico")){
            var frames=new IconBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames;
            Must(frames.Select(f=>f.PixelWidth).OrderBy(n=>n).SequenceEqual(new[]{16,24,32,48,64,128,256}),"Windows icon sizes");
            var large=new FormatConvertedBitmap(frames.Single(f=>f.PixelWidth==256),PixelFormats.Bgra32,null,0);
            var pixels=new byte[256*256*4];
            large.CopyPixels(pixels,256*4,0);
            foreach(int x in new[]{30,128}){
                int i=(128*256+x)*4;
                Must(Color.FromArgb(pixels[i+3],pixels[i+2],pixels[i+1],pixels[i])==logo[x==30?"BrandTile":"BrandMark"],
                    "Windows icon matches the official Studio logo");
            }
        }
        var serializer=Singlight.Studio.Json();
        var oldWorkspace=serializer.Deserialize<Preferences>("{}");
        Must(oldWorkspace.LastStudioPage==-1&&!oldWorkspace.RepeatRecord&&!oldWorkspace.RepeatLive,"legacy launch defaults");
        for(int page=0;page<4;page++){
            var saved=new Preferences{LastStudioPage=page,LastStudioProject="Song.singlight",RepeatRecord=(page&1)!=0,RepeatLive=(page&2)!=0};
            var read=serializer.Deserialize<Preferences>(serializer.Serialize(saved));
            Must(read.LastStudioPage==page&&read.LastStudioProject==saved.LastStudioProject&&read.RepeatRecord==saved.RepeatRecord&&read.RepeatLive==saved.RepeatLive,"read legacy per-tab Repeat preferences");
        }
        var pickupCue=new Arrangement{Words=new[]{new PartWord{Start=20.25}}};
        Must(pickupCue.FirstLineCue==16.25,"preview four seconds before first lyric");
        pickupCue.Words[0].Start=1.25;
        Must(pickupCue.FirstLineCue==0&&new Arrangement().FirstLineCue==0,"clamp early preview cue");
        Console.WriteLine("PASS workspace and Repeat preferences");
        var scenePrefs=new Preferences{MusicBackground="Echo Rings"};
        Must(scenePrefs.Appearance=="Mono White"&&!scenePrefs.RoomShow,"new installation theme");
        for(int i=1;i<ConcertScene.Names.Length;i++){
            string name=ConcertScene.Names[i];
            scenePrefs.Appearance=name;
            Must(scenePrefs.ActiveScene==i&&LyricStage.FillStyles.Contains(scenePrefs.ActiveEffect),"theme show "+name);
            scenePrefs.SetThemeShow(false);
            Must(scenePrefs.ActiveScene==0&&scenePrefs.Appearance==name&&scenePrefs.ActiveEffect==scenePrefs.LyricEffect,"colors only "+name);
            scenePrefs.SetThemeShow(true);
            var look=StudioColors.All.Single(x=>x.Item.Name==name);
            Must(look.Colors["Canvas"]==ConcertScene.Tone(i,3)&&look.Colors["Accent"]==ConcertScene.Tone(i,2)
                &&scenePrefs.Appearance==name,"match scene "+name);
        }
        Must(StudioColors.All.Select(x=>x.Colors["Vinyl"]).Distinct().Count()==StudioColors.All.Length,"distinct vinyl colors");
        var tuningSample=new Preferences();
        var whiteLook=StudioColors.All.Single(x=>x.Item.Name=="Mono White");
        var blackLook=StudioColors.All.Single(x=>x.Item.Name=="Mono Black");
        tuningSample.ThemeColors["Mono White"]=ThemePalette.Map(ThemePalette.Read(whiteLook));
        tuningSample.ThemeTuning["Mono Black"]=new ThemeEditor.Tuning{
            Sliders=new[]{77.0,-22,35,45,55,40,-12},
            Sources=ThemePalette.Map(ThemePalette.Read(blackLook)),
            LocalEdits=new Dictionary<string,double[]>{{"ButtonText",new[]{11.0,0,0,0,0,0,0}}}};
        var restoredTuning=serializer.Deserialize<Preferences>(serializer.Serialize(tuningSample));
        Must(!restoredTuning.ThemeTuning.ContainsKey("Mono White")&&
            restoredTuning.ThemeTuning["Mono Black"].Sliders.SequenceEqual(tuningSample.ThemeTuning["Mono Black"].Sliders)&&
            restoredTuning.ThemeTuning["Mono Black"].LocalEdits["ButtonText"][0]==11&&
            ThemePalette.Decode(restoredTuning.ThemeTuning["Mono Black"].Sources).SequenceEqual(ThemePalette.Read(blackLook))&&
            ThemePalette.Decode(restoredTuning.ThemeColors["Mono White"]).SequenceEqual(ThemePalette.Read(whiteLook)),"theme-specific adjustments and color anchors");
        Console.WriteLine("PASS separate saved theme adjustments");
        var neutralTones=new ThemeEditor.Ranges();
        var highlights=new ThemeEditor.Ranges{Highlights=-21};
        Must(highlights.Apply(.42,neutralTones)<.41&&highlights.Apply(.07,neutralTones)==.07&&
            highlights.Apply(1,neutralTones)==1,"highlights reach gray text and preserve endpoints");
        var whites=new ThemeEditor.Ranges{Whites=-100};
        var shadowRange=new ThemeEditor.Ranges{Shadows=100};
        var blacks=new ThemeEditor.Ranges{Blacks=100};
        Must(whites.Apply(1,neutralTones)<.9&&whites.Apply(.45,neutralTones)==.45&&
            blacks.Apply(0,neutralTones)>.05&&blacks.Apply(.4,neutralTones)==.4&&
            shadowRange.Apply(.3,neutralTones)>.35&&shadowRange.Apply(0,neutralTones)==0&&shadowRange.Apply(1,neutralTones)==1&&
            shadowRange.Apply(.3,shadowRange)==.3,"independent whole theme whites, blacks and shadows");
        var official=new[]{"Mono White","Mono Black","Mono Grey","Dark Red","Studio","Afterglow",ArtistColors.Name,"Listening Room","Listening Room Night"};
        Must(StudioColors.All.Take(official.Length).Select(x=>x.Item.Name).SequenceEqual(official),"scheme order");
        var grouped=ThemePalette.Schemes().GroupBy(x=>x.Item.ThemeGroup).ToArray();
        var visibility=new Preferences{Appearance="My copy"};
        visibility.ThemeBases["My copy"]="Dark Red";
        Must(visibility.Hellscape&&visibility.ThemeVisible("Dark Red"),"Hellscape available by default");
        visibility.HideHellscape=true;
        var restoredPrefs=Singlight.Studio.Json().Deserialize<Preferences>(Singlight.Studio.Json().Serialize(visibility));
        Must(!restoredPrefs.Hellscape&&restoredPrefs.ThemeScene==0&&!restoredPrefs.ThemeVisible("My copy")&&
            !restoredPrefs.ThemeVisible("Dark Red")&&official.Where(n=>n!="Dark Red").All(restoredPrefs.ThemeVisible),
            "hide Hellscape including saved variants only");
        restoredPrefs.HideHellscape=false;
        Must(restoredPrefs.Hellscape&&restoredPrefs.ThemeVisible("My copy"),"custom themes preserved");
        Console.WriteLine("PASS Hellscape visibility, saved custom variants and default availability");
        var roomPrefs=new Preferences{Appearance="Listening Room"};
        var roomInk=StudioColors.All.First(x=>x.Item.Name=="Listening Room").Colors;
        Color[] pasted;
        Must(!ThemePalette.TryPalette("#ffffff, bad, #111111",out pasted)&&pasted==null&&
            !ThemePalette.TryPalette("#112233",out pasted)&&
            ThemePalette.TryPalette(@"\#DEA265, #C69031, #A86121, #8B5915, #7B4C1D, #77430E, #7D3E10, #97511D",out pasted)&&
            pasted.Length==8&&ThemePalette.Hex(pasted[0])=="DEA265","Paste a complete hex palette or reject it intact");
        foreach(var look in StudioColors.All){
            var before=ThemePalette.Read(look);
            var after=ThemePalette.ApplyPalette(before,pasted);
            var painted=ThemePalette.Make(look,after).Colors;
            Must(ThemePalette.Decode(ThemePalette.Map(after)).SequenceEqual(after)&&
                painted["SheetMe"]==look.Colors["SheetMe"]&&
                painted["RecordSecond"]==look.Colors["RecordSecond"]&&painted["PlayedInk"]==look.Colors["PlayedInk"]&&
                (ThemePalette.Luminance(painted["Panel"])>.23)==(ThemePalette.Luminance(look.Colors["Panel"])>.23),
                "Palette preserves light or dark mode and independent lyrics "+look.Item.Name);
            Must(ThemePalette.Luminance(painted["RepeatLight"])>=2*ThemePalette.Luminance(painted["IndicatorOff"]),
                "Lit lamp brighter than idle "+look.Item.Name);
            foreach(var testScale in new[]{new[]{Colors.White,Colors.Ivory},new[]{Colors.Black,Colors.MidnightBlue},
                new[]{Colors.Red,Colors.Cyan,Colors.Yellow,Colors.Lime}}){
                var testPaint=ThemePalette.Make(look,ThemePalette.ApplyPalette(before,testScale)).Colors;
                double surfaceL=ThemePalette.Luminance(testPaint["Panel"]),textL=ThemePalette.Luminance(testPaint["UiText"]);
                Must(Math.Max(surfaceL,textL)>=4.5*Math.Min(surfaceL,textL)&&
                    (surfaceL>.23)==(ThemePalette.Luminance(look.Colors["Panel"])>.23),
                    "Palette keeps panel polarity and text contrast "+look.Item.Name);
            }
            foreach(string key in new[]{"UiText","UiSubtle","UiSecond","UiAccent","ButtonText","OnAccent","SmartText","BrandMark","OnSecond","RecordLogo","LivePreviewText","OnCoral"}){
                int index=Array.IndexOf(ThemePalette.Keys,key);
                double inkL=ThemePalette.Luminance(after[index]),bgL=ThemePalette.Luminance(after[ThemePalette.Against[index]]);
                Must(Math.Max(inkL,bgL)>=4.5*Math.Min(inkL,bgL),"Palette contrast "+key+" "+look.Item.Name);
            }
        }
        var monoGuide=ThemePalette.Read(StudioColors.All.First(x=>x.Item.Name=="Mono White"));
        var roomGuide=ThemePalette.Read(StudioColors.All.First(x=>x.Item.Name=="Listening Room"));
        var roomTrial=ThemePalette.ApplyPalette(roomGuide,pasted);
        Color[] peach;
        Must(ThemePalette.TryPalette("#FEDEBA, #EBBB87, #B88054, #A47C50, #8B6846, #775439, #79582D, #8B6F4C",out peach),
            "Parse peach and walnut palette");
        var peachRoom=ThemePalette.Map(ThemePalette.ApplyPalette(roomGuide,peach));
        Must(peachRoom["Canvas"]=="#FEDEBA"&&peachRoom["Control"]=="#EBBB87"&&
            ThemePalette.Luminance(ThemePalette.ApplyPalette(roomGuide,peach)[0])>ThemePalette.Luminance(roomTrial[0])*1.3,
            "Similar warm palettes retain visibly different surfaces and exact usable swatches");
        Must(!roomTrial.Take(22).SequenceEqual(ThemePalette.ApplyPalette(monoGuide,pasted).Take(22))&&
            ThemePalette.ApplyPalette(roomTrial,pasted,roomGuide).SequenceEqual(roomTrial),
            "Same palette follows different guides and does not drift with repeated pastes");
        foreach(var room in StudioColors.All.Where(x=>StudioColors.IsRoom(x.Item.Name))){
            var c=room.Colors;
            double tile=ThemePalette.Luminance(c["BrandTile"]),mark=ThemePalette.Luminance(c["BrandMark"]);
            // The night preset uses a tone-on-tone brand tile and a darker record label.
            // Allow only those exact pairs as exceptions to the previous contrast targets.
            bool nightLogo=room.Item.Name==StudioColors.NightRoom&&ThemePalette.Hex(c["BrandTile"])=="47270F"&&ThemePalette.Hex(c["BrandMark"])=="1B1714";
            bool nightLabel=room.Item.Name==StudioColors.NightRoom&&ThemePalette.Hex(c["RecordPaper"])=="A97246"&&ThemePalette.Hex(c["RecordLogo"])=="26221D";
            Must((nightLogo||Math.Max(tile,mark)/Math.Min(tile,mark)>=(room.Item.Name=="Listening Room"?4.394:4.5))&&
                (nightLabel||ThemePalette.Luminance(c["RecordPaper"])/ThemePalette.Luminance(c["RecordLogo"])>=(room.Item.Name=="Listening Room"?4.360:4.5)),
                "Listening Room logo and record label contrast");
        }
        Must(ThemePalette.Hex(roomInk["Panel"])=="D9C4AA"&&ThemePalette.Hex(roomInk["SwitchOn"])=="A6623F"&&
            ThemePalette.Hex(roomInk["RepeatLight"])=="FF9441","daytime Listening Room surfaces and lamps");
        foreach(string ink in new[]{"SheetMe","SheetSecond","SheetSelection","PlayedInk"})
            Must(ThemePalette.Luminance(roomInk["Panel"])/ThemePalette.Luminance(roomInk[ink])>=(ink=="SheetMe"?2.361:ink=="SheetSecond"?3.115:ink=="SheetSelection"?2.949:7.78),"Listening Room contrast "+ink);
        // Daytime uses copper and amber on the TV. Pin the chosen singer inks
        // and the measured contrast with played words on the editor sheet.
        double playedLuminance=ThemePalette.Luminance(roomInk["PlayedInk"]);
        Must(ThemePalette.Luminance(roomInk["SheetMe"])/playedLuminance>=3.295&&
            ThemePalette.Luminance(roomInk["SheetSecond"])/playedLuminance>=2.497,
            "Listening Room played-word contrast baseline");
        Must(ThemePalette.Hex(roomInk["SheetMe"])=="A57723"&&ThemePalette.Hex(roomInk["SheetSecond"])=="B54561"&&
            ThemePalette.Hex(roomInk["RecordMe"])=="E6BF94"&&ThemePalette.Hex(roomInk["RecordSecond"])=="BF816F"&&
            roomInk["SheetSelection"].B-roomInk["SheetSelection"].R>=100,"Listening Room singer and selection separation");
        Must(!roomPrefs.HideSummerFilm&&typeof(LyricStage).Assembly.GetManifestResourceInfo("Yesterday.bin")!=null,"summer film default and resource");
        Must(!roomPrefs.HideRoomTV&&typeof(LyricStage).Assembly.GetManifestResourceInfo("ListeningTV.png")!=null&&roomPrefs.RoomShow&&typeof(LyricStage).Assembly.GetManifestResourceInfo("ListeningRoom.png")!=null,"listening room resource");
        foreach(var asset in new[]{"ListeningDay.jpg","ListeningDayTV.jpg"}){
            using(var stream=typeof(LyricStage).Assembly.GetManifestResourceStream(asset)){
                var photo=System.Windows.Media.Imaging.BitmapFrame.Create(stream);
                Must(photo.PixelWidth==1774&&photo.PixelHeight==887,"daylight photo "+asset);
            }
        }
        roomPrefs.SetThemeShow(false);Must(!roomPrefs.RoomShow,"room show off");
        roomPrefs.SetThemeShow(true);Must(roomPrefs.RoomShow,"room show on");
        Must(grouped.Take(4).Select(g=>g.Key).SequenceEqual(new[]{"Official","Special","Light","Dark"})&&grouped.Skip(4).All(g=>g.Key=="Custom")&&grouped[0].Select(x=>x.Item.Name).SequenceEqual(official)&&grouped[2].First().Item.Name=="Daylight"&&grouped[2].All(x=>ThemePalette.Luminance(x.Colors["Panel"])>.23)&&grouped[3].Any(x=>x.Item.Name=="Mulberry")&&grouped[3].All(x=>ThemePalette.Luminance(x.Colors["Panel"])<=.23)&&ConcertScene.Names.Skip(1).Where(n=>n!="Dark Red").All(n=>grouped[1].Any(x=>x.Item.Name==n)),"grouped color schemes");
        var night=new Preferences{Appearance="Listening Room Night"};
        Must(night.RoomShow&&night.NightRoom&&!night.HideRoomTV&&!night.HideSummerFilm,"night room defaults");
        night.SetThemeShow(false);
        night.Appearance="Listening Room";
        Must(night.RoomShow&&!night.NightRoom,"day and night shows are independent");
        night.ThemeBases.Add("Custom night","Listening Room Night");
        night.Appearance="Custom night";
        Must(night.RoomShow&&night.NightRoom,"custom night room");
        scenePrefs.Appearance="Meteor Orbit";
        Must(MusicBackdrop.Parse(scenePrefs.ActiveOverlays())==132,"default shooting stars");
        scenePrefs.ChangeOverlay("Running Road",true);
        Must(MusicBackdrop.Parse(scenePrefs.ActiveOverlays())==196,"combine both with echo rings");
        scenePrefs.ChangeOverlay("Shooting Stars",false);
        Must(MusicBackdrop.Parse(scenePrefs.ActiveOverlays())==68,"disable native shooting stars");
        scenePrefs.Appearance="Neon Road";
        scenePrefs.ChangeOverlay(null,false);
        Must(MusicBackdrop.Parse(scenePrefs.ActiveOverlays())==0,"clear native road");
        scenePrefs.Appearance="Meteor Orbit";
        Must(MusicBackdrop.Parse(scenePrefs.ActiveOverlays())==0,"remember disabled stars");
        Console.WriteLine("PASS scene palettes, theme restoration and independent signature overlays");
        var hell=new Preferences{Appearance="Dark Red",MusicBackground="Starfield|Echo Rings|Fireflies"};
        Must(hell.ActiveOverlays()=="Echo Rings","only Echo Rings over the tower");
        hell.ChangeOverlay(null,false);
        Must(hell.ActiveOverlays()=="Off"&&hell.Hellscape&&hell.MusicBackground=="Starfield|Fireflies","clear only visible rings");
        foreach(string overlay in MusicBackdrop.Styles.Skip(1).Where(n=>n!="Echo Rings"))hell.ChangeOverlay(overlay,true);
        Must(hell.ActiveOverlays()=="Off"&&hell.MusicBackground=="Starfield|Fireflies","reject hidden overlay events");
        hell.ChangeOverlay("Echo Rings",true);
        Must(hell.ActiveOverlays()=="Echo Rings","enable rings");
        hell.SetThemeShow(false);
        Must(hell.ActiveOverlays()=="Starfield|Echo Rings|Fireflies","restore hidden selections");
        hell.ChangeOverlay("Pulse Bars",true);
        hell.SetThemeShow(true);hell.Appearance="Mono White";
        Must(hell.ActiveOverlays()=="Starfield|Echo Rings|Fireflies|Pulse Bars","switch to unrestricted theme");
        Console.WriteLine("PASS Hellscape overlay filtering, clear and restoration");
        foreach(string name in new[]{"Claw.cur","ClawLink.cur"}){
            using(var stream=HellscapeCursor.Artwork(name))
            using(var hand=new Cursor(stream,true))
                Must(hand!=null,"load embedded hand cursor");
            foreach(int size in new[]{32,40,48,56,64,72,80,96,128})CheckTaskbarColor(size,name);
        }
        Console.WriteLine("PASS Hellscape pointer and link highlights and transparency at all nine sizes");
        Must(TaskbarCursor.IsTray("Shell_TrayWnd")&&TaskbarCursor.IsTray("Shell_SecondaryTrayWnd")&&
                !TaskbarCursor.IsTray("Progman")&&!TaskbarCursor.IsTray("CabinetWClass"),"restrict cursor to taskbars");
        Console.WriteLine("PASS native Hellscape cursors");
        var unchanged=new PartRequest{Score=new Arrangement{Words=new[]{new PartWord{Text="test",Start=1,End=2,Role=PartRole.Me}}}};
        var scoreCopy=unchanged.Score.Copy();
        Must(unchanged.MatchesScore(scoreCopy),"reuse identical reloaded score");
        scoreCopy.Words[0].Role=PartRole.Backing;
        Must(!unchanged.MatchesScore(scoreCopy),"invalidate changed singer");
        scoreCopy.Words[0].Role=PartRole.Me;scoreCopy.Words[0].Start+=.02;
        Must(!unchanged.MatchesScore(scoreCopy),"invalidate changed timing");
        var legacy=new Preferences{Appearance="Black"};
        legacy.ThemeBases.Add("My old preset","Black");
        ThemePalette.PreserveCustomNames(legacy);
        Must(!StudioColors.All.Any(x=>x.Item.Name=="Black")&&StudioColors.All.Any(x=>x.Item.Name=="Mono Black")&&
            legacy.Appearance=="Dark Red"&&legacy.ThemeBases["My old preset"]=="Dark Red"&&
            ThemePalette.Decode(legacy.ThemeColors["My old preset"]).SequenceEqual(ThemePalette.Read(StudioColors.LegacyBlack)),
            "remove Black without losing named custom colors");
        var grey=new Preferences{Appearance="Cool Gray"};
        grey.ThemeBases.Add("Mono Grey","Cool Gray");
        var customGrey=ThemePalette.Map(ThemePalette.Read(StudioColors.All.Single(x=>x.Item.Name=="Mono Grey")));
        grey.ThemeColors.Add("Cool Gray",customGrey);
        ThemePalette.PreserveCustomNames(grey);ThemePalette.PreserveCustomNames(grey);
        Must(grey.Appearance=="Mono Grey"&&grey.ThemeColors["Mono Grey"]==customGrey&&grey.ThemeBases["Mono Grey (custom)"]=="Mono Grey","preserve renamed grey and its custom copies");
        var red=StudioColors.All.Single(x=>x.Item.Name=="Dark Red");
        Must(red.Item.DisplayName=="Hellscape"&&ThemePalette.Taken("Hellscape"),"Hellscape display name and stable storage key");
        Must(red.Colors["RecordingLight"]==red.Colors["RepeatLight"],"matching Dark Red lamp defaults");
        var oldRed=ThemePalette.Map(ThemePalette.Read(red));
        oldRed["RecordingLight"]="#AC363B";
        var lampPrefs=new Preferences();
        lampPrefs.ThemeColors["Dark Red"]=oldRed;
        ThemePalette.PreserveCustomNames(lampPrefs);
        Must(!lampPrefs.ThemeColors.ContainsKey("Dark Red"),"update unmodified Dark Red lamp");
        lampPrefs.ThemeColors["Dark Red"]=oldRed;
        ThemePalette.PreserveCustomNames(lampPrefs);
        Must(lampPrefs.ThemeColors["Dark Red"]==oldRed,"keep a later manual recording color");
        var personalRed=new Preferences();
        oldRed["RepeatLight"]="#123456";
        personalRed.ThemeColors["Dark Red"]=oldRed;
        ThemePalette.PreserveCustomNames(personalRed);
        Must(personalRed.ThemeColors["Dark Red"]==oldRed,"keep customized Dark Red palettes");
        var blueLamp=Color.FromRgb(22,60,124); // A custom lamp independent of the preset.
        foreach(var lens in new[]{StudioColors.LampLens(blueLamp),StudioColors.LampGlow(blueLamp)})
            Must(lens.GradientStops.All(stop=>stop.Color.B>stop.Color.R),"blue indicator keeps a blue center");
        var prefs=new Preferences{Appearance="Dark Red"};
        prefs.ThemeBases.Add("Dark Red","Black");
        prefs.ThemeColors.Add("Dark Red",ThemePalette.Map(ThemePalette.Read(red)));
        ThemePalette.PreserveCustomNames(prefs);
        ThemePalette.PreserveCustomNames(prefs);
        Must(prefs.Appearance=="Dark Red"&&prefs.ThemeBases.Single().Key=="Dark Red (custom)"&&
            prefs.ThemeColors.Single().Key=="Dark Red (custom)"&&
            ThemePalette.Decode(prefs.ThemeColors.Single().Value).SequenceEqual(ThemePalette.Read(red)),"preserve matching custom palette");
        prefs.Appearance="dark red";
        prefs.ThemeBases.Add("dark red","Studio");
        prefs.ThemeColors.Add("dark red",ThemePalette.Map(ThemePalette.Read(StudioColors.All[0])));
        ThemePalette.PreserveCustomNames(prefs);
        Must(prefs.Appearance=="dark red (custom 2)"&&prefs.ThemeBases[prefs.Appearance]=="Studio"&&
            prefs.ThemeColors.Count==2&&prefs.ThemeColors[prefs.Appearance]["Text"]!=prefs.ThemeColors["Dark Red (custom)"]["Text"],"keep distinct active colors and existing copy");
        foreach(var preset in StudioColors.All){
            var original=ThemePalette.Read(preset);
            if(preset.Item.Name=="Mono Black"){
                var fill=preset.Colors["PlayedInk"];
                Must(ThemePalette.Hex(fill)=="424242"&&fill!=preset.Colors["Second"]&&fill!=preset.Colors["AccentText"],
                    "Mono Black uses distinct played ink for both singers");
                Must(ThemePalette.Hex(StudioColors.PlayedColor(System.Windows.Media.Colors.White,preset.Colors["Panel"]))=="8D8D8D",
                    "legacy white lyrics retain a visible automatic fill");
            }
            var decoded=ThemePalette.Import(ThemePalette.Export(preset.Item.Name,original));
            Must(original.SequenceEqual(decoded),"palette copy and paste "+preset.Item.Name);
            foreach(string key in new[]{"UiText","ButtonText","GearIcon","FolderIcon"}){
                int symbol=Array.IndexOf(ThemePalette.Keys,key);
                Must(ThemePalette.MainTextRoles.Contains(symbol)&&ThemePalette.InterfaceText.Contains(symbol),"text controls include "+key);
            }
            var uiOnly=original.ToArray();
            foreach(int index in ThemePalette.InterfaceText)uiOnly[index]=Colors.Magenta;
            var recolored=ThemePalette.Make(preset,ThemePalette.Import(ThemePalette.Export(preset.Item.Name,uiOnly)));
            foreach(string key in new[]{"RecordMe","RecordSecond","SheetMe","SheetSecond","PlayedInk","PendingInk","SheetSelection","LeadIn","RecordLogo","BrandTile","BrandMark","Control","Accent","Second","Slider"})
                Must(recolored.Colors[key]==preset.Colors[key],"interface text preserves "+key);
            var legacyMap=ThemePalette.Map(original);
            var legacyExpected=original.ToArray();
            legacyMap.Remove("IndicatorOff");legacyExpected[59]=StudioColors.OffColor(original[4]);
            Must(ThemePalette.Decode(legacyMap).SequenceEqual(legacyExpected),"inherit prior idle lamp color");
            legacyMap.Remove("BrandTile");legacyMap.Remove("BrandMark");
            legacyExpected[57]=Color.FromRgb(255,137,111);legacyExpected[58]=Color.FromRgb(37,27,35);
            Must(ThemePalette.Decode(legacyMap).SequenceEqual(legacyExpected),"inherit classic logo colors");
            legacyMap.Remove("GearIcon");
            legacyExpected[56]=original[9];
            Must(ThemePalette.Decode(legacyMap).SequenceEqual(legacyExpected),"inherit existing gear ink");
            legacyMap.Remove("TabHighlight");
            legacyExpected[55]=Colors.White;
            Must(ThemePalette.Decode(legacyMap).SequenceEqual(legacyExpected),"preserve older tab highlights");
            legacyMap.Remove("ButtonText");
            legacyExpected[54]=original[47];
            Must(ThemePalette.Decode(legacyMap).SequenceEqual(legacyExpected),"preserve older button text");
            legacyMap.Remove("Vinyl");
            Must(ThemePalette.Decode(legacyMap,preset.Colors["Vinyl"]).SequenceEqual(legacyExpected),"migrate vinyl finish");
            legacyMap.Remove("FolderIcon");
            legacyExpected[52]=original[14];
            Must(ThemePalette.Decode(legacyMap,preset.Colors["Vinyl"]).SequenceEqual(legacyExpected),"migrate folder icon color");
            foreach(var key in ThemePalette.Keys.Skip(47))legacyMap.Remove(key);
            legacyExpected[54]=legacyExpected[47]=original[9];legacyExpected[48]=original[10];legacyExpected[49]=original[11];
            legacyExpected[50]=original[14];legacyExpected[51]=original[23];
            Must(ThemePalette.Decode(legacyMap,preset.Colors["Vinyl"]).SequenceEqual(legacyExpected),"migrate interface text colors");
            legacyMap.Remove("TabTrack");legacyMap.Remove("TabShadow");legacyMap.Remove("TabRim");
            legacyExpected[44]=original[7];legacyExpected[45]=original[32];legacyExpected[46]=Colors.White;
            Must(ThemePalette.Decode(legacyMap,preset.Colors["Vinyl"]).SequenceEqual(legacyExpected),"migrate tab track colors");
            legacyMap.Remove("SwitchOn");legacyMap.Remove("SwitchOff");
            legacyExpected[42]=StudioColors.DefaultSwitchOn(original[11],original[3],original[9]);
            legacyExpected[43]=original[3];
            Must(ThemePalette.Decode(legacyMap,preset.Colors["Vinyl"]).SequenceEqual(legacyExpected),"migrate switch track colors");
            legacyExpected[35]=legacyExpected[40]=original[11];legacyExpected[36]=legacyExpected[38]=original[14];
            legacyExpected[37]=original[23];legacyExpected[39]=StudioColors.SelectionColor(original[11],original[1]);legacyExpected[41]=original[12];
            foreach(var key in ThemePalette.Keys.Skip(35))legacyMap.Remove(key);
            Must(ThemePalette.Decode(legacyMap,preset.Colors["Vinyl"]).SequenceEqual(legacyExpected),"migrate independent lyric colors");
            legacyExpected[34]=StudioColors.DefaultRepeatLight(original[11]);
            legacyMap.Remove("RepeatLight");
            Must(ThemePalette.Decode(legacyMap,preset.Colors["Vinyl"]).SequenceEqual(legacyExpected),"load palette without repeat light");
            legacyExpected[45]=legacyExpected[32]=legacyExpected[33]=Colors.Black;
            legacyMap.Remove("SliderShadow");legacyMap.Remove("ToggleShadow");
            Must(ThemePalette.Decode(legacyMap,preset.Colors["Vinyl"]).SequenceEqual(legacyExpected),"load palette without inset colors");
            legacyExpected[30]=original[11];legacyExpected[31]=original[12];
            legacyMap.Remove("LivePreview");legacyMap.Remove("LivePreviewText");
            Must(ThemePalette.Decode(legacyMap,preset.Colors["Vinyl"]).SequenceEqual(legacyExpected),"load palette without Live lyrics Preview colors");
            legacyExpected[28]=StudioColors.DefaultRecordingLight;legacyExpected[29]=StudioColors.OffColor(original[4]);
            legacyMap.Remove("RecordingLight");legacyMap.Remove("RecordingOff");
            Must(ThemePalette.Decode(legacyMap,preset.Colors["Vinyl"]).SequenceEqual(legacyExpected),"load palette without recording light colors");
            legacyMap.Remove("PlayedInk");
            legacyExpected[27]=StudioColors.PlayedColor(original[23],original[1]);
            Must(ThemePalette.Decode(legacyMap,preset.Colors["Vinyl"]).SequenceEqual(legacyExpected),"load palette without played color");
            legacyMap.Remove("RecordPaper");legacyMap.Remove("RecordLogo");
            legacyExpected[25]=StudioColors.LabelPaper(original[11],original[14],original[1].R>145);
            legacyExpected[26]=StudioColors.LabelLogo(legacyExpected[25]);
            Must(ThemePalette.Decode(legacyMap,preset.Colors["Vinyl"]).SequenceEqual(legacyExpected),"load earlier theme colors");
            var rebuilt=ThemePalette.Make(preset,decoded);
            Must(ThemePalette.Read(rebuilt).SequenceEqual(original)&&rebuilt.PendingInk==preset.PendingInk,"palette defaults");
            foreach(var c in original){
                var hsl=ThemePalette.Hsl(c);
                Must(c==ThemePalette.Rgb(hsl[0],hsl[1],hsl[2]),"HSL precision");
            }
        }
        var bad=ThemePalette.Map(ThemePalette.Read(StudioColors.All[0]));
        bad["Text"]="#FFFFX1";Must(ThemePalette.Decode(bad)==null,"invalid hex");
        bad.Remove("Text");Must(ThemePalette.Decode(bad)==null,"incomplete palette");
        var a=StudioColors.All[0];var draft=ThemePalette.Read(a);
        draft[32]=Colors.Navy;draft[33]=Colors.Maroon;draft[42]=Colors.Green;draft[43]=Colors.Silver;
        draft[44]=Colors.Red;draft[45]=Colors.Green;draft[46]=Colors.Blue;
        var shadows=ThemePalette.Make(a,ThemePalette.Import(ThemePalette.Export(a.Item.Name,draft)));
        Must(shadows.Colors["TabTrack"]==Colors.Red&&shadows.Colors["TabShadow"]==Colors.Green&&shadows.Colors["TabRim"]==Colors.Blue&&shadows.Colors["Track"]==a.Colors["Track"],"independent tab track colors");
        Must(shadows.Colors["SwitchOn"]==Colors.Green&&shadows.Colors["SwitchOff"]==Colors.Silver&&shadows.Colors["Tray"]==a.Colors["Tray"],"independent switch track colors");
        Must(shadows.Colors["SliderShadow"]==Colors.Navy&&shadows.Colors["ToggleShadow"]==Colors.Maroon,"independent inset colors");
        draft[30]=Colors.DarkGreen;draft[31]=Colors.Ivory;
        var preview=ThemePalette.Make(a,ThemePalette.Import(ThemePalette.Export(a.Item.Name,draft)));
        Must(preview.Colors["LivePreview"]==Colors.DarkGreen&&preview.Colors["LivePreviewText"]==Colors.Ivory&&preview.Colors["Accent"]==a.Colors["Accent"],"independent Preview colors");
        draft[34]=Colors.DeepSkyBlue;
        draft[28]=Colors.Lime;draft[29]=Colors.Navy;
        Must(ThemePalette.Related(28).SequenceEqual(new[]{28})&&ThemePalette.Related(34).SequenceEqual(new[]{34}),
            "recording and repeat lights stay independently adjustable");
        var lights=ThemePalette.Make(a,ThemePalette.Import(ThemePalette.Export(a.Item.Name,draft)));
        Must(lights.Colors["RepeatLight"]==Colors.DeepSkyBlue&&lights.Colors["Accent"]==a.Colors["Accent"],"independent repeat light");
        Must(lights.Colors["RecordingLight"]==Colors.Lime&&lights.Colors["RecordingOff"]==Colors.Navy,"save both recording light colors");
        var isolated=ThemePalette.Read(a);
        foreach(int i in new[]{9,11,12,14,23,40,41})isolated[i]=Colors.Magenta;
        var independent=ThemePalette.Read(ThemePalette.Make(a,ThemePalette.Import(ThemePalette.Export(a.Item.Name,isolated))));
        foreach(int i in new[]{22,24,27,35,36,37,38,39})Must(independent[i]==ThemePalette.Read(a)[i]&&ThemePalette.Related(i).Length==1,"independent "+ThemePalette.Keys[i]);
        draft[9]=Colors.Lime;
        Must(ThemePalette.Make(a,draft).Colors["Text"]==Colors.Lime&&a.Colors["Text"]!=Colors.Lime,"preview isolation");
        Console.WriteLine("PASS complete theme palettes, hex validation, HSL precision and isolated edits");
    }
    static void UpdateChecks(){
        using(var s=typeof(Updates).Assembly.GetManifestResourceStream("Studio.xaml"))
        using(var r=new StreamReader(s)){
            string x=r.ReadToEnd();
            Must(x.Contains("UpdateMenu")&&!x.Contains("ShareUsage")&&!x.Contains("OpenReports")&&!x.Contains("CheckDisclosure"),"settings cleanup");
        }
        Must(typeof(Updates).Assembly.GetType("VoiceRoom.UsageCounts")==null,"no usage reporter");
        Console.WriteLine("PASS settings and usage reporting removal");
    }
    static void ShortEditionChecks(){
        var p=new Project{Artist="Example Artist",Title="Sample",Duration=54};
        var full=new List<string>();
        for(int i=0;i<24;i++){
            string row=String.Join(" ",Enumerable.Range(0,5).Select(j=>"token"+(char)('a'+i)+(char)('a'+j)));
            p.Lines.Add(new Line(2+i*2,4+i*2,row));
            full.Add(row);
        }
        // Repeat two consecutive lines around an interjection in the long edition.
        full.InsertRange(12,new[]{"one more brief extra phrase",full[10],full[11]});
        var r=new Lyrics.Record{artistName=p.Artist,trackName=p.Title,duration=60,
            syncedLyrics=String.Join("\n",full.Select((s,i)=>"[00:"+(2+2*i).ToString("00")+".00]"+s))};
        var match=Lyrics.ShortEdition(p,r);
        Must(match!=null&&match.Lines.Select(l=>l.Text).SequenceEqual(p.Lines.Select(l=>l.Text))&&
            Math.Abs(match.Lines.Last().A-p.Lines.Last().A)<.1,"restore shorter edit with vocal evidence");
        var flipped=new Project{Title=p.Artist,Artist=p.Title,Duration=p.Duration,Draft=p.Lines};
        Must(Lyrics.RecoverEdition(flipped,CancellationToken.None,true,new[]{r})&&flipped.Artist==p.Artist&&flipped.Title==p.Title&&!flipped.Pending,"auto recover reversed credits and missing repeat");
        var normal=new Lyrics.Record{artistName=p.Artist,trackName=p.Title,duration=p.Duration,syncedLyrics=String.Join("\n",p.Lines.Select((l,i)=>"[00:"+(2+2*i).ToString("00")+".00]"+l.Text))};
        flipped=new Project{Title=p.Artist,Artist=p.Title,Duration=p.Duration,Draft=p.Lines};
        Must(Lyrics.RecoverEdition(flipped,CancellationToken.None,true,new[]{normal})&&flipped.Title==p.Title,"ordinary reversed credits");
        flipped=new Project{Title=p.Artist,Artist=p.Title,Duration=p.Duration,Draft=p.Lines};
        p.Lines[0].Check="Edited";
        Must(!Lyrics.RecoverEdition(flipped,CancellationToken.None,true,new[]{normal})&&flipped.Pending&&flipped.Title==p.Artist,"preserve edited drafts");
        p.Lines[0].Check=null;
        r.duration=56;Must(Lyrics.ShortEdition(p,r)==null,"reject incompatible cut length");r.duration=60;
        foreach(var line in p.Lines.Skip(12)){line.A+=3;line.B+=3;}
        Must(Lyrics.ShortEdition(p,r)==null,"reject shifted ending");
        Console.WriteLine("PASS shorter edition, missing repeat and incompatible vocal timing");
    }
    static void CheckBedCleanup(){
        string bed=Path.GetTempFileName(),singer=Path.GetTempFileName();
        try{
            // Deliberately end between hops. The guide contains just one
            // strong source in common with the quieter center of the bed.
            var pcm=new short[2*44173];var lead=new short[pcm.Length];
            for(int j=0;j<pcm.Length;j+=2){
                double angle=Math.PI*j/44100;
                int mid=(int)(7000*Math.Sin(110*angle)+550*Math.Sin(3200*angle));
                int side=(int)(2600*Math.Sin(800*angle));
                pcm[j]=(short)(mid+side);pcm[j+1]=(short)(mid-side);
                lead[j]=lead[j+1]=(short)(9000*Math.Sin(3200*angle));
            }
            var bytes=new byte[2*pcm.Length];Buffer.BlockCopy(pcm,0,bytes,0,bytes.Length);
            File.WriteAllBytes(bed,bytes);File.WriteAllBytes(singer,new byte[bytes.Length]);
            Singlight.Studio.CleanBacking(bed,singer,CancellationToken.None);
            Must(File.ReadAllBytes(bed).SequenceEqual(bytes),"silent guide leaves music unchanged");
            Buffer.BlockCopy(lead,0,bytes,0,bytes.Length);File.WriteAllBytes(singer,bytes);
            Singlight.Studio.CleanBacking(bed,singer,CancellationToken.None);
            var after=File.ReadAllBytes(bed);
            Must(after.Length==bytes.Length&&File.ReadAllBytes(singer).SequenceEqual(bytes),"length and isolated vocal unchanged");
            var cleaned=new short[pcm.Length];Buffer.BlockCopy(after,0,cleaned,0,after.Length);
            double bass=0,bleed=0;
            for(int j=0;j<cleaned.Length;j+=2){
                Must(cleaned[j]-cleaned[j+1]==pcm[j]-pcm[j+1],"stereo image retained");
                double angle=Math.PI*j/44100;
                bass+=(pcm[j]-cleaned[j])*Math.Sin(110*angle);
                bleed+=(pcm[j]-cleaned[j])*Math.Sin(3200*angle);
            }
            Must(Math.Abs(bass)<pcm.Length&&bleed>30*pcm.Length&&bleed<75*pcm.Length,"soften only guide-dominated frequencies");
            bool cancelled=false;
            try{Singlight.Studio.CleanBacking(bed,singer,new CancellationToken(true));}catch(OperationCanceledException){cancelled=true;}
            Must(cancelled&&File.ReadAllBytes(bed).SequenceEqual(after),"cancel before cleanup");
            Console.WriteLine("PASS light instrumental cleanup, bass, stereo, silent guide and cancellation");
        }finally{File.Delete(bed);File.Delete(singer);}
    }
    static void CheckBreaths(){
        var ticks=new float[48000];
        for(int j=0;j<ticks.Length;j++){
            if(j>6000&&j<6006||j>24000&&j<24006)ticks[j]=.3f;
            if(j>25000&&j<34000)ticks[j]=(float)(.09*Math.Sin(2*Math.PI*153*j/48000));
            if(j>36900&&j<44100)ticks[j]=(float)(.01*Math.Sin(2*Math.PI*156*j/48000));
        }
        var clean=(float[])ticks.Clone();
        Must(BreathFilter.PauseNoise(clean,ticks,.2,0)==0&&clean.SequenceEqual(ticks),"zero pause cleanup");
        Must(BreathFilter.PauseNoise(clean,ticks,.2,.34)==1&&clean[6001]<.04&&ticks[6001]==.3f&&
            clean.Skip(12000).SequenceEqual(ticks.Skip(12000)),"quiet isolated tick without touching pickup and sustained notes");
        Console.WriteLine("PASS pause cleanup preserves consonant, soft note and dry audio");
        var cluster=(float[])ticks.Clone();cluster[6001+48*45]=.37f;
        cluster[35500]=.28f; // right before the soft sustained note
        var mask=BreathFilter.MouthClicks(cluster,.2);
        clean=(float[])cluster.Clone();
        BreathFilter.TameClicks(clean,mask,0);
        Must(clean.SequenceEqual(cluster),"mouth repair bypass");
        BreathFilter.TameClicks(clean,mask,.29);
        Must(clean[6001]<.01&&clean[6001+48*45]<.01&&cluster[6001]==.3f&&
            clean.Skip(17000).SequenceEqual(cluster.Skip(17000)),"clustered smacks, pitched pickup and quiet vowel");
        var flow=new float[48000];var airGain=new double[101];var noise=new Random(144);
        double windSample=0;
        for(int j=0;j<flow.Length;j++){
            windSample=.84*windSample+.16*(noise.NextDouble()-.5);
            flow[j]=(float)(j<28800?.09*windSample:.012*Math.Sin(2*Math.PI*j*800/48000));
        }
        for(int k=18;k<56;k++)if(k<35||k>39)airGain[k]=1;
        BreathFilter.FollowAir(flow,.12,airGain);
        Must(airGain.Skip(32).Take(10).Min()>.85&&airGain.Skip(60).All(v=>v==0)&&
            airGain.Take(7).All(v=>v==0),"bridge brief breath dips only, never extend into soft high note");
        Console.WriteLine("PASS mouth click clusters, quiet pickups and smooth breath shoulders");
        const int R=48000;
        var x=new float[R*2+97];var random=new Random(72);
        double air=0;
        for(int i=0;i<x.Length;i++){
            double t=(double)i/R;
            air=.74*air+.26*(random.NextDouble()*2-1);
            x[i]=(float)(t<.45||t>1.65?.22*Math.Sin(2*Math.PI*220*t):
                t<.76?.10*air:t<1.1?.02*Math.Sin(2*Math.PI*310*t):
                t<1.16?.10*air:t<1.45?.02*Math.Sin(2*Math.PI*7400*t):0);
        }
        var original=(float[])x.Clone();
        var envelope=BreathFilter.Detect(x,Master.RefLevel(x));
        BreathFilter.Apply(x,envelope,0);
        Must(x.SequenceEqual(original),"zero breath mix");
        BreathFilter.Apply(x,envelope,45);
        Must(Math.Abs(x[28800]/original[28800]-.484)<.01&&x.Skip(36480).SequenceEqual(original.Skip(36480)),"inhale, soft note, short consonant and sibilant");
        var cfg=new Settings{Fx=Effects.Preset(0),Reduction=0,Trim=false};
        cfg.Fx.Reverb=cfg.Fx.Width=cfg.Fx.Echo=cfg.Fx.AutoEq=cfg.Fx.SmartEq=cfg.Fx.Adapt=0;
        var wet=Master.Render(original,null,cfg,n=>{});
        cfg.Fx.Breath=0;
        var off=Master.Render(original,null,cfg,n=>{});
        Func<Result,int,double> power=(r,start)=>r.Vocal.Skip(start).Take(2400).Sum(v=>(double)v*v);
        Must(power(wet,27360)<.38*power(off,27360)&&Math.Abs(power(wet,7200)/power(off,7200)-1)<.01,"breath reduction after dynamics");
        cfg.Fx.Breath=100;cfg.Fx.DynamicsOn=false;
        Must(cfg.ForPlayback().Fx.Breath==0&&cfg.Fx.Breath==100,"breath bypass preserves amount");
        cfg.Bypass=true;
        Must(Master.Render(original,null,cfg,n=>{}).Vocal.SequenceEqual(original),"preserve dry take");
        var phrases=Arrangement.Create(new Project{Duration=4,Lines=new List<Line>{
            new Line(1.84,2.1,"Start"),new Line(2.67,2.9,"Next")}});
        var mic=new float[R*2];double wind=0;
        for(int i=0;i<mic.Length;i++){
            wind=.98*wind+.02*(random.NextDouble()*2-1);
            mic[i]=(float)(i>=R*.42&&i<R*.79?.32*wind:.04*Math.Sin(2*Math.PI*210*i/R));
        }
        var cueGain=new double[201];
        BreathFilter.BeforePhrases(mic,0,mic.Length,R,phrases,.12,cueGain);
        var copy=(float[])mic.Clone();
        BreathFilter.Apply(copy,cueGain,88);
        Must(cueGain.Skip(50).Take(21).Average()>.8&&Math.Abs(copy[28800])<.14*Math.Abs(mic[28800]),"resonant inhale before entry with take offset");
        Must(mic.Skip(39000).SequenceEqual(copy.Skip(39000)),"protect soft onset and held note");
        Console.WriteLine("PASS breath envelope, dynamics, quiet notes, short consonants and bypass");
    }
    static void MakerInputChecks(){
        const string full="https://suno.com/song/12345678-1234-1234-1234-123456789abc";
        var share=TrackLink.Parse("www.suno.com/s/Ab_456-xyz?si=test");
        var suno=TrackLink.Parse(full+"/?share=ignored#abc");
        var original=TrackLink.Parse("mureka.ai/song-detail/123456789012345?from=ignored");
        Must(share!=null&&share.Source=="https://suno.com/s/Ab_456-xyz"&&share.CreatorExport&&suno.Source==full&&
            share.Home==suno.Home&&suno.Home=="https://murekadownloader.com/media/suno-music-downloader","Suno song routes");
        Must(original!=null&&original.Site=="Mureka"&&original.CreatorExport&&original.Home=="https://murekadownloader.com/"&&
            original.Source=="https://www.mureka.ai/song-detail/123456789012345","Mureka route");
        foreach(var item in new[]{share,suno,original}){
            Must(!SongSearch.Allowed(item.Source)&&TrackLink.Backup(item)==null&&BrowserRules.Site(item.Home,item)&&
                !BrowserRules.Site("https://fake.murekadownloader.com/",item)&&!BrowserRules.Site(item.Source,item),"export isolation");
        }
        foreach(var bad in new[]{"mureka.ai/playlist/12345678","mureka.ai/song-detail/123456789/extra","https://mureka.ai.example.org/song-detail/12345678","suno.com/playlist/12345678","suno.com/song/not-an-id","https://suno.com.evil.test/s/abc123",
              "https://bad@suno.com/s/abc123","https://suno.com:445/s/abc123","suno.com/s/abc123/extra"})
            Must(TrackLink.Parse(bad)==null&&!SongSearch.Allowed(bad),"reject non-song links");
        Must(TrackLink.Parse("https://youtu.be/abcdefghijk").Site=="YouTube"&&TrackLink.Parse("spotify:track:4uLU6hMCjMI75M1A2tKUQC").Site=="SpotiSaver","existing providers");
        Console.WriteLine("PASS creator export routes, isolated site, malformed links and existing providers");
        Must(SunoLyrics.Page(full,share.Source)&&SunoLyrics.Page(full+"?src=share",full)&&
            !SunoLyrics.Page(full.Replace("12345678","87654321"),full)&&
            !SunoLyrics.Page(full.Replace("suno.com","suno.com.bad.net"),full)&&
            !SunoLyrics.Page("https://suno.com/login",share.Source),"Suno lyrics navigation restricted to linked song");
        Must(SunoLyrics.Parse("[Instrumental]\n[Outro]")==null&&SunoLyrics.Parse("Not a lyric sheet")==null&&
            SunoLyrics.Parse(new string('a',181)+"\nnext line")==null,"ignore missing or malformed public lyrics");
        string sleeve="https://cdn2.suno.ai/image_large_"+full.Substring(full.LastIndexOf('/')+1)+".jpeg";
        string video="https://cdn2.suno.ai/video_gen_123_video_upload_456_cover_snapshot_0s_123_image.jpeg";
        Must(SunoLyrics.Pictures(full,sleeve).SequenceEqual(new[]{sleeve})&&
            SunoLyrics.Pictures(full,video+"?width=720").SequenceEqual(new[]{video+"?width=720",video})&&
            SunoLyrics.Pictures(full,"https://cdn1.suno.ai/3bffa234.webp").Length==0&&
            SunoLyrics.Pictures(full,video.Replace(".ai/",".ai.example/")).Length==0&&
            SunoLyrics.Pictures(full,sleeve.Replace("12345678","56781234")).Length==0&&
            SunoLyrics.Pictures(share.Source,sleeve).Length==0&&
            SunoLyrics.Pictures(full,video+"?next=bad").Length==0,"Suno song covers only");
        Console.WriteLine("PASS Suno song cover, video snapshot, avatar exclusion and URL limits");
        var publicWords=SunoLyrics.Parse("[Verse]\nMorning time\n[Chorus] בוקר טוב\nMorning time\n(again)");
        var example=new Project{Duration=20,Lines=new List<Line>{new Line(1,15,"test")}};
        publicWords.Apply(example,null,CancellationToken.None);
        Must(example.LyricSource=="Suno lyrics"&&example.Lines.Select(l=>l.Text).SequenceEqual(
            new[]{"Morning time","בוקר טוב","Morning time","(again)"}),"public lyrics, section labels, repeats, timing");
        Console.WriteLine("PASS Suno public lyric sheets and song isolation");
        var sections=SunoLyrics.Parse("Verse 1\nTesting one\n\nChorus\nTesting two\n\nChorus\nTesting two");
        Must(sections!=null&&sections.Text.Split('\n').Where(t=>t.Length>0).SequenceEqual(new[]{"Testing one","Testing two","Testing two"})&&
             SunoLyrics.Parse("A river\nBridge\nLast line").Text.Contains("Bridge"),"plain headers and repeated lyrics");
        var intro=new List<Line>{new Line(3,6,"noise"),new Line(21,23,"One small step away"),new Line(24,27,"from the nearest door")};
        var opening="ONE SMALL STEP AWAY FROM THE NEAREST DOOR".Split(' ');
        Must(VocalAlignment.SheetIntro(intro,opening)==990,"ignore a false intro before verified opening words");
        intro[0].B=20;
        Must(VocalAlignment.SheetIntro(intro,opening)==0,"no gap, keep the original start");
        Console.WriteLine("PASS Suno plain headings, repeated lines and intro protection");
        var early=new Project{Duration=30,LyricSource="Suno lyrics",ParagraphTimes=new[]{1.0,14.0}};
        foreach(double start in early.ParagraphTimes)
            early.Lines.Add(new Line(start,start+10,"We try a new way each day"){EstimatedMarks=true,
                Marks=new[]{0,.4,.5,.6,.7,.8,.9},Releases=new[]{.2,.5,.55,.7,.8,.9,1}});
        var energy=new double[1500];
        for(int i=250;i<300;i++)energy[i]=.2;
        var letters="E|TRE".Select((c,i)=>new VocalAlignment.Peak{Letter=c,Confidence=.9,
            Time=new[]{5.2,5.45,5.48,5.52,18.2}[i]}).ToArray();
        Must(VocalAlignment.RepairEarlyStarts(early,Enumerable.Repeat(.2,1500).ToArray(),letters)==0,"preserve held notes");
        Must(VocalAlignment.RepairEarlyStarts(early,energy,letters.Take(3).ToArray())==0,"require matching second word");
        Must(VocalAlignment.RepairEarlyStarts(early,energy,letters)==2&&early.ParagraphTimes.SequenceEqual(new[]{5.0,18.0})&&
            Math.Abs(early.Lines[0].Releases[2]-.25)<.0001&&VocalAlignment.RepairEarlyStarts(early,energy,letters)==0,
            "early entrance, repeated phrase, later releases and timing stability");
        Console.WriteLine("PASS early stanza pickup with vocal evidence and repeat");
        var soft=new Project{Duration=12,LyricSource="Pasted lyrics",ParagraphTimes=new[]{1.0}};
        var pickup=new Line(1,7,"We try again tonight"){EstimatedMarks=true,Marks=new[]{0,.69,.77,.89}};
        soft.Lines.Add(pickup);
        var softHits="TR".Select((c,i)=>new VocalAlignment.Peak{Letter=c,Confidence=.9,Time=5.21+.06*i}).ToArray();
        var logits=Enumerable.Repeat(-20f,600*32).ToArray();
        logits[252*32+18]=-2;logits[255*32+5]=-2; // W and E below blank
        Must(VocalAlignment.RepairEarlyStarts(soft,energy,softHits,logits)==0,"ignore missing word separator");
        logits[258*32+4]=-2;
        pickup.Check="Edited";
        Must(VocalAlignment.RepairEarlyStarts(soft,energy,softHits,logits)==0,"respect manual pickup");
        pickup.Check="Aligned";
        Must(VocalAlignment.RepairEarlyStarts(soft,energy,softHits,logits)==1&&pickup.A==5&&
            Math.Abs(pickup.A+pickup.Marks[1]*2-5.1725)<.0001&&Math.Abs(pickup.A+pickup.Marks[2]*2-5.62)<.0001&&
            VocalAlignment.RepairEarlyStarts(soft,energy,softHits,logits)==0,"soft pickup and stable later words");
        Console.WriteLine("PASS short pickup with secondary CTC letters and a matched word boundary");
        var p=new Project{Duration=15};
        var timed=new LyricInput("[00:02.00]<00:02.00>Alpha <00:02.80>beta<00:03.40>\n[00:05.00]Gamma","test.lrc");
        timed.Apply(p,null,CancellationToken.None);
        Must(p.Lines.Count==2&&p.Lines[0].A==2&&p.Lines[0].Marks.Length==2&&p.Lines[1].A==5,"LRC preserves enhanced timing");
        var plain=new LyricInput("[Verse]\r\nAlpha beta\r\n\r\nGamma delta",null);
        plain.Apply(p,null,CancellationToken.None);
        Must(!plain.Timed&&p.Lines.Select(l=>l.Text).SequenceEqual(new[]{"Alpha beta","Gamma delta"})&&p.Lines[0].A==2,"pasted words and timing");
        bool rejected=false;
        try{new LyricInput("not timed","bad.lrc");}catch(Exception){rejected=true;}
        Must(rejected&&new LyricInput("[00:01.2]Test",null).Timed,"invalid file and pasted LRC");
        p.Lines=new List<Line>{new Line(1,10,String.Join(" ",Enumerable.Repeat("noise",18)))};
        new LyricInput("שלום עולם\nבוקר טוב",null).Apply(p,null,CancellationToken.None);
        Must(p.Lines.Count==2&&p.Lines[1].Text=="בוקר טוב"&&p.VocalReview,"preserve uncertain supplied words");
        Console.WriteLine("PASS attached LRC, pasted text, malformed file and estimated timing review");
    }
    static void CheckRepeatedReleases(){
        var guide=new byte[150+1000];
        var levels=Enumerable.Repeat(.10,1000).ToArray();
        var song=new Project{Duration=20};
        for(int j=0;j<4;j++){
            double start=j*5;
            song.Lines.Add(new Line(start,start+4,j==0?"Now follow the sound":"We follow the sound"){
                Marks=new[]{0.0,.10,.2,.3},EstimatedMarks=true});
            for(int k=60;k<(j==3?200:165);k++)guide[150+j*250+k]=130;
        }
        song.PitchGuide=Convert.ToBase64String(guide);
        var third=song.Lines[2];third.Check="Edited";
        Must(VocalAlignment.RepeatedReleases(song,levels)==0,"two repeats or an edited line are insufficient");
        third.Check="Synced";
        song.LyricSource="Imported LRC";
        Must(VocalAlignment.RepeatedReleases(song,levels)==0,"protect imported timing");
        song.LyricSource="Automatic";
        Must(VocalAlignment.RepeatedReleases(song,levels)==3&&song.Lines[3].Releases==null,"retain the unbroken held note");
        var words=VoiceRoom.Arrangement.Create(song).Words;
        Must(Math.Abs(words[3].End-3.36)<.001&&words[3].Start==1.2&&song.Lines[0].B==4&&
            VocalAlignment.RepeatedReleases(song,levels)==0,"only release changes, once");
        Console.WriteLine("PASS repeated pitch releases over sustained effects, protected cues and held-note control");
    }
    static void CheckNoteReplay(){
        int worst=0,hardCut=0;
        var player=new NoteStream();
        var pcm=new byte[NoteStream.Frames*4];
        for(int i=0;i<pcm.Length;i++)pcm[i]=255;
        for(int key=0;key<12;key++){
            var tone=SongKey.ReferenceTone(key);
            // Run silent blocks before the first click and between pitches.
            for(int i=0;i<40;i++)
                Must(player.Read(pcm,1)==pcm.Length&&pcm.All(v=>v==0),"silent note output");
            player.Trigger(tone);
            player.Read(pcm,1);
            Must(pcm.All(v=>v==0),"silent entry");
            int last=0,press=0;
            int[] at={8,9,12,30,61,104,299,506};
            for(int count=0;count<715;count++){
                if(press<at.Length&&count==at[press]){
                    hardCut=Math.Max(hardCut,Math.Abs(last));
                    player.Trigger(tone);player.Trigger(tone);
                    press++;
                }
                Must(player.Read(pcm,1)==pcm.Length,"complete output block");
                for(int i=0;i<pcm.Length;i+=4){
                    int sample=BitConverter.ToInt16(pcm,i);
                    Must(sample==BitConverter.ToInt16(pcm,i+2),"reference stereo");
                    if(count<8||count>=507&&count<707){
                        int start=count<8?count:count-507;
                        Must(sample==(int)Math.Round(tone[start*NoteStream.Frames+i/4]*32767),"first and replay use identical tone");
                    }
                    worst=Math.Max(worst,Math.Abs(sample-last));last=sample;
                }
                if(press>0&&count==at[press-1])Must(last==0,"fade ends at zero");
                if(count>=707)Must(pcm.All(v=>v==0),"silent after note");
            }
        }
        Console.WriteLine("PASS silent stereo note output, first and later presses match across all 12 roots");
        Must(worst<700&&hardCut>4000,"smooth PCM at all note boundaries");
        Console.WriteLine("PASS repeated key notes across all roots. Peak sample step "+worst+" vs hard cut "+hardCut);
    }
    static void SignalChecks(){
        var keyBox=new System.Windows.Controls.ComboBox();
        var choiceList=new KeyChoice(new System.Windows.Controls.TextBlock(),keyBox);
        for(int sourceKeyIndex=-1;sourceKeyIndex<24;sourceKeyIndex++){
            for(int shift=-6;shift<=6;shift++){
                choiceList.Reset(sourceKeyIndex,-1,shift);
                Must(keyBox.Items.Count==13&&keyBox.SelectedIndex==6-shift&&
                    KeyChoice.ShiftAt(keyBox.SelectedIndex)==shift&&
                    (string)keyBox.SelectedItem==MusicalKey.Target(sourceKeyIndex,shift),"descending singing keys");
            }
        }
        Console.WriteLine("PASS descending singing key selection, saved shifts and unknown key");
        CheckNoteReplay();
        CheckRepeatedReleases();
        Must(SongKey.ReferenceTone(-1)==null,"no guessed pitch for unknown keys");
        for(int k=0;k<12;k++){
            var pitch=SongKey.ReferenceTone(k);
            int cycles=0;
            for(int n=1;n<pitch.Length;n++)if(pitch[n-1]<=0&&pitch[n]>0)cycles++;
            Must(Math.Abs(cycles*Audio.Rate/(double)pitch.Length-440*Math.Pow(2,(k-9)/12.0))<1&&
                pitch[0]==0&&pitch.Last()==0&&pitch.All(v=>Math.Abs(v)<.22)&&
                pitch.SequenceEqual(SongKey.ReferenceTone(k+12)),"root pitch and fades");
        }
        Must(SongKey.ReferenceTone(16,-4).SequenceEqual(SongKey.ReferenceTone(0)),"E minor down to C");
        Must(SongKey.ReferenceName(16,-5)=="B3"&&SongKey.ReferenceName(16,0)=="E4"&&
            SongKey.ReferenceName(16,6)=="B♭4"&&SongKey.ReferenceName(11,1)=="C5","reference octave labels");
        for(int key=0;key<24;key++){
            double previousPitch=0;
            for(int shift=-6;shift<=6;shift++){
                var sound=SongKey.ReferenceTone(key,shift);
                int crossings=0;
                for(int i=1;i<sound.Length;i++)if(sound[i-1]<=0&&sound[i]>0)crossings++;
                double measured=crossings*(double)Audio.Rate/sound.Length;
                double expected=261.6255653*Math.Pow(2,(key%12+shift)/12.0);
                Must(measured>previousPitch&&Math.Abs(measured-expected)<1,"continuous reference pitch through octave changes");
                previousPitch=measured;
            }
        }
        Console.WriteLine("PASS 312 reference pitches from -6 through +6 and octave-aware note labels");
        Console.WriteLine("PASS reference note pitch, mode, transposition, level and fades");
        MakerInputChecks();
        var voiceTest=new SingerProfile();
        string voiceIssue;
        var silentTake=new float[4*Audio.Rate];
        Must(voiceTest.LearnTake(silentTake,out voiceIssue)==null&&voiceIssue!=null,"skip silence");
        silentTake[10]=1;
        Must(voiceTest.LearnTake(silentTake,out voiceIssue)==null&&voiceIssue.Contains("clipped")&&voiceTest.Count==0,
            "clipping cannot change saved averages");
        Console.WriteLine("PASS unmastered voice profile checks for silence and clipping");
        CheckBreaths();
        CheckBedCleanup();
        var takeTone=new KeptVocal{Raw=Enumerable.Range(0,144000).Select(i=>(float)(.2*Math.Sin(i*2*Math.PI*220/48000))).ToArray()};
        var lane=new TakeComp.Lane(takeTone);
        var tune=Enumerable.Repeat((byte)116,150).ToArray();
        double matched=lane.Rating(tune,0,-1,-1);
        Must(matched==10&&lane.Rating(Enumerable.Repeat((byte)164,150).ToArray(),0,-1,-1)==matched,"take score supports octave equivalents");
        Must(lane.Rating(Enumerable.Repeat((byte)128,150).ToArray(),0,-1,-1)<matched&&lane.Rating(tune,0,0,12000)==0,"pitch mismatch and short take");
        Must(lane.Rating(null,0,-1,-1)>0&&new TakeComp.Lane(new KeptVocal{Raw=new float[144000]}).Rating(tune,0,-1,-1)==0,"solo and silent takes");
        Console.WriteLine("PASS take scores, octave shifts, pitch errors, short and silent takes");
        var song291=new Project{Duration=5,Lines=new List<Line>{new Line(0,2,"first uncertain last"){UncertainWords=new[]{1}}}};
        var flags=Arrangement.Create(song291).Words;
        Must(!flags[0].Guessed&&flags[1].Guessed&&!flags[2].Guessed,"review only disputed words");
        var fallback=new Project{Duration=5,Draft=new List<Line>{new Line(.25,2.5,"a new test line")},VerificationIssue="Lookup failed"};
        Must(Lyrics.KeepDraft(fallback)&&!fallback.Pending&&fallback.VocalReview&&Arrangement.Create(fallback).Words.All(w=>w.Guessed),"allow and label unresolved transcript");
        var catalogRows=Enumerable.Range(0,18).Select(i=>new Line(i*3,i*3+2,"test")).ToList();
        var vocalRows=Timing.Shift(catalogRows,7.4,80);
        Must(VocalAlignment.ClockOffset(catalogRows,vocalRows,.65)==7.4&&VocalAlignment.ClockOffset(catalogRows,vocalRows,.20)==0,"recover strong release shift");
        vocalRows.RemoveRange(0,6);vocalRows.InsertRange(0,catalogRows.Take(6));
        Must(VocalAlignment.ClockOffset(catalogRows,vocalRows,.65)==0,"never shift an inconsistent release");
        var entrances=new Project{LyricSource="LRCLIB #1",Lines=new List<Line>{new Line(1,2,"first"){Check="Synced"},new Line(3,4,"second"){Check="Edited"}}};
        var onsets291=new double[220];
        for(int i=60;i<80;i++)onsets291[i]=onsets291[i+100]=.1;
        VocalClock.SingerEntries(entrances,onsets291);
        Must(Math.Abs(entrances.Lines[0].A-1.2)<.001&&entrances.Lines[1].A==3,"snap vocal entrances but preserve user timing");
        string stanza="clear sky above the orchard today bright clouds beyond the garden gate at noon";
        var sheet291=new Project{Duration=8,Lines=new List<Line>{new Line(0,7,stanza)}};
        var alternate291=stanza.Replace("orchard","river");
        Lyrics.CombineSheets(sheet291,new[]{alternate291});
        Must(sheet291.Lines[0].Text==stanza&&sheet291.Lines[0].UncertainWords.SequenceEqual(new[]{4}),"one witness marks the correct token");
        Must(Lyrics.CombineSheets(sheet291,new[]{alternate291,alternate291+"!"})==1&&sheet291.Lines[0].Text==alternate291&&sheet291.Lines[0].UncertainWords==null,"two sheets repair only the disputed word");
        sheet291.LyricSource="Artist / label video";
        Must(Lyrics.CombineSheets(sheet291,new[]{stanza,stanza+"!"})==0&&sheet291.Lines[0].Text==alternate291,"preserve publisher words");
        var sample291=String.Join(" ",Enumerable.Repeat(stanza,3));
        var outline291=sample291.ToUpperInvariant().Where(Char.IsLetter).Select(c=>new VocalAlignment.Peak{Letter=c,Confidence=.8}).ToArray();
        Must(Lyrics.OutlineChoice(new[]{new string('Z',120),sample291},outline291,CancellationToken.None)==sample291,"rough vocal outline chooses matching sheet");
        ShortEditionChecks();
        var joint=new Project{Title="HER",Artist="LACAZETTE + JUJU",Duration=166.905};
        var duet=new Lyrics.Record{artistName="LACAZETTE und Juju",trackName="HER",duration=168,syncedLyrics="timed"};
        Must(Lyrics.Queries(joint).Any(q=>q.Contains("artist_name=LACAZETTE&"))&&
            Lyrics.ArtistAliases(joint.Artist).Contains("JUJU")&&Lyrics.Match(joint,new[]{duet})==duet,"localized collaboration and short title");
        Must(!Lyrics.SameCredit(joint.Artist,"LACAZETTE und Someone Else")&&!Lyrics.SameCredit(joint.Artist,"JUJU und LACAZETTE")&&
            !Lyrics.SameCredit("A+B","A und B")&&Lyrics.SameCredit("First + Second","First and Second"),"complete ordered credits");
        duet.duration=172;
        Must(Lyrics.Match(joint,new[]{duet})==null,"collaboration still checks recording length");
        Console.WriteLine("PASS collaborative credits across different catalog spellings");
        UpdateChecks();
        ThemeChecks();
        StoredTakeChecks();
        ProjectNameChecks();
        var flatEq=Singlight.Studio.Json().Deserialize<Effects>("{\"AutoEq\":65}");
        foreach(int hz in new[]{60,1000,14000}){
            var signal=Enumerable.Range(0,48000).Select(i=>(float)(.1*Math.Sin(2*Math.PI*hz*i/48000))).ToArray();
            var test=(float[])signal.Clone();
            VocalProcessor.ManualEq(test,flatEq);
            Must(signal.SequenceEqual(test),"neutral EQ preserves older presets");
            foreach(int gain in new[]{-6,6})foreach(int band in new[]{60,1000,14000}){
                var eq=new Effects{Bass=band==60?gain:0,Mid=band==1000?gain:0,Treble=band==14000?gain:0};
                test=(float[])signal.Clone();
                VocalProcessor.ManualEq(test,eq);
                double db=10*Math.Log10(test.Skip(4800).Sum(v=>(double)v*v)/signal.Skip(4800).Sum(v=>(double)v*v));
                Must(Math.Abs(db-(band==hz?gain:0))<.7,"manual EQ response "+hz+" Hz, band "+band+" gain "+gain);
                eq.MicrophoneOn=false;
                var muted=(new Settings{Fx=eq}).ForPlayback().Fx;
                Must(muted.Bass==0&&muted.Mid==0&&muted.Treble==0,"EQ group bypass");
            }
        }
        Console.WriteLine("PASS three-band vocal EQ response, neutral presets and bypass");
        var languages=new List<string>();
        foreach(string report in new[]{"he (p = 0.925)","he (p = 0.99)","es (p = 0.12)","en (p = 0.95)"})
            Singlight.Studio.ReadLanguage(languages,"whisper_full_with_state: auto-detected language: "+report);
        if(String.Join(",",languages)!="he,en")throw new Exception("Automatic language labels");

        TimelineChecks();
        WordLaneChecks();PositionChecks();
        {
            var tagged=Singlight.Studio.ImportText("[offset:100]\n[00:02.10]<00:02.10>One <00:02.60>two<00:04.10>",6).First();
            Must(tagged.Text=="One two"&&Math.Abs(tagged.B-4)<.001&&Math.Abs(tagged.Marks[1]-.25)<.001,"word timestamps and offset");
            var samples=new double[200];
            for(int i=0;i<100;i++)if(i<35||i>=43)samples[i]=.2;
            var words=new[]{"one","two"};
            var measured=VocalClock.Estimate(samples,0,4,words);
            Must(measured!=null&&Math.Abs(measured[1]-.86)<.04&&measured.Last()<2.2,"silent tail and vocal attack");
            Must(VocalClock.Estimate(new double[200],0,4,words)==null,"protect silent lines");
            var raw=Path.GetTempFileName();
            try{
                var importSong=new Project{Duration=8,LyricSource="Imported LRC"};
                var plain=new Line(0,4,"one two");
                var explicitLine=new Line(4,8,"timed words"){Marks=new[]{0.0,.68}};
                importSong.Lines.Add(plain);importSong.Lines.Add(explicitLine);
                using(var pcm=new BinaryWriter(File.Create(raw))){
                    for(int k=0;k<2;k++)foreach(var amplitude in samples)
                        for(int j=0;j<320;j++)pcm.Write((short)(amplitude*32000));
                }
                VocalClock.Import(importSong,raw,System.Threading.CancellationToken.None);
                var arrangement=Arrangement.Create(importSong);
                Must(plain.EstimatedMarks&&Math.Abs(arrangement.Words[1].Start-.86)<.04&&arrangement.Words[1].Estimate,"automatic LRC calibration");
                Must(!explicitLine.EstimatedMarks&&arrangement.Words[3].Start==4+4*.68&&!arrangement.Words[3].Estimate,"preserve enhanced LRC");
            }finally{File.Delete(raw);}
            Console.WriteLine("PASS LRC word timestamps and local vocal timing");
        }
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
            if(args.Length>1&&args[1]=="signals"){SignalChecks();Studio31Checks.Run();LyricStage.CheckBackgrounds();LyricStage.CheckVideoStyles();LyricStage.CheckLyricFonts();LiveLyricsPane.CheckSheetFill();LiveLyricsPane.CheckKeyPreview();LiveLyricsPane.CheckMovieWorkers();CoverChecks();return 0;}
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
                try{if(args[1]=="convert")await s.TestLiveImport();else if(args[1]=="wav")await s.TestWaveImport();else await s.TestParts(files);Console.WriteLine("PASS UI");app.Shutdown(0);}
                catch(Exception ex){Console.WriteLine("FAIL "+ex);app.Shutdown(2);}
            };
            s.Win.Show();try{return app.Run();}finally{CrashReports.Close();}
        }catch(Exception ex){Console.WriteLine("FAIL "+ex);return 1;}
    }
 }
 internal sealed partial class LyricStage {
    static void CheckDeckStrip(){
        var strip=new Television.Spectrogram();
        var levels=new double[RecordSpectrum.Bands];
        Func<int[]> frame=()=>{
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen())strip.Draw(dc,false);
            var bmp=new RenderTargetBitmap(240,748,96,96,PixelFormats.Pbgra32);
            bmp.Render(visual);
            var pixels=new int[162*22];
            bmp.CopyPixels(new Int32Rect(71,721,162,22),pixels,162*4,0);return pixels;
        };
        strip.Step(0,levels);
        var dark=frame();
        for(int i=3;i<9;i++)levels[i]=1;
        for(int i=0;i<12;i++)strip.Step(1.0/32,levels);
        var bass=frame();
        strip.Step(0,levels);
        PartChecks.Must(bass.SequenceEqual(frame())&&!dark.SequenceEqual(bass),"spectrogram pause and bass");
        Array.Clear(levels,0,levels.Length);
        for(int i=0;i<12;i++)strip.Step(1.0/32,levels);
        var shifted=frame();
        PartChecks.Must(!bass.SequenceEqual(shifted)&&!dark.SequenceEqual(shifted),"scroll spectrum history");
        strip.Step(-1,levels);
        PartChecks.Must(dark.SequenceEqual(frame()),"seek resets spectrum history");
        Console.WriteLine("PASS scrolling VCR spectrogram, pause and seek");
    }
    static void CheckPunctuation(){
        foreach(bool lit in new[]{false,true})foreach(bool rtl in new[]{false,true}){
            var stage=new LyricStage{effects=lit};
            var token=new System.Windows.Documents.Run(rtl?"“שלום-שלום?!”":"\"Kool-Aid?!\"");
            var row=new Row{Words=new[]{token}};
            var line=row.Line;
            line.FlowDirection=rtl?FlowDirection.RightToLeft:FlowDirection.LeftToRight;
            line.TextAlignment=rtl?TextAlignment.Right:TextAlignment.Left;
            line.FontSize=40;line.Foreground=Brushes.Transparent;line.Background=Brushes.White;
            line.Inlines.Add(new System.Windows.Documents.Run(rtl?"א ":"a "));line.Inlines.Add(token);
            var rect=new Rect(0,0,520,96);
            line.Measure(rect.Size);line.Arrange(rect);line.UpdateLayout();row.PrepareInk();
            stage.PlaceSweep(row,0);
            stage.sweep.StartPoint=new Point(rtl?1:0,.5);
            stage.sweep.EndPoint=new Point(rtl?0:1,.5);
            stage.sweep.GradientStops.Clear();
            stage.sweep.GradientStops.Add(new GradientStop(Colors.Black,.49));
            stage.sweep.GradientStops.Add(new GradientStop(Colors.White,.51));
            token.Foreground=stage.WordPaint;
            line.Measure(rect.Size);line.Arrange(rect);line.UpdateLayout();
            var bmp=new RenderTargetBitmap(520,96,96,96,PixelFormats.Pbgra32);
            bmp.Render(line);var pixels=new int[520*96];bmp.CopyPixels(pixels,520*4,0);
            int played=0,early=0;
            double mid=row.Boxes[0].Left+row.Boxes[0].Width*.5;
            for(int i=0;i<pixels.Length;i++)if((pixels[i]&255)<70){
                double x=rtl?520-i%520:i%520;
                if(x<mid-3)played++;
                if(x>mid+3)early++;
            }
            PartChecks.Must(played>80&&early==0,"punctuation sweep "+lit+" "+rtl+" "+played+" "+early);
        }
        Console.WriteLine("PASS one continuous fill across hyphens, quotes and punctuation in plain and animated previews");
    }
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
        PartChecks.Must(disc.PickLabel(new Point(100,80))==null&&disc.PickLabel(new Point(190,100))=="Vinyl","leave album art alone");
        disc.ShowPicture=false;
        var bare=frame(0);var rotated=frame(6);
        int moving=0,printedMotion=0;
        for(int i=0;i<bare.Length;i++){
            int x=i%200-100,y=i/200-100,r2=x*x+y*y;
            if(r2>82*82&&(bare[i]!=start[i]||rotated[i]!=turn[i]))throw new Exception("record rim changed with artwork");
            if(r2>36*36&&r2<76*76&&bare[i]!=rotated[i])moving++;
            if(r2<26*26&&Math.Abs((bare[i]&255)-(rotated[i]&255))>60)printedMotion++;
        }
        PartChecks.Must((bare[100*200+100]&0xffffff)==0&&
            Enumerable.Range(80,11).SelectMany(y=>Enumerable.Range(90,20).Select(x=>bare[y*200+x])).Distinct().Count()>20,
            "spindle hole and textured printed label");
        PartChecks.Must(printedMotion>200&&bare.SequenceEqual(frame(0)),"logo turns and returns on seek");
        PartChecks.Must(moving>200&&!bare.SequenceEqual(start)&&rotated.SequenceEqual(frame(6)),"bare vinyl spins and pauses");
        disc.ShowPicture=true;
        PartChecks.Must(turn.SequenceEqual(frame(6)),"restore artwork at the same playback position");
        disc.ShowPicture=false;
        PartChecks.Must(disc.PickLabel(new Point(120,100))=="RecordLogo"&&
            disc.PickLabel(new Point(100,125))=="RecordPaper"&&disc.PickLabel(new Point(100,100))=="RecordLogo",
            "hit rotated waveform and paper separately");
        foreach(double seconds in new[]{0.0,2.0,6.0,11.3}){
            disc.Update(seconds,null,0);
            var rotation=new RotateTransform(seconds*15,100,100);
            PartChecks.Must(disc.PickLabel(rotation.Transform(new Point(109.5,100)))=="RecordLogo"&&
                disc.PickLabel(rotation.Transform(new Point(105,100)))=="RecordPaper"&&
                disc.PickLabel(rotation.Transform(new Point(119,115)))=="RecordPaper"&&
                disc.PickLabel(new Point(100,128))=="RecordPaper"&&disc.PickLabel(new Point(135,100))=="Vinyl"&&disc.PickLabel(new Point(190,190))==null,
                "pick spinning ink, exposed paper between bars and outer paper");
        }
        var neutral=ThemePalette.Hsl(StudioColors.All.Single(x=>x.Item.Name=="Mono White").Colors["RecordLogo"]);
        PartChecks.Must(ThemeEditor.NeedsSaturation("RecordLogo",neutral[1])&&
            !ThemeEditor.NeedsSaturation("RecordLogo",34),"visible hue changes on neutral labels");
        disc.Palette(Colors.Coral,Colors.Lavender,false,false,Colors.Pink,Colors.Lime);
        var painted=frame(0);
        PartChecks.Must(disc.PickLabel(new Point(100,80))=="RecordLogo"&&
            (painted[80*200+100]&0xffffff)==0x00ff00,"repaint only label colors");
        disc.Palette(Colors.Coral,Colors.Lavender,false,false,Colors.Pink,Colors.Lime,Colors.Red);
        var tinted=frame(0);
        PartChecks.Must(tinted[80*200+100]==painted[80*200+100]&&tinted[100*200+155]!=painted[100*200+155],"independent vinyl tint");
        disc.SetPicture(null);
        disc.ShowPicture=true;
        PartChecks.Must(frame(0).SequenceEqual(tinted)&&disc.PickLabel(new Point(150,100))=="Vinyl",
            "missing artwork leaves the small printed label and vinyl hit area unchanged");
        Console.WriteLine("PASS spinning record with artwork on and off, pause, seek and restore");
    }
    static void CheckLyricPlacement(){
        int spacing=Preferences.Data.LineSpacingPercent;
        try{
            var a=Arrangement.Create(new Project{Duration=18,Lines=new List<Line>{
                new Line(0,6,"Signal"),new Line(6,12,"Signal"),new Line(12,17,"Signal")}});
            foreach(var size in new[]{new Size(1280,650),new Size(440,580),new Size(1710,620)}){
                a.Height=50;Preferences.Data.LineSpacingPercent=100;
                var stage=new LyricStage{RecordViewer=true};
                stage.Reset(a,3);stage.Paint(2);
                Action layout=delegate{stage.Measure(size);stage.Arrange(new Rect(size));stage.UpdateLayout();};
                layout();layout();
                Func<double> em=()=>stage.active.Line.TranslatePoint(new Point(0,50),stage).Y-stage.active.Line.TranslatePoint(new Point(),stage).Y;
                Func<Row,double> pos=r=>r.Line.TranslatePoint(new Point(),stage).Y;
                double height=em(),normal=pos(stage.active),gap=pos(stage.coming)-normal;
                foreach(int pct in new[]{60,80,140,100}){
                    Preferences.Data.LineSpacingPercent=pct;stage.RefreshLineSpacing();layout();
                    double delta=pos(stage.coming)-pos(stage.active)-gap;
                    PartChecks.Must(Math.Abs(em()-height)<.01&&Math.Abs(delta-.65*(pct-100)*stage.lyricUnit)<.05,"independent lyric row gap");
                }
                foreach(int pct in new[]{5,95,50}){
                    a.Height=pct;stage.RepositionLyrics();layout();
                    double dy=pos(stage.active)-normal;
                    PartChecks.Must(Math.Abs(em()-height)<.01&&(pct==50?Math.Abs(dy)<.01:dy*(pct-50)>0),"move lyrics without zoom "+size+" "+pct+" offset "+dy);
                    Func<Row,double> center=r=>r.Line.TranslatePoint(new Point(0,r.ContentHeight*.5),stage).Y;
                    foreach(double at in new[]{2.0,8.0}){
                        stage.Paint(at);layout();
                        double lead=center(stage.active),next=center(stage.coming);
                        foreach(int zoom in new[]{50,110,150,180,100}){
                            stage.SetScale(zoom);stage.Paint(at);layout();
                            PartChecks.Must(Math.Abs(center(stage.active)-lead)<.1&&Math.Abs(center(stage.coming)-next)<.1,
                                "fixed Record lyric centers "+size+" "+pct+" "+zoom);
                            if(zoom>100)PartChecks.Must(center(stage.coming)+stage.coming.ContentHeight*.5*stage.coming.Transform.Matrix.M22*stage.lyricUnit<=size.Height+.1,"preview fits at "+zoom);
                        }
                    }
                    stage.Paint(2);layout();
                }
            }
        }finally{Preferences.Data.LineSpacingPercent=spacing;}
        Console.WriteLine("PASS Record lyric zoom, spacing and vertical position stay independent across three aspect ratios");
    }
    static void CheckRecordZoom(){
        CheckLyricPlacement();
        var song=Arrangement.Create(new Project{Duration=40,Lines=new List<Line>{
            new Line(0,5,"A short phrase"),
            new Line(5,21,"A longer line with many words to fit into a narrow recording window"),
            new Line(21,37,"שיר קטן על רוח וגשם על ההרים")}});
        var stage=new LyricStage{RecordViewer=true};
        stage.Reset(song);
        foreach(var size in new[]{new Size(440,580),new Size(940,490)}){
            double[] clocks={2.5,9,13,17,24,29};
            var previous=new double[clocks.Length];
            for(int pct=50;pct<=180;pct+=10){
                double time=stage.lastTime;
                stage.SetScale(pct);
                PartChecks.Must(stage.lastTime==time,"preserve record clock on resize");
                for(int i=0;i<clocks.Length;i++){
                    stage.Paint(clocks[i]);
                    stage.Measure(size);stage.Arrange(new Rect(size));stage.UpdateLayout();
                    var row=stage.active;
                    var text=row.Line;
                    var origin=text.TranslatePoint(new Point(),stage);
                    double em=text.TranslatePoint(new Point(0,text.FontSize),stage).Y-origin.Y;
                    int id=song.At(clocks[i]);
                    PartChecks.Must(em>previous[i]&&id>=row.First&&id<=row.Last,"Record size step "+pct+" at "+clocks[i]);
                    PartChecks.Must(origin.X>=0&&text.TranslatePoint(new Point(text.ActualWidth,text.ActualHeight),stage).X<=size.Width+1,"Record text width");
                    previous[i]=em;
                }
            }
        }
        PartChecks.Must(song.Rows().Count()==3&&!song.Words.Any(w=>w.TimingEdited),"display breaks are temporary");
        Console.WriteLine("PASS Record zoom at all 14 sizes, short and long phrases, RTL and multiple aspect ratios");
        var ahead=new LyricStage{RecordViewer=true};
        ahead.Reset(song,3);ahead.Paint(.1);
        int attached=ahead.lyrics.Children.Count;
        ahead.PrepareFollowing();
        var cached=ahead.prepared;
        PartChecks.Must(cached!=null&&ahead.lyrics.Children.Count==attached,"prepare row off stage");
        ahead.Paint(song.Words[ahead.active.Last].End+.01);
        PartChecks.Must(ahead.coming==cached&&ahead.prepared==null,"reuse next lyric row at handoff");
        ahead.PrepareFollowing();ahead.Reset(song,3);
        PartChecks.Must(ahead.prepared==null,"discard cached row on reset");
        Console.WriteLine("PASS recording lookahead, handoff and reset");
        var reply=new LyricStage{RecordViewer=true};
        var phrases=Arrangement.Create(new Project{Duration=10,Lines=new List<Line>{new Line(0,2,"First"),new Line(4.1,7,"Next")}});
        phrases.Words[0].HarmonyAfter=true;
        reply.Reset(phrases,3);reply.Paint(1.9);
        var upcoming=reply.coming;
        PartChecks.Must(upcoming!=null,"preview through short harmony");
        reply.Paint(2.4);
        PartChecks.Must(reply.active==upcoming&&reply.active.Line.Opacity>.5&&reply.finished.Line.Opacity>0,"gentle harmony handoff");
        var departing=reply.finished.Transform.Matrix.OffsetY;
        reply.Paint(2.9);
        PartChecks.Must(reply.finished.Transform.Matrix.OffsetY<departing-10&&reply.finished.Line.Opacity>.1,"harmony line visibly rises while fading");
        reply.Paint(3.9);
        PartChecks.Must(reply.finished.Line.Opacity==0&&reply.active.Line.Opacity>.9,"settle before next lead");
        Console.WriteLine("PASS short harmony handoff");
    }
    internal static void CheckLyricFonts(){
        string old=Preferences.Data.LyricFont;
        try{
            var list=LyricFontChoice.All;
            PartChecks.Must(list.Length>1&&list[0].Key==""&&LyricFontChoice.Resolve("Missing font 874323")==null,"valid installed font list");
            int cut=Array.FindIndex(list,f=>f.StartsOtherFonts);
            PartChecks.Must(list.Count(f=>f.StartsOtherFonts)<=1&&list.Select(f=>f.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count()==list.Length,"one font divider and no duplicates");
            if(cut>=0){
                var rest=list.Skip(cut).Select(f=>f.Name);
                PartChecks.Must(cut>=2&&cut<=8&&rest.SequenceEqual(rest.OrderBy(n=>n,StringComparer.CurrentCultureIgnoreCase)),"alphabetical fonts after recommendations");
            }
            PartChecks.Must(list.Skip(1).Take(6).Select(f=>f.Key).SequenceEqual(SheetTypeface.All.Take(6).Select(f=>f.Name)),"shared recommended fonts");
            var gothic=LyricFontChoice.Resolve("Grenze Gotisch");
            GlyphTypeface glyph;
            PartChecks.Must(gothic!=null&&new Typeface(gothic.Face,FontStyles.Normal,gothic.Bundled.At(42),FontStretches.Normal).TryGetGlyphTypeface(out glyph)
                &&glyph.FontUri.Scheme=="pack"&&glyph.Weight==FontWeights.SemiBold&&glyph.CharacterToGlyphMap.ContainsKey('G'),"embedded Gothic display type");
            var score=Arrangement.Create(new Project{Duration=10,Lines=new List<Line>{
                new Line(1,4,"מתחת לשמים"),new Line(4,7,"After the rain")}});
            score.Font=1;
            Preferences.Data.LyricFont="";
            CheckRecordZoom();
            foreach(var font in list.Where(f=>f.Bundled!=null)){
                Preferences.Data.LyricFont=font.Key;
                var stage=new LyricStage{RecordViewer=true};
                stage.Reset(score);
                foreach(int percent in new[]{50,80,100,130,180}){
                    stage.SetScale(percent);
                    foreach(double t in new[]{2.5,5.0}){
                        stage.Paint(t);
                        var line=stage.active.Line;
                        PartChecks.Must(line.FontFamily==font.Face&&line.FontWeight==stage.lineWeight&&line.DesiredSize.Width>0&&
                            line.FlowDirection==(t<4?FlowDirection.RightToLeft:FlowDirection.LeftToRight),"record layout "+font.Name);
                    }
                }
            }
            Preferences.Data.LyricFont="";
            var record=new LyricStage{LiveControls=true};
            var live=new LyricStage{LiveControls=true};
            record.SetScale(80);live.SetScale(110);
            record.Reset(score);live.Reset(score.Copy());
            record.Paint(2.5);live.Paint(5);
            PartChecks.Must(record.family.Source=="Georgia"&&live.family.Source=="Georgia","legacy song font");
            var chosen=LyricFontChoice.Resolve("Arial")??list[1];
            Preferences.Data.LyricFont=chosen.Key;
            record.ThemeChanged();live.ThemeChanged();
            PartChecks.Must(record.active.Line.FontFamily==chosen.Face&&live.active.Line.FontFamily==chosen.Face&&
                record.lastTime==2.5&&live.lastTime==5&&record.DisplayPercent==80&&live.DisplayPercent==110,"shared settings font keeps both clocks and sizes");
            foreach(var style in new[]{VideoStyle.Karaoke,VideoStyle.Lyrics}){
                var video=new LyricStage{LiveControls=true};
                video.PrepareExport(style);video.Reset(score.Copy());video.Paint(2.5);
                PartChecks.Must(video.active.Line.FontFamily==chosen.Face&&video.active.Line.FlowDirection==FlowDirection.RightToLeft,"shared RTL export font");
            }
            Preferences.Data.LyricFont="Missing font 874323";record.ThemeChanged();
            PartChecks.Must(score.Font==1&&record.family.Source=="Georgia","preserve song preference on missing font");
            Console.WriteLine("PASS shared lyric font, independent sizes, playback position, RTL exports and missing font fallback. Fonts "+(list.Length-1)+", recommendations "+String.Join(", ",list.Skip(1).Take(cut<0?0:cut-1).Select(f=>f.Name)));
        }finally{Preferences.Data.LyricFont=old;}
    }
    internal static void CheckVideoStyles(){
        CheckRecordSpin();CheckPunctuation();
        var lamps=new Preferences{Appearance="Listening Room"};
        PartChecks.Must(!lamps.RoomLampOff,"lamp starts lit");
        lamps.RoomLampOff=true;
        lamps.Appearance=StudioColors.NightRoom;
        var codec=Singlight.Studio.Json();
        lamps=codec.Deserialize<Preferences>(codec.Serialize(lamps));
        PartChecks.Must(!lamps.RoomLampOff&&lamps.DayLampOff,"day and night remember separate lamp settings");
        foreach(bool television in new[]{true,false}){
            foreach(double w in new[]{900.0,1200.0,1800.0}){
                var frame=television?Television.Frame(w,600):RoomStage.Frame(w,600);
                if(television)PartChecks.Must(Math.Abs(frame.Width-2*frame.Height)<.001&&
                    Math.Abs(frame.Width-Math.Min(w,1200))<.001&&
                    Math.Abs(frame.Left+frame.Right-w)<.001&&Math.Abs(frame.Top+frame.Bottom-600)<.001,
                    "TV room stays centered and proportional when side panels toggle");
                Func<double,double,bool> hit=(x,y)=>RoomLights.HitsLamp(
                    new Point(frame.Left+frame.Width*x/1774,frame.Top+frame.Height*y/887),frame,television);
                PartChecks.Must(hit(140,television?440:124)&&hit(124,television?554:292)&&
                    hit(90,television?663:379)&&!hit(18,television?452:142)&&
                    !hit(887,444)&&!hit(246,television?615:287),"lamp glass and base only");
            }
        }
        Console.WriteLine("PASS lamp toggle geometry and independent saved room settings");
        var film=new Television.SummerFilm();
        PartChecks.Must(film.At(-1)==0&&film.At(44.99)==674&&film.At(45)==0&&film.At(57.5)==film.At(12.5),"summer loop and seek");
        foreach(int frame in new[]{0,135,270,405,540,674,0}){
            var picture=film.Frame(frame);
            PartChecks.Must(picture.IsFrozen&&picture.PixelWidth==576&&picture.PixelHeight==384,"summer frame decode");
        }
        Console.WriteLine("PASS summer film scenes, cache rollover, seek and loop");
        var panel=new StackPanel();
        var size=Studio.VideoResolutionPicker(panel);
        var opts=new Preferences{ExportVideoHeight=2160,ExportVideoFps=60,ExportVideoStyle=1,ExportVideoSound=4,
            ExportMovieSound=3,VideoFolder=Environment.CurrentDirectory,HideVideoBranding=true};
        opts.RememberVideoKey("example",-2,0);
        var json=Singlight.Studio.Json();
        var saved=json.Deserialize<Preferences>(json.Serialize(opts));
        PartChecks.Must(saved.VideoKey("example",1)==-2&&saved.VideoKey("other",1)==1&&
            saved.VideoDestination("fallback")==Environment.CurrentDirectory&&saved.HideVideoBranding&&
            Studio.VideoRatePicker(panel,saved.ExportVideoFps).SelectedIndex==1&&
            Studio.VideoRatePicker(panel,new Preferences().ExportVideoFps).SelectedIndex==0&&
            Studio.VideoRatePicker(panel,99).SelectedIndex==0&&
            Studio.VideoStylePicker(panel,saved.ExportVideoStyle).SelectedIndex==1&&
            Studio.VideoResolutionPicker(panel,saved.ExportVideoHeight).SelectedItem==Studio.VideoResolution.UHD&&
            Studio.VideoSound(saved.ExportVideoSound,false,true,1)==4&&Studio.VideoSound(saved.ExportVideoSound,false,false,1)==1&&
            Studio.VideoSound(1,true,false,1)==3&&Studio.VideoSound(2,false,true,1)==2,"video settings round trip");
        saved.VideoFolder=Path.Combine(Environment.CurrentDirectory,Guid.NewGuid().ToString());
        saved.RememberVideoKey("example",0,0);
        PartChecks.Must(saved.VideoKey("example",2)==2&&saved.VideoDestination("fallback")=="fallback"&&
            Studio.VideoStylePicker(panel,99).SelectedIndex==0&&Studio.VideoResolutionPicker(panel,0).SelectedItem==Studio.VideoResolution.FullHD,
            "missing video destination and invalid export preferences");
        Console.WriteLine("PASS video settings, independent song key, unavailable mix and folder fallback");
        PartChecks.Must(size.SelectedItem==Studio.VideoResolution.FullHD&&size.Items.Count==3,"1080p export default");
        foreach(int height in new[]{720,1080,2160}){
            var preset=size.Items.Cast<Studio.VideoResolution>().Single(v=>v.Height==height);
            size.SelectedItem=preset;
            PartChecks.Must(size.SelectedItem==preset&&preset.Width==height*16/9,"video dimensions "+height);
        }
        var picker=Studio.VideoStylePicker(panel);
        PartChecks.Must(picker.Items.Cast<string>().SequenceEqual(new[]{"Karaoke video","Lyrics video","No lyrics"})&&
            picker.SelectedIndex==0,"export choices and default");
        var a=Arrangement.Create(new Project{Duration=12,Lines=new List<Line>{
            new Line(1,3,"Opening"),new Line(3,6,"שלום עולם"),new Line(6,10,"Last line")}});
        var liveStage=new LyricStage{RecordViewer=true};
        liveStage.Reset(a);liveStage.Paint(3.72);
        PartChecks.Must(liveStage.finished.Line.Opacity>0&&liveStage.finished.Line.Opacity<.6,"Record recedes on handoff");
        liveStage.Paint(4.5);
        PartChecks.Must(liveStage.finished.Line.Opacity==0&&liveStage.active.Line.Opacity>0,"Record clears last line");
        liveStage.Paint(6.72);
        PartChecks.Must(liveStage.leaving.Line.Opacity==0,"Record leaves retired line hidden");
        liveStage.Paint(5.5);
        PartChecks.Must(liveStage.finished.Line.Opacity==0,"Record seek keeps retired line hidden");
        var movie=new LyricStage();
        movie.PrepareExport(VideoStyle.Karaoke);
        movie.Reset(a);movie.Paint(3.64);
        PartChecks.Must(movie.finished.Line.Opacity>0&&movie.finished.Line.Opacity<.6,"movie fades the completed line during handoff");
        movie.Paint(4.4);
        PartChecks.Must(movie.finished.Line.Opacity==0&&movie.active.Line.Opacity>0,"movie clears finished line while the next line plays");
        movie.Paint(6.64);
        PartChecks.Must(movie.leaving.Line.Opacity==0&&movie.finished.Line.Opacity<.6,"movie never brings a retired line back");
        movie.Paint(5.5);
        PartChecks.Must(movie.finished.Line.Opacity==0,"movie seek keeps completed line hidden");
        var audience=new LyricStage();
        audience.PrepareExport(VideoStyle.Lyrics);
        audience.Reset(a);audience.Paint(2.99);
        var incoming=audience.coming.Transform.Matrix;
        PartChecks.Must(audience.active.Zoom<movie.active.Zoom,"audience lyrics leave wider margins");
        for(int i=0;i<=39;i++){
            audience.Paint(3+i/30.0);
            var now=audience.active.Transform.Matrix;
            PartChecks.Must(now.OffsetY<=incoming.OffsetY+.001&&incoming.OffsetY-now.OffsetY<3&&
                Math.Abs(now.M22-incoming.M22)<.0001,"audience handoff is continuous at 30 fps");
            incoming=now;
        }
        PartChecks.Must(audience.finished.Line.Opacity==0,"audience clears previous phrase");
        audience.Paint(6.6);
        PartChecks.Must(audience.leaving.Line.Opacity==0,"retired audience lyric stays hidden");
        audience.Paint(4.1);
        PartChecks.Must(audience.finished.Line.Opacity==0,"audience seek also clears history");
        var wide=Arrangement.Create(new Project{Duration=13,Lines=new List<Line>{
            new Line(0,2,"One"),new Line(2,10,"An unusually long sentence, with enough words to need several separate phrases when the viewer uses a larger font size"),
            new Line(10,12,"End")}});
        var savedWords=wide.Words.Select(w=>w.Text).ToArray();
        audience.SetScale(135);audience.Reset(wide);
        double baseline=0,zoom=0;int sections=0;
        foreach(int index in Enumerable.Range(0,wide.Words.Length).Concat(new[]{1,0,wide.Words.Length-1})){
            var w=wide.Words[index];
            audience.Paint(w.Start+.005);
            var row=audience.active;var matrix=row.Transform.Matrix;
            var y=matrix.OffsetY+matrix.M22*row.Line.BaselineOffset;
            if(zoom==0){baseline=y;zoom=matrix.M22;}
            PartChecks.Must(!double.IsNaN(y)&&Math.Abs(y-baseline)<.001&&Math.Abs(zoom-matrix.M22)<.0001&&
                matrix.OffsetX>=0&&row.Line.TextWrapping==TextWrapping.NoWrap&&row.Line.Opacity==1&&
                (audience.coming==null||audience.coming.Line.Opacity==0)&&
                (audience.finished==null||audience.finished.Line.Opacity==0),"one fixed audience baseline and size on every timed word and seek");
            if(index==row.First)sections++;
        }
        PartChecks.Must(sections>6&&wide.Words.Select(w=>w.Text).SequenceEqual(savedWords),"long rows split without changing source");
        Console.WriteLine("PASS audience lyric baseline, fixed scale, timed splits and seeks");
        a.Assign(1,2,PartRole.Backing);
        // The default room draws a physical turntable. Exercise the centered
        // interactive record and its color picker on the classic stage.
        string savedAppearance=Preferences.Data.Appearance;
        try{
            Preferences.Data.Appearance="Listening Room";
            var tvStage=new LyricStage{RecordViewer=true};
            tvStage.Reset(a,0);
            var screen=new Rect(0,0,1100,550);
            tvStage.Measure(screen.Size);tvStage.Arrange(screen);
            tvStage.Paint(97);tvStage.PreviewPalette();tvStage.ThemeChanged();tvStage.UpdateLayout();
            var texture=tvStage.tape.Texture;
            PartChecks.Must(tvStage.lyricBlock.Effect is TapeInk&&tvStage.band.Effect==fineFocus&&
                tvStage.lyrics.Opacity==.83&&
                (tvStage.outerGlow?tvStage.lyrics.Effect==null:tvStage.lyrics.Effect!=null),"soft TV text without stacking word glow");
            PartChecks.Must(tvStage.active.Line.OpacityMask==null&&tvStage.holder.OpacityMask==texture&&
                tvStage.band.OpacityMask==texture&&texture.ImageSource.IsFrozen,"TV texture shared across lyrics, countdown and singers without cutting glyphs");
            var phase=texture.Transform.Value;
            tvStage.Paint(97.25);
            PartChecks.Must(!SystemParameters.ClientAreaAnimation||phase!=texture.Transform.Value,"tape texture follows playback");
            tvStage.Paint(97);
            PartChecks.Must(phase==texture.Transform.Value,"TV texture at the same seek point");
            var captions=tvStage.tape.Captions;
            string readout=TvText(VisualTreeHelper.GetDrawing(captions));
            PartChecks.Must(captions.Visibility==Visibility.Visible&&captions.Effect==fineFocus&&captions.OpacityMask==texture&&
                readout.Contains("SP")&&readout.Contains("0:01:37"),"TV clock and SP share small-text focus after customization");
            // Simulate an audio update without redrawing the background.
            foreach(var second in new[]{106,107,107,67,3601,0}){
                tvStage.SyncCounter(second);
                string value=String.Format("{0}:{1:00}:{2:00}",second/3600,second/60%60,second%60);
                PartChecks.Must(TvText(VisualTreeHelper.GetDrawing(captions)).Contains(value),"TV playback clock "+value);
            }
            Console.WriteLine("PASS TV counter advances independently, pauses and seeks after theme edits");
            CheckDeckStrip();
            tvStage.SetScale(50);
            PartChecks.Must(tvStage.lyricBlock.Effect==tvStage.tubeInk&&tvStage.tubeInk.Focus<1,"narrower TV focus on small type");
            Preferences.Data.Appearance="Mono White";
            tvStage.ThemeChanged();
            PartChecks.Must(tvStage.holder.OpacityMask==null&&tvStage.band.OpacityMask==null&&captions.Visibility==Visibility.Collapsed,"studio text has no tape texture or TV clock");
            PartChecks.Must(tvStage.lyricBlock.Effect==null&&tvStage.band.Effect==null&&tvStage.lyrics.Effect==null&&
                tvStage.lyrics.Opacity==1,"restore sharp studio text outside TV mode");
            CheckClassicStage(a,picker);
        }finally{Preferences.Data.Appearance=savedAppearance;}
    }
    static string TvText(Drawing drawing){
        var group=drawing as DrawingGroup;
        if(group!=null)return String.Concat(group.Children.Select(TvText));
        var glyph=drawing as GlyphRunDrawing;
        return glyph==null?"":new string(glyph.GlyphRun.Characters.ToArray());
    }
    static void CheckClassicStage(Arrangement a,ComboBox picker){
        var stage=new LyricStage{LiveControls=true};
        foreach(var style in new[]{VideoStyle.Lyrics,VideoStyle.NoLyrics,VideoStyle.Karaoke}){
            picker.SelectedIndex=(int)style;
            stage.PrepareExport(style);stage.Reset(a,0);
            var bounds=new Rect(0,0,1920,1080);
            stage.Measure(bounds.Size);stage.Arrange(bounds);stage.UpdateLayout();
            foreach(double t in new[]{.2,1.5,3.2,4.8,7.5,2.1}){
                stage.Paint(t);stage.UpdateLayout();
                if(style==VideoStyle.Karaoke){
                    PartChecks.Must(stage.display.Words.Length<a.Words.Length&&stage.mine.Visibility==Visibility.Visible&&
                        stage.countSlot.Visibility==Visibility.Visible&&stage.holder.Visibility==Visibility.Visible,"restore karaoke cues");
                    continue;
                }
                PartChecks.Must(!stage.showBall&&!stage.effects&&!stage.outerGlow&&stage.mine.Visibility==Visibility.Collapsed&&
                    stage.second.Visibility==Visibility.Collapsed&&stage.countSlot.Visibility==Visibility.Collapsed&&
                    stage.lightCue.Visibility==Visibility.Collapsed,"no cue overlays");
                if(style==VideoStyle.NoLyrics){
                    if(t==.2){
                        bool shown=stage.cover.ShowPicture;
                        stage.cover.ShowPicture=false;
                        stage.cover.Update(6,null,0);stage.UpdateLayout();
                        double d=stage.cover.ActualWidth;
                        PartChecks.Must(ThemePicker.Pick(stage,stage.cover.TranslatePoint(new Point(.6*d,.5*d),stage))=="RecordLogo"&&
                            ThemePicker.Pick(stage,stage.cover.TranslatePoint(new Point(.5*d,.625*d),stage))=="RecordPaper",
                            "pick logo and label through the full preview");
                        stage.cover.ShowPicture=shown;
                    }
                    var p=stage.cover.TranslatePoint(new Point(stage.cover.ActualWidth/2,stage.cover.ActualHeight/2),stage);
                    PartChecks.Must(stage.holder.Visibility==Visibility.Collapsed&&stage.active==null&&
                        Math.Abs(p.X-960)<1&&Math.Abs(p.Y-540)<1,"centered record with no text");
                }else{
                    PartChecks.Must(stage.display==a&&stage.active!=null&&stage.active.Tops==null,"all lyrics without timed ink");
                    foreach(var row in new[]{stage.active,stage.coming,stage.finished,stage.leaving})
                        if(row!=null)for(int i=row.First;i<=row.Last;i++)
                            PartChecks.Must(row.Words[i-row.First].Foreground==stage.RoleInk(a.Words[i].Role),"static themed lyric colors");
                    if(t==4.8)PartChecks.Must(stage.active.First==1&&stage.active.Line.FlowDirection==FlowDirection.RightToLeft,
                        "scroll the second singer's RTL line");
                }
            }
        }
        Console.WriteLine("PASS video styles, plain RTL duet replies, no lyrics, centered artwork and karaoke default");
        string savedEffect=Preferences.Data.LyricEffect;
        try{
            Preferences.Data.LyricEffect="Lava";
            a.Glow=true;
            stage.Reset(a,3);stage.Paint(1.6);
            stage.UpdateLayout();
            var row=stage.active;
            var box=row.Boxes[0];
            Point start=row.Line.TranslatePoint(new Point(box.Left+box.Width*.1,box.Top+box.Height*.5),stage);
            Point end=row.Line.TranslatePoint(new Point(box.Left+box.Width*.9,box.Top+box.Height*.5),stage);
            PartChecks.Must(ThemePicker.Pick(stage,start)=="RecordMe"&&ThemePicker.Pick(stage,end)=="PendingInk",
                "pick the sung or upcoming part of the same word");
            var preview=new LyricStage{RecordViewer=true};
            var sample=Arrangement.Create(new Project{Duration=12,Lines=new List<Line>{
                new Line(1,3,"One"),new Line(3,6,"Two"),new Line(6,10,"Three")}});
            sample.Assign(1,1,PartRole.Backing);
            sample.Color=1;
            preview.Reset(sample,3);
            var area=new Rect(0,0,1280,880);
            preview.Measure(area.Size);preview.Arrange(area);preview.Paint(4.0);preview.UpdateLayout();
            Func<Row,double,string> hit=(r,f)=>{
                var b=r.Boxes[0];
                return preview.PickPreview(r.Line.TranslatePoint(new Point(b.Left+b.Width*f,b.Top+b.Height*.5),preview));
            };
            PartChecks.Must(hit(preview.finished,.5)=="RecordMe"&&hit(preview.active,.1)=="RecordSecond"&&
                hit(preview.active,.9)=="PendingInk"&&hit(preview.coming,.5)=="PendingInk"&&
                ThemeEditor.NeedsSaturation("PendingInk",0),"pick all three Record rows on a colored stage");
            var texture=stage.currentFlow.ImageSource;
            var first=stage.currentFlow.Viewport;
            var seams=stage.glimmers.Viewport;
            PartChecks.Must(stage.effects&&stage.effect=="Lava"&&stage.active.Halo!=null&&texture.IsFrozen&&
                stage.glimmers.ImageSource==fissures.Value,"cached lava textures");
            PartChecks.Must(stage.sweep.GradientStops.Take(7).All(stop=>stop.Color.A==0)&&stage.pending.Color.A>0&&
                stage.rim.Offset<stage.pending.Offset,"lava shows its texture up to the fill edge without a bright band");
            stage.Paint(2.35);
            if(SystemParameters.ClientAreaAnimation)PartChecks.Must(stage.currentFlow.Viewport!=first&&
                stage.glimmers.Viewport!=seams,"lava currents move");
            stage.Paint(1.6);stage.PreviewPalette();stage.PreviewPalette(false);
            PartChecks.Must(stage.active==row&&stage.currentFlow.Viewport==first&&stage.glimmers.Viewport==seams,
                "palette preview and seeking keep lava in sync");
            stage.Reset(a,3);
            PartChecks.Must(stage.currentFlow.ImageSource==texture,"lava tile reused");
            var carry=new LyricStage{RecordViewer=true};
            var flowSample=Arrangement.Create(new Project{Duration=12,Lines=new List<Line>{
                new Line(1,5,"Burning brightly"){Marks=new[]{0.0,.5}},new Line(6,9,"Slowly now")}});
            carry.Reset(flowSample,0);carry.Measure(area.Size);carry.Arrange(area);
            carry.Paint(2.99);
            var viewport=carry.litSweep.Viewport;
            carry.Paint(3.01);
            carry.UpdateLayout();
            var halo=carry.active.Halo;
            var glow=VisualTreeHelper.GetDrawing(halo);
            PartChecks.Must(glow!=null&&glow.Bounds.Width>=carry.active.Line.DesiredSize.Width,
                "continuous lava light covers word transition");
            var wordInk=carry.active.Words[0].Foreground as DrawingBrush;
            PartChecks.Must(wordInk!=null&&wordInk.ViewportUnits==BrushMappingMode.Absolute&&
                wordInk.Viewport==viewport,"sung word retains its Lava coordinates");
            PartChecks.Must(!SystemParameters.ClientAreaAnimation||
                Math.Abs(carry.currentFlow.Viewport.X-3.01*.65*.073)<.00001,"continuous slow Lava clock");
            carry.Paint(5.03);
            var exitInk=carry.finished.Words[0].Foreground as DrawingBrush;
            PartChecks.Must(exitInk!=null&&exitInk.IsFrozen&&exitInk.Viewport==viewport,
                "outgoing line keeps the textured fill in place");
            stage.PrepareExport(VideoStyle.Lyrics);stage.Reset(a,3);stage.Paint(1.6);
            PartChecks.Must(!stage.effects&&stage.active.Tops==null,"plain lyrics bypass lava");
        }finally{Preferences.Data.LyricEffect=savedEffect;}
        Console.WriteLine("PASS Lava playback, seek, color picking, palette preview and plain lyrics");
    }
    internal static void CheckCues(){
        var stage=new LyricStage();
        var rests=Arrangement.Create(new Project{Duration=40,Lines=new List<Line>{
            new Line(16.16,21.74,"One"),new Line(22.94,24.74,"Two"),new Line(26.37,27.83,"Three"),new Line(30.41,34.78,"Four")}});
        stage.Reset(rests);stage.Paint(22);
        PartChecks.Must(stage.solo.Count.Text=="","do not count past a brief breath");
        stage.Paint(25);PartChecks.Must(stage.solo.Count.Text=="2","short rest points to the closest word");
        stage.Paint(25.37);PartChecks.Must(stage.solo.Count.Text=="1","one second boundary");
        stage.Paint(26.37);PartChecks.Must(stage.solo.Count.Text=="","hide at entry");
        stage.Paint(28);PartChecks.Must(stage.solo.Count.Text=="3","following rest");
        rests.Assign(3,3,PartRole.Backing);stage.Reset(rests);stage.Paint(25);
        PartChecks.Must(stage.mine.Count.Text=="2"&&stage.second.Count.Text=="6","independent short duet rests");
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
        PartChecks.Must(stage.countSlot.Visibility==Visibility.Visible,"center countdown in duet");
        foreach(bool export in new[]{false,true}){
            var check=new LyricStage{LiveControls=!export};
            if(export)check.PrepareExport();
            check.Reset(song);check.Paint(.2);
            var size=export?new Size(1920,1080):new Size(470,540);
            check.Measure(size);check.Arrange(new Rect(size));check.UpdateLayout();
            var a=check.mine.Count;var b=check.second.Count;
            double x=a.TranslatePoint(new Point(a.ActualWidth,0),check).X;
            double y=b.TranslatePoint(new Point(0,b.ActualHeight),check).Y;
            PartChecks.Must(x<b.TranslatePoint(new Point(),check).X&&y<=check.lyrics.TranslatePoint(new Point(),check).Y+1,"duet counters above lyrics");
            check.Paint(3);check.UpdateLayout();
            PartChecks.Must(Math.Abs(a.TranslatePoint(new Point(a.ActualWidth/2,0),check).X-size.Width/2)<2,"single duet count centered");
        }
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
        PartChecks.Must(stage.solo.Count.Visibility==Visibility.Visible&&stage.solo.Count.Text==InstrumentalDots,"dots before eight seconds");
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
                    song.Height=height;stage.Reset(song,3);stage.Paint(6);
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
    void CheckReturn(double start,double lead=4){
        double reveal=start-lead;
        Paint(reveal);
        var first=active;
        PartChecks.Must(runs[0].Foreground==countInInk&&countInInk.Color==muted&&
            Math.Abs(active.Line.Opacity-.15)<.001,"reveal in dim gray");
        Paint(start-.70*lead);
        double dim=active.Line.Opacity;
        PartChecks.Must(dim<.4,"line stays muted as it settles");
        Paint(start-.5*lead);
        PartChecks.Must(active.Line.Opacity>dim&&active.Line.Opacity<.6,"midpoint of fade");
        Paint(start-.75);
        double mid=active.Line.Opacity;
        PartChecks.Must(mid>dim&&mid<1&&active.CueOpacity==1&&coming.Line.Opacity<mid,"readable cue during fade");
        Paint(start);
        PartChecks.Must(first==active&&active.Line.Opacity==1&&runs[0].Foreground==WordPaint,"full brightness on downbeat");
        Paint(start-.75);
        PartChecks.Must(active.Line.Opacity==mid&&runs[0].Foreground==countInInk,"seek restores fade");
        Paint(start+.15);
        PartChecks.Must(readiness==1&&active.Line.Opacity==1,"no dimming while singing");
    }
    static void CheckInstrumental(){
        foreach(bool live in new[]{true,false})foreach(bool duet in new[]{true,false}){
            var stage=new LyricStage{LiveControls=live};
            var a=Arrangement.Create(new Project{Duration=50,Lines=new List<Line>{
                new Line(15,17,"Opening"),new Line(18,20,"Continuing"),
                new Line(36,39,"Return"),new Line(41,44,"Reply")}});
            if(duet)a.Assign(2,2,PartRole.Backing);
            // A source can join words across a break on one line.
            a.Words[2].Row=a.Words[1].Row;
            stage.Reset(a,3);stage.Paint(0);
            var intro=duet?stage.mine.Count:stage.solo.Count;
            var returning=duet?stage.second.Count:stage.solo.Count;
            PartChecks.Must(intro.Text==InstrumentalDots&&intro.Visibility==Visibility.Visible&&stage.lyrics.Visibility==Visibility.Hidden,"intro dots");
            double opacity=intro.Opacity;
            stage.Paint(.5);PartChecks.Must(intro.Opacity!=opacity,"dots pulse");
            stage.Paint(7);
            PartChecks.Must(intro.Text=="8"&&intro.Opacity==1&&stage.lyrics.Visibility==Visibility.Hidden,"count-in without early opening");
            stage.Paint(13);
            PartChecks.Must(intro.Text=="2"&&stage.lyrics.Visibility==Visibility.Visible&&stage.left==0,"opening at two seconds");
            stage.CheckReturn(15);
            stage.Paint(16);
            PartChecks.Must(intro.Visibility==Visibility.Collapsed&&stage.coming.First==1,"normal preview while singing");
            stage.Paint(17.5);
            PartChecks.Must(stage.left==1&&stage.right==1&&stage.coming==null&&stage.readiness==1&&intro.Visibility==Visibility.Collapsed,"short breath and hidden distant line");
            stage.Paint(20);
            PartChecks.Must(returning.Text==InstrumentalDots&&stage.right==1&&stage.coming==null,"no lyric flash at break");
            stage.Paint(27.999);
            PartChecks.Must(stage.active.Line.Opacity==0&&stage.coming==null&&returning.Text==InstrumentalDots,"no early lyrics");
            stage.Paint(28);
            PartChecks.Must(stage.right==1&&stage.coming==null&&stage.active.Line.Opacity==0&&returning.Text=="8","count before revealing next lyric");
            stage.Paint(31.999);
            PartChecks.Must(stage.right==1&&stage.coming==null&&stage.active.Line.Opacity==0,"hide return through countdown");
            stage.Paint(32);
            PartChecks.Must(stage.left==2&&stage.finished==null&&stage.active.Line.Opacity>0&&returning.Text=="4","long break reveals at four");
            stage.CheckReturn(36);
            stage.Paint(37);
            PartChecks.Must(stage.coming.First==3&&returning.Visibility==Visibility.Collapsed,"duet and solo preview");
            stage.Paint(26);
            PartChecks.Must(returning.Text==InstrumentalDots&&stage.right==1&&stage.coming==null&&stage.active.Line.Opacity==0,"backward seek into break");
            stage.Paint(39.1);
            PartChecks.Must(stage.left==3&&stage.finished.First==2&&stage.readiness<.01&&intro.Text=="2","short rest dims during normal handoff");
            foreach(double gap in new[]{1.75,2.0,2.8,3.1}){
                double entry=39+gap;
                a.Words[3].Start=entry;
                stage.Reset(a,3);stage.Paint(38.99);
                var preview=stage.coming;
                double brightness=preview.Line.Opacity;
                stage.Paint(39);
                PartChecks.Must(stage.active==preview&&brightness==stage.active.Line.Opacity&&brightness<.36,"no flash on a short rest");
                for(int frame=1;frame<=60;frame++){
                    stage.Paint(39+gap*frame/60);
                    double next=stage.active.Line.Opacity;
                    PartChecks.Must(next>=brightness&&next-brightness<.06,"smooth ramp across short rests");
                    brightness=next;
                }
                PartChecks.Must(brightness==1&&stage.runs[0].Foreground==stage.WordPaint,"short rest on cue");
            }
            var shortBreak=Arrangement.Create(new Project{Duration=70,Lines=new List<Line>{
                new Line(49.48,51.27,"End"),new Line(57.72,60.42,"Return"),new Line(60.42,64.57,"Next")}});
            if(duet)shortBreak.Assign(1,1,PartRole.Backing);
            stage.Reset(shortBreak,3);stage.Paint(50);
            PartChecks.Must(stage.coming==null,"next verse not previewed across a six-second break");
            stage.Paint(55.71);
            PartChecks.Must(stage.active.Line.Opacity==0&&stage.coming==null&&returning.Text=="3","short instrumental stays clear");
            stage.Paint(55.72);
            PartChecks.Must(stage.left==1&&returning.Text=="2"&&stage.coming.First==2,"short instrumental restart");
            stage.CheckReturn(57.72,2);
            stage.Paint(54);
            PartChecks.Must(stage.right==0&&stage.active.Line.Opacity==0&&stage.coming==null,"seek into short instrumental");
        }
        Console.WriteLine("PASS gray count-in and fade, short and long breaks, mixed-source rows, duet and solo seeking");
    }
    internal static void CheckSingerColors(StudioColors.Look look){
        var song=Arrangement.Create(new Project{Duration=10,Lines=new List<Line>{
            new Line(1,3,"First"),new Line(4,6,"Second")}});
        song.Assign(1,1,PartRole.Backing);
        var stage=new LyricStage();
        for(int style=0;style<=4;style++){
            song.Color=style;
            stage.Reset(song,3);
            var first=stage.myInk.Color;var other=stage.secondInk.Color;
            string label=look.Item.Name+" / "+style;
            if(style==0||look.Colors["Panel"].R<=145)
                PartChecks.Must(first==look.Colors["RecordMe"]&&other==look.Colors["RecordSecond"],"scheme inks "+label);
            else PartChecks.Must(first.R>=153&&first.G>=153&&first.B>=153&&other.R>=153&&other.G>=153&&other.B>=153,"light tints "+label);
            PartChecks.Must(first!=other&&stage.mine.Foreground==stage.myInk&&stage.second.Foreground==stage.secondInk&&
                stage.mine.Count.Foreground==stage.myInk&&stage.second.Count.Foreground==stage.secondInk,"duet cues "+label);
            stage.Paint(2);PartChecks.Must(stage.sung.Color==first,"Me fill "+label);
            stage.Paint(5);PartChecks.Must(stage.sung.Color==other&&stage.finished.Words[0].Foreground==stage.mineLit,"Second singer fill "+label);
        }
    }
    static void CheckDuetLyrics(){
        foreach(bool live in new[]{false,true}){
            var stage=new LyricStage{LiveControls=live};
            var song=Arrangement.Create(new Project{Duration=44,Lines=new List<Line>{
                new Line(1,12,"HiddenOpening"),new Line(12,15,"Mine HiddenReply Again"),
                new Line(15,29,"HiddenVerse"),new Line(29,32,"שלום"),new Line(33,36,"HiddenEnd")}});
            foreach(int i in new[]{0,2,4,6})song.Assign(i,i,PartRole.Backing);
            stage.Reset(song);
            foreach(int mode in new[]{0,3,1,5,2,4,0}){
                stage.SetMode(mode);stage.Paint(2);
                if(mode==3||mode==5){
                    PartChecks.Must(stage.active.Words[0].Text=="HiddenOpening"&&stage.coming.Words[1].Text=="HiddenReply","both parts when second singer muted");
                    continue;
                }
                PartChecks.Must(stage.second.Opacity==1&&stage.lyrics.Visibility==Visibility.Hidden,"audible second singer opening cue");
                stage.Paint(4);
                PartChecks.Must(stage.mine.Count.Text=="8"&&stage.active.Words[0].Text=="Mine"&&stage.coming.Words[0].Text=="Again","split a shared row around a reply");
                foreach(double t in new[]{12.5,13.5,14.5,18,21,24.99,25,27,29.5,34,13.5,2}){
                    stage.Paint(t);
                    PartChecks.Must(!stage.lyrics.Children.OfType<TextBlock>().SelectMany(line=>line.Inlines.OfType<System.Windows.Documents.Run>()).Any(run=>run.Text.Contains("Hidden")),"no second words in history, current or preview");
                    if(t==18)PartChecks.Must(stage.second.Opacity==1&&stage.mine.Count.Text==""&&stage.coming==null,"singing is not an instrumental");
                    if(t==21||t==24.99)PartChecks.Must(stage.active.Line.Opacity==0&&stage.second.Opacity==1,"no early return over audible singer");
                    if(t==25)PartChecks.Must(stage.active.Words[0].Text=="שלום"&&stage.mine.Count.Text=="4"&&stage.active.Line.Opacity==.15,"my return starts faint at four");
                    if(t==27)PartChecks.Must(Math.Abs(stage.active.Line.Opacity-.575)<.001&&stage.second.Opacity==1,"gradual duet return");
                    if(t==29.5)PartChecks.Must(stage.sweep.StartPoint.X==1&&stage.coming==null,"my RTL fill and no second singer outro");
                }
                stage.SetScale(110);stage.ThemeChanged();stage.Paint(13.5);
                PartChecks.Must(stage.active.Words[0].Text=="Again"&&stage.finished.Words[0].Text=="Mine","preserve split when restyling");
            }
            PartChecks.Must(!song.Words[3].BreakBefore&&song.Words.Length==7,"editor and timings intact");
            song.Assign(0,6,PartRole.Backing);stage.Reset(song);stage.Paint(2);
            PartChecks.Must(stage.active.Words[0].Text=="HiddenOpening","single role remains readable");
        }
        Console.WriteLine("PASS duet lyric filtering, six mixes, shared rows, cues, seeking, style and solo");
    }
    static ReferenceSound CheckVocalCue(){
        var json=Singlight.Studio.Json();
        PartChecks.Must(new Preferences().VocalCueBeta&&json.Deserialize<Preferences>("{}").VocalCueBeta,"vocal cue on by default for new and older settings");
        var shake=json.Deserialize<Preferences>("{\"RecordTravelPercent\":149,\"VocalShakeRatePercent\":140}");
        PartChecks.Must(shake.ShakeAmountPercent==100&&shake.ShakeRatePercent==100&&shake.EarthquakePercent==60,"older settings preserve shake");
        shake.ShakeAmountPercent=0;shake.ShakeRatePercent=65;shake.EarthquakePercent=31;
        shake=json.Deserialize<Preferences>(json.Serialize(shake));
        PartChecks.Must(shake.ShakeAmountPercent==0&&shake.ShakeRatePercent==65&&shake.EarthquakePercent==31,"shake settings survive reload");
        var disabled=json.Deserialize<Preferences>("{\"VocalCueBeta\":false}");
        PartChecks.Must(!disabled.VocalCueBeta&&!json.Deserialize<Preferences>(json.Serialize(disabled)).VocalCueBeta,"saved vocal cue opt-out survives reload");
        int rate=Audio.Rate;
        var data=new float[rate*2*6];
        for(int i=rate;i<rate*5;i++){
            double t=i/(double)rate;
            double wave=Math.Sin(2*Math.PI*(t<4?180:2400)*t);
            data[i*2]=data[i*2+1]=(float)(wave*(t<2?.024:t<3?.09:.15));
        }
        data[rate]=data[rate+1]=1;
        var guide=new ReferenceSound(new PartAudio{Music=new float[data.Length],Lead=data,Backing=new float[data.Length]},CancellationToken.None);
        double soft=guide.VocalIntensity(1.5),strong=guide.VocalIntensity(4.5);
        PartChecks.Must(soft<-.75&&strong>.75&&guide.VocalIntensity(3.5)<strong-.3,"delivery uses both level and presence");
        PartChecks.Must(guide.VocalIntensity(.5)==0&&guide.VocalIntensity(5.5)==0&&guide.VocalIntensity(-1)==0&&guide.VocalIntensity(6)==0,"rests and short clicks have no delivery cue");
        PartChecks.Must(guide.VocalIntensity(1.5)==soft&&Math.Abs(guide.VocalIntensity(3.999)-guide.VocalIntensity(4.001))<.05,"seekable smoothed delivery");
        PartChecks.Must(guide.VocalTexture(.5)==0&&guide.VocalTexture(1.5)==0&&guide.VocalTexture(4.5)<.05,"clean bright sustained note and clicks do not trigger chaos");
        for(int i=1;i<180;i++)PartChecks.Must(Math.Abs(guide.VocalTexture(i/30.0)-guide.VocalTexture((i-1)/30.0))<.15,"continuous strands across video frames");
        return guide;
    }
    static ReferenceSound CheckQuietRasp(){
        // Matched quiet vowels under the same loud reference. Only the
        // second one has sustained irregular upper partials.
        int rate=Audio.Rate;
        var data=new float[rate*2*6];
        var rand=new Random(63);
        double phase=0;
        for(int i=0;i<data.Length/2;i++){
            double t=i/(double)rate;
            bool rasp=(t>=2&&t<3)||(t>=3.99&&t<4.01);
            phase+=2*Math.PI*(1800+(rasp?(rand.NextDouble()-.5)*5300:0))/rate;
            double vowel=.43*Math.Sin(2*Math.PI*200*t)+.90*Math.Sin(phase);
            double sample=t<1||t>=5?.16*Math.Sin(2*Math.PI*200*t):.048*vowel;
            data[i*2]=data[i*2+1]=(float)sample;
        }
        var guide=new ReferenceSound(new PartAudio{Music=new float[data.Length],Lead=data,Backing=new float[data.Length]},CancellationToken.None);
        PartChecks.Must(guide.VocalTexture(1.5)<.1&&guide.VocalTexture(2.5)>.80&&guide.VocalTexture(4)<.1,"quiet rasp, clean sustain and short consonant");
        double middle=guide.VocalTexture(2);
        PartChecks.Must(middle>.12&&middle<guide.VocalTexture(2.5)&&guide.VocalTexture(2)==middle,"partial texture is reproducible on seek");
        for(int i=1;i<180;i++)PartChecks.Must(Math.Abs(guide.VocalTexture(i/30.0)-guide.VocalTexture((i-1)/30.0))<.065,"sustained rasp eases into and out of view");
        // A rasp resolves briefly into a strong, pitched vowel, then releases.
        for(int i=3*rate;i<6*rate;i++){
            double t=i/(double)rate;
            float v=t<3.52?(float)(.26*Math.Sin(2*Math.PI*1800*t)):0;
            data[2*i]=data[2*i+1]=v;
        }
        var held=new ReferenceSound(new PartAudio{Music=new float[data.Length],Lead=data,Backing=new float[data.Length]},CancellationToken.None);
        PartChecks.Must(held.VocalTexture(3.36)>.62&&held.VocalTexture(4.3)<.06,"distortion bridges a pitched vowel, then releases");
        return guide;
    }
    static void CheckCleanAccents(){
        // A clean singer can hit the same bright accent every two seconds.
        // That should affect bounce height without repeatedly going chaotic.
        int rate=Audio.Rate;
        var data=new float[rate*2*7];
        for(int i=0;i<rate*7;i++){
            double t=i/(double)rate;
            bool accent=t%2>=1&&t%2<1.28;
            data[i*2]=data[i*2+1]=(float)((accent?.16:.08)*Math.Sin(2*Math.PI*(accent?1800:200)*t));
        }
        var guide=new ReferenceSound(new PartAudio{Music=new float[data.Length],Lead=data,Backing=new float[data.Length]},CancellationToken.None);
        PartChecks.Must(guide.VocalIntensity(1.14)>.5,"bright accent drives bounce");
        for(int frame=1;frame<210;frame++){
            double t=frame/30.0,amount=guide.VocalTexture(t);
            PartChecks.Must(amount<.05&&Math.Abs(amount-guide.VocalTexture(t-1.0/30))<.04,"clean accents stay subtle");
        }
        // Same level throughout. Four seconds of a rich, bright vowel
        // should lift the cue, while the darker sustained notes stay still.
        for(int i=0;i<rate*7;i++){
            double t=i/(double)rate,p=2*Math.PI*420*t;
            double v=t>=2&&t<6?.6*Math.Sin(p)+.8*Math.Sin(5*p):Math.Sin(p);
            data[i*2]=data[i*2+1]=(float)(.12*v);
        }
        guide=new ReferenceSound(new PartAudio{Music=new float[data.Length],Lead=data,Backing=new float[data.Length]},CancellationToken.None);
        PartChecks.Must(guide.VocalTexture(1)<.05&&guide.VocalTexture(4)>.55&&guide.VocalTexture(6.8)<.05,"clean belt with quiet edges");
    }
    static void CheckCueTremor(){
        double peak=0;
        const double radius=1.11; // Small cue at 60 percent
        for(int frame=0;frame<60;frame++){
            double t=frame/60.0;
            var strong=CueLight.Tremor(t,.9,.57,.8,radius);
            peak=Math.Max(peak,Math.Abs(strong.X));
            PartChecks.Must(strong==CueLight.Tremor(t,.9,.57,.8,radius)&&
                Math.Abs(strong.X)<=1.31*radius&&Math.Abs(strong.Y)<radius,"bounded repeatable vibration");
            PartChecks.Must(CueLight.Tremor(t,1,.96,0,radius).Length==0&&
                CueLight.Tremor(t,1,.11,1,radius).Length==0&&
                CueLight.Tremor(t,.05,.50,1,radius).Length<=strong.Length,"steady landings and clean notes");
            PartChecks.Must(CueLight.Tremor(t,-.6,.96,.8,radius)==CueLight.Tremor(t,1,.96,.8,radius),"quiet heavy rasp retains tremor");
        }
        PartChecks.Must(peak>radius,"small cue visibly vibrates on powerful rough notes");
    }
    static void CheckShakePhase(Matrix transform,double time){
        var direction=CueLight.Tremor(time,1,1,1,1);
        var actual=new Vector(transform.OffsetX,transform.OffsetY);
        PartChecks.Must(Vector.Multiply(actual,direction)>0&&Math.Abs(Vector.CrossProduct(actual,direction))<1e-9,"shake follows its expected clock");
    }
    static void CheckWordTremor(ReferenceSound guide){
        bool old=Preferences.Data.VocalCueBeta;
        int movement=Preferences.Data.ShakeAmountPercent,speed=Preferences.Data.ShakeRatePercent;
        try{
            Preferences.Data.VocalCueBeta=true;
            Preferences.Data.ShakeAmountPercent=Preferences.Data.ShakeRatePercent=100;
            PartChecks.Must(Math.Abs(DefaultShakeAmount-1.49)<1e-10,"default reproduces selected shake travel");
            var normal=CueLight.Tremor(.25,1,1,1,1);
            double phase=2.19765*.25*(1.19*1.40);
            PartChecks.Must(Math.Abs(normal.X-1.30*(.76*Math.Sin(51*phase)+.24*Math.Sin(76*phase)))<1e-10,"default reproduces the selected shake speed");
            Preferences.Data.ShakeRatePercent=50;
            PartChecks.Must(CueLight.Tremor(.5,1,1,1,1)==normal,"half speed doubles the shake period");
            Preferences.Data.ShakeRatePercent=100;
            var size=new Size(1440,810);
            foreach(bool movie in new[]{false,true})
            foreach(var text in new[]{"First light fades","אחת שתיים שלוש"}){
                var score=Arrangement.Create(new Project{Duration=6,Lines=new List<Line>{new Line(1,4,text)}});
                var stage=new LyricStage{VocalGuide=guide,RecordViewer=!movie,LiveControls=movie};
                if(movie)stage.PrepareExport();
                stage.Reset(score,0);stage.Measure(size);stage.Arrange(new Rect(size));
                bool photo=text.StartsWith("First");
                stage.cover.ShowPicture=photo;
                if(photo)stage.cover.SetPicture(new ImageBrush(new DrawingImage(new GeometryDrawing(Brushes.Coral,null,new RectangleGeometry(new Rect(0,0,20,20))))));
                bool moved=false;
                for(int frame=66;frame<84;frame++){
                    stage.Paint(frame/30.0);stage.UpdateLayout();
                    var row=stage.active;
                    var art=stage.cover.RenderTransform.Value;
                    bool wordMoving=false;
                    for(int j=0;j<row.Words.Length;j++){
                        var effects=row.Words[j].TextEffects;
                        if(effects==null||effects.Count==0)continue;
                        var m=effects[0].Transform.Value;
                        PartChecks.Must(row.First+j==stage.inkWord&&Math.Abs(m.OffsetX)<1.103&&Math.Abs(m.OffsetY)<.607,"only the sung word vibrates within the travel limit");
                        wordMoving|=!m.IsIdentity;
                        if(!m.IsIdentity){
                            CheckShakePhase(m,frame/30.0);
                            CheckShakePhase(art,frame/30.0*.60);
                            double zoom=(row.Line.TranslatePoint(new Point(0,1),stage)-row.Line.TranslatePoint(new Point(),stage)).Length;
                            double wordWave=CueLight.Tremor(frame/30.0,1,1,1,1).Length;
                            double coverWave=CueLight.Tremor(frame/30.0*.60,1,1,1,1).Length;
                            double travel=new Vector(m.OffsetX,m.OffsetY).Length*zoom/wordWave;
                            double coverTravel=new Vector(art.OffsetX,art.OffsetY).Length/coverWave;
                            PartChecks.Must(Math.Abs(coverTravel-.60*travel)<1e-7,"artwork has 60% of word travel on screen");
                        }
                    }
                    PartChecks.Must(wordMoving==!art.IsIdentity,"artwork follows vocal attacks and releases");
                    if(wordMoving&&!moved){
                        var sung=row.Words[stage.inkWord-row.First];
                        var original=sung.TextEffects[0].Transform.Value;
                        Preferences.Data.ShakeAmountPercent=50;stage.RefreshShake();
                        var half=stage.cover.RenderTransform.Value;
                        var halfWord=sung.TextEffects[0].Transform.Value;
                        PartChecks.Must(half.OffsetX==art.OffsetX*.5&&half.OffsetY==art.OffsetY*.5&&halfWord.OffsetX==original.OffsetX*.5&&halfWord.OffsetY==original.OffsetY*.5,"movement scales the word and artwork together");
                        Preferences.Data.ShakeAmountPercent=0;stage.RefreshShake();
                        PartChecks.Must(stage.cover.RenderTransform.Value.IsIdentity&&row.Words.All(w=>w.TextEffects==null||w.TextEffects.Count==0),"zero movement stops both layers");
                        Preferences.Data.ShakeAmountPercent=100;
                        Preferences.Data.ShakeRatePercent=65;stage.RefreshShake();
                        var slow=stage.cover.RenderTransform.Value;
                        var word=row.Words[stage.inkWord-row.First].TextEffects[0].Transform.Value;
                        PartChecks.Must(slow!=art,"custom speed changes artwork vibration at 60% of word speed");
                        CheckShakePhase(word,frame/30.0);
                        CheckShakePhase(slow,frame/30.0*.60);
                        Preferences.Data.ShakeRatePercent=100;stage.RefreshShake();
                        PartChecks.Must(stage.cover.RenderTransform.Value==art,"default shake is repeatable at same time");
                    }
                    moved|=wordMoving;
                }
                PartChecks.Must(moved==SystemParameters.ClientAreaAnimation,"word follows vocal tremor and reduced motion");
                stage.Paint(1.4);stage.UpdateLayout();
                PartChecks.Must(stage.cover.RenderTransform.Value.IsIdentity,"artwork settles on a clean note");
                PartChecks.Must(stage.active.Words.All(w=>w.TextEffects==null||w.TextEffects.Count==0),"word settles on seek to a clean vocal");
                stage.Paint(2.43);stage.UpdateLayout();
                Preferences.Data.VocalCueBeta=false;stage.RefreshCueBall();
                PartChecks.Must(stage.cover.RenderTransform.Value.IsIdentity,"artwork settles when vocal cues are disabled");
                PartChecks.Must(stage.active.Words.All(w=>w.TextEffects==null||w.TextEffects.Count==0),"disabling vocal cues also stops word movement");
                Preferences.Data.VocalCueBeta=true;
            }
        }finally{
            Preferences.Data.VocalCueBeta=old;
            Preferences.Data.ShakeAmountPercent=movement;Preferences.Data.ShakeRatePercent=speed;
        }
    }
    static void CheckCueLight(){
        CheckCueTremor();
        CheckCleanAccents();
        CheckWordTremor(CheckQuietRasp());
        CheckVocalCue();
        var stage=new LyricStage();
        var song=Arrangement.Create(new Project{Duration=30,Lines=new List<Line>{
            new Line(7,10,"First light"),new Line(16,19,"שָׁלוֹם עוֹלָם"),
            new Line(19,23,"And back to the empty street where we danced under the stars")}});
        song.Assign(2,3,PartRole.Backing);
        foreach(bool live in new[]{false,true}){
            stage.LiveControls=live;
            stage.Reset(song,3);
            var size=new Size(980,670);
            foreach(double t in new[]{7.2,16.2,22.4,13.0,16.2,7.2}){
                stage.Paint(t);stage.Measure(size);stage.Arrange(new Rect(size));stage.UpdateLayout();
                int i=song.At(t);Rect a,b;
                if(t==13){
                    PartChecks.Must(stage.coming==null&&stage.active.Line.Opacity==0,"cue hidden on rest");
                }else if(i<4){
                    PartChecks.Must(stage.lightCue.Target(i,out a),"word position");
                    PartChecks.Must(stage.lightCue.Target(i+1,out b)&&(i==0?a.Right<b.Left:a.Left>b.Right),"ball follows reading direction");
                    var hit=stage.lightCue.Aim(stage.active,i,a,song.Words[i].Start,i!=0);
                    PartChecks.Must(stage.active.Tops!=null&&stage.active.Tops.Outline!=null&&stage.active.Tops.Outline.IsFrozen&&a.Contains(hit)&&hit.Y>a.Top+.075*a.Height,"contact on a letter");
                    var landing=stage.lightCue.Aim(stage.active,i,a,song.Words[i].Start+.64,i!=0);
                    PartChecks.Must(a.Contains(landing)&&(i==0?landing.X>hit.X:landing.X<hit.X),"bounces land on the glyph at the fill edge");
                    var held=new PartWord{Start=0,End=1.44};
                    PartChecks.Must(CueLight.WordBounce(held,.24,false,false)>.8&&CueLight.WordBounce(held,.72,false,false)>.8&&
                        CueLight.WordBounce(held,1.2,false,false)>.8&&CueLight.WordBounce(held,1.4,false,false)>0&&
                        CueLight.WordBounce(held,1.2,true,true)>0&&CueLight.WordBounce(held,1.41,true,true)>0,"bounce through held notes until departure");
                    PartChecks.Must(stage.active.Tops.RenderTransform==stage.active.Line.RenderTransform,"outline tracks text");
                    PartChecks.Must(stage.active.Line.Effect==null&&stage.lightCue.Effect==null,"no exterior halo");
                    PartChecks.Must(stage.glint.Color!=stage.sung.Color&&stage.trail.Color.A==0&&stage.underlay.Brush==stage.Lit(song.Words[i].Role),"glowing fill");
                    PartChecks.Must(stage.core.Color==stage.glint.Color&&stage.core.Color!=stage.pending.Color&&
                        stage.glint.Offset<=stage.core.Offset&&stage.core.Offset<=stage.sung.Offset,"bright band inside run");
                }else{
                    PartChecks.Must(stage.lightCue.Target(stage.left,out a),"first wrap word");
                    PartChecks.Must(stage.lightCue.Target(stage.right,out b)&&b.Top>a.Bottom+4,"space for cue on wrap");
                    var hit=stage.lightCue.Aim(stage.active,stage.right,b,song.Words[stage.right].Start,false);
                    PartChecks.Must(b.Contains(hit)&&hit.Y>b.Top,"contact on wrapped line");
                }
            }
            // No cue should enter the following row while this one is filling.
            int next=4;
            double start=song.Words[next].Start;
            stage.Paint(start-.001);stage.Measure(size);stage.Arrange(new Rect(size));stage.UpdateLayout();
            Rect preview=Rect.Empty;
            PartChecks.Must(stage.right==next-1&&stage.coming.First==next&&stage.inkWord==next-1&&
                stage.lightCue.Target(next,out preview)&&stage.runs.Last().Foreground==stage.WordPaint,"hold cue on current word until handoff");
            stage.Paint(start);stage.UpdateLayout();
            Rect landed;
            PartChecks.Must(stage.inkWord==next&&stage.lightCue.Target(next,out landed)&&Math.Abs(landed.Left-preview.Left)<.01&&
                Math.Abs(landed.Top-preview.Top)<.01,"landed cue follows handoff");
            foreach(int index in new[]{0,1,2,3,4,5}){
                var w=song.Words[index];
                for(int frame=0;frame<28;frame++){
                    double sec=w.Start+(w.End-w.Start)*frame/28;
                    stage.Paint(sec);stage.UpdateLayout();
                    Rect box;
                    PartChecks.Must(stage.lightCue.Target(index,out box),"cue bounds");
                    bool rtl=stage.sweep.StartPoint.X==1;
                    double mid=(stage.glint.Offset+stage.core.Offset)*.5;
                    if(frame==14){
                        double edge=(stage.rim.Offset-stage.sung.Offset)*box.Width;
                        PartChecks.Must(Math.Abs(edge-Math.Min(box.Width*.0125,box.Height*.005))<.001,"thin fill edge at word midpoint");
                    }
                    var ball=stage.lightCue.Aim(stage.active,index,box,stage.inkTime,rtl);
                    PartChecks.Must(stage.inkWord==index&&Math.Abs(ball.X-(rtl?box.Right-mid*box.Width:box.Left+mid*box.Width))<.0001,"cue aligned with shine");
                }
            }
            stage.Paint(song.Words[0].End-.001);stage.UpdateLayout();
            stage.Paint(song.Words[1].Start);stage.UpdateLayout();
            var drawn=System.Windows.Media.VisualTreeHelper.GetDrawing(stage.lightCue);
            PartChecks.Must(drawn!=null&&!drawn.Bounds.IsEmpty,"visible cue on exact word handoff");
            var hold=new PartWord{Start=1,End=4};
            var bounds=new Rect(10,15,100,30);
            double last=CueLight.WordX(hold,bounds,1,false);
            for(int f=1;f<=180;f++){
                double t=1+f/60.0;
                double x=CueLight.WordX(hold,bounds,t,false);
                PartChecks.Must(x>last&&x-last<.65&&x<=bounds.Right,"continuous hold at frame "+f);
                PartChecks.Must(Math.Abs(x+CueLight.WordX(hold,bounds,t,true)-120)<.001,"mirrored hold");
                last=x;
            }
            PartChecks.Must(last>93&&CueLight.WordX(hold,bounds,.945,false)<27,"held word crosses most of the letters");
            PartChecks.Must(CueLight.WordX(new PartWord{Start=1,End=1.3},bounds,1.15,false)>59.99,"short notes follow the same sweep");
            PartChecks.Must(CueLight.Bounce(.001)<.00002&&CueLight.Bounce(.5)==1&&CueLight.Bounce(.999)<.00002,"gentle launch and landing");
            stage.Paint(7.4);var flow=stage.currentFlow.Viewport;var specks=stage.glimmers.Viewport;
            PartChecks.Must(stage.core.Offset<stage.sung.Offset&&stage.sung.Offset<stage.rim.Offset&&
                stage.rim.Offset<stage.pending.Offset&&stage.rim.Color==stage.sung.Color&&
                stage.rim.Color.R<85&&stage.rim.Color.G<85&&stage.rim.Color.B<85,"dark narrow rim after moving highlight");
            stage.Paint(7.7);
            if(SystemParameters.ClientAreaAnimation)
                PartChecks.Must(flow!=stage.currentFlow.Viewport&&specks!=stage.glimmers.Viewport,"moving liquid and fine highlights");
            stage.Paint(7.4);
            PartChecks.Must(flow==stage.currentFlow.Viewport&&specks==stage.glimmers.Viewport,"seek restores luminous texture");
            var ink=stage.mineGlass;
            stage.LightBand(0);double soft=ink.GradientStops[3].Offset-ink.GradientStops[1].Offset;
            stage.LightBand(1);
            PartChecks.Must(ink.GradientStops[3].Offset-ink.GradientStops[1].Offset>soft*1.5,"strong chorus widens inner light");
            var plain=song.Copy();var oldStyle=Preferences.Data.LyricEffect;
            try{Preferences.Data.LyricEffect="Simple";stage.Reset(plain,3);stage.Paint(7.2);}
            finally{Preferences.Data.LyricEffect=oldStyle;}
            PartChecks.Must(stage.glint.Color==stage.sung.Color,"plain fill without glow");
            // With no sparkle or trail the overlay bounds are exactly the ball.
            stage.UpdateLayout();
            double saved=Preferences.Data.CueBallPercent;
            try{
                Rect normal=Rect.Empty;
                foreach(double percent in new[]{100,50,74.5,75,75.5,150,100}){
                    Preferences.Data.CueBallPercent=percent;
                    stage.RefreshCueBall();stage.UpdateLayout();
                    var cue=VisualTreeHelper.GetDrawing(stage.lightCue).Bounds;
                    if(normal.IsEmpty)normal=cue;
                    PartChecks.Must(cue.Width>0&&Math.Abs(cue.Width-normal.Width*percent*.01)<.001,"live cue diameter");
                    PartChecks.Must(Math.Abs(cue.Left+cue.Right-normal.Left-normal.Right)<.001,"size keeps cue on fill");
                }
            }finally{Preferences.Data.CueBallPercent=saved;}
        }
        Console.WriteLine("PASS thin fill edge, adjustable synchronized ball, outlined lyrics, sustained bounces, soft landing, timed liquid fill, RTL, wraps, breaks, seeks and glow setting");
    }
    static void CheckFillStyles(){
        var prefs=Preferences.Data;
        string previousStyle=prefs.LyricEffect;
        bool hidden=prefs.HideCueBall;
        try{
            var song=Arrangement.Create(new Project{Duration=12,Lines=new List<Line>{
                new Line(0,4,"Glow through the night"),new Line(4,8,"לילה בהיר")}});
            var stage=new LyricStage();
            foreach(string style in FillStyles)foreach(bool off in new[]{true,false}){
                prefs.LyricEffect=style;prefs.HideCueBall=off;
                stage.Reset(song,3);stage.Paint(3.2);
                var size=new Size(980,670);stage.Measure(size);stage.Arrange(new Rect(size));stage.UpdateLayout();
                PartChecks.Must(stage.showBall!=off&&stage.effects==(style!="Simple"),"independent cue and effect");
                var layer=stage.active.Tops;
                if(style=="Simple")PartChecks.Must(off?layer==null:layer.Outline==null,"skip plain effects");
                else{
                    int outline=stage.lyrics.Children.IndexOf(layer);
                    PartChecks.Must(layer.Outline.IsFrozen&&stage.mineDone.IsFrozen,"static outline and history");
                    PartChecks.Must(outline>=0&&outline<stage.lyrics.Children.IndexOf(stage.active.Line),
                        "outline behind glyphs at fractional scale");
                }
                if(style=="Starlight")PartChecks.Must(layer.Gems.Any(g=>g.X>0),"stars anchored to letters");
                stage.Paint(3.45);stage.UpdateLayout();
                PartChecks.Must(layer==stage.active.Tops,"steady row uses one overlay");
                stage.Paint(5);stage.UpdateLayout();
                PartChecks.Must(layer==stage.finished.Tops,"overlay reused after scrolling");
                if(stage.effects)PartChecks.Must(stage.lyrics.Children.IndexOf(stage.active.Tops)<
                    stage.lyrics.Children.IndexOf(stage.active.Line),"incoming text over outline");
            }
        }finally{prefs.LyricEffect=previousStyle;prefs.HideCueBall=hidden;}
        Console.WriteLine("PASS all lyric effects, cached outlines and independent cue ball");
    }
    internal static void CheckBackgrounds(){
        var budget=new PreviewBudget(0);
        for(int i=0;i<120;i++)budget.Observe(i==15?.11:1.0/60);
        PartChecks.Must(budget.Level==0,"single pause must not lower preview quality");
        for(int i=0;i<65;i++)budget.Observe(.05);
        PartChecks.Must(budget.Level==2,"sustained slow preview");
        budget.Restart();int due=0;
        for(int i=0;i<120;i++)if(budget.SceneDue(2+i/60.0))due++;
        PartChecks.Must(due==48&&budget.SceneDue(.1),"decoration cadence and backward seek");
        for(int i=0;i<150;i++)budget.Observe(1.0/60);
        PartChecks.Must(budget.Level==2,"no rapid resolution changes");
        for(int i=0;i<1100;i++)budget.Observe(1.0/60);
        PartChecks.Must(budget.Level==0,"sustained recovery");
        var weak=new PreviewBudget(2);
        for(int i=0;i<1100;i++)weak.Observe(1.0/60);
        PartChecks.Must(weak.Level==2,"software preview stays bounded");
        Console.WriteLine("PASS adaptive preview, transient stalls, recovery, scene cadence and seek");
        var size=new Size(460,310);
        var layer=new MusicBackdrop();
        var music=new RecordSpectrum();
        var sky=new LinearGradientBrush();
        var colors=new[]{Colors.MidnightBlue,Colors.Black,Colors.Indigo};
        Func<double,int[]> draw=seconds=>{
            layer.Update(seconds,music,sky);
            layer.Measure(size);layer.Arrange(new Rect(size));layer.UpdateLayout();
            var bmp=new RenderTargetBitmap(460,310,96,96,PixelFormats.Pbgra32);
            bmp.Render(layer);
            var data=new int[460*310];bmp.CopyPixels(data,460*4,0);return data;
        };
        PartChecks.Must(MusicBackdrop.Parse("Off")==0&&MusicBackdrop.Parse(null)==0&&
            MusicBackdrop.Parse("Silk Waves|Starfield|Silk Waves|unknown")==3,"load mixed and legacy backgrounds");
        PartChecks.Must(MusicBackdrop.Parse("Pulse Bars")==32&&ConcertScene.Index("Neon Road")==1&&
            ConcertScene.Index("unknown")==0,"existing background flags stay stable");
        foreach(string style in MusicBackdrop.Styles.Concat(new[]{"Silk Waves|Starfield","Northern Lights|Fireflies|Echo Rings",
                string.Join("|",MusicBackdrop.Styles.Skip(1)),"Off"})){
            sky.GradientStops.Clear();
            for(int i=0;i<3;i++)sky.GradientStops.Add(new GradientStop(colors[i],.5*i));
            layer.Configure(style,Colors.Aquamarine,Colors.Orange,false,sky);
            layer.CenterOn(94,55);
            music.Clear();
            if(style=="Off"){
                PartChecks.Must(layer.Visibility==Visibility.Collapsed,"hide background only");continue;
            }
            int[] quiet=draw(1);
            music.Intensity=music.Impact=music.Onset=music.Air=1;
            int[] hit=draw(1.05);
            PartChecks.Must(!quiet.SequenceEqual(hit)&&sky.GradientStops[0].Color!=colors[0],"music changes "+style);
            PartChecks.Must(hit.SequenceEqual(draw(1.05)),"freeze "+style+" on pause");
            music.Clear();draw(5);
            PartChecks.Must(quiet.SequenceEqual(draw(1)),"seek resets "+style);
        }
        for(int index=1;index<ConcertScene.Names.Length;index++){
            layer.Configure("Off",Colors.Aquamarine,Colors.Orange,false,sky,false,index);
            music.Clear();
            int[] first=draw(1);
            PartChecks.Must(!first.SequenceEqual(draw(1.6)),"moving "+ConcertScene.Names[index]);
            PartChecks.Must(first.SequenceEqual(draw(1))&&first.SequenceEqual(draw(1)),"scene seek and pause");
            foreach(string name in new[]{"Running Road","Shooting Stars","Running Road|Shooting Stars"}){
                layer.Configure(name,Colors.Aquamarine,Colors.Orange,false,sky,false,index);
                var withLayer=draw(1);
                PartChecks.Must(!first.SequenceEqual(withLayer)&&withLayer.SequenceEqual(draw(1)),name+" on "+ConcertScene.Names[index]);
            }
            layer.Configure("Off",Colors.Aquamarine,Colors.Orange,false,sky,false,index);
            PartChecks.Must(first.SequenceEqual(draw(1)),"clear layers while paused");
        }
        Console.WriteLine("PASS background response, pause, seek and Off");
        var prefs=Preferences.Data;
        string before=prefs.Appearance;
        bool oldCue=prefs.VocalCueBeta,oldHide=prefs.HideCueBall;
        int oldMove=prefs.ShakeAmountPercent,oldQuake=prefs.EarthquakePercent;
        var disabled=prefs.DisabledShows;
        bool artwork=prefs.SceneArtwork;
        try{
            var themeFonts=new Preferences{Appearance="Dark Red"};
            PartChecks.Must(themeFonts.ActiveLyricFont=="Grenze Gotisch","Gothic default for Hellscape");
            themeFonts.LyricFont="Rubik";
            PartChecks.Must(themeFonts.ActiveLyricFont=="Rubik","preserve chosen lyric font");
            themeFonts.ActiveLyricFont="";themeFonts.SetThemeShow(false);
            PartChecks.Must(themeFonts.ActiveLyricFont=="Rubik","isolated Hellscape font");
            prefs.DisabledShows=new List<string>();prefs.Appearance="Dark Red";prefs.SceneArtwork=true;
            var viewer=new LyricStage{RecordViewer=true};
            var song=Arrangement.Create(new Project{Duration=12,Lines=new List<Line>{new Line(1,6,"Test")}});
            viewer.Reset(song,3);
            PartChecks.Must(prefs.Hellscape&&viewer.effect=="Lava"&&viewer.cover.Visibility==Visibility.Hidden&&!viewer.cover.ShowPicture,"Hellscape with no record");
            prefs.VocalCueBeta=true;prefs.HideCueBall=false;prefs.ShakeAmountPercent=100;
            prefs.EarthquakePercent=100;
            var fullQuake=CueLight.Quake(2.42,2);
            prefs.EarthquakePercent=60;
            PartChecks.Must(fullQuake.Length>0&&fullQuake.Length<=2&&(CueLight.Quake(2.42,2)-fullQuake*.60).Length<1e-8,"proportional earthquake");
            viewer.VocalGuide=CheckQuietRasp();
            viewer.Reset(song,3);
            var frameSize=new Size(1280,650);
            viewer.Measure(frameSize);viewer.Arrange(new Rect(frameSize));
            double peak=0;
            for(int frame=134;frame<166;frame++){
                viewer.Paint(frame/60.0);viewer.UpdateLayout();
                var row=viewer.active;
                var word=row.Words[0].TextEffects;
                if(word==null||word.Count==0)continue;
                var quake=viewer.backdrop.Quake;
                PartChecks.Must(quake.Length<=viewer.backdrop.ActualHeight*.005,"bounded landscape shake");
                if(viewer.backdrop.EyeGlow>.65)peak=Math.Max(peak,quake.Length);
            }
            bool motion=SystemParameters.ClientAreaAnimation;
            Console.WriteLine("Hellscape client animations enabled: "+motion);
            PartChecks.Must(motion?peak>0:peak==0&&viewer.backdrop.EyeGlow==0&&viewer.backdrop.Quake.Length==0,
                "intense word shakes the landscape only with motion enabled");
            Func<Drawing,bool> hasStar=null;
            hasStar=d=>d is ImageDrawing&&((ImageDrawing)d).ImageSource is DrawingImage||
                d is DrawingGroup&&((DrawingGroup)d).Children.Any(hasStar);
            PartChecks.Must(hasStar(VisualTreeHelper.GetDrawing(viewer.lightCue)),"intense Hellscape pentagram");
            viewer.Paint(1.5);viewer.UpdateLayout();
            PartChecks.Must(hasStar(VisualTreeHelper.GetDrawing(viewer.lightCue)),"soft Hellscape pentagram");
            Func<DrawingGroup,Matrix> starPose=null;
            starPose=group=>{
                if(group.Children.OfType<ImageDrawing>().Any())return group.Transform.Value;
                return starPose(group.Children.OfType<DrawingGroup>().First(child=>hasStar(child)));
            };
            double savedStar=prefs.PentagramPercent,roundSize=prefs.CueBallPercent;
            try{
                Func<double,double> diameter=percent=>{
                    prefs.PentagramPercent=percent;viewer.RefreshCueBall();viewer.UpdateLayout();
                    var pose=starPose(VisualTreeHelper.GetDrawing(viewer.lightCue));
                    return Math.Sqrt(pose.M11*pose.M11+pose.M21*pose.M21);
                };
                double half=diameter(50),quarter=diameter(25);
                foreach(double pct in new[]{40,50,65,74.5,75,75.5,90,100,125,150})
                    PartChecks.Must(Math.Abs(diameter(pct)-half*pct/50)<.001,"proportional pentagram sizing");
                PartChecks.Must(quarter>0&&Math.Abs(quarter*2-half)<.001&&prefs.CueBallPercent==roundSize,
                    "25 percent pentagram halves old minimum without resizing round cue");
            }finally{prefs.PentagramPercent=savedStar;viewer.RefreshCueBall();viewer.UpdateLayout();}
            var firstPose=starPose(VisualTreeHelper.GetDrawing(viewer.lightCue));
            viewer.Paint(1.75);viewer.UpdateLayout();
            var nextPose=starPose(VisualTreeHelper.GetDrawing(viewer.lightCue));
            var delta=Math.Atan2(-nextPose.M21,nextPose.M11)-Math.Atan2(-firstPose.M21,firstPose.M11);
            PartChecks.Must(Math.Abs(Math.Atan2(Math.Sin(delta),Math.Cos(delta))-(motion?Math.PI*205.6/720:0))<.0001,"pentagram spin respects reduced motion");
            var shortCue=new PartWord{Start=1,End=1.25};
            var nextCue=new PartWord{Start=1.25,End=1.75};
            double endAngle=CueLight.Angle(shortCue,1.25,0,false);
            PartChecks.Must(endAngle==265&&endAngle==CueLight.Angle(nextCue,1.25,CueLight.Roll(shortCue),false)&&
                endAngle==-CueLight.Angle(shortCue,1.25,0,true),"forward travel, continuous handoff and RTL roll");
            viewer.Paint(1.5);viewer.UpdateLayout();
            var seekPose=starPose(VisualTreeHelper.GetDrawing(viewer.lightCue));
            PartChecks.Must(Math.Abs(Math.Atan2(-seekPose.M21,seekPose.M11)-Math.Atan2(-firstPose.M21,firstPose.M11))<.0001,"pentagram seek");
            Console.WriteLine("PASS Hellscape spin follows song position and seek");
            PartChecks.Must(viewer.backdrop.EyeGlow==0&&viewer.backdrop.Quake.Length==0,"soft word settles landscape");
            viewer.Paint(2.42);viewer.UpdateLayout();
            double glow=viewer.backdrop.EyeGlow;
            prefs.EarthquakePercent=0;viewer.RefreshShake();viewer.UpdateLayout();
            PartChecks.Must(viewer.backdrop.Quake.Length==0&&viewer.backdrop.EyeGlow==glow,"earthquake off keeps glow");
            prefs.EarthquakePercent=60;
            prefs.ShakeAmountPercent=0;viewer.Paint(2.42);viewer.UpdateLayout();
            PartChecks.Must(viewer.backdrop.Quake.Length==0,"zero shake disables quake");
            Console.WriteLine("PASS Hellscape earthquake and eye glow follow vocal intensity");
            viewer.Paint(0);viewer.UpdateLayout();
            PartChecks.Must(viewer.active.Transform.Matrix.OffsetY>viewer.stageBottom,"short intro starts below preview");
            viewer.Paint(1);viewer.UpdateLayout();
            double atRest=viewer.active.Transform.Matrix.OffsetY;
            var entrance=Arrangement.Create(new Project{Duration=32,Lines=new List<Line>{
                new Line(10,12,"Test"),new Line(12,14,"Next"),new Line(26,28,"Test")}});
            viewer.Reset(entrance,3);
            viewer.Measure(frameSize);viewer.Arrange(new Rect(frameSize));
            foreach(double at in new[]{10.0,26.0}){
                viewer.Paint(at-LongLead+.001);viewer.UpdateLayout();
                PartChecks.Must(viewer.active.Transform.Matrix.OffsetY>viewer.stageBottom,"section starts below preview");
                viewer.Paint(at-LongLead+.7);viewer.UpdateLayout();
                double mid=viewer.active.Transform.Matrix.OffsetY;
                PartChecks.Must(mid<viewer.stageBottom&&mid>atRest,"rise into preview");
                if(at==10)PartChecks.Must(viewer.coming.Transform.Matrix.OffsetY>mid,"second line follows first");
                viewer.Paint(at);viewer.UpdateLayout();
                PartChecks.Must(Math.Abs(viewer.active.Transform.Matrix.OffsetY-atRest)<.01,"unchanged singing position");
            }
            Console.WriteLine("PASS Hellscape lyric entrance, short intro and instrumental return");
            prefs.SetThemeShow(false);viewer.Reset(song,3);
            viewer.Paint(1.5);viewer.UpdateLayout();
            var normalCue=VisualTreeHelper.GetDrawing(viewer.lightCue);
            PartChecks.Must(normalCue!=null&&!normalCue.Bounds.IsEmpty&&!hasStar(normalCue),"round cue restored");
            Console.WriteLine("PASS Hellscape pentagram for soft and intense cues, round cue on exit");
            PartChecks.Must(!prefs.Hellscape&&viewer.cover.Visibility==Visibility.Visible&&prefs.SceneArtwork,"restore studio after Hellscape");
            var fallback=new ConcertScene(ConcertScene.Hellscape);
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen())fallback.Draw(dc,460,310,94,55,2,.5,.55,new double[RecordSpectrum.Bands],1,true);
            PartChecks.Must(!fallback.Hardware&&!visual.ContentBounds.IsEmpty,"software Hellscape");
        }finally{
            prefs.Appearance=before;prefs.DisabledShows=disabled;prefs.SceneArtwork=artwork;
            prefs.VocalCueBeta=oldCue;prefs.HideCueBall=oldHide;prefs.ShakeAmountPercent=oldMove;prefs.EarthquakePercent=oldQuake;
        }
        Console.WriteLine("PASS Dark Red Hellscape, artwork isolation, software rendering and show toggle");
    }
    internal static void CheckScroll(){
        CheckBackgrounds();
        CheckDuetLyrics();CheckInstrumental();CheckCarousel();
        // This test asserts a textured outline and a visible cue, even if
        // the local user chose Simple or hid the ball.
        var prefs=Preferences.Data;
        string prior=prefs.LyricEffect;
        bool hidden=prefs.HideCueBall;
        try{
            prefs.LyricEffect="Liquid Light";prefs.HideCueBall=false;
            CheckCueLight();
        }finally{prefs.LyricEffect=prior;prefs.HideCueBall=hidden;}
        CheckFillStyles();
        var stage=new LyricStage();
        var song=Arrangement.Create(new Project{Duration=8,Lines=new List<Line>{
            new Line(0,2,"Start"),new Line(2,4,"Here"),new Line(4,6,"מחר"),new Line(6,8,"End")}});
        song.Assign(1,2,PartRole.Backing);stage.Reset(song,3);stage.Paint(2.1);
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
        PartChecks.Must(NextFrame(1.02,1,.055)>=1.02,"stalled audio cannot rewind the lyric fill");
        PartChecks.Must(Math.Abs(NextFrame(1,1.14,.016)-1.14)<.001,"catch up after a missed frame");
        frame=0;
        for(int i=1;i<=240;i++){
            double audio=(i/5)*.040;
            double next=NextFrame(frame,audio,.008,true);
            PartChecks.Must(Math.Abs((next-frame)/.008-1)<.09,"smooth Record scroll across paired audio buffers");
            frame=next;
        }
        var scroll=new ScrollClock();
        scroll.Reset(1);
        double prevScroll=1;
        foreach(double stamp in new[]{1.007,1.014,1.021,1.042,1.049,1.056,1.063}){
            double y=scroll.Advance(stamp);
            PartChecks.Must(y>prevScroll&&y-prevScroll<.012&&stamp-y<=.024,"spread a missed refresh across scroll frames");
            prevScroll=y;
        }
        PartChecks.Must(Math.Abs(scroll.Advance(5)-5)<.00001&&Math.Abs(scroll.Advance(2)-2)<.00001,"snap scroll to seeks");
        PartChecks.Must(NextFrame(.04,0,.008,true)==.04,"stop predicting after two missing buffers");
        stage.Paint(2.3);
        PartChecks.Must(stage.active.Transform.Matrix.OffsetY<offset&&stage.finished.Words[0].Foreground==stage.Settled(PartRole.Me),"upward transition");
        stage.Paint(3);
        PartChecks.Must(stage.coming.First==2&&stage.sweep.StartPoint.X==0&&Math.Abs((stage.glint.Offset+stage.core.Offset)*.5-.5)<.001,"word sweep and preview");
        stage.Paint(5.5);
        PartChecks.Must(stage.sweep.StartPoint.X==1&&Math.Abs((stage.glint.Offset+stage.core.Offset)*.5-.75)<.001,"RTL sweep");
        stage.Paint(2.1);
        PartChecks.Must(Math.Abs(stage.active.Transform.Matrix.OffsetY-offset)<.0001,"seek reset");
        stage.Paint(8);
        PartChecks.Must(stage.coming==null&&stage.runs.Last().Foreground==stage.Lit(song.Words.Last().Role),"outro");
        Console.WriteLine("PASS timed color, RTL, scroll, completed words, seek and outro");
    }
 }
 internal sealed partial class LiveLyricsPane {
    LiveLyricsPane(){}
    internal static void CheckKeyPreview(){
        var source=new PartAudio();
        var a=Enumerable.Repeat(.3f,4096).ToArray();
        var b=Enumerable.Repeat(-.3f,4096).ToArray();
        var pane=new LiveLyricsPane{prepared=new PartRequest{Audio=source,Mode=0,Revision=8},
            preparedKey=-3,preparedAudio=Task.FromResult(a)};
        var next=new PartRequest{Audio=source,Mode=0,Revision=8};
        PartChecks.Must(pane.PreparedMonitor(next,-3)==pane.preparedAudio&&pane.PreparedMonitor(next,0)==null&&
            pane.PreparedMonitor(next.WithMode(3),-3)==null,"reuse only matching preview key and mode");
        next.Revision++;
        PartChecks.Must(pane.PreparedMonitor(next,-3)==null,"respect changed role or timing");
        next.Audio=new PartAudio();next.Revision--;
        PartChecks.Must(pane.PreparedMonitor(next,-3)==null,"different song cannot inherit preview");
        var pipe=new PartPipe(a,null);
        var buf=new byte[400];
        pipe.Stereo=b;
        PartChecks.Must(pipe.Read(500,buf,1)==400&&BitConverter.ToInt16(buf,0)>9000&&BitConverter.ToInt16(buf,398)<-9000&&
            pipe.Read(600,buf,1)==400&&BitConverter.ToInt16(buf,0)<-9000,"shifted preview transitions once at the current frame");
        Console.WriteLine("PASS preview key, song, mix, revision and continuous audio handoff");
    }
    internal static void CheckMovieWorkers(){
        CheckMovieWorkersAt(30);
        CheckMovieWorkersAt(60);
    }
    static void CheckMovieWorkersAt(int fps){
        int fade=VideoBrand.FadeFramesAt(fps);
        PartChecks.Must(fade*5==4*fps&&VideoBrand.Fade(fade,fade)>.99,"constant outro duration");
        int step=Audio.Rate/fps,width=640,height=360,frames=step*9+1;
        string raw=Path.GetTempFileName();
        var previous=Preferences.Data.Appearance;
        try{
            Preferences.Data.Appearance="";
            File.WriteAllBytes(raw,new byte[frames*4]);
            var song=new Project{Title="Check",Artist="Test"};
            var score=new Arrangement{Words=new[]{new PartWord{Text="Move",Start=0,End=.13},new PartWord{Text="now",Start=.13,End=.35,Row=1}}};
            Func<MovieStage> create=null;
            foreach(int density in new[]{1,2}){
                create=()=>new MovieStage(song,score,3,100,VideoStyle.Karaoke,false,density,new Rect(0,0,width/density,height/density),0,step);
                var stage=create();
                var frame=new RenderTargetBitmap(width,height,96*density,96*density,PixelFormats.Pbgra32);
                var pixels=new byte[width*height*4];
                using(var stream=new MemoryStream())
                using(var pcm=File.OpenRead(raw)){
                    var last=RenderMovie(create,3,raw,frames,width,height,stream,CancellationToken.None,i=>{},step);
                    for(int pos=0;pos<frames;pos+=step){
                        stage.Advance(pcm,pos,frame);
                        frame.CopyPixels(pixels,width*4,0);
                        int start=(pos/step)*pixels.Length;
                        var data=stream.GetBuffer();
                        for(int j=0;j<pixels.Length;j++)if(data[start+j]!=pixels[j])throw new Exception("Parallel frame differs at "+pos);
                    }
                    PartChecks.Must(stream.Length==10*pixels.Length&&last.SequenceEqual(pixels),"ordered video frames and partial last interval");
                }
            }
            using(var stop=new CancellationTokenSource()){
                try{
                    RenderMovie(create,2,raw,frames,width,height,Stream.Null,stop.Token,i=>stop.Cancel(),step);
                    throw new Exception("Missed movie cancellation");
                }catch(OperationCanceledException){PartChecks.Must(stop.IsCancellationRequested,"cancelled movie");}
            }
            try{
                RenderMovie(()=>{throw new InvalidOperationException();},2,raw,frames,width,height,Stream.Null,CancellationToken.None,i=>{},step);
                throw new Exception("Missed worker error");
            }catch(MovieWorkerFailure failure){PartChecks.Must(failure.InnerException is InvalidOperationException,"worker exception propagated");}
            var eta=new Studio.ExportEstimate();
            PartChecks.Must(eta.Update(0,0)=="Estimating time…"&&eta.Update(.1,30)=="Estimating time…"&&
                eta.Update(.125,35)=="About 2m 55s left"&&eta.Update(.13,35.5)=="About 2m 55s left"&&
                eta.Update(.99,208)=="About 2s left"&&eta.Update(1,210)=="","video time remaining");
            Console.WriteLine("PASS video export estimate excludes startup and clears on completion");
            Console.WriteLine("PASS parallel UHD frame order, cancellation and worker failure at "+fps+" fps");
        }finally{Preferences.Data.Appearance=previous;File.Delete(raw);}
    }
    internal static void CheckSheetFill(){
          foreach(var f in sheetFonts.Where(x=>x.Name!="Match Record")){
              for(int size=12;size<=60;size++){
                  GlyphTypeface g;
                  var face=new Typeface(f.Face,FontStyles.Normal,f.At(size),FontStretches.Normal);
                  PartChecks.Must(face.TryGetGlyphTypeface(out g)&&g.FontUri.Scheme=="pack"&&g.Weight==f.At(size)&&
                      "Aéאבָ".All(c=>g.CharacterToGlyphMap.ContainsKey(c)),"bundled lyric font "+f.Name+" "+size+" "+(g==null?"missing":g.FontUri.ToString()));
              }
          }
          Console.WriteLine("PASS embedded sheet fonts and Hebrew vowels");
        var gearBox=new Border{Tag="GearIcon",Background=Brushes.Transparent,Child=new System.Windows.Shapes.Ellipse{Stroke=Brushes.Red}};
        gearBox.Measure(new Size(22,22));gearBox.Arrange(new Rect(0,0,22,22));
        PartChecks.Must(ThemePicker.Pick(gearBox,new Point(11,11))=="GearIcon"&&ThemePicker.Pick(gearBox,new Point(.5,11))=="GearIcon","pick gear center and outline");
        var transport=new Grid();
        var previewButton=new Button{Tag="LivePreviewButton",Background=Brushes.Gray,Content="Preview"};
        var oldTab=new Border{Background=StudioColors.Get("Panel")};
        transport.Children.Add(previewButton);transport.Children.Add(oldTab);
        transport.Measure(new Size(100,38));transport.Arrange(new Rect(0,0,100,38));
        oldTab.Visibility=Visibility.Collapsed;
        PartChecks.Must(ThemePicker.Pick(transport,new Point(6,19))=="LivePreview","ignore hidden tab over Preview");
        PartChecks.Must(ThemePicker.Pick(transport,new Point(50,19))=="LivePreviewText","pick Preview lettering independently");
        PartChecks.Must(ThemeEditor.NeedsSaturation("PlayedInk",0)&&ThemeEditor.NeedsSaturation("AccentText",0),"gray Live lyrics respond to hue");
        var pane=new LiveLyricsPane{book=new PartBook()};
        pane.book.Versions.Add(Arrangement.Create(new Project{Duration=4,Lines=new List<Line>{
            new Line(0,2,"“Kool-Aid?!”"),new Line(2,4,"“שלום-שלום?!”")}}));
        for(int i=0;i<2;i++){
            var word=pane.A.Words[i];
            word.Role=i==0?PartRole.Me:PartRole.Backing;
            var text=new TextBlock{Text=word.Text,FontSize=36};
            var chip=new ThemePicker.LyricWord{Child=text,Background=Brushes.Transparent};
            pane.chips.Add(chip);
            var wrap=new WrapPanel{FlowDirection=LyricStage.Flow(word.Text)};
            wrap.Children.Add(chip);
            var host=new Border{Child=wrap,Background=Brushes.White};
            host.Measure(new Size(300,100));host.Arrange(new Rect(0,0,300,100));host.UpdateLayout();
            pane.FillWord(i,word.Start+1);
            host.Measure(new Size(300,100));host.Arrange(new Rect(0,0,300,100));host.UpdateLayout();
            PartChecks.Must(text.Foreground==pane.wordFill&&chip.Background==Brushes.Transparent,"no playback rectangle");
            PartChecks.Must(pane.wordFill.GradientStops[1].Color==StudioColors.Get(SheetInk(word.Role)).Color&&
                pane.wordFill.GradientStops[0].Color==StudioColors.Get("PlayedInk").Color,"preserve singer and played colors during fill");
            double startX=i==0?0:300-chip.ActualWidth;
            var played=new Point(startX+chip.ActualWidth*(i==0?.25:.75),12);
            var next=new Point(startX+chip.ActualWidth*(i==0?.75:.25),12);
            PartChecks.Must(ThemePicker.Pick(host,played)=="PlayedInk"&&ThemePicker.Pick(host,next)==chip.InkRole,"pick both parts of a live word");
            pane.wordFill.GradientStops[0].Color=Colors.Black;pane.wordFill.GradientStops[1].Color=Colors.White;
            var bmp=new RenderTargetBitmap(300,100,96,96,PixelFormats.Pbgra32);
            bmp.Render(host);
            var pixels=new int[30000];bmp.CopyPixels(pixels,1200,0);
            double mid=chip.TranslatePoint(new Point(chip.ActualWidth/2,0),host).X;
            int left=0,right=0;
            for(int j=0;j<pixels.Length;j++)if((pixels[j]&255)<70){
                if(j%300<mid)left++;else right++;
            }
            PartChecks.Must(i==0?left>50&&right<5:right>50&&left<5,"sheet fill direction "+i+" "+left+" "+right);
            pane.FillWord(i,word.Start);
            PartChecks.Must(pane.wordFill.GradientStops[0].Offset<0,"rewind fill");
            pane.FillWord(-1,0);
            PartChecks.Must(text.Foreground!=pane.wordFill,"clear fill on restart");
        }
        var first=(TextBlock)pane.chips[0].Child;
        var second=(TextBlock)pane.chips[1].Child;
        pane.A.Words[0].End=1.5;
        pane.A.Words[1].BreakBefore=true;
        pane.FillWord(pane.A.At(1.8),1.8);
        PartChecks.Must(pane.completedWords==1&&pane.current==-1,"keep fill through a rest");
        pane.FillWord(1,3);
        PartChecks.Must(((SolidColorBrush)first.Foreground).Color==StudioColors.Get("PlayedInk").Color&&second.Foreground==pane.wordFill,"retain completed paragraphs");
        pane.Select(0,1);
        PartChecks.Must(pane.chips[0].Background==Brushes.Transparent&&(first.TextDecorations==null||first.TextDecorations.Count==0)&&
            ((SolidColorBrush)first.Foreground).Color==SelectionInk(),"selection uses only text color");
        pane.FillWord(1,3.5);
        PartChecks.Must(second.Foreground is SolidColorBrush&&((SolidColorBrush)second.Foreground).Color==SelectionInk(),
            "selection covers the entire current word during playback");
        pane.ClearSelection();
        PartChecks.Must(((SolidColorBrush)first.Foreground).Color==StudioColors.Get("PlayedInk").Color&&
            second.Foreground==pane.wordFill&&Math.Abs(pane.wordFill.GradientStops[0].Offset-.715)<.001,
            "restore current playback position on deselect");
        pane.FillWord(1,4);
        PartChecks.Must(pane.completedWords==2&&pane.current==-1,"complete last word");
        pane.FillWord(0,.5);
        PartChecks.Must(pane.completedWords==0&&first.Foreground==pane.wordFill&&second.Foreground!=pane.wordFill,"rewind across paragraphs");
        Console.WriteLine("PASS live sheet bilingual fill across paragraphs, rests, selection and seek");
    }
    internal void CheckEditorColors(StudioColors.Look look){
        foreach(string name in new[]{"Me","Backing"}){
            string ink=name=="Me"?"Accent":"Second";
            PartChecks.Must(((SolidColorBrush)B(name).Foreground).Color==look.Colors[name=="Me"?"AccentText":ink]&&
                ((SolidColorBrush)B(name).Background).Color==look.Colors[ink+"Wash"],"singer button "+name+" "+look.Item.Name);
        }
        for(int i=0;i<chips.Count;i++){
            var brush=((TextBlock)chips[i].Child).Foreground;
            string ink=SheetInk(A.Words[i].Role);
            PartChecks.Must(chips[i].InkRole==SheetInk(A.Words[i].Role),"singer picker role");
            Color expected=L<=i&&i<=R?SelectionInk():i<completedWords?look.Colors["PlayedInk"]:look.Colors[ink];
            PartChecks.Must(i==current&&!(L<=i&&i<=R)?brush==wordFill:((SolidColorBrush)brush).Color==expected,"word "+i+" "+look.Item.Name);
        }
        LyricStage.CheckSingerColors(look);
    }
    internal void Shot(string path){
        var target=(FrameworkElement)Win.Content;target.UpdateLayout();
        var image=new RenderTargetBitmap((int)target.ActualWidth,(int)target.ActualHeight,96,96,PixelFormats.Pbgra32);
        image.Render(target);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using(var f=File.Create(path))encoder.Save(f);
    }
    internal void TestExpand(){Expand();}
    internal void ClickEditor(string id){
        var button=B(id);if(!button.IsVisible||!button.IsEnabled)throw new Exception("unavailable "+id);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    void CheckPanes(){
        var grid=UI<Grid>("Body");
        var editor=UI<Border>("EditPanel");
        if(View.FindName("PreviewPane")!=null||View.FindName("EditorGrip")!=null||
           Math.Abs(grid.ActualWidth-editor.ActualWidth)>2||!editor.IsVisible||
           UI<ScrollViewer>("Scroll").ViewportHeight<100||Pick("Songs").ActualWidth<180||Pick("Songs").ActualWidth>361||Pick("Songs").ActualHeight>34)
            throw new Exception("full-width lyric sheet");
        TestSpacing();
    }
    void TestSpacing(){
        var fonts=UI<StackPanel>("FontTools");
        var picker=Pick("Songs");
        var font=Pick("SheetFont");
        var fontPosition=font.TranslatePoint(new Point(),picker);
        if(Math.Abs(fontPosition.X-picker.ActualWidth-8)>1||Math.Abs(fontPosition.Y)>1||!picker.IsVisible||View.FindName("Expand")!=null)
            throw new Exception("project picker spacing");
        if(!full){
            var undo=B("Undo");var redo=B("Redo");var singer=B("Backing");
            if(Math.Abs(undo.TranslatePoint(new Point(),singer).Y)>1||undo.TranslatePoint(new Point(),singer).X<singer.ActualWidth||
               redo.TranslatePoint(new Point(),undo).X<undo.ActualWidth)throw new Exception("singer undo layout");
            if(Grid.GetRow(fonts)==1&&(Math.Abs(font.TranslatePoint(new Point(),singer).Y)>1||
               picker.TranslatePoint(new Point(),redo).X<redo.ActualWidth+8))throw new Exception("font toolbar overlap");
        }
        var pane=UI<Grid>("Player");
        var buttons=UI<StackPanel>("Transport");
        var offset=buttons.TranslatePoint(new Point(),pane);
        var sliders=UI<Grid>("PlaybackSliders");
        var pos=sliders.TranslatePoint(new Point(),pane);
        var timeline=Slide("Timeline");
        foreach(var volume in new[]{Slide("LiveMonitor"),Slide("Volume")}){
            var label=UI<TextBlock>(volume.Name+"Label");
            if(label.FontSize!=UI<TextBlock>("Length").FontSize||label.TranslatePoint(new Point(label.ActualWidth,0),volume).X>-8)
                throw new Exception("volume label placement");
            if(View.FindName(volume.Name+"Percent")!=null||volume.Template.FindName("VolumeGrip",volume)==null)
                throw new Exception("volume grip and compact readout");
            var center=volume.TranslatePoint(new Point(0,volume.ActualHeight/2),timeline);
            if(Math.Abs(center.Y-timeline.ActualHeight/2)>.5)throw new Exception("misaligned playback sliders");
        }
        var volumes=UI<Grid>("VolumeTools");
        var volumeX=volumes.TranslatePoint(new Point(),pane).X;
        double left=offset.X+buttons.ActualWidth;
        double midpoint=timeline.TranslatePoint(new Point(timeline.ActualWidth/2,0),pane).X;
        var edge=buttons.TranslatePoint(new Point(),UI<TextBlock>("SheetHeading")).X;
        if(Math.Abs(edge)>2||Math.Abs(volumeX+volumes.ActualWidth-pane.ActualWidth)>2||
           Math.Abs(midpoint-(left+volumeX)/2)>1||pos.X<left+20||pos.X+sliders.ActualWidth>volumeX-20||
           Slide("LiveMonitor").ActualWidth!=132||Slide("Volume").ActualWidth!=132||timeline.ActualWidth<110)
            throw new Exception("playback layout "+edge+" / "+midpoint+" / "+timeline.ActualWidth);
        var row=new[]{"Play","First","LiveBreaks","LiveLoop","RecordHere"};
        for(int k=1;k<row.Length;k++){
            var a=UI<FrameworkElement>(row[k-1]);var b=UI<FrameworkElement>(row[k]);
            var p=b.TranslatePoint(new Point(),a);
            if(!a.IsVisible||!b.IsVisible||p.X-a.ActualWidth<(row[k]=="RecordHere"?19:5)||Math.Abs(p.Y)>.5)
                throw new Exception("transport spacing "+row[k]);
        }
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
        CheckPanes();
        var editor=UI<Border>("EditPanel");
        var savedWidth=editor.ActualWidth;
        Select(1,3);ClickEditor("WordsUp");ClickEditor("WordsUp");
        if(L!=1||R!=3||((TextBlock)chips[2].Child).FontSize!=SheetSize||wordSize!=19||Preferences.Load().LiveWordSize!=19)throw new Exception("font change");
        ClickEditor("WordsDown");if(wordSize!=18)throw new Exception("smaller font");
        ClickEditor("WordsSize");
        if(wordSize!=17)throw new Exception("reset size");
        Expand();await Task.Delay(120);
        TestSpacing();
        if(!editor.IsVisible||UI<Grid>("SheetTools").IsVisible||!B("RecordHere").IsVisible)throw new Exception("full screen recording");
        Expand();await Task.Delay(130);
        if(Math.Abs(editor.ActualWidth-savedWidth)>9)throw new Exception("full screen width "+editor.ActualWidth+" was "+savedWidth);
        CheckPanes();Console.WriteLine("PASS full-width sheet, font changes, reset and full screen");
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
        if(View.FindName("Paragraph")!=null||View.FindName("CheckCredits")==null||((TextBlock)chips[0].Child).FontWeight!=sheetFont.At(wordSize)||((TextBlock)chips[0].Child).FontFamily.Source!=SheetFace.Source)throw new Exception("word toolbar");
        if(audio==null)throw new Exception("Player failed "+UI<TextBlock>("Status").Text);
        if(timer.IsEnabled)throw new Exception("idle playback timer");
        await TestControls();await CreditChecks();Select(0,0);Seek(A.Words[3].Start+.01,false);Shot("qa-live.png");
        var list=UI<StackPanel>("Rows");
        var rects=WordBounds(list);int endWord=Array.FindLastIndex(A.Words,w=>w.Row==A.Words[0].Row+5);
        if(endWord<5||rects==null)throw new Exception("drag fixture");
        var margin=new Point(-12,rects[0].Top+5);
        BeginWords(-1,margin,rects,false);FinishWords();
        if(L>=0)throw new Exception("blank click retained selection");
        BeginWords(-1,margin,rects,false);
        MoveWords(new Point(list.ActualWidth+12,rects[endWord].Top+4));FinishWords();
        if(L!=0||R!=endWord)throw new Exception("margin drag");
        BeginWords(0,rects[0].TopLeft,rects,false);
        MoveWords(new Point(list.ActualWidth-1,rects[endWord].Top+4));EndDrag();
        if(L!=0||R!=endWord)throw new Exception("cross-line drag "+L+".."+R+" expected "+endWord);
        BeginWords(endWord,rects[endWord].BottomRight,rects,false);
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
        Slide("Volume").SetCurrentValue(Slider.ValueProperty,0.0);Play(now);await Task.Delay(240);
        if(speaker==null||speaker.Seconds<=from)Console.WriteLine("AUDIO DEVICE "+UI<TextBlock>("Status").Text);else Console.WriteLine("PASS advancing silent waveOut clock");
        BeginWords(8,rects[8].TopLeft,rects,false);FinishWords();
        await Task.Delay(140);
        if(speaker==null||from!=A.Words[8].Start||speaker.Seconds<=from)throw new Exception("word seek");
        var output=speaker;
        BeginWords(0,rects[0].TopLeft,rects,false);MoveWords(rects[8].TopLeft);FinishWords();
        BeginWords(2,rects[2].TopLeft,rects,true);FinishWords();
        if(speaker!=output)throw new Exception("selection interrupted playback");
        Pause();BeginWords(3,rects[3].TopLeft,rects,false);FinishWords();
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
        if(rows.Children.Count!=A.Rows().Count()||rows.Children.Cast<UIElement>().Any(r=>!(r is WrapPanel)))throw new Exception("lyrics-only rows");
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
        Pick("FinalMode").SelectedIndex=3;
        if(Request(null,true).FinalMode!=3||Pick("FinalMode").Items.Count!=4)throw new Exception("independent final mix");
        if(NewPlan().Main[1]!=1||NewPlan().Harmony[1]!=1||Request(null,true).Mode!=1)
            throw new Exception("original mix recording mode");
        Pick("Mode").SelectedIndex=2;
        if((string)Pick("Mode").SelectedItem!="A cappella"||!NewPlan().VocalsOnly||Request(null,true).Mode!=2)
            throw new Exception("a cappella recording mode");
        Pick("Mode").SelectedIndex=Pick("FinalMode").SelectedIndex=0;ClickEditor("Recognize");
        for(int i=0;i<200&&recognizing!=null;i++)await Task.Delay(70);
        if(recognizing!=null||!A.Words[1].Manual||A.Words[1].Role!=PartRole.Me||!A.Words[1].BreakBefore)throw new Exception("recognition lost manual assignments");
        Console.WriteLine("PASS sound recognition preserves manual decisions and paragraph breaks");
        Seek(A.Words[1].Start+.03,false);
        await Task.Delay(100);Shot("qa-para.png");
        ToggleParagraph();
        WordSize(29,true);await Task.Delay(90);Shot("qa-large.png");CheckPanes();
        WordSize(17,true);await Task.Delay(90);CheckPanes();
        Console.WriteLine("PASS two-role editor, word edits, manual assignments and undo");
        Win.Width=1440;Win.Height=903;await Task.Delay(120);
    }
 }
 internal sealed partial class KaraokePane {
    internal void Offline(){onlineLyrics=false;}
    internal async Task WaveImportTest(){
        auto.IsChecked=false;onlineLyrics=detectDuets=false;CompletedSound=null;
        destination=Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory,"wave-"+Guid.NewGuid().ToString("N"))).FullName;
        PartBook.Storage=PartBook.Portable=Path.Combine(destination,"Arrangements");
        var generator=new Singlight.Studio{Work=destination};
        var source=generator.W("Local artist - Test song.WAV");
        generator.FF("-f lavfi -i sine=frequency=440:duration=10:sample_rate=48000 -ac 2 -c:a pcm_s24le -metadata artist=Example -metadata title=Sunrise "+Singlight.Studio.Q(source));
        string signature=Singlight.Studio.Hash(source);
        string saved=null;RevealCreated=f=>{saved=f;return Task.FromResult(true);};
        Open(source);Choice("Quality").SelectedIndex=0;
        if(path!=source||!Btn("Preview").IsEnabled||Label("Source").Text!="WAV"||download!=null||
            Get<CheckBox>("DeleteMP3").IsVisible||!Btn("Go").IsEnabled)throw new Exception("WAV selection");
        if(Audio.Decode(source,true,false,0,2).Length!=2*2*Audio.Rate)throw new Exception("WAV preview");
        lrc=generator.W("test.lrc");
        File.WriteAllText(lrc,"[00:00.25]Morning light\n[00:03.00]Here we go\n[00:06.00]Another day");
        Start();
        var caption=Label("Encouragement");
        if(!Busy||!(caption.CacheMode is BitmapCache)||Math.Abs(swipe.X)>MessageTravel||
            (SystemParameters.ClientAreaAnimation&&(!swipe.HasAnimatedProperties||!caption.HasAnimatedProperties)))
            throw new Exception("Conversion message motion");
        for(int i=0;i<900&&(Busy||Revealing);i++)await Task.Delay(100);
        if(!File.Exists(saved))throw new Exception("WAV conversion failed or timed out");
        if(swipe.X!=0||caption.Opacity!=1||caption.IsVisible||motion.IsEnabled)
            throw new Exception("Stale conversion message animation");
        Console.WriteLine("PASS bounded conversion message motion and reset");
        var p=Singlight.Project.Open(saved);
        if(p.Hash!=signature||Singlight.Studio.Hash(source)!=signature||Math.Abs(p.Duration-10)>.001||
            p.Title!="Sunrise"||p.Artist!="Example"||!p.LiveAudio||p.HasVideos||p.Lines.Count!=3)
            throw new Exception("WAV source, metadata or timing");
        foreach(string track in new[]{"Original.singlight.mp3","Instrumental.mp3","ACappella.mp3"})
            if(!Singlight.BrowserRules.ValidMP3(p.PathFor(track)))throw new Exception("Invalid "+track);
        var mix=PartAudio.Load(p,PartBook.Read(p,saved),0,CancellationToken.None);
        if(mix.Frames!=10*Audio.Rate)throw new Exception("WAV live duration");
        Console.WriteLine("PASS 24-bit stereo WAV, preview, untouched source, live-only separation, metadata and reopened tracks");
    }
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
        if(View.FindName("VideoVersions")!=null||View.FindName("CreateLive")!=null||Get<Grid>("VideoSettings").Visibility!=Visibility.Collapsed||View.FindName("Sync")!=null||View.FindName("ReadySound")!=null)throw new Exception("output defaults");
        if(owner.FindName("ReadySound")==null)throw new Exception("missing ready preference");
        CompletedSound=null;string file=null;
        RevealCreated=f=>{file=f;return Task.FromResult(true);};
        Open(Path.GetFullPath("test-parts.mp3"));lrc=Path.Combine(scratch,"input.lrc");
        File.WriteAllText(lrc,"[Verse 1: Ana]\n[00:00.20]We are up early\n[00:02.45]Sun in the sky\n[Verse 2: Ben]\n[00:05.25]Time to go now\n[00:08.50]See you tomorrow");
        Start();
        for(int i=0;i<600&&(Busy||Revealing);i++)await Task.Delay(100);
        if(file==null||!File.Exists(file))throw new Exception("conversion failed or timed out");
        var p=Singlight.Project.Open(file);
        if(!p.LiveAudio||p.HasVideos||Directory.GetFiles(p.Folder,"*.mp4").Any()||Directory.GetFiles(p.Folder,"*.mp3").Length!=3)throw new Exception("wrong output files");
        var book=PartBook.Read(p,file);
        if(book.Active.Words[0].Voice!="Ana"||book.Active.Words.Last().Voice!="Ben")throw new Exception("lost singer labels");
        var mix=PartAudio.Load(p,book,0,CancellationToken.None);
        if(mix.Frames<440000)throw new Exception("audio files");
        Console.WriteLine("PASS live-only conversion, 3 MP3s, no video, both singer labels retained");
        string movie=Path.Combine(scratch,"Live-"+Guid.NewGuid().ToString("N")+".mp4");
        await LiveLyricsPane.ExportLive(p,book.Active.Copy(),mix,3,100,movie,false,CancellationToken.None,v=>{});
        if(!File.Exists(movie)||Audio.Decode(movie,true).Length/2<mix.Frames-1600||Directory.GetFiles(p.Folder,"*.mp4").Length!=0)
            throw new Exception("Live video output or project isolation");
        Console.WriteLine("PASS full-length Live lyrics video with backing audio, original project intact");

    }
 }
 internal partial class Studio {
    internal static void TestRecovery(string root,string[] files){
        var list=Existing(new string[0],true,root);
        foreach(var file in files){
            if(!list.Any(x=>SongKey.SameFile(x.FileName,file)))throw new Exception("Missing recent project "+Path.GetFileName(Path.GetDirectoryName(file)));
            var song=Project.Open(file,true);
            if(!File.Exists(song.PathFor("Karaoke.mp4"))&&!PlayAsLyrics(song))throw new Exception("Unavailable live recording");
        }
        Console.WriteLine("PASS recovered "+list.Count+" recent projects from disk");
    }
    internal async Task TestWaveImport(){await maker.WaveImportTest();}
    internal async Task TestLiveImport(){await maker.LiveImportTest();}
    internal async Task TestParts(string[] files){
        maker.Offline();LyricStage.CheckScroll();LyricStage.CheckRecordPosition();
        if(pages.Items.Count!=4||Win.FindName("ProjectsTab")==null)throw new Exception("tab count");
        OpenParts(files.First(f=>f.Contains("DArkSide")));
        if(!OnLive||livePane==null||Application.Current.Windows.Count!=1)throw new Exception("tab integration");
        var d=livePane;
        await d.Test();
        foreach(var look in StudioColors.All){
            Pick("AppColors").SelectedItem=look.Item;
            await Task.Delay(25);
            if(((SolidColorBrush)d.View.Background).Color!=look.Colors["Canvas"])throw new Exception("theme "+look.Item.Name);
            d.CheckEditorColors(look);
            var body=Get<DockPanel>("WindowBody");
            var bar=Get<Border>("TopBar");
            var gap=bar.TranslatePoint(new Point(bar.ActualWidth*.42,bar.ActualHeight+5),body);
            if(StudioColors.BrushRole(body.Background)!="Canvas"||ThemePicker.Pick(body,gap)!="Canvas")
                throw new Exception("Cannot pick the canvas below the header in "+look.Item.Name);
            if(look.Item.Name=="Studio")d.Shot("qa-dark.png");
        }
        Pick("AppColors").SelectedIndex=8;await Task.Delay(90);
        Console.WriteLine("PASS three tabs, all "+StudioColors.All.Length+" themes and phrase assignments");
        Slide("Monitor").Value=0;
#if PARTCHECK
        var quiet=Get<CheckBox>("QuietWindows");
        if(new Preferences().QuietWindows)throw new Exception("system mute must be opt-in");
        quiet.IsChecked=true;quiet.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!Preferences.Load().QuietWindows)throw new Exception("Windows sounds preference");
        quiet.IsChecked=false;quiet.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(Preferences.Load().QuietWindows)throw new Exception("Windows sounds off");
        var skip=Get<CheckBox>("SkipLongIntros");
        skip.IsChecked=true;skip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!Preferences.Load().SkipLongIntros)throw new Exception("intro preference");
        var skipBreaks=Get<CheckBox>("SkipLongInstrumentals");
        skipBreaks.IsChecked=true;skipBreaks.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!Preferences.Load().SkipLongInstrumentals)throw new Exception("instrumental preference");
        skipBreaks.IsChecked=false;skipBreaks.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(Preferences.Load().SkipLongInstrumentals||!Preferences.Load().SkipLongIntros)throw new Exception("independent preferences");
        d.ClickEditor("RecordHere");await SettleRecord();
        if(recordingStart<=0||Math.Abs(recordingStart/(double)Audio.Rate+4-recordParts.Score.Words[0].Start)>.001||
            play==null||play.Seconds<recordingStart/(double)Audio.Rate)throw new Exception("editor intro cue");
        if(!takingInEditor||!OnLive||!Recording||play==null||play.Seconds<=0||play.Volume!=0||Get<TabItem>("RecordTab").IsEnabled||recordParts==null||recordParts.Score.Words[1].Role!=PartRole.Me)throw new Exception("record directly");
        var liveMonitor=(Slider)d.View.FindName("LiveMonitor");
        var livePreview=(Slider)d.View.FindName("Volume");
        PointerBars.SetFraction(livePreview,.25);
        if(play.Volume!=0||Slide("PreviewVolume").Value!=25)
            throw new Exception("Preview changed the recording monitor");
        PointerBars.SetFraction(liveMonitor,.12);
        if(play.Volume!=.12f||Slide("Monitor").Value!=12||livePreview.Value!=25)
            throw new Exception("Recording monitor not linked");
        PointerBars.SetFraction(liveMonitor,0);PointerBars.SetFraction(livePreview,0);
        Console.WriteLine("PASS independent monitor and preview levels across Record and Live lyrics");
        d.Shot("qa-capture.png");
        d.TestExpand();await Task.Delay(80);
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
        double heard=d.AudioTime;
        pages.SelectedIndex=3;await Task.Delay(110);pages.SelectedIndex=2;await Task.Delay(90);
        if(!d.IsPlaying||d.AudioTime<=heard||source!=unsavedTake)throw new Exception("keep preview across tabs");
        d.ClickEditor("PreviewTake");
        if(d.IsPlaying||!NeedsSave)throw new Exception("Live take pause");
        pages.SelectedIndex=1;await SettleRecord();
        pages.SelectedIndex=2;await Task.Delay(95);d.ClickEditor("RecordHere");await SettleRecord();
        if(!Recording||!takingInEditor||!AvailableTakes().Any(t=>t.Raw==unsavedTake))throw new Exception("session retention during retake");
        d.ClickEditor("RecordHere");await SettleRecord();
        if(Recording||takingInEditor||!Have||source==unsavedTake||!AvailableTakes().Any(t=>t.Raw==unsavedTake))
            throw new Exception("missing earlier take");
        ClearPriorTake();Track();
        Console.WriteLine("PASS simulated capture, full screen stop, review and automatic session takes");
#endif
        pages.SelectedIndex=1;
        await SettleRecord();
        if(recordDisplay==null||back==null||back.Length<10000||!Btn("Record").IsEnabled||Pick("BackingMode").Items.Count!=4)throw new Exception("transfer to recording");
        if(Btn("Track").IsVisible||Win.FindName("ReplaceSinger")!=null||Win.FindName("Trim")!=null||Slide("Shift").IsVisible)throw new Exception("record clutter");
        if(!Btn("RecordSmaller").IsVisible||!Btn("RecordLarger").IsVisible)throw new Exception("missing lyric size");
        SetRecordSize(100,false);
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
        var preview=Slide("PreviewVolume");
        var previousPreview=preview.Value;
        PointerBars.SetFraction(preview,.15);
        if(trackPreview.Volume!=.15f||Slide("Monitor").Value!=0)throw new Exception("Independent backing preview");
        preview.Value=previousPreview;
        var baseline=back;var firstAudio=recordParts.Audio;
        foreach(int mode in new[]{1,2,3,0}){
            double before=trackPreview.Seconds;
            Pick("BackingMode").SelectedIndex=mode;
            await SettleRecord();
            if(recordParts==null||recordParts.Mode!=mode||recordParts.FinalMode!=0||!MixMusic.SequenceEqual(baseline)||trackPreview==null||trackPreview.Seconds<before-.05||rec!=null||Have)throw new Exception("change mode "+mode);
            for(int i=0;i<back.Length;i+=331){
                float expected=mode==0?baseline[i]:mode==3?firstAudio.Music[i]:mode==1&&firstAudio.Original!=null?firstAudio.Original[i]:firstAudio.Lead[i]+firstAudio.Backing[i]+(mode==1?firstAudio.Music[i]:0);
                if(Math.Abs(back[i]-expected)>.00001)throw new Exception("wrong audio for mode "+mode);
            }
            Console.WriteLine("PASS "+PartRequest.Modes[mode]+" at "+trackPreview.Seconds);
        }
        ToggleTrackPreview();if(trackPreview!=null||trackTime<15)throw new Exception("pause");
        Slide("TrackSeek").Value=25;ToggleTrackPreview();await Task.Delay(170);
        if(Slide("TrackSeek").UseLayoutRounding||Slide("TrackSeek").SnapsToDevicePixels)throw new Exception("subpixel seek rail");
        if(trackPreview==null||trackPreview.Seconds<25)throw new Exception("seek");
        var continuing=trackPreview;
        pages.SelectedIndex=2;await Task.Delay(120);
        if(trackPreview!=continuing||trackPreview.Seconds<=25||d!=livePane||d.CurrentFile!=recordParts.File)throw new Exception("switch history");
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
        Pick("BackingKey").SelectedIndex=5;await SettleRecord();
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
        OpenCut();Get<CheckBox>("CropMusic").IsChecked=true;
        Btn("FullCut").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));CommitEdges();
        if(cutIn!=0||cutOut!=source.Length||trimMusic)throw new Exception("Keep all must also restore the backing");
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
