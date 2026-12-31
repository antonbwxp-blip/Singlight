using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VoiceRoom {
 internal static class ArtistColors {
    internal const string Name="Artist Colors";
    internal static StudioColors.Look Fallback(){
        return new StudioColors.Look(Name,"24252B 303139 26272F 34353D 40424C 5F6372 494C59 51535E 9297A8 F5F5F8 C9CBD4 B9C7E8 1C2231 404C63 E6BFAE 291F1B 59433D B6C4DF E6BFAE 291F1B FFAEAE 503339",vinyl:"22232C");
    }
    // The same local source as the vinyl, including per-project replacements.
    // Only the small decoded bitmap survives closing the source stream.
    internal static StudioColors.Look Load(Singlight.Project song,BitmapSource preview){
        try{
            if(preview==null&&song!=null&&!String.IsNullOrEmpty(song.Folder)){
                string path=Singlight.YouTube.ProjectCover(song);
                if(File.Exists(path))using(var file=File.OpenRead(path)){
                    var art=new BitmapImage();art.BeginInit();
                    art.CacheOption=BitmapCacheOption.OnLoad;
                    art.StreamSource=file;art.DecodePixelWidth=art.DecodePixelHeight=64;
                    art.EndInit();art.Freeze();preview=art;
                }
            }
            return preview==null?Fallback():FromImage(preview);
        }catch(Exception e){
            if(e is OutOfMemoryException||e is AccessViolationException)throw;
            return Fallback();
        }
    }
    // Pool neighboring shades by hue. A small patch of vivid color can
    // beat a larger area of near-gray paper, sky or letterboxing.
    sealed class Family {
        internal double Weight,R,G,B;
        internal void Add(Color c,double weight){
            R+=c.R*weight;G+=c.G*weight;B+=c.B*weight;Weight+=weight;
        }
        internal Color Mean{get{return Color.FromRgb((byte)Math.Round(R/Weight),(byte)Math.Round(G/Weight),(byte)Math.Round(B/Weight));}}
    }
    internal static StudioColors.Look FromImage(BitmapSource source){
        var image=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
        int w=image.PixelWidth,h=image.PixelHeight;
        var pixels=new byte[4*w*h];image.CopyPixels(pixels,4*w,0);
        var families=Enumerable.Range(0,24).Select(i=>new Family()).ToArray();
        var all=new Family();
        for(int y=0;y<h;y+=Math.Max(1,h/64))for(int x=0;x<w;x+=Math.Max(1,w/64)){
            int n=(y*w+x)*4;
            if(pixels[n+3]<96)continue;
            var c=Color.FromRgb(pixels[n+2],pixels[n+1],pixels[n]);
            all.Add(c,1);
            int chroma=Math.Max(c.R,Math.Max(c.G,c.B))-Math.Min(c.R,Math.Min(c.G,c.B));
            if(chroma<15)continue;
            double hue=System.Drawing.Color.FromArgb(c.R,c.G,c.B).GetHue();
            families[(int)((hue+7.5)/15)%24].Add(c,chroma*chroma);
        }
        if(all.Weight==0)return Fallback();
        var ranked=families.Where(f=>f.Weight>0).OrderByDescending(f=>f.Weight).ToArray();
        bool mono=ranked.Length==0||ranked[0].Weight<all.Weight*22;
        Color baseColor=all.Mean,first=mono?baseColor:ranked[0].Mean;
        var primary=ThemePalette.Hsl(first);
        // Keep the two singers distinguishable even on single-color covers.
        var other=ranked.FirstOrDefault(f=>f.Weight>=ranked[0].Weight*.05&&
            Math.Abs(Math.IEEERemainder(ThemePalette.Hsl(f.Mean)[0]-primary[0],360))>=55);
        Color second=other!=null&&!mono?other.Mean:ThemePalette.Rgb(mono?210:primary[0]+148,mono?22:45,52);
        bool light=ThemePalette.ToneOf(baseColor)>63;
        Color field=StudioColors.Blend(baseColor,first,.48);
        Func<Color,double,double,double,Color> tone=(ink,pale,deep,amount)=>ThemePalette.AtTone(ink,light?pale:deep,amount);
        Color panel=tone(field,96,19,.39),control=tone(field,83,27,.43);
        Color text=tone(field,16,96,.23),accent=tone(first,33,79,1),reply=tone(second,32,78,1);
        Color on=light?Colors.White:Color.FromRgb(19,18,25);
        var colors=new[]{
            tone(field,89,13,.43),panel,tone(field,87,15,.43),tone(field,90,22,.36),control,
            tone(field,67,39,.52),tone(field,78,30,.39),tone(field,73,34,.47),tone(first,43,65,.7),
            text,tone(field,36,79,.39),accent,on,tone(first,86,30,.50),
            reply,on,tone(second,86,30,.50),tone(first,32,78,1),reply,on,
            light?Color.FromRgb(155,40,48):Color.FromRgb(255,168,164),light?Color.FromRgb(255,228,227):Color.FromRgb(78,39,44)
        };
        string tones=String.Join(" ",colors.Select(ThemePalette.Hex));
        var look=new StudioColors.Look(Name,tones,pending:ThemePalette.Hex(tone(field,43,68,.25)),
            recordPaper:ThemePalette.Hex(accent),recordLogo:ThemePalette.Hex(on),vinyl:ThemePalette.Hex(ThemePalette.AtTone(field,16,.75)));
        look.Colors["BrandTile"]=accent;look.Colors["BrandMark"]=on;
        look.Colors["PlayedInk"]=tone(field,47,65,.3);
        look.Colors["LeadIn"]=look.Colors["PendingInk"];
        look.Colors["RepeatLight"]=tone(first,45,78,1);
        return look;
    }
 }

 internal sealed partial class KaraokePane {
    internal Action ArtworkChanged;
    internal BitmapSource CoverImage{
        get{
            var brush=Get<System.Windows.Shapes.Ellipse>("Cover").Fill as ImageBrush;
            return brush==null?null:brush.ImageSource as BitmapSource;
        }
    }
 }
 internal sealed partial class LiveLyricsPane {
    internal Action ArtworkChanged;
    internal Singlight.Project ArtworkSong{get{return project;}}
 }
 internal partial class Studio {
    Action<StudioColors.Look> applyArtist;
    int artRevision;
    bool editingArtist;
    // Opening another song while a thumbnail decodes invalidates the older result.
    async void FollowArtist(){
        int revision=++artRevision;
        if(Preferences.Data.Appearance!=ArtistColors.Name||editingArtist||applyArtist==null||pages==null)return;
        var song=OnLive&&livePane!=null?livePane.ArtworkSong:songProject;
        BitmapSource preview=null;
        if(pages.SelectedIndex==0&&maker!=null){
            preview=maker.CoverImage;
            song=maker.Song;
        }
        var look=await Task.Run(()=>ArtistColors.Load(song,preview));
        // Startup can request artwork before WPF installs its synchronization context.
        try{
            await Win.Dispatcher.InvokeAsync(()=>{
                if(revision!=artRevision||editingArtist||Preferences.Data.Appearance!=ArtistColors.Name||!Win.IsLoaded)return;
                applyArtist(look);
            },System.Windows.Threading.DispatcherPriority.Loaded);
        }catch(TaskCanceledException){ /* The window closed during startup. */ }
    }
 }
}
