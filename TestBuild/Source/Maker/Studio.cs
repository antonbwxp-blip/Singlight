using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Threading;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Singlight {
 public class Line {
  public double A,B;
  public string Text;
  public int Singer=1;
  public bool EstimatedMarks;
  public double[] Marks; // Word onsets, normalized within the line.
  public int[] UncertainWords;
  public double[] Releases; // Optional word ends in the same units, before rests.
  public string Check,Detected;
  public Line() {}
  public Line(double a,double b,string text) {A=a;B=b;Text=text;}
 }
 public class Project {
  public string Title,Artist,Original,Hash,Theme;
  // The source title identifies audio stems, song metadata and lyric lookups.
  public string ProjectName;
  internal string DisplayName{get{return String.IsNullOrWhiteSpace(ProjectName)?Title??"Untitled":ProjectName;}}
  internal static Project RenameProject(string file,string expected,string name){
   name=(name??"").Trim();
   if(name.Length>160||name.Any(Char.IsControl))throw new ArgumentException("Use a single line of up to 160 characters.");
   string raw=File.ReadAllText(file);
   var json=Studio.Json();
   var song=json.Deserialize<Project>(raw);
   if(song.DisplayName!=expected)throw new IOException("The project name changed. Reopen the menu and try again.");
   string alias=name.Length==0||name==song.Title?null:name;
   if(song.ProjectName==alias)return song;
   // Preserve unknown metadata and never re-save the audio, lyrics or a sibling version.
   var fields=json.Deserialize<Dictionary<string,object>>(raw);
   fields["ProjectName"]=alias;
   string saved=json.Serialize(fields);
   if(File.ReadAllText(file)!=raw)throw new IOException("The project changed. Please try again.");
   SafeFiles.Write(file,saved);
   song.ProjectName=alias;
   return song;
  }
  public List<Line> Draft;
  public string LyricSource;
  public string[] DetectedLanguages;
  public double[] ParagraphTimes;
  [ScriptIgnore] public string Reference;
  [ScriptIgnore] public List<Line> TimingPreview;
  [ScriptIgnore] public bool TranscriptPreview;
  [ScriptIgnore] public string WordAgreement;
  [ScriptIgnore] public string[] OnlineSheets;
  public bool VocalReview;
  public string VerificationIssue;
  [ScriptIgnore] public bool ReviewRequired{get{return Pending&&VocalReview;}}
  [ScriptIgnore] public bool PartialTranscript;
  [ScriptIgnore] public bool Pending{get{return Draft!=null&&Lines.Count==0;}}
  public double Duration;
  public int Height=1080,Transpose;
  public int DetectedKey=-1,OriginalKey=-1;
  public bool HarmonyBed,SkipHarmonies;
  // Absolute start/end pairs for vocals already mixed into a lead-only copy.
  public double[] BackingCues;
  [ScriptIgnore] public bool LeadLyricsOnly{get{return BackingCues!=null&&BackingCues.Length>=2;}}
  internal const string CleanBed="Clean instrumental.singlight.mp3";
  internal bool CanSwitchHarmonies{get{return !HarmonyBed||File.Exists(PathFor(CleanBed));}}
  internal void SetHarmonies(bool keep){
   var file=PathFor("Song.singlight");
   var fresh=Open(file);
   if(!keep&&!fresh.CanSwitchHarmonies)throw new IOException("This older conversion needs the original audio to remove harmonies. Convert it again with this option off.");
   fresh.SkipHarmonies=!keep;
   fresh.Original="";
   SafeFiles.Write(file,Studio.Json().Serialize(fresh));
   SkipHarmonies=!keep;
  }
  public double[] HarmonyStops;
  public bool StoredBacking,ExplicitVocalName,StoredOriginal;
  public List<Line> Lines=new List<Line>();
  [ScriptIgnore] public string Folder;
  public string AudioStem,Report;
  public bool NamedVideo,KeepVocals,Dual;
  public bool ACappella,VocalsOnly,LiveAudio,NoVideo,VideoOnly;
  public int FullCopy,VocalCopy;
  [ScriptIgnore] public bool Multiple{get{return Dual||ACappella&&!VocalsOnly;}}
  [ScriptIgnore] public string CompletedMessage{get{
   return Dual&&ACappella?"All three videos ready.":Multiple?"Both videos ready.":VocalsOnly?"A cappella video and MP3 ready.":"Video ready.";
  }}
  [ScriptIgnore] public string Suffix{get{return VocalsOnly?" - A Cappella":KeepVocals?" - With vocals":" - Karaoke";}}
  [ScriptIgnore] public int Versions{get{return NoVideo?0:(VocalsOnly?0:Dual?3:KeepVocals?2:1)|(ACappella?4:0);}}
  [ScriptIgnore] public bool HasVideos{get{
   return !NoVideo&&File.Exists(PathFor("Karaoke.mp4"))&&(!Dual||File.Exists(PathFor("WithVocals.mp4")))&&(!ACappella||File.Exists(PathFor("ACappella.mp4")));
  }}
  public int VocalMode;
  public bool EnhancedRemoval,UltraRemoval;
  public int VideoCopy,LyricsCopy;
  [ScriptIgnore] public int ProjectCopy;
  [ScriptIgnore] public string SavedNote{
   get{
    var output=new List<string>();
    if(ProjectCopy>1)output.Add(SafeFiles.Name("Song.singlight",ProjectCopy));
    if(LyricsCopy>1)output.Add(SafeFiles.Name("Lyrics.lrc",LyricsCopy));
    if(VideoCopy>1)output.Add(Path.GetFileName(PathFor("Karaoke.mp4")));
    if(FullCopy>1)output.Add(Path.GetFileName(PathFor("WithVocals.mp4")));
    if(VocalCopy>1)output.Add(Path.GetFileName(PathFor("ACappella.mp4")));
    return output.Count==0?"":"Saved separate copies. "+string.Join(", ",output);
   }
  }
  public string PitchGuide;
  public byte[] Guide(){
   if(String.IsNullOrEmpty(PitchGuide)||PitchGuide.Length>82000)return null;
   try{return Convert.FromBase64String(PitchGuide);}catch(FormatException){return null;}
  }
  Lazy<LocalUltra> localSource;
  internal LocalUltra LocalMusic{get{return localSource==null?null:localSource.Value;}}
  internal bool UsingUltra{get{return UltraRemoval||LocalMusic!=null&&File.Exists(LocalMusic.Bed);}}
  internal string ForListening(string name){
   if(SkipHarmonies&&HarmonyBed&&name==(KeepVocals?"Backing.singlight.mp3":"Instrumental.mp3")&&CanSwitchHarmonies)
    return PathFor(CleanBed);
   if(LocalMusic!=null&&File.Exists(LocalMusic.Bed)){
    if(name=="Instrumental.mp3")return LocalMusic.Bed;
    if(name=="Wave.dat"&&File.Exists(LocalMusic.Wave))return LocalMusic.Wave;
   }
   return PathFor(name);
  }
  [ScriptIgnore] internal string CustomCoverName{get{return SafeFiles.Name("Cover.Singlight.png",ProjectCopy);}}
  public string PathFor(string name){
   if(name=="Song.singlight")name=SafeFiles.Name(name,ProjectCopy);
   if(name=="Lyrics.lrc")name=SafeFiles.Name(name,LyricsCopy);
   if(name=="Instrumental.mp3"&&!String.IsNullOrEmpty(AudioStem))name=SongName.Clean(AudioStem)+".mp3";
   if(name=="ACappella.mp3")name=SongName.Clean(AudioStem??SongName.Stem(Artist,Title))+" - A Cappella.mp3";
   if(name=="ACappella.mp4"||name=="Karaoke.mp4"&&VocalsOnly)
       return Path.Combine(Folder,SafeFiles.Name(SongName.Stem(Artist,Title)+" - A Cappella.mp4",VocalsOnly?VideoCopy:VocalCopy));
   if(name=="WithVocals.mp4")name=SafeFiles.Name(SongName.Stem(Artist,Title)+" - With Vocals.mp4",FullCopy);
   if(name=="Karaoke.mp4"&&ExplicitVocalName&&KeepVocals)
       return Path.Combine(Folder,SafeFiles.Name(SongName.Stem(Artist,Title)+" - With Vocals.mp4",VideoCopy));
   if(name=="Karaoke.mp4"&&(NamedVideo||!String.IsNullOrEmpty(AudioStem)))name=SongName.Stem(Artist,Title)+(VideoCopy>1?" ("+VideoCopy+")":"")+".mp4";
   return Path.Combine(Folder,name);
  }
  public static Project Open(string file,bool allowVideoPair=false){
   var p=Studio.Json().Deserialize<Project>(SafeFiles.Retry("Opening project",file,()=>File.ReadAllText(file)));
   p.Folder=Path.GetDirectoryName(Path.GetFullPath(file));
   int.TryParse(Regex.Match(Path.GetFileName(file),@"(?i)^Song \((\d{1,3})\)\.singlight$").Groups[1].Value,out p.ProjectCopy);
   if((!File.Exists(p.PathFor("Instrumental.mp3"))&&!(allowVideoPair&&File.Exists(p.PathFor("Karaoke.mp4")))) || p.Duration<=0 || p.Duration>7200 || p.Lines==null)throw new Exception("Choose a Singlight project with its accompanying MP3.");
   p.Original=p.Dual||p.StoredOriginal?p.PathFor("Original.singlight.mp3"):""; // Never follow paths stored by an untrusted project.
   foreach(Line l in p.Lines)if(l.Singer<1||l.Singer>3)l.Singer=1;
   // Older live-only projects marked all three stems as video choices.
   if(p.LiveAudio&&!p.VideoOnly&&p.Dual&&p.ACappella&&!File.Exists(p.PathFor("Karaoke.mp4"))&&!p.OutputsSelected)p.NoVideo=true;
   p.localSource=new Lazy<LocalUltra>(()=>LocalUltra.Find(p));
   return p;
  }
  public bool OutputsSelected;
  public void Save(){
   VoiceRoom.SingerCredits.StoreParagraphs(this);
   var breaks=new HashSet<double>(ParagraphTimes??new double[0]);
   var b=new StringBuilder();
   for(int i=0;i<Lines.Count;i++){var l=Lines[i];
    if(i>0&&breaks.Contains(Math.Round(l.A,5)))b.AppendLine();
    b.AppendLine("["+Studio.Clock(l.A)+"]"+l.Text);
    if(l.B+.3<(i+1<Lines.Count?Lines[i+1].A:Duration))b.AppendLine("["+Studio.Clock(l.B)+"]");
   }
   if(!Pending)LyricsCopy=SafeFiles.SaveText(Folder,"Lyrics.lrc",LyricsCopy,b.ToString());
   string src=Original;Original="";
   try{ProjectCopy=SafeFiles.SaveText(Folder,"Song.singlight",ProjectCopy,Studio.Json().Serialize(this));}finally{Original=src;}
  }
 }
 // Snapshot the attachment when the user accepts it. A later file edit or
 // online lookup must never replace the words while separation runs.
 internal sealed class LyricInput {
  internal readonly string Text,FileName,Description;
  readonly string source;
  internal readonly bool Timed;
  readonly string[] rows;
  internal LyricInput(string text,string fileName,string origin=null){
   Text=(text??"").Replace("\r\n","\n").Replace('\r','\n').Trim();
   FileName=fileName;
   if(Text.Length==0)throw new InvalidDataException("Paste the words of your song first.");
   if(Text.Length>100000||Text.Contains('\0'))throw new InvalidDataException("Use a UTF-8 lyric sheet with up to 100,000 characters.");
   Timed=fileName!=null||Regex.IsMatch(Text,@"\[\d+:\d");
   if(Timed){
    var lines=Studio.ImportText(Text,7200);
    Studio.Check(new Project{Duration=7200,Lines=lines});
    rows=lines.Select(l=>l.Text).ToArray();
   }else{
    rows=Text.Split('\n').Select(s=>Regex.Replace(s.Trim(),@"\s+"," "))
        .Where(s=>s.Length>0&&!Regex.IsMatch(s,@"^\[[^]]+\]$")).ToArray();
    if(rows.Length==0||rows.Any(s=>!s.Any(Char.IsLetterOrDigit)))throw new InvalidDataException("Use one sung phrase per line. Leave blank lines between sections.");
    if(rows.Any(s=>s.Length>180))throw new InvalidDataException("Split long phrases into lines of 180 characters or fewer.");
   }
   if(rows.Length>1000)throw new InvalidDataException("Use up to 1,000 lyric lines for one song.");
   source=origin??(Timed?"Pasted LRC":"Pasted lyrics");
   Description=(fileName??source)+" · "+rows.Length+(rows.Length==1?" line":" lines");
  }
  internal void Apply(Project song,string scores,CancellationToken cancel){
   if(Timed){
    song.Lines=Studio.ImportText(Text,song.Duration);
    Studio.Check(song);
    song.LyricSource="Imported LRC";
    return;
   }
   var heard=song.Lines;
   var draft=new Project{Duration=song.Duration,Lines=heard};
   string words=String.Join("\n",rows);
   double support;
   var aligned=VocalAlignment.FollowText(song,words,scores,cancel,out support,supplied:true);
   if(aligned!=null&&support>=.38&&aligned.Select(l=>l.Text).SequenceEqual(rows))draft.Lines=aligned;
   else{
    // Use transcript words only as timing anchors. If matching fails,
    // estimate the line positions over the detected vocal span for review.
    try{Lyrics.Compare(draft,words,source,false,true);}
    catch(Exception e){if(e is OperationCanceledException||e is OutOfMemoryException)throw;draft.Lines=null;}
    if(draft.Lines==heard||draft.Lines==null||!draft.Lines.Select(l=>l.Text).SequenceEqual(rows)){
     double a=heard.Count>0?heard.First().A:0,b=heard.Count>0?heard.Last().B:song.Duration;
     if(b-a<rows.Length*.15){a=0;b=song.Duration;}
     if(b-a<rows.Length*.06)throw new InvalidDataException("Too many lyric lines for this recording.");
     double span=b-a-rows.Length*.06,total=rows.Sum(s=>s.Length);
     draft.Lines=new List<Line>();
     foreach(string row in rows){
      double end=a+.06+span*row.Length/total;
      draft.Lines.Add(new Line(a,end,row){Check="Review"});a=end;
     }
    }
   }
   Studio.Check(draft);
   song.Lines=draft.Lines;song.LyricSource=source;
   song.VocalReview=song.Lines.Any(l=>l.Check=="Review");
   song.Report=song.VocalReview?source+" timed. Review estimated lines in Live lyrics. ":"Matched "+(source=="Pasted lyrics"?"pasted lyrics":source)+" to the vocals. ";
  }
 }
 public class Studio {
  public static readonly CultureInfo CI=CultureInfo.InvariantCulture;
  public static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=32000000};}
  public static string Home=AppDomain.CurrentDomain.BaseDirectory;
  public static string Engine(string s){return Path.Combine(Home,"engine",s);}
  public static string Q(string s){return "\""+s.Replace("\"","")+"\"";}
  public static string F(double d){return d.ToString("0.###",CI);}
  public static string Clock(double t){long n=(long)Math.Round(t*100);return (n/6000).ToString("00")+":"+((n/100)%60).ToString("00")+"."+(n%100).ToString("00");}
  public static double Parse(string time){
   var p=time.Trim().Trim('[',']').Replace(',','.').Split(':');double d=0;
   if(p.Length>3)throw new Exception("Use minutes and seconds, for example 01:23.50.");
   foreach(var k in p)d=60*d+double.Parse(k,NumberStyles.AllowDecimalPoint,CI);
   if(double.IsInfinity(d)||double.IsNaN(d))throw new FormatException();return d;
  }
  public static void Commit(string src,string f){SafeFiles.Commit(src,f);}
  public static void Write(string f,string text){SafeFiles.Write(f,text);}
  public static string Hash(string f){using(var sha=System.Security.Cryptography.SHA256.Create())using(var s=File.OpenRead(f))return BitConverter.ToString(sha.ComputeHash(s)).Replace("-","");}
  // Accept only a complete, increasing sequence of enhanced LRC word tags.
  // A final tag without text is the release of the last note.
  static double[] WordTags(string raw,double start,int offset){
   var tags=Regex.Matches(raw,@"<(\d+:\d{1,2}[.,]\d+)>");
   if(tags.Count==0)return null;
   var times=new List<double>();
   if(raw.Substring(0,tags[0].Index).Trim().Length>0)times.Add(start);
   foreach(Match tag in tags){
    double t;
    try{t=Parse(tag.Groups[1].Value)-offset/1000.0;}catch(FormatException){return null;}catch(OverflowException){return null;}
    if(times.Count==0&&Math.Abs(t-start)<.025)t=start;
    if(times.Count>0&&t<=times.Last())return null;
    times.Add(t);
   }
   return times[0]==start?times.ToArray():null;
  }
  public static List<Line> Import(string path,double duration){
   return ImportText(File.ReadAllText(path),duration);
  }
  internal static List<Line> ImportText(string content,double duration){
   var result=new List<Line>();int offset=0;
   var tags=new Dictionary<Line,double[]>();
   var off=Regex.Match(content,@"(?i)\[offset:([+-]?\d+)\]");if(off.Success)int.TryParse(off.Groups[1].Value,out offset);
   foreach(string row in content.Split('\n')){
    var matches=Regex.Matches(row,@"\[(\d+:\d{1,2}(?:[.,]\d+)?)\]");
    if(matches.Count==0)continue;
    var end=matches[matches.Count-1];string raw=row.Substring(end.Index+end.Length);
    string txt=Regex.Replace(raw,@"<\d+:\d{1,2}[.,]\d+>","").Trim();
    foreach(Match m in matches){
     double t=Math.Max(0,Parse(m.Groups[1].Value)-offset/1000.0);
     if(t>=duration)continue;
     var line=new Line(t,0,txt);result.Add(line);
     if(matches.Count==1&&raw.Contains("<")){
      var times=WordTags(raw,t,offset);
      if(times!=null)tags[line]=times;
     }
    }
   }
   var a=result.OrderBy(x=>x.A).GroupBy(x=>Math.Round(x.A,2)).Select(g=>g.OrderByDescending(x=>x.Text.Length).First()).ToList();
   for(int i=0;i<a.Count;i++){
    var line=a[i];double stop=i+1<a.Count?a[i+1].A:duration;
    line.B=Math.Min(stop,line.A+Math.Max(5,Math.Min(11,line.Text.Length*.19)));
    double[] marks;
    if(!tags.TryGetValue(line,out marks))continue;
    int n=Regex.Matches(line.Text,@"\S+").Count;
    if(n<1||(marks.Length!=n&&marks.Length!=n+1)||marks.Last()>stop+.001)continue;
    double finish=marks.Length==n+1?Math.Min(stop,marks[n]):Math.Min(stop,Math.Max(line.B,marks[n-1]+.5));
    if(finish<=marks[n-1]||finish-line.A<.05)continue;
    line.B=finish;line.Marks=marks.Take(n).Select(t=>(t-line.A)/(finish-line.A)).ToArray();
   }
   a.RemoveAll(x=>x.Text.Length==0||x.B-x.A<.05);
   if(a.Count==0)throw new Exception("No timed lines found. Choose a UTF-8 LRC file with entries like [00:07.40]First line.");
   return a;
  }
  public static void Check(Project p){
   double last=0;
   if(p.Lines.Count==0)throw new Exception("Add at least one lyric line or import a timed LRC file.");
   for(int i=0;i<p.Lines.Count;i++){
    var l=p.Lines[i];
    if(l.Text==null || l.Text.Trim().Length==0 || l.Text.Length>180 || l.A<last-.005 || l.B-l.A<.049 || l.B>p.Duration+.02)
     throw new Exception("Check line "+(i+1)+". Use 1–180 characters and increasing times within the song. Lines cannot overlap.");
    last=l.B;
   }
  }
  public Action<int,string> Report=(i,s)=>{};
  // The overall progress bar reserves a fixed span for each stage. Pass
  // unrounded stage progress separately so the time estimate can use it.
  internal Action<int,string,int,bool> DetailedReport;
  internal void Measured(int value,string message,int percent,bool download=false){
   if(DetailedReport!=null)DetailedReport(value,message,percent,download);
   else Report(value,message);
  }
  public bool WebCheck,Duets,KeepVocals,InstrumentalOnly,KeepInputCopy,ACappella,VocalsOnly;
  internal bool SkipHarmonies;
  internal bool CreateLive,SkipVideo,AcceptAutomaticLyrics;
  internal void SelectVersions(bool backing,bool full,bool solo){
   SkipVideo=!backing&&!full&&!solo;
   if(SkipVideo&&!CreateLive)throw new ArgumentException("Choose a video to export.");
   KeepVocals=full&&!backing;InstrumentalOnly=!full;
   ACappella=solo;VocalsOnly=solo&&!backing&&!full;
  }
  public int DetectedKey=-1,OriginalKey=-1;
  public string VideoSheet;
  internal LyricInput Attachment;
  internal byte[] ImportedCover;
  internal bool SaveImportedCover(){
   if(ImportedCover==null)return false;
   try{
    using(var dest=new FileStream(Song.PathFor("Cover.png"),FileMode.CreateNew,FileAccess.Write))
     dest.Write(ImportedCover,0,ImportedCover.Length);
    return true;
   }catch(IOException){return false;}
  }
  public CancellationToken Cancel;
  public string Work;
  public Project Song;
  internal static string TempRoot(){return VoiceRoom.Preferences.DataPath("Temp",Path.GetTempPath());}
  internal string[] LanguagePreview;
  internal static void ReadLanguage(List<string> found,string message){
   var match=Regex.Match(message,@"auto-detected language:\s*([a-z]{2,3})\s*\(p\s*=\s*([0-9.]+)\)");
   double confidence;
   if(!match.Success||!Double.TryParse(match.Groups[2].Value,NumberStyles.AllowDecimalPoint,CI,out confidence)||confidence<.80)return;
   string code=match.Groups[1].Value;
   if(!found.Contains(code))found.Add(code);
  }
  internal static string[] ScanLanguages(string path,CancellationToken token){
   var job=new Studio{Cancel=token,Work=Temp()};
   try{
    string format=InputFormat(path);
    if(format==null)return new string[0];
    string input="-protocol_whitelist file,pipe -f "+format+" -i "+Q(path);
    string meta=job.Run("ffmpeg.exe","-nostdin -hide_banner "+input+" -t 0 -map 0:a:0 -f null -");
    var duration=Regex.Match(meta,@"Duration: (\d+:\d+:\d+\.\d+)");
    double seconds=duration.Success?Parse(duration.Groups[1].Value):0;
    var clips=new List<string>();
    int count=seconds>=90?3:seconds>=44?2:1;
    for(int i=0;i<count;i++){
     // Keep the sample within one section so a language switch at its edge
     // does not let the next section dominate recognition.
     double span=seconds/count;
     double start=i*span+Math.Max(0,(span-24)*.6);
     string clip="language"+i+".wav";
     job.FF("-ss "+F(start)+" "+input+" -t "+F(span>0?Math.Min(24,span):24)+" -map 0:a:0 -vn -ar 16000 -ac 1 "+clip);
     if(new FileInfo(job.W(clip)).Length>64000)clips.Add(clip);
    }
    var found=new List<string>();
    if(clips.Count>0)job.Run("whisper-cli.exe","-dl -l auto -t 4 -m "+Q(Engine("lyrics.bin"))+" "+String.Join(" ",clips),s=>ReadLanguage(found,s));
    return found.ToArray();
   }finally{Cleanup(job.Work);}
  }
  public static string Temp(){var s=Path.Combine(TempRoot(),"Singlight-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(s);return s;}
  public static void Cleanup(string dir){
   if(!String.IsNullOrEmpty(dir)&&Path.GetDirectoryName(dir)==TempRoot().TrimEnd('\\')&&Regex.IsMatch(Path.GetFileName(dir),@"^Singlight-[0-9a-f]{32}$"))
   try{Directory.Delete(dir,true);}catch(IOException){}catch(UnauthorizedAccessException){}
  }
  public string W(string s){return Path.Combine(Work,s);}
  // On smaller desktops leave some cores for the player and other apps.
  // The separation and transcription stages run one at a time.
  internal static int AnalysisThreads{
   get{int n=Environment.ProcessorCount;return Math.Max(1,Math.Min(6,Math.Min(n-2,n/2)));}
  }
  static void BackgroundWorker(Process proc){
   // A restricted or very short-lived process may not accept a priority change.
   try{proc.PriorityClass=ProcessPriorityClass.BelowNormal;}
   catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
  }
  public string Run(string exe,string args,Action<string> progress=null){
   Cancel.ThrowIfCancellationRequested();var log=new StringBuilder();
   var start=new ProcessStartInfo(Engine(exe),args){WorkingDirectory=Work,CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
   using(var proc=new Process{StartInfo=start}){
    DataReceivedEventHandler recv=(o,e)=>{if(e.Data==null)return;lock(log){log.AppendLine(e.Data);if(log.Length>32000)log.Remove(0,8000);if(progress!=null)progress(e.Data);}};
    proc.OutputDataReceived+=recv;proc.ErrorDataReceived+=recv;
    SafeFiles.Retry("Starting "+exe,start.FileName,()=>proc.Start(),Cancel);
    if(Song!=null)BackgroundWorker(proc);
    proc.BeginOutputReadLine();proc.BeginErrorReadLine();
    while(!proc.WaitForExit(200)){if(Cancel.IsCancellationRequested){try{proc.Kill();}catch(InvalidOperationException){}break;}}
    proc.WaitForExit();Cancel.ThrowIfCancellationRequested();
    if(proc.ExitCode!=0){var msg=log.ToString().Trim();if(msg.Length>540)msg=msg.Substring(msg.Length-540);
     throw new Exception(exe+" failed ("+proc.ExitCode+"). "+(msg.Length>0?msg:"Check that all engine files were extracted and the Visual C++ x64 runtime is installed."));}
   }
   return log.ToString();
  }
  internal void RunSeparation(string options,Action<string> show){
   try{Run("Separate.exe",options+" gpu",show);}
   catch(OperationCanceledException){throw;}
   catch(Exception){Cancel.ThrowIfCancellationRequested();Run("Separate.exe",options,show);}
  }
  public string FF(string args,Action<string> progress=null){return Run("ffmpeg.exe","-nostdin -y -hide_banner -loglevel error "+args,progress);}
  const string Raw="-f s16le -ar 44100 -ac 2 -i ";
  // Changing the export choices on an existing song must not silently
  // change which MP3 its editor uses or overwrite any previous video.
  internal void CopyOutputs(Project source,string destination,bool hq,string lang,string theme,int height,bool ultra=false){
   string original=source.PathFor(source.KeepVocals?"Instrumental.mp3":"Original.singlight.mp3");
   string bed=source.ForListening(source.KeepVocals?"Backing.singlight.mp3":"Instrumental.mp3");
   if(source.HarmonyBed&&source.CanSwitchHarmonies)bed=source.PathFor(source.KeepVocals?"Backing.singlight.mp3":"Instrumental.mp3");
   string vocals=source.PathFor("ACappella.mp3");
   bool needVoice=CreateLive||ACappella,needFull=CreateLive||!InstrumentalOnly,needBed=CreateLive||!KeepVocals;
   if(needFull&&!File.Exists(original))throw new IOException("This older project is missing the original mix. Choose the original MP3 or WAV to create these outputs.");
   if(needVoice&&!File.Exists(vocals)||needBed&&!File.Exists(bed)){
    if(!File.Exists(original)||!File.Exists(source.PathFor("Lyrics.lrc")))throw new IOException("Choose the original MP3 or WAV to generate the missing vocal or instrumental track.");
    bool duets=Duets;Duets=false;
    try{Separate(original,destination,hq,lang,source.PathFor("Lyrics.lrc"),theme,height,ultra);}
    finally{Duets=duets;}
    Song.Lines=source.Lines;Song.Report=source.Report;Song.LyricSource=source.LyricSource;
    Song.Transpose=source.Transpose;Song.Save();return;
   }
   var copy=Json().Deserialize<Project>(Json().Serialize(source));
   if(source.UsingUltra)copy.UltraRemoval=copy.EnhancedRemoval=true;
   copy.ProjectCopy=copy.VideoCopy=copy.VocalCopy=copy.FullCopy=copy.LyricsCopy=0;
   copy.OutputsSelected=true;copy.NoVideo=SkipVideo;copy.VideoOnly=!CreateLive;copy.LiveAudio=CreateLive;
   copy.ACappella=ACappella;copy.VocalsOnly=VocalsOnly;copy.KeepVocals=copy.ExplicitVocalName=KeepVocals;
   copy.Dual=!KeepVocals&&!InstrumentalOnly;copy.StoredOriginal=!KeepVocals&&!copy.Dual&&needFull;
   copy.StoredBacking=KeepVocals&&File.Exists(bed);copy.NamedVideo=true;
   copy.AudioStem=SongName.Stem(copy.Artist,copy.Title);copy.Height=height;copy.Theme=theme;
   string root=Path.Combine(destination,copy.AudioStem.Substring(0,Math.Min(58,copy.AudioStem.Length))+(SkipVideo?" - Live lyrics":copy.Suffix));
   string folder=root;
   for(int n=2;Directory.Exists(folder)||File.Exists(folder);n++)folder=root+" ("+n+")";
   Directory.CreateDirectory(folder);copy.Folder=folder;
   SafeFiles.Copy(KeepVocals?original:bed,copy.PathFor("Instrumental.mp3"),Cancel);
   if(source.HarmonyBed&&source.CanSwitchHarmonies)SafeFiles.Copy(source.PathFor(Project.CleanBed),copy.PathFor(Project.CleanBed),Cancel);
   if(copy.StoredBacking)SafeFiles.Copy(bed,copy.PathFor("Backing.singlight.mp3"),Cancel);
   if(needVoice)SafeFiles.Copy(vocals,copy.PathFor("ACappella.mp3"),Cancel);
   if(copy.Dual||copy.StoredOriginal)SafeFiles.Copy(original,copy.PathFor("Original.singlight.mp3"),Cancel);
   copy.Original=KeepVocals?copy.PathFor("Instrumental.mp3"):needFull?copy.PathFor("Original.singlight.mp3"):"";
   if(File.Exists(source.PathFor(source.CustomCoverName)))SafeFiles.Copy(source.PathFor(source.CustomCoverName),copy.PathFor(copy.CustomCoverName),Cancel);
   foreach(string asset in new[]{"Cover.png","Wave.dat"})if(File.Exists(source.ForListening(asset)))SafeFiles.Copy(source.ForListening(asset),copy.PathFor(asset),Cancel);
   copy.Save();Song=copy;
  }
  internal static string InputFormat(string file){
   switch((Path.GetExtension(file)??"").ToLowerInvariant()){
    case ".mp3":return "mp3";
    case ".wav":return "wav";
    default:return null;
   }
  }
  public void Separate(string file,string output,bool hq,string lang,string lrc,string theme,int height,bool ultra=false){
   string format=InputFormat(file);
   if(!File.Exists(file)||format==null)throw new Exception("Select an MP3 or WAV recording first.");
   Work=Temp();
   try{
    Report(1,"Reading the selected "+format.ToUpperInvariant());
    string source="input."+format;
    SafeFiles.Copy(file,W(source),Cancel);
    string sig=Hash(W(source));
    // Only the allowlisted format and a fixed local filename reach the decoder.
    string input="-protocol_whitelist file,pipe -f "+format+" -i "+source;
    string meta=Run("ffmpeg.exe","-nostdin -y -hide_banner "+input+" -map 0:a:0 -vn -ar 44100 -ac 2 -f s16le mix.pcm");
    double duration=new FileInfo(W("mix.pcm")).Length/176400.0;
    if(duration<1||duration>7200)throw new Exception("Please select a song between 1 second and 2 hours.");
    var title=Regex.Match(meta,@"(?im)^\s*title\s*:\s*(.+)$").Groups[1].Value.Trim();
    var artist=Regex.Match(meta,@"(?im)^\s*artist\s*:\s*(.+)$").Groups[1].Value.Trim();
    var tags=SongName.Parse(file,artist,title);artist=tags.Artist;title=tags.Title;
    string name=SongName.Stem(artist,title);if(name.Length>58)name=name.Substring(0,58);
    string stem=Path.Combine(output,name.TrimEnd(' ','.')+(SkipVideo?" - Live lyrics":VocalsOnly?" - A Cappella":KeepVocals?" - With vocals":" - Karaoke")),folder=stem;
    for(int n=2;Directory.Exists(folder)||File.Exists(folder);n++)folder=stem+" ("+n+")";
    Directory.CreateDirectory(folder);
    Song=new Project{SkipHarmonies=SkipHarmonies,DetectedLanguages=LanguagePreview,OutputsSelected=true,NoVideo=SkipVideo,LiveAudio=CreateLive,VideoOnly=!CreateLive,DetectedKey=DetectedKey,OriginalKey=OriginalKey,NamedVideo=true,ACappella=ACappella,VocalsOnly=VocalsOnly,Dual=!KeepVocals&&!InstrumentalOnly,KeepVocals=KeepVocals,ExplicitVocalName=KeepVocals,UltraRemoval=ultra,EnhancedRemoval=hq,VocalMode=KeepVocals?2:hq?1:0,Original=file,Hash=sig,Title=title,Artist=artist,AudioStem=SongName.Stem(artist,title),Duration=duration,Folder=folder,Theme=theme,Height=height};
    if(!SaveImportedCover())try{FF(input+" -map 0:v:0 -an -frames:v 1 -vf scale=640:640:force_original_aspect_ratio=increase,crop=640:640 cover.png");if(File.Exists(W("cover.png")))File.Copy(W("cover.png"),Song.PathFor("Cover.png"));}catch(Exception){Cancel.ThrowIfCancellationRequested();}
    bool supplied=Attachment!=null,automatic=lrc==null&&!supplied;
    if(supplied){
     if(Attachment.Timed)Attachment.Apply(Song,null,Cancel);
     VoiceRoom.SingerCredits.Capture(artist,title,Attachment.Text);
    }else if(lrc!=null){
     if(Path.GetDirectoryName(lrc)==Path.Combine(Home,"timings") && Path.GetFileNameWithoutExtension(lrc)!=sig)throw new Exception("This recording changed. Choose the recording again before using its saved lyrics.");
     Song.Lines=Import(lrc,duration);
     if(new FileInfo(lrc).Length<200000)VoiceRoom.SingerCredits.Capture(artist,title,File.ReadAllText(lrc));
    }
    bool analyze=true; // Isolated vocals also drive automatic alignment of imported lyrics.
    List<Line> heard=null;
    bool catalogClock=false;
    VocalAlignment.Peak[] measured=null;
    // Give text providers the separation interval to respond. No audio is sent.
    using(var early=WebCheck&&automatic?Lyrics.EarlyLookup.Start(Song,Cancel):null){
    if(analyze){
    Report(3,KeepVocals&&!ACappella?"Finding vocals for timing only":"Separating vocals and instruments");
    string options=Q(Work)+(ultra?" ultra ":hq?" hq ":" standard ")+AnalysisThreads;
    Action<string> show=s=>{int n;if(int.TryParse(s,out n))Measured(3+54*n/100,KeepVocals&&!ACappella?"Analyzing vocals for lyrics only   "+n+"%":(ultra?"Ultra separation + instrumental repair   ·   ":"Separating vocals   ·   ")+n+"%",n);};
    // Isolate the GPU driver in the helper. A driver failure cannot take
    // down the editor, and cancellation never starts a replacement worker.
    RunSeparation(options,show);
    if(new FileInfo(W("back.pcm")).Length!=new FileInfo(W("mix.pcm")).Length)throw new Exception("The audio length changed during separation.");
    Report(57,"Softening residual vocals in the instrumental");
    CleanBacking(W("back.pcm"),W("voice.pcm"),Cancel);
    }
    // Separation and timing use PCM decoded directly from the source. Only
    // the portable project needs a compatible MP3 copy of the original mix.
    bool storeOriginal=Song.Dual||(InstrumentalOnly&&!KeepVocals&&(KeepInputCopy||CreateLive));
    if(format=="wav"&&(KeepVocals||storeOriginal)){
     Report(57,"Preparing the original mix for playback");
     FF(input+" -map 0:a:0 -vn -map_metadata 0 -ar 44100 -ac 2 -codec:a libmp3lame -b:a 320k -id3v2_version 3 input.mp3");
    }
    if(Song.ACappella||CreateLive){
     Report(57,"Saving the isolated singer for practice");
     if(new FileInfo(W("voice.pcm")).Length!=new FileInfo(W("mix.pcm")).Length)
         throw new IOException("The isolated voice has a different length from the song.");
     FF(Raw+"voice.pcm -codec:a libmp3lame -b:a 320k singer.mp3");
     SafeFiles.Copy(W("singer.mp3"),Song.PathFor("ACappella.mp3"),Cancel);
    }
    if(storeOriginal){
     SafeFiles.Copy(W("input.mp3"),Song.PathFor("Original.singlight.mp3"),Cancel);
     Song.Original=Song.PathFor("Original.singlight.mp3");
     Song.StoredOriginal=!Song.Dual;
    }
    // Start with the edition and the recorded vocal activity. Only look for
    // spoken timing anchors when the synchronized sheet is missing or ambiguous.
    if(analyze){
     Report(58,"Checking lyrics and vocal timing");
     FF(Raw+"voice.pcm -ar 16000 -ac 1 -af highpass=f=90,volume=1.4 -f s16le speech.raw");
     byte[] notes=SafeFiles.Retry("Analysing vocal pitch",W("speech.raw"),()=>VoiceRoom.Pitch.Melody(W("speech.raw"),Cancel),Cancel);
     if(notes!=null)Song.PitchGuide=Convert.ToBase64String(notes);
     catalogClock=early!=null&&early.TryTimed(Song,Cancel,rows=>measured=VocalAlignment.Analyze(this,lang,rows),W("words.f32"));
     if(lrc==null&&(!supplied||!Attachment.Timed)&&!catalogClock){
      Report(58,"Finding vocal timing anchors");
      Song.Lines=heard=Transcribe(lang,new List<double>());
      if(supplied){
       Report(78,"Matching your lyrics to the vocals");
       measured=VocalAlignment.Analyze(this,lang,heard);
       Attachment.Apply(Song,W("words.f32"),Cancel);
      }
     }
    }
    if(KeepVocals)Song.Report="Original vocals kept. "+Song.Report;
    if(lrc!=null)Song.LyricSource="Imported LRC";
    if(automatic&&WebCheck&&!catalogClock){
     Report(78,"Comparing lyric sources with your recording");
     Lyrics.Resolve(Song,Cancel,VideoSheet,message=>Report(78,message),early);
     Report(78,Song.Pending?"Saving audio and vocal timing.":"Lyrics checked. "+Song.Lines.Count+" lines ready.");
    }
    }
    if(automatic&&!WebCheck){
     Lyrics.Hold(Song,"Online lookup is off. Edit the words or import an LRC.");
     Song.VocalReview=true;Song.VerificationIssue=Song.Report;
    }
    if(automatic&&!Song.Pending&&Lyrics.NeedsReview(Song)){
     foreach(var l in Song.Lines)if(Lyrics.Sparse(l))l.Check="Review";
     Song.Report="Some lines are uncertain. "+Song.Report;
    }
    if(CreateLive&&AcceptAutomaticLyrics&&Song.Pending&&!Lyrics.PrepareAutomatic(Song,false)&&WebCheck)
    {
     // Before using guessed text, try the web sheet against the full vocal
     // path. A poor match remains a clearly labelled draft.
     if(!String.IsNullOrEmpty(Song.WordAgreement)&&(Song.TimingPreview==null||Song.TranscriptPreview)){
      var peaks=measured=measured??VocalAlignment.Analyze(this,lang,Song.Draft);
      if(peaks!=null){
       double support;
       var sheet=Lyrics.OutlineChoice(Song.OnlineSheets,peaks,Cancel);
       var peer=Song.OnlineSheets.FirstOrDefault(t=>t!=sheet);
       var rows=VocalAlignment.FollowText(Song,sheet,W("words.f32"),Cancel,out support,peer);
       if(rows!=null&&support>=.55&&rows.Count(r=>r.Check=="Aligned")>=rows.Count*.75){
        Song.TimingPreview=rows;Song.TranscriptPreview=false;
       }
      }
     }
     if(Lyrics.KeepDraft(Song))Lyrics.CombineSheets(Song,Song.OnlineSheets);
    }
    if(!supplied&&(lrc==null||!Song.Lines.Any(line=>line.Marks!=null)))AutoSync.Align(Song);
    if((supplied||lrc!=null||catalogClock||Song.LyricSource!=null&&Song.LyricSource.StartsWith("LRCLIB #"))&&analyze){
     Report(78,"Matching words to the isolated vocals");
     VocalClock.Import(Song,W("speech.raw"),Cancel);
    }
    if(CreateLive&&analyze&&Song.Lines.Count>0&&(!supplied||!Attachment.Timed)){
     Report(78,"Matching lyrics to the recorded voice");
     var edits=VocalAlignment.Create(this,lang,heard,null,measured);
     KeepGates(W("back.pcm"),W("mix.pcm"),edits);
     if(edits.Count>0)Song.Report+=" Kept "+edits.Count+" rhythmic effects after vocal endings.";
    }
    if(Duets&&Song.Lines.Count>1){
     Report(78,"Comparing vocal ranges and tone");
     Song.Report+=SafeFiles.Retry("Comparing singers",W("speech.raw"),()=>Duet.Label(Song.Lines,W("speech.raw"),Cancel),Cancel)?"Two voice groups suggested. Review A and B. ":"";
    }
    if(analyze&&CreateLive&&Song.Lines.Count>1&&(!supplied||!Attachment.Timed)){
     var endingLevels=VocalClock.RawLevels(W("speech.raw"),Cancel);
     var edits=VocalAlignment.ReviewTails(Song,endingLevels);
     int shortened=VocalAlignment.RepeatedReleases(Song,endingLevels);
     if(shortened>0)Song.Report+=" Refined "+shortened+" repeated word endings.";
     KeepGates(W("back.pcm"),W("mix.pcm"),edits);
     if(edits.Count>0)Song.Report+=" Kept "+edits.Count+" rhythmic effects after vocal endings.";
    }
    int replies=KeepReplies(Song,W("back.pcm"),W("voice.pcm"),Cancel,W("clean.pcm"));
    if(replies>0){
     FF(Raw+"clean.pcm -codec:a libmp3lame -b:a 320k clean.mp3");
     SafeFiles.Copy(W("clean.mp3"),Song.PathFor(Project.CleanBed),Cancel);
    }
    Song.HarmonyBed=replies>0;
    if(replies>0)Song.Report+=" Kept "+replies+" backing vocal responses.";
    FF(Raw+"back.pcm -codec:a libmp3lame -b:a 320k instrumental.mp3");
    SafeFiles.Copy(W(KeepVocals?"input.mp3":"instrumental.mp3"),Song.PathFor("Instrumental.mp3"),Cancel);
    if(KeepVocals){
     SafeFiles.Copy(W("instrumental.mp3"),Song.PathFor("Backing.singlight.mp3"),Cancel);Song.StoredBacking=true;
    }
    SafeFiles.Retry("Preparing waveform",Song.PathFor("Wave.dat"),()=>{SaveWave();return true;},Cancel);
    Report(79,"Saving "+Song.Lines.Count+" lines to the project");Song.Save();
   }finally{Cleanup(Work);}
  }
  // Only edit the separator's temporary 44.1 kHz stereo bed. The singer
  // guides attenuation but is never mixed in. Run before effects and backing
  // replies are deliberately restored, and before the first lossy encode.
  internal static void CleanBacking(string bed,string singer,CancellationToken cancel){
   const int n=2048,hop=n/2,bytes=hop*4;
   cancel.ThrowIfCancellationRequested();
   using(var voice=File.OpenRead(singer))
   using(var music=File.Open(bed,FileMode.Open,FileAccess.ReadWrite)){
    if(music.Length!=voice.Length||music.Length%4!=0)throw new InvalidDataException("The separated tracks are out of sync.");
    var fft=new VoiceRoom.VoiceMask();
    var window=new double[n];var tail=new double[hop];var smooth=new double[hop];
    var real=new double[n];var imag=new double[n];var x=new double[n];var y=new double[n];
    var center=new double[hop+1];var sides=new double[hop+1];var vocal=new double[hop+1];
    var pcm=new short[2*n];var guide=new short[2*n];var data=new byte[bytes];
    // Half-overlapped sine windows sum to unity after analysis and synthesis.
    for(int i=0;i<n;i++)window[i]=Math.Sin(Math.PI*(i+.5)/n);
    long length=music.Length;
    for(long pos=0;pos<length+bytes;pos+=bytes){
     cancel.ThrowIfCancellationRequested();
     int read=(int)Math.Max(0,Math.Min(bytes,length-pos));
     Array.Clear(pcm,n,n);Array.Clear(guide,n,n);
     if(read!=0){
      music.Position=pos;ReadBlock(music,data,read);Buffer.BlockCopy(data,0,pcm,bytes,read);
      ReadBlock(voice,data,read);Buffer.BlockCopy(data,0,guide,bytes,read);
     }
     for(int i=0;i<n;i++){
      double scale=window[i]/65536;
      real[i]=(pcm[2*i]+pcm[2*i+1])*scale;imag[i]=0;
      x[i]=(pcm[2*i]-pcm[2*i+1])*scale;y[i]=0;
     }
     fft.Fft(real,imag,false);fft.Fft(x,y,false);
     for(int k=0;k<=hop;k++){
      center[k]=real[k]*real[k]+imag[k]*imag[k];
      sides[k]=x[k]*x[k]+y[k]*y[k];
     }
     for(int i=0;i<n;i++){x[i]=(guide[2*i]+guide[2*i+1])*window[i]/65536;y[i]=0;}
     fft.Fft(x,y,false);
     for(int k=0;k<=hop;k++)vocal[k]=x[k]*x[k]+y[k]*y[k];
     // Pool adjacent bins to avoid little holes in sustained instruments.
     // Require a meaningful, dominant lead in this band. Leave the bass,
     // stereo ambience and strong instrumental notes alone.
     for(int k=0;k<=hop;k++){
      double cut=0;
      if(k>=12&&k<620){
       double v=2*vocal[k]+vocal[k-1]+vocal[k+1];
       double m=2*center[k]+center[k-1]+center[k+1];
       double s=2*sides[k]+sides[k-1]+sides[k+1];
       double evidence=Math.Max(0,(v-1.5*m)/(v+3*m+4*s+.003));
       double band=Math.Min(1,(k-12)/24.0)*Math.Min(1,(620-k)/160.0);
       double target=band*(.27+.21*Math.Min(1,(k-12)/110.0))*evidence;
       smooth[k]+=(target-smooth[k])*(target>smooth[k]?.55:.34);
       // Ease off immediately when a piano note or drum attack takes over.
       cut=Math.Min(smooth[k],target*1.3)*m/(m+2*s+1e-10);
      }
      real[k]*=cut;imag[k]*=cut;
      if(k>0&&k<hop){real[n-k]=real[k];imag[n-k]=-imag[k];}
     }
     fft.Fft(real,imag,true);
     int write=(int)Math.Min(bytes,length+bytes-pos);
     for(int i=0;i<hop;i++){
      int delta=(int)Math.Round((tail[i]+real[i]*window[i])*32768/n);
      // Apply one mid-channel correction to both sides, with headroom.
      int a=pcm[2*i],b=pcm[2*i+1];
      delta=Math.Max(Math.Max(a,b)-32767,Math.Min(Math.Min(a,b)+32768,delta));
      pcm[2*i]=(short)(a-delta);pcm[2*i+1]=(short)(b-delta);
      tail[i]=real[i+hop]*window[i+hop];
     }
     if(pos>0){
      Buffer.BlockCopy(pcm,0,data,0,write);music.Position=pos-bytes;music.Write(data,0,write);
     }
     Buffer.BlockCopy(pcm,bytes,pcm,0,bytes);Buffer.BlockCopy(guide,bytes,guide,0,bytes);
    }
   }
  }
  // Return only the effect between the final vocal and the decay.
  // Crossfade to the aligned mix rather than adding a second backing.
  internal static void KeepGates(string bed,string mix,List<Tuple<double,double>> edits){
   if(edits.Count==0)return;
   using(var b=File.Open(bed,FileMode.Open,FileAccess.ReadWrite))
   using(var m=File.OpenRead(mix)){
    foreach(var cut in edits){
     long start=(long)Math.Round(cut.Item1*44100)*4;
     int n=(int)Math.Round((cut.Item2-cut.Item1)*44100);
     if(n<4410||start<0||start+4L*n>Math.Min(b.Length,m.Length))continue;
     var data=new byte[n*4];var bg=new short[n*2];var full=new short[n*2];
     m.Position=b.Position=start;
     ReadBlock(b,data,data.Length);Buffer.BlockCopy(data,0,bg,0,data.Length);
     ReadBlock(m,data,data.Length);Buffer.BlockCopy(data,0,full,0,data.Length);
     for(int i=0;i<n;i++){
      double u=Math.Min(1,Math.Min(i/661.5,(n-1-i)/2646.0));
      double a=u*u*(3-2*u);
      for(int j=2*i;j<=2*i+1;j++)bg[j]=(short)Math.Round(bg[j]+a*(full[j]-bg[j]));
     }
     Buffer.BlockCopy(bg,0,data,0,data.Length);b.Position=start;b.Write(data,0,data.Length);
    }
   }
  }
  // Work on the temporary lossless stems before the first MP3 encode.
  // Keep the separate singer intact for pitch guidance and a cappella mode.
  internal static int KeepReplies(Project song,string bed,string vocals,CancellationToken cancel,string clean=null){
   if(song.SkipHarmonies)return 0;
   const int rate=44100;
   int kept=0;
   foreach(var line in VoiceRoom.ChoirReplies.Find(song)){
    cancel.ThrowIfCancellationRequested();
    int first=(int)(line.A*rate),end=(int)(line.B*rate);
    using(var music=File.Open(bed,FileMode.Open,FileAccess.ReadWrite))
    using(var voice=File.OpenRead(vocals)){
     end=(int)Math.Min(end,Math.Min(music.Length,voice.Length)/4);
     if(end<=first)continue;
     music.Position=voice.Position=first*4L;
     var bytes=new byte[(end-first)*4];var pcm=new short[bytes.Length/2];
     Func<Stream,float[]> read=stream=>{
      ReadBlock(stream,bytes,bytes.Length);Buffer.BlockCopy(bytes,0,pcm,0,bytes.Length);
      return Array.ConvertAll(pcm,x=>x/32768f);
     };
     var mix=read(music);
     double offset;
     if(!VoiceRoom.ChoirReplies.Blend(mix,read(voice),0,end-first,rate,out offset))continue;
     if(kept==0&&clean!=null){
      music.Position=0;
      using(var original=File.Open(clean,FileMode.CreateNew,FileAccess.Write))music.CopyTo(original);
     }
     VoiceRoom.ChoirReplies.Release(song,line,first/(double)rate+offset);
     for(int i=0;i<mix.Length;i++)pcm[i]=(short)Math.Min(32767,Math.Round(32768*mix[i]));
     Buffer.BlockCopy(pcm,0,bytes,0,bytes.Length);
     music.Position=first*4L;music.Write(bytes,0,bytes.Length);kept++;
    }
   }
   return kept;
  }
  void SaveWave(){
   var bars=new byte[220];
   var data=new byte[65536];var samples=new short[data.Length/2];
   using(var f=File.OpenRead(W(Song.VocalsOnly?"voice.pcm":Song.KeepVocals?"mix.pcm":"back.pcm"))){
    long count=f.Length/4;
    for(int i=0;i<bars.Length;i++){
     long end=count*(i+1)/bars.Length*4;double sum=0;int n=0;
     while(f.Position<end){
      Cancel.ThrowIfCancellationRequested();
      int bytes=(int)Math.Min(data.Length,end-f.Position);
      ReadBlock(f,data,bytes);
      Buffer.BlockCopy(data,0,samples,0,bytes);
      for(int j=0;j<bytes/2;j+=2){double x=samples[j],y=samples[j+1];sum+=x*x+y*y;}
      n+=bytes/2;
     }
     bars[i]=(byte)Math.Min(255,Math.Sqrt(sum/Math.Max(1,n))/40);
    }
   }
   File.WriteAllBytes(Song.PathFor("Wave.dat"),bars);
  }
  public class Span {public int from,to;}
  public class Token {public string text;public int t_dtw=-1;public double p;}
  public class Phrase {public string text;public Span offsets;public List<Token> tokens;}
  public class Result {public List<Phrase> transcription;}
  static void ReadBlock(Stream input,byte[] block,int bytes){
   int offset=0;
   while(offset<bytes){
    int n=input.Read(block,offset,bytes-offset);if(n==0)throw new EndOfStreamException();
    offset+=n;
   }
  }
  // speech.raw is already high-passed 16 kHz mono PCM. Preserve the same
  // millisecond cut positions without launching a converter for each phrase.
  internal void SpeechClip(string name,double start,double end,double[] gain=null){
   const int rate=16000,bytesPerMs=rate*2/1000;
   long offset=(long)Math.Round(start*1000)*bytesPerMs;
   long requested=(long)Math.Round((end-start)*1000)*bytesPerMs;
   Cancel.ThrowIfCancellationRequested();
   using(var input=File.OpenRead(W("speech.raw"))){
    long bytes=Math.Min(requested,input.Length-offset);
    if(offset<0||bytes<2||bytes>int.MaxValue-36||bytes%2!=0)throw new InvalidDataException("Invalid vocal section.");
    input.Position=offset;
    using(var writer=new BinaryWriter(File.Create(W(name)))){
     writer.Write(Encoding.ASCII.GetBytes("RIFF"));writer.Write((int)bytes+36);
     writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);
     writer.Write((short)1);writer.Write((short)1);writer.Write(rate);writer.Write(rate*2);
     writer.Write((short)2);writer.Write((short)16);
     writer.Write(Encoding.ASCII.GetBytes("data"));writer.Write((int)bytes);
     var buf=new byte[32768];int sample=0;
     while(bytes>0){
      Cancel.ThrowIfCancellationRequested();
      int n=(int)Math.Min(bytes,buf.Length);
      ReadBlock(input,buf,n);
      if(gain!=null)for(int i=0;i<n;i+=2,sample++){
       int frame=sample/800;
       double scale=gain[frame]+(gain[frame+1]-gain[frame])*(sample%800)/800.0;
       int value=(int)Math.Max(-32760,Math.Min(32760,BitConverter.ToInt16(buf,i)*scale));
       buf[i]=(byte)value;buf[i+1]=(byte)(value>>8);
      }
      writer.Write(buf,0,n);bytes-=n;
     }
    }
   }
  }
  // Run at most one short extra decode. Keep the preceding vocal in the clip
  // for language and phrasing context, but only append new, supported words.
  internal void RecoverFade(string language,List<double> levels,string continuous=null){
   if(Song.Lines.Count==0||levels.Count==0)return;
   int start=(int)Math.Ceiling(Song.Lines.Last().B*20)+6;
   double gate;
   int end=Timing.FadeEnd(levels,start,out gate);
   if(end<=start)return;
   if(language=="auto"&&Song.DetectedLanguages!=null&&Song.DetectedLanguages.Length==1)
    language=Song.DetectedLanguages[0];
   if(!Regex.IsMatch(language??"","^[a-z]{2,4}$"))return;
   int begin=Math.Max(0,start-144);
   var gain=new double[end-begin+1];
   for(int i=0;i<gain.Length;i++){
    double peak=1;
    for(int j=Math.Max(begin,begin+i-12);j<Math.Min(end,begin+i+13);j++)peak=Math.Max(peak,levels[j]);
    gain[i]=Math.Min(30,Math.Max(1,3400/peak));
   }
   try{
    Report(78,"Checking for quiet vocals at the end");
    SpeechClip("fade.wav",begin*.05,end*.05,gain);
    Run("whisper-cli.exe","-nfa -dtw small -m "+Q(Engine("lyrics.bin"))+" -l "+language+" -t "+AnalysisThreads+
     " -ojf -ml 180 -sow -sns -mc 0 -bs 5 -bo 5 fade.wav");
    var reading=Json().Deserialize<Result>(File.ReadAllText(W("fade.wav.json")));
    var extra=Timing.FadeLines(reading,Song.Lines,begin*.05,start*.05,end*.05,levels,gate,continuous);
    if(extra.Count==0)return;
    Check(new Project{Duration=Song.Duration,Lines=Song.Lines.Concat(extra).ToList()});
    Song.Lines.AddRange(extra);
    Song.Report+=" Recovered "+extra.Count+" quiet ending lines for review.";
   }catch(Exception e){
    Cancel.ThrowIfCancellationRequested();
    if(e is OutOfMemoryException)throw;
    Song.Report+=" Quiet ending check unavailable.";
   }
  }
  List<Line> Transcribe(string language,List<double> rms){
   if(!Regex.IsMatch(language,@"^[a-z]{2,4}$"))throw new Exception("Choose a valid language.");
   using(var br=new BinaryReader(File.OpenRead(W("speech.raw")))){
    while(br.BaseStream.Position+1600<=br.BaseStream.Length){double sum=0;for(int i=0;i<800;i++){double x=br.ReadInt16();sum+=x*x;}rms.Add(Math.Sqrt(sum/800));}
   }
   var sorted=rms.OrderBy(x=>x).ToArray();
   double threshold=Math.Max(55,sorted[(int)(.94*sorted.Length)]*.175);
   var sections=new List<Tuple<int,int>>();
   int begin=-1,last=-1;
   for(int i=0;i<rms.Count;i++){
    if(rms[i]<threshold)continue;
    if(begin<0)begin=i;
    else if(i-last>41){if(last-begin>=9)sections.Add(Tuple.Create(begin,last));begin=i;}
    last=i;
   }
   if(last-begin>=9)sections.Add(Tuple.Create(begin,last));
   if(sections.Count>1 && sections[0].Item2-sections[0].Item1<70 && rms.Skip(sections[0].Item1).Take(sections[0].Item2-sections[0].Item1+1).Max()<threshold*2.9)sections.RemoveAt(0);
   if(sections.Count==0)sections.Add(Tuple.Create(0,rms.Count-1));
   // Use one decoding window per phrase group. Only cut continuous singing at a local minimum.
   var windows=new List<Tuple<int,int>>();
   foreach(var sec in sections){
    int lo=sec.Item1,hi=sec.Item2;
    if(hi-lo<35 && sections.Count>1 && rms.Skip(lo).Take(hi-lo+1).Max()<threshold*2.3)continue;
    while(hi-lo>552){
     int best=lo+396;double cost=double.MaxValue;
     for(int j=lo+290;j<Math.Min(lo+490,hi-99);j++){
      double v=rms[j]+.65*(rms[j-1]+rms[j+1])+.3*(rms[j-2]+rms[j+2])+.018*threshold*Math.Abs(j-lo-401)/10;
      if(v<cost){cost=v;best=j;}
     }
     windows.Add(Tuple.Create(lo,best));lo=best+1;
    }
    windows.Add(Tuple.Create(lo,hi));
   }
   if(windows.Count>0)sections=windows;
   // A timing sheet lets us put decoding boundaries at actual verse breaks.
   var guide=Lyrics.Profile(Song);
   if(guide!=null&&!guide.followAudio){
    sections.Clear();
    for(int i=0;i<guide.starts.Length;){
     int j=i;
     while(j+1<guide.starts.Length&&guide.stops[j+1]-guide.starts[i]<12.4&&guide.starts[j+1]-guide.stops[j]<2.2)j++;
     sections.Add(Tuple.Create((int)Math.Round(20*guide.starts[i]),(int)Math.Round(20*guide.stops[j])-1));
     i=j+1;
    }
   }
   bool gap=false;
   var lines=new List<Line>();var clips=new List<string>();var times=new List<double>();
   for(int k=0;k<sections.Count;k++){
    var sec=sections[k];double a=Math.Max(0,(sec.Item1-6)*.05),b=Math.Min(Song.Duration,(sec.Item2+10)*.05);
    if(k>0)a=Math.Max(a,(sections[k-1].Item2+1)*.05);
    if(k+1<sections.Count)b=Math.Min(b,sections[k+1].Item1*.05);
    var name="take"+k+".wav";times.Add(a);
    SpeechClip(name,a,b);
    clips.Add(name);
   }
   var detected=new List<string>();
   int part=0;Report(59,"Listening to the vocal track");
   Action<string> recognize=mode=>Run("whisper-cli.exe",mode+"-m "+Q(Engine("lyrics.bin"))+" -l "+language+" -t "+AnalysisThreads+" -ojf -pp -ml 180 -sow -sns -mc 0 -bs 5 -bo 5 "+string.Join(" ",clips),s=>{
    if(language=="auto")ReadLanguage(detected,s);
    if(s.Contains("processing '"))part=Math.Min(part+1,clips.Count);
    var m=Regex.Match(s,@"progress =\s*(\d+)%");if(m.Success){int pc=(Math.Max(0,part-1)*100+int.Parse(m.Groups[1].Value))/clips.Count;Measured(59+pc*16/100,"Transcribing lyrics   ·   "+pc+"%",pc);}
   });
   try{recognize("-nfa -dtw small ");}
   catch(Exception ex){
    Cancel.ThrowIfCancellationRequested();
    if(SafeFiles.Locked(ex))throw;
    part=0;Measured(60,"Retrying with standard transcription",0);recognize("");
   }
   if(detected.Count>0)Song.DetectedLanguages=detected.Concat(LanguagePreview??new string[0]).Distinct().ToArray();
   for(int k=0;k<clips.Count;k++){
    double a=times[k],limit=Math.Min(Song.Duration,(sections[k].Item2+10)*.05);
    if(k+1<sections.Count)limit=Math.Min(limit,sections[k+1].Item1*.05);
    string data=W(clips[k]+".json");
    Report(76,"Aligning vocal section "+(k+1)+" of "+clips.Count);
    var result=Json().Deserialize<Result>(SafeFiles.Retry("Reading vocal timing",data,()=>File.ReadAllText(data),Cancel));
    var transcript=String.Join(" ",result.transcription.Select(x=>x.text)).Trim();
    var aligned=Timing.FromVoice(result,a,limit,rms,threshold);
    bool filler=Lyrics.Filler(transcript);
    if(limit-a>10&&(filler||Regex.Matches(transcript,@"\S+").Count<=(limit-a)/4||(aligned!=null&&aligned.Any(Lyrics.Sparse)))){
     var retry=RetrySection(k,a,limit,language,rms,threshold);
     if(retry!=null&&retry.Count>0&&(filler||retry.Sum(x=>x.Text.Length)>transcript.Length)){
      if(retry.Count>0)retry[0].Check="Gap";
      lines.AddRange(retry);continue;
     }
    }
    if(filler){if(limit-a>8)gap=true;continue;}
    if(aligned!=null){lines.AddRange(aligned);continue;}
    string previous="";int reps=0;
    foreach(var phrase in result.transcription){
     var text=Regex.Replace(phrase.text.Trim(),@"\s+"," ").Trim('♪','♫',' ');
     if(text.Length==0 || Regex.IsMatch(text,@"(?i)^\s*(\[.*?\]|\(.*?\)|music|thank you for watching[.!]?|subtitles by .*)\s*$"))continue;
     reps=text==previous?reps+1:1;previous=text;
     if(reps>3 && text.Length>14)continue;
     double start=Math.Max(a+phrase.offsets.from*.001,lines.Count==0?0:lines.Last().B);
     double end=Math.Min(limit,a+phrase.offsets.to*.001);
     if(end-start<.21)continue;
     int low=(int)Math.Round(start*20),high=Math.Min((int)(end*20),rms.Count);
     int left=low,right=high;
     while(left<high && rms[left]<threshold)left++;
     while(right>left && rms[right-1]<threshold)right--;
     if(right-left<3)continue;
     start=Math.Max(start,left*.05-.055);end=Math.Min(end,right*.05+.12);
     if(end-start<.15)continue;
     foreach(var l in Split(text,start,end,rms,threshold))lines.Add(l);
    }
   }
   RepairVocalLoops(lines,language,rms,threshold);
   if(gap&&lines.Count>0)lines[0].Check="Gap";
   return lines;
  }
  // Decode a fresh window with context on both sides. Use only words whose
  // DTW positions fall inside the suspect interval, leaving neighbors alone.
  internal int RepairVocalLoops(List<Line> lines,string language,List<double> rms,double threshold){
   var spans=Lyrics.VocalLoops(lines).ToArray();
   if(spans.Length==0)return 0;
   Song.VocalReview=true;
   if(language=="auto"&&Song.DetectedLanguages!=null&&Song.DetectedLanguages.Length==1)
    language=Song.DetectedLanguages[0];
   if(!Regex.IsMatch(language??"","^[a-z]{2,4}$"))return 0;
   int recovered=0;
   foreach(var span in spans.OrderByDescending(s=>lines[s.Item2].B-lines[s.Item1].A).Take(5).OrderByDescending(s=>s.Item1)){
    Cancel.ThrowIfCancellationRequested();
    int first=span.Item1,last=span.Item2;
    double a=lines[first].A,b=lines[last].B;
    double lo=Math.Max(0,Math.Floor(a-2)),hi=Math.Min(Song.Duration,Math.Floor(b+2));
    if(hi-lo>29||hi-lo<1)continue;
    Report(76,"Rechecking repeated sounds against the surrounding vocals");
    try{
     string clip="context"+first+".wav";
     SpeechClip(clip,lo,hi);
     Run("whisper-cli.exe","-nfa -dtw small -m "+Q(Engine("lyrics.bin"))+" -l "+language+
      " -t "+AnalysisThreads+" -ojf -sns -mc 0 -bs 5 -bo 5 "+clip);
     var result=Json().Deserialize<Result>(File.ReadAllText(W(clip+".json")));
     var retry=LoopReading(result,lo,hi,a,b,rms,threshold);
     if(retry==null)continue;
     lines.RemoveRange(first,last-first+1);lines.InsertRange(first,retry);recovered++;
    }catch(OperationCanceledException){throw;}
    catch(Exception ex){Cancel.ThrowIfCancellationRequested();if(ex is OutOfMemoryException)throw;}
   }
   return recovered;
  }
  internal static List<Line> LoopReading(Result result,double lo,double hi,double a,double b,List<double> rms,double threshold){
   var aligned=Timing.FromVoice(result,lo,hi,rms,threshold);
   if(aligned==null)return null;
   var retry=new List<Line>();
   var unique=new HashSet<string>();
   foreach(var line in aligned){
    var words=line.Text.Split(' ');
    if(!Timing.Valid(line,words.Length))return null;
    var at=line.Marks.Select(m=>line.A+m*(line.B-line.A)).ToArray();
    int start=Array.FindIndex(at,t=>t>=a);
    if(start<0||at[start]>=b)continue;
    int end=start+1;
    while(end<at.Length&&at[end]<b)end++;
    var row=new Line(at[start],Math.Min(b,line.B),String.Join(" ",words,start,end-start)){Check="Review"};
    if(row.B-row.A<.05||Lyrics.Sparse(row)||end-start>10*(row.B-row.A))return null;
    row.Marks=at.Skip(start).Take(end-start).Select(t=>(t-row.A)/(row.B-row.A)).ToArray();
    retry.Add(row);
    for(int j=start;j<end;j++)unique.Add(VoiceRoom.SingerCredits.Key(words[j]));
   }
   if(unique.Count<3||Lyrics.VocalLoops(retry).Any())return null;
   var tokens=result.transcription.SelectMany(p=>p.tokens).Where(t=>t.t_dtw>=0&&
    lo+t.t_dtw*.01>=a&&lo+t.t_dtw*.01<b&&!t.text.StartsWith("[_")&&Regex.IsMatch(t.text,@"\p{L}")).ToArray();
   if(tokens.Length<3||tokens.Average(t=>t.p)<.55)return null;
   Check(new Project{Duration=hi,Lines=retry});
   return retry;
  }
  List<Line> RetrySection(int index,double a,double b,string lang,List<double> rms,double threshold){
   Report(76,"Listening again to an unclear vocal section");
   int n=(int)Math.Ceiling((b-a)/11.0);
   var clips=new List<string>();var cuts=new List<double>{a};
   for(int i=1;i<n;i++){
    double center=a+i*(b-a)/n;
    int frame=(int)Math.Round(center*20);
    int best=Enumerable.Range(frame-23,47).OrderBy(j=>rms[j]+.5*(rms[j-1]+rms[j+1])+.003*threshold*Math.Abs(j-frame)).First();
    cuts.Add(best*.05);
   }
   cuts.Add(b);
   for(int j=0;j<n;j++){
    var file="retry"+index+"_"+j+".wav";clips.Add(file);
    SpeechClip(file,cuts[j],cuts[j+1]);
   }
   try{
    Run("whisper-cli.exe","-nfa -dtw small -m "+Q(Engine("lyrics.bin"))+" -l "+lang+" -t "+AnalysisThreads+" -ojf -sns -mc 0 -bs 5 -bo 5 "+String.Join(" ",clips));
    var answer=new List<Line>();
    for(int i=0;i<n;i++){
     var r=Json().Deserialize<Result>(File.ReadAllText(W(clips[i]+".json")));
     if(Lyrics.Filler(String.Join(" ",r.transcription.Select(t=>t.text))))continue;
     var group=Timing.FromVoice(r,cuts[i],cuts[i+1],rms,threshold);
     if(group==null||group.Any(Lyrics.Sparse))continue;
     foreach(var line in group){line.Check="Review";answer.Add(line);}
    }
    return answer;
   }catch(Exception){Cancel.ThrowIfCancellationRequested();return null;}
  }
  static IEnumerable<Line> Split(string text,double start,double end,List<double> rms,double threshold){
   if(text.Length<43||end-start<1.25){yield return new Line(start,end,text);yield break;}
   int best=0;double score=double.MaxValue,when=0;
   for(int j=12;j<Math.Min(43,text.Length-9);j++){
    if(text[j]!=' ')continue;
    double t=start+(end-start)*j/text.Length;
    double cost=Math.Abs(j-text.Length/(double)Math.Ceiling(text.Length/42.0))*.19;
    if(",!?;.:".Contains(text[j-1]))cost-=3;
    int mid=(int)(t*20),win=0;
    for(int r=Math.Max(0,mid-9);r<Math.Min(mid+10,rms.Count);r++)if(rms[r]<threshold && Math.Abs(r-mid)<Math.Abs(win-mid))win=r;
    if(win!=0){cost-=1.8;t=win*.05;}
    if(cost<score && t>start+.38 && t<end-.38){score=cost;best=j;when=t;}
   }
   if(best==0){best=Math.Min(39,text.Length/2);when=start+(end-start)*best/text.Length;}
   yield return new Line(start,when,text.Substring(0,best).Trim());
   foreach(var l in Split(text.Substring(best).Trim(),when,end,rms,threshold))yield return l;
  }
  public void Render(Project p,int initial){
   if(p.NoVideo)throw new InvalidOperationException("Choose a video to render.");
   if(p.Pending)throw new InvalidOperationException("Find original lyrics or import an LRC before rendering.");
   if(p.Lines.Count>0)Check(p);Song=p;
   string stem=SongName.Stem(p.Artist,p.Title);
   if(stem!=p.AudioStem&&File.Exists(p.PathFor("Instrumental.mp3"))){
    string target=Path.Combine(p.Folder,stem+".mp3");
    string vocals=Path.Combine(p.Folder,stem+" - A Cappella.mp3");
    if(!File.Exists(target)&&(!(p.ACappella||p.LiveAudio)||!File.Exists(vocals))){
     SafeFiles.Copy(p.ForListening("Instrumental.mp3"),target,Cancel);
     if(p.ACappella||p.LiveAudio)SafeFiles.Copy(p.PathFor("ACappella.mp3"),vocals,Cancel);
     p.AudioStem=stem;p.VideoCopy=p.VocalCopy=p.FullCopy=0;
    }
   }
   p.NamedVideo=true;p.Save();Work=Temp();
   string outfile=p.PathFor("Karaoke.mp4");string tmp=p.PathFor("export-"+Guid.NewGuid().ToString("N")+".mp4");
   try{
    Report(initial,"Designing the lyric video");
    SafeFiles.Retry("Preparing lyric video",p.Folder,()=>{Video.Design(p,Work);return true;},Cancel);
    SafeFiles.Copy(p.ForListening(p.VocalsOnly?"ACappella.mp3":"Instrumental.mp3"),W("audio.mp3"),Cancel);
    int height=p.Height==720?720:1080;double total=p.Duration+3;
    string transpose=VoiceRoom.SongKey.Filter(p.Transpose);
    const string cpu="libx264 -threads 5 -preset veryfast -tune stillimage -x264-params aq-mode=3 -crf 18";
    string hardware=VoiceRoom.LiveLyricsPane.ProbeVideo(height*16/9,height,Cancel);
    // Repeat the already decoded static textures. Keep rotation, moving
    // lights, lyric timing and encoding downstream at the original 24 fps.
    string args="-progress pipe:1 -nostats -framerate 24 -i background.png -f mp3 -i audio.mp3 -i aura.png -i violet.png -framerate 24 -i rim.png"+
                " -filter_complex_threads 2 -filter_complex \"[4:v]format=rgba,loop=loop=-1:size=1:start=0,rotate=0.37*t:fillcolor=none[rim];"+
                "[0:v]format=yuv420p,loop=loop=-1:size=1:start=0[bg];[bg][2:v]overlay=x='-592+285*sin(t*0.46)':y='-197+350*cos(t*0.49)':eval=frame[left];"+
                "[left][3:v]overlay=x='1050+276*cos(t*0.43)':y='-177+348*sin(t*0.48)':eval=frame[lit];"+
                "[lit][rim]overlay=700:27,scale=-2:"+height+",setsar=1,ass=words.ass,format=yuv420p[video]\" -map \"[video]\" -map 1:a -af "+transpose+"asetpts=N/SR/TB,adelay=3000:all=1,volume="+(p.KeepVocals||p.VocalsOnly?"1":"0.95")+" -c:a aac -b:a 256k -c:v ";
    string tail=" -t "+F(total)+" -movflags +faststart movie.mp4";
    int pc=0;
    Action<string> update=s=>{
     long n;
     if(s.StartsWith("out_time_us=")&&long.TryParse(s.Substring(12),out n)){
      pc=(int)Math.Max(pc,Math.Min(100,n/10000.0/total));
      Report(initial+(99-initial)*pc/100,"Rendering video · "+VoiceRoom.LiveLyricsPane.CodecName(hardware)+" · "+pc+"%");
     }
    };
    try{FF(args+(hardware??cpu)+tail,update);}
    catch(Exception failure){
     Cancel.ThrowIfCancellationRequested();
     if(hardware==null||!failure.Message.StartsWith("ffmpeg.exe failed",StringComparison.OrdinalIgnoreCase))throw;
     hardware=null;
     FF(args+cpu+tail,update);
    }
    if(new FileInfo(W("movie.mp4")).Length<2000)throw new Exception("No video frames were written.");
    Cancel.ThrowIfCancellationRequested();Report(99,"Saving video");
    SafeFiles.Copy(W("movie.mp4"),tmp,Cancel);
    if(p.Dual)AlternateVideo(p,false,transpose,total);
    if(p.ACappella&&!p.VocalsOnly)AlternateVideo(p,true,transpose,total);
    string published=SafeFiles.PublishVideo(tmp,outfile,SongName.Stem(p.Artist,p.Title)+(p.VocalsOnly?" - A Cappella":p.ExplicitVocalName&&p.KeepVocals?" - With Vocals":""));
    if(published!=outfile){
     int suffix=int.Parse(Regex.Match(Path.GetFileName(published),@"\((\d+)\)\.mp4$").Groups[1].Value);
     p.VideoCopy=suffix;p.Save();
     try{File.SetLastWriteTimeUtc(published,DateTime.UtcNow);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    Report(100,p.CompletedMessage);
   }finally{SafeFiles.Discard(tmp);Cleanup(Work);}
  }
  // Reuse the exact rendered frames, timing, key and three-second count-in.
  void AlternateVideo(Project p,bool solo,string transpose,double total){
   Report(99,solo?"Adding the isolated singer to the practice video":"Adding the original vocals to the second video");
   string temp=p.PathFor("alternate-"+Guid.NewGuid().ToString("N")+".mp4");
   try{
    string name=solo?"singer":"original";
    SafeFiles.Copy(p.PathFor(solo?"ACappella.mp3":"Original.singlight.mp3"),W(name+".mp3"),Cancel);
    FF("-i movie.mp4 -f mp3 -i "+name+".mp3 -map 0:v:0 -map 1:a:0 -c:v copy -af "+transpose+"asetpts=N/SR/TB,adelay=3000:all=1 -c:a aac -b:a 256k -t "+F(total)+" -movflags +faststart "+name+".mp4");
    if(new FileInfo(W(name+".mp4")).Length<2000)throw new IOException("No "+name+" video was written.");
    SafeFiles.Copy(W(name+".mp4"),temp,Cancel);
    Cancel.ThrowIfCancellationRequested();
    string target=p.PathFor(solo?"ACappella.mp4":"WithVocals.mp4");
    string written=SafeFiles.PublishVideo(temp,target,SongName.Stem(p.Artist,p.Title)+(solo?" - A Cappella":" - With Vocals"));
    if(written!=target){
     int copy=int.Parse(Regex.Match(Path.GetFileName(written),@"\((\d+)\)\.mp4$").Groups[1].Value);
     if(solo)p.VocalCopy=copy;else p.FullCopy=copy;
     p.Save();
    }
   }finally{SafeFiles.Discard(temp);}
  }
 }
}
