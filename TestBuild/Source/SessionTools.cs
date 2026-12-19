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
    internal static readonly string[] Labels=Enumerable.Range(-6,13).Select(Label).ToArray();
    internal static int Clamp(int n){return Math.Max(-6,Math.Min(6,n));}
    internal static string Label(int n){return n==0?"Original":n.ToString("+0;-0",CultureInfo.InvariantCulture);}
    internal static string Filter(int shift){
        if(shift==0)return "";
        if(shift < -12||shift > 12)throw new ArgumentOutOfRangeException("shift");
        int rate=(int)Math.Round(48000*Math.Pow(2,shift/12.0));
        return "aresample=48000,asetrate="+rate+",aresample=48000,atempo="+(48000.0/rate).ToString("0.##########",CultureInfo.InvariantCulture)+",";
    }
    internal static byte[] Guide(byte[] raw,int shift){
        if(raw==null||shift==0)return raw;
        return raw.Select(v=>v==0?(byte)0:(byte)Math.Min(255,Math.Max(1,v+4*shift))).ToArray();
    }
    // Compare the middle 80 percent of both ranges in each practical octave.
    // A key change is optional. Never automatically tune the user's dry take.
    internal static int? Recommend(SingerProfile p,byte[] raw){
        if(raw==null||p==null||!p.Usable()||p.Center<30||p.Center>90)return null;
        var sorted=raw.Where(note=>note>0).Select(note=>28+.25*note).OrderBy(x=>x).ToArray();
        if(sorted.Length<100)return null;
        double low=p.LowNote>0?p.LowNote:p.Center-5,high=p.HighNote>0?p.HighNote:p.Center+5;
        double a=sorted[sorted.Length/10],b=sorted[sorted.Length*9/10],mid=sorted[sorted.Length/2];
        int choice=0;double best=Double.MaxValue;
        for(int j=-2;j<=2;j++)for(int k=-6;k<=6;k++){
            double diff=12*j+k;
            double cost=2*Math.Pow(Math.Max(0,low-a-diff),2)+2.7*Math.Pow(Math.Max(0,b+diff-high),2)+
                        .55*Math.Pow(mid+diff-p.Center,2)+.04*k*k+.06*Math.Abs(j);
            if(cost<best){choice=k;best=cost;}
        }
        return choice;
    }
    internal static bool SameFile(string a,string b){
        return !String.IsNullOrWhiteSpace(a)&&!String.IsNullOrWhiteSpace(b)&&
            String.Equals(Path.GetFullPath(a),Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);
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
        string audio=p.PathFor(p.KeepVocals?"Backing.singlight.mp3":"Instrumental.mp3");
        string movie=p.PathFor("Karaoke.mp4");
        if(p.Dual&&video&&File.Exists(movie)){
            try{return Fit(Audio.Decode(movie,true,true,0,0,key-Clamp(p.Transpose),true),size,false);}
            catch(Exception){if(!File.Exists(audio))throw;}
        }
        if(!File.Exists(audio))throw new IOException("The saved backing is missing. Restore the project files. Your take is still in memory.");
        return Fit(Audio.Decode(audio,true,false,0,0,key),size,video);
    }
    internal static string[] Remember(string[] list,string path){
        return new[]{path}.Concat(list??new string[0]).Where(x=>!String.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToArray();
    }
 }
 internal partial class Studio {
    string backingPath;
    Project songProject;
    int sessionKey;
    KeyChoice recordKeys;
    int? suggestion;
    SingerProfile suggestedFor;
    byte[] originalGuide;
    bool cachedProject,settingKey,backingMovie;
    int listRequest;
    void KeepBacking(Project p,string path,float[] data,int key,bool movie,bool switching){
        bool same=!switching&&p==songProject&&p!=null;
        var previous=same&&sessionKey==key?stripped:null;
        bool selectedBefore=ReplaceSinger;
        bool keepSelection=!switching&&(same||SongKey.SameFile(path,backingPath)||!HasTrack);
        backingPath=path;songProject=p;sessionKey=key;backingMovie=movie;
        originalGuide=movie&&p!=null?p.Guide():null;
        stripped=null;cachedProject=p!=null&&(!p.KeepVocals||p.StoredBacking);
        if(cachedProject&&!p.KeepVocals&&(SongKey.SameFile(path,p.PathFor("Karaoke.mp4"))||
            SongKey.SameFile(path,p.PathFor("Instrumental.mp3"))))stripped=data;
        else if(previous!=null&&previous.Length==data.Length)stripped=previous;
        Get<CheckBox>("ReplaceSinger").IsChecked=keepSelection&&selectedBefore;
        settingKey=true;Pick("BackingKey").SelectedIndex=6+key;settingKey=false;
        UpdateKeyHint();
    }
    async Task<float[]> LoadInstrumental(){
        if(stripped!=null)return stripped;
        if(!cachedProject)return await RemoveSinger();
        var p=songProject;int size=back.Length,key=sessionKey;bool video=backingMovie;
        Say("Using the instrumental already made for this song.");
        return await Task.Run(()=>SongKey.Read(p,size,key,video));
    }
    void ClearPriorTake(){
        CancelUpdate();StopPlaying();source=null;result=null;selected=0;position=seconds=0;dirty=unsaved=false;
        saved=new bool[3];cutIn=cutOut=-1;trimMusic=learned=false;
        wave.Children.Clear();points.Clear();cursor=null;Label("Length").Text=Time(0);ShowPosition();
    }
    void UpdateKeyHint(){
        suggestedFor=CurrentProfile();suggestion=SongKey.Recommend(suggestedFor,originalGuide);
        Label("KeyHint").Text=suggestion.HasValue?
            "Suggested for your range: "+MusicalKey.Target(recordKeys.Original,suggestion.Value)+
            (suggestedFor.LowNote>0&&suggestedFor.HighNote>=suggestedFor.LowNote?"\nTypical notes: "+MusicalKey.Note(suggestedFor.LowNote)+" to "+MusicalKey.Note(suggestedFor.HighNote):"") :
            originalGuide==null?"Select a project with a melody guide for a suggestion.":
            suggestedFor==null?"Use Learn this take in Personal voice profile to get a suggestion.":"Not enough clear melody for a suggestion.";
        Btn("SuggestKey").Visibility=suggestion.HasValue&&suggestion.Value!=sessionKey?Visibility.Visible:Visibility.Collapsed;
        if(suggestion.HasValue)Btn("SuggestKey").Content="Try "+MusicalKey.Target(recordKeys.Original,suggestion.Value);
    }
    void RefreshSessions(bool idle){
        Get<StackPanel>("KeyPanel").Visibility=HasTrack?Visibility.Visible:Visibility.Collapsed;
        Pick("BackingOriginal").IsEnabled=Pick("BackingKey").IsEnabled=Btn("SuggestKey").IsEnabled=idle&&HasTrack;
        Btn("OpenRecent").IsEnabled=Btn("ForgetRecent").IsEnabled=Get<StackPanel>("RecentItems").IsEnabled=idle;
        if(HasTrack&&suggestedFor!=CurrentProfile())UpdateKeyHint();
    }
    void InitSessions(){
        var group=Get<Expander>("RecentGroup");
        group.IsExpanded=!Preferences.Data.HideRecents;
        group.Expanded+=delegate{Preferences.Data.HideRecents=false;Preferences.Save();};
        group.Collapsed+=delegate{Preferences.Data.HideRecents=true;Preferences.Save();};
        recordKeys=new KeyChoice(Pick("BackingOriginal"),Pick("BackingKey"));
        recordKeys.Changed=UpdateKeyHint;
        Pick("BackingKey").SelectionChanged+=async delegate{
            if(recordKeys.Updating||settingKey||Locked||!HasTrack||backingPath==null||Pick("BackingKey").SelectedIndex<0)return;
            int requested=Pick("BackingKey").SelectedIndex-6;
            if(requested==sessionKey)return;
            await LoadTrack(backingPath,songProject,false,requested);
            settingKey=true;Pick("BackingKey").SelectedIndex=sessionKey+6;settingKey=false;
            if(Have&&!Locked&&dirty)Apply();
        };
        Btn("SuggestKey").Click+=delegate{if(suggestion.HasValue&&!Locked)Pick("BackingKey").SelectedIndex=6+suggestion.Value;};
        Btn("OpenRecent").Click+=delegate{
            var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Singlight projects|*.singlight"};
            if(dialog.ShowDialog(Win)==true)OpenSession(dialog.FileName);
        };
        Btn("ForgetRecent").Click+=delegate{
            Preferences.Data.RecentVideos=new string[0];Preferences.Data.RecentsInitialized=true;
            Preferences.Save();RefreshRecents(false);
        };
        Win.Loaded+=delegate{RefreshRecents(!Preferences.Data.RecentsInitialized);};
    }
    void NoteProject(Project p){
        if(p==null||String.IsNullOrEmpty(p.Folder))return;
        string file=p.PathFor("Song.singlight");
        Preferences.Data.RecentVideos=SongKey.Remember(Preferences.Data.RecentVideos,file);
        Preferences.Save();RefreshRecents(!Preferences.Data.RecentsInitialized);
    }
    sealed class ListedProject {internal string FileName,Caption,Artist;}
    static List<ListedProject> Existing(string[] list,bool find,string folder){
        var candidates=new List<string>(list??new string[0]);
        if(find){
            var roots=new[]{folder,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"Singlight")};
            var found=new List<string>();
            foreach(string rootDir in roots.Distinct(StringComparer.OrdinalIgnoreCase)){
                try{
                    if(String.IsNullOrEmpty(rootDir)||!Directory.Exists(rootDir))continue;
                    foreach(string dir in Directory.EnumerateDirectories(rootDir).Take(500)){
                        try{
                            if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)continue;
                            var path=SongKey.Projects(dir).FirstOrDefault();
                            if(path!=null)found.Add(path);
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
                var song=Project.Open(path,true);
                if(!File.Exists(song.PathFor("Karaoke.mp4"))&&!song.Pending)continue;
                output.Add(new ListedProject{FileName=path,Caption=song.Title??"Untitled",Artist=song.Artist??""});
                if(output.Count>=12)break;
            }catch(Exception){continue;}
        }
        return output;
    }
    async void RefreshRecents(bool scan){
        var d=Preferences.Data;string[] paths=d.RecentVideos;string dest=d.Destination;int request=++listRequest;
        List<ListedProject> entries;
        try{entries=await Task.Run(()=>Existing(paths,scan,dest));}catch(Exception){return;}
        if(request!=listRequest||!Win.IsLoaded)return;
        if(scan){
            d.RecentsInitialized=true;d.RecentVideos=entries.Select(x=>x.FileName).ToArray();Preferences.Save();
        }
        var list=Get<StackPanel>("RecentItems");list.Children.Clear();
        if(entries.Count==0)list.Children.Add(new TextBlock{Text="Your karaoke projects will appear here.",TextWrapping=TextWrapping.Wrap,FontSize=12,Foreground=lilac});
        foreach(var entry in entries){
            var item=entry;
            var lines=new StackPanel{Width=188};
            lines.Children.Add(new TextBlock{Text=item.Caption,FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis});
            lines.Children.Add(new TextBlock{Text=item.Artist,FontSize=12,Foreground=lilac,TextTrimming=TextTrimming.CharacterEllipsis});
            var b=new Button{Height=46,Content=lines,ToolTip=item.FileName,Margin=new Thickness(0,0,0,4),
                Padding=new Thickness(6,0,6,0),Background=SongKey.SameFile(item.FileName,songProject==null?null:songProject.PathFor("Song.singlight"))?BrushFor("#28433E"):BrushFor("#262836")};
            System.Windows.Automation.AutomationProperties.SetName(b,"Open "+item.Artist+" "+item.Caption);
            b.Click+=delegate{OpenSession(item.FileName);};list.Children.Add(b);
        }
    }
    async void OpenSession(string file){
        if(Locked||ToolsOpen)return;
        try{
            var song=Project.Open(file,true);string movie=song.PathFor("Karaoke.mp4");
            if(song.Pending||!File.Exists(movie)){
                if(maker.Busy){Say("Finish the current video before opening the lyric draft.");return;}
                Make(file);return;
            }
            if(!MayReplace())return;
            await LoadTrack(movie,song,true);
        }catch(Exception ex){Alert(ex);}
    }
 }
}