using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using Singlight;
using Engine=Singlight.Studio;

namespace VoiceRoom {
 static class StudioTests {
  static void Ensure(bool ok,string name){if(!ok)throw new Exception(name);}
  static double Frequency(float[] x){
    int count=0,first=-1,last=-1;
    for(int j=12000;j<x.Length-12000;j++)if(x[j-1]<=0&&x[j]>0){if(first<0)first=j;last=j;count++;}
    return 48000.0*(count-1)/(last-first);
  }
  static void TestRepair(){
    if(File.Exists("description-test.json")&&File.Exists("proto-test.json")){
        var track=Engine.Json().Deserialize<Project>(File.ReadAllText("proto-test.json"));
        var official=Lyrics.Description(File.ReadAllText("description-test.json"));
        var officialRows=Lyrics.CleanSheet(official);
        var key=Lyrics.Profile(track);
        Ensure(key!=null,"Missing profile");
        Console.WriteLine("Reference rows {0}, digest matches {1}",officialRows.Length,Lyrics.Digest(officialRows)==key.digest);
        var wrongBody=String.Join("\n",officialRows)+" extra words";
        Lyrics.SelectSource(track,new Project(),wrongBody,wrongBody,wrongBody,null);
        Ensure(track.LyricSource==null,"Reject altered lyrics even with consensus");
        Lyrics.ReviewLegacy(track);Ensure(track.Pending&&track.Lines.Count==0,"Unverified legacy words still active");
        var reflow=new Project{Artist=track.Artist,Title=track.Title,Duration=track.Duration};
        Lyrics.SelectSource(reflow,new Project(),String.Join(" ",officialRows),null,null,null);
        Ensure(reflow.Lines.Count==81,"Artist line wrapping check");
        var status=Lyrics.SelectSource(track,new Project(),official,null,null,null);
        Ensure(track.LyricSource!=null&&track.Lines.Count==81&&track.Lines.Select(l=>l.Text).SequenceEqual(officialRows),"Artist text diverged: "+status);
        Engine.Check(track);Console.WriteLine("PASS artist text, 81 lines in order, timing bounds, wrong words rejected");
    }
    var example=new Project{Title="Song",Artist="Someone",Duration=65};
    for(int k=0;k<7;k++)example.Lines.Add(new Singlight.Line(k*6+1,k*6+5,"Here is a test line number "+k));
    var all=String.Join("\n",example.Lines.Select(l=>l.Text));
    Lyrics.SelectSource(example,new Project(),null,all,all+" other",null);
    Ensure(example.LyricSource==null,"Different references accepted");
    Lyrics.SelectSource(example,new Project(),null,all,all,null);
    Ensure(example.LyricSource!=null,"Matching references refused");
    var partial=new Project{Title="",Artist="Someone",Duration=65,Lines=example.Lines};
    Lyrics.Resolve(partial,CancellationToken.None,null);
    Ensure(partial.Pending&&partial.Lines.Count==0&&partial.Draft.Count==7,"Unconfirmed words reached timeline");
    try{new Engine().Render(partial,0);throw new Exception("Rendered unconfirmed words");}catch(InvalidOperationException){}
    var p=new Project{Artist="GHØSTKID",Title="IVORY",Duration=229.575};
    var r=new Lyrics.Record{artistName="Ghostkid",trackName="Ivory",duration=229,plainLyrics="fixture"};
    Ensure(Lyrics.Match(p,new[]{r})!=null&&Lyrics.Queries(p).Any(url=>url.Contains("ghostkid")),"Artist folding");
    var guide=Lyrics.Profile(p);Ensure(guide!=null&&guide.starts.Length==38,"Profile metadata");
    for(int i=0;i<guide.starts.Length;i++){
        double a=guide.starts[i],b=guide.stops[i];
        Ensure(b>a&&(i==0||a>=guide.stops[i-1])&&b<=p.Duration&&Timing.Valid(new Line(a,b,""){Marks=guide.onsets[i].Select(t=>(t-a)/(b-a)).ToArray()},guide.counts[i]),"Invalid guide time");
    }
    p.Duration+=4;Ensure(Lyrics.Profile(p)==null&&Lyrics.Match(p,new[]{r})==null,"Wrong version");
    string body="Credits\nLYRICS:\n\n[Verse 1]\nSunny windows\nOpen skies\n#clouds";
    var rows=Lyrics.CleanSheet(Lyrics.Description(Engine.Json().Serialize(new {shortDescription=body})));
    Ensure(rows.Length==2&&rows[1]=="Open skies","Label description boundaries");
    Ensure(Lyrics.Sparse(new Line(89,111,"end."))&&Lyrics.Filler("Thanks for watching!"),"Broken transcription detection");
    p=new Project{Title="Lantern",Artist="North",Duration=44};
    string[] sheet={"Blue lights by the road","A lantern shines above the bay","Open the doors again","Warm rain on the windows","Stories from the hills","Morning brings us home"};
    for(int i=0;i<sheet.Length;i++)p.Lines.Add(new Line(2+i*6,7+i*6,i==2?"unrelated guesses":sheet[i]));
    string lyrics=String.Join("\n",sheet);Lyrics.Compare(p,lyrics,"Local",false,true);Engine.Check(p);
    Ensure(p.Lines.Select(x=>x.Text).SequenceEqual(sheet)&&p.Lines[2].Check=="Review"&&p.Lines.Last().A==32,"Full pasted text recovery");
    var old=p.Lines;bool rejected=false;
    try{Lyrics.Compare(p,"Some entirely unrelated speech\nNone matches here\nOther fictional content\nEvery single word differs","Local",false,true);}catch{rejected=true;}
    Ensure(rejected&&p.Lines==old,"Mismatched lyrics rejected");
    Console.WriteLine("PASS timed profile, description, sparse words, full text repair and mismatch checks");
  }
  static void TestCatalog(){
    var ct=CancellationToken.None;
    Func<Project> sample=()=>{
        var song=new Project{Artist="Northern Sky/Guest Singer/Cloud Soundtrack",Title="Lantern",Duration=86};
        for(int i=0;i<10;i++){
            double a=5+i*6+(i>=5?15:0);
            song.Lines.Add(new Line(a,a+2,"Walk "+i+" through the valley"));
        }
        return song;
    };
    var p=sample();
    string timed=String.Join("\n",p.Lines.Select(l=>"["+Engine.Clock(l.A)+"]"+l.Text));
    var track=new Lyrics.Record{trackName="Lantern (feat. Guest Singer)",artistName="Northern Sky",duration=85,syncedLyrics=timed,id=56};
    p.Lines[0].Text="Wrong guess right here";
    p.Lines[3].Text="Walk 3 through";p.Lines.Insert(4,new Line(25,27,"the valley"));
    for(int i=0;i<4;i++)p.Lines.Add(new Line(35+i*2,37+i*2,"Some false noise"));
    p.Lines.Add(new Line(43,43.8,"Some false"));
    p.Lines=p.Lines.OrderBy(l=>l.A).ToList();
    int attempts=0;
    var result=Lyrics.Lookup(p,ct,(url,c)=>{
        attempts++;if(attempts==1)throw new IOException("temporary");
        Ensure(url.Contains("artist_name=Northern%20Sky&track_name=Lantern"),"Lead artist query");
        return new[]{track};
    });
    Console.WriteLine(result+" lines "+p.Lines.Count+" end "+p.Lines[3].B);Ensure(p.Lines.Count==10&&p.Lines.First().Text==sample().Lines.First().Text&&p.Lines[3].B==28&&!Lyrics.NeedsReview(p),"Repeat removal, full line and opening recovery");
    Ensure(result.Contains("10 timed lines")&&attempts==2,"Retry and confirmation");
    var gap=sample();
    gap.Lines.Insert(5,new Line(36,38,"Another actual verse"));
    gap.Lines.Insert(6,new Line(39,42,"These lines must survive"));
    Lyrics.Lookup(gap,ct,(url,c)=>new[]{track});
    Ensure(gap.Lines.Count==12&&gap.Lines[6].Text=="These lines must survive","Genuine missing verse discarded");
    var guest=sample();
    var alt=new Lyrics.Record{artistName="Guest Singer, Northern Sky",trackName="Lantern",duration=86,id=900,plainLyrics=String.Join("\n",guest.Lines.Select(l=>l.Text))};
    Ensure(Lyrics.Lookup(guest,ct,(url,c)=>new[]{alt}).Contains("900"),"Shared collaborator with plain text");
    alt.plainLyrics=alt.plainLyrics.Replace("through the valley","to another world");
    var conflict=sample();
    Lyrics.Lookup(conflict,ct,(url,c)=>new[]{alt});
    Ensure(conflict.Lines.All(l=>l.Text.EndsWith("valley")),"Conflicting collaborator draft");
    var bad=sample();
    track.syncedLyrics=timed.Replace("through the valley","on another world");
    Lyrics.Lookup(bad,ct,(url,c)=>new[]{track});
    Ensure(bad.Lines.All(l=>l.Text.EndsWith("valley"))&&Lyrics.NeedsReview(bad),"Conflicting text from a similar artist");
    track.syncedLyrics=timed;track.trackName="Lantern (Live)";
    var live=sample();
    Lyrics.Lookup(live,ct,(url,c)=>new[]{track});
    Ensure(Lyrics.NeedsReview(live),"Live version mixed into studio track");
    var exact=sample();
    track.trackName="Lantern";track.artistName=exact.Artist;
    var wrong=new Lyrics.Record{artistName=exact.Artist,trackName="Lantern",duration=86,id=99,syncedLyrics=timed.Replace("through the valley","by another sea")};
    Lyrics.Lookup(exact,ct,(url,c)=>new[]{wrong,track});
    Ensure(exact.Lines.All(l=>l.Check=="Synced"),"Better alternative skipped");
    using(var cancel=new CancellationTokenSource()){
        bool stopped=false;
        try{Lyrics.Lookup(sample(),cancel.Token,(url,c)=>{cancel.Cancel();return new[]{track};});}
        catch(OperationCanceledException){stopped=true;}
        Ensure(stopped,"Cancelled lookup applied");
    }
    Console.WriteLine("PASS catalog retries, collaborations, loops, split phrases, real verse protection, version checks and cancellation");
  }
  static void TestSearch(){
    var token=CancellationToken.None;
    const string words="green lanterns drifting beyond the bridge tonight in early June, the rest of the verse stays local";
    const string hits=@"{""response"":{""sections"":[{""hits"":[{""result"":{""title"":""Wrong"",""artist_names"":""One""}},{""result"":{""title"":""Lantern"",""primary_artist"":{""name"":""Two & Co""}}}]}]}}";
    const string verified=@"[{""trackName"":""Lantern"",""artistName"":""Two & Co"",""syncedLyrics"":""[00:00.00]Green lanterns drifting beyond the bridge tonight\n[00:04.15]in early June, the rest of the verse stays local""}]";
    var req=new List<string>();
    Func<string,CancellationToken,string> service=(url,ct)=>{
        req.Add(url);
        if(url.StartsWith("https://genius.com/"))return hits;
        if(url.EndsWith("track_name=Wrong"))return "[]";
        return verified;
    };
    var report=new Recognition{Words=words};Identify.AutoSearch(report,token,service);
    Ensure(report.Winner!=null&&report.Winner.WebMatch&&report.Winner.Name.Title=="Lantern"&&report.Results.Count==2,"Verified second candidate");
    Ensure(req.Count==3&&!req[0].Contains("local")&&req[2]=="https://lrclib.net/api/search?artist_name=Two%20%26%20Co&track_name=Lantern","Lyrics search disclosure");
    Identify.AutoSearch(report,token,service);
    foreach(string text in new[]{"","la la la la la la","thanks for watching","here is my phone 555555555","four short words only"}){
        Identify.AutoSearch(new Recognition{Words=text},token,service);
    }
    var local=new Recognition{Words=words};local.Results.Add(new MatchInfo{Name=new SongName{Artist="Mine",Title="Song"},Score=.98});
    Identify.AutoSearch(local,token,service);
    Ensure(req.Count==3,"Unnecessary external request");
    var uncertain=new Recognition{Words=words};
    Identify.AutoSearch(uncertain,token,(url,ct)=>url.Contains("genius.com")?hits.Replace("Wrong","Lantern"):verified);
    Ensure(uncertain.Winner==null&&uncertain.Results.Count==2,"Ambiguous artist");
    var wrong=new Recognition{Words=words};
    Identify.AutoSearch(wrong,token,(url,ct)=>url.Contains("genius.com")?hits:verified.Replace("Two & Co","Unrelated"));
    Ensure(wrong.Winner==null&&wrong.Results.Count==2,"Metadata mismatch");
    var offline=new Recognition{Words=words};
    Identify.AutoSearch(offline,token,(url,ct)=>{throw new IOException();});
    Ensure(offline.Winner==null&&offline.Note.Contains("unavailable"),"Offline fallback");
    using(var stop=new CancellationTokenSource()){
        bool cancelled=false;
        try{Identify.AutoSearch(new Recognition{Words=words},stop.Token,(url,ct)=>{stop.Cancel();ct.ThrowIfCancellationRequested();return hits;});}
        catch(OperationCanceledException){cancelled=true;}
        Ensure(cancelled,"Lookup cancellation");
    }
    Console.WriteLine("Online identification fixtures passed: ranking, privacy, covers, metadata, offline, cancellation");
  }
  public static void TestRelease(string sample){
    var work=Engine.Temp();
    try{
        Ensure(SafeFiles.Locked(new System.ComponentModel.Win32Exception(1175)),"Replacement error must be recoverable");
        string file=Path.Combine(work,"media.mp3");File.Copy(sample,file);
        var t=TrackLink.Parse("spotify:track:4uLU6hMCjMI75M1A2tKUQC");
        Ensure(BrowserRules.Blob("blob:https://spotisaver.net/asset",t.Home,t)&&!BrowserRules.Blob("blob:https://other.example/asset",t.Home,t),"Popup policy");
        Ensure(BrowserRules.Suggest("download","audio/mpeg")=="download.mp3"&&BrowserRules.Suggest("demo.exe","audio/mpeg")==null&&BrowserRules.Suggest("blob","text/html")==null,"Extension validation");
        t=TrackLink.Parse("https://youtu.be/abcdefghijk?si=ignored");
        var args=YouTube.Arguments(t,"deno.exe");Ensure(!args.Contains("ignored")&&args.Contains("--no-playlist")&&args.Contains("--no-plugin-dirs"),"Video arguments");
        Ensure(!YouTube.Matches(file,"bad checksum"),"Integrity check");
        var job=new Engine{Work=work};var info=new YouTube.Metadata{id="otherVideo1",title="Example - Tune",duration=12.0};
        File.WriteAllText(job.W("video.json"),Engine.Json().Serialize(info));
        bool wrong=false;try{YouTube.ConvertVideo(job,t,Path.Combine(work,"out"));}catch(IOException){wrong=true;}
        Ensure(wrong,"Wrong video ID accepted");
        info.id="abcdefghijk";File.WriteAllText(job.W("video.json"),Engine.Json().Serialize(info));
        string mp3=YouTube.ConvertVideo(job,t,Path.Combine(work,"out"));
        Ensure(Path.GetFileName(mp3)=="Example - Tune.mp3"&&BrowserRules.ValidMP3(mp3),"Direct conversion");
        Console.WriteLine("PASS local download fixture, ID mismatch, SHA refusal, MPEG validation and named output");

        var unfinished=new Project{Folder=Directory.CreateDirectory(Path.Combine(work,"pending")).FullName,Duration=65,Title="Pending",Artist="Test",Lines=new List<Line>{new Line(1,2,"Unknown")}};
        File.Copy(file,unfinished.PathFor("Instrumental.mp3"));
        Lyrics.Hold(unfinished,"Waiting");unfinished.Save();
        var reopened=Project.Open(unfinished.PathFor("Song.singlight"));
        Ensure(reopened.Pending&&reopened.Draft.Count==1&&!File.Exists(unfinished.PathFor("Lyrics.lrc")),"Pending project must not export guesses");
        var p=new Project{Folder=work,Duration=65,Title="Example",Artist="Band"};
        var lrc=new System.Text.StringBuilder();
        for(int i=0;i<9;i++){
           string words="Line "+i+" goes here";
           double when=6+i*6;
           p.Lines.Add(new Singlight.Line(when,when+3,words){Marks=new[]{0.0,.15,.36,.75}});
           lrc.AppendLine("["+Engine.Clock(when+2.5)+"]"+words);
        }
        var report=Lyrics.Compare(p,lrc.ToString(),"Fixture");
        Ensure(report.Contains("timing matches")&&Math.Abs(p.Lines[7].A-48)<.001,"Wrong global offset");
        var changed=Timing.Shift(p.Lines,-.30,p.Duration);
        Ensure(changed.Count==9&&Math.Abs(changed.Last().A-53.7)<.001&&Math.Abs(changed[0].A-5.7)<.001,"Constant correction");
        var fixture=new Singlight.Line(0,4,"First word held"){Marks=new[]{0.0,.1,.85}};
        var ticks=Timing.Centiseconds(fixture,fixture.Text);
        Ensure(ticks.SequenceEqual(new[]{40,300,60}),"Word timing");
        Console.WriteLine("PASS +2.50 s web offset auto-corrected across 9 lines, -0.30 s manual shift and word onsets");
        p.Save();
        string text=p.PathFor("Lyrics.lrc"),song=p.PathFor("Song.singlight");
        using(var hold=new FileStream(text,FileMode.Open,FileAccess.Read,FileShare.None)){
           var release=System.Threading.Tasks.Task.Run(()=>{Thread.Sleep(310);hold.Dispose();});
           p.Lines=changed;p.Save();release.Wait();
        }
        Ensure(File.ReadAllText(text).Contains("[00:05.70]")&&p.LyricsCopy==0,"Transient file lock");
        string old=File.ReadAllText(text);
        using(var lock1=new FileStream(text,FileMode.Open,FileAccess.Read,FileShare.None))
        using(var lock2=new FileStream(song,FileMode.Open,FileAccess.Read,FileShare.None)){
           var status=Lyrics.Compare(p,lrc.ToString(),"Fixture");
           p.Lines.Last().Text="Final verified line";p.Report=status;p.Save();
        }
        Ensure(p.LyricsCopy==2&&p.ProjectCopy==2&&File.ReadAllText(p.PathFor("Lyrics.lrc")).Contains("Final verified line")&&File.ReadAllText(text)==old,"Last lyric under lock");
        File.Copy(file,p.PathFor("Instrumental.mp3"));
        var loaded=Project.Open(p.PathFor("Song.singlight"));
        Ensure(loaded.ProjectCopy==2&&loaded.LyricsCopy==2&&loaded.Lines.Count==9&&loaded.Lines.Last().Text=="Final verified line","Saved project under lock");
        string movie=job.W("sample.mp4"),draft=job.W("draft.mp4");
        File.WriteAllText(movie,"old");File.WriteAllText(draft,"new");
        using(var hold=new FileStream(movie,FileMode.Open,FileAccess.Read,FileShare.None)){
            var target=SafeFiles.PublishVideo(draft,movie,"sample");
            Ensure(target==job.W("sample (2).mp4")&&File.ReadAllText(target)=="new","Locked video");
        }
        Ensure(File.ReadAllText(movie)=="old","Locked video overwritten");
        Console.WriteLine("PASS temporary and persistent sharing violations after matching, last line retained, locked originals preserved and new video exported");
    }finally{Engine.Cleanup(work);}
  }
  static void TestStudioRack(){
    var voice=new float[48000*5];var track=new float[voice.Length*2];var guide=new byte[250];
    for(int j=0;j<voice.Length;j++){
        int n=j/960;
        if(n%35>=6&&n%35<=19)guide[n]=120;
        if(n%35>=10&&n%35<=23)voice[j]=(float)(.18*Math.Sin(2*Math.PI*229*j/48000));
        track[j*2]=track[j*2+1]=(float)(.08*Math.Sin(2*Math.PI*160*j/48000));
    }
    Ensure(Master.GuideShift(voice,guide,0)==-3840,"Guide alignment");
    Ensure(Master.GuideShift(voice,new byte[250],0)==0,"Silent reference");
    var cfg=new Settings{Study=new Performance{Guided=true,SteadyOffset=true,EntryMs=80},AutoTiming=true,Trim=false,Reduction=0,Tune=0,Guide=guide};
    var normal=Master.Render(voice,track,cfg,n=>{});
    cfg.Fx.Blend=90;
    var blended=Master.Render(voice,track,cfg,n=>{});
    Ensure(!normal.Mix.SequenceEqual(blended.Mix)&&normal.Vocal.SequenceEqual(blended.Vocal),"Blend routing");
    cfg.Fx.Fix=100;
    Ensure(Master.Render(voice,track,cfg,n=>{}).Vocal.SequenceEqual(normal.Vocal),"Repair stays off until Experimental is enabled");
    cfg.Fx.ExperimentalOn=true;
    var rescue=Master.Render(voice,track,cfg,n=>{});
    Ensure(rescue.Shift==-3840&&rescue.Mix.All(v=>Math.Abs(v)<=1)&&!rescue.Vocal.SequenceEqual(normal.Vocal),"Fixer");
    cfg.Bypass=true;
    Ensure(Master.Render(voice,track,cfg,n=>{}).Vocal.SequenceEqual(voice),"Global bypass");
    cfg.Voice=0;
    var muted=Master.Render(voice,track,cfg,n=>{});
    Ensure(muted.Mix.SequenceEqual(Master.Render(new float[voice.Length],track,cfg,n=>{}).Mix),"Voice mute");
    cfg.Bypass=false;cfg.Fx.Fix=cfg.Fx.Blend=0;cfg.Fx.AirWet=0;cfg.Fx.Air=6;
    var dry=Master.Render(voice,null,cfg,n=>{});
    cfg.Fx.Air=0;
    Ensure(dry.Vocal.SequenceEqual(Master.Render(voice,null,cfg,n=>{}).Vocal),"Zero wet EQ");
    Console.WriteLine("PASS reference timing, missing reference, AI Voice Fixer, Vocal Blend, wet controls, vocal fader and bypass");
  }
  public static void Run(){
    TestStudioRack();
    var spotify=TrackLink.Parse("https://open.spotify.com/track/4uLU6hMCjMI75M1A2tKUQC");
    Ensure(BrowserRules.Site(spotify.Destination,spotify)&&BrowserRules.Site("https://cdn.spotisaver.net/mp3",spotify)&&
      !BrowserRules.Site("https://spotisaver.net.elsewhere.example",spotify)&&!BrowserRules.Site("file:///test.txt",spotify)&&
      !BrowserRules.Site("https://spotisaver.net@other.net",spotify)&&!BrowserRules.Site("http://spotisaver.net",spotify),"Browser origin");
    Ensure(BrowserRules.Audio("song.mp3","audio/mpeg")&&!BrowserRules.Audio("song.mp3.exe","audio/mpeg")&&!BrowserRules.Audio("test.mp3","text/html")&&
      !BrowserRules.Audio("test\u202e.mp3","audio/mpeg"),"Download policy");
    Ensure(Identify.Excerpt(new float[480000])==null,"Silence");
    var tune=new byte[800];var key=new byte[1200];var other=new byte[800];
    for(int j=0;j<tune.Length;j++){
        tune[j]=(byte)(100+4*(int)(6*Math.Sin(j/55.0)+2*Math.Cos(j/19.0)));
        key[j+150]=(byte)(tune[j]+12);
        other[j]=(byte)(110+4*(int)(5*Math.Cos(j/31.0)+3*Math.Sin(j/88.0)));
    }
    double same=Identify.Tune(tune,key,CancellationToken.None),different=Identify.Tune(tune,other,CancellationToken.None);
    Console.WriteLine("Transposed score {0:0.00} / unrelated score {1:0.00}",same,different);
    Ensure(same>.95&&different<.55&&Identify.Tune(new byte[300],key,CancellationToken.None)==0,"Melody");
    var candidate=new Recognition{Words="one warm summer day the ocean called us home"};
    var track=new Project{Artist="Singer",Title="Song",Lines=new List<Line>{new Line(1,5,"One warm summer day, the ocean called us home!")}};
    Identify.Compare(candidate,track,CancellationToken.None);
    Ensure(candidate.Winner!=null&&candidate.Winner.Name.Title=="Song","Words");
    track.Artist="Cover";Identify.Compare(candidate,track,CancellationToken.None);
    Ensure(candidate.Winner==null,"Ambiguous cover selected");
    var data=Identify.ParseWeb(@"{""response"":{""sections"":[{""hits"":[{""result"":{""primary_artist"":{""name"":""Singer""},""title"":""Test""}}]}]}}");
    Ensure(data.Count==1&&data[0].Name.Artist=="Singer"&&data[0].Name.Title=="Test","Online suggestions");
    TestSearch();TestRepair();TestCatalog();
    var fast=Enumerable.Range(0,655).Select(i=>tune[(int)(i*1.22)]).ToArray();
    double sped=Identify.Tune(fast,key,CancellationToken.None);
    Console.WriteLine("Faster melody score "+sped);
    Ensure(sped>.80,"Solo tempo");
    var activeTune=Enumerable.Range(0,48000*18).Select(i=>i<48000*4?0f:(float)(.1*Math.Sin(.05*i))).ToArray();
    int at=HumClip.Best(activeTune,null);
    Ensure(at>=3*48000&&at<=8*48000&&HumClip.Pcm(activeTune,at).Length==320000,"10s clip");
    Ensure(HumClip.Pcm(new float[480000],0)==null&&HumClip.Pcm(activeTune,48000*14)==null,"Invalid clip");
    Ensure(HumClip.Allowed(HumClip.Page)&&!HumClip.Allowed("http://aha-music.com/humming-song-finder")&&!HumClip.Allowed("https://aha-music.com.example/humming-song-finder")&&!HumClip.Allowed("https://aha-music.com/upload"),"Search origin");
    Ensure(HumPage.Clean("The Band")&&!HumPage.Clean("bad\nname"),"Screened metadata");
    Console.WriteLine("PASS melody clip, duration and site restriction");
    var rng=new Random(0);
    foreach(double hz in new double[]{108,214.8,225,432,447}){
        double target=440*Math.Pow(2,Math.Round(12*Math.Log(hz/440,2))/12);
        var x=new float[2*48000];
        for(int j=0;j<x.Length;j++){double u=2*Math.PI*hz*j/48000;x[j]=(float)(.15*Math.Sin(u)+.04*Math.Sin(2*u));}
        var enabled=(float[])x.Clone();Pitch.Correct(enabled,.6);
        var dry=Master.Render(x,null,new Settings{Bypass=true,Trim=false},n=>{});
        Ensure(dry.Vocal.SequenceEqual(x)&&dry.VocalChannels==1,"Filters off");
        double f=Frequency(enabled);Pitch.Correct(x,1);
        Console.WriteLine("Pitch {0:F2} -> {1:F2} (60%) -> {2:F2} (100%), target {3:F2}",hz,f,Frequency(x),target);
        Ensure(Math.Abs(f-target)<.57*Math.Abs(hz-target)&&Math.Abs(Frequency(x)-target)<.6,"Tuning");
    }
    var noise=Enumerable.Range(0,48000).Select(i=>(float)(rng.NextDouble()-.5)).ToArray();
    var missed=Enumerable.Range(0,96000).Select(i=>(float)(.1*Math.Sin(2*Math.PI*i*208/48000))).ToArray();
    var notes=Enumerable.Repeat((byte)((57-28)*4),100).ToArray();
    Pitch.Correct(missed,.8,notes);
    Console.WriteLine("Song guide: 208 Hz to {0:F2} Hz, goal 220 Hz",Frequency(missed));
    Ensure(Math.Abs(Frequency(missed)-220)<3,"Song guide correction");
    var copy=(float[])noise.Clone();Pitch.Correct(copy,1);Ensure(noise.SequenceEqual(copy),"Unvoiced audio");
    var bytes=new byte[32];Audio.Pack(noise,0,bytes,0);Ensure(bytes.All(b=>b==0),"Mute");
    Audio.Pack(noise,0,bytes,.5f);Ensure(Math.Abs(BitConverter.ToInt16(bytes,0)-16383.5*noise[0])<1,"Preview gain");
    var a=TrackLink.Parse("https://open.spotify.com/intl-de/track/4uLU6hMCjMI75M1A2tKUQC?si=test");
    Ensure(a!=null&&a.Site=="SpotiSaver"&&!a.Destination.Contains("si=")&&TrackLink.Parse("spotify:track:4uLU6hMCjMI75M1A2tKUQC").Source==a.Source,"Spotify link");
    foreach(var s in new[]{"https://youtu.be/abcdefghijk?t=9","https://www.youtube.com/shorts/abcdefghijk","https://music.youtube.com/watch?list=test&v=abcdefghijk"})
     Ensure(TrackLink.Parse(s)!=null&&TrackLink.Parse(s).Source=="https://www.youtube.com/watch?v=abcdefghijk","Video URL normalization");
    foreach(var s in new[]{"https://www.youtube.com.bad/watch?v=abcdefghijk","file:///C:/fake.mp3","https://open.spotify.com/playlist/4uLU6hMCjMI75M1A2tKUQC","https://fake@youtu.be/abcdefghijk"})
     Ensure(TrackLink.Parse(s)==null,"Invalid link accepted");
    var name=SongName.Parse("A Singer - A Title (SPOTISAVER).mp3","","");
    Ensure(name.Artist=="A Singer"&&name.Title=="A Title"&&SongName.Stem("A Singer","A: Title?")=="A Singer - A Title","Metadata");
    var p=new Project{Duration=12.5,Title="Winter",Artist="Example",Lines=new List<Line>{new Line(0,2,"Come by the open dore today"),new Line(3.1,5,"Running across the snow"),new Line(6,8,"What could this be")}};
    string json="[{\"artistName\":\"Example\",\"trackName\":\"Winter\",\"duration\":12,\"syncedLyrics\":\"[00:00.00]Come by the open door today\\n[00:03.00]Running across the snow\\n[00:06.00]A flock of green birds\"}]";
    var records=Engine.Json().Deserialize<Lyrics.Record[]>(json);
    var record=Lyrics.Match(p,records);Ensure(record!=null,"Record lookup");
    p.Duration=26;Ensure(Lyrics.Match(p,records)==null,"Wrong version accepted");p.Duration=12.5;
    p.Artist="Different";Ensure(Lyrics.Match(p,records)==null,"Wrong artist accepted");p.Artist="Example";
    Console.WriteLine(Lyrics.Compare(p,record.syncedLyrics,"Mock LRCLIB"));
    Ensure(p.Lines[0].Text.Contains("door")&&p.Lines[0].Detected.Contains("dore")&&p.Lines[1].A==3.1&&p.Lines[1].B==5&&p.Lines[2].Check=="Review","Verification");
    string temp=Engine.Temp();
    try{
        var watcher=new Downloads(temp);
        string f=Path.Combine(temp,"file.mp3");
        File.WriteAllBytes(f,bytes);Ensure(watcher.Ready().Count==0&&watcher.Ready().Single()==f,"Downloads watcher");
        Ensure(!BrowserRules.ValidMP3(f),"Non-audio rejected");
        var lines=new List<Line>();string file=Path.Combine(temp,"voice.raw");
        using(var writer=new BinaryWriter(File.Create(file))){
            for(int i=0;i<8;i++){
                lines.Add(new Line(i,i+1,"Test voice "+i));
                double hz=i%2==0?145:320;
                for(int j=0;j<16000;j++)writer.Write((short)(12000*Math.Sin(2*Math.PI*hz*j/16000)));
            }
        }
        Ensure(Duet.Label(lines,file,CancellationToken.None)&&lines.All(l=>l.Singer==1+(int)l.A%2),"Duet detection");
        var melody=Pitch.Melody(file,CancellationToken.None);
        Ensure(melody.Take(150).All(x=>x==0)&&melody[170]!=0&&melody[220]>melody[170],"Three-second lead-in and melody");
        p.PitchGuide=Convert.ToBase64String(melody);
        p.Folder=temp;p.AudioStem=SongName.Stem(p.Artist,p.Title);p.Lines[1].Singer=2;p.Lines[2].Singer=3;
        p.Save();File.Copy(f,p.PathFor("Instrumental.mp3"));
        var read=Project.Open(p.PathFor("Song.singlight"));
        Ensure(read.Lines[1].Singer==2&&read.Lines[2].Singer==3&&read.Guide().SequenceEqual(melody)&&read.Report==p.Report&&Path.GetFileName(read.PathFor("Karaoke.mp4"))=="Example - Winter.mp4","Reopen");
        Singlight.Video.Design(read,temp);string ass=File.ReadAllText(Path.Combine(temp,"words.ass"));
        Ensure(ass.Contains("VOICE A")&&ass.Contains("VOICE B")&&ass.Contains("BOTH")&&ass.Contains("&HD0F364&")&&ass.Contains("&HCB96FF&")&&ass.Contains("&H71D2FF&"),"Duet subtitles");
    }finally{Engine.Cleanup(temp);}
    Console.WriteLine("PASS pitch, dry vocal, volume, links, download detection, naming, web comparison, duet and project tests");
  }
  public static void MatchTake(string wav,string project){
    var input=Audio.Decode(wav,false);
    var r=Identify.Analyze(input,CancellationToken.None,new[]{Path.GetFullPath(project)});
    Console.WriteLine("Speech characters {0}, voiced frames {1}, result {2}",r.Words.Length,r.Melody.Count(v=>v!=0),r.Note);
    foreach(var result in r.Results)Console.WriteLine("{0} / {1:0.00}",result,result.Score);
    var p=Project.Open(Path.GetFullPath(project));
    Console.WriteLine("Melody similarity {0:0.00}",Identify.Tune(r.Melody,p.Guide(),CancellationToken.None));
    Ensure(r.Words.Length>0&&r.Winner!=null&&r.Winner.Name.Title==p.Title,"Unidentified");
    Console.WriteLine("PASS vocal excerpt recognition");
  }
  public static void ConvertClip(string path){
    var job=new Engine{Work=Environment.CurrentDirectory,Duets=true,Report=(n,t)=>Console.WriteLine(n+" "+t)};
    string test=Path.GetFullPath("input-test.mp3");
    job.FF("-ss 24 -i "+Engine.Q(Path.GetFullPath(path))+" -t 15 -vn -map_metadata 0 -codec:a libmp3lame -b:a 192k "+Engine.Q(test));
    var name=SongName.Read(test);Console.WriteLine(name.Artist+" / "+name.Title);
    job.Separate(test,Environment.CurrentDirectory,false,"auto",null,"Aurora",720);
    var p=job.Song;
    Console.WriteLine("Unconfirmed local lines "+p.Draft.Count+" duration "+p.Duration);
    Ensure(p.Artist==name.Artist&&p.Title==name.Title&&p.Pending&&p.Draft.Count>0&&p.Guide()!=null,"Transcription and pitch guide");
    p.Draft=null;p.LyricSource="Test";p.Lines=new List<Line>{new Line(0,3,"Come sing along"),new Line(3,7,"This is the second voice"){Singer=2},new Line(7,13,"Now we sing together"){Singer=3}};
    job.Render(p,80);
    File.Copy(p.PathFor("Karaoke.mp4"),"test-video.mp4",true);
    float[] mix=Audio.Decode("test-video.mp4",true,true);
    Ensure(Math.Abs(mix.Length/96000.0-p.Duration-3)<.15,"Render duration");
    Console.WriteLine("PASS conversion to video and studio decode");
  }
 }
}
