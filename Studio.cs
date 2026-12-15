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
  public Line() {}
  public Line(double a,double b,string text) {A=a;B=b;Text=text;}
 }
 public class Project {
  public string Title,Artist,Original,Hash,Theme;
  public double Duration;
  public int Height=1080;
  public List<Line> Lines=new List<Line>();
  [ScriptIgnore] public string Folder;
  public string PathFor(string name){return Path.Combine(Folder,name);}
  public static Project Open(string file){
   var p=Studio.Json().Deserialize<Project>(File.ReadAllText(file));
   p.Folder=Path.GetDirectoryName(Path.GetFullPath(file));
   if(!File.Exists(p.PathFor("Instrumental.mp3")) || p.Duration<=0 || p.Duration>7200 || p.Lines==null)throw new Exception("Choose a Singlight project with its original Instrumental.mp3.");
   p.Original=""; // Never follow paths stored by an untrusted project.
   return p;
  }
  public void Save(){
   string src=Original;Original="";
   try{Studio.Write(PathFor("Song.singlight"),Studio.Json().Serialize(this));}finally{Original=src;}
   var b=new StringBuilder();
   for(int i=0;i<Lines.Count;i++){var l=Lines[i];
    b.AppendLine("["+Studio.Clock(l.A)+"]"+l.Text);
    if(l.B+.3<(i+1<Lines.Count?Lines[i+1].A:Duration))b.AppendLine("["+Studio.Clock(l.B)+"]");
   }
   Studio.Write(PathFor("Lyrics.lrc"),b.ToString());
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
  public static void Commit(string src,string f){if(File.Exists(f))File.Replace(src,f,null);else File.Move(src,f);}
  public static void Write(string f,string text){string t=f+"."+Guid.NewGuid().ToString("N")+".tmp";File.WriteAllText(t,text,new UTF8Encoding(false));Commit(t,f);}
  public static string Hash(string f){using(var sha=System.Security.Cryptography.SHA256.Create())using(var s=File.OpenRead(f))return BitConverter.ToString(sha.ComputeHash(s)).Replace("-","");}
  public static List<Line> Import(string path,double duration){
   string content=File.ReadAllText(path);
   var result=new List<Line>();int offset=0;
   var off=Regex.Match(content,@"(?i)\[offset:([+-]?\d+)\]");if(off.Success)int.TryParse(off.Groups[1].Value,out offset);
   foreach(string row in content.Split('\n')){
    var matches=Regex.Matches(row,@"\[(\d+:\d{1,2}(?:[.,]\d+)?)\]");
    if(matches.Count==0)continue;
    var end=matches[matches.Count-1];string txt=Regex.Replace(row.Substring(end.Index+end.Length),@"<\d+:\d+[.]\d+>","").Trim();
    foreach(Match m in matches){double t=Math.Max(0,Parse(m.Groups[1].Value)-offset/1000.0);if(t<duration)result.Add(new Line(t,0,txt));}
   }
   var a=result.OrderBy(x=>x.A).GroupBy(x=>Math.Round(x.A,2)).Select(g=>g.OrderByDescending(x=>x.Text.Length).First()).ToList();
   for(int i=0;i<a.Count;i++)a[i].B=Math.Min(i+1<a.Count?a[i+1].A:duration,a[i].A+Math.Max(5,Math.Min(11,a[i].Text.Length*.19)));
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
  public CancellationToken Cancel;
  public string Work;
  public Project Song;
  public static string Temp(){var s=Path.Combine(Path.GetTempPath(),"Singlight-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(s);return s;}
  public static void Cleanup(string dir){
   if(!String.IsNullOrEmpty(dir)&&Path.GetDirectoryName(dir)==Path.GetTempPath().TrimEnd('\\')&&Regex.IsMatch(Path.GetFileName(dir),@"^Singlight-[0-9a-f]{32}$"))
   try{Directory.Delete(dir,true);}catch(IOException){}catch(UnauthorizedAccessException){}
  }
  public string W(string s){return Path.Combine(Work,s);}
  public string Run(string exe,string args,Action<string> progress=null){
   Cancel.ThrowIfCancellationRequested();var log=new StringBuilder();
   var start=new ProcessStartInfo(Engine(exe),args){WorkingDirectory=Work,CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
   using(var proc=new Process{StartInfo=start}){
    DataReceivedEventHandler recv=(o,e)=>{if(e.Data==null)return;lock(log){log.AppendLine(e.Data);if(log.Length>32000)log.Remove(0,8000);if(progress!=null)progress(e.Data);}};
    proc.OutputDataReceived+=recv;proc.ErrorDataReceived+=recv;
    proc.Start();proc.BeginOutputReadLine();proc.BeginErrorReadLine();
    while(!proc.WaitForExit(200)){if(Cancel.IsCancellationRequested){try{proc.Kill();}catch(InvalidOperationException){}break;}}
    proc.WaitForExit();Cancel.ThrowIfCancellationRequested();
    if(proc.ExitCode!=0){var msg=log.ToString().Trim();if(msg.Length>540)msg=msg.Substring(msg.Length-540);
     throw new Exception(exe+" failed ("+proc.ExitCode+"). "+(msg.Length>0?msg:"Check that all engine files were extracted and the Visual C++ x64 runtime is installed."));}
   }
   return log.ToString();
  }
  public string FF(string args,Action<string> progress=null){return Run("ffmpeg.exe","-nostdin -y -hide_banner -loglevel error "+args,progress);}
  const string Raw="-f s16le -ar 44100 -ac 2 -i ";
  public void Separate(string file,string output,bool hq,string lang,string lrc,string theme,int height){
   if(!File.Exists(file)||!String.Equals(Path.GetExtension(file),".mp3",StringComparison.OrdinalIgnoreCase))throw new Exception("Select an MP3 recording first.");
   Work=Temp();
   try{
    Report(1,"Reading the selected MP3");
    File.Copy(file,W("input.mp3"));
    string sig=Hash(W("input.mp3"));
    string meta=Run("ffmpeg.exe","-nostdin -y -hide_banner -protocol_whitelist file,pipe -f mp3 -i input.mp3 -map 0:a:0 -vn -ar 44100 -ac 2 -f s16le mix.pcm");
    double duration=new FileInfo(W("mix.pcm")).Length/176400.0;
    if(duration<1||duration>7200)throw new Exception("Please select a song between 1 second and 2 hours.");
    var title=Regex.Match(meta,@"(?im)^\s*title\s*:\s*(.+)$").Groups[1].Value.Trim();
    var artist=Regex.Match(meta,@"(?im)^\s*artist\s*:\s*(.+)$").Groups[1].Value.Trim();
    if(title.Length==0)title=Path.GetFileNameWithoutExtension(file);
    string name=Path.GetFileNameWithoutExtension(file);if(name.Length>58)name=name.Substring(0,58);
    string stem=Path.Combine(output,name.TrimEnd(' ','.')+" - Karaoke"),folder=stem;
    for(int n=2;Directory.Exists(folder)||File.Exists(folder);n++)folder=stem+" ("+n+")";
    Directory.CreateDirectory(folder);
    Song=new Project{Original=file,Hash=sig,Title=title,Artist=artist,Duration=duration,Folder=folder,Theme=theme,Height=height};
    try{FF("-protocol_whitelist file,pipe -f mp3 -i input.mp3 -map 0:v:0 -an -frames:v 1 -vf scale=640:640:force_original_aspect_ratio=increase,crop=640:640 cover.png");if(File.Exists(W("cover.png")))File.Copy(W("cover.png"),Song.PathFor("Cover.png"));}catch(Exception){Cancel.ThrowIfCancellationRequested();}
    if(lrc!=null){
     if(Path.GetDirectoryName(lrc)==Path.Combine(Home,"timings") && Path.GetFileNameWithoutExtension(lrc)!=sig)throw new Exception("This recording changed. Choose the MP3 again before using its saved lyrics.");
     Song.Lines=Import(lrc,duration);
    }
    Report(3,"Separating vocals and instruments");
    Run("Separate.exe",Q(Work)+(hq?" hq":""),s=>{int n;if(int.TryParse(s,out n))Report(3+54*n/100,"Separating vocals   ·   "+n+"%");});
    if(new FileInfo(W("back.pcm")).Length!=new FileInfo(W("mix.pcm")).Length)throw new Exception("The audio length changed during separation.");
    FF(Raw+"back.pcm -codec:a libmp3lame -b:a 320k instrumental.mp3");
    File.Copy(W("instrumental.mp3"),Song.PathFor("Instrumental.mp3"));
    SaveWave();
    if(lrc==null){Report(58,"Finding vocal phrases");Song.Lines=Transcribe(lang);}
    Song.Save();
   }finally{Cleanup(Work);}
  }
  void SaveWave(){
   var bars=new byte[220];using(var f=new BinaryReader(File.OpenRead(W("back.pcm")))){
    long count=f.BaseStream.Length/4;
    for(int i=0;i<bars.Length;i++){
     long end=count*(i+1)/bars.Length;double sum=0;int n=0;
     while(f.BaseStream.Position/4<end){double x=f.ReadInt16();double y=f.ReadInt16();sum+=x*x+y*y;n+=2;}
     bars[i]=(byte)Math.Min(255,Math.Sqrt(sum/Math.Max(1,n))/40);
    }
   }
   File.WriteAllBytes(Song.PathFor("Wave.dat"),bars);
  }
  public class Span {public int from,to;}
  public class Phrase {public string text;public Span offsets;}
  public class Result {public List<Phrase> transcription;}
  List<Line> Transcribe(string language){
   if(!Regex.IsMatch(language,@"^[a-z]{2,4}$"))throw new Exception("Choose a valid language.");
   FF(Raw+"voice.pcm -ar 16000 -ac 1 -af highpass=f=90,volume=1.4 -f s16le speech.raw");
   var rms=new List<double>();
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
   var lines=new List<Line>();var clips=new List<string>();var times=new List<double>();
   for(int k=0;k<sections.Count;k++){
    var sec=sections[k];double a=Math.Max(0,(sec.Item1-6)*.05),b=Math.Min(Song.Duration,(sec.Item2+10)*.05);
    if(k>0)a=Math.Max(a,(sections[k-1].Item2+1)*.05);
    if(k+1<sections.Count)b=Math.Min(b,sections[k+1].Item1*.05);
    var name="take"+k+".wav";times.Add(a);
    FF("-f s16le -ar 16000 -ac 1 -ss "+F(a)+" -i speech.raw -t "+F(b-a)+" "+name);
    clips.Add(name);
   }
   int part=0;Report(59,"Listening to the vocal track");
   Run("whisper-cli.exe","-m "+Q(Engine("lyrics.bin"))+" -l "+language+" -t "+Math.Min(6,Math.Max(1,Environment.ProcessorCount-2))+" -ojf -pp -ml 180 -sow -sns -mc 0 -bs 5 -bo 5 "+string.Join(" ",clips),s=>{
    if(s.Contains("processing '"))part=Math.Min(part+1,clips.Count);
    var m=Regex.Match(s,@"progress =\s*(\d+)%");if(m.Success){int pc=(Math.Max(0,part-1)*100+int.Parse(m.Groups[1].Value))/clips.Count;Report(59+pc*19/100,"Transcribing lyrics   ·   "+pc+"%");}
   });
   for(int k=0;k<clips.Count;k++){
    double a=times[k],limit=Math.Min(Song.Duration,(sections[k].Item2+10)*.05);
    if(k+1<sections.Count)limit=Math.Min(limit,sections[k+1].Item1*.05);
    var result=Json().Deserialize<Result>(File.ReadAllText(W(clips[k]+".json")));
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
   return lines;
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
   Check(p);Song=p;p.Save();Work=Temp();
   string outfile=p.PathFor("Karaoke.mp4");string tmp=p.PathFor("export-"+Guid.NewGuid().ToString("N")+".mp4");
   try{
    Report(initial,"Designing the lyric video");
    Video.Design(p,Work);
    File.Copy(p.PathFor("Instrumental.mp3"),W("audio.mp3"));
    int height=p.Height==720?720:1080;double total=p.Duration+3;
    string args="-progress pipe:1 -nostats -loop 1 -framerate 24 -i background.png -f mp3 -i audio.mp3 -map 0:v -map 1:a -vf \"scale=-2:"+height+",setsar=1,ass=words.ass,format=yuv420p\" -af adelay=3000:all=1,volume=0.95 -c:a aac -b:a 256k -c:v libx264 -threads 5 -preset veryfast -tune stillimage -crf 18 -t "+F(total)+" -movflags +faststart movie.mp4";
    FF(args,s=>{long n;if(s.StartsWith("out_time_us=")&&long.TryParse(s.Substring(12),out n)){int pc=(int)Math.Max(0,Math.Min(100,n/10000.0/total));Report(initial+(99-initial)*pc/100,"Rendering video   ·   "+pc+"%");}});
    if(new FileInfo(W("movie.mp4")).Length<2000)throw new Exception("No video frames were written.");
    Cancel.ThrowIfCancellationRequested();File.Copy(W("movie.mp4"),tmp);Commit(tmp,outfile);Report(100,"Ready   ·   Video and backing track saved");
   }finally{if(File.Exists(tmp))File.Delete(tmp);Cleanup(Work);}
  }
 }
}
