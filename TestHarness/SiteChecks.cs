using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
namespace Singlight {
 internal static class SiteChecks {
 // Monkeys Spinning Monkeys, Kevin MacLeod (incompetech.com), CC BY 4.0
 // https://incompetech.com/music/royalty-free/index.html?isrc=USUAN1400011
 // Only public fixture links are submitted. No recordings are published.
 [STAThread] static int Main(){
    var app=new Application();var grid=new UniformGridWrap();
    var win=new Window{Content=grid.View,Width=1200,Height=830,ShowInTaskbar=false,Opacity=1};
    win.Loaded+=async delegate{
        try{
            var jobs=new System.Collections.Generic.List<Task<bool>>();
            foreach(string url in new[]{"https://open.spotify.com/track/1VsTvfmPwrJxIP5idldxX7","https://www.youtube.com/watch?v=NPdgPZ0u3zQ"}){
                var t=TrackLink.Parse(url);while((t=TrackLink.Backup(t))!=null)jobs.Add(Try(t,grid.Add()));
            }
            var results=await Task.WhenAll(jobs);
            if(results.Length!=4||Array.IndexOf(results,false)>=0)app.Shutdown(1);else app.Shutdown(0);
        }catch(Exception e){Console.WriteLine(e.GetType().Name);app.Shutdown(2);}
    };return app.Run(win);
 }
 class UniformGridWrap{
    public System.Windows.Controls.Primitives.UniformGrid View=new System.Windows.Controls.Primitives.UniformGrid{Columns=2,Rows=2};
    public ContentControl Add(){var c=new ContentControl();View.Children.Add(c);return c;}
 }
 static async Task<bool> Try(TrackLink t,ContentControl c){
    var result=new TaskCompletionSource<string>();
    Action<string> msg=x=>Console.WriteLine(t.Site+" "+x.Split('\n')[0].Substring(0,Math.Min(x.Split('\n')[0].Length,100)));
    using(var b=new Converter(t,c,msg,x=>{msg(x);result.TrySetResult(null);},x=>result.TrySetResult(x),x=>{})){
        await b.Open();
        for(int i=0;i<3&&!result.Task.IsCompleted;i++){
            await Task.Delay(9200);
            if(c.Content is System.Windows.Forms.Integration.WindowsFormsHost){
                var edge=(Microsoft.Web.WebView2.WinForms.WebView2)((System.Windows.Forms.Integration.WindowsFormsHost)c.Content).Child;
                try{msg(await edge.CoreWebView2.ExecuteScriptAsync("document.contentType+' '+document.title.slice(0,40)+' '+document.querySelectorAll('audio').length"));msg(await edge.CoreWebView2.ExecuteScriptAsync("document.body.innerText.replace(/\\s+/g,' ').slice(0,95)"));msg(await edge.CoreWebView2.ExecuteScriptAsync("Array.from(document.querySelectorAll('button,a')).filter(x=>x.offsetWidth&&/convert|download|media|mp3|monkeys|verify/i.test(x.innerText)&&x.innerText.length<42).map(x=>x.innerText.trim()).join('|').slice(0,95)"));}catch{}
            }
        }
        if(await Task.WhenAny(result.Task,Task.Delay(52000))==result.Task&&result.Task.Result!=null){
            string path=result.Task.Result;
            var engine=new Studio{Work=Path.GetDirectoryName(path)};
            string log=engine.Run("ffmpeg.exe","-nostdin -hide_banner -xerror -protocol_whitelist file,pipe -f mp3 -i "+Studio.Q(path)+" -map 0:a:0 -vn -f null -");
            if(Regex.IsMatch(log,@"Duration: 00:(?:01:5[7-9]|02:(?:0[0-9]|1[0-1]))\.")&&Regex.IsMatch(log+Path.GetFileName(path),"(?i)monkeys.*spinning")){
                msg("PASS automatic validated MP3");return true;
            }
        }
        msg("FAIL no verified track");return false;
    }
 }
 }
}