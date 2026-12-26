using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
namespace VoiceRoom {
 class CheckUI {
    static void Capture(System.Windows.Forms.Form form,string path){
        form.ShowInTaskbar=false;form.Opacity=0;form.Show();
        form.Refresh();
        using(var image=new System.Drawing.Bitmap(form.Width,form.Height)){
            form.DrawToBitmap(image,new System.Drawing.Rectangle(0,0,form.Width,form.Height));
            image.Save(path);
        }
        form.Close();
    }
    static void MakerTest(){
        var ctx=System.Threading.SynchronizationContext.Current;
        try{
            var report=new Singlight.Recognition{Words="Moonlight in the trees, the summer breeze is calling me",Note="Strong match in your Singlight projects."};
            report.Results.Add(new Singlight.MatchInfo{Name=new Singlight.SongName{Artist="The Band",Title="Summer"},Reason="Lyrics and melody",Score=.92});
            using(var form=new Singlight.IdentifyWindow(report)){Capture(form,"identify.png");}
            var p=new Singlight.Project{Artist="The Band",Title="Summer",Duration=50,
                Lines=new System.Collections.Generic.List<Singlight.Line>{new Singlight.Line(0,2,"First line"){Check="Match"},new Singlight.Line(2,5,"Second line"){Singer=2,Check="Updated",Detected="An earlier line"},new Singlight.Line(5,9,"Third line"){Singer=3,Check="Review"}}};
            p.Folder=Environment.CurrentDirectory;
            using(var form=new Singlight.Editor(p)){Capture(form,"editor.png");}
        }finally{System.Threading.SynchronizationContext.SetSynchronizationContext(ctx);}
    }
    internal static void Shot(Window w,string name){
        var elem=(FrameworkElement)w.Content;
        elem.Measure(new Size(1484,941));elem.Arrange(new Rect(0,0,1484,941));elem.UpdateLayout();
        var bmp=new RenderTargetBitmap(1484,941,96,96,PixelFormats.Pbgra32);
        bmp.Render(elem);
        var p=new PngBitmapEncoder();p.Frames.Add(BitmapFrame.Create(bmp));
        using(var f=File.Create(name))p.Save(f);
    }
    static async System.Threading.Tasks.Task Check(Studio studio,string[] args){
        if(args.Length==3&&args[0]=="--identify"){
            await studio.TestRecognition(Path.GetFullPath(args[1]),Path.GetFullPath(args[2]));return;
        }
        if(args.Length==2&&args[0]=="--make"){await studio.TestConversion(Path.GetFullPath(args[1]));return;}
        if(args.Length==2&&args[0]=="--recorder"){await studio.TestRecorder(Path.GetFullPath(args[1]));return;}
        if(args.Length==1&&args[0]=="--hum"){await studio.TestHumPage();return;}
        if(args.Length==1&&args[0]=="--browser"){await studio.TestBrowser();return;}
        if(args.Length>1)await studio.TestBridge(Path.GetFullPath(args[1]));
        if(args.Length>0)await studio.TestStage(Path.GetFullPath(args[0]));
        await studio.Demo(Environment.CurrentDirectory);
        var demo=new Singlight.Project{Title="Preview test",Artist="Singlight",Original=Path.GetFullPath("check.mp3"),Duration=12,Dual=true};
        demo.Lines.Add(new Singlight.Line(0,1.4,"Current line"));
        demo.Lines.Add(new Singlight.Line(1.4,2.7,"Next line"));
        using(var preview=new Singlight.SongPreview(demo,demo.Lines,true))
        using(var timer=new System.Windows.Forms.Timer{Interval=50}){
            preview.ShowInTaskbar=false;preview.Opacity=0;
            int ticks=0;bool shown=false,advanced=false;
            timer.Tick+=delegate{
                foreach(System.Windows.Forms.Control control in preview.Controls){
                    if(control.Text=="Current line")shown=true;
                    if(shown&&control.Text=="Next line"&&control.Top==90)advanced=true;
                    if(control.Text=="Render both videos"&&advanced){timer.Stop();((System.Windows.Forms.Button)control).PerformClick();return;}
                }
                if(++ticks>100)preview.Close();
            };
            timer.Start();var result=preview.ShowDialog();
            if(!advanced||result!=System.Windows.Forms.DialogResult.OK)throw new Exception("Whole song preview");
            Console.WriteLine("Full song preview advanced and submitted both renders.");
        }
    }
    [STAThread] public static int Main(string[] args){
        try{
            System.Windows.Forms.Application.EnableVisualStyles();
            var a=new Application();
            var testDir=Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory,"ManualSaveTest-"+Guid.NewGuid().ToString("N")));
            var s=new Studio(testDir.FullName);
            var w=s.Win;w.Width=1500;w.Height=980;w.ShowInTaskbar=false;w.Opacity=0;w.Show();
            w.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
            Shot(w,"idle.png");
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(w.Dispatcher));
            MakerTest();s.TestTabs();
            var task=Check(s,args);
            var frame=new DispatcherFrame();
            task.GetAwaiter().OnCompleted(()=>frame.Continue=false);
            if(!task.IsCompleted)Dispatcher.PushFrame(frame);
            task.GetAwaiter().GetResult();
            w.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
            Shot(w,"take.png");
            if(args.Length<=1){
                w.MinWidth=930;w.MinHeight=620;w.Width=960;w.Height=660;
                w.UpdateLayout();var panel=(FrameworkElement)w.Content;
                panel.Measure(new Size(944,621));panel.Arrange(new Rect(0,0,944,621));panel.UpdateLayout();
                var small=new RenderTargetBitmap(944,621,96,96,PixelFormats.Pbgra32);
                small.Render(panel);
                var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(small));
                using(var f=File.Create("compact.png"))enc.Save(f);
            }
            Console.WriteLine("UI passed");w.Close();return 0;
        }catch(Exception e){Console.Error.WriteLine(e.ToString());return 1;}
    }
 }
}
