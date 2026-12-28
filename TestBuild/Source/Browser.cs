using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Threading;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Windows.Threading;
using System.Reflection;
using ContentControl=System.Windows.Controls.ContentControl;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Singlight {
 internal static class BrowserRules {
    internal static bool Site(Uri u,TrackLink t){
        if(t==null||u==null||!u.IsAbsoluteUri||u.Scheme!="https"||!u.IsDefaultPort||u.UserInfo!="")return false;
        string home=new Uri(t.Home).IdnHost,host=u.IdnHost;
        if(t.CreatorExport)return host==home;
        return host.Equals(home,StringComparison.OrdinalIgnoreCase)||host.EndsWith("."+home,StringComparison.OrdinalIgnoreCase);
    }
    internal static bool Site(string url,TrackLink t){
        Uri u;return Uri.TryCreate(url,UriKind.Absolute,out u)&&Site(u,t);
    }
    internal static bool Audio(string name,string mime){
        if(String.IsNullOrWhiteSpace(name)||!name.EndsWith(".mp3",StringComparison.OrdinalIgnoreCase)||Regex.IsMatch(name,@"[\u202a-\u202e\u2066-\u2069]"))return false;
        string m=(mime??"").Split(';')[0].Trim().ToLowerInvariant();
        return m=="audio/mpeg"||m=="audio/mp3"||m=="audio/x-mp3"||m=="audio/mpeg3"||m=="application/octet-stream"||m=="binary/octet-stream"||m=="application/force-download"||m=="";
    }
    internal static bool Blob(string url,string page,TrackLink link){
        return !String.IsNullOrEmpty(url)&&url.StartsWith("blob:https://",StringComparison.OrdinalIgnoreCase)
         &&Site(url.Substring(5),link)&&Site(page,link);
    }
    internal static string Suggest(string path,string mime){
        if(Audio(path,mime))return FileName(path);
        // WebView2 may give browser-created audio a GUID or "download"
        // with no suffix. Trust an explicit MPEG audio type only, then
        // require a successful decoder check before passing it to the maker.
        string type=(mime??"").Split(';')[0].Trim().ToLowerInvariant();
        if(String.IsNullOrWhiteSpace(path)||Path.HasExtension(path)||!Regex.IsMatch(type,@"^audio/(mpeg3?|x-mp3|mp3)$"))return null;
        return Audio(path+".mp3",type)?FileName(path+".mp3"):null;
    }
    internal static string FileName(string path){
        string name=Path.GetFileNameWithoutExtension(path);
        return SongName.Clean(Regex.Replace(name,@"(?i)\.(?:exe|msi|bat|cmd|scr|ps1|lnk|com|js|vbs|zip)$",""))+".mp3";
    }
    internal static bool ValidMP3(string file){
        try{
            var fi=new FileInfo(file);
            if(!fi.Exists||fi.Length<256||fi.Length>256L*1024*1024||(fi.Attributes&FileAttributes.ReparsePoint)!=0)return false;
            using(var stream=fi.OpenRead()){
                int a=stream.ReadByte(),b=stream.ReadByte(),c=stream.ReadByte();
                if(!(a==73&&b==68&&c==51)&&!(a==255&&(b&0xe6)==0xe2))return false;
            }
            var job=new Studio{Work=fi.DirectoryName};
            string log=job.Run("ffmpeg.exe","-hide_banner -nostdin -protocol_whitelist file,pipe -f mp3 -i "+Studio.Q(fi.FullName)+" -t 2 -map 0:a:0 -vn -f null -");
            return Regex.IsMatch(log,@"(?i)Audio:\s*mp3(?:\b|float)")&&Regex.IsMatch(log,@"time=00:00:0[12][.]");
        }catch{return false;}
    }
 }
 internal sealed class Converter:IDisposable {
    const long MaxSize=256L*1024*1024;
    readonly ContentControl slot;
    readonly Action<string> message,fail,ready,domain;
    readonly WindowsFormsHost host;
    readonly DispatcherTimer pulse=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(700)};
    readonly TrackLink active;
    WebView2 browser;
    CoreWebView2DownloadOperation pending;
    internal bool InTransfer{get{return pending!=null||checking;}}
    internal bool MaySwitch{get{return !closed&&!InTransfer&&phase!="manual";}}
    bool closed,checking,running;
    string phase="fill",script;
    int checks,document;
    public Converter(TrackLink link,ContentControl container,Action<string> say,Action<string> error,Action<string> done,Action<string> site){
        active=link;slot=container;message=say;fail=error;ready=done;domain=site;
        host=new WindowsFormsHost();
        pulse.Tick+=Step;
    }
    void Say(string text){if(!closed)message(text);}
    void Failed(string text){
        if(closed)return;
        pulse.Stop();host.Visibility=System.Windows.Visibility.Collapsed;
        fail(active.CreatorExport?text.Replace(" or use your default browser","").Replace(" or your default browser",""):text);
    }
    public void Manual(){
        pulse.Stop();phase="manual";document++;
    }
    public void Home(){
        if(closed||pending!=null||checking)return;
        Manual();
        if(browser==null||browser.CoreWebView2==null){Say("Cancel and retry the import.");return;}
        host.Visibility=System.Windows.Visibility.Visible;
        browser.CoreWebView2.Navigate(active.Home);Say("Use Copy link to fill in the form manually.");
    }
#if PREVIEW
    internal string LocalFixture;
#endif
    public async Task Open(){
        var ctx=System.Threading.SynchronizationContext.Current;
        try{
            var profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Singlight Studio","DownloadBrowser");
#if PREVIEW
            profile=Path.Combine(Environment.CurrentDirectory,"BrowserTestProfile");
#endif
            using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("SpotiSaver.js")))script=r.ReadToEnd();
            browser=new WebView2{Dock=DockStyle.Fill,DefaultBackgroundColor=Color.FromArgb(25,28,40),AllowExternalDrop=false,
                CreationProperties=new CoreWebView2CreationProperties{UserDataFolder=profile,IsInPrivateModeEnabled=true}};
            host.Child=browser;slot.Content=host;
            System.Threading.SynchronizationContext.SetSynchronizationContext(ctx);
            var opening=browser.EnsureCoreWebView2Async(null);
            if(await Task.WhenAny(opening,Task.Delay(18000))!=opening){Failed("The browser took too long to open. Cancel and retry or use your default browser.");return;}
            await opening;
            if(closed)return;
            Configure(browser.CoreWebView2);
#if PREVIEW
            if(LocalFixture!=null){
                browser.CoreWebView2.SetVirtualHostNameToFolderMapping("singlight.test",LocalFixture,CoreWebView2HostResourceAccessKind.DenyCors);
                browser.CoreWebView2.ProcessFailed+=(s,e)=>Console.WriteLine("Browser process: "+e.ProcessFailedKind+" "+e.Reason);
                browser.CoreWebView2.Navigate("https://singlight.test/index.html");return;
            }
#endif
            browser.CoreWebView2.Navigate(active.Launch);
        }catch(Exception){Failed("Could not open the embedded page. Check Edge WebView2 Runtime or use your default browser.");}
        finally{System.Threading.SynchronizationContext.SetSynchronizationContext(ctx);}
    }
    void Configure(CoreWebView2 core){
        var settings=core.Settings;
        settings.IsGeneralAutofillEnabled=false;settings.IsPasswordAutosaveEnabled=false;
        settings.AreHostObjectsAllowed=false;settings.IsWebMessageEnabled=false;
        settings.AreDevToolsEnabled=false;settings.AreDefaultContextMenusEnabled=false;
        settings.AreBrowserAcceleratorKeysEnabled=false;settings.AreDefaultScriptDialogsEnabled=false;
        core.IsMuted=true;
        core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
        core.ScreenCaptureStarting+=(s,e)=>e.Cancel=true;
        core.SaveAsUIShowing+=(s,e)=>e.Cancel=true;
        core.BasicAuthenticationRequested+=(s,e)=>e.Cancel=true;
        core.ProcessFailed+=(s,e)=>{
            if(e.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited||e.ProcessFailedKind==CoreWebView2ProcessFailedKind.BrowserProcessExited)
                Failed("The embedded page stopped. Cancel and retry or use your default browser.");
        };
        core.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
        core.NavigationStarting+=(s,e)=>{
            if(BrowserRules.Blob(e.Uri,core.Source,active))return;
            if(!BrowserRules.Site(e.Uri,active)){e.Cancel=true;Say(active.CreatorExport?"Outside page blocked.":"Outside page blocked. Try Use default browser.");return;}
            domain(new Uri(e.Uri).IdnHost);pulse.Stop();document++;
            // A click on Load can navigate directly to the track page.
            if(phase=="submit"&&running)phase="result";
        };
        core.NewWindowRequested+=(s,e)=>{
            e.Handled=true;string u=e.Uri;
            if(e.IsUserInitiated&&(BrowserRules.Site(u,active)||BrowserRules.Blob(u,core.Source,active)))
                slot.Dispatcher.BeginInvoke((Action)(()=>{if(!closed)core.Navigate(u);}));
        };
        core.NavigationCompleted+=(s,e)=>{
            if(closed||pending!=null||checking)return;
            if(!e.IsSuccess){if(e.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)Failed("Unable to load the converter. Try Site home or your default browser.");return;}
            if(!BrowserRules.Site(core.Source,active))return;
            if(phase=="manual"||phase=="requested")return;
            if(e.HttpStatusCode>=500||e.HttpStatusCode==404){Failed("The converter is temporarily unavailable.");return;}
            Say("Looking for the selected track on "+active.Site+"...");pulse.Start();
        };
        core.DownloadStarting+=Download;
    }
    async void Step(object sender,EventArgs args){
        if(closed||running||checking||pending!=null)return;
        int version=document;running=true;
        try{
            if(++checks>70){if(active.CreatorExport)FinishStep("manual");else Failed("The converter did not respond.");return;}
            if(!BrowserRules.Site(browser.CoreWebView2.Source,active)){FinishStep("manual");return;}
            var json=Studio.Json();
            string js="("+script+"\n)("+json.Serialize(active.Source)+","+json.Serialize(phase)+","+(active.CreatorExport?"true":"false")+")";
            string next=await browser.CoreWebView2.ExecuteScriptAsync(js);
            if(!closed&&version==document&&pending==null&&!checking)FinishStep(json.Deserialize<string>(next));
        }catch{if(!closed&&version==document)FinishStep("manual");}
        finally{running=false;}
    }
    void FinishStep(string next){
        phase=next;
        if(active.CreatorExport){
            if(next=="fill"||next=="submit")return;
            if(next=="result"&&checks<40){Say("Preparing your "+active.Site+" export…");return;}
            pulse.Stop();
            Say(next=="requested"?"Waiting for your MP3…":"Complete the export using the button below.");
            return;
        }
        if(next=="fill"||next=="submit"||next=="result")return;
        pulse.Stop();
        Say(next=="requested"?"MP3 requested. Complete any check on the page if it appears.":"Choose the matching track on the page. Singlight will load the MP3 automatically.");
    }
    void Download(object sender,CoreWebView2DownloadStartingEventArgs e){
        var job=e.DownloadOperation;var core=(CoreWebView2)sender;
        string name=null;
        try{name=BrowserRules.Suggest(e.ResultFilePath,job.MimeType);}catch(ArgumentException){}
        if(closed||!(BrowserRules.Site(core.Source,active)||BrowserRules.Blob(core.Source,active.Home,active))||checking||pending!=null||name==null||job.TotalBytesToReceive>MaxSize){
            e.Cancel=true;Say("Only one MP3 at a time, up to 256 MB. Other downloads are blocked.");return;
        }
        try{
            Manual();
            string root=Downloads.Imports();
#if PREVIEW
            if(LocalFixture!=null)root=Path.Combine(LocalFixture,"out");
#endif
            Directory.CreateDirectory(root);
            string path=Path.Combine(root,name);
            if(File.Exists(path)||Directory.Exists(path))path=Path.Combine(root,Path.GetFileNameWithoutExtension(name)+" ("+Guid.NewGuid().ToString("N").Substring(0,8)+").mp3");
            if(File.Exists(path))throw new IOException("Choose the download again.");
            e.ResultFilePath=path;e.Handled=true;pending=job;Say("Starting download...");
            EventHandler<object> change=null;
            change=(s,args)=>{
                if(closed||job!=pending)return;
                if(job.State==CoreWebView2DownloadState.InProgress){
                    long received=job.BytesReceived;
                    if(received>MaxSize){job.Cancel();return;}
                    Say("Downloading "+(received/1048576.0).ToString("0.0")+" MB"+(job.TotalBytesToReceive>0?"   ·   "+(100*received/(long)job.TotalBytesToReceive.Value)+"%":""));return;
                }
                pending=null;job.StateChanged-=change;job.BytesReceivedChanged-=change;
                if(job.State==CoreWebView2DownloadState.Completed)Validate(path);
                else Failed("Download stopped. "+job.InterruptReason.ToString());
            };
            job.StateChanged+=change;job.BytesReceivedChanged+=change;
            slot.Dispatcher.BeginInvoke((Action)(()=>change(null,null)));
        }catch(Exception ex){e.Cancel=true;pending=null;Say(ex.Message);}
    }
    async void Validate(string path){
        checking=true;Say("Checking the downloaded MP3...");
        bool valid=await Task.Run(()=>{
            for(int i=0;i<6&&!closed;i++){
                if(BrowserRules.ValidMP3(path))return true;
                System.Threading.Thread.Sleep(160*(i+1));
            }
            return false;
        });
        if(closed)return;
        if(!valid){checking=false;Failed("The file did not pass the MP3 check. Choose another recording.");return;}
        await slot.Dispatcher.InvokeAsync(()=>{if(!closed)ready(path);});
    }
    public void Dispose(){
        if(closed)return;
        closed=true;pulse.Stop();pulse.Tick-=Step;
        if(pending!=null)try{pending.Cancel();}catch{}
        slot.Content=null;host.Dispose();
    }
 }
}
