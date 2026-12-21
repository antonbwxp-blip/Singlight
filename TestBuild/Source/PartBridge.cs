using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace VoiceRoom {
 internal sealed class PartRequest {
    internal PartAudio Audio;internal PartPlan Plan;
    internal Singlight.Project Song;internal Arrangement Score;internal string File;
    internal int Revision=-1,Mode;
    // A request holds a snapshot of the arrangement. WithMode clones it.
    LyricGate gate;
    int gateMode=-1;
    internal LyricGate MicGate{
        get{
            if(gateMode!=Mode){gate=LyricGate.Create(Score,Mode);gateMode=Mode;}
            return gate;
        }
    }
    internal static readonly string[] Modes={"My arrangement","With vocals","A cappella","Instrumental"};
    // File and video imports keep their original four choices. Live tracks
    // can also render the two individual voices heard in the lyric editor.
    // One ordering for the Live lyrics menu, playback plan and Record tab.
    internal static readonly string[] LiveModes={Modes[0],"Original mix",Modes[2],Modes[3],"Second singer only","Lead only"};
    internal PartRequest WithMode(int mode){
        if(mode<0||mode>=LiveModes.Length)throw new ArgumentOutOfRangeException("mode");
        var other=(PartRequest)MemberwiseClone();other.Mode=mode;return other;
    }
    internal static PartRequest FromFile(Singlight.Project song,string file){
        var book=PartBook.Read(song,file);var source=PartAudio.Load(song,book,0,CancellationToken.None);
        return new PartRequest{Audio=source,Score=book.Active,Song=song,File=file,Plan=new PartPlan(book.Active,0,source.Shared,source)};
    }
    internal float[] Render(int key){
        float[] mixed;
        if(Mode==0){
            if(Plan==null)Plan=new PartPlan(Score,0,Audio.Shared,Audio);
            mixed=Audio.Render(Plan);
        }else if(Mode==4||Mode==5){
            mixed=Audio.Render(new PartPlan(Score,Mode,Audio.Shared,Audio));
        }else mixed=Audio.Reference(Mode);
        if(key==0)return mixed;
        return Shift(mixed,key);
    }
    internal static float[] Shift(float[] mixed,int key){
        if(key==0)return mixed;
        // Shift a completed stereo mix in one pass, keeping vocal attacks aligned.
        string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".wav");
        try{
            VoiceRoom.Audio.Save(temp,mixed,2);
            var data=VoiceRoom.Audio.Decode(temp,true,false,0,0,key);
            if(data.Length!=mixed.Length)Array.Resize(ref data,mixed.Length);
            return data;
        }finally{if(System.IO.File.Exists(temp))System.IO.File.Delete(temp);}
    }
 }
 internal partial class Studio {
    PartRequest recordParts;LyricStage recordDisplay;
    LiveLyricsPane livePane;
    bool OnLive{get{return pages.SelectedIndex==2;}}
    string pendingSong;
    bool sendingParts;
    WindowState beforeFull;
    void ExpandParts(bool full){
        Get<Border>("TopBar").Visibility=Get<DockPanel>("TitleBar").Visibility=full?Visibility.Collapsed:Visibility.Visible;
        if(full){beforeFull=Win.WindowState;Win.WindowState=WindowState.Maximized;}
        else Win.WindowState=beforeFull;
        LayoutWorkspace();
    }
    internal void ShowPlayerOnStart(){
        Win.Loaded+=delegate{
            Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                if(!Locked&&pages.SelectedIndex==0&&maker.Song==null&&!maker.Busy&&(Preferences.Data.RecentVideos??new string[0]).Any(File.Exists))OpenParts(null);
            }));
        };
    }
    internal void OpenParts(string explicitFile){
        if(Locked||ToolsOpen||!Win.IsEnabled)return;
        pendingSong=explicitFile;
        if(OnLive)ActivateParts(false);
        else pages.SelectedIndex=2;
    }
    void ActivateParts(bool fromRecord){
        if(livePane==null){
            livePane=new LiveLyricsPane(Win,SendParts,ExpandParts,RecordFromEditor);
            RememberVolume((Slider)livePane.View.FindName("Volume"),Preferences.Data.LiveVolume,v=>Preferences.Data.LiveVolume=v);
            livePane.TakeForSong=()=>Have&&result!=null&&result.Mix!=null&&recordParts!=null&&
                SongKey.SameFile(recordParts.File,livePane.CurrentFile)?result:null;
            livePane.TakeCue=()=>takeStart/(double)Audio.Rate;
            livePane.PrepareReview=PrepareLiveReview;
            Get<ContentControl>("LivePane").Content=livePane.View;
        }
        var p=fromRecord?songProject:maker.Song;
        string file=pendingSong;pendingSong=null;
        if(file==null&&p!=null)file=p.PathFor("Song.singlight");
        var paths=new List<string>();
        if(file!=null)paths.Add(file);
        paths.AddRange(Preferences.Data.RecentVideos??new string[0]);
        if(livePane.CurrentFile==null)foreach(var entry in Existing(paths.ToArray(),true,Preferences.Data.Destination))paths.Add(entry.FileName);
        livePane.Enter(paths,file,maker.OnlineParts);
    }
    bool CanUseVideoRecording(){
        if(!Have||!HasTrack||Locked||ToolsOpen||stage!=null||recordParts==null||songProject==null)return false;
        return SongKey.SameFile(recordParts.File,songProject.PathFor("Song.singlight"))&&
            (dirty||result!=null&&result.Mix!=null);
    }
    async Task<Result> VideoRecording(){
        if(!CanUseVideoRecording())return null;
        if(dirty){
            try{await Render();}
            finally{busy=false;Refresh();}
        }
        return !dirty&&CanUseVideoRecording()?result:null;
    }
    bool remixingLive;
    async Task<bool> PrepareLiveReview(int mode,int revision){
        if(!OnLive||Locked||ToolsOpen||livePane.TakeForSong()==null)return false;
        if(recordParts.Mode==mode&&(recordParts.Revision==revision||mode!=0&&!Preferences.Data.MuteBetweenLyrics)){
            if(dirty)await UpdateBackingMix();
            return !dirty&&OnLive&&livePane.TakeForSong()!=null;
        }
        var request=livePane.Request(null,true);
        if(request==null)return false;
        // Use the same backing and mastering path as Record, keeping the
        // original microphone samples, trim, key and song start offset.
        remixingLive=true;
        try{
            await LoadTrack(backingPath,request.Song,false,sessionKey,false,request);
            if(recordParts!=request||!OnLive||!Have||Locked)return false;
            if(dirty)await UpdateBackingMix();
            return recordParts==request&&OnLive&&!dirty&&livePane.TakeForSong()!=null;
        }finally{remixingLive=false;Refresh();}
    }
    async void SendParts(PartRequest request){
        try{
            if(request==null||Locked||ToolsOpen)return;
            bool same=HasTrack&&songProject!=null&&SongKey.SameFile(request.File,songProject.PathFor("Song.singlight"));
            sendingParts=true;
            try{pages.SelectedIndex=1;}finally{sendingParts=false;}
            await LoadTrack(request.Song.PathFor("Instrumental.mp3"),request.Song,!same,same?sessionKey:0,false,request);
        }catch(Exception ex){Alert(ex);}
    }
    async void BringPartsToRecord(){
        if(sendingParts||livePane==null||Locked||Have)return;
        var pending=livePane.Ready;var prior=back;
        await pending;
        if(pending!=livePane.Ready||back!=prior||trackPreview!=null||stage!=null&&stage.Previewing)return;
        if(!OnRecord||Have||Locked||sendingParts||Win==null||!Win.IsLoaded)return;
        var request=livePane.Request(recordParts,false);
        if(request!=null)SendParts(request);
    }
    void SetLiveMode(int selectedMode){
        versionChange=true;
        try{
            var mode=Pick("BackingMode");
            mode.ItemsSource=PartRequest.LiveModes;mode.SelectedIndex=selectedMode;mode.Visibility=Visibility.Visible;
        }finally{versionChange=false;}
    }
    void InitRecordSize(){
        Btn("RecordSmaller").Click+=delegate{SetRecordSize(Preferences.Data.RecordLyricPercent-10,true);};
        Btn("RecordLarger").Click+=delegate{SetRecordSize(Preferences.Data.RecordLyricPercent+10,true);};
        SetRecordSize(Preferences.Data.RecordLyricPercent,false);
    }
    void SetRecordSize(int size,bool save){
        size=LyricStage.SizeButtons(Btn("RecordSmaller"),Btn("RecordLarger"),size);
        Preferences.Data.RecordLyricPercent=size;
        if(recordDisplay!=null)recordDisplay.SetScale(size);
        if(save&&!Preferences.Save())Say("Could not save the recording lyric size. It will last for this session.");
    }
    void UseParts(PartRequest r,int key){
        recordParts=r;recordDisplay=new LyricStage();
        recordDisplay.Artwork(r.Song);
        recordDisplay.SetScale(Preferences.Data.RecordLyricPercent);recordDisplay.Reset(r.Score,r.Mode);recordDisplay.Paint(0);
        var dock=Get<ContentControl>("VideoDock");dock.Content=recordDisplay;dock.Visibility=Visibility.Visible;
        Get<Border>("AudioInsights").Visibility=Visibility.Collapsed;
        var card=Get<Border>("TimelineCard");card.Height=124;card.Margin=new Thickness(0,6,0,0);
        backName=r.Song.Title+"   /   "+r.Score.Title;
        originalGuide=r.Song.Guide();
        // Projects made for video include a three-second countdown. Live
        // playback starts at sample zero, so align only padded pitch guides.
        if(originalGuide!=null&&Math.Abs(originalGuide.Length-r.Song.Duration*50-150)<2&&
           originalGuide.Take(150).All(n=>n==0))originalGuide=originalGuide.Skip(150).ToArray();
        guide=SongKey.Guide(originalGuide,key);UpdateKeyHint();
        stripped=null;
        SetLiveMode(r.Mode);
        Say("Preview the selected mix or press Record to start the song and microphone together.");
    }
    void ClearParts(){
        StopTrackPreview(true);PrepareFileModes(null,0);
        if(recordDisplay==null)return;
        var dock=Get<ContentControl>("VideoDock");dock.Content=null;dock.Visibility=Visibility.Collapsed;
        Get<Border>("AudioInsights").Visibility=Visibility.Visible;
        var card=Get<Border>("TimelineCard");card.Height=Slide("TimelineSize").Value;card.Margin=new Thickness(0);
        recordDisplay=null;recordParts=null;
    }
 }
}
