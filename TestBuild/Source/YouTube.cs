using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Threading;
using System.Text;
using System.Text.RegularExpressions;

namespace Singlight {
 // Direct imports use one public video URL. Browser cookies, credentials,
 // playlists, third-party plugins and remote scripts are never supplied.
 internal static partial class YouTube {
    const string ExtractorUrl="https://github.com/yt-dlp/yt-dlp/releases/download/2026.12.12/yt-dlp.exe";
    internal const string ExtractorHash="4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6";
    const string RuntimeUrl="https://github.com/denoland/deno/releases/download/v2.9.9/deno-x86_64-pc-windows-msvc.zip";
    const string RuntimeHash="efdeb5d780faba02b4af2dddaaae6b360c188f97f0e43774df56e0240b7aeade";
    internal static readonly string Cache=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Singlight Studio","YouTube","2026.12.12");
    internal static bool Configured{get{return File.Exists(Path.Combine(Cache,"enabled"));}}
    internal static bool Matches(string file,string digest){
        return File.Exists(file)&&String.Equals(Studio.Hash(file),digest,StringComparison.OrdinalIgnoreCase);
    }
    static void GetTool(string address,string filename,string expected,CancellationToken ct,Action<string> note){
        string output=Path.Combine(Cache,filename);
        if(Matches(output,expected))return;
        string tmp=output+"."+Guid.NewGuid().ToString("N")+".part";
        try{
            ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            var request=(HttpWebRequest)WebRequest.Create(address);
            request.UserAgent="SinglightStudio/2.17";request.Timeout=20000;request.ReadWriteTimeout=30000;
            using(ct.Register(request.Abort))
            using(var response=request.GetResponse())
            using(var stream=response.GetResponseStream())
            using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                if(response.ResponseUri.Scheme!="https")throw new IOException("Expected an HTTPS release.");
                var bytes=new byte[81920];long count=0;int n;
                while((n=stream.Read(bytes,0,bytes.Length))>0){
                    ct.ThrowIfCancellationRequested();
                    count+=n;if(count>200L*1024*1024)throw new IOException("Unexpected tool size.");
                    if((count>>20)!=((count-n)>>20))note("Downloading "+filename+"   ·   "+(count>>20)+" MB");
                    file.Write(bytes,0,n);
                }
            }
            if(!Matches(tmp,expected))throw new IOException("The download did not match the expected checksum for "+filename+".");
            SafeFiles.Commit(tmp,output);
        }finally{SafeFiles.Discard(tmp);}
    }
    static void Prepare(string dir,CancellationToken ct,Action<string> note){
        Directory.CreateDirectory(Cache);note("Checking the two YouTube tools...");
        GetTool(ExtractorUrl,"yt-dlp.exe",ExtractorHash,ct,note);
        GetTool(RuntimeUrl,"deno.zip",RuntimeHash,ct,note);
        ct.ThrowIfCancellationRequested();
        SafeFiles.Copy(Path.Combine(Cache,"yt-dlp.exe"),Path.Combine(dir,"yt-dlp.exe"),ct);
        SafeFiles.Copy(Path.Combine(Cache,"deno.zip"),Path.Combine(dir,"deno.zip"),ct);
        if(!Matches(Path.Combine(dir,"yt-dlp.exe"),ExtractorHash)||!Matches(Path.Combine(dir,"deno.zip"),RuntimeHash))
            throw new IOException("A YouTube helper changed. No program was started.");
        using(var z=ZipFile.OpenRead(Path.Combine(dir,"deno.zip"))){
            var entry=z.GetEntry("deno.exe");
            if(entry==null||entry.Length>450L*1024*1024)throw new IOException("Unexpected Deno release.");
            entry.ExtractToFile(Path.Combine(dir,"deno.exe"));
        }
        File.WriteAllText(Path.Combine(Cache,"enabled"),"1");
    }
    internal sealed class Metadata {
        public string id{get;set;} public string artist{get;set;} public string track{get;set;}
        public string uploader{get;set;} public string title{get;set;} public string channel{get;set;}
        public string description{get;set;} public double? duration{get;set;}
        public double? abr{get;set;} public double? tbr{get;set;} public double? asr{get;set;}
        public int? audio_channels{get;set;} public string vcodec{get;set;}
    }
    internal static string Arguments(TrackLink link,string runtime,double minimumRate=0){
        var safe=TrackLink.Parse(link.Source);
        if(safe==null||safe.Site!="YouTube"||safe.Source!=link.Source)throw new ArgumentException("Choose a single YouTube video.");
        string format=minimumRate>0?
            "bestaudio[abr>=?"+Math.Floor(minimumRate).ToString(System.Globalization.CultureInfo.InvariantCulture)+"][asr>=44100][audio_channels>=2]":
            "bestaudio/best[ext=mp4]";
        return "--ignore-config --no-plugin-dirs --no-remote-components --no-js-runtimes --js-runtimes "+Studio.Q("deno:"+runtime)+
            " --encoding utf-8 --no-playlist --no-cache-dir --no-simulate --no-progress --color never --socket-timeout 18 --retries 2 --fragment-retries 2"+
            " --max-filesize 256M --match-filters \"!is_live & duration <= 7200\" --fixup never"+
            " --print-to-file \"%(.{id,title,artist,track,uploader,channel,duration,description,abr,tbr,asr,audio_channels,vcodec})j\" video.json"+
            " -S \"quality,abr,asr,acodec\" -f \""+format+"\" -o \"media.%(ext)s\" -- "+Studio.Q(safe.Source);
    }
    // An enabled importer can also read a known publisher's description if
    // the ordinary page did not contain the text. No media is requested.
    internal static string PublisherDescription(string url,CancellationToken token){
        var link=TrackLink.Parse(url);
        if(link==null||link.Site!="YouTube"||!Configured||!File.Exists(Path.Combine(Cache,"yt-dlp.exe"))||!File.Exists(Path.Combine(Cache,"deno.zip")))return null;
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
            limit.CancelAfter(12000);
            var job=new Studio{Work=Studio.Temp(),Cancel=limit.Token};
            try{
                Prepare(job.Work,job.Cancel,delegate{});
                var args=Arguments(link,job.W("deno.exe"));
                args=args.Substring(0,args.IndexOf(" --no-simulate",StringComparison.Ordinal))+
                    " --skip-download --socket-timeout 7 --retries 0 --no-cache-dir --print-to-file \"%(.{id,description})j\" label.json -- "+Studio.Q(link.Source);
                job.Run(job.W("yt-dlp.exe"),args);
                var file=new FileInfo(job.W("label.json"));
                if(!file.Exists||file.Length>100000)return null;
                var m=Studio.Json().Deserialize<Metadata>(File.ReadAllText(file.FullName).Trim());
                if(m==null||link.Source!="https://www.youtube.com/watch?v="+m.id)return null;
                return Lyrics.VideoSheet(m.description);
            }finally{Studio.Cleanup(job.Work);}
        }
    }
    internal static string Run(TrackLink link,CancellationToken ct,Action<string> note){
        var job=new Studio{Work=Studio.Temp(),Cancel=ct};
        try{
            Prepare(job.Work,ct,note);
            ct.ThrowIfCancellationRequested();
            note("Getting audio for the selected YouTube video...");
            try{
                job.Run(job.W("yt-dlp.exe"),Arguments(link,job.W("deno.exe")));
            }catch(Exception ex){
                ct.ThrowIfCancellationRequested();
                if(Regex.IsMatch(ex.Message,@"(?i)private|unavailable|age.restrict|sign in|members.only"))
                    throw new IOException("This video is unavailable or requires sign-in. Choose a public video or a local file.");
                throw new IOException("YouTube could not supply the audio. Check your connection or choose a local MP3 or WAV.");
            }
            ct.ThrowIfCancellationRequested();note("Checking the video ID and converting the audio to MP3...");
            return ConvertVideo(job,link,Downloads.Imports(),note);
        }finally{Studio.Cleanup(job.Work);}
    }
    // Keep the chosen video's picture even if the audio comparison finds
    // a better encoding. Never use arbitrary URLs from page metadata.
    internal static string CleanTitle(string raw){
        return Lyrics.BaseTitle(raw);
    }
    internal static string LocalCover(string folder,string artist,string title,double length){
        if(String.IsNullOrWhiteSpace(folder)||String.IsNullOrWhiteSpace(artist)||String.IsNullOrWhiteSpace(title)||!(length>0))return null;
        var stem=SongName.Stem(artist,title);
        if(stem.Length>58)stem=stem.Substring(0,58);
        foreach(string suffix in new[]{" - Karaoke"," - Live lyrics"}){
            try{
                var dir=Path.Combine(folder,stem.TrimEnd(' ','.')+suffix);
                string art=Path.Combine(dir,"Cover.png");
                var file=new FileInfo(Path.Combine(dir,"Song.singlight"));
                if(!File.Exists(art)||!file.Exists||file.Length>4000000||
                    (file.Directory.Attributes&FileAttributes.ReparsePoint)!=0||
                    (file.Attributes&FileAttributes.ReparsePoint)!=0||
                    (File.GetAttributes(art)&FileAttributes.ReparsePoint)!=0)continue;
                var p=Studio.Json().Deserialize<Project>(File.ReadAllText(file.FullName));
                if(p!=null&&Math.Abs(p.Duration-length)<=2&&String.Equals(p.Title,title,StringComparison.OrdinalIgnoreCase)&&
                   String.Equals(p.Artist,artist,StringComparison.OrdinalIgnoreCase))return art;
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}
        }
        return null;
    }
    internal static string ProjectCover(Project p){
        string custom=p.PathFor(p.CustomCoverName);
        return File.Exists(custom)?custom:OriginalCover(p);
    }
    internal static string OriginalCover(Project p){
        string path=p.PathFor("Cover.png");
        if(File.Exists(path))return path;
        return LocalCover(Path.GetDirectoryName(p.Folder),p.Artist,p.Title,p.Duration);
    }
    internal static byte[] FetchPicture(string url,CancellationToken token,string accept){
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        var req=(HttpWebRequest)WebRequest.Create(url);
        req.Timeout=req.ReadWriteTimeout=2300;req.AllowAutoRedirect=false;
        req.UserAgent="Singlight Studio";req.Accept=accept;
        const int limit=4*1024*1024;
        using(token.Register(req.Abort))
        using(var res=(HttpWebResponse)req.GetResponse()){
            if(res.StatusCode!=HttpStatusCode.OK||res.ContentLength>limit)return null;
            using(var src=res.GetResponseStream())using(var data=new MemoryStream()){
                byte[] block=new byte[32768];int n;
                while((n=src.Read(block,0,block.Length))>0){
                    token.ThrowIfCancellationRequested();
                    if(data.Length+n>limit)return null;
                    data.Write(block,0,n);
                }
                return data.ToArray();
            }
        }
    }
    internal static byte[] Thumbnail(Studio job,string id,Func<string,CancellationToken,byte[]> fetch){
        if(!Regex.IsMatch(id??"",@"\A[A-Za-z0-9_-]{11}\z"))return null;
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(job.Cancel)){
            limit.CancelAfter(4800);
            foreach(var size in new[]{"maxresdefault","hqdefault"}){
                try{
                    limit.Token.ThrowIfCancellationRequested();
                    var data=fetch("https://i.ytimg.com/vi/"+id+"/"+size+".jpg",limit.Token);
                    if(data==null||data.Length<256||data[0]!=255||data[1]!=216)continue;
                    File.WriteAllBytes(job.W("thumb.jpg"),data);
                    // Decode a single JPEG and discard small placeholder images.
                    job.FF("-protocol_whitelist file,pipe -max_pixels 16777216 -f mjpeg -i thumb.jpg -frames:v 1 -vf \"select='gte(iw,320)*gte(ih,180)',scale=640:640:force_original_aspect_ratio=increase,crop=640:640\" -threads 1 "+size+".png");
                    var file=new FileInfo(job.W(size+".png"));
                    if(file.Exists&&file.Length>0&&file.Length<3000000)return File.ReadAllBytes(file.FullName);
                }catch(Exception){job.Cancel.ThrowIfCancellationRequested();if(limit.IsCancellationRequested)break;}
            }
        }
        return null;
    }
    internal static string AttachCover(Studio job,TrackLink link,Metadata m,string artist,string title,string mp3,
        Func<string,CancellationToken,byte[]> fetch){
        try{
            string local=LocalCover(VoiceRoom.Preferences.Data.Destination,artist,title,m.duration.Value);
            var picture=local!=null&&new FileInfo(local).Length<3000000?File.ReadAllBytes(local):Thumbnail(job,m.id,fetch);
            if(picture==null)return mp3;
            File.WriteAllBytes(job.W("picture.png"),picture);
            job.FF("-protocol_whitelist file,pipe -i "+Studio.Q(mp3)+" -protocol_whitelist file,pipe -f image2 -pattern_type none -i picture.png "+
                "-map 0:a:0 -map 1:v:0 -map_metadata 0 -c copy -id3v2_version 3 -disposition:v:0 attached_pic -metadata:s:v:0 title=Album -metadata:s:v:0 comment=\"Cover (front)\" pictured.mp3");
            string covered=job.W("pictured.mp3");
            if(BrowserRules.ValidMP3(covered)){link.Artwork=picture;return covered;}
        }catch(Exception){job.Cancel.ThrowIfCancellationRequested();}
        return mp3;
    }
    internal static string ConvertVideo(Studio job,TrackLink link,string root,Action<string> compare=null){
        var info=new FileInfo(job.W("video.json"));
        if(!info.Exists||info.Length>100000)throw new IOException("The video was unavailable or exceeded the size or duration limit.");
        var m=Studio.Json().Deserialize<Metadata>(File.ReadAllText(info.FullName).Trim());
        if(m==null||!Regex.IsMatch(m.id??"","^[a-zA-Z0-9_-]{11}$")||link.Source!="https://www.youtube.com/watch?v="+m.id)
            throw new IOException("The returned video ID did not match the link. Import cancelled.");
        var audio=Directory.GetFiles(job.Work,"media.*").Where(x=>Regex.IsMatch(Path.GetFileName(x),@"^media\.(m4a|mp4|opus|webm|aac|ogg|mp3)$")).ToArray();
        if(!m.duration.HasValue||audio.Length!=1||new FileInfo(audio[0]).Length>256L*1024*1024||m.duration>7200||m.duration<1)
            throw new IOException("Expected one audio track up to 256 MB and 2 hours.");
        string raw=SongName.Clean(m.title??m.track??m.id);
        var name=SongName.Parse(raw+".mp3",m.artist,m.track);
        if(String.IsNullOrWhiteSpace(name.Artist))name.Artist=Regex.Replace(m.channel??m.uploader??"Unknown Artist",@" - Topic$","");
        string artist=SongName.Clean(name.Artist),title=SongName.Clean(CleanTitle(name.Title));
        link.LyricsText=Lyrics.VideoSheet(m.description);
        if(compare!=null&&link.LyricsText!=null)VoiceRoom.SingerCredits.Capture(artist,title,m.description);
        string mp3=job.W("validated.mp3");
        job.FF("-protocol_whitelist file,pipe -i "+Studio.Q(audio[0])+" -map 0:a:0 -map_metadata -1 -vn -t 7201 -c:a libmp3lame -q:a 0 -metadata "+
            Studio.Q("artist="+artist)+" -metadata "+Studio.Q("title="+title)+" validated.mp3");
        job.Cancel.ThrowIfCancellationRequested();
        if(!BrowserRules.ValidMP3(mp3))throw new IOException("The downloaded audio failed the MP3 check.");
        if(compare!=null){
            mp3=CompareImport(mp3,link,m,job.Cancel,compare);
            job.Cancel.ThrowIfCancellationRequested();
            mp3=AttachCover(job,link,m,artist,title,mp3,(url,ct)=>FetchPicture(url,ct,"image/jpeg"));
        }
        Directory.CreateDirectory(root);
        string stem=SongName.Stem(artist,title),dest=Path.Combine(root,stem+".mp3");
        for(int i=2;File.Exists(dest)||Directory.Exists(dest);i++)dest=Path.Combine(root,stem+" ("+i+").mp3");
        job.Cancel.ThrowIfCancellationRequested();
        using(var input=File.OpenRead(mp3))
        using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            try{var block=new byte[81920];int n;
                while((n=input.Read(block,0,block.Length))!=0){job.Cancel.ThrowIfCancellationRequested();output.Write(block,0,n);}
                output.Flush();
            }catch{output.Dispose();SafeFiles.Discard(dest);throw;}
        }
        return dest;
    }
 }
}
