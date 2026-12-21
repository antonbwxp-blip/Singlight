using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;

namespace Singlight {
 // Read-only alternative mix. Always use Project.PathFor for project writes,
 // cleanup and identity. Custom replacements invalidate the old link.
 internal sealed class LocalUltra {
    internal readonly string Bed,Wave;
    readonly string folder,identity;
    LocalUltra(Project p){
        string path=Path.GetFullPath(p.PathFor("Song.singlight")).ToUpperInvariant();
        string key;
        using(var hash=SHA256.Create())key=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(path+"\n"+p.Hash))).Replace("-","");
        folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Ultra",key);
        Bed=Path.Combine(folder,"Instrumental.mp3");Wave=Path.Combine(folder,"Wave.dat");
        identity=Path.Combine(folder,"Track.txt");
    }
    static bool Plain(string path){return (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;}
    internal static LocalUltra Find(Project p){
        if(p.KeepVocals||p.VocalsOnly||p.UltraRemoval||String.IsNullOrEmpty(p.Hash))return null;
        try{
            var local=new LocalUltra(p);
            if(!File.Exists(local.identity)||new FileInfo(local.identity).Length>400||!Plain(Path.GetDirectoryName(local.folder))||
                !Plain(local.folder)||!Plain(local.Bed)||!Plain(local.Wave)||!Plain(local.identity))return null;
            string[] keys=File.ReadAllLines(local.identity);
            if(keys.Length==3&&keys[0]==Studio.Hash(p.PathFor("Instrumental.mp3"))&&keys[1]==Studio.Hash(local.Bed)&&keys[2]==Studio.Hash(local.Wave))return local;
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return null;
    }
    internal void Forget(){
        if(!Plain(Path.GetDirectoryName(folder))||!Plain(folder))return;
        foreach(string p in new[]{Bed,Wave,identity})if(File.Exists(p)&&Plain(p))File.Delete(p);
        if(Directory.GetFileSystemEntries(folder).Length==0)Directory.Delete(folder,false);
    }
 }
}
