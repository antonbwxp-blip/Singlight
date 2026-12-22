using System;
using System.IO;
using System.Threading;
using System.Text;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Singlight {
 // Work with private drafts, then publish closed files. Never truncate an
 // existing export while another application is using it.
 internal static class SafeFiles {
    internal static bool Locked(Exception e){
        var win=e as Win32Exception;
        int c=win==null?(e.HResult&65535):win.NativeErrorCode;
        return c==32||c==33||c==1224||c==170||c==5||c==1175||c==1176||c==1177||e is UnauthorizedAccessException||
            (e.InnerException!=null&&Locked(e.InnerException));
    }
    internal static T Retry<T>(string operation,string path,Func<T> job,CancellationToken ct=default(CancellationToken)){
        for(int i=0;;i++){
            ct.ThrowIfCancellationRequested();
            try{return job();}
            catch(Exception e){
                if(!(e is IOException||e is UnauthorizedAccessException||e is Win32Exception))throw;
                bool busy=Locked(e);
                if(!busy||i>=10){
                    string tip=busy?"Close any player or preview using the file, or choose a local writable folder and retry.":"Check the path and available disk space.";
                    throw new IOException(operation+" failed.\n\n"+path+"\n\n"+tip+"\n"+e.Message,e);
                }
                if(ct.WaitHandle.WaitOne(Math.Min(850,55<<i)))ct.ThrowIfCancellationRequested();
            }
        }
    }
    internal static void Copy(string src,string dest,CancellationToken ct=default(CancellationToken)){
        Retry("Copying audio or video",src+"\n"+dest,()=>{
            string draft=Path.Combine(Path.GetDirectoryName(dest),Guid.NewGuid().ToString("N")+".part");
            try{
                using(var r=new FileStream(src,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var w=new FileStream(draft,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    long n=r.Length;r.CopyTo(w);
                    if(w.Length!=n||r.Length!=n)throw new IOException("The source changed while it was being copied.");
                }
                File.Move(draft,dest);
                return true;
            }finally{Discard(draft);}
        },ct);
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool MoveFileEx(string existing,string target,int flags);
    internal static void Commit(string temp,string dest){
        Retry("Saving the completed file",dest,()=>{
            // All drafts are on the destination volume. Use a single rename
            // instead of a replace/metadata merge, which can raise 1175.
            if(!MoveFileEx(temp,dest,1|8))throw new Win32Exception(Marshal.GetLastWin32Error());
            return true;
        });
    }
    // Preferences run on the UI thread. Keep an atomic snapshot if the
    // destination is locked instead of sleeping through project-file retries.
    internal static string SettingsInput(string file){
        string pending=file+".next";
        return File.Exists(pending)&&(!File.Exists(file)||File.GetLastWriteTimeUtc(pending)>=File.GetLastWriteTimeUtc(file))?pending:file;
    }
    internal static void WriteSettings(string file,string text,bool force=false){
        string pending=file+".next";
        if(!force&&!File.Exists(pending)&&File.Exists(file)){
            try{if(File.ReadAllText(file)==text)return;}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        string draft=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(draft,text,new UTF8Encoding(false));
            if(MoveFileEx(draft,file,1|8)){Discard(pending);return;}
            var error=new Win32Exception(Marshal.GetLastWin32Error());
            if(!Locked(error))throw error;
            if(!MoveFileEx(draft,pending,1|8))throw new Win32Exception(Marshal.GetLastWin32Error());
        }finally{Discard(draft);}
    }
    internal static void Write(string file,string text){
        if(File.Exists(file)){
            try{if(File.ReadAllText(file)==text)return;}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        string draft=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            Retry("Writing project data",file,()=>{File.WriteAllText(draft,text,new UTF8Encoding(false));return true;});
            Commit(draft,file);
        }finally{Discard(draft);}
    }
    internal static int SaveText(string folder,string file,int version,string text){
        try{Write(Path.Combine(folder,Name(file,version)),text);return version;}
        catch(IOException ex){
            if(!Locked(ex))throw;
            for(int i=2;i<=999;i++){
                string alternative=Path.Combine(folder,Name(file,i));
                if(File.Exists(alternative)||Directory.Exists(alternative))continue;
                using(var f=new FileStream(alternative,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var w=new StreamWriter(f,new UTF8Encoding(false)))w.Write(text);
                return i;
            }
            throw;
        }
    }
    internal static string Name(string name,int index){
        return index<2?name:Path.GetFileNameWithoutExtension(name)+" ("+index+")"+Path.GetExtension(name);
    }
    internal static void Discard(string path){try{if(File.Exists(path))File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}}
    internal static string PublishVideo(string temp,string dest,string stem){
        try{Commit(temp,dest);return dest;}
        catch(IOException ex){
            if(!Locked(ex)||!File.Exists(dest)||!File.Exists(temp))throw;
            string folder=Path.GetDirectoryName(dest),name=stem;
            for(int i=2;i<1000;i++){
                string next=Path.Combine(folder,name+" ("+i+").mp4");
                if(File.Exists(next))continue;
                try{File.Move(temp,next);return next;}
                catch(IOException){if(!File.Exists(next))throw;}
            }
            throw;
        }
    }
 }
}
