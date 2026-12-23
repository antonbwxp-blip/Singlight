using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Project=Singlight.Project;

namespace VoiceRoom {
 // The original cover belongs to the conversion. Only the project-specific
 // override is editable, so reset also works for missing or inherited art.
 internal static class CoverEditor {
    internal static BitmapSource Read(string path){
        using(var stream=File.OpenRead(path)){
            if(stream.Length>64L*1024*1024)throw new IOException("Choose a picture smaller than 64 MB.");
            var frame=BitmapFrame.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
            int w=frame.PixelWidth,h=frame.PixelHeight;
            if(w<1||h<1||(long)w*h>100000000)throw new IOException("Choose an image up to 100 megapixels.");
            int orientation=1;
            try{
                var data=frame.Metadata as BitmapMetadata;
                if(data!=null)orientation=Convert.ToInt32(data.GetQuery("/app1/ifd/{ushort=274}")??data.GetQuery("/ifd/{ushort=274}")??1);
            }catch(NotSupportedException){}catch(ArgumentException){}catch(FileFormatException){}
            stream.Position=0;
            var image=new BitmapImage();
            image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;
            if(Math.Max(w,h)>2560){
                if(w>=h)image.DecodePixelWidth=2560;else image.DecodePixelHeight=2560;
            }
            image.EndInit();image.Freeze();
            if(orientation<2||orientation>8)return image;
            var transform=new TransformGroup();
            if(orientation==2||orientation==4||orientation==5||orientation==7)
                transform.Children.Add(new ScaleTransform(-1,1));
            int angle=orientation==3||orientation==4?180:orientation==5||orientation==8?270:orientation>=6?90:0;
            transform.Children.Add(new RotateTransform(angle));
            var oriented=new TransformedBitmap(image,transform);oriented.Freeze();return oriented;
        }
    }
    internal static BitmapSource Crop(BitmapSource photo,double x,double y){
        int size=Math.Min(photo.PixelWidth,photo.PixelHeight);
        int left=(int)Math.Round(Math.Max(0,Math.Min(1,x))*(photo.PixelWidth-size));
        int top=(int)Math.Round(Math.Max(0,Math.Min(1,y))*(photo.PixelHeight-size));
        var square=new CroppedBitmap(photo,new Int32Rect(left,top,size,size));
        square.Freeze();return square;
    }
    internal static void Save(Project song,BitmapSource square){
        string dest=song.PathFor(song.CustomCoverName);
        if(!File.Exists(song.PathFor("Song.singlight")))throw new IOException("Reopen this project before changing the cover.");
        if((File.GetAttributes(song.Folder)&FileAttributes.ReparsePoint)!=0||
           File.Exists(dest)&&(File.GetAttributes(dest)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("Choose a project without a linked cover or folder.");
        if(square==null){File.Delete(dest);return;}
        if(square.PixelWidth!=square.PixelHeight)throw new ArgumentException("Crop the picture to a square.");
        string tmp=Path.Combine(song.Folder,Guid.NewGuid().ToString("N")+".part");
        try{
            if(square.PixelWidth>640){
                double ratio=640.0/square.PixelWidth;
                square=new TransformedBitmap(square,new ScaleTransform(ratio,ratio));
            }
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(square,null,null,null));
            using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))encoder.Save(output);
            Singlight.SafeFiles.Commit(tmp,dest);
        }finally{Singlight.SafeFiles.Discard(tmp);}
    }
    static BitmapSource Preview(string path){
        if(!File.Exists(path))return null;
        try{return Crop(Read(path),.5,.5);}
        catch(Exception ex){if(ex is OutOfMemoryException)throw;return null;}
    }
    internal static bool Edit(Window owner,Project song){
        bool custom=File.Exists(song.PathFor(song.CustomCoverName)),changed=false;
        BitmapSource chosen=null;
        bool ok=LiveLyricsPane.Dialog(owner,"Cover art","Apply",body=>{
            var art=new System.Windows.Shapes.Ellipse{Width=210,Height=210,Focusable=true,
                Stroke=StudioColors.Get("Edge"),StrokeThickness=1};
            System.Windows.Automation.AutomationProperties.SetName(art,"Cover preview");
            var empty=new TextBlock{Text="No cover",Foreground=StudioColors.Get("Subtle"),
                VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,IsHitTestVisible=false};
            var frame=new Grid{Margin=new Thickness(0,4,0,8)};
            frame.Children.Add(art);frame.Children.Add(empty);body.Children.Add(frame);
            var hint=new TextBlock{Foreground=StudioColors.Get("Subtle"),FontSize=13,TextAlignment=TextAlignment.Center,
                TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,14)};
            body.Children.Add(hint);
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
            var choose=new Button{Content="Choose picture…"};
            var reset=new Button{Content="Restore original",Margin=new Thickness(8,0,0,0),IsEnabled=custom};
            buttons.Children.Add(choose);buttons.Children.Add(reset);body.Children.Add(buttons);
            LiveLyricsPane.Caption(body,"Applies to this project and future videos. Your original artwork and existing exports stay unchanged.");
            BitmapSource photo=null;
            double x=.5,y=.5;
            Action<BitmapSource> display=image=>{
                empty.Visibility=image==null?Visibility.Visible:Visibility.Collapsed;
                art.Fill=image==null?(Brush)StudioColors.Get("Control"):new ImageBrush(image){Stretch=Stretch.Fill};
                bool canPan=photo!=null&&photo.PixelWidth!=photo.PixelHeight;
                art.Cursor=canPan?Cursors.SizeAll:Cursors.Arrow;
                hint.Text=canPan?"Drag the picture or use the arrow keys to adjust the crop.":song.Title;
            };
            display(Preview(Singlight.YouTube.ProjectCover(song)));
            Action<double,double> pan=(dx,dy)=>{
                if(photo==null)return;
                int w=photo.PixelWidth,h=photo.PixelHeight;
                if(w>h)x=Math.Min(1,Math.Max(0,x-dx*h/(w-h)));
                if(h>w)y=Math.Min(1,Math.Max(0,y-dy*w/(h-w)));
                chosen=Crop(photo,x,y);display(chosen);
            };
            Point last=new Point();
            art.MouseLeftButtonDown+=(s,e)=>{
                if(photo==null)return;
                last=e.GetPosition(art);art.Focus();art.CaptureMouse();e.Handled=true;
            };
            art.MouseMove+=(s,e)=>{
                if(!art.IsMouseCaptured)return;
                Point p=e.GetPosition(art);
                pan((p.X-last.X)/art.Width,(p.Y-last.Y)/art.Height);last=p;
            };
            art.MouseLeftButtonUp+=(s,e)=>art.ReleaseMouseCapture();
            art.KeyDown+=(s,e)=>{
                if(photo==null)return;
                switch(e.Key){
                    case Key.Left:pan(-.03,0);break;case Key.Right:pan(.03,0);break;
                    case Key.Up:pan(0,-.03);break;case Key.Down:pan(0,.03);break;
                    default:return;
                }
                e.Handled=true;
            };
            choose.Click+=delegate{
                var picker=new OpenFileDialog{Title="Choose cover art",
                    Filter="Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.gif",CheckFileExists=true};
                var window=Window.GetWindow(body);
                if(picker.ShowDialog(window)!=true)return;
                try{
                    var input=Read(picker.FileName);
                    var center=Crop(input,.5,.5);
                    photo=input;chosen=center;x=y=.5;changed=true;reset.IsEnabled=true;
                    display(chosen);art.Focus();
                }catch(Exception ex){MessageBox.Show(window,"Could not open this picture. "+ex.Message,"Cover art");}
            };
            reset.Click+=delegate{
                photo=chosen=null;changed=custom;reset.IsEnabled=false;
                display(Preview(Singlight.YouTube.OriginalCover(song)));
            };
        },()=>{if(changed)Save(song,chosen);return null;});
        return ok&&changed;
    }
 }

 internal partial class Studio {
    void EditCover(Project song){
        if(song==null||Locked||ToolsOpen)return;
        try{
            if(!CoverEditor.Edit(Win,song))return;
            string file=song.PathFor("Song.singlight");
            if(recordDisplay!=null&&recordParts!=null&&SongKey.SameFile(recordParts.File,file)){
                recordDisplay.Artwork(song);
                Say("Cover art updated.");
            }
            if(livePane!=null)livePane.UpdateCover(song);
            if(maker!=null)maker.UpdateCover(song);
        }catch(Exception ex){MessageBox.Show(Win,ex.Message,"Cover art");}
    }
 }
 internal sealed partial class LiveLyricsPane {
    internal Action<Project> EditCover;
    internal void UpdateCover(Project song){
        if(!SongKey.SameFile(CurrentFile,song.PathFor("Song.singlight")))return;
        stage.Artwork(song);Status("Cover art updated.");
    }
 }
 internal sealed partial class KaraokePane {
    internal void UpdateCover(Project song){
        if(Song!=null&&SongKey.SameFile(Song.PathFor("Song.singlight"),song.PathFor("Song.singlight")))
            Cover(Singlight.YouTube.ProjectCover(song));
    }
 }
}
