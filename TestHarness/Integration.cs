using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using Project=Singlight.Project;
using Engine=Singlight.Studio;
namespace VoiceRoom {
 internal partial class Studio {
    internal async Task ExerciseSession(Project p,Project other){
        File.Copy(Path.Combine(Environment.CurrentDirectory,"Fixtures","input.mp3"),"check.mp3",true);
        pages.SelectedIndex=0;
        var sound=(CheckBox)Win.FindName("ReadySound");
        foreach(bool enabled in new[]{false,true}){
            sound.IsChecked=enabled;
            sound.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(Preferences.Load().MuteCompletion==enabled)throw new Exception("Ready sound setting");
        }
        Console.WriteLine("PASS remembered ready sound setting");
        var quality=(ComboBox)maker.View.FindName("Quality");
        quality.SelectedIndex=1;
        if(!Preferences.Load().EnhancedRemoval)throw new Exception("Enhanced not saved");
        var pending=new Project{Title="Fixture (Acoustic)",Artist="Demo",Duration=4,
            Folder=Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory,"Pending")).FullName};
        File.Copy("check.mp3",pending.PathFor("Instrumental.mp3"),true);
        pending.Lines.Add(new Singlight.Line(.3,2.2,"Silver lantern"));
        Singlight.Lyrics.Hold(pending,"Needs lyrics");pending.Save();
        maker.Open(pending.PathFor("Song.singlight"));
        var preview=(CheckBox)maker.View.FindName("Review");
        var go=(Button)maker.View.FindName("Go");
        if(preview!=null||!go.IsEnabled||
            !Object.Equals(go.Content,"Retry lyrics"))throw new Exception("No review before retry");
        var watch=(Button)maker.View.FindName("Watch");
        if(!watch.IsEnabled||!Object.Equals(watch.Content,"Review draft")||
            !((TextBlock)maker.View.FindName("LyricTitle")).Text.Contains("No video created"))throw new Exception("Missing draft recovery");
        using(var review=new Singlight.Editor(pending,true)){
            var grid=review.Controls.OfType<System.Windows.Forms.DataGridView>().Single();
            if(grid.Rows.Count!=1||!Object.Equals(grid.Rows[0].Cells[4].Value,"Review"))throw new Exception("Draft rows unavailable");
            grid.Rows[0].Cells[2].Value="Temporary correction";
        }
        if(!pending.Pending||pending.Draft[0].Text!="Silver lantern")throw new Exception("Draft changed on cancel");
        Console.WriteLine("PASS visible lyric failure, review and cancel without changing saved draft");
        string pendingFile=pending.PathFor("Song.singlight");
        string originalProject=File.ReadAllText(pendingFile);
        var recent=Existing(new[]{pendingFile},false,pending.Folder).Single();
        bool blocked=false;
        try{InspectProject(recent);}catch(IOException){blocked=true;}
        if(!blocked||!File.Exists(pendingFile))throw new Exception("Moved the active project");
        maker.Open(other.PathFor("Song.singlight"));
        string keepFile=Path.Combine(pending.Folder,"keep.txt");
        File.WriteAllText(keepFile,"preserve me");
        NoteProject(pending);
        var recentItems=Get<StackPanel>("RecentItems");
        Func<bool> hasDelete=()=>recentItems.Children.OfType<DockPanel>().SelectMany(x=>x.Children.OfType<Button>())
            .Any(x=>x.Content is System.Windows.Shapes.Path && System.Windows.Automation.AutomationProperties.GetName(x).StartsWith("Delete project ")&&Convert.ToString(x.ToolTip).Contains(pendingFile));
        for(int i=0;i<80&&!hasDelete();i++)await Task.Delay(25);
        if(!hasDelete())throw new Exception("Missing project delete button");
        var selection=InspectProject(recent);
        if(selection.Whole||selection.Files.Length!=2)throw new Exception("Mixed folder selection");
        blocked=false;
        using(var locked=File.Open(pendingFile,FileMode.Open,FileAccess.Read,FileShare.Read)){
            try{DeleteConfirmed(recent,selection);}catch(IOException){blocked=true;}
        }
        if(!blocked||File.ReadAllText(pendingFile)!=originalProject||!File.Exists(pending.PathFor("Instrumental.mp3"))||
            !Preferences.Data.RecentVideos.Contains(pendingFile))throw new Exception("Locked file did not roll back");
        string duplicate=Path.Combine(pending.Folder,"Song (2).singlight");
        File.Copy(pendingFile,duplicate);
        if(InspectProject(recent).Files.Length!=1)throw new Exception("Shared media selected");
        File.Move(duplicate,duplicate+".kept");
        DeleteConfirmed(recent,selection);
        if(File.Exists(pendingFile)||File.Exists(pending.PathFor("Instrumental.mp3"))||
            File.ReadAllText(keepFile)!="preserve me"||!File.Exists("check.mp3")||!File.Exists(duplicate+".kept")||
            Preferences.Data.RecentVideos.Contains(pendingFile)||Directory.GetFileSystemEntries(pending.Folder).Length!=2)
            throw new Exception("Mixed folder delete");
        var complete=new Project{Title="Complete",Artist="Maker",Duration=4,Dual=true,NamedVideo=true,AudioStem="Maker - Complete",
            Folder=Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory,"Maker - Complete - Karaoke")).FullName};
        complete.Lines.Add(new Singlight.Line(.3,2.2,"Blue lantern"));
        foreach(string fileName in new[]{"Instrumental.mp3","Original.singlight.mp3","WithVocals.mp4","Karaoke.mp4","Cover.png","Wave.dat"})
            File.WriteAllText(complete.PathFor(fileName),"test");
        complete.Save();
        string fullProject=complete.PathFor("Song.singlight");
        var selectedProject=Existing(new[]{fullProject},false,complete.Folder).Single();
        var allFiles=InspectProject(selectedProject);
        if(!allFiles.Whole||allFiles.Files.Length!=8)throw new Exception("Missing project files");
        string added=Path.Combine(complete.Folder,"my recording.mp3");
        File.WriteAllText(added,"keep this");
        blocked=false;
        try{DeleteConfirmed(selectedProject,allFiles);}catch(IOException){blocked=true;}
        if(!blocked||File.ReadAllText(added)!="keep this")throw new Exception("Unchecked files after confirmation");
        File.Move(added,Path.Combine(pending.Folder,"kept.mp3"));
        var nested=Directory.CreateDirectory(Path.Combine(complete.Folder,"extras","takes"));
        File.WriteAllText(Path.Combine(nested.FullName,"custom.wav"),"take");
        Directory.CreateDirectory(Path.Combine(complete.Folder,"empty"));
        var fullTree=InspectProject(selectedProject);
        if(!fullTree.Whole||fullTree.Files.Length!=9||fullTree.Dirs.Length!=3)throw new Exception("Missing nested files");
        DeleteConfirmed(selectedProject,fullTree);
        var grip=Get<System.Windows.Controls.Primitives.Thumb>("RecentHeightGrip");
        Preferences.Data.RecentHeight=80;ApplyRecentSize();
        grip.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(0,40){RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragDeltaEvent});
        if(Get<ScrollViewer>("RecentScroll").Height!=120)throw new Exception("Recent resize");
        Preferences.Data.RecentHeight=0;ApplyRecentSize();
        Console.WriteLine("PASS recent resize and nested folder cleanup");
        if(Directory.Exists(complete.Folder)||!File.Exists("check.mp3")||!File.Exists(keepFile))
            throw new Exception("Whole project delete");
        Console.WriteLine("PASS permanent project deletion, both videos, shared files, active session, changed folder and locked-file rollback");
        if(!Object.Equals(watch.Content,"Preview song"))throw new Exception("Preview did not reset");
        if(preview!=null)throw new Exception("Unexpected preview option");
        Console.WriteLine("PASS reopen pending project, retry button and preview option");
        if(quality.SelectedIndex!=0||!Preferences.Load().EnhancedRemoval)throw new Exception("Project replaced preference");
        await maker.TestInputHandoff(p);
        maker.Open(Path.GetFullPath("check.mp3"));
        if(quality.SelectedIndex!=1)throw new Exception("Enhanced not restored");
        maker.TestLinks();
        if(quality.SelectedIndex!=1)throw new Exception("Import lost quality");
        quality.SelectedIndex=0;
        if(Preferences.Load().EnhancedRemoval)throw new Exception("Standard not saved");
        Console.WriteLine("PASS hidden import, loading bar, cancel, MP3 handoff, saved Enhanced and Standard");
        await TestBrowser();
        await SendToRecorder(p,true);
        if(!OnRecord||!HasTrack||songProject!=p||Pick("BackingMode").SelectedIndex!=0||
            Recording||stage==null||!stage.Visible||sessionKey!=3)throw new Exception("Automatic Record transfer");
        if(Pick("BackingKey").Text!="C minor  (+3)")throw new Exception("Wrong label after rendering: "+Pick("BackingKey").Text);
        var music=back;
        if(Label("BackingOriginal").Text!="A minor")throw new Exception("Original key display");
        Console.WriteLine("PASS fixed original and adjustable singing key");
        Pick("BackingMode").SelectedIndex=1;
        for(int j=0;j<600&&Locked;j++)await Task.Delay(50);
        if(Locked||songProject!=p||back==music||Pick("BackingMode").SelectedIndex!=1||sessionKey!=3)throw new Exception("Vocal version switch");
        Pick("BackingMode").SelectedIndex=0;
        for(int j=0;j<600&&Locked;j++)await Task.Delay(50);
        if(Locked||!music.Take(400000).SequenceEqual(back.Take(400000)))throw new Exception("Restore instrumental");
        Console.WriteLine("PASS Record handoff, idle microphone, both versions, existing instrumental reuse");
        Pick("BackingKey").SelectedIndex=6;
        for(int j=0;j<600&&Locked;j++)await Task.Delay(50);
        if(Pick("BackingKey").Text!="A minor  (0)"||Locked||sessionKey!=0||Pick("BackingMode").SelectedIndex!=0||songProject!=p)
            throw new Exception("Re-key the guide without stale backing");
        Console.WriteLine("PASS recording key change with instrumental selected");
        var sample=Enumerable.Range(0,Audio.Rate*5).Select(n=>(float)(.19*Math.Sin(n*Math.PI*2*233/Audio.Rate))).ToArray();
        Adopt(sample);await Render();busy=false;Refresh();
        if(!NeedsSave||source!=sample||result.Mix==null||back==null)throw new Exception("Monitor and mix");
        var mix=result.Mix;
        string outDir=Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory,"TakeExport")).FullName;
        foreach(int version in new[]{2,1,0}){
            Choose(version);
            string target=Path.Combine(outDir,version==2?"mix.mp3":version==1?"master.wav":"original.wav");
            await SaveVersion(target);
            if(!File.Exists(target)||result.Mix!=mix||source!=sample||!saved[version])
                throw new Exception("Save version "+version);
            if(version==0){
                if(Label("Status").Text.Contains("LUFS"))throw new Exception("Leveled original");
            }else{
                var meter=RecordingLevel.Inspect(target);
                if(!Label("Status").Text.Contains("LUFS")||Math.Abs(meter.Integrated+14)>.5||meter.Peak>-1)
                    throw new Exception("Recording export "+version+" "+meter.Summary);
                Console.WriteLine("PASS Record tab "+versions[version]+" save: "+meter.Summary);
            }
        }
        Console.WriteLine("PASS actual Record tab saves for original, master, and mix");
        await Render();busy=false;Refresh();mix=result.Mix;
        await SendToRecorder(other,true);
        OpenSession(other.PathFor("Song.singlight"));
        if(source!=sample||result.Mix!=mix||songProject!=p||!NeedsSave||Locked)throw new Exception("Unsaved take interrupted");
        permitDiscard=true;
        OpenSession(other.PathFor("Song.singlight"));
        for(int j=0;j<600&&Locked;j++)await Task.Delay(50);
        if(Locked||Have||!HasTrack||!SongKey.SameFile(backingPath,other.PathFor("Karaoke.mp4"))||
            !SongKey.SameFile(Preferences.Data.RecentVideos[0],other.PathFor("Song.singlight")))throw new Exception("Recent project switch");
        Console.WriteLine("PASS Replace singer mix, protect unsaved recording, switch recent project");
        Win.Close();
    }
 }
 internal static class Integration {
    static void Ensure(bool ok,string name){if(!ok)throw new Exception(name);}
    static void CheckRecordingLevels(Engine gen){
        Ensure(!RecordingLevel.Applies(0,new Result())&&!RecordingLevel.Applies(1,new Result())&&
            RecordingLevel.Applies(1,new Result{Analysis=new TakeAnalysis()})&&RecordingLevel.Applies(2,new Result()),"Export selection");
        foreach(string kind in new[]{"quiet","loud","transients","silence","short"}){
            int ch=kind=="quiet"||kind=="short"?1:2;
            int frames=kind=="short"?12000:5*Audio.Rate+37;
            float amplitude=kind=="quiet"?.022f:kind=="loud"?.89f:kind=="silence"?0f:.062f;
            var samples=new float[frames*ch];
            for(int n=0;n<frames;n++){
                double t=n/(double)Audio.Rate;
                float value=amplitude*(float)(.74*Math.Sin(2*Math.PI*331*t)+.26*Math.Sin(2*Math.PI*1400*t));
                if(kind=="transients"&&n%48000==24000)value=.99f;
                samples[n*ch]=value;
                if(ch==2)samples[n*ch+1]=value*.5f;
            }
            var original=(float[])samples.Clone();
            foreach(string ext in new[]{".wav",".mp3"}){
                string target=gen.W(kind+ext);
                var read=Audio.SaveSelected(target,samples,ch,true);
                Ensure(samples.SequenceEqual(original),"Input buffer modified");
                var decoded=ext==".wav"?Audio.ReadWave(target):Audio.Decode(target,ch==2);
                Ensure(decoded.Length==samples.Length,"Wrong frame count "+kind+ext+" "+decoded.Length+" expected "+samples.Length);
                Ensure(read.Peak<=-1.0,"Peak ceiling "+kind+ext+" "+read.Summary);
                if(kind=="silence")Ensure(decoded.All(x=>x==0),"Silence raised");
                else if(kind=="short")Ensure(decoded.Max(x=>Math.Abs(x))<.12,"Short clip overboost");
                else{
                    if(kind!="transients"){
                        double cross=0,a=0,b=0;
                        for(int n=0;n<samples.Length;n++){
                            cross+=samples[n]*decoded[n];a+=samples[n]*samples[n];b+=decoded[n]*decoded[n];
                        }
                        Ensure(cross/Math.Sqrt(a*b)>.995,"Waveform drift "+kind+ext);
                    }
                    Ensure(Math.Abs(read.Integrated+14)<=.4,"Integrated target "+kind+ext+" "+read.Summary);
                    // Cross-check the encoded file with a different FFmpeg filter.
                    var log=gen.Run("ffmpeg.exe","-nostdin -nostats -hide_banner -i "+Engine.Q(target)+
                        " -af loudnorm=I=-14:TP=-1:LRA=11:print_format=json -f null -");
                    Func<string,double> metric=name=>Double.Parse(System.Text.RegularExpressions.Regex.Match(
                        log,"\""+name+"\"\\s*:\\s*\"([-0-9.]+)\"").Groups[1].Value,Engine.CI);
                    double measured=metric("input_i"),peak=metric("input_tp");
                    Ensure(Math.Abs(measured+14)<.55&&peak<=-1.0,"Cross-check "+kind+ext+" "+measured+" / "+peak);
                    Console.WriteLine("PASS saved {0}{1} cross-check: {2} LUFS / {3} dBTP",kind,ext,measured,peak);
                    if(ch==2&&ext==".wav"){
                        for(int j=0;j<decoded.Length;j+=2)
                            Ensure(Math.Abs(decoded[j+1]-.5*decoded[j])<.0001,"Unlinked stereo channels");
                    }
                }
            }
        }
        var raw=new float[48000];raw[888]=.15f;
        var plain=gen.W("raw.wav");var dry=gen.W("dry.wav");
        Audio.Save(plain,raw,1);Audio.SaveSelected(dry,raw,1,false);
        Ensure(File.ReadAllBytes(plain).SequenceEqual(File.ReadAllBytes(dry)),"Bypass changed WAV");
        string absent=gen.W("absent");
        try{Audio.SaveSelected(Path.Combine(absent,"test.wav"),raw,1,true);throw new Exception("Missing directory accepted");}
        catch(DirectoryNotFoundException){}
        Ensure(!Directory.GetFiles(gen.Work,"VoiceRoom-*").Any(),"Temporary audio left behind");
        Console.WriteLine("PASS stereo image, duration, bypass, silence, short clips and export cleanup");
    }
    static void CheckNamedKeys(){
        for(int key=0;key<24;key++){
            var notes=key<12?new[]{0,4,7}:new[]{0,3,7};
            var samples=new float[Audio.Rate*3];
            foreach(var step in notes){
                double hz=130.81278265*Math.Pow(2,(key%12+step)/12.0);
                for(int i=0;i<samples.Length;i++)samples[i]+=(float)((step==0?.24:.14)*Math.Sin(i*2*Math.PI*hz/Audio.Rate));
            }
            int found=MusicalKey.Estimate(samples,1);
            Ensure(found==key,"Key "+key+" estimated "+found);
            for(int shift=-6;shift<=6;shift++){
                int moved=MusicalKey.Move(key,shift);
                Ensure(moved/12==key/12&&MusicalKey.Move(moved,-shift)==key,"Mode or shift");
            }
        }
        Console.WriteLine("PASS detected 24 major and minor triads, round-tripped 312 shifts");
    }
    static int Frequency(float[] x){
        int count=0;
        for(int n=Audio.Rate*4;n<Audio.Rate*5;n++)if(x[n-1]<=0&&x[n]>0)count++;
        return count;
    }
    [STAThread] public static int Main(){
        try{
            var temp=Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory,"Fixtures")).FullName;
            var gen=new Engine{Work=temp};
            gen.FF("-f lavfi -i sine=frequency=220:sample_rate=44100:duration=4 -ac 2 -c:a libmp3lame -b:a 192k -metadata artist=Demo -metadata title=Fixture input.mp3");
            var sample=gen.W("input.mp3");var lrc=gen.W("notes.lrc");
            File.WriteAllText(lrc,"[00:00.40]Silver light\n[00:02.00]אור כחול");
            Singlight.Lyrics.TestArtistNames();
            Singlight.Lyrics.TestIsraelSource();
            Singlight.Lyrics.TestRepeatAudio();
            Singlight.Lyrics.TestRecordings();
            Singlight.Lyrics.TestHebrew();
            Singlight.Lyrics.TestHurricane(gen.Work);
            CheckRecordingLevels(gen);
            CheckNamedKeys();
            Ensure(MusicalKey.FromFile(sample)==-1,"Single tone incorrectly assigned a key");
            Singlight.Lyrics.TestAutomaticRetry();
            Singlight.Lyrics.TestAcoustic();
            Singlight.Lyrics.TestAcousticSources();
            StudioTests.TestRelease(sample);
            StudioTests.Run();
            // Read only the artist's public metadata. Never log or save the description.
            var profile=Singlight.Lyrics.Profile(new Project{Artist="Ninth Key",Title="Dark Time Sunshine",Duration=226});
            string publisher=null;
            using(var cancel=new CancellationTokenSource(12500)){
                try{publisher=Singlight.Lyrics.Publisher(profile,cancel.Token);}
                catch(Exception ex){Console.WriteLine("Publisher unavailable from runner ({0}), using offline fixtures",ex.GetType().Name);
                    try{
                        var url="https://www.lyricsbull.com/dark-time-sunshine-lyrics-ninth-key-ekoh-lo-spirit/";
                        using(var wc=new System.Net.WebClient()){
                            wc.Headers["User-Agent"]="SinglightStudio/2.20 (https://antonbwxp-blip.github.io/Singlight/)";
                            wc.Encoding=System.Text.Encoding.UTF8;
                            string page=wc.DownloadString(url);
                            var r=System.Text.RegularExpressions.Regex.Match(page,@"(?i)\[Verse 1");
                            Console.WriteLine("Secondary source bytes {0}, section at {1}, verified rows {2}",page.Length,r.Success?r.Index:-1,Singlight.Lyrics.AlternateRows(profile,page).Length);
                        }
                    }catch(Exception e){Console.WriteLine("Secondary unavailable ({0})",e.GetType().Name);}
                }
            }
            if(publisher!=null){
                var rows=Singlight.Lyrics.CleanSheet(publisher);
                Ensure(rows.Length==76&&Singlight.Lyrics.Digest(rows)==profile.digest,"Incomplete publisher text");
                Console.WriteLine("PASS live lookup matched artist fingerprint for 76 lines");
            }
            var happy=new Project{Artist="Ninth Key",Title="What Happy Feels Like",Duration=170};
            var sheet=Singlight.Lyrics.Profile(happy);
            Ensure(sheet!=null&&sheet.video=="KuenrrB5D30"&&Singlight.Lyrics.Profile(new Project{Artist="Ninth Key",Title="HAPPY FEELS LIKE",Duration=170})==sheet,"Happy title aliases");
            Ensure(Singlight.Lyrics.Profile(new Project{Artist="Ninth Key",Title=happy.Title,Duration=195})==null,"Wrong cut");
            using(var timeout=new CancellationTokenSource(23000)){
                string body=Singlight.Lyrics.Publisher(sheet,timeout.Token);
                var lines=Singlight.Lyrics.CleanSheet(body);
                Ensure(lines.Length==72&&Singlight.Lyrics.Digest(lines)==sheet.digest,"Happy source mismatch");
                Console.WriteLine("PASS HAPPY FEELS LIKE live lookup and artist digest");
                int pos=0;
                foreach(var line in lines){
                    string[] words=line.Split(' ');int size=words.Length;
                    for(int j=0;j<size;j++)if((pos+j)%4==2)words[j]="misheard";
                    happy.Lines.Add(new Singlight.Line(1+.4*pos,1+.4*(pos+size),String.Join(" ",words)));
                    pos+=size;
                }
                Singlight.Lyrics.Hold(happy,"Unconfirmed");
                Singlight.Lyrics.Resolve(happy,timeout.Token,body);
                Ensure(!happy.Pending&&happy.Lines.Count==72&&Singlight.Lyrics.Digest(happy.Lines.Select(l=>l.Text))==sheet.digest,"Happy lyrics retry");
                Console.WriteLine("PASS HAPPY FEELS LIKE retry, 72 lines and 417 words, one in four misheard");
            }
            var songs=new Project[3];
            for(int mode=0;mode<=2;mode++){
                var job=new Engine{Duets=mode==2,WebCheck=false,InstrumentalOnly=mode==1,KeepVocals=mode==2,KeepInputCopy=mode==1};
                job.Separate(sample,temp,false,"en",lrc,"Aurora",720);
                var p=job.Song;
                p.OriginalKey=21;
                p.Transpose=mode==2?-3:3;
                job.Render(p,0);
                var q=Project.Open(p.PathFor("Song.singlight"));songs[mode]=q;
                Ensure(q.OriginalKey==21&&q.Transpose==p.Transpose&&q.Dual==(mode==0)&&q.KeepVocals==(mode==2),"Export settings");
                if(mode==1)Ensure(q.StoredOriginal&&Engine.Hash(q.PathFor("Original.singlight.mp3"))==Engine.Hash(sample),
                    "Instrumental-only export did not preserve the exact input");
                Ensure(Directory.GetFiles(q.Folder,"*.mp4").Length==(mode==0?2:1),"MP4 count");
                Ensure(File.Exists(q.PathFor("Karaoke.mp4"))&&q.Lines.Count==2&&q.Lines[1].Text=="אור כחול","Primary video and bilingual lines");
                if(mode!=1){
                    var full=q.PathFor(mode==0?"WithVocals.mp4":"Karaoke.mp4");
                    Ensure(full.Contains("With Vocals"),"Video name");
                    var data=Audio.Decode(full,false,true);
                    var original=Audio.Decode(full,false,true,0,0,-q.Transpose,true);
                    Ensure(Math.Abs(data.Length-7*Audio.Rate)<4800&&Math.Abs(original.Length-7*Audio.Rate)<4800,"Timeline length");
                    Ensure(!data.Take(2*Audio.Rate).Any(v=>Math.Abs(v)>.001)&&!original.Take(2*Audio.Rate).Any(v=>Math.Abs(v)>.001),"Count in");
                    int freq=Frequency(data),back=Frequency(original);
                    Console.WriteLine("Measured {0} Hz at {1} semitones, {2} Hz restored",freq,q.Transpose,back);
                    Ensure(Math.Abs(freq-220*Math.Pow(2,q.Transpose/12.0))<3&&Math.Abs(back-220)<3,"Correct pitch");
                    if(mode==2){
                        Ensure(q.StoredBacking&&File.Exists(q.PathFor("Backing.singlight.mp3")),"Saved MP3 backing");
                        var reuse=SongKey.Read(q,2*data.Length,q.Transpose,true);
                        Ensure(reuse.Length==2*data.Length&&!reuse.Take(Audio.Rate*6).Any(v=>v!=0),"Aligned backing");
                    }
                }
                Console.WriteLine("PASS export mode "+mode+", project reopen, video files");
            }
            KaraokePane.TestDownloadCleanup(sample,temp,songs);
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var studio=new Studio(temp);
            var win=studio.Win;win.ShowInTaskbar=false;win.Opacity=0;
            win.Show();win.UpdateLayout();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(win.Dispatcher));
            var task=studio.ExerciseSession(songs[0],songs[1]);
            if(!task.IsCompleted){
                var frame=new DispatcherFrame();
                task.GetAwaiter().OnCompleted(()=>frame.Continue=false);
                Dispatcher.PushFrame(frame);
            }
            task.GetAwaiter().GetResult();app.Shutdown();
            Console.WriteLine("PASS full Windows integration");return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
 }
}
namespace Singlight {
 public static partial class Lyrics {
    static Project HurricaneFixture(string[] rows,double shift){
        var p=new Project{Artist="Eden Golan",Title="Hurricane",Duration=179+shift,Theme="Aurora"};
        // Simulate noisy English recognition without the last Hebrew verse.
        for(int row=0;row<33;row++){
            var tokens=rows[row].Split(' ');
            for(int n=2;n<tokens.Length;n+=4)tokens[n]="misheard";
            p.Lines.Add(new Line(HurricaneStarts[row]+shift,HurricaneEnd(row)+shift,String.Join(" ",tokens)));
        }
        return p;
    }
    static void TestStorm(bool ok,string step){
        if(!ok)throw new InvalidDataException("Hurricane: "+step);
    }
    internal static void TestHebrew(){
        Action<bool,string> guard=(ok,step)=>{if(!ok)throw new InvalidDataException("Hebrew "+step);};
        var p=new Project{Title="אורות לניסוי",Artist="Demo / שירה לב",Duration=84};
        var rows=Enumerable.Range(0,20).Select(i=>"צליל"+i+" חלון"+i+" שמש"+i+" ירח"+i).ToArray();
        for(int i=0;i<rows.Length;i++)p.Lines.Add(new Line(1+4*i,4+4*i,rows[i]){Marks=new[]{0.0,.3,.55,.72}});
        var body=String.Join("\n",rows);
        var lrc=String.Join("\n",rows.Select((r,i)=>"["+Studio.Clock(1+i*4)+"]"+r));
        var href="/אומנים/עדנה_ושירה_לב/אורות_לניסוי";
        var html="<section : aria-label=\"מילות השיר אורות לניסוי\" class=\"whitespace-pre-wrap\">"+body+"</section>";
        var ct=CancellationToken.None;
        string native=HebrewSource(p,ct,(url,t)=>Uri.UnescapeDataString(url).EndsWith(href)?html:
            Uri.UnescapeDataString(url).EndsWith("/שירה_לב")?"<a href=\""+href+"\">שיר</a>":null);
        guard(native==body&&HebrewPage(html,"שיר שונה")==null,"credits and title");
        guard(HebrewLink("<a href=\"https://example.com"+href+"\">x</a>","שירה לב",p.Title)==null,"unrelated host");
        guard(HebrewRows("מילים:\n"+body+"\nעיבוד: דוגמה").Length==20&&HebrewRows("פזמון:\n"+body)==null,"credits and repeat cue");
        guard(WordSequence("שָׁלוֹם")==WordSequence("שלום"),"Hebrew vowel marks");
        var good=new Record{artistName="עדנה ושירה לב",trackName=p.Title,duration=84,syncedLyrics=lrc};
        var broken=new Record{artistName="עדנה ושירה לב",trackName=p.Title,duration=106,syncedLyrics=lrc};
        var catalog=CloneDraft(p);
        guard(HebrewCatalog(catalog,ct,(url,t)=>new[]{broken})==null,"different edition");
        catalog=CloneDraft(p);
        guard(HebrewCatalog(catalog,ct,(url,t)=>new[]{good})!=null,"timed catalog");
        var wrong=CloneDraft(p);foreach(var l in wrong.Lines)l.Text="טקסט אחר לגמרי כאן";
        guard(MatchHebrew(wrong,catalog,native,null,null,null)==null,"unrelated vocals");
        var shortBody=String.Join("\n",rows.Take(14));
        guard(MatchHebrew(CloneDraft(p),new Project(),shortBody,null,null,null)==null,"truncated sheet");
        var plain=CloneDraft(p);
        guard(MatchHebrew(plain,new Project(),native,null,null,null)!=null,"untimed source");
        var pending=CloneDraft(p);Hold(pending,"unavailable");
        guard(OfferTranscript(pending)&&pending.Pending&&pending.TranscriptPreview&&pending.TimingPreview.Count==20&&
            !Object.ReferenceEquals(pending.TimingPreview[0].Marks,pending.Draft[0].Marks),"independent preview");
        AcceptTimingPreview(pending);
        guard(!pending.Pending&&!pending.TranscriptPreview&&pending.LyricSource.Contains("Transcription")&&pending.Lines.All(l=>l.Check=="Review"),"draft accepted");
        Hold(p,"retry");int count=0;
        ResolveWithRetries(p,ct,null,null,(work,c,v,replies,budget)=>{
            count++;replies.Label=native;replies.Catalog=catalog;return replies.Match(work,v);
        });
        guard(!p.Pending&&count==1&&p.Lines.Count==20&&p.LyricSource.Contains("Nagnu"),"retry with mixed credits");
        Console.WriteLine("PASS Hebrew catalog, Hebrew source, mixed credits, repeated sections, wrong song, draft preview and acceptance");
    
        using(var timeout=new CancellationTokenSource(21000)){
            var q=new Project{Title="מחול",Artist="Eden Ben Zaken/ששון איפרם שאולוב",Duration=196};
            string label=null;Record[] records=null;
            try{label=HebrewSource(q,timeout.Token,FetchText);
                records=FetchLyrics("https://lrclib.net/api/search?track_name="+Uri.EscapeDataString(q.Title),timeout.Token);}
            catch(Exception e){Console.WriteLine("Hebrew provider availability "+e.GetType().Name);}
            var candidate=(records??new Record[0]).FirstOrDefault(r=>r!=null&&r.duration==196&&!String.IsNullOrEmpty(r.syncedLyrics)&&HebrewCredit("עדן בן זקן",r.artistName));
            if(label==null||candidate==null)Console.WriteLine("::warning::Hebrew live source unavailable. Synthetic checks passed.");
            else{
                q.Lines=Studio.ImportText(candidate.syncedLyrics,196);
                var live=CloneDraft(q);
                guard(HebrewCatalog(live,CancellationToken.None,(url,t)=>records)!=null,"catalog retrieval");
                guard(MatchHebrew(q,live,label,null,null,null)!=null&&q.LyricSource.Contains("Nagnu"),"live source cross-check");
                Console.WriteLine("PASS Hebrew live provider cross-check, "+q.Lines.Count+" timed lines");
            }
        }
    }
    internal static void TestHurricane(string folder){
        var tagged=Directory.CreateDirectory(Path.Combine(folder,"Tagged")).FullName;
        File.Copy(Path.Combine(folder,"input.mp3"),Path.Combine(tagged,"media.mp3"),true);
        File.WriteAllText(Path.Combine(tagged,"video.json"),Studio.Json().Serialize(new YouTube.Metadata{
            id="abcdefghijk",title="Eden Golan - Hurricane | Israel | Official Music Video | Eurovision 2024",duration=179.0}));
        var link=TrackLink.Parse("https://youtu.be/abcdefghijk");
        var mp3=YouTube.ConvertVideo(new Studio{Work=tagged},link,Path.Combine(tagged,"out"));
        var tags=SongName.Read(mp3);
        var imported=new Project{Artist=tags.Artist,Title=tags.Title,Duration=179};
        Console.WriteLine("Hurricane import round trip artist={0}, title={1}, matches={2}",tags.Artist,tags.Title,IsHurricane(imported));
        TestStorm(IsHurricane(imported),"cleaned YouTube MP3 tags");
        var escaped=SongName.Parse(SongName.Clean("Eden Golan - Hurricane | Israel 🇮🇱 | Official Music Video | Eurovision 2024")+".mp3",null,null);
        TestStorm(IsHurricane(new Project{Artist=escaped.Artist,Title=escaped.Title,Duration=178.6}),"flag and separators");
        TestStorm(!IsHurricane(new Project{Artist="Eden Golan",Title="Hurricane | Israel | Live | Eurovision 2024",Duration=178}),"live suffix");
        var probe=new Project{Artist="עדן גולן",Title="הוריקן",Duration=178};
        TestStorm(IsHurricane(probe),"Hebrew title");
        foreach(string credit in new[]{"Eden Golan/כאן - תאגיד השידור הישראלי","Eden Golan, כאן - תאגיד השידור הישראלי","Eden Golan; KAN","כאן / עדן גולן"}){
            TestStorm(HurricaneIdentity(new Project{Artist=credit,Title="Hurricane",Duration=179})==2,"broadcast credit");
        }
        TestStorm(!IsHurricane(new Project{Artist="Eden Golan / Other Artist",Title="Hurricane",Duration=179}),"unrelated collaboration");
        probe.Title="Eden Golan - Hurricane | Israel | Official Music Video | Eurovision 2024";
        probe.Artist="Eurovision Song Contest";
        TestStorm(IsHurricane(probe),"official video metadata");
        probe.Artist="Other";probe.Title="Hurricane";
        TestStorm(!IsHurricane(probe),"different artist");
        probe.Artist="Eden Golan";probe.Title="Hurricane (Live)";
        TestStorm(!IsHurricane(probe),"live recording");
        string body=null;
        using(var stop=new CancellationTokenSource(26000)){
            try{body=HurricaneCatalog(new Project(),stop.Token);}catch(Exception e){Console.WriteLine("Hurricane catalog "+e.GetType().Name);}
            if(body!=null)Console.WriteLine("PASS Hurricane live catalog spelling and full lyric verification");
            if(body==null)body=GetHurricaneReference(stop.Token);
        }
        var rows=HurricaneRows(body);
        TestStorm(rows!=null&&rows.Length==37,"no verified lyric source");
        TestStorm(HurricaneRows(String.Join("\n",rows.Take(36)))==null,"accepted truncated ending");
        string excerpt=VideoSheet("Credits\nLyrics: Example writer\n\n"+body+"\n\nDirected by Example");
        TestStorm(excerpt!=null&&HurricaneRows(excerpt).Length==37,"description without a standalone heading");
        var weak=HurricaneFixture(rows,0);
        weak.Artist=tags.Artist;weak.Title=tags.Title;
        var few=new[]{0,3,8,14,20,23,27,28};
        weak.Lines=few.Select(r=>weak.Lines[r]).ToList();
        TestStorm(weak.Lines.Sum(l=>l.Text.Split(' ').Length)<45,"fixture must fail previous threshold");
        var voice=new byte[150+50*179];
        for(int frame=150;frame<voice.Length;frame++){
            double rel=(frame-150)/50.0;
            if((rel>=11&&rel<=80)||(rel>=88&&rel<=146)||(rel>=165&&rel<=174))
                voice[frame]=(byte)(100+frame%25);
        }
        weak.PitchGuide=Convert.ToBase64String(voice);
        weak.Folder=Directory.CreateDirectory(Path.Combine(folder,"Weak")).FullName;
        File.Copy(mp3,weak.PathFor("Instrumental.mp3"),true);
        Hold(weak,"Earlier attempt");weak.Save();
        weak=Project.Open(weak.PathFor("Song.singlight"));
        Resolve(weak,CancellationToken.None,excerpt);
        TestStorm(weak.LyricSource!=null&&weak.Lines.Count==38&&!weak.Pending&&weak.LyricSource.Contains("guide"),"sparse voice recovery");
        Studio.Check(weak);
        var blank=new Project{Artist=tags.Artist,Title=tags.Title,Duration=179,Folder=weak.Folder};
        Hold(blank,"Earlier attempt");
        Resolve(blank,CancellationToken.None,excerpt);
        TestStorm(blank.Pending&&blank.LyricSource==null&&blank.TimingPreview!=null&&blank.TimingPreview.Count==38,"no words needs preview");
        using(var preview=new SongPreview(blank,blank.TimingPreview,true)){
            var level=(System.Windows.Forms.TrackBar)preview.Controls["PreviewVolume"];
            int initial=level.Value;
            foreach(int gain in new[]{0,42,100,initial}){
                level.Value=gain;
                TestStorm(preview.Controls.OfType<System.Windows.Forms.Label>().Any(l=>l.Text==gain+"%"),"preview gain");
            }
            Console.WriteLine("PASS independent lyric preview slider, mute, percent and full scale");
            TestStorm(preview.Controls.OfType<System.Windows.Forms.Button>().Any(b=>b.Text.Contains("Render")),"missing preview render button");
        }
        TestStorm(blank.Pending&&blank.Lines.Count==0&&blank.Draft.Count==0,"cancel keeps draft");
        AcceptTimingPreview(blank);
        TestStorm(!blank.Pending&&blank.Draft==null&&blank.Lines.Count==38&&blank.TimingPreview==null,"accept the studio timeline");
        Studio.Check(blank);
        Console.WriteLine("PASS Hurricane cleaned MP3 tags, credit heading, sparse vocal timing, no words, preview cancellation and acceptance");
        var wrong=HurricaneFixture(rows,0);
        foreach(var l in wrong.Lines)l.Text="a totally unrelated piece of music";
        TestStorm(!AlignHurricane(wrong,rows)&&wrong.LyricSource==null,"wrong song");
        wrong.PitchGuide=weak.PitchGuide;
        Resolve(wrong,CancellationToken.None,body);
        TestStorm(wrong.Pending&&wrong.LyricSource==null&&wrong.Lines.Count==0,"unrelated audio exported");
        var partial=HurricaneFixture(rows,0);
        partial.Lines.RemoveRange(19,3);
        TestStorm(!AlignHurricane(partial,rows),"missing verse");
        var shifted=HurricaneFixture(rows,4.4);
        Resolve(shifted,CancellationToken.None,body);
        TestStorm(!shifted.Pending&&Math.Abs(shifted.Lines.Last().A-175.46)<.02,"lead-in");
        var p=HurricaneFixture(rows,0);
        p.Title="Hurricane";p.Artist="Eden Golan/כאן - תאגיד השידור הישראלי";
        p.Folder=Directory.CreateDirectory(Path.Combine(folder,"Storm")).FullName;
        File.Copy(Path.Combine(folder,"input.mp3"),p.PathFor("Instrumental.mp3"),true);
        Hold(p,"Earlier unsuccessful attempt");p.Save();
        p=Project.Open(p.PathFor("Song.singlight"));
        TestStorm(p.Pending&&p.Draft.Count==33,"reload draft");
        using(var stop=new CancellationTokenSource(58000))Resolve(p,stop.Token,null);
        TestStorm(!p.Pending&&p.Draft==null&&p.LyricSource!=null&&p.Lines.Count==38,"recover saved project");
        Studio.Check(p);
        TestStorm(p.Lines.All(l=>Timing.Valid(l,l.Text.Split(' ').Length)),"marks");
        TestStorm(p.Lines.Skip(34).All(l=>System.Text.RegularExpressions.Regex.IsMatch(l.Text,@"[\u05d0-\u05ea]")),"Hebrew lines");
        p.Save();
        Video.Design(p,p.Folder);
        var captions=File.ReadAllText(p.PathFor("words.ass"));
        TestStorm(captions.Contains(p.Lines.Last().Text)&&captions.Contains(@"\clip")&&captions.Contains(@"\kf"),"bilingual video design");
        Console.WriteLine("PASS Hurricane recovery, noisy English timing, Hebrew outro, lead-in, wrong-song rejection, 38 caption lines");
    }
    static void RequireEdition(bool ok,string reason){
        if(!ok)throw new InvalidDataException("Acoustic edition: "+reason);
    }
    static Project EditionFixture(string[] lines,bool noise){
        var p=new Project{Artist="Seafret",Title="Everlasting - Acoustic",Duration=216};
        int index=0;
        for(int i=0;i<lines.Length;i++){
            var group=lines[i].Split(' ');
            for(int j=0;j<group.Length;j++,index++)
                if(noise&&index%4==2)group[j]="misheard";
            double start=6+i*3.5;
            var marks=Enumerable.Range(0,group.Length).Select(k=>k/(double)group.Length).ToArray();
            p.Lines.Add(new Line(start,start+3,String.Join(" ",group)){Marks=marks,Singer=1+i%2});
        }
        return p;
    }
    internal static void TestAcoustic(){
        var counts=AcousticCounts;
        var words=Enumerable.Range(0,counts.Sum()).Select(i=>"test"+i).ToArray();
        Array.Copy(words,85,words,194,41);
        Array.Copy(words,85,words,306,47);
        int pos=0;
        var rows=counts.Select(n=>{string s=String.Join(" ",words,pos,n);pos+=n;return s;}).ToArray();
        var extended=rows.Concat(new[]{rows.Last()}).ToArray();
        string first=TokenDigest(Words(String.Join(" ",rows),0));
        string second=TokenDigest(Words(String.Join(" ",extended),0));
        Func<Project,bool> attempt=p=>AlignAcoustic(p,rows,counts,first,second);
        foreach(bool twice in new[]{false,true}){
            var sheet=twice?extended:rows;
            var song=EditionFixture(sheet,true);
            RequireEdition(attempt(song),"could not recover noisy vocals");
            Studio.Check(song);
            RequireEdition(song.Lines.Select(l=>l.Text).SequenceEqual(sheet),"wrong ending");
            RequireEdition(song.Lines.All(l=>Timing.Valid(l,l.Text.Split(' ').Length)),"word marks");
            for(int j=0;j<song.Lines.Count;j++)
                RequireEdition(Math.Abs(song.Lines[j].A-(6+j*3.5))<.01&&song.Lines[j].Singer==1+j%2,"start or singer");
        }
        var probe=EditionFixture(rows,false);
        foreach(string title in new[]{"Everlasting - Acoustic","Everlasting (Acoustic)","Seafret - Everlasting [Acoustic] (Official Audio) (2)","Everlasting (Acoustic Version)"}){
            probe.Title=title;RequireEdition(IsEverlastingAcoustic(probe),"metadata alias");
        }
        foreach(string title in new[]{"Everlasting","Everlasting (Live)","Everlasting Acoustic Remix","Still Everlasting (Acoustic)"}){
            probe.Title=title;RequireEdition(!IsEverlastingAcoustic(probe),"wrong edition");
        }
        probe.Title="Everlasting (Acoustic)";probe.Artist="Someone Else";
        RequireEdition(!IsEverlastingAcoustic(probe),"artist");
        probe.Artist="Seafret";probe.Duration=222;
        RequireEdition(!IsEverlastingAcoustic(probe),"duration");
        var missing=EditionFixture(rows,false);missing.Lines.RemoveRange(21,9);
        RequireEdition(!attempt(missing),"missing second verse");
        var truncated=EditionFixture(rows.Take(57).ToArray(),false);
        RequireEdition(!attempt(truncated),"missing ending");
        var wrong=EditionFixture(rows.Select(s=>"other wholly unrelated words here").ToArray(),false);
        var keep=wrong.Lines;
        RequireEdition(!attempt(wrong)&&keep==wrong.Lines,"wrong song or changed draft");
        var shared=EditionFixture(rows,false);
        string bad=String.Join("\n",rows);
        SelectSource(shared,new Project{Reference=bad},bad,bad,bad,bad);
        RequireEdition(shared.LyricSource==null,"unverified consensus");
        var held=EditionFixture(rows,false);Hold(held,"Waiting");
        using(var stop=new CancellationTokenSource()){
            stop.Cancel();
            try{Resolve(held,stop.Token,null);throw new InvalidDataException("Cancellation ignored");}
            catch(OperationCanceledException){}
        }
        RequireEdition(held.Pending&&held.Draft.Count==58,"cancel lost pending words");
        Console.WriteLine("PASS acoustic metadata, noisy vocals, 58/59 endings, word times, singer labels, wrong song, missing verse, cancellation");
    }
    static Project RetryFixture(){
        var p=new Project{Title="Beacon",Artist="Demo",Duration=64};
        for(int i=0;i<8;i++)p.Lines.Add(new Line(3+i*7,8+i*7,"Silver beacon past the harbour "+i){
            Singer=1+i%2,Marks=new[]{0.0,.1,.3,.5,.7,.9}});
        return p;
    }
    internal static void TestAutomaticRetry(){
        var p=RetryFixture();
        string text=String.Join("\n",p.Lines.Select(l=>l.Text));
        int calls=0,notices=0;
        ResolveWithRetries(p,CancellationToken.None,null,m=>notices++,(work,token,video,replies,budget)=>{
            calls++;
            RequireEdition(!p.Pending&&p.Draft==null&&p.Lines.Count==8,"intermediate pending state");
            if(calls==1){
                work.Lines[0].Marks[1]=.01;work.Lines[0].Text="changed during lookup";
                LyricReplies.Keep(ref replies.PlainText,text);
                return replies.Match(work,video);
            }
            RequireEdition(work.Lines[0].Text==p.Lines[0].Text&&work.Lines[0].Marks[1]==.1,"fresh attempt");
            LyricReplies.Keep(ref replies.PlainText,null);
            LyricReplies.Keep(ref replies.GeniusText,text);
            return replies.Match(work,video);
        });
        RequireEdition(calls==2&&notices==1&&!p.Pending&&p.Draft==null&&p.Lines.Count==8&&p.LyricSource!=null,
            "different providers across rounds");
        Studio.Check(p);

        var fast=RetryFixture();calls=0;
        ResolveWithRetries(fast,CancellationToken.None,null,m=>{throw new Exception("Unnecessary retry");},
            (work,token,video,replies,budget)=>{
                calls++;replies.GeniusText=text;replies.PlainText=text;return replies.Match(work,video);
            });
        RequireEdition(calls==1&&!fast.Pending&&fast.LyricSource!=null,"first pass");
        var failed=RetryFixture();var original=failed.Lines;calls=0;
        ResolveWithRetries(failed,CancellationToken.None,null,null,(work,token,video,replies,budget)=>{
            calls++;LyricReplies.Keep(ref replies.PlainText,text);
            return replies.Match(work,video);
        });
        RequireEdition(calls==3&&failed.Pending&&failed.Lines.Count==0&&failed.Draft==original&&
            failed.LyricSource==null,"one provider counted more than once or draft lost");
        using(var abort=new CancellationTokenSource()){
            calls=0;
            ResolveWithCancellationTest(failed,abort,()=>calls++);
            RequireEdition(calls==1&&failed.Pending&&failed.Draft==original,"cancellation during delay");
        }
        var pending=RetryFixture();Hold(pending,"Earlier attempt");calls=0;
        ResolveWithRetries(pending,CancellationToken.None,null,null,(work,token,video,replies,budget)=>{
            calls++;RequireEdition(work.Lines.Count==8&&pending.Pending,"pending input lost");
            if(calls==3){replies.PlainText=text;replies.GeniusText=text;}
            return replies.Match(work,video);
        });
        RequireEdition(calls==3&&!pending.Pending&&pending.LyricSource!=null&&pending.Draft==null,"last attempt success");
        Studio.Check(pending);
        Console.WriteLine("PASS seamless retries: first, second and third attempts, split providers, one-source rejection, saved draft and cancellation");
    }
    static void ResolveWithCancellationTest(Project song,CancellationTokenSource abort,Action count){
        try{
            ResolveWithRetries(song,abort.Token,null,m=>abort.CancelAfter(25),(work,token,video,replies,budget)=>{
                count();return replies.Match(work,video);
            });
            throw new InvalidDataException("Cancellation ignored during automatic retry");
        }catch(OperationCanceledException){RequireEdition(abort.IsCancellationRequested,"unexpected cancellation");}
    }
    internal static void TestAcousticSources(){
        // Live web check. Never log or save song text. The regression
        // tests above use deterministic synthetic data, independently of hosts.
        string body=null;
        for(int attempt=1;attempt<=3&&body==null;attempt++){
            try{using(var timeout=new CancellationTokenSource(17000))body=GetAcousticReference(timeout.Token);}
            catch(System.Net.WebException e){
                Console.WriteLine("Acoustic source attempt {0} returned {1}",attempt,e.Status);
                var response=e.Response as System.Net.HttpWebResponse;
                int code=response==null?0:(int)response.StatusCode;
                if(code==403||code==429||attempt==3&&(code>=500||e.Status==System.Net.WebExceptionStatus.Timeout||
                   e.Status==System.Net.WebExceptionStatus.ConnectFailure||e.Status==System.Net.WebExceptionStatus.NameResolutionFailure)){
                    Console.WriteLine("::warning::SKIP live Seafret provider unavailable ({0} {1}). Synthetic acoustic matching tests passed.",code,e.Status);
                    return;
                }
                if(attempt==3)throw;
            }
            if(body==null)Thread.Sleep(900*attempt);
        }
        if(body==null)throw new InvalidDataException("No verified acoustic source reachable");
        string[] lines=body.Split('\n');
        RequireEdition(lines.Length==58&&AcousticRows(body.Replace(lines[2],"different words"),false)==null,"reference digest");
        string pageWithHeaders="<div>Verse 1</div>"+String.Join("<br/>",lines.Take(38))+"<div>Bridge</div>"+String.Join("<br/>",lines.Skip(38));
        RequireEdition(AcousticRows(pageWithHeaders,true)!=null,"heading versus sung word");
        foreach(bool twice in new[]{false,true}){
            var sheet=twice?lines.Concat(new[]{lines.Last()}).ToArray():lines;
            var p=EditionFixture(sheet,true);
            var draft=p.Lines;Hold(p,"Waiting");
            var trial=new Project{Title=p.Title,Artist=p.Artist,Duration=p.Duration,Lines=p.Draft};
            SelectSource(trial,new Project(),body,null,null,null);
            RequireEdition(trial.LyricSource!=null&&trial.Lines.Select(l=>l.Text).SequenceEqual(sheet),"live alignment");
            Studio.Check(trial);
            RequireEdition(draft==p.Draft&&p.Pending,"source draft modified");
            if(!twice){
                // Reproduce a first lookup with no results. The next attempt
                // must use the production network lookup, with no user action.
                var fresh=EditionFixture(sheet,true);
                int attempts=0;
                using(var stop=new CancellationTokenSource(57000))
                    ResolveWithRetries(fresh,stop.Token,null,null,(work,token,video,replies,budget)=>{
                        attempts++;
                        if(attempts==1)return replies.Match(work,video);
                        return CheckOnce(work,token,video,replies,budget);
                    });
                RequireEdition(attempts>=2&&!fresh.Pending&&fresh.LyricSource!=null&&fresh.Lines.Count==58,
                    "automatic recovery after empty first lookup");
                Studio.Check(fresh);
                Console.WriteLine("PASS first lookup empty, automatic live recovery on attempt {0}, 58 lines",attempts);
                var wrong=EditionFixture(sheet.Select(x=>"other wholly unrelated words here").ToArray(),false);
                int checks=0;
                ResolveWithRetries(wrong,CancellationToken.None,null,null,(work,token,video,replies,budget)=>{
                    checks++;replies.Label=body;return replies.Match(work,video);
                });
                RequireEdition(checks==1&&wrong.Pending&&wrong.Draft.Count==58,"retry for known wrong recording");
                Console.WriteLine("PASS mismatched recording held without pointless retries");
            }else{
                using(var stop=new CancellationTokenSource(57000))Resolve(p,stop.Token,null);
                RequireEdition(!p.Pending&&p.Draft==null&&p.LyricSource!=null&&p.Lines.Count==59,"retry through live lookup");
                Studio.Check(p);
                Console.WriteLine("PASS Retry lyrics with live retrieval and simulated saved draft");
            }
        }
        Console.WriteLine("PASS live acoustic text, altered reference rejected, simulated vocal timings and both endings");
    }
 }
}

namespace VoiceRoom {
 internal sealed partial class KaraokePane {
    internal async Task TestInputHandoff(Project renderedSong){
        var folder=Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory,"Handoff")).FullName;
        var source=Path.Combine(folder,"Song for export.mp3");
        File.Copy(Path.Combine(Environment.CurrentDirectory,"Fixtures","input.mp3"),source);
        Open(source);
        var option=Get<CheckBox>("DeleteMP3");
        if(download!=null||option.Visibility!=Visibility.Collapsed||option.IsChecked==true)throw new Exception("User MP3 marked for deletion");
        var local=Path.Combine(folder,"My own copy.mp3");File.Copy(source,local);
        if(ImportedDownload.ForSelection(local)!=null)throw new Exception("User copy marked for deletion");
        await keyScan;
        Finish(source,true);
        await keyScan;
        if(download==null||!Yes("DeleteMP3"))throw new Exception("Imported input not tracked");
        ImportedDownload.Remember(renderedSong,download);
        if(File.ReadAllText(renderedSong.PathFor("Song.singlight")).Contains("Song for export.mp3"))throw new Exception("Input exposed in project");
        Open(local);
        if(download!=null||Yes("DeleteMP3")||!File.Exists(source))throw new Exception("User file inherited download");
        await keyScan;
        Open(source);
        if(download==null||!Yes("DeleteMP3")||!File.Exists(local))throw new Exception("Lost verified download after manual reopen");
        await keyScan;
        Open(renderedSong.PathFor("Song.singlight"));
        await keyScan;
        if(download==null||!Yes("DeleteMP3")||download.FileName!=source||!File.Exists(source))throw new Exception("Lost input after restart");
        address.Text="https://open.spotify.com/track/4uLU6hMCjMI75M1A2tKUQC";
        path=playingPath=Song.Original=source;
        string message=await FinishInput(Song,download,CancellationToken.None);
        State();
        if(!message.Contains("removed")||File.Exists(source)||!File.Exists(path)||path!=ImportedDownload.Original(Song)||
           Song.Original!=path||playingPath!=null||address.Text.Length!=0||download!=null||option.Visibility!=Visibility.Collapsed||
           !CanSend||ImportedDownload.Restore(Song)!=null||PendingInput.Read().Length!=0||!File.Exists(local))
            throw new Exception("Input cleanup or project handoff failed: "+message);
        Console.WriteLine("PASS MP3 import, restart recovery, preview release, verified cleanup and Record handoff");
    }
    static void TestMissingExportFile(ImportedDownload ticket,Project song,string name){
        string file=song.PathFor(name),missing=file+".missing";
        File.Move(file,missing);
        try{
            if(ticket.VerifiedDuplicate(song)||ticket.DeleteDuplicate(song,CancellationToken.None)||!File.Exists(ticket.FileName))
                throw new Exception("Cleanup allowed without "+name);
        }finally{File.Move(missing,file);}
    }
    internal static void TestDownloadCleanup(string sample,string directory,Project[] songs){
        string root=Directory.CreateDirectory(Path.Combine(directory,"InAppDownloads")).FullName;
        string f=Path.Combine(root,"test.mp3");
        File.Copy(sample,f);
        if(ImportedDownload.Capture(sample,root)!=null)throw new Exception("External file eligible for cleanup");
        var ticket=ImportedDownload.Capture(f,root);
        if(ticket==null||songs.Any(p=>!ticket.VerifiedDuplicate(p)))throw new Exception("Wrong audio duplicate check");
        foreach(var song in songs){
            if(ImportedDownload.ForSelection(song.PathFor("Instrumental.mp3"))!=null||
               ImportedDownload.ForSelection(ImportedDownload.Original(song))!=null||
               (song.StoredBacking&&ImportedDownload.ForSelection(song.PathFor("Backing.singlight.mp3"))!=null))
                throw new Exception("An existing project's audio became eligible for cleanup");
        }
        var held=Project.Open(songs[0].PathFor("Song.singlight"));
        Singlight.Lyrics.Hold(held,"Pending conversion");
        if(ticket.VerifiedDuplicate(held))throw new Exception("Unfinished conversion allowed cleanup");
        TestMissingExportFile(ticket,songs[0],"WithVocals.mp4");
        TestMissingExportFile(ticket,songs[0],"Karaoke.mp4");
        TestMissingExportFile(ticket,songs[1],"Original.singlight.mp3");
        TestMissingExportFile(ticket,songs[2],"Song.singlight");
        var stamp=File.GetLastWriteTimeUtc(f);
        using(var changed=File.Open(f,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            int first=changed.ReadByte();changed.Position=0;changed.WriteByte((byte)(first^1));
        }
        File.SetLastWriteTimeUtc(f,stamp);
        if(ticket.VerifiedDuplicate(songs[0])||ticket.DeleteDuplicate(songs[0],CancellationToken.None)||!File.Exists(f))
            throw new Exception("Same-size input change with restored timestamp went undetected");
        File.AppendAllText(f,"changed");
        if(ticket.VerifiedDuplicate(songs[0])||ticket.DeleteDuplicate(songs[0],CancellationToken.None)||!File.Exists(f))
            throw new Exception("Replaced download eligible for cleanup");
        string extra=Path.Combine(root,"unchanged.mp3");File.Copy(sample,extra);
        ticket=ImportedDownload.Capture(extra,root);
        if(ticket==null||!ticket.VerifiedDuplicate(songs[0]))throw new Exception("Export no longer intact");
        if(ticket.DeleteDuplicate(songs[0],new CancellationToken(true))||!File.Exists(extra))throw new Exception("Download lost after cancellation");
        using(var hold=File.Open(extra,FileMode.Open,FileAccess.Read,FileShare.Read))
        using(var stop=new CancellationTokenSource(80)){
            if(ticket.DeleteDuplicate(songs[0],stop.Token)||!stop.IsCancellationRequested||!File.Exists(extra))
                throw new Exception("Cancellation during a sharing violation did not preserve the input");
        }
        using(var hold=File.Open(extra,FileMode.Open,FileAccess.Read,FileShare.Read)){
            var release=Task.Run(()=>{Thread.Sleep(200);hold.Dispose();});
            try{
                if(!ticket.DeleteDuplicate(songs[0],CancellationToken.None)||File.Exists(extra))
                    throw new Exception("Temporary sharing violation prevented automatic cleanup");
            }finally{release.Wait();}
        }
        for(int mode=1;mode<=2;mode++){
            string selected=Path.Combine(root,"selected-"+mode+".mp3");
            File.Copy(sample,selected);
            if(ImportedDownload.ForSelection(selected)!=null||!File.Exists(selected))throw new Exception("Manual source marked for removal");
            var imported=ImportedDownload.Capture(selected,root);
            if(imported==null||!imported.DeleteDuplicate(songs[mode],CancellationToken.None)||File.Exists(selected))
                throw new Exception("Downloaded MP3 cleanup failed in export mode "+mode);
        }
        foreach(var song in songs){
            var reopened=Project.Open(song.PathFor("Song.singlight"));
            if(Engine.Hash(ImportedDownload.Original(reopened))!=Engine.Hash(sample)||!File.Exists(reopened.PathFor("Karaoke.mp4"))||
                (reopened.Dual&&!File.Exists(reopened.PathFor("WithVocals.mp4")))||
                (reopened.StoredBacking&&!File.Exists(reopened.PathFor("Backing.singlight.mp3"))))
                throw new Exception("Project assets lost after cleanup");
        }
        if(!File.Exists(f))throw new Exception("Changed input removed by unrelated export");
        Console.WriteLine("PASS verified permanent download deletion, export completeness and source protection: all three modes");
        Console.WriteLine("PASS user files protected, temporary locks, cancellation, changed files and project reopen");
    }
 }
}

namespace Singlight {
using System;
using System.Linq;
using System.Threading;



 public static partial class Lyrics {
    internal static void TestArtistNames(){
        Action<bool,string> check=(ok,name)=>{if(!ok)throw new InvalidOperationException("Artist credits: "+name);};
        check(ArtistMatches("Eden Ben-Zaken / Sasson Efram Shaulov","עדן בן זקן וששון איפרם שאולוב"),"mixed credits");
        check(ArtistAliases("Eden Ben Zaken/ששון איפרם שאולוב").Take(2).SequenceEqual(
            new[]{"Eden Ben Zaken","ששון איפרם שאולוב"}),"individual names first");
        check(HebrewArtists("Eden Ben Zaken/ששון איפרם שאולוב").Distinct().SequenceEqual(
            new[]{"עדן בן זקן","ששון איפרם שאולוב"}),"native order");
        check(ArtistMatches("Demo (feat. NOA KIREL)","נוֹעָה קִירֶל"),"guest with vowel marks");
        check(ArtistMatches("Adele (אדל)","אדל"),"native spelling in parentheses");
        check(ArtistMatches("דנה ברק","Dana Barak")&&ArtistMatches("Dana Barak","דנה ברק"),"new Hebrew name");
        check(ArtistAliases("Марина Соколова").Contains("marina sokolova")&&
              ArtistMatches("Marina Sokolova","Марина Соколова"),"Cyrillic");
        check(ArtistMatches("Sigur Rós","Sigur Ros"),"diacritics");
        check(!ArtistMatches("עדן גולן","אייל גולן")&&!ArtistMatches("Eden Ben Zaken","Eden Golan"),"same given name or surname");
        check(!ArtistMatches("Dana Bar","דנה ברק")&&!ArtistMatches("שירה","שירה לב"),"partial names");
        check(!ArtistMatches("  ",null)&&!ArtistMatches("???","!!!"),"empty names");
        var p=new Project{Artist="Eden Ben Zaken / שירה לב",Title="שיר בדיקה"};
        string path="/אומנים/שירה_לב/שיר_בדיקה";
        string result=HebrewSource(p,CancellationToken.None,(url,ct)=>{
            string u=Uri.UnescapeDataString(url);
            if(u.EndsWith("/שירה_לב"))return "<a href=\""+path+"\">שיר בדיקה</a>";
            if(u.EndsWith(path))return "<section aria-label=\"מילות השיר שיר בדיקה\">בדיקה ראשונה עם מילים\nשורה נוספת עם מילים\nשורת בדיקה עם צלילים\nשורת סיום ללא לחן</section>";
            return null;
        });
        check(result!=null,"release credited to second artist only");
        Console.WriteLine("PASS multilingual artist credits, native discovery, unrelated names and co-artist recovery");
    }
 }
}

namespace Singlight {
using System;
using System.IO;
using System.Threading;



 public static partial class Lyrics {
    internal static void TestIsraelSource(){
        Action<bool,string> require=(ok,reason)=>{if(!ok)throw new InvalidDataException("Shironet "+reason);};
        var p=new Project{Artist="Demo / רינה לדוגמה",Title="פנסי בדיקה"};
        string link="<a href='/artist?type=lyrics&amp;lang=1&amp;prfid=125&amp;wrkid=4006'>פנסי <b>בדיקה</b></a>";
        string url="https://mshironet.mako.co.il/artist?lang=1&prfid=125&type=lyrics&wrkid=4006";
        string index="<a href='/artist?lang=1&amp;prfid=125'>רינה לדוגמה</a>";
        string html="<h1>רינה לדוגמה - פנסי בדיקה</h1><span class='artist_lyrics_text'>בדיקה ראשונה כאן<br>בדיקה שנייה כאן<br/>בדיקה שלישית כאן<br />בדיקה שנייה כאן</span>";
        string body="בדיקה ראשונה כאן\nבדיקה שנייה כאן\nבדיקה שלישית כאן\nבדיקה שנייה כאן";
        var token=CancellationToken.None;
        string result=IsraelSource(p,token,(u,t)=>u==url?html:u.Contains("/search?")?link:null);
        require(result==body,"query and repeated rows");
        result=IsraelSource(p,token,(u,t)=>u==url?html:u.Contains("heb_19_popular")?index:
            u.EndsWith("prfid=125")?link:null);
        require(result==body,"performer index");
        require(IsraelSource(p,token,(u,t)=>u==url?html.Replace("רינה לדוגמה","אדם אחר"):link)==null,"wrong performer");
        require(IsraelSource(p,token,(u,t)=>u==url?html.Replace("פנסי בדיקה","שם שונה"):link)==null,"wrong title");
        require(IsraelSource(p,token,(u,t)=>u==url?"<h1>רינה לדוגמה - פנסי בדיקה</h1><p>Verify</p>":link)==null,"missing text");
        require(IsraelSource(p,token,(u,t)=>u==url?html:link.Replace("/artist","https://example.org/artist"))==null,"off-site link");
        require(IsraelSource(p,token,(u,t)=>u==url?html:link.Replace("wrkid=4006","wrkid=4006&amp;wrkid=777"))==null,"duplicate query key");
        int requests=0;require(IsraelSource(p,token,(u,t)=>{requests++;throw new IOException();})==null&&requests<=6,"outage");
        using(var stop=new CancellationTokenSource()){
            bool cancelled=false;
            try{IsraelSource(p,stop.Token,(u,t)=>{stop.Cancel();return link;});}
            catch(OperationCanceledException){cancelled=true;}
            require(cancelled,"cancel");
        }
        Console.WriteLine("PASS Shironet song and performer discovery, metadata, URL validation, outage and cancellation");
    }
 }
}

namespace Singlight {
using System;



 public static partial class Lyrics {
    internal static void TestRepeatAudio(){
        var p=new Project{Duration=32};
        var data=new byte[150+32*50];
        int[] melody={0,3,1,5,2,6,1,4,0,2,5,1,6,3,1,4};
        int[] other={2,0,5,1,6,3,3,0,4,4,2,3,0,6,1,2};
        // Eight seconds versus 8.32 s, shifted onset, key change,
        // brief dropouts, vibrato and alternating octave jumps.
        for(int i=0;i<400;i++){
            data[150+i]=(byte)(112+4*melody[i/25]);
            data[150+1100+i]=(byte)(112+4*other[i/25]);
        }
        for(int i=0;i<406;i++)
            if(i%52>3)data[150+550+10+i]=(byte)(112+4*melody[i/26]+12+i%3-1-(i/52%2)*48);
        p.PitchGuide=Convert.ToBase64String(data);
        if(!RepeatedVocal(p,0,8,11,19.32)||!RepeatedVocal(p,11,19.32,0,8))
            throw new Exception("Repeat audio: key, tempo or onset change rejected");
        if(RepeatedVocal(p,0,8,22,30)||RepeatedVocal(p,0,8,1,9)||
            RepeatedVocal(p,0,8,11,15)||RepeatedVocal(p,0,8,25,33)||
            RepeatedVocal(p,Double.NaN,8,11,19)||RepeatedVocal(p,0,1,11,12))
            throw new Exception("Repeat audio: unrelated or invalid span accepted");
        for(int i=0;i<data.Length;i++)data[i]=i<150?(byte)0:(byte)120;
        p.PitchGuide=Convert.ToBase64String(data);
        if(RepeatedVocal(p,0,8,11,19))throw new Exception("Repeat audio: flat guide accepted");
        Array.Clear(data,0,data.Length);
        for(int i=0;i<80;i++)data[150+i]=data[150+550+i]=(byte)(96+4*melody[i/5]);
        p.PitchGuide=Convert.ToBase64String(data);
        if(RepeatedVocal(p,0,8,11,19))throw new Exception("Repeat audio: sparse guide accepted");
        p.PitchGuide="broken";
        if(RepeatedVocal(p,0,8,11,19))throw new Exception("Repeat audio: invalid guide accepted");
        Console.WriteLine("PASS repeated vocal audio, transposition, octave slips, timing, unrelated melody, silence and sparse voice");
    }
 }
}

namespace Singlight {
using System;
using System.Linq;
using System.IO;
using System.Threading;


 public static partial class Lyrics {
    internal static void TestRecordings(){
        Action<bool,string> check=(ok,test)=>{if(!ok)throw new Exception("Recording check: "+test);};
        var p=new Project{Artist="Example",Title="Spring",Duration=86};
        var rows=Enumerable.Range(0,20).Select(i=>"north"+i+" green"+i+" stone"+i+" river"+i).ToArray();
        for(int i=0;i<rows.Length;i++)p.Lines.Add(new Line(1+4*i,4+4*i,rows[i]){Marks=new[]{0.0,.24,.5,.78}});
        string all=String.Join("\n",rows);
        string missing=all.Replace("stone7 ","").Replace("green11 ","");
        var trial=CloneDraft(p);
        string status=SelectSource(trial,new Project(),null,missing,all,null);
        check(trial.LyricSource!=null&&FullText(trial,all)&&status.Contains("where sources differ"),"missing sung words");
        var reverse=CloneDraft(p);
        SelectSource(reverse,new Project(),null,all,missing,null);
        check(FullText(reverse,all)&&reverse.LyricSource!=null,"source order");
        var recentSong=CloneDraft(p);recentSong.Artist="Rain City Drive";recentSong.Title="Till Midnight (Lyric Video)";
        if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true"){
            using(var limit=new CancellationTokenSource(12000)){
                try{
                    var meta=new Project{Artist="Rain City Drive",Title="Till Midnight",Duration=230.18};
                    var hits=FetchLyrics(Queries(meta).First(),limit.Token);
                    string body=ExactSheet(meta,hits);
                    if(!String.IsNullOrWhiteSpace(body)){
                        var lines=CleanSheet(body);
                        Console.WriteLine("LIVE Till Midnight exact untimed reference: "+lines.Length+" rows, "+Words(body,0).Count()+" words");
                    }else Console.WriteLine("LIVE Till Midnight catalog miss");
                }catch(Exception ex){Console.WriteLine("LIVE catalog unavailable "+ex.GetType().Name);}
            }
        }
        var exactHit=new Record{duration=230,trackName="Till Midnight",artistName="Rain City Drive",plainLyrics=all};
        var exactSong=new Project{Artist="Rain City Drive",Title="Till Midnight",Duration=230.18};
        check(ExactSheet(exactSong,new[]{exactHit})==all,"keep untimed lyrics");
        exactHit.duration=215;
        check(ExactSheet(exactSong,new[]{exactHit})==null,"reject different edit");
        var lost=CloneDraft(p);lost.Lines[9].Text="north9 green9 river9";lost.Lines[9].Marks=null;
        string full=all.Replace("stone9","light");
        Hold(lost,"test");
        check(OfferTranscript(lost)&&RefineDraft(lost,CancellationToken.None,full,full)==1&&
            lost.TimingPreview[9].Text.Contains(" light ")&&lost.TimingPreview[9].A==lost.Draft[9].A,"missing word and original timing");
        string address=null;
        string sheetPage="<article><h1>Lirik Lagu Rain&nbsp;City Drive - Till Midnight</h1><p>[verse 1]<br>"+
            String.Join("<br/>",rows)+"</p></article><footer>ignore</footer>";
        string found=DeeperPage(recentSong,false,CancellationToken.None,(url,ct)=>{address=url;return sheetPage;});
        check(address=="https://lirik.web.id/r/rain-city-drive/lirik-lagu-rain-city-drive-till-midnight/"&&found==all,"deep discovery");
        check(DeeperPage(recentSong,false,CancellationToken.None,(url,ct)=>sheetPage.Replace("Till Midnight","Another"))==null,"wrong title");
        check(CompareRecordings(recentSong,new Project(),null,null,null,null,null,found,true)!=null&&
              FullText(recentSong,all),"one source backed by the entire recording");
        var weak=CloneDraft(p);
        check(CompareRecordings(weak,new Project(),null,null,null,null,null,String.Join("\n",rows.Take(12)),true)==null,"single fragment");
        var draft=CloneDraft(p);
        draft.Lines[6].Text="north6 green6 stony river6";
        string sample=String.Join("\n",rows.Take(14)).Replace("stone6","stone");
        Hold(draft,"test");
        check(OfferTranscript(draft)&&RefineDraft(draft,CancellationToken.None,sample)==1&&
            draft.TimingPreview[6].Text.Contains("stone ")&&draft.Draft[6].Text.Contains("stony")&&
            draft.TimingPreview[6].Marks[1]==.24&&draft.Pending,"recover isolated word from partial source");
        string exact=String.Join("\n",draft.TimingPreview.Select(l=>l.Text));
        check(CompareReading(draft,exact)!=null&&CompareReading(draft,exact+" extra")==null,"complete word sequence");
        check(!PrepareAutomatic(draft,true)&&draft.Pending,"opt-in review preserves draft");
        check(PrepareAutomatic(draft,false)&&!draft.Pending&&draft.Lines[6].Text.Contains("stone ")&&
            draft.Lines[6].Marks[1]==.24&&!draft.Report.Contains("accepted"),"automatic corrected render");
        var emptyDraft=new Project{Duration=60,Draft=new System.Collections.Generic.List<Line>()};
        check(!PrepareAutomatic(emptyDraft,false)&&emptyDraft.Pending,"no invented lyrics");
        Console.WriteLine("PASS automatic lyrics, optional preview, word order and no usable audio");
        var conflict=CloneDraft(p);conflict.Lines[6].Text="north6 green6 stony river6";
        Hold(conflict,"test");
        check(OfferTranscript(conflict)&&RefineDraft(conflict,CancellationToken.None,sample,sample.Replace("stone ","story "))==0,"contradictory evidence");
        var chorus=CloneDraft(p);
        foreach(int k in new[]{3,8,12})chorus.Lines[k].Text="bring the "+(k==8?"wrong":"light")+" back home";
        Hold(chorus,"test");
        check(OfferTranscript(chorus)&&RefineDraft(chorus,CancellationToken.None)==1&&
            chorus.TimingPreview[8].Text=="bring the light back home","offline context");
        Console.WriteLine("PASS deep lyric discovery, verified single sheet, partial correction, disagreement and repeated vocal context");
        var unverified=CloneDraft(p);
        SelectSource(unverified,new Project(),null,all,null,null);
        check(unverified.LyricSource==null,"one text response counted twice");
        var wrong=CloneDraft(p);
        SelectSource(wrong,new Project(),null,all.Replace("stone","snow").Replace("river","sea"),all,null);
        check(wrong.LyricSource==null,"unrelated text");
        string truncated=String.Join("\n",rows.Take(14));
        var incomplete=CloneDraft(p);
        SelectSource(incomplete,new Project(),null,truncated,truncated,null);
        check(incomplete.LyricSource==null,"missing final verse");
        var noisy=CloneDraft(p);
        noisy.Lines[6].Text="north6 green6 river6";noisy.Lines[6].Marks=null;
        SelectSource(noisy,new Project(),null,all,all,null);
        check(noisy.LyricSource!=null&&FullText(noisy,all),"missing transcription word");
        var repeat=CloneDraft(p);
        for(int i=0;i<4;i++)repeat.Lines[12+i].Text=repeat.Lines[3+i].Text;
        var repeated=String.Join("\n",repeat.Lines.Select(l=>l.Text));
        var once=String.Join("\n",repeat.Lines.Where((l,i)=>i<12||i>15).Select(l=>l.Text));
        var guide=new byte[150+86*50];
        for(int i=0;i<800;i++){
            int pitch=96+4*((i/20*7+i/45)%14);
            guide[150+13*50+i]=(byte)pitch;
            guide[150+49*50+i]=(byte)(pitch+12);
        }
        repeat.PitchGuide=Convert.ToBase64String(guide);
        var result=CompareRecordings(repeat,new Project(),null,null,null,repeated,once);
        check(result!=null&&result.Contains("matched by melody")&&FullText(repeat,repeated),"omitted chorus with a key change");
        var noMusic=CloneDraft(repeat);noMusic.PitchGuide=null;
        check(CompareRecordings(noMusic,new Project(),null,null,null,repeated,once)==null,"unsupported repeat");
        var fragment=new Project{Duration=120,Lines=new System.Collections.Generic.List<Line>{
          new Line(21,24,"a short phrase"),new Line(55,59,"one more phrase")}};
        Hold(fragment,"offline");var original=fragment.Draft;
        check(OfferTranscript(fragment)&&fragment.Pending&&fragment.PartialTranscript&&fragment.TimingPreview.Count==2,"short preview");
        fragment.TimingPreview[0].Text="changed";
        check(original[0].Text=="a short phrase"&&fragment.Lines.Count==0,"preview isolation");
        var blank=new Project{Title=p.Title,Artist=p.Artist,Duration=p.Duration};
        var entry=new Record{duration=p.Duration,trackName=p.Title,artistName="Unrelated",syncedLyrics=
            String.Join("\n",p.Lines.Select(l=>"["+Studio.Clock(l.A)+"]"+l.Text))};
        check(!KeepPreviewClock(blank,entry),"different artist suggested");
        entry.artistName=p.Artist;
        check(KeepPreviewClock(blank,entry)&&blank.Lines.Count==0&&blank.LyricSource==null&&
            blank.TimingPreview.All(l=>l.Check=="Review"),"unverified clock is preview only");
        Console.WriteLine("PASS differing sources, recorded omissions, missing verse, single source rejection, partial preview");
    }
 }
}
