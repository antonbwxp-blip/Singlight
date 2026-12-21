using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Project=Singlight.Project;

namespace VoiceRoom {
 internal sealed partial class LiveLyricsPane {
    internal readonly Window Win;
    internal readonly Grid View;
    readonly Action<PartRequest> transfer;
    readonly Action<bool> expand;
    bool shown;
    int revision;
    internal Task Ready=Task.FromResult(0);
    readonly LyricStage stage=new LyricStage{LiveControls=true};
    readonly List<string> files=new List<string>(),titles=new List<string>();
    readonly List<Border> chips=new List<Border>();
    readonly List<Arrangement> undo=new List<Arrangement>(),redo=new List<Arrangement>();
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
    readonly DispatcherTimer saveLater=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(450)};
    bool online;
    readonly Brush selected=StudioColors.Get("AccentWash"),playing=StudioColors.Get("Control"),subtle=StudioColors.Get("Subtle");
    Project project;
    PartBook book;
    Arrangement A{get{return book.Active;}}
    internal PartAudio audio;
    PartPipe pipe;Device speaker;
    internal bool IsPlaying{get{return speaker!=null;}}
    internal string CurrentFile{get{return index>=0?files[index]:null;}}
    bool updating,dirty,ended,full,dragging,scrub,scrubPlay,loading;
    int anchor,tip,current=-1,index=-1;
    int L{get{return Math.Min(anchor,tip);}}int R{get{return Math.Max(anchor,tip);}}
    double now,from;
    CancellationTokenSource load,lookup;
    T UI<T>(string id) where T:FrameworkElement{return (T)View.FindName(id);}
    Button B(string id){return UI<Button>(id);}
    ComboBox Pick(string id){return UI<ComboBox>(id);}
    Slider Slide(string id){return UI<Slider>(id);}
    void Info(string id,string text){var t=UI<TextBlock>(id);t.Text=text;t.ToolTip=text;}
    void Status(string text){Info("Status",text);}
    static string Clock(double time){return String.Format("{0}:{1:00}",(int)time/60,(int)time%60);}
    static string Fine(double time){return String.Format("{0}:{1:00.00}",(int)time/60,time%60);}
    void ActionOn(string name,Action action){
        B(name).Click+=delegate{try{action();}catch(Exception e){Status(e.Message);}};
    }
    internal LiveLyricsPane(Window owner,Action<PartRequest> send,Action<bool> makeFull,Action record){
        Win=owner;transfer=send;expand=makeFull;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Parts.xaml"))View=(Grid)XamlReader.Load(stream);
        View.SizeChanged+=delegate{Resize();};
        timer.Tick+=delegate{PlaybackTick();};saveLater.Tick+=delegate{saveLater.Stop();Save();};
        Pick("Songs").ItemsSource=titles;
        Pick("Songs").SelectionChanged+=delegate{if(!updating&&Pick("Songs").SelectedIndex>=0)SelectSong(Pick("Songs").SelectedIndex);};
        Pick("Mode").ItemsSource=PartRequest.EditorModes.Select(m=>PartRequest.LiveModes[m]).ToArray();
        Pick("Mode").ToolTip="Choose the backing track for playback, recording and your mix. My arrangement follows your singer choices.";
        Pick("Mode").SelectedIndex=0;
        Pick("Mode").SelectionChanged+=delegate{if(!updating&&book!=null){Plan();Paint();}};
        ActionOn("Undo",()=>History(undo,redo));ActionOn("Redo",()=>History(redo,undo));
        ActionOn("Recognize",Recognize);
        InitDrag();
        var editorScroll=UI<ScrollViewer>("Scroll");
        editorScroll.PreviewMouseDown+=delegate{StopFollowing();};
        editorScroll.PreviewMouseWheel+=delegate{StopFollowing();};
        editorScroll.Unloaded+=delegate{StopFollowing();};
        InitEditor(record);
        ActionOn("Me",()=>Assign(PartRole.Me));
        ActionOn("CheckCredits",()=>{
            if(lookup!=null){lookup.Cancel();lookup=null;State();Status("Online lookup canceled.");}
            else Search(true);
        });
        ActionOn("Backing",()=>Assign(PartRole.Backing));
        ActionOn("Swap",()=>{
            bool range=(Keyboard.Modifiers&ModifierKeys.Shift)!=0;
            CrashReports.Note(CrashReports.Step.Swap,range?R-L+1:A.Words.Length);
            Remember();A.Swap(range?L:0,range?R:A.Words.Length-1);Custom();
            RefreshRoles(range?"Singers swapped for the selection.":"Singers swapped for the whole song.",range?L:0,range?R:A.Words.Length-1);
        });
        ActionOn("Play",()=>{if(reviewing){Pause();reviewing=false;Seek(now,true);}else Toggle();});ActionOn("First",()=>Seek(Math.Max(0,A.Words[0].Start-1.5),true));
        ActionOn("Start",()=>Seek(0,speaker!=null));ActionOn("Expand",Expand);
        ActionOn("Style",Appearance);ActionOn("RecordMix",Transfer);
        Slide("Volume").ValueChanged+=delegate{if(speaker!=null)speaker.Volume=Gain;};
        var timeline=Slide("Timeline");
        timeline.PreviewMouseLeftButtonDown+=(s,e)=>{if(audio==null)return;scrub=true;scrubPlay=speaker!=null;Pause();};
        timeline.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent,new MouseButtonEventHandler((s,e)=>EndSeek()),true);
        timeline.LostMouseCapture+=delegate{if(scrub)Win.Dispatcher.BeginInvoke(new Action(EndSeek));};
        timeline.ValueChanged+=delegate{
            if(!updating&&book!=null){if(scrub){now=timeline.Value;Paint();}else Seek(timeline.Value,speaker!=null);}
        };
        Win.PreviewKeyDown+=Keys;
        Win.Deactivated+=delegate{EndDrag();};
        State();
    }
    internal void Enter(IEnumerable<string> paths,string preferred,bool useWeb){
        online=useWeb;shown=true;State();CrashReports.Mark(Activity.LiveLyrics);
        int count=files.Count;
        foreach(var path in paths)AddSong(path);
        if(files.Count!=count)Pick("Songs").Items.Refresh();
        int desired=preferred==null?-1:files.FindIndex(f=>SongKey.SameFile(f,preferred));
        if(desired<0&&index<0&&files.Count>0)desired=0;
        if(desired>=0&&desired!=index)Pick("Songs").SelectedIndex=desired;
        else if(index<0){State();Status("Press Ctrl+O to open a project, or make a song in Create karaoke.");}
        else if(audio==null&&book!=null&&load==null)ReloadAudio();
        Resize();
    }
    async void ReloadAudio(){Ready=LoadAudio();await Ready;}
    internal void Leave(){
        EndDrag();StopRecognition();if(lookup!=null){lookup.Cancel();lookup=null;}shown=false;scrub=scrubPlay=false;Pause();reviewing=false;B("PreviewTake").Content="Preview take";timer.Stop();Save();
        if(full)Expand();
    }
    internal void ThemeChanged(){
        if(book==null)return;
        stage.ThemeChanged();Paint();
    }
    internal bool Close(){
        if(!Save()&&MessageBox.Show(Win,"Close without saving recent changes?","Live lyrics",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return false;
        ended=true;EndDrag();Cancel();Pause();timer.Stop();saveLater.Stop();Win.PreviewKeyDown-=Keys;return true;
    }
    void Resize(){
        var grid=UI<Grid>("Layout");var fit=View;
        double width=Math.Max(1,fit.ActualWidth),height=Math.Max(1,fit.ActualHeight);
        if(width<100||height<100){width=Win.ActualWidth-16;height=Win.ActualHeight-40;}
        double factor=Math.Max(1,Math.Max(1080/width,753/height));
        grid.Width=Math.Max(1036,width*factor-36);grid.Height=Math.Max(729,height*factor-16);
        ApplyWidth();
    }
    void Keys(object sender,KeyEventArgs e){
        if(!shown||ended||e.Handled||e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase)return;
        if(!inTake&&Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.O){Open();e.Handled=true;return;}
        if(new[]{"Songs","Mode"}.Any(id=>Pick(id).IsDropDownOpen))return;
        if(e.Key==Key.Escape&&full||e.Key==Key.F11){Expand();e.Handled=true;return;}
        if(book==null||loading)return;
        bool ctrl=Keyboard.Modifiers==ModifierKeys.Control;
        if(ctrl&&e.Key==Key.R){
            if(!e.IsRepeat&&B("RecordHere").IsEnabled)recordAction();
        }
        else if(ctrl&&(e.Key==Key.OemPlus||e.Key==Key.Add))WordSize(wordSize+1,true);
        else if(ctrl&&(e.Key==Key.OemMinus||e.Key==Key.Subtract))WordSize(wordSize-1,true);
        else if(ctrl&&(e.Key==Key.D0||e.Key==Key.NumPad0))WordSize(17,true);
        else if(inTake)return;
        else if(ctrl&&e.Key==Key.Z)History(undo,redo);
        else if(ctrl&&e.Key==Key.Y)History(redo,undo);
        else if(ctrl&&e.Key==Key.A)Select(0,A.Words.Length-1);
        else if(ctrl&&e.Key==Key.S)Save();
        else if(e.Key==Key.Space){if(!e.IsRepeat)Toggle();}
        else if(e.Key==Key.F2&&L==R)Edit();
        else if(!ctrl&&(e.Key==Key.D1||e.Key==Key.NumPad1))Assign(PartRole.Me);
        else if(!ctrl&&(e.Key==Key.D2||e.Key==Key.NumPad2))Assign(PartRole.Backing);
        else if(!ctrl&&UI<StackPanel>("Rows").IsKeyboardFocusWithin&&(e.Key==Key.Return||e.Key==Key.Back)){
            if(!e.IsRepeat&&L>0&&A.Words[L].BreakBefore==(e.Key==Key.Back))ToggleParagraph();
        }
        else return;
        e.Handled=true;
    }
    void Expand(){
        full=!full;
        foreach(string n in new[]{"EditPanel","EditorGrip","Header","RecordMix"})UI<FrameworkElement>(n).Visibility=full?Visibility.Collapsed:Visibility.Visible;
        ApplyWidth();
        UI<Grid>("Body").RowDefinitions[0].Height=new GridLength(full?0:62);
        B("Expand").Content=full?"Exit full screen":"Full screen";
        expand(full);Resize();
        if(speaker==null&&!inTake)CrashReports.Mark(Activity.LiveLyrics,now,-1,0,full);
    }
    void State(){
        bool ready=book!=null&&!loading;
        UI<TextBlock>("Empty").Visibility=book==null?Visibility.Visible:Visibility.Collapsed;
        UI<Border>("EditPanel").IsEnabled=ready;
        UI<Grid>("Header").IsEnabled=!inTake;
        foreach(string name in new[]{"Style","PartsBar","Mode"})UI<FrameworkElement>(name).IsEnabled=ready&&!inTake;
        B("CheckCredits").IsEnabled=ready&&!inTake&&recognizing==null;
        B("CheckCredits").Content=lookup==null?"Check online lyrics":"Cancel lookup";
        UI<StackPanel>("Rows").IsHitTestVisible=!inTake;
        foreach(string name in new[]{"Play","Start","First","Timeline","RecordMix"})UI<FrameworkElement>(name).IsEnabled=ready&&audio!=null&&!inTake;
        B("Recognize").IsEnabled=ready&&audio!=null&&!inTake;
        B("Recognize").Content=recognizing==null?"Auto recognize":"Cancel";
        B("Recognize").ToolTip=recognizing!=null?"Stop analyzing this song.":ready&&A.Words.All(w=>w.Manual)?
            "Analyze the song by sound and review changes before replacing your manual choices.":
            "Use the sound of the voices to assign parts on this PC. Keeps your manual choices.";
        B("Undo").IsEnabled=undo.Count>0&&!inTake;B("Redo").IsEnabled=redo.Count>0&&!inTake;
        B("PreviewTake").Visibility=ready&&!inTake&&TakeForSong()!=null?Visibility.Visible:Visibility.Collapsed;
        B("RecordHere").IsEnabled=inTake?tracking:ready&&audio!=null;
    }
    void AddSong(string path,bool explicitOpen=false){
        if(!File.Exists(path)||files.Any(f=>SongKey.SameFile(f,path)))return;
        try{
            if(new FileInfo(path).Length>32000000)return;
            var p=Project.Open(path);if(p.VideoOnly&&!explicitOpen)return;
            files.Add(path);titles.Add(p.Title+"   /   "+p.Artist);
        }catch(Exception){}
    }
    void Open(){
        var d=new OpenFileDialog{Title="Open a song in Live lyrics",Filter="Singlight project|*.singlight",InitialDirectory=Preferences.Data.Destination??""};
        if(d.ShowDialog(Win)!=true)return;
        AddSong(d.FileName,true);int id=files.FindIndex(f=>SongKey.SameFile(f,d.FileName));
        if(id<0){Status("Choose a Singlight project with an instrumental MP3.");return;}
        Pick("Songs").Items.Refresh();Pick("Songs").SelectedIndex=id;
    }
    void Cancel(){
        EndDrag();StopRecognition();
        if(lookup!=null){lookup.Cancel();lookup=null;}
        if(load!=null){load.Cancel();load=null;}
    }
    async void SelectSong(int id){
        if(id==index)return;
        if(!Save()){updating=true;Pick("Songs").SelectedIndex=index;updating=false;return;}
        Pause();reviewing=false;B("PreviewTake").Content="Preview take";Cancel();revision++;now=0;index=id;audio=null;book=null;dirty=false;Info("Saved","");
        undo.Clear();redo.Clear();loading=true;State();
        UI<StackPanel>("Rows").Children.Clear();UI<ContentControl>("Display").Content=null;
        try{
            creditMessage=false;var p=Project.Open(files[id]);project=p;
            book=PartBook.Read(project,files[id]);
            stage.Artwork(p);
            UI<ContentControl>("Display").Content=stage;
            updating=true;Slide("Timeline").Maximum=p.Duration;Slide("Timeline").Value=0;updating=false;
            Info("Length",Clock(p.Duration));ResetArrangement();
            loading=false;State();Status("Preparing synchronized audio on this computer...");
            if(online&&!book.LoadedFromDisk&&!book.LookedUp&&A.Words.Any(w=>!w.Manual)&&A.Words.All(w=>w.Voice==null))Search();
            if(!book.LoadedFromDisk&&A.Words.Any(w=>w.Voice!=null||w.BreakBefore))Change();
            Ready=LoadAudio();await Ready;
        }catch(Exception e){loading=false;Status(e.Message);State();}
    }
    async Task LoadAudio(){
        if(load!=null)load.Cancel();
        var job=load=new CancellationTokenSource();var p=project;var local=book;
        Pause();audio=null;State();
        if(shown)CrashReports.Mark(Activity.LoadingSong);
        try{
            var ready=await Task.Run(()=>PartAudio.Load(p,local,0,job.Token));
            if(ended||job!=load)return;
            audio=ready;
            if(lookup==null&&!creditMessage)Status("Click a word to jump there. Drag to select words. Double-click to edit.");
        }catch(Exception e){if(job==load)Status(e.Message);}
        finally{if(job==load){load=null;State();if(shown)CrashReports.Mark(Activity.LiveLyrics);}job.Dispose();}
    }
    void ResetArrangement(){
        undo.Clear();redo.Clear();anchor=tip=0;
        updating=true;
        Pick("Mode").SelectedIndex=0;updating=false;
        RefreshParts();State();Plan();
    }
    void RefreshParts(){
        updating=true;
        try{
            BuildRows();stage.Reset(A);Paint();
        }finally{updating=false;}
    }
    bool creditMessage;
    internal Func<Project,CancellationToken,string[]> ReadCredits;
    internal Func<Project,CancellationToken,Action<string,string>,string[]> ReadSheets=Singlight.Lyrics.CheckSheets;
    async void Search(bool deep=false){
        if(book==null||lookup!=null||inTake||recognizing!=null)return;
        var job=lookup=new CancellationTokenSource();job.CancelAfter(24000);
        var p=project;var target=A;string[] words=target.Words.Select(w=>w.Text).ToArray();
        State();Status(deep?"Checking words, paragraphs, singers and chorus timing...":"Checking online lyrics for paragraphs and singer credits...");
        try{
            var revised=(string[])words.Clone();
            var baseline=deep?Arrangement.Create(p):null;
            var protect=deep?SingerCredits.Protected(target,baseline):null;
            var timed=deep?target.Copy():null;var track=audio;
            int repaired=0;
            int[] paragraphs=null;
            var report=await Task.Run(()=>{
                var data=new SingerCredits.Evidence();
                string[] sheets;
                if(deep)repaired=ChorusTiming.Repair(timed,baseline,track,job.Token);
                try{sheets=ReadCredits!=null?ReadCredits(p,job.Token):deep?ReadSheets(p,job.Token,data.Add):Singlight.Lyrics.CreditSheets(p,job.Token);}
                catch(Exception ex){
                    job.Token.ThrowIfCancellationRequested();
                    if(repaired==0||!(ex is OperationCanceledException||ex is System.Net.WebException||ex is IOException))throw;
                    sheets=new string[0];
                }
                var check=deep?data.Compare(revised,protect,job.Token):new SingerCredits.Review();
                job.Token.ThrowIfCancellationRequested();
                paragraphs=SingerCredits.Paragraphs(revised,sheets.Concat(data.Bodies),job.Token);
                check.Credits=SingerCredits.Best(revised,sheets);
                return check;
            });
            var map=report.Credits;
            job.Token.ThrowIfCancellationRequested();
            if(ended||!shown||inTake||lookup!=job||book==null||target!=A)return;
            creditMessage=true;
            if(!words.SequenceEqual(A.Words.Select(w=>w.Text))){Status("Lyrics changed. Check online lyrics again to match the new words.");return;}
            var copy=A.Copy();
            if(map!=null)copy.Credits(map);
            int added=copy.AddParagraphs(paragraphs);
            for(int i=0;i<words.Length;i++){
                var word=copy.Words[i];
                word.Text=revised[i];
                if(repaired>0){
                    word.Start=timed.Words[i].Start;word.End=timed.Words[i].End;
                    word.Estimate=timed.Words[i].Estimate;
                }
            }
            int changes=copy.Words.Where((w,i)=>w.Role!=A.Words[i].Role).Count();
            if(added>0||repaired>0||report.Changed!=0||changes!=0||(map!=null&&!book.LookedUp)||copy.Words.Where((w,i)=>w.Voice!=A.Words[i].Voice||w.Section!=A.Words[i].Section).Any()){
                Remember();book.Active=copy;if(map!=null)book.LookedUp=true;RefreshParts();Change(true);
            }
            if(!dirty)Status((added>0?added+(added==1?" paragraph break added. ":" paragraph breaks added. "):"")+(repaired>0?"Repaired timing on "+repaired+" lines from repeated vocals. Undo to revert. ":"")+(deep?report.Summary()+" ":"")+(map==null?"No matching singer credits.":map.Named+" words with credits. "+changes+" assignments changed."));
        }catch(OperationCanceledException){if(job==lookup)Status("Online lookup timed out. Your choices are unchanged.");}
        catch(Exception){if(job==lookup)Status("Couldn't check online lyrics. Your choices are unchanged.");}
        finally{if(lookup==job){lookup=null;State();}job.Dispose();}
    }
    void Remember(){undo.Add(A.Copy());if(undo.Count>50)undo.RemoveAt(0);redo.Clear();State();}
    void History(List<Arrangement> source,List<Arrangement> dest){
        if(source.Count==0)return;
        dest.Add(A);book.Active=source.Last();source.RemoveAt(source.Count-1);
        anchor=Math.Min(anchor,A.Words.Length-1);tip=Math.Min(tip,A.Words.Length-1);
        Custom();RefreshParts();Change(true);State();
    }
    void Custom(){Pick("Mode").SelectedIndex=0;}
    void Change(bool immediate=false){
        if(recognizing!=null){StopRecognition();State();}
        dirty=true;Info("Saved","Saving...");saveLater.Stop();Plan();
        if(immediate)Save();else saveLater.Start();
    }
    bool Save(){
        if(!dirty||book==null)return true;
        int before=Environment.TickCount;
        CrashReports.Note(CrashReports.Step.SaveStart);
        try{book.Save();CrashReports.Note(CrashReports.Step.SaveDone,unchecked(Environment.TickCount-before));dirty=false;saveLater.Stop();Info("Saved","Saved");return true;}
        catch(Exception e){CrashReports.Note(CrashReports.Step.SaveFailed,unchecked(Environment.TickCount-before));CrashReports.Log("Arrangement save failed",e);Info("Saved","Unsaved. Press Ctrl+S to retry.");Status(e.Message);return false;}
    }

    void BuildRows(){
        StopFollowing();EndDrag();
        var editorFace=LyricStage.Face(A.Font);
        var stack=UI<StackPanel>("Rows");stack.Children.Clear();chips.Clear();current=-1;
        int count=0;string last=null;
        foreach(var line in A.Rows()){
            int first=count,end=count+line.Count()-1;var start=line.First();
            string credit=String.Join(" / ",line.Select(w=>w.Label()).Distinct());
            string header=String.IsNullOrWhiteSpace(start.Section)?credit:start.Section+"   ·   "+credit;
            if(start.BreakBefore){
                stack.Children.Add(new Border{Background=StudioColors.Get("Line"),Height=1,Margin=new Thickness(6,15,12,3)});
            }
            if(header!=last||start.BreakBefore){
                var group=new TextBlock{Text=header,FontSize=13,FontWeight=FontWeights.SemiBold,Foreground=subtle,Margin=new Thickness(6,10,6,4),Cursor=Cursors.Hand,
                    ToolTip="Select this section"};
                group.Tag=new WordTarget(first,end,true);
                stack.Children.Add(group);last=header;
            }
            var row=new DockPanel{Margin=new Thickness(0,2,5,2)};
            var time=new TextBlock{Width=54,FontSize=12,Foreground=subtle,Text=Clock(start.Start),Cursor=Cursors.Hand,Margin=new Thickness(5,8,0,0),ToolTip="Select and play this line. Shift-click to extend."};
            time.Tag=new WordTarget(first,end,false);
            row.Children.Add(time);
            var wrap=new WrapPanel{FlowDirection=LyricStage.Flow(start.Text)};
            foreach(var w in line){
                int id=count++;
                var chip=new Border{Child=new TextBlock{Text=w.Text,FontFamily=editorFace,FontWeight=FontWeight.FromOpenTypeWeight(350),FontSize=wordSize,Foreground=LyricStage.ColorsByRole[(int)w.Role]},
                    Margin=new Thickness(0,1,1,1),Padding=new Thickness(4,3,4,4),Cursor=Cursors.Hand,CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(0,0,0,2),
                    ToolTip=w.Label()+"   /   "+RoleName(w.Role)+"    "+Fine(w.Start)+" to "+Fine(w.End)+(w.Estimate?"   ·   Estimated timing":"")};
                chip.Tag=id;
                chips.Add(chip);wrap.Children.Add(chip);
            }
            row.Children.Add(wrap);stack.Children.Add(row);
        }
        Select(anchor,tip);
    }
    void PaintChip(int i){
        if(i<0||i>=chips.Count||book==null||i>=A.Words.Length)return;
        chips[i].Background=L<=i&&i<=R?selected:i==current?playing:Brushes.Transparent;
        chips[i].BorderBrush=i==current?LyricStage.ColorsByRole[(int)A.Words[i].Role]:Brushes.Transparent;
    }
    void Select(int a,int b){
        int x=L,y=R;anchor=a;tip=b;
        for(int i=Math.Min(x,L);i<=Math.Max(y,R);i++)PaintChip(i);
    }
    void ToggleParagraph(){
        if(book==null||inTake||L<=0||L>=A.Words.Length)return;
        int first=L;
        Remember();
        var word=A.Words[first];word.BreakBefore=!word.BreakBefore;word.BreakEdited=true;
        RefreshParts();Change(true);
        UI<StackPanel>("Rows").Focus();
        Reveal(first);
        Status(word.BreakBefore?"Paragraph added. Word timing is unchanged.":"Paragraph break removed.");
    }
    static string RoleName(PartRole role){return Arrangement.RoleFor(role)==PartRole.Me?"Me":"Second singer";}
    void Assign(PartRole role){
        CrashReports.Note(role==PartRole.Me?CrashReports.Step.AssignMe:CrashReports.Step.AssignSecond,R-L+1);
        Remember();int n=A.Assign(L,R,role);Custom();
        RefreshRoles(n+(n==1?" word":" words")+" assigned to "+RoleName(role)+".",L,R);
    }
    void RefreshRoles(string message,int first,int last){
        Change(true);
        for(int i=first;i<=last;i++){
            ((TextBlock)chips[i].Child).Foreground=LyricStage.ColorsByRole[(int)A.Words[i].Role];
            var w=A.Words[i];chips[i].ToolTip=w.Label()+"   /   "+RoleName(w.Role)+"    "+Fine(w.Start)+" to "+Fine(w.End);PaintChip(i);
        }
        try{stage.Reset(A);Paint();}
        catch(Exception e){PlaybackFault(e);return;}
        if(!dirty)Status(message);
    }
    float Gain{get{return (float)(Slide("Volume").Value*.01);}}
    int EditorMode{get{return Math.Max(0,Pick("Mode").SelectedIndex);}}
    PartPlan NewPlan(){
        return new PartPlan(A,EditorMode,audio!=null&&audio.Shared,audio);
    }
    bool planning,planPending;
    void Plan(){
        revision++;
        if(pipe==null||audio==null)return;
        planPending=true;
        if(!planning)UpdatePlayback();
    }
    // Serialize requests and skip superseded edits. The audio callback keeps
    // rendering the previous immutable plan until a complete replacement exists.
    async void UpdatePlayback(){
        planning=true;
        try{
            while(planPending&&pipe!=null&&audio!=null&&!ended){
                planPending=false;
                var target=pipe;var source=audio;int version=revision;
                var snapshot=A.Copy();int mode=EditorMode;
                try{
                    int before=Environment.TickCount;
                    CrashReports.Note(CrashReports.Step.PlanStarted);
                    var next=await Task.Run(()=>new PartPlan(snapshot,mode,source.Shared,source));
                    bool fresh=!ended&&target==pipe&&source==audio&&version==revision;
                    if(fresh)target.Plan=next;
                    CrashReports.Note(fresh?CrashReports.Step.PlanReady:CrashReports.Step.PlanSkipped,unchecked(Environment.TickCount-before));
                }catch(Exception error){
                    if(!ended&&target==pipe&&source==audio&&version==revision)PlaybackFault(error);
                }
            }
        }finally{planning=false;}
    }
    internal Func<Result> TakeForSong=()=>null;
    internal Func<double> TakeCue=()=>0;
    bool reviewing;
    double playbackOffset;
    void PreviewTake(){
        var take=TakeForSong();
        if(take==null||inTake)return;
        if(reviewing&&speaker!=null){Pause();return;}
        bool resume=reviewing;Pause();reviewing=true;
        Seek(resume?now:TakeCue(),true);
    }
    void Toggle(){if(speaker==null)Seek(now>=project.Duration-.01?0:now,true);else Pause();}
    void EndSeek(){if(!scrub)return;scrub=false;Seek(Slide("Timeline").Value,scrubPlay);}
    void Seek(double time,bool play){
        if(book==null)return;
        var target=Math.Max(0,Math.Min(project.Duration,time));
        if(play){Play(target);return;}
        Pause();now=target;
        try{RestoreStage();Paint();}
        catch(Exception ex){PlaybackFault(ex);}
    }
    void Pause(){
        StopFollowing();stage.StopMotion();
        var output=speaker;speaker=null;pipe=null;planPending=false;
        if(!dragging)timer.Stop();
        if(output!=null){CrashReports.Note(CrashReports.Step.Pause);now=output.Seconds+playbackOffset;output.Dispose();}
        B("Play").Content="Play";B("PreviewTake").Content=reviewing?"Resume take":"Preview take";
        if(shown&&!inTake)CrashReports.Mark(Activity.LiveLyrics,now,-1,0,full);
    }
    void Play(double start){
        if(audio==null||!shown)return;Pause();
        try{
            CrashReports.Note(CrashReports.Step.Play);
            now=from=start;
            RestoreStage();
            CrashReports.Mark(Activity.PlayingLyrics,start,A.At(start),A.Words.Length,full);
            playbackOffset=0;
            var take=reviewing?TakeForSong():null;
            if(take!=null){
                playbackOffset=take.MixFrom/(double)Audio.Rate;
                if(start>=playbackOffset+take.Mix.Length/(2.0*Audio.Rate)-.01)start=TakeCue();
                now=from=Math.Max(start,playbackOffset);
                speaker=Device.Playback(take.Mix,2,now-playbackOffset,Gain,null,null,true);
                speaker.Start();timer.Start();B("PreviewTake").Content="Pause take";Paint();return;
            }
            reviewing=false;B("PreviewTake").Content="Preview take";
            pipe=new PartPipe(audio,NewPlan(),audio.Frames);
            speaker=Device.Playback(audio.Music,2,start,Gain,null,pipe,true);speaker.Start();timer.Start();B("Play").Content="Pause";Paint();
        }catch(Exception e){PlaybackFault(e);}
    }
    void Paint(Device playback=null){
        if(book==null)return;
        bool old=updating;updating=true;
        try{Slide("Timeline").Value=now;}finally{updating=old;}
        int idx=A.At(now);
        if(shown&&(speaker!=null||tracking))CrashReports.Mark(tracking?Activity.RecordingLyrics:Activity.PlayingLyrics,now,
            now<A.Words[idx].Start||now>=A.Words[idx].End?-1:idx,A.Words.Length,full);
        string clock=Clock(now);if(UI<TextBlock>("Now").Text!=clock)Info("Now",clock);
        stage.Paint(now,playback??speaker);
        if(A.Words[idx].Start>now||A.Words[idx].End<=now)idx=-1;
        if(current!=idx){
            int oldId=current;current=idx;PaintChip(oldId);PaintChip(current);
            if((speaker!=null||tracking)&&!full&&current>=0&&!dragging&&(tracking||!UI<ScrollViewer>("Scroll").IsMouseOver))Reveal(current,true);
        }
    }
    // Defer scrolling until WPF has measured the row. A queued request may
    // belong to a different song or a row replaced by a timing/paragraph edit.
    readonly System.Diagnostics.Stopwatch followClock=new System.Diagnostics.Stopwatch();
    ScrollViewer following;
    double followFrom,followTo;
    void StopFollowing(){
        if(following!=null)CompositionTarget.Rendering-=FollowFrame;
        following=null;followClock.Reset();
    }
    void FollowFrame(object sender,EventArgs e){
        var view=following;
        if(view==null||!shown||ended||full||dragging||!view.IsVisible||
           (speaker==null&&!tracking)||(!tracking&&view.IsMouseOver)){
            StopFollowing();return;
        }
        double t=LyricStage.Glide(followClock.Elapsed.TotalSeconds/.72);
        double offset=followFrom+(followTo-followFrom)*t;
        if(t>=1)StopFollowing();
        view.ScrollToVerticalOffset(offset);
    }
    void FollowRow(ScrollViewer view,double top,double height){
        double h=view.ViewportHeight;
        if(top>=0&&top<=.61*h&&top+height<=h)return;
        double target=Math.Min(view.ScrollableHeight,Math.Max(0,view.VerticalOffset+top-Math.Min(.56*h,Math.Max(0,h-height))));
        if(following==view&&Math.Abs(followTo-target)<1)return;
        StopFollowing();
        double delta=Math.Abs(view.VerticalOffset-target);
        if(delta<1)return;
        // A seek should show the chosen words immediately, without racing
        // through all intervening lyrics.
        if(top<0||top>=h||delta>.55*h){view.ScrollToVerticalOffset(target);return;}
        following=view;followFrom=view.VerticalOffset;followTo=target;
        followClock.Restart();CompositionTarget.Rendering+=FollowFrame;
    }
    void Reveal(int id,bool automatic=false){
        if(id<0||id>=chips.Count||!shown||full)return;
        var chip=chips[id];
        Win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
            if(!shown||ended||full||dragging||id>=chips.Count||chips[id]!=chip||!chip.IsLoaded||!chip.IsVisible)return;
            var scroll=UI<ScrollViewer>("Scroll");
            if(!scroll.IsAncestorOf(chip)||!chip.IsArrangeValid||scroll.ViewportHeight<=0)return;
            try{
                double top=chip.TranslatePoint(new Point(),scroll).Y;
                if(automatic){
                    if(current==id&&(speaker!=null||tracking)&&(tracking||!scroll.IsMouseOver))
                        FollowRow(scroll,top,chip.ActualHeight);
                    return;
                }
                StopFollowing();
                if(top<0||top+chip.ActualHeight>scroll.ViewportHeight)
                    scroll.ScrollToVerticalOffset(Math.Max(0,scroll.VerticalOffset+top-.29*scroll.ViewportHeight));
            }catch(InvalidOperationException ex){CrashReports.Log("Lyric scroll skipped",ex);}
        }));
    }
    bool redrawFailed;
    void RestoreStage(){
        if(!redrawFailed)return;
        stage.Reset(A);redrawFailed=false;
        int old=current;current=-1;PaintChip(old);
    }
    void PlaybackFault(Exception ex){
        if(ex is OutOfMemoryException||ex is AccessViolationException)throw ex;
        bool logged=CrashReports.Log("Live playback stopped",ex);
        redrawFailed=true;Pause();Save();
        Status("Playback paused at "+Clock(now)+". Press Play to retry."+(logged?" A local report is in Settings.":""));
    }
    void PlaybackTick(){
        if(!shown||ended||speaker==null)return;
        try{Tick();}
        catch(Exception ex){PlaybackFault(ex);}
    }
    void Tick(){
        if(speaker==null)return;
        if(speaker.Ended){
            string error=speaker.Error;Pause();
            if(error!=null){Save();Status("Playback paused. "+error+" Press Play to retry.");return;}
            now=0;
            reviewing=false;B("PreviewTake").Content="Preview take";
        }else now=speaker.Seconds+playbackOffset;
        Paint();
    }
    internal PartRequest Request(PartRequest current,bool force){
        if(audio==null||book==null||loading||!Save()||!File.Exists(CurrentFile))return null;
        if(!force&&current!=null&&current.Revision==revision&&SongKey.SameFile(current.File,CurrentFile))return null;
        return new PartRequest{Song=project,File=CurrentFile,Mode=PartRequest.EditorModes[EditorMode],Score=A.Copy(),Audio=audio,Revision=revision};
    }
    void Transfer(){
        var request=Request(null,true);
        if(request==null)return;
        Pause();transfer(request);
    }
 }
}
