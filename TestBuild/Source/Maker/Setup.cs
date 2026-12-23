using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Linq;
namespace Singlight {
 public class Setup {
  static string E(string s){return Studio.Engine(s);}
  public static bool Ready(){
   if(!File.Exists(E("Separate.exe")))throw new Exception("Extract the complete ZIP, including engine, before opening Singlight.");
   if(new[]{"ffmpeg.exe","lyrics.bin","whisper-cli.exe","instrumental.onnx","ggml.dll","whisper.dll","ggml-base.dll","ggml-cpu-x64.dll"}.All(x=>File.Exists(E(x))))return true;
   if(MessageBox.Show("Download audio tools and models (about 595 MB) into this folder? Setup contacts GitHub and PyPI once. Your songs stay on this PC.","Singlight setup",MessageBoxButtons.OKCancel)!=DialogResult.OK)return false;
   bool ok=false;
   using(var f=new Form{Text="Singlight setup",Width=470,Height=145,StartPosition=FormStartPosition.CenterScreen,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false}){
    var title=new Label{Left=22,Top=21,Width=405,Height=27};var bar=new ProgressBar{Left=22,Top=52,Width=405,Height=20};f.Controls.Add(title);f.Controls.Add(bar);
    using(var client=new WebClient()){
     client.Headers["User-Agent"]="Singlight-Setup/1.0";
     client.DownloadProgressChanged+=(o,e)=>bar.Value=Math.Min(100,Math.Max(0,e.ProgressPercentage));
     bool quit=false;
     f.FormClosing+=(o,e)=>{if(!quit){client.CancelAsync();e.Cancel=true;quit=true;}};
     f.Shown+=async(o,e)=>{
      try{
       ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
       foreach(var row in Files){
        if(quit)break;
        var a=row.Split('|');title.Text="Downloading "+a[0];bar.Value=0;
        string tmp=E(Guid.NewGuid().ToString("N")+".part");
        try{
         await client.DownloadFileTaskAsync(new Uri(a[1]),tmp);
         title.Text="Verifying "+a[0];
         await Task.Run(()=>Install(tmp,row));
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
       }
       ok=!quit;
      }catch(Exception ex){if(!quit)MessageBox.Show(f,ex.Message+" Reopen Singlight in a writable folder to retry.","Setup interrupted");}
      finally{quit=true;f.Close();}
     };
     f.ShowDialog();
    }
   }
   return ok;
  }
  public static string[] Files={
   "FFmpeg|https://files.pythonhosted.org/packages/2c/c6/fa760e12a2483469e2bf5058c5faff664acf66cadb4df2ad6205b016a73d/imageio_ffmpeg-0.6.0-py3-none-win_amd64.whl|02FA47C83703C37DF6BFE4896AAB339013F62BF02C5EBF2DCE6DA56AF04FFC0A|ffmpeg",
   "Whisper CLI|https://github.com/ggml-org/whisper.cpp/releases/download/b5907/whisper-bin-x64.zip|ECCA07B277D943E9B9F4712856A144B857271A6B333104E511E1988E80DB582B|whisper",
   "UVR model|https://github.com/nomadkaraoke/python-audio-separator/releases/download/model-configs/UVR-MDX-NET-Inst_HQ_3.onnx|317554B07FE1EA5279A77F2B1520A41EA4B93432560C4FFD08792C30FDDF9ADC|instrumental.onnx",
   "Whisper model|https://github.com/NoMercy-Entertainment/nomercy-whisper-models/releases/download/v2026.12.13.1717/ggml-small.bin|CFD85D74DC730828CEF4E13AE65898D9DC6F695FD00394F4399F7310E73CF505|lyrics.bin"};
  public static void Install(string tmp,string row){
   var a=row.Split('|');if(Studio.Hash(tmp)!=a[2])throw new Exception("File verification failed for "+a[0]+".");
   if(a[3]=="ffmpeg"||a[3]=="whisper"){
    using(var z=ZipFile.OpenRead(tmp))foreach(var file in z.Entries){
     var n=file.Name;
     if(a[3]=="ffmpeg"){if(!n.EndsWith(".exe"))continue;n="ffmpeg.exe";}
     else if(n!="whisper-cli.exe"&&n!="whisper.dll"&&!(n.StartsWith("ggml")&&n.EndsWith(".dll")))continue;
     var t=E(Guid.NewGuid().ToString("N")+".part");file.ExtractToFile(t);Studio.Commit(t,E(n));
    }
   }else Studio.Commit(tmp,E(a[3]));
  }
 }
}
