using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace VoiceRoom {
 // Identical swatch layout for the two independent color selectors.
 internal class PaletteItem {
    public string Name{get;private set;}
    public Brush BaseColor{get;private set;}
    public Brush First{get;private set;}
    public Brush Second{get;private set;}
    public Brush Third{get;private set;}
    public override string ToString(){return Name;}
    internal static SolidColorBrush Solid(Color c){
        var brush=new SolidColorBrush(c);brush.Freeze();return brush;
    }
    internal PaletteItem(string name,Color canvas,Color a,Color b,Color c){
        Name=name;BaseColor=Solid(canvas);First=Solid(a);Second=Solid(b);Third=Solid(c);
    }
 }
 internal static class StudioColors {
    // Group surfaces, typography, actions and their contrasting text.
    const string Roles="Canvas Panel Inset Tray Control Edge Line Track Handle Text Subtle Accent OnAccent AccentWash Second OnSecond SecondWash Slider Coral OnCoral Danger DangerWash";
    internal sealed class Look {
        internal readonly Dictionary<string,Color> Colors=new Dictionary<string,Color>();
        internal readonly PaletteItem Item;
        internal Look(string name,string tones){
            var keys=Roles.Split(' ');var values=tones.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            if(keys.Length!=values.Length)throw new ArgumentException(name);
            for(int i=0;i<keys.Length;i++)Colors[keys[i]]=(Color)ColorConverter.ConvertFromString("#"+values[i]);
            Item=new PaletteItem(name,Colors["Canvas"],Colors["Accent"],Colors["Second"],Colors["Coral"]);
        }
    }
    internal static readonly Look[] All={
        new Look("Studio",  "101118 1B1D29 12141E 242633 30313F 404154 343747 404155 626681  F6F3F0 B9BDD2  80DEB6 122D26 253B37  D3C8FF 241E34 3D3955 BAAAF8  FF896F 291A20 FFAE9F 382633"),
        new Look("Daylight","EDF3FA FFFFFF F6F9FE E3ECF7 DDE7F4 ACBFD6 D2DEEC C5D3E6 758DAA  15273E 435974  006B69 FFFFFF D5F1EB  5142A6 FFFFFF EAE6FF 6755BA  C63F37 FFFFFF A32A38 FFE1E5"),
        new Look("Lagoon",  "0B132B 16243D 0D1931 1C304D 243E5E 426184 314765 425F7C 688AAA  F3F9FF B2C8E2  5FDED5 09292D 163D46  94C8FF 092344 253F64 75B6FB  FFB989 362410 FFA494 482938"),
        new Look("Mulberry","1B1023 2B1933 211328 382039 472D4C 6C486F 543455 674167 98759F  FFF3FA D6BCCD  F4A7C3 391529 51273D  F8D6A3 301B26 4D3440 F1BD8A  FF917B 3A1422 FFB499 512535"),
        new Look("Grove",   "0C1C19 162D28 0D221F 1E3832 29463E 48665D 35544B 46675D 719588  F5F4E4 B7CEC0  C4E699 192A17 31492A  83DDCB 10352A 21493F 71CEBB  FFB573 322217 FFA995 483027"),
        new Look("Linen",   "F4EEDF FFFCF4 F8F4E7 ECE7D5 E6E2CF BDB69D DCD6C1 D4CCB3 88826C  302D22 5F5948  38603D FFFFFF DDEAD2  8B4528 FFFFFF F4DFCC B15E34  AB374B FFFFFF 9E2947 F9DDDF"),
        new Look("Bloom",   "FBEAF1 FFFBFC FFF3F6 F7DEE9 F4DCE5 D4A5B9 EFD0DD E7C3D3 AC6888  411D31 704259  9F285B FFFFFF FAD8E6  713F8B FFFFFF F0E1F8 9C55A0  B23429 FFFFFF A51A40 FFE1E3"),
        new Look("Seafoam", "DFF4EA FBFFFB EFFAF4 D2EDE3 D0EBE2 95BDB0 BADED2 B0D6CB 5D9281  113833 385F59  006657 FFFFFF C0EED9  185788 FFFFFF D5EAF6 2876A7  BA3C28 FFFFFF 972439 FFE1E1"),
        new Look("Wisteria","EEE9FC FDFCFF F5F1FF E6E0F6 E4DDF8 B6A9D8 DBD2F1 CCC1EB 8D7CBE  2B2048 534772  6232A0 FFFFFF E9D8FF  145D83 FFFFFF DCEBF9 227BA4  B12A57 FFFFFF 952144 FBE1ED"),
        new Look("Sorbet",  "FFEBCF FFFDF7 FFF4E1 FBE3C0 F9DFBD D5AE7E EFD2A9 E6C79A A67844  452814 684529  A23B14 FFFFFF FFDEC7  126062 FFFFFF D6F0EB 187577  B82A44 FFFFFF A31736 FFE0DE")
    };
    static readonly Dictionary<string,SolidColorBrush> Live=new Dictionary<string,SolidColorBrush>();
    static Look current=All[0];
    internal static System.Drawing.Color Drawing(string role){
        var c=current.Colors[role];
        return System.Drawing.Color.FromArgb(c.R,c.G,c.B);
    }
    // Controls constructed in code (including the waveform and EQ chart)
    // retain a live brush. Styles and templates use dynamic resources.
    internal static SolidColorBrush Get(string role){
        SolidColorBrush value;
        if(!Live.TryGetValue(role,out value))Live[role]=value=new SolidColorBrush(current.Colors[role]);
        return value;
    }
    internal static void Apply(Look look){
        current=look;
        foreach(var pair in Live.ToArray())pair.Value.Color=look.Colors[pair.Key];
        foreach(var pair in look.Colors)
            Application.Current.Resources["Sl"+pair.Key]=PaletteItem.Solid(pair.Value);
        foreach(Window w in Application.Current.Windows)Studio.ThemeCaption(w);
    }
 }
 internal partial class Studio {
    void InitAppearance(){
        var picker=Pick("AppColors");
        var saved=Preferences.Data.Appearance;
        var initial=StudioColors.All.FirstOrDefault(x=>x.Item.Name==saved)??StudioColors.All[0];
        StudioColors.Apply(initial);
        picker.ItemsSource=StudioColors.All.Select(x=>x.Item).ToArray();
        picker.SelectedItem=initial.Item;
        picker.SelectionChanged+=delegate{
            if(picker.SelectedIndex<0)return;
            var selected=StudioColors.All[picker.SelectedIndex];
            StudioColors.Apply(selected);
            Preferences.Data.Appearance=selected.Item.Name;
            if(!Preferences.Save())Say("The color scheme changed for this session only.");
        };
    }
 }
}
