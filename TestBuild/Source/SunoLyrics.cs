using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace Singlight {
 // Only read the public artwork and lyrics for the song the user is importing. Never
 // use the download site's page, the user's browser session or a search hit.
 internal static class SunoLyrics {
    internal static bool Page(string url,string song){
        Uri u;
        if(!Uri.TryCreate(url,UriKind.Absolute,out u)||u.Scheme!="https"||!u.IsDefaultPort||
            u.UserInfo!=""||(u.IdnHost!="suno.com"&&u.IdnHost!="www.suno.com"))return false;
        var link=TrackLink.Parse(url);
        return link!=null&&link.Site=="Suno"&&(link.Source==song||
            (song.StartsWith("https://suno.com/s/",StringComparison.Ordinal)&&
             link.Source.StartsWith("https://suno.com/song/",StringComparison.Ordinal)));
    }
    internal static LyricInput Parse(string text){
        if(String.IsNullOrWhiteSpace(text)||text.Length>100000||text.Contains('\0'))return null;
        // Suno section headings and stage directions are not sung. Retain
        // repeated verses, parenthesized backing parts and stanza boundaries.
        var lines=text.Replace("\r\n","\n").Replace('\r','\n').Split('\n')
            .Select(s=>Regex.Replace(s,@"^\s*(?:\[[^\]]{1,180}\]\s*)+","").Trim())
            .Where(s=>s.Length==0||s.Any(Char.IsLetterOrDigit)).ToArray();
        if(lines.Count(s=>s.Length>0)<2)return null;
        try{
            var input=new LyricInput(String.Join("\n",lines),null,"Suno lyrics");
            return input.Timed?null:input;
        }catch(InvalidDataException){return null;}
    }
    // An unexpanded preview can look like a complete short song. Only return
    // a plain lyric paragraph or the expanded version with a Less control.
    const string ReadPage=@"(()=>{
        const rows=[...document.querySelectorAll('p.whitespace-pre-wrap')].filter(p=>
            !p.closest('[hidden],[aria-hidden=true]')&&p.getClientRects().length&&
            p.previousElementSibling?.querySelector('h3')?.textContent.trim()==='Lyrics');
        if(rows.length!==1)return null;
        const p=rows[0],buttons=p.querySelectorAll('button');
        if(p.querySelector('template')||buttons.length>1)return null;
        if(buttons.length){
            const toggle=buttons[0],label=toggle.textContent.trim();
            if(/^(?:\.{3}|…)?\s*(?:show )?more$/i.test(label)){
                if(!toggle.disabled)toggle.click();
                return null;
            }
            if(!/^(?:show )?less$/i.test(label))return null;
        }
        const copy=p.cloneNode(true);
        copy.querySelectorAll('button,script,style,[hidden]').forEach(n=>n.remove());
        copy.querySelectorAll('br').forEach(n=>n.replaceWith('\n'));
        const text=copy.textContent.trim();
        return text.length<=100000?text:'';
    })()";
    // Only the linked song's own Open Graph image. Custom video covers
    // have a separate upload ID, so never infer them from the artist byline.
    const string ReadArt=@"document.querySelector('meta[property=""og:image""]')?.content||''";
    internal static string[] Pictures(string song,string cover){
        if(!Page(song,song)||!song.StartsWith("https://suno.com/song/",StringComparison.Ordinal)||
            String.IsNullOrEmpty(cover)||cover.Length>512)return new string[0];
        var id=song.Substring("https://suno.com/song/".Length);
        string file=@"(?:image_(?:large_)?"+Regex.Escape(id)+
            @"|video_[a-zA-Z0-9_-]{1,280}_cover_snapshot_[a-zA-Z0-9_-]{1,80})";
        if(!Regex.IsMatch(cover,@"\Ahttps://cdn[12]\.suno\.ai/"+file+@"\.(?:webp|png|jpe?g)(?:\?width=[0-9]{1,4})?\z"))
            return new string[0];
        int query=cover.IndexOf('?');
        return query<0?new[]{cover}:new[]{cover,cover.Substring(0,query)};
    }
    // Use the Suno ID in the local MP3 tag to recover a previous cover.
    // Opening a file never contacts Suno or guesses from the title.
    internal static string TaggedSong(string path){
        if(!String.Equals(Path.GetExtension(path),".mp3",StringComparison.OrdinalIgnoreCase))return null;
        try{
            using(var input=File.OpenRead(path)){
                byte[] tag=new byte[16384];
                int n=input.Read(tag,0,tag.Length);
                if(n<10||tag[0]!=73||tag[1]!=68||tag[2]!=51)return null;
                int length=0;
                for(int i=6;i<10;i++){
                    if(tag[i]>127)return null;
                    length=(length<<7)+tag[i];
                }
                var comment=System.Text.Encoding.ASCII.GetString(tag,10,Math.Min(length,n-10));
                var match=Regex.Match(comment,@"made with suno;[^\0\r\n]{0,180}?\bid=([0-9a-fA-F-]{36})(?![0-9a-fA-F-])");
                Guid id;
                if(match.Success&&Guid.TryParseExact(match.Groups[1].Value,"D",out id)&&id!=Guid.Empty)
                    return "https://suno.com/song/"+id.ToString("D");
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return null;
    }
    static string CachePath(string song){
        return Path.Combine(Studio.TempRoot(),"SunoCovers",song.Substring(song.LastIndexOf('/')+1)+".png");
    }
    internal static byte[] CachedCover(string file){
        try{
            var song=TaggedSong(file);
            if(song==null)return null;
            var f=new FileInfo(CachePath(song));
            if(f.Exists&&f.Length>0&&f.Length<3000000)return File.ReadAllBytes(f.FullName);
        }catch(Exception){}
        return null;
    }
    static void CacheCover(string song,byte[] png){
        try{
            string dest=CachePath(song);
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            string temp=dest+"."+Guid.NewGuid().ToString("N")+".part";
            try{File.WriteAllBytes(temp,png);SafeFiles.Commit(temp,dest);}
            finally{SafeFiles.Discard(temp);}
        }catch(Exception){ /* Preview and project save still work without a cache. */ }
    }
    static byte[] Picture(string[] urls,CancellationToken cancel){
        foreach(string url in urls){
            if(cancel.IsCancellationRequested)break;
            string folder=null;
            try{
                var bytes=YouTube.FetchPicture(url,cancel,"image/webp,image/jpeg,image/png");
                if(bytes==null||bytes.Length<64)continue;
                string format=bytes[0]==0x89?"png":bytes[0]==0x52?"webp":bytes[0]==0xff?"jpeg":null;
                if(format==null)continue;
                folder=Studio.Temp();
                var job=new Studio{Work=folder,Cancel=cancel};
                File.WriteAllBytes(job.W("cover.bin"),bytes);
                job.FF("-protocol_whitelist file,pipe -max_pixels 16777216 -f "+format+
                    "_pipe -i cover.bin -frames:v 1 -vf \"select='gte(iw,64)*gte(ih,64)',scale=640:640:force_original_aspect_ratio=increase,crop=640:640\" -threads 1 picture.png");
                var png=new FileInfo(job.W("picture.png"));
                if(png.Exists&&png.Length>0&&png.Length<3000000)return File.ReadAllBytes(png.FullName);
            }catch(Exception){ /* A missing picture must not block the import. */ }
            finally{if(folder!=null)Studio.Cleanup(folder);}
        }
        return null;
    }
    static async Task LoadArt(CoreWebView2 web,string song,TrackLink link,CancellationToken cancel){
        try{
            var cover=Studio.Json().Deserialize<string>(await web.ExecuteScriptAsync(ReadArt));
            if(!Page(web.Source,song))return;
            var urls=Pictures(song,cover);
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
                limit.CancelAfter(3200);
                var image=await Task.Run(()=>Picture(urls,limit.Token));
                if(image!=null&&!cancel.IsCancellationRequested&&Page(web.Source,song)){
                    link.Artwork=image;
                    await Task.Run(()=>CacheCover(song,image));
                }
            }
        }catch(Exception){ /* Keep lyrics available if the photo fails. */ }
    }
    internal static async Task<LyricInput> Read(TrackLink link,IntPtr owner,CancellationToken cancel,bool lyrics=true){
        if(link==null||link.Site!="Suno"||!Page(link.Source,link.Source))return null;
        CoreWebView2Controller controller=null;
        try{
            var profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Singlight Studio","SunoLyrics");
            var env=await CoreWebView2Environment.CreateAsync(null,profile);
            if(cancel.IsCancellationRequested)return null;
            var options=env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled=true;
            controller=await env.CreateCoreWebView2ControllerAsync(owner,options);
            if(cancel.IsCancellationRequested)return null;
            controller.IsVisible=false;
            var web=controller.CoreWebView2;
            web.IsMuted=true;
            web.Settings.IsGeneralAutofillEnabled=false;
            web.Settings.IsPasswordAutosaveEnabled=false;
            web.Settings.AreHostObjectsAllowed=false;
            web.Settings.IsWebMessageEnabled=false;
            web.Settings.AreDefaultScriptDialogsEnabled=false;
            web.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
            web.DownloadStarting+=(s,e)=>e.Cancel=true;
            web.NewWindowRequested+=(s,e)=>e.Handled=true;
            web.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
            web.BasicAuthenticationRequested+=(s,e)=>e.Cancel=true;
            web.FrameNavigationStarting+=(s,e)=>e.Cancel=true;
            string song=link.Source;
            web.NavigationStarting+=(s,e)=>{
                if(!Page(e.Uri,song)){e.Cancel=true;return;}
                song=TrackLink.Parse(e.Uri).Source;
            };
            // Block media in the WebView. Only the validated still images are fetched separately.
            // Suno uses its own page scripts to expand the public More button.
            web.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            web.WebResourceRequested+=(s,e)=>{
                var url=e.Request.Uri;
                if(e.Request.Method=="GET"&&(
                    e.ResourceContext==CoreWebView2WebResourceContext.Document&&Page(url,song)||
                    e.ResourceContext==CoreWebView2WebResourceContext.Script&&url.StartsWith("https://suno.com/_next/static/",StringComparison.Ordinal)))return;
                e.Response=env.CreateWebResourceResponse(null,403,"Blocked","");
            };
            var loaded=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            web.NavigationCompleted+=(s,e)=>loaded.TrySetResult(e.IsSuccess&&e.HttpStatusCode==200);
            web.Navigate(song);
            using(cancel.Register(()=>loaded.TrySetCanceled())){
                if(!await loaded.Task||!song.StartsWith("https://suno.com/song/",StringComparison.Ordinal))return null;
            }
            if(!Page(web.Source,song))return null;
            var photo=LoadArt(web,song,link,cancel);
            var words=lyrics?ReadWords(web,song,cancel):Task.FromResult<LyricInput>(null);
            await Task.WhenAll(photo,words);
            return words.Result;
        }catch(Exception){ /* An unavailable page must never prevent audio import. */ return null;}
        finally{if(controller!=null)try{controller.Close();}catch{}}
    }
    static async Task<LyricInput> ReadWords(CoreWebView2 web,string song,CancellationToken cancel){
        for(int i=0;i<18&&!cancel.IsCancellationRequested;i++){
                if(!Page(web.Source,song))return null;
                var result=await web.ExecuteScriptAsync(ReadPage);
                if(!String.IsNullOrEmpty(result)&&result!="null")return Parse(Studio.Json().Deserialize<string>(result));
                await Task.Delay(250,cancel);
        }
        return null;
    }
 }
}
