using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Globalization;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Project=Singlight.Project;
namespace VoiceRoom {
 internal static class SongKey {
    // An isolated reference pitch, independent of the song and the recorded vocal.
    // Anchor the original root in octave 4, then keep the signed offset.
    // Wrapping to a pitch class is only appropriate for the key spelling.
    static int ReferenceMidi(int original,int shift){
        return MusicalKey.Valid(original)<0?-1:60+original%12+shift;
    }
    internal static string ReferenceName(int original,int shift){
        int midi=ReferenceMidi(original,shift);
        return midi<0?"Unknown":MusicalKey.Name(MusicalKey.Move(original,shift)).Split(' ')[0]+(midi/12-1);
    }
    internal static float[] ReferenceTone(int original,int shift=0){
        int midi=ReferenceMidi(original,shift);
        if(midi<0)return null;
        double hz=440*Math.Pow(2,(midi-69)/12.0);
        var samples=new float[Audio.Rate*6/5];
        for(int i=0;i<samples.Length;i++){
            double t=i/(double)Audio.Rate,phase=2*Math.PI*hz*t;
            double edge=Math.Min(1,Math.Min(t/.014,(samples.Length-1-i)/(.18*Audio.Rate)));
            double gain=.18*edge*edge*(3-2*edge)*Math.Exp(-1.25*t);
            samples[i]=(float)(gain*(Math.Sin(phase)+.14*Math.Sin(2*phase)+.04*Math.Sin(3*phase)));
        }
        return samples;
    }
    internal static readonly string[] Labels=Enumerable.Range(-6,13).Select(Label).ToArray();
    internal static int Clamp(int n){return Math.Max(-6,Math.Min(6,n));}
    internal static string Label(int n){return n==0?"Original":n.ToString("+0;-0",CultureInfo.InvariantCulture);}
    internal static string Filter(int shift,bool legacy=false){
        if(shift==0)return "";
        if(shift < -12||shift > 12)throw new ArgumentOutOfRangeException("shift");
        double ratio=Math.Pow(2,shift/12.0);
        if(legacy){
            int rate=(int)Math.Round(Audio.Rate*ratio);
            return "aresample=48000,asetrate="+rate+",aresample=48000,atempo="+(48000.0/rate).ToString("0.##########",CultureInfo.InvariantCulture)+",";
        }
        // A transient reset at each drum hit can also disturb held notes.
        // Keep the low band continuous and use fast attacks on the highs.
        // Process the two stereo channels together to preserve their image.
        string pitch="rubberband=channels=together:pitchq=quality:window=short:pitch="+
            ratio.ToString("0.############",CultureInfo.InvariantCulture);
        // Empirical short-window attack offset at 48 kHz (about 6 ms at -5).
        // Give the filter a quiet lead-in and enough tail to trim this offset.
        int lag=(int)Math.Round(864*(1/ratio-1));
        return "aresample=48000,adelay=2400S:all=1,"+(lag>0?"apad=pad_len="+lag+",":"")+
            "acrossover=split=1400:order=8th[low][high];"+
            "[low]aresample=24000,"+pitch+":transients=smooth,aresample=48000[body];"+
            "[high]"+pitch+":transients=crisp[attack];"+
            "[body][attack]amix=inputs=2:normalize=0,atrim=start_sample="+(2400+lag)+
            ",asetpts=PTS-STARTPTS,alimiter=limit=0.98:attack=4:release=60:level=0:latency=1,";
    }
    internal static byte[] LiveGuide(Project song){
        // A video guide includes a three-second count-in. Live playback starts at zero.
        var raw=song.Guide();
        if(raw!=null&&Math.Abs(raw.Length-song.Duration*50-150)<2&&raw.Take(150).All(n=>n==0))
            return raw.Skip(150).ToArray();
        return raw;
    }
    internal static byte[] Guide(byte[] raw,int shift){
        if(raw==null||shift==0)return raw;
        return raw.Select(v=>v==0?(byte)0:(byte)Math.Min(255,Math.Max(1,v+4*shift))).ToArray();
    }
    // Only the backing shift goes to the player. The octave is an instruction
    // for the singer, relative to the transposed guide.
    internal sealed class Suggestion {
        internal int Backing,Octaves;
        internal int? LowerBacking;
        internal string Hint(int original,int current,SingerProfile p){
            string music=Backing==0?(current==0?"Keep the original key.":"Try the original key (0)."):
                (current==Backing?"Music set to ":"Try the music in ")+MusicalKey.Target(original,Backing)+".";
            string voice=Octaves==0?"Sing in the same octave as the guide.":
                "Sing "+(Math.Abs(Octaves)==1?"one octave":"two octaves")+(Octaves<0?" below":" above")+" the guide.";
            string range=p.LowNote>0&&p.HighNote>=p.LowNote?
                "\nYour usual notes are "+MusicalKey.Note(p.LowNote)+" to "+MusicalKey.Note(p.HighNote)+".":"";
            if(LowerBacking.HasValue)
                voice+="\nOr try "+MusicalKey.Target(original,LowerBacking.Value)+" and sing one octave below that guide.";
            return music+"\n"+voice+range;
        }
    }
    static double GuideNote(int[] counts,int rank){
        int i=1;
        while(rank>=counts[i])rank-=counts[i++];
        return 28+.25*i;
    }
    // Only filter the suggestion. Playback and take analysis need the full guide.
    internal static byte[] SingingNotes(Project song,byte[] raw){
        if(raw==null||song==null||song.Lines==null||song.Lines.Count==0)return raw;
        var notes=new byte[raw.Length];
        int offset=Math.Abs(raw.Length-song.Duration*50-150)<2&&raw.Take(150).All(n=>n==0)?150:0;
        foreach(var line in song.Lines){
            if(line==null||!(line.B>line.A))continue;
            int start=(int)Math.Max(0,Math.Min(raw.Length,Math.Round(line.A*50)+offset));
            int end=(int)Math.Max(0,Math.Min(raw.Length,Math.Round(line.B*50)+offset));
            if(end>start)Array.Copy(raw,start,notes,start,end-start);
        }
        // Reject isolated jumps, allowing vibrato and short gaps. Seven nearby
        // frames within 1.5 semitones give 140 ms of support in a 220 ms window.
        var stable=new byte[raw.Length];
        int kept=0,voiced=0;
        for(int i=0;i<notes.Length;i++){
            if(notes[i]==0)continue;
            voiced++;
            int support=0;
            for(int j=Math.Max(0,i-5);j<=Math.Min(notes.Length-1,i+5);j++)
                if(notes[j]>0&&Math.Abs(notes[j]-notes[i])<=6)support++;
            if(support>=7){stable[i]=notes[i];kept++;}
        }
        // Sparse timestamps or fast passages must not reduce a song to a few notes.
        int minimum=Math.Max(100,raw.Count(n=>n>0)/4);
        if(voiced<minimum)return raw;
        return kept>=minimum?stable:notes;
    }
    // Recover gaps only for the key suggestion, while the unshifted lead
    // is in memory. Never write these estimates to the playback guide.
    internal static byte[] RecoverNotes(Project song,float[] lead,float[] levels,System.Threading.CancellationToken token){
        if(song==null||song.Lines==null||song.Lines.Count==0||lead==null||levels==null||levels.Length==0)return null;
        var raw=LiveGuide(song);
        if(raw==null||Math.Abs(levels.Length-raw.Length)>2)return null;
        var stable=SingingNotes(song,raw);
        int prior=stable.Count(n=>n>0);
        if(prior<100||stable==raw)return null;
        var sorted=(float[])levels.Clone();Array.Sort(sorted);
        double threshold=Math.Max(.0015,sorted[sorted.Length*85/100]*.12);
        var data=(byte[])raw.Clone();
        var buf=new float[338];var corr=new double[114];
        int end=0;
        foreach(var line in song.Lines){
            if(line==null||!(line.B>line.A))continue;
            int start=Math.Max(end,(int)Math.Round(line.A*50));
            end=Math.Max(end,Math.Min(Math.Min(levels.Length,raw.Length),(int)Math.Round(line.B*50)));
            for(int j=start;j<end;j++){
                if((j&127)==0)token.ThrowIfCancellationRequested();
                if(stable[j]!=0||levels[j]<threshold)continue;
                // 48 kHz stereo to 8 kHz mono. Roll off upper harmonics
                // twice to expose quiet fundamentals under a bright overtone.
                int pos=(j*160-169)*12;
                if(pos<0||pos+buf.Length*12>lead.Length)continue;
                double v=0,w=0;
                for(int i=0;i<buf.Length;i++){
                    double sum=0;for(int k=0;k<12;k++)sum+=lead[pos++];
                    v+=.1*(sum/12-v);w+=.1*(v-w);buf[i]=(float)w;
                }
                double hz=Pitch.Detect(buf,169,corr,true);
                if(hz>0)data[j]=(byte)Math.Round((69+12*Math.Log(hz/440,2)-28)*4);
            }
        }
        // Demand a substantial gain in stable pitch before using a second pass.
        var revised=SingingNotes(song,data);
        return revised!=data&&revised.Count(n=>n>0)>=prior*1.2?revised:null;
    }
    internal static Suggestion Recommend(SingerProfile p,byte[] raw,byte[] recovered=null){
        var first=FitKey(p,raw,false);
        if(first==null||first.Backing==0||recovered==null)return first;
        // The softer detector is a second opinion. It may temper a shift,
        // but must not push the singer farther or into a different register.
        var check=FitKey(p,recovered,true);
        return check!=null&&check.Octaves==first.Octaves&&check.Backing*first.Backing>=0&&
            Math.Abs(check.Backing)<Math.Abs(first.Backing)?check:first;
    }
    static Suggestion FitKey(SingerProfile p,byte[] raw,bool recovered){
        if(raw==null||p==null||!p.Usable()||p.Center<30||p.Center>90)return null;
        // Every voiced frame lasts 20 ms. Ignore gaps and bound the influence
        // of extreme notes and octave errors instead of fitting two endpoints.
        var counts=new int[256];int total=0;
        foreach(byte note in raw)if(note>0){counts[note]++;total++;}
        if(total<100)return null;
        // Compare the same central 80% used to learn the singer's range.
        double bottom=GuideNote(counts,total/10),top=GuideNote(counts,total*9/10);
        double mid=GuideNote(counts,total/2);
        double keyCost=.005+.015*Math.Min(1,(top-bottom)/12);
        bool hasRange=p.LowNote>0&&p.LowNote<=p.Center&&p.Center<=p.HighNote;
        double low=hasRange?p.LowNote:p.Center-5,high=hasRange?p.HighNote:p.Center+5;
        Suggestion best=null,original=null;
        double lowerScore=Double.NegativeInfinity;
        int lowerKey=0;
        double bestScore=Double.NegativeInfinity,originalScore=Double.NegativeInfinity;
        var scores=recovered?new double[5,13]:null;
        for(int j=-2;j<=2;j++)for(int k=-6;k<=6;k++){
            int diff=12*j+k;
            double covered=0;
            for(int i=1;i<counts.Length;i++){
                if(counts[i]==0)continue;
                double note=28+.25*i+diff;
                // The learned endpoints are typical notes, not hard limits.
                double outside=Math.Max(0,Math.Max(low-note,note-high));
                covered+=counts[i]*(1-Math.Min(9,outside)/5);
            }
            // Do not sacrifice a whole verse to make the chorus easier.
            double reach=Math.Max(0,Math.Max(low-bottom-diff,top+diff-high));
            double score=covered/total-.015*Math.Abs(mid+diff-p.Center)-keyCost*Math.Abs(k)
                -.025*reach-.01*Math.Abs(j)-.035*Math.Max(0,Math.Abs(j)-1);
            if(recovered)scores[j+2,k+6]=score;
            if(score>bestScore){best=new Suggestion{Backing=k,Octaves=j};bestScore=score;}
            if(j==-1&&k<0&&score>lowerScore){lowerKey=k;lowerScore=score;}
            if(k==0&&score>originalScore){original=new Suggestion{Backing=0,Octaves=j};originalScore=score;}
        }
        // Leave the backing alone if transposing makes only a marginal difference.
        if(bestScore-originalScore<=.02)return original;
        // With incomplete pitch evidence, prefer one step less transposition
        // on a near tie. Never change the recommended octave in this step.
        if(recovered&&Math.Abs(best.Backing)>1){
            int nearer=best.Backing-Math.Sign(best.Backing);
            if(bestScore-scores[best.Octaves+2,nearer+6]<=.02)best.Backing=nearer;
        }
        // A positive shift with two octaves down can be unintuitive. Offer
        // a comparable lower key without changing the selected backing.
        if(best.Octaves==-2&&best.Backing>0&&bestScore-lowerScore<=.10)best.LowerBacking=lowerKey;
        return best;
    }
    internal static bool SameFile(string a,string b){
        return !String.IsNullOrWhiteSpace(a)&&!String.IsNullOrWhiteSpace(b)&&
            String.Equals(Path.GetFullPath(a),Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);
    }
    internal static string VersionName(string file,DateTime modified){
        string folder=Path.GetFileName(Path.GetDirectoryName(file));
        var kind=Regex.Match(folder,@" - (Live lyrics|Karaoke)(?: \(\d+\))?$",RegexOptions.IgnoreCase);
        string name=kind.Success?kind.Value.Substring(3):"Project";
        return name+"  ·  "+modified.ToLocalTime().ToString("d MMM yyyy HH:mm",CultureInfo.CurrentCulture);
    }
    internal static IEnumerable<string> Projects(string folder){
        return Directory.EnumerateFiles(folder,"Song*.singlight").Where(f=>Regex.IsMatch(Path.GetFileName(f),
            @"^Song(?: \(\d{1,3}\))?\.singlight$",RegexOptions.IgnoreCase)).OrderByDescending(f=>File.GetLastWriteTimeUtc(f)).Take(100);
    }
    internal static Project FindProject(string path){
        try{
            foreach(string file in Projects(Path.GetDirectoryName(Path.GetFullPath(path)))){
                try{
                    var song=Project.Open(file,true);
                    if(SameFile(path,song.PathFor("Karaoke.mp4"))||(song.Dual&&SameFile(path,song.PathFor("WithVocals.mp4")))||
                        song.ACappella&&(SameFile(path,song.PathFor("ACappella.mp4"))||SameFile(path,song.PathFor("ACappella.mp3")))||
                        SameFile(path,song.PathFor("Instrumental.mp3")))return song;
                }catch(Exception){continue;}
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return null;
    }
    internal static float[] Fit(float[] data,int size,bool pad){
        int lead=pad?3*2*Audio.Rate:0;
        if(data==null||data.Length<2||size<=lead||size%2!=0||data.Length%2!=0||
           Math.Abs((long)data.Length+lead-size)>Audio.Rate*2*.12)
            throw new InvalidDataException("The instrumental and the selected video have different lengths. Check the project files.");
        if(lead==0&&data.Length==size)return data;
        var result=new float[size];int count=Math.Min(data.Length,size-lead);
        if(pad)for(int i=0;i<count;i++)result[lead+i]=data[i]*.95f;
        else Array.Copy(data,result,count);
        return result;
    }
    internal static float[] Read(Project p,int size,int key,bool video){
        string audio=p.ForListening(p.KeepVocals?"Backing.singlight.mp3":"Instrumental.mp3");
        string movie=p.PathFor("Karaoke.mp4");
        if(p.Dual&&video&&File.Exists(movie)){
            try{return Fit(Audio.Decode(movie,true,true,0,0,key-Clamp(p.Transpose),true),size,false);}
            catch(Exception){if(!File.Exists(audio))throw;}
        }
        if(!File.Exists(audio))throw new IOException("The saved backing is missing. Restore the project files. Your take is still in memory.");
        return Fit(Audio.Decode(audio,true,false,0,0,key),size,video);
    }
    internal static string[] Remember(string[] list,string path){
        return new[]{path}.Concat(list??new string[0]).Where(x=>!String.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
 }
 internal partial class Studio {
    string backingPath;
    Project songProject;
    int sessionKey;
    KeyChoice recordKeys;
    SongKey.Suggestion suggestion;
    SingerProfile suggestedFor;
    byte[] originalGuide;
    bool settingKey;
    int listRequest;
    bool recoveringProjects;
    void KeepBacking(Project p,string path,float[] data,int key,bool movie,bool switching){
        bool same=!switching&&p==songProject&&p!=null;
        var previous=same&&sessionKey==key?stripped:null;
        bool leavingProject=p==null&&songProject!=null;
        backingPath=path;songProject=p;sessionKey=key;
        if(!same)FollowArtist();
        if(leavingProject)RefreshRecents(false);
        originalGuide=movie&&p!=null?p.Guide():null;
        stripped=null;bool cachedProject=p!=null&&(!p.KeepVocals||p.StoredBacking);
        if(cachedProject&&!p.KeepVocals&&(!p.VocalsOnly&&SongKey.SameFile(path,p.PathFor("Karaoke.mp4"))||
            SongKey.SameFile(path,p.PathFor("Instrumental.mp3"))))stripped=data;
        else if(previous!=null&&previous.Length==data.Length)stripped=previous;
        settingKey=true;Pick("BackingKey").SelectedIndex=KeyChoice.IndexFor(key);settingKey=false;
        UpdateKeyHint();
    }
    void ClearPriorTake(){
        ClearSmart();protectedSource=null;micWarning=null;takeDelay=takeStart=0;takeShift=null;
        CancelUpdate();StopPlaying();activeTake=null;composite=null;source=null;result=null;selected=0;position=seconds=0;dirty=unsaved=false;
        saved=new bool[3];cutIn=cutOut=-1;trimMusic=learned=false;
        wave.Children.Clear();points.Clear();cursor=null;Label("Length").Text=Time(0);ShowPosition();
    }
    void UpdateKeyHint(){
        var recovered=recordParts!=null&&recordParts.Song==songProject&&recordParts.Audio!=null?recordParts.Audio.KeyNotes:null;
        suggestedFor=CurrentProfile();
        suggestion=SongKey.Recommend(suggestedFor,SongKey.SingingNotes(songProject,originalGuide),recovered);
        Label("KeyHint").Text=suggestion!=null?suggestion.Hint(recordKeys.Original,sessionKey,suggestedFor):
            originalGuide==null?"Select a project with a melody guide for a suggestion.":
            suggestedFor==null?"Use Learn this take in Personal voice profile to get a suggestion.":"Not enough clear melody for a suggestion.";
        Btn("SuggestKey").Visibility=suggestion!=null&&suggestion.Backing!=sessionKey?Visibility.Visible:Visibility.Collapsed;
        if(suggestion!=null)Btn("SuggestKey").Content=suggestion.Backing==0?"Use original key":"Try "+MusicalKey.Target(recordKeys.Original,suggestion.Backing);
    }
    Device keyNote;
    void StopKeyNote(){
        if(keyNote==null)return;
        keyNote.Dispose();keyNote=null;
    }
    Button keyNoteButton;
    bool notePanelActive,noteOpenFailed;
    DateTime noteUntil;
    void OpenKeyOutput(){
        if(keyNote!=null&&!keyNote.Ended)return;
        StopKeyNote();
        try{
            keyNote=Device.NoteOutput(PreviewGain);
            keyNote.Start();
        }catch{StopKeyNote();throw;}
    }
    void TickKeyOutput(){
        bool active=OnRecord&&Win.IsActive&&Win.WindowState!=WindowState.Minimized&&
            keyNoteButton.IsVisible&&keyNoteButton.IsEnabled&&!Locked;
        if(!active){
            notePanelActive=noteOpenFailed=false;
            StopKeyNote();return;
        }
        // Warm up as the panel opens or the singer approaches its controls.
        // Release the endpoint after inactivity instead of keeping it all day.
        var now=DateTime.UtcNow;
        if(!notePanelActive||Get<Expander>("KeyGroup").IsMouseOver||trackPreview!=null||play!=null)
            noteUntil=now.AddSeconds(15);
        notePanelActive=true;
        if(now>=noteUntil){StopKeyNote();noteOpenFailed=false;return;}
        if(keyNote!=null&&keyNote.Ended){StopKeyNote();noteOpenFailed=true;}
        if(keyNote!=null||noteOpenFailed)return;
        try{OpenKeyOutput();}
        catch(Exception){noteOpenFailed=true;} // Retry and report only on an explicit press.
    }
    void PlayKeyNote(){
        if(Locked||!HasTrack||recordKeys.Original<0)return;
        noteUntil=DateTime.UtcNow.AddSeconds(15);
        try{
            OpenKeyOutput();
            keyNote.TriggerNote(SongKey.ReferenceTone(recordKeys.Original,sessionKey));
        }catch(Exception ex){StopKeyNote();Alert(ex);}
    }
    void RefreshSessions(bool idle){
        Get<StackPanel>("KeyPanel").Visibility=HasTrack?Visibility.Visible:Visibility.Collapsed;
        Pick("BackingKey").IsEnabled=Btn("SuggestKey").IsEnabled=idle&&HasTrack;
        var note=Btn("PlayKeyNote");
        int key=recordKeys.Original;
        note.IsEnabled=idle&&HasTrack&&key>=0;
        if(!note.IsEnabled)StopKeyNote();
        string hint=key<0?"The song key is unknown.":"Play "+SongKey.ReferenceName(key,sessionKey)+" (root note)";
        note.ToolTip=hint;
        System.Windows.Automation.AutomationProperties.SetName(note,hint);
        Get<StackPanel>("RecentItems").IsEnabled=idle;
        Btn("RecoverProjects").IsEnabled=idle&&!recoveringProjects;
        if(HasTrack&&suggestedFor!=CurrentProfile())UpdateKeyHint();
    }
    void InitSessions(){
        WireGrip(true);WireGrip(false);
        Btn("RecoverProjects").Click+=async delegate{await RecoverProjects();};
        var group=Get<Expander>("RecentGroup");
        group.IsExpanded=!Preferences.Data.HideRecents;
        group.Expanded+=delegate{Preferences.Data.HideRecents=false;Preferences.Save();};
        group.Collapsed+=delegate{Preferences.Data.HideRecents=true;Preferences.Save();};
        var keyGroup=Get<Expander>("KeyGroup");
        keyGroup.IsExpanded=!Preferences.Data.HideKey;
        keyGroup.Expanded+=delegate{Preferences.Data.HideKey=false;Preferences.Save();};
        keyGroup.Collapsed+=delegate{Preferences.Data.HideKey=true;Preferences.Save();};
        recordKeys=new KeyChoice(Label("BackingOriginal"),Pick("BackingKey"));
        keyNoteButton=Btn("PlayKeyNote");
        keyNoteButton.Click+=delegate{PlayKeyNote();};
        keyNoteButton.GotKeyboardFocus+=delegate{noteUntil=DateTime.UtcNow.AddSeconds(15);};
        Win.Closed+=delegate{StopKeyNote();};
        Pick("BackingKey").SelectionChanged+=async delegate{
            StopKeyNote();
            if(recordKeys.Updating||settingKey||Locked||!HasTrack||backingPath==null||Pick("BackingKey").SelectedIndex<0)return;
            int requested=KeyChoice.ShiftAt(Pick("BackingKey").SelectedIndex);
            if(requested==sessionKey)return;
            bool remix=Have&&selected!=0;
            bool resume=trackPreview!=null||LivePreviewPlaying&&livePane.PlayingTrack;
            double at=trackPreview!=null?trackPreview.Seconds:LivePreviewPlaying?livePane.AudioTime:trackTime;
            if(LivePreviewPlaying)livePane.PauseAudio();
            if(fileOriginal!=null)await SwitchFileMix(fileMode,requested);
            else await LoadTrack(backingPath,songProject,false,requested,false,recordParts,alternate);
            if(sessionKey==requested&&backingPath!=null){
                Preferences.Data.RememberKey(songProject==null?backingPath:songProject.PathFor("Song.singlight"),requested);
                if(!Preferences.Save())Say("Key changed, but could not save it for next time.");
            }
            settingKey=true;Pick("BackingKey").SelectedIndex=KeyChoice.IndexFor(sessionKey);settingKey=false;
            if(remix&&Have&&!Locked&&dirty&&sessionKey==requested){
                if(!resume){Apply();return;}
                await UpdateBackingMix();
            }
            if(!Locked&&OnRecord&&recordParts!=null)SeekTrack(at,resume);
        };
        Btn("SuggestKey").Click+=delegate{if(suggestion!=null&&!Locked)Pick("BackingKey").SelectedIndex=KeyChoice.IndexFor(suggestion.Backing);};
        Win.KeyDown+=(sender,e)=>{
            if(!OnRecord||Locked||ToolsOpen||!Get<StackPanel>("RecentItems").IsEnabled||
                e.Key!=System.Windows.Input.Key.O||System.Windows.Input.Keyboard.Modifiers!=System.Windows.Input.ModifierKeys.Control)return;
            e.Handled=true;
            var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Singlight projects|*.singlight|Older deleted projects|*.singlight.*.deleted"};
            if(dialog.ShowDialog(Win)!=true)return;
            if(dialog.FileName.EndsWith(".deleted",StringComparison.OrdinalIgnoreCase)){
                if(MessageBox.Show(Win,"Restore this project?\n\n"+dialog.FileName,"Restore project",
                    MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
                    RestoreProject(dialog.FileName);
            }else OpenSession(dialog.FileName);
        };
        Win.Loaded+=delegate{RefreshRecents(true);};
    }
    void NoteProject(Project p){
        if(p==null||String.IsNullOrEmpty(p.Folder))return;
        string file=p.PathFor("Song.singlight");
        Preferences.Data.RecentVideos=SongKey.Remember(Preferences.Data.RecentVideos,file);
        Preferences.Save();RefreshRecents(!Preferences.Data.RecentsInitialized);
    }
    // The descriptor is untrusted. Build a bounded allowlist of direct children
    // from the same filename rules as the exporter. Never use stored input paths.
    void ApplyRecentSize(){
        var d=Preferences.Data;
        var list=Get<ScrollViewer>("RecentScroll");
        var area=Get<Grid>("Workspace");
        list.MaxHeight=d.RecentHeight==0?154:Math.Max(154,Math.Min(600,area.Height-250));
        list.Height=d.RecentHeight==0?Double.NaN:Math.Min(list.MaxHeight,Math.Max(50,d.RecentHeight));
        Get<Border>("ChannelSidebar").Width=Math.Max(292,Math.Min(d.SessionWidth,Math.Min(560,area.Width-940)));
        Get<System.Windows.Controls.Primitives.Thumb>("SessionWidthGrip").Visibility=area.Width<1260?Visibility.Collapsed:Visibility.Visible;
    }
    void WireGrip(bool side){
        var grip=Get<System.Windows.Controls.Primitives.Thumb>(side?"SessionWidthGrip":"RecentHeightGrip");
        Action<double> resize=delta=>{
            var list=Get<ScrollViewer>("RecentScroll");
            var d=Preferences.Data;
            if(side)d.SessionWidth=(int)Math.Round(Get<Border>("ChannelSidebar").Width+delta);
            else d.RecentHeight=Math.Max(50,(int)Math.Round((Double.IsNaN(list.Height)?list.ActualHeight:list.Height)+delta));
            ApplyRecentSize();
            if(side)d.SessionWidth=(int)Get<Border>("ChannelSidebar").Width;
            else d.RecentHeight=(int)list.Height;
        };
        grip.DragDelta+=(o,e)=>resize(side?e.HorizontalChange:e.VerticalChange);
        grip.DragCompleted+=delegate{Preferences.Save();};
        grip.PreviewMouseLeftButtonDown+=(o,e)=>{
            if(e.ClickCount!=2)return;
            if(side)Preferences.Data.SessionWidth=292;else Preferences.Data.RecentHeight=0;
            ApplyRecentSize();Preferences.Save();e.Handled=true;
        };
        grip.KeyDown+=(o,e)=>{
            if(e.Key==(side?System.Windows.Input.Key.Right:System.Windows.Input.Key.Down))resize(16);
            else if(e.Key==(side?System.Windows.Input.Key.Left:System.Windows.Input.Key.Up))resize(-16);
            else return;
            Preferences.Save();e.Handled=true;
        };
    }
    sealed class DeleteSet {
        internal string Folder;
        internal string[] Files,Versions,Dirs=new string[0];
        internal bool Whole;
    }
    static void PlainFolder(string folder){
        var dir=new DirectoryInfo(folder);
        if(dir.Parent==null||new DriveInfo(dir.Root.FullName).DriveType!=DriveType.Fixed)
            throw new IOException("Use a project folder on a local disk.");
        for(var d=dir;d!=null;d=d.Parent)
            if((d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Cannot remove a project through a linked folder.");
    }
    static void PlainFile(string path){
        if((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)
            throw new IOException("Cannot remove a linked file or nested folder.\n"+path);
    }
    void CheckSession(string folder){
        if(Locked||ToolsOpen||maker.Busy)throw new IOException("Finish the current task first.");
        if(HasTrack&&((songProject!=null&&SongKey.SameFile(folder,songProject.Folder))||
            (!String.IsNullOrEmpty(backingPath)&&SongKey.SameFile(folder,Path.GetDirectoryName(backingPath)))))
            throw new IOException("This project is open in Record. Remove the backing track or open another project first.");
        if(maker.Song!=null&&SongKey.SameFile(folder,maker.Song.Folder))
            throw new IOException("This project is open in Make Karaoke Video. Choose Change song or open another project first.");
    }
    static string[] ProjectAssets(Project song){
        var names=new List<string>{"Instrumental.mp3","Wave.dat","Cover.png",song.CustomCoverName};
        if(!song.Pending){names.Add("Lyrics.lrc");if(!song.NoVideo)names.Add("Karaoke.mp4");}
        if(song.Dual||song.StoredOriginal)names.Add("Original.singlight.mp3");
        if(song.Dual&&!song.NoVideo&&!song.Pending)names.Add("WithVocals.mp4");
        if(song.ACappella||song.LiveAudio){
            names.Add("ACappella.mp3");
            if(song.ACappella&&!song.NoVideo&&!song.VocalsOnly&&!song.Pending)names.Add("ACappella.mp4");
        }
        if(song.StoredBacking)names.Add("Backing.singlight.mp3");
        return names.Select(song.PathFor).ToArray();
    }
    static string[] FileVersions(string folder,string[] names){
        PlainFolder(folder);
        return names.Select(name=>{
            string path=Path.Combine(folder,name);
            PlainFile(path);
            var info=new FileInfo(path);
            return info.Length+"-"+info.LastWriteTimeUtc.Ticks;
        }).ToArray();
    }
    void CollectTree(string root,string dir,List<string> files,List<string> dirs){
        PlainFolder(dir);CheckSession(dir);
        foreach(var path in Directory.GetFileSystemEntries(dir)){
            string relative=path.Substring(root.Length+1);
            if(Directory.Exists(path)){
                CollectTree(root,path,files,dirs);dirs.Add(relative);
            }else{
                PlainFile(path);
                if(dir!=root&&Regex.IsMatch(path,@"(?i)\.singlight(?:\..*\.deleted)?$"))
                    throw new IOException("A subfolder contains another project. Move it first.\n"+path);
                files.Add(relative);
            }
        }
    }
    DeleteSet InspectProject(ListedProject item){
        string file=Path.GetFullPath(item.FileName),folder=Path.GetDirectoryName(file);
        CheckSession(folder);PlainFolder(folder);PlainFile(file);
        if(!Regex.IsMatch(Path.GetFileName(file),@"^Song(?: \(\d{1,3}\))?\.singlight$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)||
            new FileInfo(file).Length>32000000||File.GetLastWriteTimeUtc(file)!=item.Modified)
            throw new IOException("The project changed. Check the refreshed list.");
        var song=Project.Open(file,true);
        string stem=Singlight.SongName.Stem(song.Artist,song.Title);
        string baseName=stem.Substring(0,Math.Min(58,stem.Length)).TrimEnd(' ','.')+song.Suffix;
        string label=Path.GetFileName(folder);
        if((song.LiveAudio||song.NoVideo)&&label.IndexOf(" - Live lyrics",StringComparison.OrdinalIgnoreCase)>=0)
            baseName=stem.Substring(0,Math.Min(58,stem.Length)).TrimEnd(' ','.')+" - Live lyrics";
        bool generated=Regex.IsMatch(label,"^"+Regex.Escape(baseName)+@"(?: \(\d+\))?(?: \(deleted [0-9a-f]{8}\))?$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        if(!String.IsNullOrEmpty(song.AudioStem)&&!String.Equals(song.AudioStem,stem,StringComparison.OrdinalIgnoreCase))
            throw new IOException("The saved audio name differs from the project. Check the folder before removing any files.");
        if(!generated&&(song.NamedVideo||!String.IsNullOrEmpty(song.AudioStem)))
            throw new IOException("The project folder no longer matches the song. Check its files before removing them.\n\n"+folder);
        var all=Directory.GetFileSystemEntries(folder);
        var files=new HashSet<string>(ProjectAssets(song),StringComparer.OrdinalIgnoreCase);
        foreach(var other in all){
            if(SongKey.SameFile(file,other)||!Regex.IsMatch(other,@"(?i)\.singlight(?:\.\d{8}-\d{6}-\d{7}\.deleted)?$"))continue;
            PlainFile(other);
            if(new FileInfo(other).Length>32000000)throw new IOException("Check the other projects in this folder first.");
            generated=false;
            files.ExceptWith(ProjectAssets(Project.Open(other,true)));
        }
        if(generated){
            var tree=new List<string>();var dirs=new List<string>();
            CollectTree(folder,folder,tree,dirs);
            string[] entries=tree.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            if(!entries.Contains(Path.GetFileName(file),StringComparer.OrdinalIgnoreCase))throw new IOException("Project missing.");
            return new DeleteSet{Folder=folder,Files=entries,Dirs=dirs.OrderByDescending(x=>x.Length).ThenBy(x=>x,StringComparer.Ordinal).ToArray(),Versions=FileVersions(folder,entries),Whole=true};
        }
        files.Add(file);
        string[] names=all.Where(files.Contains).Select(Path.GetFileName).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        if(!names.Contains(Path.GetFileName(file),StringComparer.OrdinalIgnoreCase))throw new IOException("Project missing.");
        return new DeleteSet{Folder=folder,Files=names,Versions=FileVersions(folder,names),Whole=false};
    }
    // Stage all confirmed files on this volume before deleting anything. In
    // particular, a locked MP4 must not cause a partly deleted project.
    static void DeleteFiles(DeleteSet set){
        string home=set.Folder;
        string stage=Path.Combine(home,".remove-"+Guid.NewGuid().ToString("N").Substring(0,12));
        if(Directory.Exists(stage)||File.Exists(stage))throw new IOException("Please try again.");
        var staged=new List<string>();int deleted=0;
        PlainFolder(home);
        Directory.CreateDirectory(stage);
        try{
            PlainFolder(stage);
            foreach(string name in set.Files){
                PlainFolder(Path.GetDirectoryName(Path.Combine(home,name)));
                string source=Path.Combine(home,name);PlainFile(source);
                if((File.GetAttributes(source)&FileAttributes.ReadOnly)!=0)throw new IOException("Read-only file: "+name);
                File.Move(source,Path.Combine(stage,staged.Count.ToString()));staged.Add(name);
            }
            if(!FileVersions(stage,Enumerable.Range(0,staged.Count).Select(i=>i.ToString()).ToArray()).SequenceEqual(set.Versions)||Directory.GetFileSystemEntries(stage).Length!=set.Files.Length)
                throw new IOException("The project changed. Check its files and try again.");
            // Use only the enumerated files. No recursive delete, even for a
            // dedicated project folder. Keep the project descriptor until last.
            foreach(int index in Enumerable.Range(0,staged.Count).OrderBy(i=>staged[i].EndsWith(".singlight",StringComparison.OrdinalIgnoreCase))){
                PlainFolder(stage);
                string file=Path.Combine(stage,index.ToString());PlainFile(file);
                File.Delete(file);deleted++;
            }
        }catch(Exception ex){
            bool incomplete=false;
            for(int i=0;i<staged.Count;i++){
                string name=staged[i];
                try{
                    PlainFolder(home);PlainFolder(stage);
                    PlainFolder(Path.GetDirectoryName(Path.Combine(home,name)));
                    string file=Path.Combine(stage,i.ToString());
                    if(File.Exists(file)){PlainFile(file);File.Move(file,Path.Combine(home,name));}
                }catch(Exception){incomplete=true;}
            }
            if(incomplete)throw new IOException("Some files could not be put back. Check this folder.\n\n"+stage,ex);
            if(deleted>0)throw new IOException("Windows stopped after permanently deleting "+deleted+" files. The remaining files were kept.\n\n"+home,ex);
            throw new IOException("No files were deleted. Close any files in use and try again.\n\n"+ex.Message,ex);
        }finally{
            try{PlainFolder(stage);Directory.Delete(stage,false);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        if(set.Whole){
            foreach(string sub in set.Dirs){
                string path=Path.Combine(home,sub);PlainFolder(path);Directory.Delete(path,false);
            }
            PlainFolder(home);Directory.Delete(home,false);
        }
    }
    internal static StackPanel StudioDialog(Window dialog,Window owner,string title,double width){
        dialog.Owner=owner;dialog.Title=title;dialog.ShowInTaskbar=false;
        dialog.WindowStyle=WindowStyle.None;dialog.AllowsTransparency=true;
        dialog.WindowStartupLocation=WindowStartupLocation.CenterOwner;dialog.ResizeMode=ResizeMode.NoResize;
        dialog.FontFamily=owner.FontFamily;dialog.FontSize=14;dialog.UseLayoutRounding=true;
        dialog.SizeToContent=SizeToContent.Height;dialog.Width=Math.Min(width,SystemParameters.WorkArea.Width-12);
        dialog.Background=Brushes.Transparent;dialog.Foreground=StudioColors.Snapshot("UiText");
        dialog.Resources.MergedDictionaries.Add(owner.Resources);
        var body=new StackPanel{Margin=new Thickness(22,20,22,20)};
        var panel=new Border{Margin=new Thickness(16),Background=StudioColors.Snapshot("Panel"),
            BorderBrush=StudioColors.Snapshot("Edge"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12)};
        // Keep the shadow off the text so the lettering stays crisp.
        var frame=new Grid();
        frame.Children.Add(new Border{Margin=panel.Margin,CornerRadius=panel.CornerRadius,Background=panel.Background,
            Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=14,ShadowDepth=3,Opacity=.22}});
        panel.Child=body;frame.Children.Add(panel);dialog.Content=frame;
        return body;
    }
    internal static DockPanel DialogHeader(Window dialog,StackPanel body){
        var heading=new DockPanel{Margin=new Thickness(0,0,0,14),Background=Brushes.Transparent};
        heading.MouseLeftButtonDown+=delegate{dialog.DragMove();};
        var close=new Button{Content="\uE711",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=13,
            Width=32,Height=32,Padding=new Thickness(0),Margin=new Thickness(10,0,0,0),ToolTip="Close"};
        System.Windows.Automation.AutomationProperties.SetName(close,"Close");
        close.Click+=delegate{dialog.DialogResult=false;};
        DockPanel.SetDock(close,Dock.Right);heading.Children.Add(close);
        body.Children.Add(heading);
        return heading;
    }
    // Keep the warning and actions visible even when a project lists many files.
    Window RemovalPrompt(string title,string detail,string warning,string action){
        var dialog=new Window();
        var body=StudioDialog(dialog,Win,title,498);
        var heading=DialogHeader(dialog,body);
        var icon=new TextBlock{Text="\uE74D",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=17,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Foreground=StudioColors.Snapshot("Danger")};
        heading.Children.Add(new Border{Background=StudioColors.Snapshot("DangerWash"),Width=34,Height=34,CornerRadius=new CornerRadius(10),Child=icon,Margin=new Thickness(0,0,12,0)});
        heading.Children.Add(new TextBlock{Text=title,TextWrapping=TextWrapping.Wrap,FontSize=19,FontWeight=FontWeights.SemiBold});
        var message=new TextBlock{Text=detail,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,5,0)};
        body.Children.Add(new ScrollViewer{Content=message,MaxHeight=Math.Max(70,SystemParameters.WorkArea.Height-300),
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        body.Children.Add(new TextBlock{Text=warning,TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,14,0,20)});
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var cancel=new Button{Content="Cancel",IsCancel=true,IsDefault=true,MinWidth=94,Height=35};
        var accept=new Button{Content=action,MinWidth=94,Height=35,Margin=new Thickness(9,0,0,0)};
        cancel.Click+=delegate{dialog.DialogResult=false;};
        accept.Click+=delegate{dialog.DialogResult=true;};
        buttons.Children.Add(cancel);buttons.Children.Add(accept);body.Children.Add(buttons);
        dialog.Loaded+=delegate{cancel.Focus();};
        return dialog;
    }
    const string PermanentWarning="This skips the Recycle Bin and cannot be undone.";
    MenuItem RenameProjectOption(ListedProject item){
        var rename=new MenuItem{Header="Rename project…",Foreground=BrushFor("UiText"),
            Template=(ControlTemplate)Win.Resources["CardOption"]};
        rename.Click+=delegate{RenameProject(item);};
        return rename;
    }
    bool RenameDialog(string title,string current,int limit,string hint,Action<string> save){
        var form=new Window();
        var body=StudioDialog(form,Win,title,492);
        DialogHeader(form,body).Children.Add(new TextBlock{Text=title,VerticalAlignment=VerticalAlignment.Center,
            FontSize=19,FontWeight=FontWeights.SemiBold});
        var field=new TextBox{Text=current,MaxLength=limit,FontSize=16,Height=40,
            Template=(ControlTemplate)Win.Resources["RenameField"],VerticalContentAlignment=VerticalAlignment.Center,
            Foreground=BrushFor("UiText"),CaretBrush=BrushFor("UiText"),SelectionBrush=BrushFor("Accent"),SelectionOpacity=.35};
        System.Windows.Automation.AutomationProperties.SetName(field,title);
        body.Children.Add(field);
        var message=new TextBlock{Text=hint,Foreground=BrushFor("UiSubtle"),TextWrapping=TextWrapping.Wrap,
            Margin=new Thickness(3,7,3,18)};
        body.Children.Add(message);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var accept=new Button{Content="Save",MinWidth=94,Height=35,IsDefault=true,Margin=new Thickness(9,0,0,0)};
        accept.Click+=delegate{
            try{save(field.Text);}
            catch(Exception ex){message.Text=ex.Message;message.Foreground=BrushFor("Danger");field.Focus();return;}
            form.DialogResult=true;
        };
        actions.Children.Add(new Button{Content="Cancel",MinWidth=94,Height=35,IsCancel=true});
        actions.Children.Add(accept);body.Children.Add(actions);
        form.Loaded+=delegate{field.Focus();field.SelectAll();};
        return form.ShowDialog()==true;
    }
    void RenameProject(ListedProject item){
        Project saved=null;
        if(!RenameDialog("Rename project",item.Caption,160,"Leave blank to restore the song title. Your files stay in place.",name=>{
            if(Locked)throw new InvalidOperationException("Finish the current task before renaming this project.");
            saved=Project.RenameProject(item.FileName,item.Caption,name);
        }))return;
        if(recordParts!=null&&SongKey.SameFile(recordParts.File,item.FileName))
            recordParts.Song.ProjectName=saved.ProjectName;
        if(songProject!=null&&songProject.Folder!=null&&SongKey.SameFile(songProject.PathFor("Song.singlight"),item.FileName))
            songProject.ProjectName=saved.ProjectName;
        if(livePane!=null)livePane.ProjectRenamed(item.FileName,saved);
        RefreshRecents(false);
        if(OnProjects)RefreshProjects();
        Refresh();
    }
    void DeleteProject(ListedProject item){
        try{
            var set=InspectProject(item);
            string name=item.Caption+(String.IsNullOrWhiteSpace(item.Artist)?"":" — "+item.Artist);
            string scope=set.Whole?
                "This deletes the entire folder, including recordings and any files you added. It contains "+set.Files.Length+" files and "+set.Dirs.Length+" subfolders.":
                "This deletes the project and its associated files. Other files stay in place.\n\n"+String.Join("\n",set.Files);
            string question="Are you sure you want to permanently delete “"+name+"”?\n\n"+set.Folder+"\n\n"+scope;
            if(RemovalPrompt("Delete project?",question,PermanentWarning,"Delete project").ShowDialog()!=true)return;
            DeleteConfirmed(item,set);
        }catch(Exception ex){Alert(ex);RefreshRecents(false);}
    }
    void DeleteConfirmed(ListedProject item,DeleteSet confirmed,bool refresh=true){
        var set=InspectProject(item);
        if(!SongKey.SameFile(set.Folder,confirmed.Folder)||!set.Dirs.SequenceEqual(confirmed.Dirs)||set.Whole!=confirmed.Whole||!set.Files.SequenceEqual(confirmed.Files)||!set.Versions.SequenceEqual(confirmed.Versions))
            throw new IOException("Project files changed. Review the refreshed list.");
        var d=Preferences.Data;
        string[] keep=(d.RecentVideos??new string[0]).Where(x=>!SongKey.SameFile(x,item.FileName)).ToArray();
        var cached=Project.Open(item.FileName,true).LocalMusic;
        bool localFailed=false;
        DeleteFiles(set);
        if(cached!=null)try{cached.Forget();}catch(IOException){localFailed=true;}catch(UnauthorizedAccessException){localFailed=true;}
        PendingInput.ForgetFolder(set.Folder);
        d.RecentVideos=keep;d.RecentsInitialized=true;Preferences.Save();
        Say(localFailed?"Project deleted. The local Ultra track is still in use.":"Project permanently deleted, including "+set.Files.Length+" files.");
        if(refresh)RefreshRecents(false);
    }
    // Recover descriptors deleted by the earlier test version.
    void RestoreProject(string path){
        try{
            string file=Path.GetFullPath(path),folder=Path.GetDirectoryName(file);
            CheckSession(folder);PlainFolder(folder);PlainFile(file);
            var name=Regex.Match(Path.GetFileName(file),@"^(Song(?: \(\d{1,3}\))?\.singlight)\.\d{8}-\d{6}-\d{7}\.deleted$",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if(!name.Success)throw new InvalidDataException("Choose a deleted Singlight project.");
            var restored=Path.Combine(folder,name.Groups[1].Value);
            Project.Open(file,true);File.Move(file,restored);
            var d=Preferences.Data;
            d.RecentVideos=SongKey.Remember(d.RecentVideos,restored);
            d.RecentsInitialized=true;Preferences.Save();
            Say("Project restored. Select it in Recent projects to open it.");
        }catch(Exception ex){Alert(ex);}
        RefreshRecents(false);
    }
    bool OnProjects{get{return pages.SelectedIndex==3;}}
    int libraryVersion;
    readonly Dictionary<ListedProject,CheckBox> cards=new Dictionary<ListedProject,CheckBox>();
    // Coordinates stay in the scrolling content so the anchor stays on the
    // original card when the user scrolls to reach another row.
    sealed class ProjectDrag {
        internal Point Origin;
        internal HashSet<CheckBox> Before;
        internal bool Add,Active,Background,Capturing;
    }
    ProjectDrag projectDrag;
    bool updatingCards;
    readonly System.Windows.Threading.DispatcherTimer projectScrollTimer=
        new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(32)};
    void InitProjectDrag(){
        var surface=Get<Grid>("ProjectSurface");
        var scroll=Get<ScrollViewer>("ProjectScroll");
        // Buttons have already captured the mouse at this point. Leave their
        // normal click alone until the pointer crosses the Windows drag threshold.
        surface.AddHandler(System.Windows.Input.Mouse.MouseDownEvent,new System.Windows.Input.MouseButtonEventHandler((s,e)=>{
            if(e.ChangedButton!=System.Windows.Input.MouseButton.Left||!OnProjects||Locked||cards.Count==0)return;
            bool background=!surface.IsMouseCaptureWithin;
            if(background&&!surface.CaptureMouse())return;
            projectDrag=new ProjectDrag{Origin=e.GetPosition(surface),Background=background,
                Add=(System.Windows.Input.Keyboard.Modifiers&System.Windows.Input.ModifierKeys.Control)!=0,
                Before=new HashSet<CheckBox>(cards.Values.Where(b=>b.IsChecked==true))};
        }),true);
        surface.PreviewMouseMove+=(s,e)=>{
            if(projectDrag==null||projectDrag.Capturing)return;
            if(e.LeftButton!=System.Windows.Input.MouseButtonState.Pressed||!surface.IsMouseCaptureWithin){
                EndProjectDrag(true);return;
            }
            if(DragProjects(e.GetPosition(surface)))e.Handled=true;
        };
        surface.PreviewMouseLeftButtonUp+=(s,e)=>{
            var drag=projectDrag;
            if(drag==null)return;
            bool dragged=DragProjects(e.GetPosition(surface));
            EndProjectDrag(false);
            if(!dragged&&drag.Background&&!drag.Add)SelectCards(null);
            if(dragged||drag.Background)e.Handled=true;
        };
        surface.LostMouseCapture+=(s,e)=>{
            if(e.OriginalSource==surface&&projectDrag!=null)EndProjectDrag(true);
        };
        Win.Deactivated+=delegate{EndProjectDrag(true);};
        Win.PreviewKeyDown+=(s,e)=>{
            if(!OnProjects||e.Key!=System.Windows.Input.Key.Escape||e.Handled)return;
            if(projectDrag!=null)EndProjectDrag(true);
            else if(Btn("ClearSelection").IsVisible)SelectCards(null);
            else return;
            e.Handled=true;
        };
        scroll.ScrollChanged+=(s,e)=>{
            if(e.VerticalChange!=0&&projectDrag!=null&&projectDrag.Active)DragProjects(System.Windows.Input.Mouse.GetPosition(surface));
        };
        projectScrollTimer.Tick+=delegate{
            if(projectDrag==null||!surface.IsMouseCaptured||
                System.Windows.Input.Mouse.LeftButton!=System.Windows.Input.MouseButtonState.Pressed){
                EndProjectDrag(true);return;
            }
            double y=System.Windows.Input.Mouse.GetPosition(scroll).Y;
            double dy=y<24?y-24:Math.Max(0,y-scroll.ViewportHeight+24);
            if(dy!=0)scroll.ScrollToVerticalOffset(scroll.VerticalOffset+Math.Max(-32,Math.Min(32,dy)));
        };
    }
    bool DragProjects(Point point){
        var drag=projectDrag;
        if(drag==null)return false;
        var surface=Get<Grid>("ProjectSurface");
        if(!drag.Active){
            if(Math.Abs(point.X-drag.Origin.X)<SystemParameters.MinimumHorizontalDragDistance&&
               Math.Abs(point.Y-drag.Origin.Y)<SystemParameters.MinimumVerticalDragDistance)return false;
            if(!surface.IsMouseCaptured){
                // WPF sends a synchronous mouse move when capture moves off a button.
                drag.Capturing=true;
                try{if(!surface.CaptureMouse()||projectDrag!=drag)return false;}
                finally{drag.Capturing=false;}
            }
            drag.Active=true;
            projectScrollTimer.Start();
        }
        point.X=Math.Max(0,Math.Min(point.X,surface.ActualWidth));
        point.Y=Math.Max(0,Math.Min(point.Y,surface.ActualHeight));
        var area=new Rect(drag.Origin,point);
        var band=Get<Border>("ProjectSelection");
        Canvas.SetLeft(band,area.Left);Canvas.SetTop(band,area.Top);
        band.Width=Math.Max(1,area.Width);band.Height=Math.Max(1,area.Height);
        band.Visibility=Visibility.Visible;
        SelectCards(drag.Add?drag.Before:null,area);
        return true;
    }
    void SelectCards(HashSet<CheckBox> keep,Rect? region=null){
        bool changed=false;
        updatingCards=true;
        try{
            foreach(Border card in Get<WrapPanel>("ProjectCards").Children){
                var box=(CheckBox)card.Tag;
                bool selected=keep!=null&&keep.Contains(box);
                if(!selected&&region.HasValue){
                    var offset=VisualTreeHelper.GetOffset(card);
                    selected=region.Value.IntersectsWith(new Rect(offset.X,offset.Y,card.ActualWidth,card.ActualHeight));
                }
                if(box.IsChecked==selected)continue;
                box.IsChecked=selected;changed=true;
            }
        }finally{updatingCards=false;}
        if(changed)SelectionCount();
    }
    void EndProjectDrag(bool cancel){
        var drag=projectDrag;
        if(drag==null)return;
        projectDrag=null;
        projectScrollTimer.Stop();
        Get<Border>("ProjectSelection").Visibility=Visibility.Collapsed;
        var surface=Get<Grid>("ProjectSurface");
        if(surface.IsMouseCaptured)surface.ReleaseMouseCapture();
        if(cancel&&drag.Active)SelectCards(drag.Before);
    }


    void InitProjects(){
        InitProjectDrag();
        var size=Slide("CardSize");
        size.Value=Preferences.Data.ProjectCardSize;
        var grid=Get<WrapPanel>("ProjectCards");
        grid.ItemWidth=size.Value;
        size.ValueChanged+=delegate{projectSizeChanged=true;grid.ItemWidth=size.Value;Preferences.Data.ProjectCardSize=(int)size.Value;};
        Btn("ClearSelection").Click+=delegate{SelectCards(null);};
        Btn("DeleteSelected").Click+=delegate{DeleteCards(cards.Where(p=>p.Value.IsChecked==true).Select(p=>p.Key).ToArray());};
        Win.Closed+=delegate{EndProjectDrag(false);libraryVersion++;};
    }
    bool projectSizeChanged;
    void LeaveProjects(){
        EndProjectDrag(false);libraryVersion++;cards.Clear();Get<WrapPanel>("ProjectCards").Children.Clear();
        if(projectSizeChanged&&Preferences.Save())projectSizeChanged=false;
    }
    void SelectionCount(){
        if(updatingCards)return;
        int n=cards.Values.Count(b=>b.IsChecked==true);
        Label("ProjectNotice").Text="";
        Btn("DeleteSelected").Content="Delete ("+n+")…";
        Btn("DeleteSelected").Visibility=Btn("ClearSelection").Visibility=n>0?Visibility.Visible:Visibility.Collapsed;
    }
    async void RefreshProjects(){
        EndProjectDrag(false);
        int version=++libraryVersion;
        var root=Preferences.Data.Destination;
        var files=Preferences.Data.RecentVideos;
        var grid=Get<WrapPanel>("ProjectCards");
        cards.Clear();grid.Children.Clear();SelectionCount();
        Label("ProjectEmpty").Text="Finding projects…";
        try{
            var entries=await Task.Run(()=>Existing(files,true,root,true));
            if(!OnProjects||version!=libraryVersion)return;
            Label("ProjectEmpty").Text=entries.Count==0?"No saved projects yet. Create a karaoke track or open a saved project.":"";
            foreach(var item in entries){
                if(!OnProjects||version!=libraryVersion)return;
                grid.Children.Add(ProjectCard(item));
                if(cards.Count%5==0)await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            }
            SelectionCount();
        }catch(Exception ex){if(version==libraryVersion)Label("ProjectEmpty").Text=ex.Message;}
    }
    static void ReadCard(ListedProject item,Project song){
        item.Live=PlayAsLyrics(song);item.Draft=song.Pending&&!item.Live;
        item.Duration=Time(song.Duration);
        try{
            string path=Singlight.YouTube.ProjectCover(song);
            if(File.Exists(path)){
                var image=new System.Windows.Media.Imaging.BitmapImage();
                using(var stream=File.OpenRead(path)){
                    image.BeginInit();image.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth=360;image.StreamSource=stream;image.EndInit();
                }
                image.Freeze();item.Cover=image;
            }
        }catch(Exception ex){if(ex is OutOfMemoryException)throw;}
        try{
            int skipped;
            var takes=ProjectTakes.Find(Path.Combine(song.Folder,"Takes"),(item.Live?"live:":"project:")+item.FileName,out skipped);
            item.Takes=takes.Count;
            var last=takes.OrderBy(t=>File.GetLastWriteTimeUtc(t.Stored+".wav")).LastOrDefault();
            if(last!=null){item.Key=last.Key;item.Latest=last.Stored;}
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    enum LibraryAction {Open,Video,Export}
    bool CurrentMix(ListedProject item){
        return IsCurrentProject(item)&&Have&&(activeTake!=null||composite!=null||result!=null);
    }
    async Task CardAction(ListedProject item,LibraryAction action){
        if(!OnProjects||Locked||ToolsOpen)return;
        try{
            bool same=IsCurrentProject(item);
            bool mix=CurrentMix(item)||item.Takes>0;
            if(!mix&&action==LibraryAction.Export){
                Label("ProjectNotice").Text="Record a take first.";return;
            }
            if(item.Draft){if(maker.Busy)Label("ProjectNotice").Text="Finish the current conversion first.";else Make(item.FileName);return;}
            if(!same&&Have&&NeedsSave&&!TakeSaved&&MessageBox.Show(Win,"Switch projects and leave your unsaved take?","Open project",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            var song=Project.Open(item.FileName,true);
            bool video=action==LibraryAction.Video;
            pages.SelectedIndex=1;
            int? key=Preferences.Data.SingingKey(song.PathFor("Song.singlight"))??(mix?(int?)item.Key:null);
            if(!same||(!CurrentMix(item)&&mix&&sessionKey!=key)){
                if(item.Live){
                    Working("Preparing live mix");
                    try{
                        var request=await Task.Run(()=>PartRequest.FromFile(song,item.FileName));
                        await LoadTrack(song.PathFor("Instrumental.mp3"),song,true,key,false,request);
                    }finally{busy=false;Refresh();}
                }else await LoadTrack(song.PathFor("Karaoke.mp4"),song,true,key);
                if(songProject!=song||!OnRecord)return;
            }
            if(action==LibraryAction.Open)return;
            if(mix){
                if(!CurrentMix(item)){
                    var take=AvailableTakes().FirstOrDefault(t=>t.Stored==item.Latest);
                    if(take==null){Say("The saved take is unavailable. Reopen Projects to refresh.");return;}
                    if(!await RestoreLane(take))return;
                }
                if(dirty)await UpdateBackingMix();
                if(!OnRecord||!CurrentMix(item)||dirty||result==null||result.Mix==null||result.Mix.Length==0){
                    Say("Could not prepare this mix.");return;
                }
                Choose(2);
                if(selected!=2)return;
            }
            if(video)CreateVideo(recordParts==null);
            else Export();
        }catch(Exception ex){Alert(ex);}
    }
    Border ProjectCard(ListedProject item){
        var content=new StackPanel();
        var card=new Border{Child=content,CornerRadius=new CornerRadius(14),Margin=new Thickness(6),
            Background=BrushFor("Panel"),BorderBrush=BrushFor("Edge"),BorderThickness=new Thickness(1),Padding=new Thickness(10)};
        var art=new Grid{ClipToBounds=true};
        var open=new Button{Template=(ControlTemplate)Win.FindResource("ImageTarget"),Padding=new Thickness(0),Content=art,Background=Brushes.Transparent,ToolTip="Open "+item.Caption+"\n"+item.FileName};
        var cover=new Border{CornerRadius=new CornerRadius(9),Background=item.Cover==null?BrushFor("AccentWash"):new ImageBrush(item.Cover){Stretch=Stretch.UniformToFill}};
        if(item.Cover==null)cover.Child=new TextBlock{Text="♫",Foreground=BrushFor("UiAccentText"),FontSize=40,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        art.Children.Add(cover);
        var badge=new Border{Background=BrushFor("Inset"),CornerRadius=new CornerRadius(5),Margin=new Thickness(7),Padding=new Thickness(6,2,6,2),
            VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Right,Child=new TextBlock{Text=item.Duration,Foreground=BrushFor("UiText"),FontSize=12}};
        art.Children.Add(badge);
        var top=new Grid();top.Children.Add(open);
        top.SizeChanged+=delegate{art.Width=Math.Max(1,top.ActualWidth);open.Height=art.Height=Math.Round(art.Width*.56);};
        var tick=new CheckBox{ToolTip="Select "+item.Caption,IsThreeState=false};
        System.Windows.Automation.AutomationProperties.SetName(tick,"Select "+item.Caption);
        var selector=new Border{Child=tick,Background=BrushFor("Panel"),CornerRadius=new CornerRadius(10),Padding=new Thickness(4,3,4,3),
            VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(7)};
        selector.SetBinding(UIElement.VisibilityProperty,new System.Windows.Data.Binding("Visibility"){Source=Btn("ClearSelection")});
        top.Children.Add(selector);card.Tag=tick;
        cards.Add(item,tick);
        tick.Checked+=delegate{card.BorderBrush=BrushFor("Accent");card.Background=BrushFor("AccentWash");SelectionCount();};
        tick.Unchecked+=delegate{card.BorderBrush=BrushFor("Edge");card.Background=BrushFor("Panel");SelectionCount();};
        open.Click+=async delegate{
            if((System.Windows.Input.Keyboard.Modifiers&System.Windows.Input.ModifierKeys.Control)!=0)tick.IsChecked=tick.IsChecked!=true;
            else await CardAction(item,LibraryAction.Open);
        };
        content.Children.Add(top);
        var name=new TextBlock{Text=item.Caption,FontSize=16,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(1,9,0,3),ToolTip=item.Caption};
        content.Children.Add(name);
        string details=item.Draft?"Draft":SongKey.VersionName(item.FileName,item.Modified);
        content.Children.Add(new TextBlock{Text=String.IsNullOrWhiteSpace(item.Artist)?"Unknown artist":item.Artist,ToolTip=details+"\n"+item.FileName,
            TextTrimming=TextTrimming.CharacterEllipsis,Foreground=BrushFor("UiSubtle"),FontSize=13,Margin=new Thickness(1,0,0,3)});
        bool mix=item.Takes>0||CurrentMix(item);
        content.Children.Add(new TextBlock{Text=details,FontSize=11,Foreground=BrushFor("UiSubtle"),Margin=new Thickness(1,0,0,1),TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=item.FileName});
        var menu=new ContextMenu{FontFamily=Win.FontFamily,FontSize=14,Template=(ControlTemplate)Win.Resources["ProjectMenu"]};
        Action<string,LibraryAction> option=(title,command)=>{
            var entry=new MenuItem{Header=title,Foreground=BrushFor("UiText"),Template=(ControlTemplate)Win.Resources["CardOption"]};
            if(command==LibraryAction.Export&&!mix){
                entry.IsEnabled=false;
                entry.ToolTip="Record a take in this project to export a mix.";
                ToolTipService.SetShowOnDisabled(entry,true);
            }
            entry.Click+=async delegate{await CardAction(item,command);};menu.Items.Add(entry);
        };
        option("Open project",LibraryAction.Open);
        menu.Items.Add(RenameProjectOption(item));
        option("Create video…",LibraryAction.Video);
        option("Export recorded mix…",LibraryAction.Export);
        var remove=new MenuItem{Header="Delete project…",Foreground=BrushFor("Danger"),Template=(ControlTemplate)Win.Resources["ProjectDelete"]};
        remove.Click+=delegate{DeleteCards(new[]{item});};menu.Items.Add(remove);
        card.ContextMenu=menu;
        return card;
    }
    void DeleteCards(ListedProject[] items){
        if(items.Length==0||!OnProjects||Locked)return;
        if(items.Length==1){DeleteProject(items[0]);if(!File.Exists(items[0].FileName))RefreshProjects();return;}
        int done=0;
        try{
            var sets=items.Select(InspectProject).ToArray();
            string detail=String.Join("\n",items.Take(10).Select(i=>"• "+i.Caption+" — "+i.Artist));
            if(items.Length>10)detail+="\n… and "+(items.Length-10)+" more";
            string question="Permanently delete "+items.Length+" projects?\n\n"+detail+
                "\n\nThis removes "+sets.Sum(s=>s.Files.Length)+" files, including all recordings and added files in dedicated project folders.";
            if(RemovalPrompt("Delete selected projects?",question,PermanentWarning,"Delete projects").ShowDialog()!=true)return;
            for(;done<items.Length;done++)DeleteConfirmed(items[done],sets[done],false);
        }catch(Exception ex){MessageBox.Show(Win,done+" of "+items.Length+" projects deleted.\n\n"+ex.Message,"Delete projects",MessageBoxButton.OK,MessageBoxImage.Warning);}
        finally{if(done>0){RefreshRecents(false);RefreshProjects();}}
    }


    sealed class ListedProject {
        internal string FileName,Caption,Artist,Duration,Latest;
        internal DateTime Modified;
        internal bool Live,Draft;
        internal int Takes,Key;
        internal ImageSource Cover;
    }
    // Older projects can still be performed after their MP4s are removed.
    // Inspect the local stems without changing the original export settings.
    static bool PlayAsLyrics(Project song){
        if(song.ReviewRequired)return false;
        if(song.Lines.Count==0&&(song.Draft==null||song.Draft.Count==0))return false;
        if(!song.NoVideo&&File.Exists(song.PathFor("Karaoke.mp4")))return false;
        if(song.LiveAudio)return true;
        return File.Exists(song.PathFor(song.KeepVocals?"Backing.singlight.mp3":"Instrumental.mp3"))&&
            (File.Exists(song.PathFor(song.KeepVocals?"Instrumental.mp3":"Original.singlight.mp3"))||
             File.Exists(song.PathFor("ACappella.mp3")));
    }
    static List<ListedProject> Existing(string[] list,bool find,string folder,bool library=false,bool liveOnly=false){
        var candidates=new List<string>(list??new string[0]);
        if(find){
            var roots=new[]{folder,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"Singlight")};
            var found=new List<string>();
            foreach(string rootDir in roots.Distinct(StringComparer.OrdinalIgnoreCase)){
                try{
                    if(String.IsNullOrEmpty(rootDir)||!Directory.Exists(rootDir))continue;
                    foreach(string dir in new[]{rootDir}.Concat(Directory.EnumerateDirectories(rootDir).Take(500))){
                        try{
                            if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)continue;
                            found.AddRange(SongKey.Projects(dir));
                        }catch(IOException){}catch(UnauthorizedAccessException){}
                    }
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
            candidates.AddRange(found.OrderByDescending(f=>File.GetLastWriteTimeUtc(f)));
        }
        var output=new List<ListedProject>();
        foreach(string path in candidates.Distinct(StringComparer.OrdinalIgnoreCase)){
            try{
                if(String.IsNullOrEmpty(path)||!File.Exists(path)||new FileInfo(path).Length>32000000)continue;
                var song=Project.Open(path,!liveOnly);
                if(liveOnly&&song.VideoOnly)continue;
                if(!liveOnly&&!File.Exists(song.PathFor("Karaoke.mp4"))&&!song.Pending&&!PlayAsLyrics(song))continue;
                var entry=new ListedProject{FileName=path,Modified=File.GetLastWriteTimeUtc(path),Caption=song.DisplayName,Artist=song.Artist??""};
                if(library)ReadCard(entry,song);
                output.Add(entry);

            }catch(Exception){continue;}
        }
        return output;
    }
    async Task RecoverProjects(){
        if(recoveringProjects||Locked||ToolsOpen)return;
        var d=Preferences.Data;
        var paths=d.RecentVideos??new string[0];
        string root=d.Destination;
        int request=++listRequest;
        recoveringProjects=true;
        Btn("RecoverProjects").IsEnabled=false;
        try{
            Say("Looking for saved projects…");
            var entries=await Task.Run(()=>Existing(paths,true,root));
            if(!Win.IsLoaded||request!=listRequest||Locked||ToolsOpen||!OnRecord)return;
            var known=new HashSet<string>(paths,StringComparer.OrdinalIgnoreCase);
            var added=entries.Where(x=>!known.Contains(x.FileName)).ToList();
            if(added.Count==0){
                Say("No missing projects found in the usual folders. You can choose a saved project.");
                var dialog=new Microsoft.Win32.OpenFileDialog{
                    Title="Add a saved project to Recent projects",InitialDirectory=root??"",
                    Filter="Singlight projects|*.singlight|Older deleted projects|*.singlight.*.deleted"};
                if(dialog.ShowDialog(Win)!=true)return;
                string file=dialog.FileName;
                if(file.EndsWith(".deleted",StringComparison.OrdinalIgnoreCase)){
                    if(MessageBox.Show(Win,"Restore this project?\n\n"+file,"Restore project",
                        MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
                        RestoreProject(file);
                    return;
                }
                added=await Task.Run(()=>Existing(new[]{file},false,root));
                if(!Win.IsLoaded||request!=listRequest)return;
                if(added.Count==0){Say("Could not recover this project. Check that the project and its audio files are together.");return;}
            }
            // Merge with the latest history without loading a track or altering the take.
            var merged=added.Select(x=>x.FileName).Concat(d.RecentVideos??new string[0])
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            d.RecentVideos=merged;d.RecentsInitialized=true;
            Get<Expander>("RecentGroup").IsExpanded=true;
            bool saved=Preferences.Save();
            var selected=new HashSet<string>(added.Select(x=>x.FileName),StringComparer.OrdinalIgnoreCase);
            ShowRecents(added.Concat(entries.Where(x=>!selected.Contains(x.FileName))).ToList());
            Get<ScrollViewer>("RecentScroll").ScrollToTop();
            Say(saved?(added.Count==1?added[0].Caption+" is at the top of Recent projects.":added.Count+" projects recovered."):"Projects restored for this session only. Could not save the list.");
        }catch(Exception ex){if(Win.IsLoaded)Alert(ex);}
        finally{
            recoveringProjects=false;
            Btn("RecoverProjects").IsEnabled=Get<StackPanel>("RecentItems").IsEnabled;
        }
    }
    async void RefreshRecents(bool scan){
        var d=Preferences.Data;string[] paths=d.RecentVideos;string dest=d.Destination;int request=++listRequest;
        List<ListedProject> entries;
        try{entries=await Task.Run(()=>Existing(paths,scan,dest));}catch(Exception){return;}
        if(request!=listRequest||!Win.IsLoaded)return;
        if(scan&&entries.Count>0){
            var recovered=entries.Select(x=>x.FileName).Concat(paths??new string[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if(!d.RecentsInitialized||paths==null||!paths.SequenceEqual(recovered,StringComparer.OrdinalIgnoreCase)){
                d.RecentsInitialized=true;d.RecentVideos=recovered;Preferences.Save();
            }
        }
        ShowRecents(entries);
    }
    void ShowRecents(List<ListedProject> entries){
        var list=Get<StackPanel>("RecentItems");list.Children.Clear();
        if(entries.Count==0)list.Children.Add(new TextBlock{Text="Your karaoke projects will appear here.",TextWrapping=TextWrapping.Wrap,FontSize=12,Foreground=BrushFor("UiSecond")});
        // Group only the presentation. Every file remains in recents and
        // only an individual version ever has a delete action.
        var groups=entries.GroupBy(e=>String.IsNullOrWhiteSpace(e.Artist)||String.IsNullOrWhiteSpace(e.Caption)||
            e.Caption=="Untitled"?e.FileName:e.Caption.Trim()+"\0"+e.Artist.Trim(),StringComparer.OrdinalIgnoreCase);
        foreach(var group in groups){
            var versions=group.OrderByDescending(e=>e.Modified).ToArray();
            if(versions.Length==1){list.Children.Add(RecentRow(versions[0],null,null));continue;}
            var current=versions.FirstOrDefault(IsCurrentProject)??versions[0];
            var details=new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(10,0,0,4)};
            var toggle=new Button{Width=48,Height=34,Margin=new Thickness(5,0,0,4),Padding=new Thickness(1),
                Background=BrushFor("Tray"),Foreground=BrushFor("UiAccentText"),Content=versions.Length+"  ▾",
                ToolTip="Show or hide versions of "+current.Caption};
            System.Windows.Automation.AutomationProperties.SetName(toggle,versions.Length+" versions of "+current.Caption);
            toggle.Click+=delegate{
                bool open=details.Visibility!=Visibility.Visible;
                details.Visibility=open?Visibility.Visible:Visibility.Collapsed;
                toggle.Content=versions.Length+(open?"  ▴":"  ▾");
            };
            foreach(var v in versions)details.Children.Add(RecentRow(v,SongKey.VersionName(v.FileName,v.Modified),null));
            var block=new StackPanel();
            block.Children.Add(RecentRow(current,null,toggle));block.Children.Add(details);
            list.Children.Add(block);
        }
    }
    bool IsCurrentProject(ListedProject item){
        return songProject!=null&&SongKey.SameFile(item.FileName,songProject.PathFor("Song.singlight"));
    }
    DockPanel RecentRow(ListedProject item,string version,Button toggle){
        var label=new TextBlock{FontSize=14,TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis};
        label.Inlines.Add(new System.Windows.Documents.Run(version??item.Caption));
        string artist=String.IsNullOrWhiteSpace(item.Artist)?"":" \u2014 "+item.Artist;
        if(version==null)label.Inlines.Add(new System.Windows.Documents.Run(artist){FontSize=12,Foreground=BrushFor("UiSecond")});
        else label.FontSize=12;
        bool current=IsCurrentProject(item);
        var face=new Grid{Height=32};
        face.Children.Add(label);label.VerticalAlignment=VerticalAlignment.Center;
        label.Margin=new Thickness(0,0,12,0);
        face.Children.Add(new ContentPresenter{Content=current,ContentTemplate=(DataTemplate)Win.Resources["StatusLight"],
            HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,4,-4,0)});
        var b=new Button{Height=34,Content=face,ToolTip=item.Caption+artist+"\n"+item.FileName,Margin=new Thickness(0,0,0,4),
            Padding=new Thickness(6,0,6,0),Background=current?BrushFor("AccentWash"):BrushFor("Tray")};
        b.SizeChanged+=delegate{face.Width=Math.Max(48,b.ActualWidth-18);};
        string description=item.Artist+" "+item.Caption+(version==null?"":" "+version);
        System.Windows.Automation.AutomationProperties.SetName(b,(current?"Current project, ":"Open ")+description);
        b.Click+=delegate{OpenSession(item.FileName);};
        var row=new DockPanel();
        if(toggle!=null){
            DockPanel.SetDock(toggle,Dock.Right);row.Children.Add(toggle);row.Children.Add(b);
            return row;
        }
        var more=RowOptions("Project",description,b.Height,4);
        more.ContextMenu.Items.Add(RenameProjectOption(item));
        var remove=new MenuItem{Header="Delete project…",Foreground=BrushFor("Danger"),
            FontWeight=FontWeights.SemiBold,Template=(ControlTemplate)Win.Resources["ProjectDelete"]};
        remove.Click+=delegate{DeleteProject(item);};
        more.ContextMenu.Items.Add(remove);
        DockPanel.SetDock(more,Dock.Right);row.Children.Add(more);row.Children.Add(b);
        return row;
    }
    Button RowOptions(string kind,string description,double height,double bottom){
        var dots=new GeometryGroup();
        for(int i=0;i<3;i++)dots.Children.Add(new EllipseGeometry(new Point(1.5,1.5+6*i),1.3,1.3));
        dots.Freeze();
        var icon=new System.Windows.Shapes.Path{Data=dots,Width=3,Height=15,Fill=BrushFor("Subtle"),IsHitTestVisible=false};
        var more=new Button{Content=icon,ToolTip=kind+" options",Width=16,Height=height,
            Padding=new Thickness(0),Margin=new Thickness(4,0,0,bottom),Background=BrushFor("Tray")};
        System.Windows.Automation.AutomationProperties.SetName(more,kind+" options for "+description);
        var menu=new ContextMenu{FontSize=14,FontFamily=Win.FontFamily,PlacementTarget=more,
            Template=(ControlTemplate)Win.Resources["ProjectMenu"],
            Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        more.ContextMenu=menu;
        more.Click+=delegate{menu.IsOpen=!menu.IsOpen;};
        // WPF dismisses the popup on mouse-down, before the button receives
        // that same press. Keep it out of hit testing until the press finishes routing.
        menu.Opened+=delegate{more.IsHitTestVisible=false;};
        menu.Closed+=delegate{
            more.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,
                new Action(delegate{more.IsHitTestVisible=!menu.IsOpen;}));
        };
        return more;
    }
    async void OpenSession(string file){await LoadSessionAsync(file);}
    async Task LoadSessionAsync(string file){
        if(Locked||ToolsOpen)return;
        try{
            var song=Project.Open(file,true);string movie=song.PathFor("Karaoke.mp4");
            BeforeRecordPlayback();
            if(PlayAsLyrics(song)){
                Working("Preparing live mix");
                try{
                    var live=await Task.Run(()=>PartRequest.FromFile(song,file));
                    await LoadTrack(song.PathFor("Instrumental.mp3"),song,true,null,false,live);
                }finally{busy=false;Refresh();}
                return;
            }
            if(song.Pending||!File.Exists(movie)){
                if(maker.Busy){Say("Finish the current video before opening the lyric draft.");return;}
                Make(file);return;
            }
            await LoadTrack(movie,song,true);
        }catch(Exception ex){Alert(ex);}
    }
 }
}
