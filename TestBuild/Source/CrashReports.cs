using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace VoiceRoom {
 internal enum Activity {
    Starting, CreateKaraoke, RecordTab, PreviewTrack, Recording, LiveLyrics,
    LoadingSong, PlayingLyrics, PlayingSelection, RecordingLyrics, Closing
 }
 // The heartbeat contains numbers only. No audio, words, song names, device
 // names, file paths, command lines or exception messages go into reports.
 internal static partial class CrashReports {
    internal enum Step {AssignMe=1,AssignSecond,Swap,SaveStart,SaveDone,SaveFailed,PlanStarted,PlanReady,PlanSkipped,Play,Pause,Observer}
    const int Slots=16,ReportSize=17+Slots*3;
    static readonly object trailLock=new object();
    static readonly int[] ring=new int[Slots*3];
    static int cursor,maxUiGap;
    static bool stalled;
    static volatile bool uiAlive;
    static void ResetTrail(){
        lock(trailLock){
            cursor=maxUiGap=0;uiAlive=stalled=false;Array.Clear(ring,0,ring.Length);
        }
    }
    internal static void Note(Step step,int value=0){
        lock(trailLock){
            ring[cursor++]=unchecked((int)((uint)Environment.TickCount-started));
            ring[cursor++]=(int)step;ring[cursor++]=value;cursor%=ring.Length;
        }
    }
    static void AppendTrail(ref int[] data){
        Array.Resize(ref data,ReportSize);
        if(uiAlive)maxUiGap=Math.Max(maxUiGap,data[12]);
        data[15]=maxUiGap;
        try{using(var p=Process.GetCurrentProcess())data[16]=(int)(p.PrivateMemorySize64/1048576);}catch(Exception){}
        lock(trailLock)for(int i=0;i<ring.Length;i++)data[17+i]=ring[(i+cursor)%ring.Length];
    }
    static void DescribeTrail(StringBuilder text,int[] data){
        if(data.Length!=ReportSize)return;
        text.AppendLine("Peak sampled UI delay (ms)  "+data[15]);
        text.AppendLine("Process private memory (MiB)  "+data[16]);
        text.AppendLine("Recent actions (session ms, action, word count or elapsed ms)");
        for(int i=17;i<data.Length;i+=3)if(Enum.IsDefined(typeof(Step),data[i+1]))
            text.AppendLine("  "+data[i]+"  "+(Step)data[i+1]+"  "+data[i+2]);
    }
    // A windowless instance waits only for this executable and this session.
    // A normal close removes the marker. If both processes are killed, the
    // numeric checkpoint is still readable without an observer result.
    internal static void StartObserver(){
        if(marker==null)return;
        try{
            using(var self=Process.GetCurrentProcess()){
                string id=Path.GetFileNameWithoutExtension(marker.Name).Substring(8);
                TaskbarCursor.Prepare(id);
                RecordingQuiet.Prepare(id);
                var info=new ProcessStartInfo(self.MainModule.FileName,"--watch-session "+self.Id+" "+id){
                    WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory,UseShellExecute=false,
                    CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
                using(var watcher=Process.Start(info))Note(Step.Observer,1);
            }
        }catch(Exception){Note(Step.Observer,0);}
    }
    internal static bool Observe(string[] args){
        if(args.Length==0||args[0]!="--watch-session")return false;
        try{
            int pid;Guid id;
            if(args.Length!=3||!Int32.TryParse(args[1],out pid)||!Guid.TryParseExact(args[2],"N",out id))return true;
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"CrashReports","session-"+id.ToString("N")+".pending");
            if(!File.Exists(path))return true;
            using(var self=Process.GetCurrentProcess())
            using(var parent=Process.GetProcessById(pid)){
                if(self.Id==pid||parent.StartTime>self.StartTime||
                     !String.Equals(parent.MainModule.FileName,self.MainModule.FileName,StringComparison.OrdinalIgnoreCase))return true;
                // Retain the handle before waiting. GetProcessById alone
                // cannot provide ExitCode after Windows removes the process.
                var handle=parent.Handle;
                Thread sounds=null;
                try{sounds=RecordingQuiet.Observe(id.ToString("N"),handle);}
                catch(Exception ex){Trace.WriteLine("Windows sounds unavailable: "+ex.Message);}
                try{TaskbarCursor.Watch(pid,handle,id.ToString("N"));}
                catch(Exception ex){Trace.WriteLine("Taskbar cursor unavailable: "+ex.Message);}
                parent.WaitForExit();
                if(sounds!=null)sounds.Join(3000);
                if(File.Exists(path))File.WriteAllBytes(path+".exit",BitConverter.GetBytes(parent.ExitCode));
            }
        }catch(Exception ex){
#if PARTCHECK
            File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"observer-test.log"),ex.GetType().Name+" "+ex.HResult);
#endif
        }
        return true;
    }
    static string ExitNote(string path){
        try{
            if(new FileInfo(path+".exit").Length!=4)return null;
            uint code=BitConverter.ToUInt32(File.ReadAllBytes(path+".exit"),0);
            string hint=code==0xc0000005?" (access violation)":code==0xc00000fd?" (stack overflow)":
                code==0xe0434352?" (CLR exception)":code==0xc0000409?" (fail-fast)":code==0xc000013a?" (control event)":"";
            return "Windows process exit code  0x"+code.ToString("X8")+hint;
        }catch(Exception){return null;}
    }
    const int Signature=0x534C5231;
    const int Limit=12;
    static readonly object gate=new object();
    static readonly Version version=typeof(CrashReports).Assembly.GetName().Version;
    static FileStream marker;
    static Timer timer;
    static int[] state;
    static string folder;
    static bool fatal;
    static uint started;
    static int lastUiTick,jobState;
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool IsProcessInJob(IntPtr process,IntPtr job,out bool member);
    static int JobState(){
        try{
            bool member;
            using(var p=Process.GetCurrentProcess()){
                if(IsProcessInJob(p.Handle,IntPtr.Zero,out member))return member?1:0;
            }
        }catch(Exception){ }
        return -1;
    }
    internal static void UiTick(){uiAlive=true;Volatile.Write(ref lastUiTick,Environment.TickCount);}
    internal static bool Recovered{get;private set;}
    internal static string Folder{get{return folder;}}
    internal static bool Available{get{return marker!=null;}}
    internal static void Begin(string path){
        lock(gate){
            if(marker!=null)return;
            try{
                folder=path;Directory.CreateDirectory(path);Recovered=fatal=false;
                // Another running instance keeps its marker locked.
                foreach(var file in Directory.GetFiles(path,"session-*.pending")){
                    Guid id;
                    if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file).Substring(8),"N",out id))continue;
                    try{
                        int[] record;
                        using(var reader=new BinaryReader(new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.None))){
                            // Preview 5 and older wrote a 12-field checkpoint.
                            long length=reader.BaseStream.Length;
                            if(length!=48&&length!=60&&length!=ReportSize*4)continue;
                            record=new int[length/4];
                            for(int i=0;i<record.Length;i++)record[i]=reader.ReadInt32();
                        }
                        if(record[0]!=Signature||!Enum.IsDefined(typeof(Activity),record[5]))continue;
                        if(Write("Unexpected exit",record,null,ExitNote(file))){
                            Recovered=true;File.Delete(file);Singlight.SafeFiles.Discard(file+".exit");
                        }
                    }catch(Exception){ /* Open in another instance or incomplete write. */ }
                }
                started=(uint)Environment.TickCount;UiTick();jobState=JobState();ResetTrail();
                marker=new FileStream(Path.Combine(path,"session-"+Guid.NewGuid().ToString("N")+".pending"),
                    FileMode.CreateNew,FileAccess.Write,FileShare.Read);
                Mark(Activity.Starting);Checkpoint();
                timer=new Timer(_=>Checkpoint(),null,1000,1000);
            }catch(Exception){ /* Diagnostics must never block startup. */ }
        }
    }
    internal static void Mark(Activity phase,double seconds=0,int word=-1,int count=0,bool full=false){
        if(marker==null)return;
        int at=(int)Math.Max(0,seconds);
        var prior=Volatile.Read(ref state);
        if(prior!=null&&prior[5]==(int)phase&&prior[6]==at&&prior[7]==word&&prior[8]==count&&prior[9]==(full?1:0))return;
        Volatile.Write(ref state,new[]{Signature,version.Major,version.Minor,version.Build,version.Revision,(int)phase,at,word,count,full?1:0,0,0,0,0,0});
    }
    static int[] Snapshot(){
        var record=(int[])Volatile.Read(ref state).Clone();
        record[10]=(int)(unchecked((uint)Environment.TickCount-started)/1000);
        record[11]=(int)(DateTime.UtcNow-new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;
        int ui=Volatile.Read(ref lastUiTick);
        record[12]=(int)Math.Min((uint)int.MaxValue,unchecked((uint)(Environment.TickCount-ui)));
        record[13]=(int)(GC.GetTotalMemory(false)/(1024*1024));
        record[14]=jobState;
        AppendTrail(ref record);
        return record;
    }
    static void Checkpoint(){
        lock(gate){
            if(marker==null)return;
            try{
                var record=Snapshot();
                if(record[12]<1500)stalled=false;
                if(uiAlive&&!stalled&&record[12]>=4000&&record[5]!=(int)Activity.Closing){
                    stalled=true;
                    Write("UI unresponsive for at least four seconds",record,null);
                }
                var bytes=new byte[record.Length*4];Buffer.BlockCopy(record,0,bytes,0,bytes.Length);
                marker.Position=0;marker.Write(bytes,0,bytes.Length);marker.Flush();
            }catch(Exception){ }
        }
    }
    internal static bool Log(string category,Exception error,bool terminal=false){
        lock(gate){
            if(fatal)return true;
            if(marker==null)return false;
            try{
                bool ok=Write(category,Snapshot(),error);
                if(ok&&terminal){fatal=true;Close();}
                return ok;
            }catch(Exception){return false;}
        }
    }
    static bool Write(string category,int[] data,Exception error,string exit=null){
        try{
            var last=new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(data[11]);
            var text=new StringBuilder();
            text.AppendLine("Singlight Studio  "+String.Join(".",data.Skip(1).Take(4)));
            text.AppendLine(category);
            text.AppendLine("Last checkpoint (UTC)  "+last.ToString("u",CultureInfo.InvariantCulture));
            text.AppendLine("Session seconds  "+data[10]);
            text.AppendLine("Activity  "+(Activity)data[5]+(data[9]!=0?" (full screen)":""));
            text.AppendLine("Playback seconds  "+data[6]);
            if(data.Length>=15){
                text.AppendLine("Time since UI tick (ms)  "+data[12]);
                text.AppendLine("Managed memory (MiB)  "+data[13]);
                text.AppendLine("Windows job at startup  "+(data[14]<0?"unknown":data[14]==1?"yes":"no"));
            }
            if(data[8]>0)text.AppendLine("Active word  "+(data[7]<0?"between words":(data[7]+1).ToString())+" of "+data[8]);
            text.AppendLine("Windows  "+Environment.OSVersion.Version+"    CLR  "+Environment.Version);
            DescribeTrail(text,data);
            if(category=="Unexpected exit")text.AppendLine(exit??"No exit code available. Both processes may have stopped together.");
            for(int n=0;error!=null&&n<4;n++,error=error.InnerException){
                text.AppendLine(error.GetType().FullName+"  0x"+error.HResult.ToString("X8"));
                var frames=new StackTrace(error,false).GetFrames();
                if(frames==null)continue;
                foreach(var frame in frames.Take(22)){
                    var method=frame.GetMethod();if(method==null||method.DeclaringType==null)continue;
                    text.AppendLine("  "+method.DeclaringType.FullName+"."+method.Name+"  IL "+frame.GetILOffset());
                }
            }
            string name="Singlight-"+last.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N")+".txt";
            File.WriteAllText(Path.Combine(folder,name),text.ToString(),Encoding.UTF8);
            try{
                foreach(var old in new DirectoryInfo(folder).GetFiles("Singlight-*.txt")
                    .Where(f=>System.Text.RegularExpressions.Regex.IsMatch(f.Name,@"^Singlight-\d{8}-\d{6}-[a-f0-9]{32}\.txt$"))
                    .OrderByDescending(f=>f.LastWriteTimeUtc).Skip(Limit))old.Delete();
            }catch(Exception){ }
            return true;
        }catch(Exception){return false;}
    }
    internal static void Close(){
        lock(gate){
            if(timer!=null){timer.Dispose();timer=null;}
            if(marker==null)return;
            try{string file=marker.Name;marker.Dispose();File.Delete(file);}catch(Exception){ }
            marker=null;state=null;
        }
    }
 }
}
