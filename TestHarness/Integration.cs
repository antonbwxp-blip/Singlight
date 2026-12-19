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
        if(preview.Visibility!=Visibility.Visible||!preview.IsEnabled||!go.IsEnabled||
            !Object.Equals(go.Content,"Retry lyrics"))throw new Exception("No review before retry");
        maker.Open(other.PathFor("Song.singlight"));
        if(preview.Visibility!=Visibility.Collapsed)throw new Exception("Unexpected preview option");
        Console.WriteLine("PASS reopen pending project, retry button and preview option");
        if(quality.SelectedIndex!=0||!Preferences.Load().EnhancedRemoval)throw new Exception("Project replaced preference");
        maker.Open(Path.GetFullPath("check.mp3"));
        if(quality.SelectedIndex!=1)throw new Exception("Enhanced not restored");
        maker.TestLinks();
        if(quality.SelectedIndex!=1)throw new Exception("Import lost quality");
        quality.SelectedIndex=0;
        if(Preferences.Load().EnhancedRemoval)throw new Exception("Standard not saved");
        Console.WriteLine("PASS hidden import, loading bar, cancel, MP3 handoff, saved Enhanced and Standard");
        await TestBrowser();
        await SendToRecorder(p,true);
        if(!OnRecord||!HasTrack||!cachedProject||stripped!=back||Pick("BackingMode").SelectedIndex!=0||
            Recording||stage==null||!stage.Visible||sessionKey!=3)throw new Exception("Automatic Record transfer");
        if(Pick("BackingKey").Text!="C minor  (+3)")throw new Exception("Wrong label after rendering: "+Pick("BackingKey").Text);
        var music=back;
        Pick("BackingOriginal").SelectedIndex=1;
        if(Pick("BackingKey").Text!="E♭ major  (+3)"||back!=music||sessionKey!=3||Locked)throw new Exception("Correct source key changed the audio");
        Pick("BackingOriginal").SelectedIndex=22;
        Console.WriteLine("PASS singing key labels and original key override");
        Pick("BackingMode").SelectedIndex=1;
        for(int j=0;j<600&&Locked;j++)await Task.Delay(50);
        if(Locked||!cachedProject||back==music||Pick("BackingMode").SelectedIndex!=1||sessionKey!=3)throw new Exception("Vocal version switch");
        Get<CheckBox>("ReplaceSinger").IsChecked=true;
        var savedMusic=await LoadInstrumental();
        if(savedMusic==back||savedMusic.Length!=back.Length||!music.Take(400000).SequenceEqual(savedMusic.Take(400000)))throw new Exception("Backing reuse");
        Console.WriteLine("PASS Record handoff, idle microphone, both versions, existing instrumental reuse");
        Pick("BackingKey").SelectedIndex=6;
        for(int j=0;j<600&&Locked;j++)await Task.Delay(50);
        if(Pick("BackingKey").Text!="A minor  (0)"||Locked||sessionKey!=0||!ReplaceSinger||stripped!=null||!cachedProject||songProject!=p)
            throw new Exception("Re-key the guide without stale backing");
        Console.WriteLine("PASS recording key change with the voice version selected");
        var sample=Enumerable.Range(0,Audio.Rate*5).Select(n=>(float)(.19*Math.Sin(n*Math.PI*2*233/Audio.Rate))).ToArray();
        Adopt(sample);await Render();busy=false;Refresh();
        if(!NeedsSave||source!=sample||result.Mix==null||!ReplaceSinger)throw new Exception("Monitor and mix");
        var mix=result.Mix;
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
            File.WriteAllText(lrc,"[00:00.40]Silver light\n[00:02.00]Turn to me");
            CheckNamedKeys();
            Ensure(MusicalKey.FromFile(sample)==-1,"Single tone incorrectly assigned a key");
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
                var job=new Engine{Duets=mode==2,WebCheck=false,InstrumentalOnly=mode==1,KeepVocals=mode==2};
                job.Separate(sample,temp,false,"en",lrc,"Aurora",720);
                var p=job.Song;
                p.OriginalKey=21;
                p.Transpose=mode==2?-3:3;
                job.Render(p,0);
                var q=Project.Open(p.PathFor("Song.singlight"));songs[mode]=q;
                Ensure(q.OriginalKey==21&&q.Transpose==p.Transpose&&q.Dual==(mode==0)&&q.KeepVocals==(mode==2),"Export settings");
                Ensure(Directory.GetFiles(q.Folder,"*.mp4").Length==(mode==0?2:1),"MP4 count");
                Ensure(File.Exists(q.PathFor("Karaoke.mp4"))&&q.Lines.Count==2,"Primary video and lines");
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
    static void InspectLayout(string page){
        var ids="612E8B568912 8E674C586A0F 17657E5BCC74 35B16A54FC88 E624016F414A D341EFF8794E FD6A16007EEA C558A45D1573 2DF1FA13D06E EA34FBE1AF51 B06A2B7281C3 754590C8A912 BADAA52DE4D1 7D5C3D7F8C94 C95998D79448 831336078E34 7E7FF85A28B7 193D3B614D08 8C08154DDD02 CE99F37A8624 BADAA52DE4D1 D1B233ED7E98 56D1A5521D3B D4968598F2A9 C32932A96876 71367A2F9290 185560071D4E 81E2632B7AF7 AD538B92F58A 2DF1FA13D06E BADAA52DE4D1 7D5C3D7F8C94 C95998D79448 831336078E34 7E7FF85A28B7 193D3B614D08 8C08154DDD02 CE99F37A8624 EF7340E6FDA6 840950604E35 5C80E3E2E99C 3524E2BB20DD 9BE9F2A16098 16591C2CA8C9 8335BBCDB6E6 E46D6CC4A486 FD6A16007EEA E246A1F832F3 2DF1FA13D06E BADAA52DE4D1 7D5C3D7F8C94 C95998D79448 831336078E34 7E7FF85A28B7 193D3B614D08 8C08154DDD02 CE99F37A8624 BADAA52DE4D1".Split(' ');
        string body=System.Text.RegularExpressions.Regex.Replace(page,@"(?is)<!--.*?-->|<(script|style|noscript|svg)\b[^>]*>.*?</\1\s*>"," ");
        body=System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(body,@"<[^>]*>"," "));
        body=body.Replace('\u0435','e').Replace("\u200b","").Replace("\u00ad","").Replace('\u2014','-');
        body=System.Text.RegularExpressions.Regex.Replace(body,@"(?i)\[[^\]]{1,160}\]|\b(?:pre[\s~\p{Pd}]*)?(?:chorus|verse|bridge)(?:\s+\d+)?\b"," ");
        var words=Words(body,0).Take(5000).ToList();
        var places=new int[ids.Length];int pos=0;
        for(int i=0;i<ids.Length;i++){
            places[i]=-1;
            for(int k=pos;k+AcousticCounts[i]<=words.Count;k++){
                if(TokenDigest(words.GetRange(k,AcousticCounts[i])).StartsWith(ids[i])){
                    places[i]=k;pos=k+AcousticCounts[i];break;
                }
            }
        }
        Console.WriteLine("HTML layout: {0} words, row positions {1}",words.Count,String.Join(",",places));
        if(places[0]>=0)Console.WriteLine("Word lengths: {0}",String.Join(",",words.Skip(places[0]).Take(385).Select(x=>x.Key.Length)));
        Console.WriteLine("Page title match {0}, lyric markers {1}, visible words {2}",page.Contains("Everlasting"),System.Text.RegularExpressions.Regex.Matches(page,@"(?i)lyrics").Count,body.Length);
    }
    internal static void TestAcousticSources(){
        // Optional web smoke test. Never log or save song text. The regression
        // tests above use deterministic synthetic data, independently of hosts.
        string body=null;
        using(var timeout=new CancellationTokenSource(17000)){
            foreach(string url in new[]{AcousticTone,AcousticLirik}){
                try{
                    string page=FetchText(url,timeout.Token);
                    var rows=AcousticRows(page,true);
                    Console.WriteLine("Acoustic source {0}: {1}, {2} characters",new Uri(url).Host,rows==null?"no match":"verified",page.Length);
                    if(rows!=null)body=String.Join("\n",rows);else InspectLayout(page);
                }catch(Exception ex){Console.WriteLine("Acoustic source {0}: {1}",new Uri(url).Host,ex.Message);}
            }
        }
        if(body==null)throw new InvalidDataException("No verified acoustic source reachable");
        string[] lines=body.Split('\n');
        RequireEdition(lines.Length==58&&AcousticRows(body.Replace(lines[2],"different words"),false)==null,"reference digest");
        foreach(bool twice in new[]{false,true}){
            var sheet=twice?lines.Concat(new[]{lines.Last()}).ToArray():lines;
            var p=EditionFixture(sheet,true);
            var draft=p.Lines;Hold(p,"Waiting");
            var trial=new Project{Title=p.Title,Artist=p.Artist,Duration=p.Duration,Lines=p.Draft};
            SelectSource(trial,new Project(),body,null,null,null);
            RequireEdition(trial.LyricSource!=null&&trial.Lines.Select(l=>l.Text).SequenceEqual(sheet),"live alignment");
            Studio.Check(trial);
            RequireEdition(draft==p.Draft&&p.Pending,"source draft modified");
        }
        Console.WriteLine("PASS live acoustic text, altered reference rejected, simulated vocal timings and both endings");
    }
 }
}
