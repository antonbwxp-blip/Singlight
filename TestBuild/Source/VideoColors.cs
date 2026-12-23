using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Drawing.Imaging;
using Singlight;

namespace VoiceRoom {
 internal sealed partial class KaraokePane {
    bool showingColors,restoringColors;
    int colorRevision;
    readonly RotateTransform previewSpin=new RotateTransform();
    readonly RectangleGeometry lyricClip=new RectangleGeometry();
    readonly BitmapImage[] samples=new BitmapImage[Video.Palettes.Length];
    static Color MediaColor(System.Drawing.Color c){return Color.FromRgb(c.R,c.G,c.B);}
    string SelectedVideoColors{get{return Convert.ToString(Choice("Theme").SelectedItem);}}
    void RestorePalette(string name){
        restoringColors=true;
        try{Choice("Theme").SelectedIndex=Array.IndexOf(Video.Palettes,Video.Palette(name));}
        finally{restoringColors=false;}
    }
    void InitVideoColors(){
        var choice=Choice("Theme");
        var list=Get<ListBox>("ColorList");
        var items=Video.Palettes.Select(p=>new PaletteItem(p.Name,MediaColor(p.Canvas),
            MediaColor(p.Accent),MediaColor(p.Glow),MediaColor(p.Light))).ToArray();
        choice.ItemsSource=items;
        RestorePalette(Preferences.Data.VideoColors);
        var dark=items.Where((x,i)=>!Video.Palettes[i].Paper).ToArray();
        var light=items.Where((x,i)=>Video.Palettes[i].Paper).ToArray();
        PaletteItem lastDark=dark[0],lastLight=light[0];
        Action showGroup=()=>{
            bool paper=Video.Palette(SelectedVideoColors).Paper;
            if(paper)lastLight=(PaletteItem)choice.SelectedItem;
            else lastDark=(PaletteItem)choice.SelectedItem;
            list.ItemsSource=paper?light:dark;
            list.SelectedItem=choice.SelectedItem;
            foreach(string name in new[]{"DarkColors","LightColors"}){
                bool activeButton=(name=="LightColors")==paper;
                Btn(name).Background=Studio.BrushFor(activeButton?"AccentWash":"Control");
                Btn(name).Foreground=Studio.BrushFor(activeButton?"AccentText":"Subtle");
            }
        };
        Bind("DarkColors",()=>choice.SelectedItem=lastDark);
        Bind("LightColors",()=>choice.SelectedItem=lastLight);
        choice.SelectionChanged+=delegate{
            if(choice.SelectedIndex<0)return;
            if(!restoringColors){
                Preferences.Data.VideoColors=SelectedVideoColors;
                if(!Preferences.Save())Say("Video colors changed for this session only.");
            }
            if(!Busy&&lightTime.IsRunning)RenderLight(true);
            if(showingColors){
                showGroup();
                UpdateColorPreview();
            }
        };
        list.SelectionChanged+=delegate{
            if(showingColors&&list.SelectedItem!=null)choice.SelectedItem=list.SelectedItem;
        };
        Get<System.Windows.Shapes.Path>("PreviewRim").RenderTransform=previewSpin;
        Label("SampleSweep").Clip=lyricClip;
        Bind("PreviewColors",()=>{
            if(Busy||!Btn("PreviewColors").IsVisible||active!=null||showingColors)return;
            showGroup();
            showingColors=true;
            Show("Options",false);Show("ColorPreview",true);
            View.UpdateLayout();
            var row=list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex) as ListBoxItem;
            if(row!=null)row.Focus();
            UpdateColorPreview();
        });
        Bind("ColorsDone",FinishColorPreview);
        View.PreviewKeyDown+=(sender,e)=>{
            if(showingColors&&e.Key==Key.Escape){e.Handled=true;FinishColorPreview();}
        };
    }
    void FinishColorPreview(){
        CloseColorPreview();Btn("PreviewColors").Focus();
    }
    void CloseColorPreview(){
        if(!showingColors)return;
        showingColors=false;colorRevision++;
        previewSpin.BeginAnimation(RotateTransform.AngleProperty,null);
        lyricClip.BeginAnimation(RectangleGeometry.RectProperty,null);
        Show("ColorPreview",false);Show("Options",active==null);
        Get<Image>("PreviewStage").Source=null;
        Array.Clear(samples,0,samples.Length);
    }
    static BitmapImage DrawSample(VideoPalette palette){
        using(var b=new System.Drawing.Bitmap(960,540,System.Drawing.Imaging.PixelFormat.Format24bppRgb))
        using(var stream=new MemoryStream()){
            Video.Sample(b,palette);
            b.Save(stream,ImageFormat.Png);stream.Position=0;
            var result=new BitmapImage();
            result.BeginInit();result.CacheOption=BitmapCacheOption.OnLoad;
            result.StreamSource=stream;result.EndInit();result.Freeze();return result;
        }
    }
    async void UpdateColorPreview(){
        int revision=++colorRevision,index=Choice("Theme").SelectedIndex;
        var palette=Video.Palettes[index];
        try{
            var image=samples[index];
            if(image==null){
                // Coalesce quick keyboard changes before rendering the next design.
                await Task.Delay(45);
                if(revision!=colorRevision)return;
                image=await Task.Run(()=>DrawSample(palette));
                if(revision!=colorRevision)return;
                samples[index]=image;
            }
            Get<Image>("PreviewStage").Source=image;
            Label("ColorTitle").Text=palette.Name;
            Label("SampleLyric").Foreground=PaletteItem.Solid(MediaColor(palette.Light));
            Label("SampleNext").Foreground=PaletteItem.Solid(MediaColor(palette.Dim));
            var sweep=Label("SampleSweep");
            sweep.Foreground=PaletteItem.Solid(MediaColor(palette.Accent));
            Get<System.Windows.Shapes.Path>("PreviewRim").Stroke=sweep.Foreground;
            previewSpin.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(0,360,TimeSpan.FromSeconds(5)){RepeatBehavior=RepeatBehavior.Forever});
            var full=new Rect(0,0,sweep.ActualWidth,100);
            var frames=new RectAnimationUsingKeyFrames{Duration=TimeSpan.FromSeconds(3.6),RepeatBehavior=RepeatBehavior.Forever};
            frames.KeyFrames.Add(new LinearRectKeyFrame(new Rect(0,0,0,100),TimeSpan.Zero));
            frames.KeyFrames.Add(new LinearRectKeyFrame(full,TimeSpan.FromSeconds(3)));
            lyricClip.BeginAnimation(RectangleGeometry.RectProperty,frames);
        }catch(Exception e){
            if(revision==colorRevision){CloseColorPreview();Warn("Could not preview video colors. "+e.Message);}
        }
    }
 }
}
