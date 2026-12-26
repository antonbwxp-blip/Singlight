using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Linq;

namespace VoiceRoom {
 internal static class Updates {
    const string Feed="https://api.github.com/repos/antonbwxp-blip/Singlight/releases/latest";
    const string Prefix="https://github.com/antonbwxp-blip/Singlight/releases/download/";
    const string Exe="SinglightStudio.exe";
    static readonly Version Current=typeof(Updates).Assembly.GetName().Version;
    static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Singlight Studio","Releases");
    static readonly string Off=Path.Combine(Root,"manual");
    static bool bypass;
    public class Release {public string tag_name;public bool draft,prerelease;public Asset[] assets;}
    public class Asset {public string name,browser_download_url,digest,state;public long size;}
    static Version Parse(string s){
        if(!Regex.IsMatch(s??"",@"^[0-9]{1,5}\.[0-9]{1,5}(?:\.[0-9]{1,5}){0,2}$"))throw new InvalidDataException();
        var v=new Version(s);
        return new Version(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision));
    }
    internal static Asset Select(Release r,Version installed){
        if(r==null||r.draft||r.prerelease||r.tag_name==null)throw new InvalidDataException();
        var n=r.tag_name.StartsWith("v")?r.tag_name.Substring(1):r.tag_name;
        if(Parse(n)<=installed)return null;
        string name="Singlight-Studio-"+n+"-Windows-x64.zip";
        var a=r.assets.Single(x=>x.name==name);
        if(a.state!="uploaded"||a.browser_download_url!=Prefix+r.tag_name+"/"+name||a.size<=0||a.size>1073741824||
           !Regex.IsMatch(a.digest??"",@"\Asha256:[a-fA-F0-9]{64}\z"))throw new InvalidDataException();
        return a;
    }
    static bool Complete(string dir,Version v){
        try{
            return File.Exists(Path.Combine(dir,"engine","ffmpeg.exe"))&&File.Exists(Path.Combine(dir,"engine","Separate.exe"))&&
              File.Exists(Path.Combine(dir,"engine","instrumental.onnx"))&&File.Exists(Path.Combine(dir,"engine","lyrics.bin"))&&
              AssemblyName.GetAssemblyName(Path.Combine(dir,Exe)).Version==v;
        }catch{return false;}
    }
    internal static bool Forward(string[] args){
        try{
            bypass=(Keyboard.Modifiers&ModifierKeys.Shift)!=0||new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            if(bypass)return false;
            var s=File.ReadAllText(Path.Combine(Root,"active")).Trim();var v=Parse(s);
            var dir=Path.Combine(Root,v.ToString());
            if(v<=Current||!Complete(dir,v))return false;
            string arg=args.Length==1&&File.Exists(args[0])?Singlight.Studio.Q(Path.GetFullPath(args[0])):"";
            using(var proc=Process.Start(new ProcessStartInfo(Path.Combine(dir,Exe),arg){WorkingDirectory=dir,UseShellExecute=false}))
                return !proc.WaitForExit(900);
        }catch{return false;}
    }
    static void Download(string url,Stream output,long limit,bool redirects){
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        var req=(HttpWebRequest)WebRequest.Create(url);req.UserAgent="Singlight-Studio/"+Current;
        req.Timeout=20000;req.ReadWriteTimeout=30000;req.AllowAutoRedirect=redirects;req.MaximumAutomaticRedirections=4;
        using(var response=(HttpWebResponse)req.GetResponse())
        using(var input=response.GetResponseStream()){
            var u=response.ResponseUri;
            if(response.StatusCode!=HttpStatusCode.OK||u.Scheme!="https"||!(u.Host=="api.github.com"||u.Host=="github.com"||u.Host.EndsWith(".githubusercontent.com",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException();
            byte[] buffer=new byte[131072];int n;long count=0;
            while((n=input.Read(buffer,0,buffer.Length))>0){
                if((count+=n)>limit)throw new InvalidDataException();
                output.Write(buffer,0,n);
            }
        }
    }
    internal static void Install(string file,Asset a,Version v,string root){
        if(new FileInfo(file).Length!=a.size||!String.Equals("sha256:"+Singlight.Studio.Hash(file),a.digest,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
        string temp=Path.Combine(root,"stage-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try{
            using(var zip=ZipFile.OpenRead(file)){
                long total=0;
                if(zip.Entries.Count>4000)throw new InvalidDataException();
                foreach(var e in zip.Entries){
                    var name=e.FullName.Replace('\\','/');
                    if(!name.StartsWith("SinglightStudio/",StringComparison.Ordinal)||name.Contains(":")||name.Split('/').Any(x=>x==".."||x=="."||x.EndsWith(" "))||(total+=e.Length)>2500000000L)throw new InvalidDataException();
                    if(name.EndsWith("/"))continue;
                    string target=Path.GetFullPath(Path.Combine(temp,name.Substring("SinglightStudio/".Length)));
                    if(!target.StartsWith(temp+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                    Directory.CreateDirectory(Path.GetDirectoryName(target));e.ExtractToFile(target);
                }
            }
            if(!Complete(temp,v))throw new InvalidDataException();
            var folder=Path.Combine(root,v.ToString());
            if(!Directory.Exists(folder))Directory.Move(temp,folder);
            else if(!Complete(folder,v)||Directory.GetFiles(temp,"*",SearchOption.AllDirectories).Any(x=>Singlight.Studio.Hash(x)!=Singlight.Studio.Hash(folder+x.Substring(temp.Length))))throw new InvalidDataException();
            var active=Path.Combine(root,"active");
            if(File.Exists(active)&&Parse(File.ReadAllText(active))>=v)return;
            var next=Path.Combine(root,Guid.NewGuid().ToString("N")+".tmp");
            File.WriteAllText(next,v.ToString());
            if(File.Exists(active))File.Replace(next,active,null);else File.Move(next,active);
        }finally{if(Directory.Exists(temp))Directory.Delete(temp,true);}
    }

    static string Check(Action<string> progress){
        Directory.CreateDirectory(Root);
        using(var gate=new FileStream(Path.Combine(Root,"checking.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None)){
            var active=Path.Combine(Root,"active");
            if(File.Exists(active)){
                var old=Parse(File.ReadAllText(active));
                if(old>Current&&Complete(Path.Combine(Root,old.ToString()),old))return "Ready on next launch";
            }
            Release r;
            using(var data=new MemoryStream()){
                Download(Feed,data,4000000,false);
                r=Singlight.Studio.Json().Deserialize<Release>(System.Text.Encoding.UTF8.GetString(data.ToArray()));
            }
            var a=Select(r,Current);
            if(a==null)return "Up to date";
            progress("Downloading "+r.tag_name);
            var file=Path.Combine(Root,"download.zip");
            try{
                using(var output=new FileStream(file,FileMode.Create,FileAccess.Write,FileShare.None))Download(a.browser_download_url,output,a.size,true);
                progress("Verifying "+r.tag_name);
                Install(file,a,Parse(r.tag_name.TrimStart('v')),Root);
            }finally{if(File.Exists(file))File.Delete(file);}
            return "Ready on next launch";
        }
    }
    internal static void Attach(Window win,Button button){
        var menu=new ContextMenu{PlacementTarget=button,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        var status=new MenuItem{Header="Singlight Studio "+Current.ToString(3),IsEnabled=false};
        var manual=new MenuItem{Header="Check for updates"};
        var auto=new MenuItem{Header="Automatically download updates",IsCheckable=true,IsChecked=!File.Exists(Off)};
        menu.Template=(ControlTemplate)win.FindResource("ProjectMenu");
        foreach(var item in new[]{status,manual,auto}){
            item.Template=(ControlTemplate)win.FindResource("CardOption");
            item.Foreground=Studio.BrushFor("UiText");
            menu.Items.Add(item);
        }
        button.Click+=delegate{menu.IsOpen=true;};
        auto.Click+=delegate{
            try{Directory.CreateDirectory(Root);if(auto.IsChecked)File.Delete(Off);else File.WriteAllText(Off,"manual");}
            catch{auto.IsChecked=!File.Exists(Off);status.Header="Could not save this setting";}
        };
        Action<string> show=msg=>{status.Header="Version "+Current.ToString(3)+"   |   "+msg;button.ToolTip=status.Header;};
        Action run=async delegate{
            if(!manual.IsEnabled)return;
            manual.IsEnabled=false;show("Checking...");
            try{
                var result=await Task.Run(()=>Check(m=>button.Dispatcher.BeginInvoke((Action)(()=>show(m)))));
                show(result);if(result.StartsWith("Ready")){button.Content="Update ready";button.Foreground=Studio.BrushFor("UiAccentText");}
            }catch(InvalidDataException){show("Release verification failed");}
            catch(Exception){show("Check or download failed. Retry later.");}
            finally{manual.IsEnabled=true;}
        };
        manual.Click+=delegate{run();};
        win.ContentRendered+=async delegate{await Task.Delay(4000);if(win.IsVisible&&auto.IsChecked&&!bypass)run();};
    }
 }
}

