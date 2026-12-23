
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Forms=System.Windows.Forms;

namespace VoiceRoom {
 internal static class HumClip {
    public const string Page="https://aha-music.com/humming-song-finder";
    public static bool Allowed(string uri){
        Uri u;return Uri.TryCreate(uri,UriKind.Absolute,out u)&&u.Scheme=="https"&&u.IdnHost=="aha-music.com"&&u.IsDefaultPort&&
            u.UserInfo.Length==0&&u.AbsolutePath.TrimEnd('/')=="/humming-song-finder";
    }
    internal static bool Suitable(byte[] notes){
        return notes!=null&&notes.Count(n=>n!=0)>=150&&notes.Where(n=>n!=0).Distinct().Count()>=5;
    }
    internal static int Best(float[] take,byte[] contour){
        if(take==null||take.Length<=Audio.Rate*10)return 0;
        int offset;var excerpt=Singlight.Identify.Excerpt(take,out offset);
        if(excerpt==null)return 0;
        if(contour==null)contour=Singlight.Identify.Contour(excerpt);
        int best=0,score=0,start=0;
        for(int i=0;i<contour.Length;i++){
            if(contour[i]>0)score++;
            if(i>=500&&contour[i-500]>0)score--;
            if(i>=499&&score>best){best=score;start=i-499;}
        }
        return Math.Min(take.Length-10*Audio.Rate,offset+start*960);
    }
    internal static byte[] Pcm(float[] take,int first){
        if(take==null||first<0||first>=take.Length)return null;
        int length=Math.Min(160000,(take.Length-first)/3);
        if(length<96000)return null;
        var mono=new float[length];
        double lp=0,sum=0;
        for(int i=0,j=first;i<length;i++,j+=3){
            double sample=(take[j]+take[j+1]+take[j+2])/3;lp+=.022*(sample-lp);
            mono[i]=(float)(sample-lp);sum+=mono[i]*mono[i];
        }
        double rms=Math.Sqrt(sum/length);if(rms<.0005)return null;
        var pcm=new byte[2*length];Audio.Pack(mono,0,pcm,(float)Math.Min(12,.10/rms));return pcm;
    }
 }

 internal sealed class HumPage:IDisposable {
    readonly ContentControl slot;
    readonly Action<string> status;
    readonly Action<string,string> result;
    WindowsFormsHost host;
    WebView2 page;
    bool done,supplied;
    string origin="https://aha-music.com",path="/humming-song-finder";
    public class Answer{public string kind{get;set;}public string title{get;set;}public string artist{get;set;}}
#if PREVIEW
    internal string Fixture;
#endif
    internal HumPage(ContentControl holder,Action<string> say,Action<string,string> found){slot=holder;status=say;result=found;}
    bool Allowed(string url){
#if PREVIEW
        if(Fixture!=null)return url==origin+path;
#endif
        return HumClip.Allowed(url);
    }
    void Say(string s){if(!done)status(s);}
    async Task<bool> Supply(CoreWebView2 core,byte[] samples){
        if(done||supplied||!Allowed(core.Source))return false;
        supplied=true;
        string js;
        using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Hum.js")))js=reader.ReadToEnd();
        string call="("+js+"\n)('"+origin+"','"+path+"','"+Convert.ToBase64String(samples)+"')";
        return await core.ExecuteScriptAsync(call)=="\"ready\"";
    }
    internal async Task Open(byte[] samples){
        var before=System.Threading.SynchronizationContext.Current;
        try{
            string profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Singlight Studio","MelodyBrowser");
#if PREVIEW
            if(Fixture==null)throw new InvalidOperationException("Live search disabled in preview");
            profile=Path.Combine(Environment.CurrentDirectory,"HumTestProfile");
            origin="https://singlight.test";path="/index.html";
#endif
            host=new WindowsFormsHost();page=new WebView2{Dock=Forms.DockStyle.Fill,AllowExternalDrop=false,
                DefaultBackgroundColor=System.Drawing.Color.FromArgb(26,27,37),
                CreationProperties=new CoreWebView2CreationProperties{UserDataFolder=profile}};
            host.Child=page;slot.Content=host;
            System.Threading.SynchronizationContext.SetSynchronizationContext(before);
            var opening=page.EnsureCoreWebView2Async(null);
            if(await Task.WhenAny(opening,Task.Delay(16000))!=opening){Say("WebView2 is taking too long. Use Sing in browser or try again.");return;}
            await opening;if(done)return;
            var core=page.CoreWebView2;
            core.Settings.AreHostObjectsAllowed=false;core.Settings.AreDevToolsEnabled=false;
            core.Settings.IsGeneralAutofillEnabled=false;core.Settings.IsPasswordAutosaveEnabled=false;
            core.Settings.AreDefaultContextMenusEnabled=false;core.Settings.AreBrowserAcceleratorKeysEnabled=false;
            core.Settings.AreDefaultScriptDialogsEnabled=false;
            core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
            core.NewWindowRequested+=(s,e)=>e.Handled=true;
            core.DownloadStarting+=(s,e)=>e.Cancel=true;
            core.ScreenCaptureStarting+=(s,e)=>e.Cancel=true;
            core.SaveAsUIShowing+=(s,e)=>e.Cancel=true;
            core.BasicAuthenticationRequested+=(s,e)=>e.Cancel=true;
            core.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
            core.NavigationStarting+=(s,e)=>{if(!Allowed(e.Uri)||supplied)e.Cancel=true;};
            core.WebMessageReceived+=(s,e)=>{
                if(done||!Allowed(e.Source)||!supplied)return;
                try{
                    string text=e.TryGetWebMessageAsString();if(text==null||text.Length>1800)return;
                    Received(Singlight.Studio.Json().Deserialize<Answer>(text));
                }catch(Exception){}
            };
            core.NavigationCompleted+=async(s,e)=>{
                if(done||supplied)return;
                try{
                    if(!e.IsSuccess||!await Supply(core,samples))Say("Could not connect the clip. Try Sing in browser for a live search.");
                    else Say("If needed, tap Click and Hum on the page. Your selected clip plays into the search.");
                }catch(Exception){Say("Could not connect this clip. You can still use Sing in browser.");}
                finally{samples=null;}
            };
            core.ProcessFailed+=(s,e)=>{if(e.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited)Say("The page stopped. Try again or use Sing in browser.");};
#if PREVIEW
            core.ProcessFailed+=(s,e)=>Console.WriteLine("Local WebView2 fixture: "+e.ProcessFailedKind+" "+e.Reason+" exit "+e.ExitCode);
            core.SetVirtualHostNameToFolderMapping("singlight.test",Fixture,CoreWebView2HostResourceAccessKind.DenyCors);
#endif
            core.Navigate(origin+path);
        }catch(Exception){Say("Could not load the embedded browser. Check Edge WebView2 or use Sing in browser.");}
        finally{System.Threading.SynchronizationContext.SetSynchronizationContext(before);}
    }
    internal static bool Clean(string value){
        return !String.IsNullOrWhiteSpace(value)&&value.Length<=140&&!Regex.IsMatch(value,@"[\p{Cc}\u202a-\u202e\u2066-\u2069]");
    }
    internal void Received(Answer m){
        if(done||m==null)return;
        switch(m.kind){
            case "manual": Say("Press Click and Hum on the page to play the clip into the search. No need to sing again.");break;
            case "playing": Say("Searching with the selected clip. Allow about 10 seconds for playback.");break;
            case "read": Say("Check the page for a match. You can type the artist and title below.");break;
            case "result":
                if(Clean(m.artist)&&Clean(m.title)){result(m.artist.Trim(),m.title.Trim());Say("Check the artist and title below before using this match.");}
                break;
            case "failed":case "wait":case "expired": Say("The page could not start automatically. Try Search again or Sing in browser.");break;
        }
    }
    public void Dispose(){
        if(done)return;done=true;slot.Content=null;
        if(host!=null)host.Dispose();if(page!=null)page.Dispose();
    }
 }
 internal partial class Studio {
    HumPage page;
    bool AutoHum{get{return Get<CheckBox>("AutoHum").IsChecked==true;}}
    int HumFirst{get{return (int)Math.Round(Slide("StartHum").Value*Hz);}}
    int HumLast{get{return Have?Math.Min(source.Length,HumFirst+10*Hz):0;}}
    void EndWeb(){
        var old=page;page=null;if(old!=null)old.Dispose();
        Get<Viewbox>("HumIntro").Visibility=Visibility.Visible;
        Btn("SearchHum").Content="Search AHA Music";
    }
    void InitHum(){
        Btn("Melody").Click+=delegate{OpenHum(false);};
        Btn("BackHum").Click+=delegate{CloseTools();};
        Btn("SearchHum").Click+=delegate{BeginHum();};
        Btn("ExternalHum").Click+=delegate{
            StopToolPlayer();EndWeb();
            try{
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(HumClip.Page){UseShellExecute=true});
                Label("HumStatus").Text="Sing for 10 seconds in your browser. Enter the result below.";
            }catch(Exception){Label("HumStatus").Text="Open "+HumClip.Page;}
        };
        Btn("PlayHum").Click+=delegate{
            if(toolPlayer!=null)StopToolPlayer();else Audition(HumFirst,HumLast);
        };
        Slide("StartHum").ValueChanged+=delegate{if(Finding){StopToolPlayer();EndWeb();HumRange();}};
        foreach(string key in new[]{"HumArtist","HumTitle"})Get<TextBox>(key).TextChanged+=delegate{
            Btn("UseHum").IsEnabled=HumPage.Clean(Get<TextBox>("HumArtist").Text)&&HumPage.Clean(Get<TextBox>("HumTitle").Text);
        };
        Btn("UseHum").Click+=delegate{
            NameFields(new Singlight.SongName{Artist=Get<TextBox>("HumArtist").Text.Trim(),Title=Get<TextBox>("HumTitle").Text.Trim()});
            CloseTools();Say("Name applied. Export a version to share it.");
        };
    }
    void HumRange(){
        Label("SpanHum").Text=Have?Time(HumFirst/(double)Hz)+" - "+Time(HumLast/(double)Hz):"No take";
        Label("HumStatus").Text=!Have?"Record a solo take first, or sing directly in your browser.":source.Length<Hz*6?
            "This clip is too short. Sing the chorus for at least 10 seconds.":"Preview the selection or start a free melody search.";
    }
    void OpenHum(bool automatic){
        if(Locked||ToolsOpen||!OnRecord)return;
        var notes=recognition==null?null:recognition.Melody;
        ShowTools("HumView");EndWeb();
        Btn("UseHum").IsEnabled=false;
        Get<TextBox>("HumArtist").Text=Get<TextBox>("HumTitle").Text="";
        var slider=Slide("StartHum");
        slider.Maximum=!Have?0:Math.Max(0,source.Length/(double)Hz-10);
        slider.Value=Have?HumClip.Best(source,notes)/(double)Hz:0;
        slider.IsEnabled=slider.Maximum>0;Btn("PlayHum").IsEnabled=Have;
        Btn("SearchHum").IsEnabled=Have&&source.Length>=Hz*6;
        HumRange();if(automatic&&AutoHum&&Btn("SearchHum").IsEnabled)BeginHum();
    }
    async void BeginHum(){
        StopToolPlayer();EndWeb();
        var data=HumClip.Pcm(source,HumFirst);
        if(data==null){Label("HumStatus").Text="Choose a louder section with at least 6 seconds of audio.";return;}
        Get<TextBox>("HumArtist").Text=Get<TextBox>("HumTitle").Text="";
        Get<Viewbox>("HumIntro").Visibility=Visibility.Collapsed;
        Btn("SearchHum").Content="Search again";
        Label("HumStatus").Text="Opening AHA Music for one search...";
        page=new HumPage(Get<ContentControl>("HumSlot"),s=>Label("HumStatus").Text=s,(a,t)=>{
            if(Get<TextBox>("HumArtist").Text==""&&Get<TextBox>("HumTitle").Text==""){
                Get<TextBox>("HumArtist").Text=a;Get<TextBox>("HumTitle").Text=t;
            }
        });
#if PREVIEW
        page.Fixture=humFixture;
#endif
        await page.Open(data);
    }
#if PREVIEW
    string humFixture;
#endif
 }
}

