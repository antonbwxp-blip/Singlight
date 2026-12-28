using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace Singlight {
 // Only read the public lyrics for the song the user is importing. Never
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
    internal static async Task<LyricInput> Read(TrackLink link,IntPtr owner,CancellationToken cancel){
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
            // No audio, images, analytics, private API or account requests.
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
            for(int i=0;i<18&&!cancel.IsCancellationRequested;i++){
                if(!Page(web.Source,song))return null;
                var result=await web.ExecuteScriptAsync(ReadPage);
                if(!String.IsNullOrEmpty(result)&&result!="null")return Parse(Studio.Json().Deserialize<string>(result));
                await Task.Delay(250,cancel);
            }
        }catch(Exception){ /* An unavailable page must never prevent audio import. */ }
        finally{if(controller!=null)try{controller.Close();}catch{}}
        return null;
    }
 }
}
