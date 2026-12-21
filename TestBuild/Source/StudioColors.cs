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
            // Give the five roles stable identities while adapting their contrast
            // to the same canvas, selection and panel colors as the studio.
            bool light=Colors["Panel"].R>145;
            string[] labels=(light?"454F96 713798 155D9B 505664 894C05":"BFCCFF D2B3FF 95CDFF C2C5D3 FFD397").Split(' ');
            for(int j=0;j<labels.Length;j++){
                Color c=(Color)ColorConverter.ConvertFromString("#"+labels[j]);
                Color panel=Colors["Panel"];
                Colors["Part"+j]=c;
                Colors["Part"+j+"Wash"]=Color.FromRgb((byte)((7*panel.R+c.R)/8),(byte)((7*panel.G+c.G)/8),(byte)((7*panel.B+c.B)/8));
            }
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
        new Look("Sorbet",  "FFEBCF FFFDF7 FFF4E1 FBE3C0 F9DFBD D5AE7E EFD2A9 E6C79A A67844  452814 684529  A23B14 FFFFFF FFDEC7  126062 FFFFFF D6F0EB 187577  B82A44 FFFFFF A31736 FFE0DE"),
        new Look("Afterglow","201221 301D2C 241421 402335 512C3D 7A495D 60384A 764456 AC7088 FFF4ED DCBFBE FFB46B 311D13 583624 F398BE 331528 56273D E38BB5 FF856C 341814 FFAB9D 53242A"),
        new Look("Moonstone","13162B 202440 171B34 292E50 313758 505986 41476C 4C537D 8289C0 F5F5FF C2C7ED C5B0FF 221744 423666 83E1F4 092E3E 23415B 74CBE5 FF91AA 390E23 FFABAE 502337"),
        new Look("Espresso","1D1714 302620 231B18 3C3028 493C33 685446 5C4739 745B4B A08770 FFF6E6 D9C2A9 EDC482 302310 504028 9CDCCD 102C28 284640 83CABB FF936E 381D12 FFAC98 522C26"),
        new Look("Glacier","E3F3FA F8FDFF EDF8FD D6EBF4 CEE6F2 97B8CF B7D8E8 A8CADE 5083A1 0F2D48 3B5973 005D91 FFFFFF D0E9FA 58448D FFFFFF E6E1F7 63549D B62D52 FFFFFF A12543 FFE1EA"),
        new Look("Pistachio","EBF2DA FDFFF6 F3F8E8 E2EDCF DBE7C5 A1B789 C9DAB2 BCD1A1 72895A 25361D 485C39 3E621E FFFFFF DCEFC2 67428C FFFFFF EEE1FB 7A559C B63D2F FFFFFF A32E34 FFE5DE"),
        new Look("Porcelain","F0EFED FFFFFF F8F7F5 EAE8E6 E4E3E1 B4B4B5 D6D5D5 C8C7C6 87868A 20212B 55545E 253D78 FFFFFF DDE6FB 883951 FFFFFF F7DFE6 99506A AD3231 FFFFFF 9B2434 FBE0E4"),
        new Look("Black Gold","090909 171716 10100F 23221F 302E29 625D4E 484438 635F50 978D73 FFF9E6 D3CAB1 F6D06D 281E03 44391C E8E5DB 141411 363632 D8C9A3 FF9076 2B1009 FFA995 46261E"),
        new Look("Neon Tide","03181F 0B2933 061E26 103642 164551 34616D 25515D 356474 65A2B0 E9FDFF B3D7DD 4FF0DD 032C2C 0C4846 B2CAFF 10244B 253C60 79B7FF FF83B7 370D23 FFA0AE 4B2435"),
        new Look("Velvet","200B14 341322 260E19 441A2A 572336 824456 642C42 824157 AA6A80 FFF4F2 EBC2CB FFA4AC 380D1A 5E1F33 FAD17F 30200A 50351B F1C575 FF866C 360D09 FFB1A0 57211D"),
        new Look("Ultraviolet","160D32 241646 1A1039 302155 412C6A 654D96 4D397D 685097 9C81CC F9F5FF D6C6FA DEACFF 300D4C 502769 7BF2E5 062D32 174450 63DBE5 FFA475 341505 FFACB1 542243"),
        new Look("Marigold","FFF2BC FFFDF4 FFF8DA FAEAB1 F7E6A4 C6AC56 EFD992 E7CF7C 938034 35270C 5F5025 804200 FFFFFF FFDF97 174F70 FFFFFF D7EBF3 23668B A42A34 FFFFFF 922235 FFD9D9"),
        new Look("Blueberry","E2E9FF F8FAFF EEF3FF DAE2FC D3DDFB 96A8DA BDCCF2 B2C0EA 647CB6 19254E 394F7D 293EA1 FFFFFF D7DFFF 8B285E FFFFFF F7DDF1 A03C74 B33242 FFFFFF 981F39 FFE1E8"),
        new Look("Rosewood","F6E3D9 FFFAF6 FDF0E9 F2DED2 EFD5C9 BF9585 DFBEB0 D9B2A0 956455 3C1F1B 6C4038 87302B FFFFFF FFDCD3 14574C FFFFFF D6EDE3 267366 A92A45 FFFFFF 93203B F9DAE0"),
        new Look("Silver Sage","DFE9E5 F9FCFA ECF3EE D7E3DC D0DFD7 92ADA1 BED0C6 AEC7BB 5E8474 142F2A 3F5A51 215345 FFFFFF CDE8DC 523A77 FFFFFF E6DDF3 705294 A0332F FFFFFF 922634 FFDFDC")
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
            if(livePane!=null)livePane.ThemeChanged();
            if(recordDisplay!=null)recordDisplay.ThemeChanged();
            Preferences.Data.Appearance=selected.Item.Name;
            if(!Preferences.Save())Say("The color scheme changed for this session only.");
        };
    }
 }
}
