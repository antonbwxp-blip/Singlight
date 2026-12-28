using System;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Singlight {
 internal sealed class TrackLink {
    internal string Source,Site,Home,Destination;
    public string LyricsText;
    internal byte[] Artwork;
    public string Launch{get{return Home;}}
    internal bool CreatorExport{get{return Site=="Suno"||Site=="Mureka";}}
    internal static TrackLink Backup(TrackLink current){
        if(current==null||current.CreatorExport)return null;
        var clean=Parse(current.Source);
        if(clean==null||clean.Source!=current.Source)return null;
#if CONVERTER_CHECK
        string name,home;
        if(clean.Site=="YouTube"){
            if(current.Site=="YouTube"){name="ClipToMP3";home="https://cliptomp3.app/en/youtube-to-mp3/";}
            else if(current.Site=="ClipToMP3"){name="LinkToKeep";home="https://linktokeep.com/youtube-to-mp3/";}
            else return null;
        }else{
            if(current.Site=="SpotiSaver"){name="SpotMate";home="https://spotmate.online/";}
            else if(current.Site=="SpotMate"){name="SpotiDown";home="https://spotidown.com/spotify-track-downloader/";}
            else return null;
        }
        return new TrackLink{Source=clean.Source,Site=name,Home=home,Destination=home};
#else
        // Never promote a converter solely because its page loads. The live
        // check must complete an unattended import and verify the audio.
        return null;
#endif
    }
    public static TrackLink Parse(string raw){
        string s=(raw??"").Trim();
        if(s.Length==0||s.Length>2048||s.Contains("\\")||Regex.IsMatch(s,@"\s"))return null;
        if(s.StartsWith("spotify:track:",StringComparison.OrdinalIgnoreCase))s="https://open.spotify.com/track/"+s.Substring(14);
        if(s.IndexOf("://",StringComparison.Ordinal)<0)s="https://"+s;
        Uri url;
        if(!Uri.TryCreate(s,UriKind.Absolute,out url)||url.UserInfo!=""||!url.IsDefaultPort||(url.Scheme!="https"&&url.Scheme!="http"))return null;
        string host=url.IdnHost.ToLowerInvariant(),path=url.AbsolutePath.TrimEnd('/');
        if(host=="suno.com"||host=="www.suno.com"||host=="mureka.ai"||host=="www.mureka.ai"){
            bool suno=host.EndsWith("suno.com",StringComparison.Ordinal);
            if(suno){
                Guid id;
                if(path.StartsWith("/song/",StringComparison.Ordinal)&&Guid.TryParseExact(path.Substring(6),"D",out id)&&id!=Guid.Empty)
                    path="/song/"+id.ToString("D");
                else if(!Regex.IsMatch(path,@"^/s/[A-Za-z0-9_-]{6,64}$"))return null;
            }else if(!Regex.IsMatch(path,@"^/song-detail/(?:[0-9]{6,24}|[A-Za-z0-9_-]{16,64})$"))return null;
            string page="https://murekadownloader.com/"+(suno?"media/suno-music-downloader":"");
            return new TrackLink{Site=suno?"Suno":"Mureka",Home=page,Destination=page,
                Source=(suno?"https://suno.com":"https://www.mureka.ai")+path};
        }
        if(host=="open.spotify.com"){
            string id=Regex.Match(path,@"^/(?:intl-[\w-]+/)?(?:embed/)?track/([0-9A-Za-z]{22})$").Groups[1].Value;
            if(id=="")return null;
            return new TrackLink{Source="https://open.spotify.com/track/"+id,Site="SpotiSaver",Home="https://spotisaver.net/",Destination="https://spotisaver.net/en/track/"+id};
        }
        string video="";
        if(host=="youtu.be")video=path.TrimStart('/');
        else if(host=="youtube.com"||host=="www.youtube.com"||host=="m.youtube.com"||host=="music.youtube.com"){
            if(path=="/watch"&&Regex.Matches(url.Query,@"[?&]v=").Count!=1)return null;
            video=path=="/watch"?Regex.Match(url.Query,@"(?:[?&])v=([^&]*)").Groups[1].Value:Regex.Match(path,@"^/(?:embed|shorts|live)/([^/]+)$").Groups[1].Value;
        }
        if(!Regex.IsMatch(video,@"^[A-Za-z0-9_-]{11}$"))return null;
        return new TrackLink{Source="https://www.youtube.com/watch?v="+video,Site="YouTube"};
    }
 }
 // Keep only canonical links already handled in this maker session.
 internal sealed class LinkHistory {
    readonly HashSet<string> handled=new HashSet<string>(StringComparer.Ordinal);
    internal bool Accept(TrackLink link,bool manual){
        return link!=null&&(handled.Add(link.Source)||manual);
    }
 }
 // Watch the selected Downloads folder only during an external browser fallback.
 // Require a stable size, a closed writer and a positive choice before import.
 internal class Downloads {
    public static string Imports(){return VoiceRoom.Preferences.DataPath("Imports",Path.Combine(Folder(),"Singlight"));}
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id,uint flags,IntPtr token,out IntPtr path);
    public static string Folder(){
        Guid id=new Guid("374DE290-123F-4565-9164-39C4925E467B");IntPtr ptr;
        if(SHGetKnownFolderPath(ref id,0,IntPtr.Zero,out ptr)==0){
            try{return Marshal.PtrToStringUni(ptr);}finally{Marshal.FreeCoTaskMem(ptr);}
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
    }
    readonly string root;
    readonly Dictionary<string,string> original;
    Dictionary<string,string> previous;
    public Downloads(string directory){root=directory;original=previous=Read();}
    Dictionary<string,string> Read(){
        var files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        try{
            foreach(string path in Directory.EnumerateFiles(root,"*.mp3")){
                if(!path.EndsWith(".mp3",StringComparison.OrdinalIgnoreCase))continue;
                try{
                    var info=new FileInfo(path);
                    if(info.Length>0&&(info.Attributes&FileAttributes.ReparsePoint)==0)files[path]=info.LastWriteTimeUtc.Ticks+"-"+info.Length;
                }catch(IOException){}
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return files;
    }
    public List<string> Ready(){
        var now=Read();var result=new List<string>();
        foreach(var item in now){
            string a,b;
            if(original.TryGetValue(item.Key,out a)&&a==item.Value)continue;
            if(!previous.TryGetValue(item.Key,out b)||b!=item.Value)continue;
            try{using(var f=File.Open(item.Key,FileMode.Open,FileAccess.Read,FileShare.Read)){if(f.Length>0)result.Add(item.Key);}}
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        previous=now;return result;
    }
 }
}
