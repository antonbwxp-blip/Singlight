using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Forms;
[assembly: AssemblyTitle("Singlight Studio")]
[assembly: AssemblyDescription("Extract and open Singlight Studio")]
[assembly: AssemblyVersion("__VERSION__.0")]
namespace SinglightPackage {
    internal static class StartStudio {
        const string version="__VERSION__";
        static string Target(string home,string relative){
            if(String.IsNullOrWhiteSpace(relative)||Path.IsPathRooted(relative)||relative.Contains(":"))
                throw new InvalidDataException("Invalid package entry");
            var file=Path.GetFullPath(Path.Combine(home,relative.Replace('/',Path.DirectorySeparatorChar)));
            if(!file.StartsWith(home+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid package path");
            return file;
        }
        static byte[] Digest(Stream stream){
            using(var sha=SHA256.Create())return sha.ComputeHash(stream);
        }
        // Reuse a previous extraction only if this exact package is still in place.
        static bool Matches(string home,ZipArchive package){
            try{
                if((File.GetAttributes(home)&FileAttributes.ReparsePoint)!=0)return false;
                foreach(var entry in package.Entries){
                    if(String.IsNullOrEmpty(entry.Name))continue;
                    var file=new FileInfo(Target(home,entry.FullName));
                    if(!file.Exists||file.Length!=entry.Length||(file.Attributes&FileAttributes.ReparsePoint)!=0)return false;
                    for(var d=file.Directory;d!=null&&!String.Equals(d.FullName,home,StringComparison.OrdinalIgnoreCase);d=d.Parent)
                        if((d.Attributes&FileAttributes.ReparsePoint)!=0)return false;
                    using(var original=entry.Open())using(var existing=file.OpenRead())
                        if(!Digest(original).SequenceEqual(Digest(existing)))return false;
                }
                return true;
            }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
        }
        static string Prepare(IProgress<int> progress){
            string parent=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            string prefix=Path.Combine(parent,"SinglightStudio-"+version);
            using(var payload=Assembly.GetExecutingAssembly().GetManifestResourceStream("Singlight.zip"))
            using(var package=new ZipArchive(payload,ZipArchiveMode.Read)){
                if(package.GetEntry("SinglightStudio.exe")==null)throw new InvalidDataException("Incomplete package");
                string dest=prefix;
                for(int n=2;Directory.Exists(dest)||File.Exists(dest);n++){
                    if(Directory.Exists(dest)&&Matches(dest,package))return dest;
                    if(n>100)throw new IOException("Choose another download folder.");
                    dest=prefix+" ("+n+")";
                }
                var stage=Path.Combine(parent,"Singlight-"+Guid.NewGuid().ToString("N")+".partial");
                Directory.CreateDirectory(stage);
                long bytes=0,total=package.Entries.Sum(z=>z.Length);
                foreach(var entry in package.Entries){
                    if(String.IsNullOrEmpty(entry.Name))continue;
                    var output=Target(stage,entry.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(output));
                    using(var source=entry.Open())using(var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        source.CopyTo(file);
                        if(file.Length!=entry.Length)throw new InvalidDataException("Extraction incomplete.");
                    }
                    bytes+=entry.Length;
                    if(progress!=null)progress.Report((int)(95*bytes/total));
                }
                // The destination is created atomically. Never replace a previous build or user data.
                Directory.Move(stage,dest);
                return dest;
            }
        }
        static int Start(string folder,bool check){
            var info=new ProcessStartInfo(Path.Combine(folder,"SinglightStudio.exe"),check?"--verify-build":""){
                WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=check};
            using(var app=Process.Start(info)){
                if(!check)return 0;
                if(!app.WaitForExit(60000))throw new IOException("Startup timed out");
                return app.ExitCode;
            }
        }
        [STAThread] static int Main(string[] args){
            bool verify=args.Length==1&&args[0]=="--verify-build";
            if(verify){try{return Start(Prepare(null),true);}catch(Exception e){File.WriteAllText("start-test-error.log",e.ToString());return 1;}}
            Application.EnableVisualStyles();
            using(var window=new Form{Text="Singlight Studio",StartPosition=FormStartPosition.CenterScreen,
                FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ControlBox=false,
                BackColor=Color.FromArgb(23,25,37),ClientSize=new Size(442,138)}){
                var title=new Label{Text="Singlight Studio   "+version,ForeColor=Color.FromArgb(128,222,182),
                    AutoSize=true,Font=new Font("Segoe UI",15,FontStyle.Bold),Left=22,Top=18};
                var status=new Label{Text="Preparing the app beside this download...",ForeColor=Color.White,
                    AutoSize=true,Font=new Font("Segoe UI",10),Left=24,Top=59};
                var bar=new ProgressBar{Left=26,Top=98,Height=10,Width=389};
                window.Controls.AddRange(new Control[]{title,status,bar});
                window.Shown+=async delegate{
                    try{
                        var progress=new Progress<int>(n=>{if(!bar.IsDisposed)bar.Value=n;});
                        string folder=await Task.Run(()=>Prepare(progress));
                        bar.Value=100;status.Text="Opening Singlight Studio...";
                        Start(folder,false);
                    }catch(Exception ex){
                        Environment.ExitCode=1;
                        MessageBox.Show(window,"Singlight could not start. Save this download to a writable folder with free space and try again.\n\n"+ex.Message,
                            "Singlight Studio",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    }finally{window.Close();}
                };
                Application.Run(window);
            }
            return Environment.ExitCode;
        }
    }
}
