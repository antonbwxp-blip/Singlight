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
 internal static class CrashReports {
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
    internal static void UiTick(){Volatile.Write(ref lastUiTick,Environment.TickCount);}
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
                            if(length!=48&&length!=60)continue;
                            record=new int[length/4];
                            for(int i=0;i<record.Length;i++)record[i]=reader.ReadInt32();
                        }
                        if(record[0]!=Signature||!Enum.IsDefined(typeof(Activity),record[5]))continue;
                        if(Write("Unexpected exit",record,null)){
                            Recovered=true;File.Delete(file);
                        }
                    }catch(Exception){ /* Open in another instance or incomplete write. */ }
                }
                started=(uint)Environment.TickCount;UiTick();jobState=JobState();
                marker=new FileStream(Path.Combine(path,"session-"+Guid.NewGuid().ToString("N")+".pending"),
                    FileMode.CreateNew,FileAccess.Write,FileShare.Read);
                Mark(Activity.Starting);Checkpoint();
                timer=new Timer(_=>Checkpoint(),null,2000,2000);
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
        return record;
    }
    static void Checkpoint(){
        lock(gate){
            if(marker==null)return;
            try{
                var record=Snapshot();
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
    static bool Write(string category,int[] data,Exception error){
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
            if(error==null)text.AppendLine("The previous process closed without a normal shutdown. The cause is unknown.");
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
