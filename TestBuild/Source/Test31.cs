using System;
using System.Linq;
using System.Threading;
namespace VoiceRoom {
 internal static class Studio31Checks {
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static double Difference(float[] a,float[] b){
        double diff=0,energy=0;
        for(int i=0;i<Math.Min(a.Length,b.Length);i++){
            double v=a[i]-b[i];diff+=v*v;energy+=a[i]*a[i];
        }
        return Math.Sqrt(diff/(energy+1e-15));
    }
    static void AdaptiveSpaceChecks(){
        const int r=Audio.Rate;
        var rng=new Random(2026);
        var silence=new float[16*r];
        var lead=new float[silence.Length];
        var song=new Singlight.Project();
        for(int j=0;j<8;j++)song.Lines.Add(new Singlight.Line(j,j+.5,"test"));
        // Dry lines, one delayed word and a later wide, reverberant phrase.
        for(int i=0;i<8*r;i++){
            double t=(i%r)/(double)r;
            double voice=t<.5?.1*(rng.NextDouble()-.5):0;
            if(i>=3*r+19200&&i<3*r+19200+r/3)voice+=.3*lead[2*(i-19200)];
            double side=0;
            if(i>=5*r&&i<6*r){
                if(t<.5)side=.023*(rng.NextDouble()-.5);
                else voice=.024*Math.Exp(-5*(t-.5))*(rng.NextDouble()-.5);
            }
            lead[2*i]=(float)(voice+side);lead[2*i+1]=(float)(voice-side);
        }
        var src=new PartAudio{Music=silence,Lead=lead,Backing=silence};
        var shape=new ReferenceSound(src,CancellationToken.None,song);
        var s=shape.Space;
        Check(s!=null&&s.Delay[158]==400&&s.Echo[158]>5&&s.Echo[60]==0&&s.Echo[210]==0,"echo confined to one word");
        Check(s.Width[260]>18&&s.Room[260]>8&&s.Width[60]<1&&s.Room[60]<1&&s.Room[360]<1,"local room and width");
        var fx=Effects.Preset(0);fx.Echo=fx.Reverb=fx.Width=0;
        int ch;var take=new float[r];take[7680]=.5f;
        Check(VocalProcessor.Space(take,fx,out ch,0,false,shape,3*r)==take&&ch==1,"zero amount leaves manual path intact");
        fx.MatchEffects=100;
        var echoed=VocalProcessor.Space(take,fx,out ch,0,false,shape,3*r);
        int returnAt=(7680+19200)*2;
        Check(ch==2&&Math.Abs(echoed[returnAt])>.01&&Math.Abs(echoed[returnAt-2])<1e-7,"delayed return aligned to source");
        fx.SpaceOn=false;
        Check(VocalProcessor.Space(take,fx,out ch,0,false,shape,3*r).SequenceEqual(echoed),"Match FX works without Space");
        fx.SpaceOn=true;fx.EssentialsOn=false;
        Check(VocalProcessor.Space(take,fx,out ch,0,false,shape,3*r)==take,"Essentials bypass stops adaptive echo");
        fx.EssentialsOn=true;
        var page=VocalProcessor.Space(take,fx,out ch,0,true,shape,3*r);
        Check(page[returnAt]==echoed[returnAt],"preview uses the same timing");
        var dry=VocalProcessor.Space(take,fx,out ch,0,true,shape,r);
        Check(dry[returnAt]==0&&dry[15360]==.5f,"dry phrase stays dry");
        fx.MatchEffects=50;
        var half=VocalProcessor.Space(take,fx,out ch,0,true,shape,3*r);
        Check(Math.Abs(half[returnAt]*2-echoed[returnAt])<1e-6,"proportional echo send");
        var full=new float[8*r];full[3*r+7680]=.5f;
        var songRender=VocalProcessor.Space(full,fx,out ch,0,false,shape);
        Check(songRender[6*r+returnAt]==half[returnAt],"punch-in matches full take");
        for(int i=0;i<8*r;i++)lead[2*i]=lead[2*i+1]=(float)(.1*Math.Sin(2*Math.PI*210*i/r));
        Check(new ReferenceSound(src,CancellationToken.None).Space.MaxDelay==0,"held note is not an echo");
        Console.WriteLine("PASS local echo, phrase ambience, width, amount, dry bypass and punch-in timing");
    }
    static void MatchEffectsChecks(){
        AdaptiveSpaceChecks();
        const int r=Audio.Rate;
        var rng=new Random(42);
        var empty=new float[8*r*2];
        var src=new PartAudio{Music=empty,Backing=empty,Lead=empty};
        Check(new ReferenceSound(src,CancellationToken.None).Space==null,"silent reference");
        foreach(int ms in new[]{0,180,340}){
            var lead=new float[empty.Length];
            for(int i=0;i<lead.Length/2;i++){
                double signal=i%r<r/2?.1*(rng.NextDouble()-.5):0;
                lead[2*i]=lead[2*i+1]=(float)(signal+(ms>0&&i>=ms*48?.3*lead[2*(i-ms*48)]:0));
            }
            src.Lead=lead;
            var shape=new ReferenceSound(src,CancellationToken.None);
            var match=shape.Space;
            Check(match!=null&&!match.Stereo&&
                (ms==0?match.MaxDelay==0:match.MaxDelay>0&&Math.Abs(match.MaxDelay-ms)<=1),"dry and repeated signal discrimination");
            var cfg=new Settings{Shape=shape,Fx=Effects.Preset(0)};
            Check(cfg.Fx.MatchEffects==0&&cfg.ForPlayback().Fx.Width==cfg.Fx.Width,"off by default");
            cfg.Fx.MatchEffects=60;
            var preview=cfg.ForPlayback();
            Check(preview.Fx.MatchEffects==60&&preview.ForPlayback().Fx.MatchEffects==60&&cfg.Fx.Width==10&&cfg.Fx.MatchEffects==60,
                "interpolate once without mutating preset");
            cfg.Fx.MatchEffects=100;
            var wet=cfg.ForPlayback().Fx;
            Check(wet.MatchEffects==100&&wet.Width==cfg.Fx.Width,"automation keeps the manual starting point");
            int channels;
            Check(VocalProcessor.Space(new float[r],wet,out channels,0,false,shape).All(x=>x==0),"no reference audio in silent take");
            cfg.Fx.SpaceOn=false;
            var essentials=cfg.ForPlayback().Fx;
            Check(essentials.MatchEffects==100&&essentials.Echo==0&&essentials.Reverb==cfg.Fx.Reverb,"Space bypass preserves Match FX");
            cfg.Fx.SpaceOn=true;cfg.Fx.EssentialsOn=false;
            Check(cfg.ForPlayback().Fx.MatchEffects==0&&cfg.Fx.MatchEffects==100,"Essentials bypass preserves saved amount");
            cfg.Fx.EssentialsOn=true;cfg.Shape=null;
            Check(cfg.ForPlayback().Fx.MatchEffects==0&&cfg.ForPlayback().Fx.Width==cfg.Fx.Width,"no vocal reference leaves effects alone");
        }
        Console.WriteLine("PASS vocal FX match, echo timing, preview idempotence, bypass and source isolation");
    }
    static void WordChecks(){
        var ct=CancellationToken.None;
        var data=new SingerCredits.Evidence();
        string good="we sail across the ocean before the sun comes up";
        var w=good.Replace("ocean","fiction,").Split(' ');
        var keep=new bool[w.Length];
        var baseline=new Arrangement{Words=new[]{new PartWord{Text="one",Start=1,End=2},new PartWord{Text="two",Start=2,End=3},new PartWord{Text="three",Start=3,End=4}}};
        var manual=baseline.Copy();manual.Words[0].Text="legacy";
        manual.Edit(1,"two",2,3,5);manual.Words[2].Manual=true;
        Check(SingerCredits.Protected(manual,baseline).SequenceEqual(new[]{true,true,false}),"legacy edit and manual singer protection");
        data.Add("one",good);data.Add("one","[00:00.00] "+good);
        Check(data.Compare(w,keep,ct).Changed==0,"duplicate source");
        data.Add("two","[Verse: Ana]\n"+good);
        keep[4]=true;Check(data.Compare(w,keep,ct).Changed==0,"edited");
        keep[4]=false;Check(data.Compare(w,keep,ct).Changed==1&&w[4]=="ocean,","correction");
        data.Add("three",good.Replace("ocean","mountain"));w[4]="fiction";
        Check(data.Compare(w,keep,ct).Changed==0,"disagreement");
        var chorus="first we come around so what you choose in spring today";
        string song=chorus+" again "+chorus+" so I can smile";
        var repeats=song.Split(' ');
        var multiple=new SingerCredits.Evidence();
        multiple.Add("publisher",song);
        multiple.Add("first",song.Replace("so what","sow what"));
        multiple.Add("second",song.Replace("so what","sow what"));
        Check(multiple.Compare(repeats,new bool[repeats.Length],ct).Changed==2&&repeats.Count(x=>x=="sow")==2&&repeats.Count(x=>x=="so")==1,"repeated two-thirds correction");
        var punctuation=new SingerCredits.Evidence();
        var typo="Theres a new idea waiting under the tree";
        punctuation.Add("one",typo);
        punctuation.Add("two",typo.Replace("Theres","there's"));
        punctuation.Add("three",typo.Replace("Theres","There’s"));
        var fix=typo.Split(' ');
        Check(punctuation.Compare(fix,new bool[fix.Length],ct).Changed==1&&fix[0]=="There’s","contraction correction");
        Check(!SingerCredits.HasLabel("merch store: https://example.org\nLyrics:\n"+typo),"bad credit");
        var source=new SingerCredits.Evidence();
        var p=new Singlight.Project{Artist="Ana/Ben",Title="R.I.P. (feat. Ben)",Duration=200};
        Singlight.Lyrics.GatherCredits(p,ct,(url,t)=>{
            if(url.Contains("/Ana-rip-lyrics"))return "<div data-lyrics-container='true'>"+good+"</div>";
            if(url.Contains("lirik.web.id"))return "<h1>Lirik Lagu Ana R I P</h1>"+good+"</article>";
            throw new System.IO.IOException();
        },source.Add);
        Check(source.Compare(w,keep,ct).Changed==1,"unlabelled fallback");
        string he="אור חדש מעל העיר עוד מעט יאיר הבוקר";
        var h=(he+" "+he.Replace("העיר","טעות")).Split(' ');
        var repeat=new SingerCredits.Evidence();
        foreach(var site in new[]{"a","b"})repeat.Add(site,he+"\n"+he);
        Check(repeat.Compare(h,new bool[h.Length],ct).Changed==1&&h[11]=="העיר","repeat");
        Check(repeat.Compare(w,keep,ct).Sources==0,"wrong track");
        try{repeat.Compare(h,new bool[h.Length],new CancellationToken(true));throw new Exception("cancel");}catch(OperationCanceledException){}
        Console.WriteLine("PASS online word checks, plain provider fallback, conflict, duplicates, edited words, Hebrew repeats, wrong song and cancellation");
    }
    static void ParagraphChecks(){
        var ct=CancellationToken.None;
        string[] lines={"we follow the water","past the harbour lights","we follow the water","home before the dawn"};
        string plain=String.Join(" ",lines);
        string sheet=lines[0]+"\r\n"+lines[1]+"\r\n \r\n"+lines[2]+"\r\n"+lines[3];
        Func<string,int[]> find=s=>SingerCredits.Paragraphs(plain.Split(' '),new[]{s},ct);
        Check(find(sheet).SequenceEqual(new[]{8}),"plain stanzas / repeated line");
        Check(!find(String.Join("\n",lines)).Any()&&!find(String.Join("\n\n",lines)).Any(),"ordinary and double-spaced lines");
        Check(find("[Verse]\n"+lines[0]+"\n[Chorus]\n"+lines[1]+"\n(Bridge)\n"+lines[2]+"\n"+lines[3]).SequenceEqual(new[]{4,8}),"uncredited headings");
        Check(find(Singlight.Lyrics.GeniusRaw("<div data-lyrics-container='true'><p>"+lines[0]+"<br>"+lines[1]+"</p><p>"+lines[2]+"<br>"+lines[3]+"</p></div>")).SequenceEqual(new[]{8}),"HTML paragraphs");
        Check(!find("a different track\n\nwe follow the water").Any(),"unrelated source");
        Check(!find(lines[0]+"\n[00:06.00]\n"+String.Join(" ",lines.Skip(1))).Any(),"silence is not a stanza");
        string hebrew="מחר נצא לדרך נלך ביחד עד הבית";
        Check(SingerCredits.Paragraphs(hebrew.Split(' '),new[]{"[בית א]\nמחר נצא לדרך\n[פזמון]\nנלך ביחד עד הבית"},ct).SequenceEqual(new[]{3}),"Hebrew sections");
        var p=new Singlight.Project{Title="paragraph fixture",Artist="A",Duration=15,Folder=Singlight.Studio.Temp()};
        try{
            for(int i=0;i<4;i++)p.Lines.Add(new Singlight.Line(i*3,i*3+2.5,lines[i]));
            SingerCredits.Capture(p.Artist,p.Title,sheet);
            p.Save();
            var reload=Singlight.Studio.Json().Deserialize<Singlight.Project>(System.IO.File.ReadAllText(p.PathFor("Song.singlight")));
            var a=Arrangement.Create(reload);
            Check(a.Words[8].BreakBefore&&a.Words.Count(w=>w.BreakBefore)==1,"paragraph in saved project");
            var lrc=System.IO.File.ReadAllText(p.PathFor("Lyrics.lrc")).Replace("\r","");
            Check(lrc.Contains("\n\n")&&Singlight.Studio.ImportText(lrc,p.Duration).Count==4,"LRC spacing");
            a.Words[8].BreakBefore=false;a.Words[8].BreakEdited=true;
            a.Words[3].BreakBefore=true;
            Check(a.AddParagraphs(new[]{0,4,8})==1&&a.Words[3].BreakBefore&&!a.Words[8].BreakBefore&&a.AddParagraphs(new[]{4})==0,"respect joins and splits");
        }finally{Singlight.Studio.Cleanup(p.Folder);}
        Console.WriteLine("PASS first import, blank lines, headings, HTML, Hebrew, repeats, manual joins and LRC roundtrip");
    }
    static void VocalTimingChecks(){
        var levels=new double[150];
        for(int i=0;i<150;i++)if(i<32||i>=50)levels[i]=.2;
        var line=new Singlight.Line(0,3,"one two"){Marks=new[]{0.0,1.0/3}};
        var p=new Singlight.Project{Duration=3};p.Lines.Add(line);
        Singlight.VocalAlignment.Apply(p,levels,null,CancellationToken.None);
        var copy=Singlight.Studio.Json().Deserialize<Singlight.Project>(Singlight.Studio.Json().Serialize(p));
        var a=Arrangement.Create(copy);
        Check(a.Words[0].End>.64&&a.Words[0].End<.76&&a.Words[1].Start==1&&a.Words[1].End==3,"rest and held note after project round trip");
        Check(Singlight.VocalAlignment.Release(new double[150],0,3)==3,"no evidence");
        p.LyricSource="Imported LRC";line.Releases=null;
        Check(Singlight.VocalAlignment.Apply(p,levels,null,CancellationToken.None)==0&&line.Releases==null,"explicit word timestamps");
        p.LyricSource=null;line.Check="Edited";
        Check(Singlight.VocalAlignment.Apply(p,levels,null,CancellationToken.None)==0,"edited line");
        var t=new[]{0.0,1.4,3.0};
        var notes="ONE|TWO".Select((c,i)=>new Singlight.VocalAlignment.Peak{Letter=c,Confidence=.98,Time=.25*i+.08}).ToArray();
        Singlight.VocalAlignment.Align(new[]{"one","two"},t,notes,false);
        Check(t[1]>.95&&t[1]<1.13&&t[0]==0&&t[2]==3,"word peak alignment");
        var grid=new Singlight.Line(0,6,"A bright light returns again"){Check="Review",Marks=new[]{0.0,.2,.4,.6,.8}};
        var track=new Singlight.Project{Duration=6};track.Lines.Add(grid);
        var voice=new double[300];
        for(int i=0;i<190;i++)voice[i]=.2;
        for(int i=294;i<300;i++)voice[i]=.12;
        Check(Singlight.VocalAlignment.Apply(track,voice,null,CancellationToken.None)==1&&grid.EstimatedMarks&&grid.B>3.8&&grid.B<4,"uniform review grid excludes rest and next pickup");
        Check(Singlight.VocalAlignment.Release(Enumerable.Repeat(.1,300).ToArray(),0,6)==6,"long sustained note");
        Check(!Singlight.VocalAlignment.Grid(new[]{0.0,.3,.9,1.2}),"nonuniform timing protected");
        Console.WriteLine("PASS isolated vocal release, sustained words, editable projects, protected marks and letter matching");
    }
    sealed class MockSounds : ISoundSwitch {
        internal bool Value,Disposed;
        internal int Writes;
        public bool Muted{get{return Value;}set{Writes++;Value=value;}}
        public void Dispose(){Disposed=true;}
    }
    static void QuietChecks(){
        var id=Guid.NewGuid().ToString("N");
        using(var quit=new ManualResetEvent(false))
        using(var app=new RecordingQuiet(id))
        using(var observer=new RecordingQuiet(id)){
            var channel=new MockSounds();
            var worker=new Thread(delegate(){observer.Serve(quit,()=>channel);});
            worker.IsBackground=true;worker.Start();
            try{
                Check(app.Send(true)&&channel.Value&&channel.Writes==1,"mute Windows sounds for take");
                Check(app.Send(false)&&!channel.Value&&channel.Disposed&&channel.Writes==2,"restore on stop or abandoned start");
                channel=new MockSounds{Value=true};
                Check(app.Send(true)&&app.Send(false)&&channel.Value&&channel.Writes==0&&channel.Disposed,"preserve existing mute");
                channel=null;
                Check(!app.Send(true),"missing endpoint leaves sound unchanged");
                channel=new MockSounds();
                Check(app.Send(true)&&channel.Value,"subsequent recording after missing device");
                channel.Value=false;
                Check(app.Send(false)&&channel.Writes==1,"respect manual unmute");
                channel=new MockSounds();
                Check(app.Send(true)&&channel.Value,"record before unexpected exit");
            }finally{quit.Set();Check(worker.Join(2000),"observer exit");}
            Check(channel.Disposed&&!channel.Value&&channel.Writes==2,"restore on application exit");
        }
        Console.WriteLine("PASS recording alert mute, previous state, unavailable output and exit recovery");
    }
    static void VocalBalanceChecks(){
        const int r=Audio.Rate;
        var voice=new float[2*r];
        var backing=new float[2*r];
        for(int i=0;i<r;i++){
            double tone=Math.Sin(2*Math.PI*200*i/r);
            double amplitude=i<r/4?.03:i<r/4+1440?.49:.24;
            voice[2*i]=(float)(tone*amplitude);
            voice[2*i+1]=-.75f*voice[2*i];
            backing[2*i]=backing[2*i+1]=(float)(.19*tone);
        }
        var before=(float[])voice.Clone();
        VocalBalance.Soften(voice,2,0);
        Check(before.SequenceEqual(voice),"attack bypass");
        VocalBalance.Soften(voice,2,1);
        int hit=2*(r/4+60);
        Check(voice[hit]>.23&&voice[hit]<.37,"sudden loud onset reduced");
        Check(voice.Take(r/3).SequenceEqual(before.Take(r/3))&&voice.Skip(r).SequenceEqual(before.Skip(r)),"quiet and sustained vocal unchanged");
        for(int i=0;i<voice.Length;i+=2)
            Check(Math.Abs(voice[i]*.75+voice[i+1])<1e-6&&Math.Abs(voice[i])<=Math.Abs(before[i]),"linked stereo attack");
        var ride=VocalBalance.Ride(voice,2,backing,0,r,1,1);
        Check(ride.All(g=>g<=1&&g>.55)&&VocalBalance.Gain(ride,r/4)<.85,"anticipate strong entrances without boosting "+VocalBalance.Gain(ride,r/4)+" min "+ride.Min()+" max "+ride.Max());
        Check(VocalBalance.Ride(voice,2,backing,0,r,1,0)==null,"blend off");
        Check(VocalBalance.Ride(voice,2,new float[2*r],0,r,1,1).All(g=>g==1),"silent backing");
        var quiet=Enumerable.Repeat(.018f,r).ToArray();
        Check(VocalBalance.Ride(quiet,1,backing,-240,r,1,1).All(g=>g==1),"leave quiet singer alone");
        var late=VocalBalance.Ride(voice,2,backing,r-241,r,1,1);
        Check(VocalBalance.Gain(late,r-1)==1&&VocalBalance.Gain(late,-1)==1,"offset beyond accompaniment");
        Console.WriteLine("PASS abrupt vocal attacks, stereo link, phrase balance, offsets and quiet vocals");
        // A constant singer over three backing levels, then a long room tail.
        var lead=new float[8*r];var bed=new float[18*r];
        for(int i=0;i<lead.Length;i++){
            double tone=Math.Sin(2*Math.PI*500*i/r);
            lead[i]=(float)(tone*(i<6*r?.09:.003));
            bed[2*(i+r)]=bed[2*(i+r)+1]=(float)(tone*(i<2*r?.04:i<4*r?.1:.22));
        }
        var phrases=VocalBalance.Phrases(lead,1,bed,r,9*r);
        var curve=VocalBalance.Ride(lead,1,bed,r,9*r,1,.4,phrases);
        Check(VocalBalance.Gain(curve,r)<.8&&VocalBalance.Gain(curve,5*r)>1.2,"follow arrangement in both directions");
        var entranceOnly=VocalBalance.Ride(lead,1,bed,r,9*r,1,.4);
        Check(Math.Abs(VocalBalance.Gain(curve,3*r)-VocalBalance.Gain(entranceOnly,3*r))<.01,"neutral phrase retains entrance control");
        Check(VocalBalance.Gain(curve,7*r)==VocalBalance.Gain(entranceOnly,7*r),"no lift in quiet gap");
        var jumps=curve.Zip(curve.Skip(1),(a,b)=>Math.Abs(a-b)).ToArray();
        Check(curve.All(g=>g>.5&&g<1.6)&&jumps.Max()<.015,"smooth bounded phrase ride "+jumps.Max()+" at "+Array.IndexOf(jumps,jumps.Max())+" range "+curve.Min()+" "+curve.Max());
        Check(VocalBalance.Ride(lead,1,bed,r,9*r,1,0,phrases)==null,"phrase balance off");
        Check(VocalBalance.Phrases(lead,1,new float[16*r],0,8*r)==null&&VocalBalance.Phrases(new float[8*r],1,bed,-r,9*r)==null,"no balance from missing source");
        var page=VocalBalance.Ride(lead.Skip(4*r).Take(2*r).ToArray(),1,bed,5*r,9*r,1,.4,phrases,4*r);
        Check(Math.Abs(VocalBalance.Gain(page,r)-VocalBalance.Gain(curve,5*r))<1e-6,"preview uses take-wide phrase position");
        Console.WriteLine("PASS phrase balance, preview continuity, rests and blend bypass");
    }
    static void ReleaseAndRoomChecks(){
        const int r=Audio.Rate;
        var score=new Arrangement{Words=new[]{new PartWord{Start=1,End=2},new PartWord{Start=6,End=7}}};
        var source=new float[7*r];
        for(int i=0;i<source.Length;i++){
            double time=i/(double)r;
            if((time>=1&&time<4.1)||time>5)
                source[i]=(float)(.1*Math.Sin(2*Math.PI*210*time));
        }
        var gate=LyricGate.Create(score,3);
        var cfg=new Settings{Lyrics=gate,Trim=false,Bypass=true,Reduction=0};
        var result=Master.Render(source,null,cfg,n=>{});
        Check(result.Vocal.Skip(r).Take(3*r).SequenceEqual(source.Skip(r).Take(3*r)),"preserve extended vowel");
        Check(result.Vocal.Skip(5*r).Take(r/3).All(x=>x==0),"do not reopen for unrelated audio");
        var page=new float[r];Array.Copy(source,r*3,page,0,r);
        cfg.GuideOffset=3*r;
        Check(Master.Render(page,null,cfg,n=>{},result).Vocal.SequenceEqual(page),"use resolved release on preview page");
        // Compare identical denoising with and without the resolved hold.
        var held=result.ResolvedGate;
        var testTone=(float[])source.Clone();
        var random=new Random(556);
        for(int i=r;i<4*r;i++){
            bool consonant=i>=3*r&&i<3*r+r/4;
            testTone[i]+=(float)((random.NextDouble()-.5)*(consonant?.08:.004));
        }
        var mask=new VoiceMask();
        var normal=mask.Clean(testTone,.3,n=>{});
        var fixedTail=mask.Clean(testTone,.3,n=>{},null,held,0,.07);
        Check(normal.Take(r*2-r/10).SequenceEqual(fixedTail.Take(r*2-r/10))&&
              normal.Skip(3*r+r/10).Take(r/20).SequenceEqual(fixedTail.Skip(3*r+r/10).Take(r/20)),
              "preserve lyric and clear consonant inside hold");
        double prior=0,after=0,low=0,lowAfter=0;
        for(int i=5*r/2;i<5*r/2+r/4;i++){
            prior+=Math.Pow(normal[i+1]+normal[i-1]-2*normal[i],2);
            after+=Math.Pow(fixedTail[i+1]+fixedTail[i-1]-2*fixedTail[i],2);
            low+=normal[i]*source[i];lowAfter+=fixedTail[i]*source[i];
        }
        Check(after<.2*prior&&Math.Abs(lowAfter/low-1)<.001,"clean treble without shortening note");
        Check(held.HeldTails(5*r/2,480,20).All(x=>x==1)&&gate.HeldTails(0,480,20)==null,
              "same tail on preview page and no cleanup without extended hold");
        Console.WriteLine("PASS held-note rustle, vowel and consonant protection, preview clock");
        var other=(float[])source.Clone();gate.Apply(other,1,0);
        Check(other.Skip(3*r).Take(r).All(x=>x==0),"other takes retain their own mute windows");
        // A new backing note is also periodic. It must not inherit the
        // singer's release or keep the mic open until the time limit.
        var spill=new float[7*r];
        var music=new float[2*spill.Length];
        for(int i=r;i<5*r;i++){
            double t=i/(double)r;
            float piano=(float)(.08*Math.Sin(2*Math.PI*278*t));
            if(t<2)spill[i]=(float)((t<1.75?.095:.009)*Math.Sin(2*Math.PI*178*t));
            else{
                spill[i]=piano*.5f;
                music[2*i]=music[2*i+1]=piano;
            }
        }
        cfg.GuideOffset=0;
        var oldSpill=(float[])spill.Clone();var oldMusic=(float[])music.Clone();
        var only=Master.Render(spill,null,cfg,n=>{}).Vocal;
        Check(only.Skip(3*r).Take(2*r).All(x=>x==0),"new note cannot hold the gate open");
        var fixedTake=Master.Render(spill,music,cfg,n=>{});
        Check(fixedTake.Vocal.Skip(2*r+r/20).Take(2*r).All(x=>x==0)&&
            fixedTake.Vocal.Take(r+r/2).SequenceEqual(spill.Take(r+r/2))&&
            fixedTake.Mix.Skip(6*r).Take(r).Any(x=>x!=0),"backing attack stays in music only");
        Check(spill.SequenceEqual(oldSpill)&&music.SequenceEqual(oldMusic),"mute leaves both sources untouched");
        var rest=new float[r];Array.Copy(spill,3*r,rest,0,r);
        var offset=cfg.Copy();offset.GuideOffset=3*r;
        Check(Master.Render(rest,null,offset,n=>{},fixedTake).Vocal.All(x=>x==0),"same mute on a preview page");
        var open=cfg.Copy();open.Lyrics=null;
        Check(Master.Render(spill,null,open,n=>{}).Vocal.SequenceEqual(spill),"mic mute off");
        Console.WriteLine("PASS mute ignores new backing pitches and monitor attacks, including preview and bypass");
        var fx=Effects.Preset(0);fx.Reverb=fx.Width=fx.Echo=0;
        int ch;Check(VocalProcessor.Space(source,fx,out ch)==source&&ch==1,"zero room is dry");
        fx.Reverb=11;var wet=VocalProcessor.Space(source,fx,out ch);
        double room=0,direct=0;
        for(int i=0;i<source.Length;i++){
            double delta=wet[2*i]-source[i];room+=delta*delta;direct+=source[i]*source[i];
        }
        Check(ch==2&&room>direct*.00001&&room<direct*.012,"subtle room energy");
        Console.WriteLine("PASS sustained releases, muted gaps, preview continuity and room level");
        MatchEffectsChecks();
    }
    static void LyricGateChecks(){
        const int r=Audio.Rate,ms=r/1000;
        var song=new Arrangement{Words=new[]{
            new PartWord{Start=1,End=2},new PartWord{Start=2.9,End=3},
            new PartWord{Start=5,End=6}}};
        var gate=LyricGate.Create(song,3);
        var source=Enumerable.Repeat(1f,7*r).ToArray();
        var x=(float[])source.Clone();
        gate.Apply(x,1,0);
        Check(x[500*ms]==0&&Math.Abs(x[640*ms]-.5)<1e-5&&x[750*ms]==1,"gentle pickup before the word");
        Check(x.Skip(750*ms).Take(2550*ms).All(v=>v==1),"no dip during a quick breath");
        Check(Math.Abs(x[3450*ms]-.5)<1e-5&&x.Skip(3600*ms).Take(950*ms).All(v=>v==0),"release then silence");
        var page=Enumerable.Repeat(1f,2*r*2).ToArray();
        gate.Apply(page,2,3100*ms);
        for(int i=0;i<2*r;i++)Check(page[2*i]==x[3100*ms+i]&&page[2*i+1]==page[2*i],"stereo preview offset");
        var tail=(float[])x.Clone();
        gate.Apply(tail,1,0,LyricGate.TailMargin);
        Check(tail.SequenceEqual(x),"tail cleanup leaves vocal fade intact");
        var cfg=new Settings{Lyrics=gate,Trim=false,Bypass=true,AutoTiming=true,Reduction=0};
        var render=Master.Render(source,null,cfg,n=>{});
        Check(render.Vocal.SequenceEqual(x)&&source.All(v=>v==1),"auto timing applies one fade and keeps original");
        Check(Master.Render(source,null,cfg,n=>{},render).Vocal.SequenceEqual(x),"same fade in preview");
        Console.WriteLine("PASS early mic opening, sustained endings, short breaths, quiet gaps and preview");
    }
    static void PlaybackChecks(){
        Check(Studio.NearestPage(57,464,4)==0&&Studio.NearestPage(58,464,4)==1&&
            Studio.NearestPage(174,464,4)==2&&Studio.NearestPage(290,464,4)==3&&
            Studio.NearestPage(-100,464,4)==0&&Studio.NearestPage(600,464,4)==3,"tab handle detents");
        var loopData=new[]{.9f,.1f,.2f,.3f,.8f};
        var monoLoop=new byte[22];
        Device.PackSelection(loopData,null,1,3,3,monoLoop,1);
        var stereoLoop=new byte[44];
        var loopFeed=new LiveFeed(loopData,null,new Result{Vocal=loopData},false,1);
        Device.PackSelection(loopData,loopFeed,2,6,6,stereoLoop,1);
        for(int j=0;j<11;j++){
            int expected=(int)Math.Round(loopData[1+(2+j)%3]*32767);
            Check(BitConverter.ToInt16(monoLoop,j*2)==expected&&BitConverter.ToInt16(stereoLoop,j*4)==expected&&
                BitConverter.ToInt16(stereoLoop,j*4+2)==expected,"selection wraps between frames without padding");
        }
        loopFeed.Close();
        Check(Studio.PageNotch(58,40,464,4,-1)==-1&&Studio.PageNotch(109,90,464,4,-1)==-1&&
            Studio.PageNotch(111,109,464,4,-1)==1&&Studio.PageNotch(125,111,464,4,1)==1&&
            Studio.PageNotch(127,125,464,4,1)==-1&&Studio.PageNotch(134,96,464,4,-1)==1&&
            Studio.PageNotch(96,134,464,4,-1)==1,"center notch capture, hysteresis and fast crossings");
        var tick=FinishTone.ClickWave();
        int peakTick=Enumerable.Range(0,(tick.Length-44)/2).Max(i=>Math.Abs((int)BitConverter.ToInt16(tick,44+2*i)));
        Check(tick.Length==7100&&peakTick==1226,"Switch 4 click at full level");
        const int r=Audio.Rate,n=5*r;
        var stereo=new float[r*2];
        for(int i=0;i<r;i++){
            stereo[2*i]=(float)(.55*Math.Sin(i*2*Math.PI*310/r));
            stereo[2*i+1]=stereo[2*i]*-.5f;
        }
        stereo[r]=2;stereo[r+1]=-1;
        Master.MasterMix(stereo);
        Check(stereo.All(v=>Math.Abs(v)<=.876)&&stereo.Any(v=>Math.Abs(v)>.2)&&
            Enumerable.Range(0,r).All(i=>Math.Abs(stereo[2*i]+2*stereo[2*i+1])<.00001),"master mix linked peaks and channel balance");
        var rng=new Random(752);
        var song=new float[2*n];var dry=new float[n];var captured=new float[n];
        for(int i=0;i<n;i++){
            double t=i/(double)r;
            float v=(float)(.08*Math.Sin(2*Math.PI*(190*t+7*t*t))+.14*(rng.NextDouble()-.5));
            song[2*i]=song[2*i+1]=v;
            dry[i]=(float)(.09*Math.Sin(2*Math.PI*(190*t+7*t*t)+.65*Math.Sin(24*t)));
            if(i>=671)captured[i]=-.27f*song[2*(i-671)]+(float)(.002*(rng.NextDouble()-.5));
        }
        var audio=new PartAudio{Original=song};
        var reference=audio.PlaybackReference(0);
        Check(!PlaybackCheck.Scan(dry,0,reference).Found,"independent singing at the same pitch");
        Check(!PlaybackCheck.Scan(new float[n],0,reference).Found,"silent take");
        var leaked=new KeptVocal{Recorded=true,Raw=captured,File="song"};
        var clean=new KeptVocal{Recorded=true,Raw=dry,File="song"};
        var silent=new KeptVocal{Recorded=true,Raw=new float[n],File="song"};
        var arr=new Arrangement{Words=new[]{new PartWord{Start=1,End=4}}};
        var before=(float[])captured.Clone();
        var rejected=TakeComp.Combine(silent,new[]{leaked},arr,null,reference);
        Check(leaked.Blocked(r,4*r)&&rejected.Replaced==0&&rejected.Samples.All(v=>v==0),"reject playback donor");
        var missing=TakeComp.Combine(leaked,new[]{silent},arr,null,reference);
        Check(missing.Samples.Skip(r).Take(3*r).All(v=>v==0),"leave a gap without a clean take");
        var fixedTake=TakeComp.Combine(leaked,new[]{clean},arr,null,reference);
        Check(fixedTake.Replaced==1&&Math.Abs(fixedTake.Samples[2*r+30])>1e-5&&captured.SequenceEqual(before),"replace playback without changing raw");
        var room=new float[n];var direct=new float[n];
        for(int i=0;i<n;i++){
            direct[i]=song[2*i]*.34f;
            room[i]=direct[i]+.43f*dry[i];
        }
        var singer=new KeptVocal{Recorded=true,Raw=room,File="song"};
        singer.Inspect(reference);
        Check(singer.Leakage.Found,"mixed speaker fixture triggers normal playback guard");
        singer.Inspect(reference,true);
        Check(!singer.Leakage.Found&&singer.Leakage.Protect(room).SequenceEqual(room),"keep singer over speaker bleed");
        var kept=TakeComp.Combine(singer,new KeptVocal[0],arr,null,reference,true);
        Check(kept.Samples.SequenceEqual(room),"Best take keeps the speaker recording");
        singer.Inspect(reference);
        Check(singer.Leakage.Found,"switching back rechecks the same input");
        Array.Copy(room,2*r,direct,2*r,r);
        var guard=PlaybackCheck.Scan(direct,0,reference,true);
        Check(guard.Overlaps(r,r+1)&&guard.Overlaps(4*r,4*r+1)&&!guard.Overlaps(2*r+r/4,3*r-r/4),"block direct copies without bridging a sung phrase");
        Console.WriteLine("PASS speaker bleed, direct copies, separate phrases, Best take and mode switching");
        Console.WriteLine("PASS recorded playback, matching pitch, clean replacement, silent fallback and raw preservation");
    }
    static void EntranceChecks(){
        const int r=Audio.Rate,ms=r/1000;
        var current=new KeptVocal{File="song",Raw=new float[9*r]};
        var other=new KeptVocal{File="song",Raw=new float[9*r]};
        // Identical long note except for a missed pickup on the selected take.
        for(int i=820*ms;i<8*r;i++){
            float sample=(float)(.10*Math.Sin(2*Math.PI*220*i/r));
            other.Raw[i]=sample;
            if(i>=1250*ms)current.Raw[i]=sample;
        }
        var arrangement=new Arrangement{Words=new[]{new PartWord{Start=1,End=8}}};
        var guide=Enumerable.Repeat((byte)116,450).ToArray();
        var pick=TakeComp.Combine(current,new[]{other},arrangement,guide);
        Check(pick.Replaced==1&&pick.Samples[880*ms]==other.Raw[880*ms]&&current.Raw[880*ms]==0,"prefer complete early pickup on a long line");
        Check(TakeComp.Combine(other,new[]{current},arrangement,guide).Replaced==0,"keep stronger entrance");
        other.From=1100*ms;other.To=9*r;
        Check(TakeComp.Combine(current,new[]{other},arrangement,guide).Replaced==0,"respect donor trim");
        other.From=other.To=-1;
        other.Repairs.Add(new VocalEdit(2*r,3*r,.5));
        var repaired=TakeComp.Combine(current,new[]{other},arrangement,guide);
        Check(repaired.Samples[2*r+452]==other.Raw[2*r+452]*.5f,"carry donor repair once");
        current.Repairs.Add(new VocalEdit(4*r,4*r+30));
        Check(TakeComp.Combine(current,new[]{other},arrangement,guide).Replaced==0,"protect edited phrase");
        var x=(float[])other.Raw.Clone();x[r/3]=.08f;
        int at=VocalBalance.FindFirstVoice(x,.07);
        Check(at==820*ms,"ignore isolated tap when finding first note");
        var page=x.Skip(200*ms).Take(r).ToArray();
        VocalBalance.EaseLeadIn(x,at,0,.22);
        VocalBalance.EaseLeadIn(page,at,200*ms,.22);
        Check(x[r/3]<.01&&x.Skip(at).SequenceEqual(other.Raw.Skip(at)),"clean lead-in without fading first note");
        Check(x.Skip(200*ms).Take(r).SequenceEqual(page),"preview lead-in uses take clock");
        for(int i=0;i<r/2;i++)x[i]=(float)(.006*Math.Sin(2*Math.PI*220*i/r));
        Check(VocalBalance.FindFirstVoice(x,.07)==0,"protect softly sung pickup");
        Console.WriteLine("PASS first notes, quiet pickups, donor trims, repairs, preview and tap control");
    }
    static void PunchChecks(){
        const int r=Audio.Rate,ms=r/1000;
        var original=Enumerable.Range(0,6*r).Select(i=>(float)(.11*Math.Sin(i*2*Math.PI*180/r))).ToArray();
        var safety=(float[])original.Clone();
        var patch=new float[5*r];
        var plan=new PunchSession(original,2*r,4*r,6*r,true);
        Check(plan.Cue==2*r&&plan.Stitch(patch,2*r)==null,"no silent punch");
        for(int i=0;i<patch.Length;i++)patch[i]=(float)(.003*Math.Sin(i*2*Math.PI*60/r));
        Check(plan.Stitch(patch,2*r)==null,"constant room tone rejected");
        var soft=new float[4*r];
        for(int i=2*r;i<soft.Length;i++)soft[i]=(float)(.0011*Math.Sin(i*.02));
        var quietJoin=plan.Stitch(soft,2*r);
        Check(quietJoin!=null&&Math.Abs(quietJoin.Samples[2*r+5000])<.002,"soft correction after quiet count-in");
        Check(plan.Clip(new float[4*r],2*r)==null&&plan.Clip(original.Take(r).ToArray(),2*r)==null,
            "never publish empty microphone or count-in");
        var tiny=plan.Clip(soft.Take(2*r+1800).ToArray(),2*r);
        Check(tiny.Origin==4*r&&tiny.PunchClip&&tiny.Raw.Length==8000&&
            tiny.Raw.Take(1800).SequenceEqual(soft.Skip(2*r).Take(1800))&&tiny.Raw.Skip(1800).All(v=>v==0),
            "partial capture keeps short correction aligned");
        var spare=plan.Clip(original,2*r-480);
        Check(spare.Origin==4*r&&spare.Raw.SequenceEqual(original.Skip(2*r+480).Take(2*r)),
            "punch clip excludes count-in and overrun with latency");
        Console.WriteLine("PASS quiet punch-in, empty capture, short correction and clip bounds");
        Array.Clear(patch,0,patch.Length);
        int offset=40*ms;
        for(int i=2*r;i<4*r;i++)patch[i+offset]=-original[i];
        var join=plan.Stitch(patch,2*r-offset);
        Check(join.Origin==2*r&&join.Samples.Length==original.Length&&original.SequenceEqual(safety),"immutable punch source");
        Check(join.Samples.Take(2*r).SequenceEqual(original.Take(2*r))&&join.Samples.Skip(4*r).SequenceEqual(original.Skip(4*r)),"no change outside selection");
        Check(join.Samples[2*r+7]==original[2*r+7]||Math.Abs(join.Samples[2*r+7]-original[2*r+7])<.0001,"smooth join");
        Check(Math.Abs(join.Samples[3*r+60]+original[3*r+60])<.00001,"calibrated punch clock");
        var shorter=new PunchSession(original,2*r,3*r,9*r,false).Stitch(patch,2*r-offset);
        Check(shorter.From>3*r&&shorter.To<7*r&&shorter.Samples.Skip(5*r).SequenceEqual(original.Skip(5*r)),"preserve waiting and stopping time");
        var late=new PunchSession(original,2*r,9*r,11*r,true).Stitch(patch,7*r-offset);
        Check(late.Samples.Length==9*r&&late.Samples.Take(6*r).SequenceEqual(original)&&late.Samples.Skip(6*r).Take(r).All(x=>x==0),"record missing ending");
        var early=new PunchSession(original,2*r,0,r,true);
        Check(early.Cue==0&&early.Stitch(patch,-2*r-offset).Samples.Skip(2*r).SequenceEqual(original),"punch before previous take");
        Console.WriteLine("PASS punch-in clock, lead-in, crossfades, silent rollback, early and late joins");
    }
    static void OptionalHebrewChecks(){
        string prior=Singlight.Studio.Home;
        var root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"SinglightTiming-"+Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
        try{
            Singlight.Studio.Home=root;
            var job=new Singlight.Studio();
            int requests=0;
            Action<Singlight.Studio,string> incomplete=(j,path)=>{
                requests++;System.IO.File.WriteAllBytes(path,new byte[]{0,1,2});
            };
            bool rejected=false;
            try{Singlight.HebrewTiming.Resolve(job,root,incomplete);}
            catch(System.IO.InvalidDataException){rejected=true;}
            Check(rejected&&requests==1&&System.IO.Directory.GetFiles(root).Length==0,"incomplete model rejected and cleaned up");
            using(var cancel=new CancellationTokenSource()){
                job.Cancel=cancel.Token;bool aborted=false;
                try{Singlight.HebrewTiming.Resolve(job,root,(j,path)=>{incomplete(j,path);cancel.Cancel();});}
                catch(OperationCanceledException){aborted=true;}
                Check(aborted&&System.IO.Directory.GetFiles(root).Length==0,"cancel clears partial Hebrew timing file");
            }
        }finally{
            Singlight.Studio.Home=prior;
            System.IO.Directory.Delete(root);
        }
        Console.WriteLine("PASS automatic Hebrew timing download, invalid transfer and cancellation");
    }
    static void QuietEndingChecks(){
        double gate;
        var levels=Enumerable.Repeat(8.0,300).ToList();
        levels[140]=3500;
        Check(Singlight.Timing.FadeEnd(levels,110,out gate)<0,"isolated click");
        Check(Singlight.Timing.FadeEnd(Enumerable.Repeat(310.0,300).ToList(),110,out gate)<0,"stationary bleed");
        levels[140]=8;
        for(int i=150;i<182;i++)levels[i]=270;
        int end=Singlight.Timing.FadeEnd(levels,110,out gate);
        Check(end>181&&end<=200,"quiet singing");
        string chorus="we dance in the light";
        var earlier=new[]{new Singlight.Line(2,5,chorus)}.ToList();
        var words="we dance on the light".Split(' ');
        var tokens=words.Select((w,i)=>new Singlight.Studio.Token{text=" "+w,t_dtw=765+i*30,p=.95}).ToList();
        var reading=new Singlight.Studio.Result{transcription=new[]{new Singlight.Studio.Phrase{
            text=String.Join(" ",words),tokens=tokens}}.ToList()};
        Func<int> count=()=>Singlight.Timing.FadeLines(reading,earlier,0,5.5,end*.05,levels,gate,chorus).Count;
        Check(count()==0,"insufficient matching words");
        earlier.Insert(0,new Singlight.Line(0,1.9,"we dance on water"));
        var extra=Singlight.Timing.FadeLines(reading,earlier,0,5.5,end*.05,levels,gate,chorus);
        Check(extra.Count==1&&extra[0].Text==chorus&&extra[0].Check=="Review"&&
              extra[0].A>=7.45&&extra[0].A<7.6&&extra[0].B<9.3&&Singlight.Timing.Valid(extra[0],5),"quiet phrase consensus and boundaries");
        foreach(var token in tokens)token.p=.22;
        Check(count()==0,"low confidence");
        foreach(var token in tokens)token.p=.95;
        for(int i=150;i<182;i++)levels[i]=0;
        Check(count()==0,"no vocal support");
        Console.WriteLine("PASS quiet repeats, bounded attacks, corroboration, silence, clicks and steady leakage");
    }
    static void ExportBrandChecks(){
        Check(VideoBrand.HoldSeconds==7&&VideoBrand.FadeFrames==24&&VideoBrand.Fade(1)<.01&&
            VideoBrand.Fade(24)>.99&&Enumerable.Range(1,24).All(i=>VideoBrand.Fade(i)>VideoBrand.Fade(i-1)),
            "smooth post-song fade and full QR hold");
        bool old=Preferences.Data.HideVideoBranding;
        try{
            foreach(bool hide in new[]{true,false}){
                Preferences.Data.HideVideoBranding=hide;
                var body=new System.Windows.Controls.StackPanel();
                var option=Studio.VideoBrandingPicker(body);
                Check(option.IsChecked==!hide&&body.Children.Contains(option),"video branding preference");
            }
            foreach(var res in new[]{Studio.VideoResolution.HD,Studio.VideoResolution.FullHD,Studio.VideoResolution.UHD}){
                int density=res.Height==2160?2:1;
                var card=VideoBrand.Card(res.Width,res.Height,density);
                Check(card.ContentBounds.Contains(0,0)&&card.ContentBounds.Contains(res.Width/density-1,res.Height/density-1),"full-size end card");
            }
        }finally{Preferences.Data.HideVideoBranding=old;}
        Console.WriteLine("PASS export logo preference and QR end card at HD, Full HD and 4K");
    }
    static void StanzaChecks(){
        var song=new Singlight.Project{Duration=83,LyricSource="Test + recorded vocals",ParagraphTimes=new[]{3.0}};
        string[] rows={"One more step forward","Walk beside the river","Wait for the light","All the birds are flying home"};
        for(int pass=0;pass<2;pass++)for(int k=0;k<rows.Length;k++){
            double t=20+pass*40+k*4;
            int n=rows[k].Split(' ').Length;
            song.Lines.Add(new Singlight.Line(t,t+3.5,rows[k]){
                Check="Aligned",Marks=Enumerable.Range(0,n).Select(x=>x/(double)n).ToArray()
            });
        }
        var first=song.Lines[0];first.A=3;first.B=8;first.EstimatedMarks=true;first.Check="Review";
        var last=song.Lines[3];last.B=33.9;last.Marks=new[]{0,.25,.50,.88,.92,.96};
        var heard=new System.Collections.Generic.List<Singlight.VocalAlignment.Peak>();
        foreach(int k in new[]{0,3}){
            var words=rows[k].ToUpperInvariant().Split(' ');
            for(int j=0;j<words.Length;j++){
                double at=20+k*4+3.5*j/words.Length+.07;
                foreach(char c in words[j]+"|"){
                    heard.Add(new Singlight.VocalAlignment.Peak{Time=at,Letter=c,Confidence=.9});
                    at+=.064;
                }
            }
        }
        var levels=Enumerable.Repeat(.1,4200).ToArray();
        Func<int> repair=()=>Singlight.VocalAlignment.RepairStanzas(song,heard.ToArray(),levels,CancellationToken.None);
        first.Check="Edited";last.Check="Restored";
        Check(repair()==0&&first.A==3&&last.B==33.9,"manual stanza timings protected");
        first.Check="Review";last.Check="Aligned";
        song.LyricSource="Imported LRC";Check(repair()==0,"imported stanza timings protected");
        song.LyricSource="Test + recorded vocals";
        var backup=heard.ToArray();heard.Clear();
        Check(repair()==0,"no evidence for moving repeated lines");
        heard.AddRange(backup);
        song.Lines[1].A+=1.1;
        Check(repair()==0,"conflicting neighboring timestamps");
        song.Lines[1].A-=1.1;
        heard.AddRange(backup.Where(p=>p.Time<24).Select(p=>new Singlight.VocalAlignment.Peak{Time=p.Time-17,Letter=p.Letter,Confidence=p.Confidence}));
        Check(repair()==1&&first.A==3&&last.B==35.5&&last.Marks.Last()<.9,"respect an audible pickup and extend a squeezed ending");
        heard.RemoveRange(backup.Length,heard.Count-backup.Length);
        Check(repair()==1&&Math.Abs(first.A-20)<.001&&song.ParagraphTimes[0]==20&&repair()==0,"repair an early stanza once");
        Console.WriteLine("PASS repeated stanza anchors, compressed tails, protected edits and intentional pauses");
    }
    static void VocalRepeatChecks(){
        var song=new Singlight.Project{Duration=28,LyricSource="Catalog + recorded vocals"};
        var heard=new System.Collections.Generic.List<Singlight.Line>();
        foreach(double t in new[]{0.0,12.0}){
            song.Lines.Add(new Singlight.Line(t,t+4,"we begin"){Check="Aligned",Marks=new[]{0.0,.25}});
            song.Lines.Add(new Singlight.Line(t+4,t+7,"a little further now"){Check="Review",Marks=new[]{0.0,.25,.5,.75}});
            heard.Add(new Singlight.Line(t,t+2,"we begin"));
            heard.Add(new Singlight.Line(t+2,t+5,"a little farther now"){Marks=new[]{0.0,.15,.55,.85}});
        }
        song.Lines[3].Check="Publisher";
        Check(Singlight.VocalAlignment.ClockRepeats(song,heard)==0,"a single reading cannot move the clock");
        song.Lines[3].Check="Review";
        Check(Singlight.VocalAlignment.ClockRepeats(song,heard)==2&&song.Lines[0].B==2&&song.Lines[0].Marks[1]==.5&&
              song.Lines[1].A==2&&song.Lines[1].B==5&&song.Lines[1].Text=="a little further now","repeat clock and preceding anchors");
        Singlight.Studio.Check(song);
        song.Lines.Clear();
        var marks=new[]{0.0,.1,.2,.5,.6,.7,.8,.82,.84};
        var line=new Singlight.Line(1,7,"we sing now we sing now we sing now"){Marks=marks,Check="Aligned"};
        song.Lines.Add(line);
        var peaks=new System.Collections.Generic.List<Singlight.VocalAlignment.Peak>();
        for(int j=0;j<3;j++){
            int k=0;
            foreach(char ch in "WE|SING|NOW|")peaks.Add(new Singlight.VocalAlignment.Peak{Letter=ch,Time=1.045+2*j+.1*k++,Confidence=.94});
        }
        Check(Singlight.VocalAlignment.ClockLoops(song,peaks.Take(24).ToArray())==0,"missing vocal copy");
        line.Check="Edited";
        Check(Singlight.VocalAlignment.ClockLoops(song,peaks.ToArray())==0,"protected repeat");
        line.Check="Aligned";
        Check(Singlight.VocalAlignment.ClockLoops(song,peaks.ToArray())==1&&Math.Abs(line.A+line.Marks[6]*(line.B-line.A)-5)<.001,"collapsed hook timing");
        Console.WriteLine("PASS repeated clocks, independent vocal support, missing copies and protected lyrics");
    }
    static void ConnectedWordChecks(){
        var e=new double[100];
        var starts=new[]{0.0,.4,.9,1.5};
        e[6]=.5;
        Check(Singlight.VocalAlignment.RefineAttacks(e,new[]{"turn","it","up"},starts,.17)==0,"ignore transient");
        for(int i=10;i<80;i++)e[i]=.1;
        e[34]=e[35]=.015;
        Check(Singlight.VocalAlignment.RefineAttacks(e,new[]{"turn","it","up"},starts,.17)==2&&
            Math.Abs(starts[0]-.2)<.001&&Math.Abs(starts[1]-.72)<.001,"rest and sustained short-word onset");
        var p=new Singlight.Project{Duration=10,LyricSource="Automatic transcription"};
        string full="we can hear the night wind in the valley";
        var fused=new Singlight.Line(0,4,"we can hear the nightwind in the valley"){Check="Review",
            Marks=new[]{0.0,.1,.2,.3,.4,.6,.7,.8}};
        p.Lines.Add(fused);p.Lines.Add(new Singlight.Line(5,9,full));
        Check(Singlight.Lyrics.SplitJoinedWords(p,full+" and another line today",CancellationToken.None)==0,"unconfirmed split");
        string twice=full+" "+full;
        fused.Check="Edited";
        Check(Singlight.Lyrics.SplitJoinedWords(p,twice,CancellationToken.None)==0,"edited word preserved");
        fused.Check="Review";
        Check(Singlight.Lyrics.SplitJoinedWords(p,twice,CancellationToken.None)==1&&fused.Text==full&&
            Singlight.Timing.Valid(fused,9)&&fused.Marks[4]==.4&&fused.Marks[6]==.6&&fused.Detected.Contains("nightwind"),"confirmed split preserves adjacent marks");
        Console.WriteLine("PASS connected words, sustained energy, context agreement and isolated timing changes");
    }
    static void EstimateChecks(){
        var eta=new KaraokePane.CreationEstimate(true,false);
        Check(eta.TimeLeft(0)=="Estimating time…","no clock until duration is known");
        eta.Report(3,false,.5,272);
        eta.Report(30,false,9,272,50);
        eta.Report(57,false,17.5,272,100);
        eta.Report(57,false,21.6,272);
        Check(eta.TimeLeft(22).Contains("m"),"fast separation must leave time for transcription");
        eta.Report(59,false,25,272);
        int last=int.MaxValue,stable=0;
        for(int i=1;i<16;i++){
            int percent=100*i/16;
            double now=25+i*5+(i%2==0?-.5:.5);
            eta.Report(59+percent*16/100,false,now,272,percent);
            string display=eta.TimeLeft(now);
            var units=System.Text.RegularExpressions.Regex.Match(display,@"^About (\d+)(?:m (\d+)s| min| sec) left$");
            Check(units.Success,"no gaps in the transcription countdown");
            int seconds=int.Parse(units.Groups[1].Value)*(display.Contains("m")?60:1);
            if(units.Groups[2].Success)seconds+=int.Parse(units.Groups[2].Value);
            if(seconds==last)stable++;
            Check(seconds<=last&&seconds>5,"stable transcription countdown");
            last=seconds;
        }
        Check(stable>0,"small changes stay in the same time bucket");
        eta.Report(76,false,105,272);
        eta.Report(78,false,107,272,0,true);
        Check(eta.TimeLeft(200)=="Downloading timing…","no false ETA during a model download");
        eta.Report(78,false,230,272,0);eta.Report(78,false,235,272,50);
        eta.Report(79,false,240,272);
        var prefs=new Preferences();
        eta.Learn(prefs);
        Check(eta.TimeLeft(241)=="Finishing up…"&&prefs.ConversionRates.ContainsKey("separate0")&&
            !prefs.ConversionRates.ContainsKey("review")&&Math.Abs(prefs.ConversionRates["transcript"]-80.0/272)<.001,
            "learn from completed passes only, excluding first-time downloads");
        var retry=new KaraokePane.CreationEstimate(true,false,2);
        retry.Report(3,false,1,200);
        retry.Report(57,false,60,200,100);retry.Report(59,false,63,200);
        retry.Report(67,false,85,200,50);retry.Report(60,false,90,200,0);
        Check(retry.TimeLeft(185)=="Transcribing…","a stalled pass cannot count down to zero");
        retry.Report(76,false,191,200);retry.Report(79,false,197,200);
        retry.Learn(prefs);
        Check(prefs.ConversionRates.ContainsKey("separate2")&&Math.Abs(prefs.ConversionRates["transcript"]-80.0/272)<.001,
            "separate speed by quality and ignore retried passes");
        var imported=new KaraokePane.CreationEstimate(true,false,0,true);
        imported.Report(57,false,20,272);
        Check(imported.TimeLeft(20).Contains("sec"),"imported lyrics skip transcription");
        Console.WriteLine("PASS conversion timing for fast separation, slow transcription, downloads, retries and imported lyrics");
    }
    static void SongRevealChecks(){
        const int exit=SongReveal.ExitAtMs;
        Check(SongReveal.TotalMs==4150&&SongReveal.Fade(0,exit)==0&&SongReveal.Fade(400,exit)==.5&&
            SongReveal.Fade(800,exit)==1&&SongReveal.Fade(exit,exit)==1&&SongReveal.Fade(3625,exit)==.5&&
            SongReveal.Fade(4150,exit)==0&&SongReveal.Fade(3900,4000)==1,"slow reveal, opaque handoff and complete fade");
        foreach(var look in StudioColors.All){
            var v=new System.Windows.Media.DrawingVisual();
            var reveal=new SongReveal(role=>look.Colors[role]);
            using(var dc=v.RenderOpen())reveal.Draw(dc,460,290,2.30,0);
            var frame=new System.Windows.Media.Imaging.RenderTargetBitmap(460,290,96,96,System.Windows.Media.PixelFormats.Pbgra32);
            frame.Render(v);
            int[] pixels=new int[460*290];frame.CopyPixels(pixels,460*4,0);
            var panel=look.Colors["Panel"];
            int background=(255<<24)|(panel.R<<16)|(panel.G<<8)|panel.B;
            Check(pixels[0]==background&&pixels[145*460+230]!=pixels[145*460+233]&&pixels.All(c=>(c>>24)==-1),
                "opaque themed reveal and visible waveform "+look.Item.Name);
        }
        Console.WriteLine("PASS new song reveal, opaque editor handoff and delayed audio");
    }
    static void HarmonyAndGuideChecks(){
        var replies=new Singlight.Project{Duration=20};
        for(int i=0;i<4;i++)replies.Lines.Add(new Singlight.Line(i*5,i*5+4.9,i==3?"Ooh ooh ooh":"A lead phrase"){
            Marks=new[]{0.0,.2,.4}});
        Check(ChoirReplies.Find(replies).Length==3,"exclude written responses from vocal tails");
        replies.SkipHarmonies=true;
        Check(Singlight.Studio.KeepReplies(replies,"unused","unused",System.Threading.CancellationToken.None)==0&&replies.HarmonyStops==null,"disabled harmony bypasses conversion");
        replies.SkipHarmonies=false;
        var tail=ChoirReplies.Find(replies)[0];
        ChoirReplies.Release(replies,tail,2.55);
        var cue=Arrangement.Create(replies).Words[2];
        Check(cue.HarmonyAfter&&Math.Abs(cue.End-2.55)<.001&&replies.Lines[0].B==4.9,"clear lead before sustained harmony");
        var score=Arrangement.Create(replies);
        var sample=new float[48000*5];
        int at=(int)Math.Round(cue.End*48000),idx=0;
        var fades=SingerAttack.ForTake(sample,1,null,0,null,score);
        Check(SingerAttack.TakeGain(fades,ref idx,at-16000)==1&&
              SingerAttack.TakeGain(fades,ref idx,at)<.99f&&
              SingerAttack.TakeGain(fades,ref idx,at+34000)>.48f&&
              SingerAttack.TakeGain(fades,ref idx,at+34000)<.52f&&
              SingerAttack.TakeGain(fades,ref idx,5*48000-6000)==1,"gradual lead handoff before preserved harmony");
        int page=0;
        var local=SingerAttack.ForTake(sample,1,null,at,null,score);
        Check(Math.Abs(SingerAttack.TakeGain(local,ref page,34000)-.49f)<.001,"handoff aligned on a preview page");
        score.Words[2].HarmonyAfter=false;
        Check(SingerAttack.ForTake(sample,1,null,0,null,score)==null,"ordinary endings unchanged");
        replies.Lines[1].Text="Ooh ooh ooh";
        Check(ChoirReplies.Find(replies).Length==0,"avoid isolated held words");
        var bed=new float[192000];var voices=new float[bed.Length];
        for(int i=0;i<voices.Length/2;i++)voices[2*i]=voices[2*i+1]=(float)(.15*Math.Sin(i*2*Math.PI*300/48000));
        Check(!ChoirReplies.Blend(bed,voices,0,96000,48000),"protect centered solo");
        for(int i=0;i<voices.Length/2;i++)voices[2*i+1]=(float)(.12*Math.Sin(i*2*Math.PI*360/48000));
        double onset;
        Check(ChoirReplies.Blend(bed,voices,0,96000,48000,out onset)&&bed[0]==0&&bed.Any(x=>x>.08)&&bed.Last()==0,"stereo harmony with fades");
        float early=bed.Skip(2*(int)((onset+.16)*48000)).Take(1920).Max(v=>Math.Abs(v));
        Check(early>.002f&&early<.04f,"ease harmonies in under the lead");
        byte[] raw=new byte[200];for(int i=150;i<200;i++)raw[i]=164;
        raw[180]=0;
        var song=new Singlight.Project{Duration=1,PitchGuide=Convert.ToBase64String(raw)};
        var guide=SongKey.LiveGuide(song);
        Check(guide.Length==50&&guide[0]==164&&guide[30]==0,"count-in and rests");
        Check(SongKey.Guide(guide,2)[25]==172,"live transposition");
        Console.WriteLine("PASS sustained harmonies and live pitch guide");
    }
    static void InstrumentalChecks(){
        foreach(int hz in new[]{30,60,120,144}){
            var meter=new Studio.InputDisplay();
            meter.Peak(.1);
            for(int i=0;i<hz;i++){
                double last=meter.Db;meter.Frame(1.0/hz);
                Check(meter.Db>=last&&meter.Db<=-20,"monotone meter attack");
                if(i==0)Check(meter.Db< -30,"meter avoids immediate jump");
            }
            Check(Math.Abs(meter.Db+20)<.05,"meter steady level");
            meter.Peak(.99);meter.Peak(0);
            Check(meter.Hot,"instant warning");
            for(int i=0;i<hz/10;i++)meter.Frame(1.0/hz);
            Check(meter.Hot&&meter.Db> -17,"brief peak stays visible");
            for(int i=0;i<hz*2;i++)meter.Frame(1.0/hz);
            Check(!meter.Hot&&meter.Db==-60,"meter clears on silence");
        }
        Console.WriteLine("PASS microphone meter attack, release and warning at 30/60/120/144 Hz");
        double visual=0;
        int steps=0;
        for(int k=1;k<=120;k++){
            double audio=Math.Floor(k*50.0/120)/50;
            double next=Studio.WaveTime(visual,audio,1.0/120);
            Check(next>=visual&&next<=audio&&audio-next<.04,"wave follows capture");
            if(k>90)Check(Math.Abs(next-visual-1.0/120)<.00035,"steady waveform frame spacing");
            if(next>visual)steps++;
            visual=next;
        }
        Check(steps>100&&Studio.WaveTime(visual,.2,.01)==.2,"smooth waveform and immediate loop reset");
        const int r=Audio.Rate;
        var m=new InstrumentalSkips();
        m.Add(12,14,60);m.Add(23,24,60);
        Check(m.SongFrame(59*r)==59*r,"leave intro, outro and short pauses alone");
        var shortGap=new InstrumentalSkips();
        shortGap.Add(1,2,60);shortGap.Add(15.99,16,60);
        Check(shortGap.SongFrame(30*r)==30*r,"no jump for a short instrumental");
        m.Add(38,40,60);m.Add(57,58,60);
        Check(m.SongFrame(26*r-1)==26*r-1&&m.SongFrame(26*r)==33*r&&m.SongFrame(35*r)==52*r,"instrumental jump points");
        Check(m.SongFrame(27*r)==(38-4)*r&&m.SongFrame(36*r)==(57-4)*r,"four clear seconds after each crossfade");
        var song=new float[120*r];
        song[2*34*r]=.75f;song[2*53*r+1]=.5f;
        var shortened=m.Monitor(song);
        Check(shortened.Length==86*r&&shortened[2*27*r]==.75f&&shortened[2*36*r+1]==.5f,"stereo break cuts");
        // Two different stereo levels on either side of each skipped break.
        for(int i=0;i<60*r;i++){
            float level=i<28*r?.8f:i<45*r?.2f:.6f;
            song[2*i]=level;song[2*i+1]=-level;
        }
        var smooth=m.Monitor(song);
        // Both preview transports stream the same shortened audio, including
        // partial buffers through a fade. The original song clock stays absolute.
        bool previous=Preferences.Data.SkipLongInstrumentals;
        try{
            Preferences.Data.SkipLongInstrumentals=true;
            var preview=new PartPipe(song,new InstrumentalSkips.PreviewMap(m));
            var actual=new byte[4*479];var expected=new byte[actual.Length];
            int pos=24*r+107;
            while(pos<smooth.Length/2){
                int n=preview.Read(pos,actual,1);
                Check(n>0&&n==Audio.Pack(smooth,pos*2,expected)&&actual.SequenceEqual(expected),"preview crossfade samples");
                Check(preview.Preview.SongFrame(pos)==m.SongFrame(pos),"preview lyric time");
                pos+=n/4;
            }
            Check(preview.Read(pos,actual,1)==0,"preview duration");
            var live=new InstrumentalSkips.PreviewMap(m);
            int jump,phase;
            live.Source(25*r,480,false,out jump,out phase);
            Check(jump==0,"disabled gap stays intact");
            live.Source(41*r,480,true,out jump,out phase);
            Check(jump==10*r&&live.SongFrame(42*r)==52*r,"switch on before later gap");
            live.Source(42*r,480,false,out jump,out phase);
            Check(jump==10*r&&phase==r,"finish active crossfade after switch off");
            var seek=new InstrumentalSkips.PreviewMap(m);
            Check(seek.Source(26*r,480,true,out jump,out phase)==26*r&&jump==0,"manual seek into a break");
        }finally{Preferences.Data.SkipLongInstrumentals=previous;}
        Console.WriteLine("PASS preview gap switches, audio and absolute lyric clock");
        foreach(int seam in new[]{26*r,35*r}){
            Check(Math.Abs(smooth[2*seam]-(seam==26*r?.5f:.4f))<.001,"both sources audible at cut");
            Check(Math.Abs(smooth[2*(seam-r/2)]-smooth[2*(seam-r)])>.02,"gradual blend starts early");
            for(int i=seam-r;i<=seam+r;i++){
                Check(Math.Abs(smooth[2*i]-smooth[2*i-2])<.0001&&smooth[2*i]==-smooth[2*i+1],"continuous linked crossfade");
            }
        }
        Check(song[50*r]==.8f&&song[60*r]==.2f,"monitor preserves full backing");
        var pcm=new byte[4*960];
        var block=Enumerable.Range(0,1920).Select(i=>i%2==0?.75f:-.75f).ToArray();
        int prior=0;
        for(int frame=0;frame<r;frame+=960){
            Audio.Pack(block,0,pcm);
            Device.FadeIntro(pcm,pcm.Length,frame,2);
            for(int i=0;i<960;i++){
                int v=BitConverter.ToInt16(pcm,i*4);
                Check(v>=prior&&v-prior<=1&&v==-BitConverter.ToInt16(pcm,i*4+2),"smooth stereo intro across buffers");
                prior=v;
            }
        }
        Check(prior==24575,"full monitor gain before first lyric");
        int origin=8*r-1500;
        var mic=new float[42*r-origin];
        mic[27*r-origin]=.5f;mic[36*r-origin]=.8f;
        var saved=m.Restore(mic,origin);
        Check(saved.Length==59*r-origin&&saved[34*r-origin]==.5f&&saved[53*r-origin]==.8f&&saved[45*r-origin]==0,"mic delay, intro and multiple gaps");
        Check(m.Restore(new float[25*r-origin],origin).Length==25*r-origin,"early stop before break");
        Console.WriteLine("PASS recording instrumental jumps, stereo playback and full take alignment");
    }
    static void LearnedMasterChecks(){
        const int R=48000;
        var model=VocalMasterWeights.Learned;
        Check(model.Mean.Length==VocalMaster.Inputs&&model.Scale.All(v=>v>0)
            &&model.Weights.Length==VocalMaster.Outputs*VocalMaster.Inputs
            &&model.UpperLimit>0,"invalid learned master");
        var x=new float[R*7+73];
        Check(VocalMaster.Measure(x,0,x.Length)==null,"silence should not set a tone");
        var noise=new Random(17);
        for(int i=0;i<x.Length;i++)x[i]=(float)(.04*(noise.NextDouble()-.5));
        Check(VocalMaster.Measure(x,0,x.Length)==null,"hiss should not set a tone");
        double phase=0;
        for(int i=0;i<x.Length;i++){
            double t=i/(double)R,sample=0;
            phase+=2*Math.PI*(225+68*Math.Sin(2.5*t))/R;
            for(int h=1;h<=28;h++)sample+=Math.Sin(phase*h+.11*h*h)/Math.Pow(h,.85);
            x[i]=(float)(sample*(.062+.039*Math.Sin(7*t)));
        }
        var passage=VocalMaster.Measure(x,0,x.Length);
        Check(passage!=null&&VocalMaster.Measure(x,0,R)==null,"short vocal guard");
        var plan=VocalMaster.Estimate(passage,model);
        Check(plan!=null&&plan.Gains.All(db=>Math.Abs(db)<=1.65)
            &&plan.Gains[0]>=-.65&&plan.Gains[3]<=.65&&plan.Gains[4]<=.65,"preserve vocal register");
        var raw=(float[])x.Clone();
        VocalMaster.Apply(x,plan,0);
        Check(x.SequenceEqual(raw),"zero learned master");
        var cfg=new Settings{Trim=false,Reduction=0,Fx=new Effects{MicrophoneOn=false}};
        var before=Master.Render(x,null,cfg,n=>{});
        Check(before.Learned==null,"learned master must be opt-in");
        cfg.Fx.LearnedMaster=100;
        var wet=Master.Render(x,null,cfg,n=>{});
        var page=Master.Render(x,null,cfg,n=>{},wet,0);
        Check(wet.Learned!=null&&wet.Learned==page.Learned&&wet.Vocal.Length==before.Vocal.Length
            &&wet.Vocal.All(v=>Math.Abs(v)<=.876)&&Difference(before.Vocal,wet.Vocal)>.0001,"learned master in full render and preview");
        cfg.Fx.DynamicsOn=false;
        Check(cfg.ForPlayback().Fx.LearnedMaster==0&&cfg.Fx.LearnedMaster==100,"master group bypass");
        cfg.Fx.DynamicsOn=true;cfg.Fx.Wet=0;
        Check(Master.Render(x,null,cfg,n=>{}).Vocal.SequenceEqual(raw)&&x.SequenceEqual(raw),"preserve raw voice");
        Console.WriteLine("PASS learned vocal master, neutral default, confidence, bounds, streaming and dry take");
    }
    static void BackingChecks(){
        var song=new Singlight.Project{Title="Test",Duration=28};
        song.Lines.Add(new Singlight.Line(0,2,"Hello (echo)"){Marks=new[]{0,.5}});
        song.Lines.Add(new Singlight.Line(2,4,"Again (x2)"));
        var once=Arrangement.Create(song);
        Check(!ReplyWords.Find(once,true).Any(x=>x)&&ReplyWords.Find(once,false).Count(x=>x)==1,"single aside needs confirmation, ignore markers");
        var echo=new Singlight.Project{Duration=12};
        echo.Lines.Add(new Singlight.Line(0,2,"Sing again"));
        echo.Lines.Add(new Singlight.Line(2,3,"(again)"));
        echo.Lines.Add(new Singlight.Line(3,5,"Count to ten"));
        echo.Lines.Add(new Singlight.Line(5,6,"(to ten!)"));
        echo.Lines.Add(new Singlight.Line(6,7,"(instrumental)"));
        Check(ReplyWords.Find(Arrangement.Create(echo),true).Count(x=>x)==3,"recognize separate echo lines");
        song.Lines.Add(new Singlight.Line(20,23,"Call (answer here!)"){Marks=new[]{0,.4,.7}});
        song.Lines.Add(new Singlight.Line(25,27,"Back now"));
        var score=Arrangement.Create(song);
        var protectedParts=score.Copy();
        protectedParts.Words[1].Manual=true;protectedParts.Words[5].Voice="Named";protectedParts.Words[6].Cast="Guest";
        ReplyWords.Suggest(protectedParts);
        Check(!protectedParts.Words.Any(BackingProject.Back),"keep named and manual choices");
        ReplyWords.Suggest(score);
        Check(score.Words.Where(BackingProject.Back).SequenceEqual(new[]{score.Words[1],score.Words[5],score.Words[6]}),"only sung responses");
        const int r=Audio.Rate;
        var source=new PartAudio{Music=new float[8*r],Original=Enumerable.Repeat(.25f,8*r).ToArray(),Shared=true};
        float[] mix=source.Render(new PartPlan(score,0,true));
        Check(mix[r]==0&&mix[3*r]==.25f&&mix[5*r]==0,"lead removed, reply heard, handoff to lead");
        var bed=BackingProject.MixReplies(source,score,0,source.Frames);
        Check(bed[2*r]>.09f&&bed[2*r]<.13f&&bed[4*r-2]==.25f&&bed[4*r+r/8]>0&&bed[4*r+r/2]!=0&&bed[6*r]==0,
            "partial gain on the backing cue and natural release");
        for(int k=2*r-r/2;k<2*r+r/2;k+=2)
            Check(bed[k+2]>=bed[k]&&bed[k+2]-bed[k]<.00003f,"smooth backing entrance");
        var split=score.Copy();
        split.Words[1].End=1.05;
        var tail=split.Words[1].Copy();tail.Start=1.05;tail.End=2;
        split.Words=split.Words.Take(2).Concat(new[]{tail}).Concat(split.Words.Skip(2)).ToArray();
        var slice=BackingProject.MixReplies(source,split,r,r/2);
        Check(slice.SequenceEqual(bed.Skip(2*r).Take(r))&&slice.Last()==.25f,"preview and rebuilt entry agree across short syllables");
        // The incoming lead follows a quiet 100 ms gap just before its cue.
        // Its first sound must be absent from both the direct mix and decay.
        var voice=Enumerable.Repeat(.2f,8*r).ToArray();
        Array.Clear(voice,4*r-r/5,r/5);
        source.Lead=voice;
        var withoutLead=BackingProject.MixReplies(source,split,0,source.Frames);
        for(int j=4*r;j<5*r;j++)source.Original[j]=.85f;
        var withLead=BackingProject.MixReplies(source,split,0,source.Frames);
        Check(withoutLead.SequenceEqual(withLead)&&withLead[4*r-r/2]>.2f&&Math.Abs(withLead[4*r])<.1f,
            "end backing in the vocal gap before a fresh lead");
        Check(BackingProject.MixReplies(source,split,2*r-r/4,r).SequenceEqual(withLead.Skip(4*r-r/2).Take(2*r)),
            "preview crossing a detected gap matches export");
        source.Lead=Enumerable.Repeat(.2f,8*r).ToArray();
        Check(BackingProject.MixReplies(source,split,0,source.Frames)[4*r-2]==.25f,"preserve sustained voice without a gap");
        // A wide early singer continues under a centered reply whose printed
        // end falls in the middle of the sound. Keep the latter until it tails off.
        var overlap=new Arrangement{Words=new[]{
            new PartWord{Start=0,End=.5},new PartWord{Start=.5,End=1,Role=PartRole.Backing},
            new PartWord{Start=1,End=1.5,Role=PartRole.Backing},new PartWord{Start=1.5,End=2,Role=PartRole.Backing},
            new PartWord{Start=2,End=4}}};
        var pair=new PartAudio{Music=new float[8*r],Original=new float[8*r],Shared=true};
        for(int j=0;j<4*r;j++){
            float wide=.14f*(float)Math.Sin(j*2*Math.PI*440/r);
            float reply=j>r*1.4&&j<r*3.2?.22f*(float)Math.Sin(j*2*Math.PI*2400/r):0;
            pair.Original[2*j]=wide+reply;pair.Original[2*j+1]=reply;
        }
        var held=BackingProject.MixReplies(pair,overlap,0,4*r);
        Check(held.Take(2*r).All(v=>v==0)&&held.Skip(5*r).Take(r/2).Max()>.18&&held.Skip(7*r).All(v=>v==0),
            "shared reply detected after lead and sustained across the cue");
        Check(BackingProject.MixReplies(pair,overlap,5*r/2,r).SequenceEqual(held.Skip(5*r).Take(2*r)),
            "seek into overlap matches the complete render");
        score.Words[2].BreakBefore=true;
        score.Words[2].Role=score.Words[3].Role=PartRole.Backing;
        score.Words[4].Guessed=true;
        var lead=BackingProject.LeadSheet(song,score);
        var after=Arrangement.Create(lead);
        Check(lead.LeadLyricsOnly&&lead.BackingCues.Length==10&&after.Words.Length==4&&
            after.Words[0].End==1&&after.Words[1].Start==20&&after.Words[1].End==21.2&&
            after.Words[1].Guessed&&after.Words[1].BreakBefore&&after.Words.All(w=>!BackingProject.Back(w)),
            "preserve exact timings, uncertainty and paragraph across deleted row");
        Check(song.Title=="Test"&&song.Lines.Count==4&&!song.LeadLyricsOnly&&score.Words.Length==9,"keep source project and arrangement");
        var gaps=new InstrumentalSkips{BackingCues=lead.BackingCues};
        gaps.Add(0,1,28);gaps.Add(20,21.2,28);
        Check(gaps.SongFrame(20*r)==20*r,"do not skip backing replies when recording");
        Check(Studio.IntroCue(true,20,28,0,lead.BackingCues)==0,"do not skip a backing intro");
        foreach(var role in new[]{PartRole.Me,PartRole.Backing}){
            foreach(var word in score.Words)word.Role=role;
            bool rejected=false;
            try{BackingProject.LeadSheet(song,score);}catch(InvalidOperationException){rejected=true;}
            Check(rejected,"require both singers for a copy");
        }
        Console.WriteLine("PASS second singer detection, backing mix and non-destructive lead-only project");
    }
    internal static void Run(){

        BackingChecks();
        var keys=new Preferences();
        string aKey=System.IO.Path.GetFullPath("Song A.singlight"),bKey=aKey+"2";
        keys.RememberKey(aKey,-5);keys.RememberKey(bKey,3);
        var keyJson=Singlight.Studio.Json();
        keys=keyJson.Deserialize<Preferences>(keyJson.Serialize(keys));
        Check(keys.SingingKey(aKey.ToLowerInvariant())==-5&&keys.SingingKey(bKey)==3&&keys.SingingKey(bKey+"3")==null,"separate saved keys");
        keys.RememberKey(aKey,0);
        Check(keys.SingingKey(aKey)==0&&keys.SingingKey(bKey)==3,"remember original key");
        Console.WriteLine("PASS per-song singing key settings round trip");
        InstrumentalChecks();
        LearnedMasterChecks();
        Check(Studio.VideoShift(-5,-5,false,3)==-5&&Studio.VideoShift(-5,-5,true,3)==0&&
            Studio.VideoShift(-3,-5,false,Studio.RecordedMode)==2&&Studio.VideoShift(0,5,true,3)==-5,
            "video key is absolute for stems and relative for existing mixes");
        HarmonyAndGuideChecks();
        EstimateChecks();
        SongRevealChecks();
        VocalRepeatChecks();
        StanzaChecks();
        ConnectedWordChecks();
        QuietEndingChecks();
        ExportBrandChecks();
        OptionalHebrewChecks();
        PunchChecks();
        EntranceChecks();
        PlaybackChecks();
        LyricGateChecks();ReleaseAndRoomChecks();
        QuietChecks();
        VocalBalanceChecks();
        VocalTimingChecks();
        WordChecks();ParagraphChecks();
        const int r=48000;
        var a=new Arrangement{Words=new[]{
            new PartWord{Text="You",Start=.15,End=.78,Role=PartRole.Me},
            new PartWord{Text="and",Start=1,End=1.6,Role=PartRole.Backing,BreakBefore=true},
            new PartWord{Text="me",Start=2,End=2.9,Role=PartRole.Me,Row=1}}};
        var original=a.Copy();
        a.Swap(0,2);
        Check(a.Words[0].Role==PartRole.Backing&&a.Words[1].Role==PartRole.Me&&a.Words[1].BreakBefore&&a.Words.All(w=>w.Manual),"swap");
        a.Swap(0,2);a.Swap(2,2);
        Check(a.Words[2].Role==PartRole.Backing&&a.Words[0].Role==PartRole.Me&&a.Words[2].Start==2,"selection");
        a=original.Copy();
        var first=new float[3*r];var second=new float[first.Length];
        var reference=new PartAudio{Music=new float[first.Length*2],Lead=new float[first.Length*2],Backing=new float[first.Length*2],Shared=true};
        var notes=Enumerable.Repeat((byte)116,150).ToArray();
        for(int i=0;i<first.Length;i++){
            double t=i/(double)r;
            float voice=(float)(.16*Math.Sin(2*Math.PI*223*t+.16*Math.Sin(2*Math.PI*5*t)));
            first[i]=i<r?0:voice;second[i]=i>=2*r?0:voice;
            float harmony=(float)(.072*Math.Cos(2*Math.PI*330*t));
            for(int ch=0;ch<2;ch++){
                reference.Music[i*2+ch]=(float)(.13*Math.Sin(2*Math.PI*100*t));
                reference.Lead[i*2+ch]=(float)(voice*(.62+.54*Math.Sin(2*Math.PI*3*t)));
                reference.Backing[i*2+ch]=ch==0?harmony:-harmony;
            }
        }
        reference.Shape=new ReferenceSound(reference,CancellationToken.None);
        var plan=new PartPlan(a,0,true,reference);
        var mixed=reference.Render(plan);
        Check(mixed[20024]==reference.Music[20024],"normal Me must be instrumental");
        var request=new PartRequest{Score=a.Copy(),Audio=reference,Mode=1};
        for(int m=0;m<PartRequest.LiveModes.Length;m++){
            var chosen=request.WithMode(m);
            Check(chosen.Render(0).SequenceEqual(reference.Render(new PartPlan(a,m,true,reference))),
                "recorded backing differs from live playback for "+PartRequest.LiveModes[chosen.Mode]);
        }
        reference.Original=(float[])mixed.Clone();
        reference.Original[20024]+=.2f;
        Check(request.Render(0).SequenceEqual(reference.Original),"original mix must use original audio on Me");
        Check(request.Preview(-3)==reference.Original&&request.Preview(4)==reference.Original,
            "Original mix preview follows the source independently of the singing key");
        Check(request.WithMode(0).Render(0)[20024]==reference.Music[20024],"switch back to arrangement");
        var voices=request.WithMode(2).Render(0);
        Check(voices.SequenceEqual(reference.Lead.Zip(reference.Backing,(x,y)=>x+y)),"voices only, no music");
        var chunk=new float[4608];
        reference.Mix(10000,chunk,2048,new PartPlan(a,2,true,reference));
        Check(chunk.Take(4096).SequenceEqual(voices.Skip(20000).Take(4096))&&chunk.Skip(4096).All(x=>x==0),"a cappella seek and partial buffer");
        Check(request.WithMode(3).Render(0).SequenceEqual(reference.Music),"instrumental");
        int reply=2*r+24;
        reference.Original[reply]+=.1f;
        var assigned=request.WithMode(0).Render(0);
        Check(assigned[20024]==reference.Music[20024]&&assigned[4*r+24]==reference.Music[4*r+24],"second singer leaves Me instrumental");
        Check(assigned.Skip(2*r).Take(r).SequenceEqual(reference.Original.Skip(2*r).Take(r)),"centered singer and attack preserved");
        reference.Mix(r-1024,chunk,2048,new PartPlan(a,0,true,reference));
        Check(chunk.Take(4096).SequenceEqual(assigned.Skip(2*r-2048).Take(4096)),"seek into second singer");
        var soloScore=a.Copy();
        soloScore.Words[1].Role=PartRole.Me;
        var estimate=reference.Render(new PartPlan(soloScore,4,true,reference));
        Check(estimate[reply]==reference.Music[reply]+reference.Backing[reply],"unassigned stereo fallback");
        soloScore.Words[0].Role=PartRole.Backing;
        var swapped=reference.Render(new PartPlan(soloScore,0,true,reference));
        Check(swapped[20024]==reference.Original[20024]&&swapped[reply]==reference.Music[reply],"second singer follows reassignment");
        Check(reference.Render(new PartPlan(request.Score,5,reference.Shared,reference))[20024]==reference.Music[20024]+reference.Lead[20024],"lead only");
        reference.Original=null;
        var sharedMix=request.WithMode(0).Render(0);
        Check(sharedMix[reply]==reference.Music[reply]+reference.Lead[reply]+reference.Backing[reply],"shared vocals without original");
        Check(PartRequest.LiveModes.Length==4,"four public choices");
        Check(PartRequest.ValidMode(-1)==0&&PartRequest.ValidMode(4)==0,"invalid backing choices use my arrangement");
        for(int i=0;i<4;i++)for(int j=0;j<4;j++){
            var prefs=new Preferences{LiveMonitorMode=i,LiveFinalMode=j};
            var json=Singlight.Studio.Json();
            var restored=json.Deserialize<Preferences>(json.Serialize(prefs));
            var routes=request.WithMode(PartRequest.ValidMode(restored.LiveMonitorMode));
            routes.FinalMode=PartRequest.ValidMode(restored.LiveFinalMode);
            Check(routes.Mode==i&&routes.FinalMode==j,"remember both backing choices");
            var monitor=routes.Render(0);var final=routes.FinalAudio(0,monitor);
            Check(monitor.SequenceEqual(request.WithMode(i).Render(0))&&final.SequenceEqual(request.WithMode(j).Render(0)),"separate monitor and final "+i+"/"+j);
        }
        Console.WriteLine("PASS all 16 headphone and final backing combinations, assigned singers and original mix");
        a.Words[0].Group=3;
        var together=reference.Render(new PartPlan(a,0,true,reference));
        Check(together[20024]!=mixed[20024]&&Math.Abs(together[20024]+together[20025]-2*mixed[20024])<.000001,"joint voice, no centered lead");
        reference.Shared=false;
        Check(reference.Render(new PartPlan(request.Score,4,reference.Shared,reference)).SequenceEqual(reference.Music.Zip(reference.Backing,(x,y)=>x+y)),"independent second stem plays through overlaps");
        var split=reference.Render(new PartPlan(a,0,false,reference));
        Check(Math.Abs(split[20024]-reference.Music[20024]-reference.Backing[20024])<.000001,"imported second voice");
        var current=new KeptVocal{File="song",Raw=first};var other=new KeptVocal{File="song",Raw=second};
        var pass=TakeComp.Combine(current,new[]{other},a,notes);
        Check(pass.Replaced==1&&pass.Checked==2&&pass.Samples[20024]==second[20024]&&first[20024]==0&&pass.Samples.Skip(r).SequenceEqual(first.Skip(r)),"best phrases");
        var parked=new KeptVocal{File="song",Raw=(float[])second.Clone()};
        try{
            Check(parked.Park()&&parked.Raw==null,"session parking");
            var replay=TakeComp.Combine(current,new[]{parked},a,notes);
            Check(replay.Samples.SequenceEqual(pass.Samples)&&parked.Raw==null,"parked phrase comparison");
            Check(parked.Load().SequenceEqual(second),"lossless take restore");
        }finally{parked.Dispose();}
        other.Key=1;
        Check(TakeComp.Combine(current,new[]{other},a,notes).Samples.SequenceEqual(first),"cross-key isolation");
        other.Key=0;other.File="wrong";
        Check(TakeComp.Combine(current,new[]{other},a,notes).Replaced==0,"cross-song isolation");
        Console.WriteLine("PASS role swap, selection, timing, overlap protection and reversible same-key phrase selection");
        var settings=new Settings{SongGuide=notes,Shape=reference.Shape,Parts=plan,Trim=false,Reduction=0,AutoTiming=false};
        settings.Fx.Blend=0;
        var raw=(float[])first.Clone();var music=reference.Music;
        var plain=Master.Render(raw,music,settings,n=>{});
        Check(first.SequenceEqual(raw),"unchanged input");
        settings.Fx.Blend=92;var match=Master.Render(raw,music,settings,n=>{});
        Check(match.Vocal.SequenceEqual(plain.Vocal)&&Difference(match.Mix,plain.Mix)>.001,"match only in Mix");
        var feed=new LiveFeed(raw,music,match,true,r);
        var block=feed.Process(r,settings,match);feed.Close();
        Check(block.Channels==2&&block.Start==r,"reference live feed");
        settings.Bypass=true;
        Check(Master.Render(raw,music,settings,n=>{}).Vocal.SequenceEqual(raw),"dry path");
        settings.Bypass=false;settings.Fx.Wet=0;
        Check(Master.Render(raw,music,settings,n=>{}).Vocal.SequenceEqual(raw),"zero wet");
        settings.Fx.Wet=100;settings.Shape=null;settings.SongGuide=null;
        var missing=Master.Render(raw,music,settings,n=>{});

        Check(missing.Mix.SequenceEqual(Master.Render(raw,music,settings,n=>{}).Mix),"no reference");
        settings.Shape=reference.Shape;settings.SongGuide=notes;
        var silent=Master.Render(new float[raw.Length],music,settings,n=>{});
        Check(silent.Vocal.All(x=>x==0),"reference leaked into silence");
        settings.Fx.GlobalMix();
        Console.WriteLine("PASS mix routing, live preview, silence, missing reference, dry and old presets");
    }
 }
}
