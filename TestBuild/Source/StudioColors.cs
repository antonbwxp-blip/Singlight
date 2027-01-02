using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace VoiceRoom {
 // Identical swatch layout for the two independent color selectors.
 internal class PaletteItem {
    public string Name{get;private set;}
    // Keep Name stable for existing palettes, font overrides and disabled shows.
    public string DisplayName{get{return Name=="Dark Red"?"Hellscape":
        String.Equals(Name,"Hellscape",StringComparison.OrdinalIgnoreCase)?Name+" (custom)":Name;}}
    public bool IsCustomized{get;internal set;}
    public string ThemeGroup{get{return ThemePalette.GroupFor(Name);}}
    public Brush BaseColor{get;private set;}
    public Brush First{get;private set;}
    public Brush Second{get;private set;}
    public Brush Third{get;private set;}
    public override string ToString(){return DisplayName;}
    internal static SolidColorBrush Solid(Color c){
        var brush=new SolidColorBrush(c);brush.Freeze();return brush;
    }
    internal PaletteItem(string name,Color canvas,Color a,Color b,Color c){
        Name=name;BaseColor=Solid(canvas);First=Solid(a);Second=Solid(b);Third=Solid(c);
    }
 }
 internal static class StudioColors {
    // Official Studio mark, also used on exported video and in Room.ico.
    internal const string LogoTile="#FF7A5C",LogoWave="#362933";
    // Group surfaces, typography, actions and their contrasting text.
    internal const string Roles="Canvas Panel Inset Tray Control Edge Line Track Handle Text Subtle Accent OnAccent AccentWash Second OnSecond SecondWash Slider Coral OnCoral Danger DangerWash";
    internal sealed class Look {
        internal int? PreviewHandleShadow;
        internal readonly Dictionary<string,Color> Colors=new Dictionary<string,Color>();
        internal readonly PaletteItem Item;
        internal readonly Color? PendingInk;
        internal Look(string name,Look source){
            foreach(var c in source.Colors)Colors.Add(c.Key,c.Value);
            PendingInk=source.PendingInk;
            Item=new PaletteItem(name,Colors["Canvas"],Colors["Accent"],Colors["Second"],Colors["Coral"]);
        }
        internal Look(string name,string tones,string pending=null,string accentText=null,string leadIn=null,
            string recordPaper=null,string recordLogo=null,string playedInk=null,Color? pendingBase=null,string vinyl=null){
            if(pending!=null)PendingInk=(Color)ColorConverter.ConvertFromString("#"+pending);
            var keys=Roles.Split(' ');var values=tones.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            if(keys.Length!=values.Length)throw new ArgumentException(name);
            for(int i=0;i<keys.Length;i++)Colors[keys[i]]=(Color)ColorConverter.ConvertFromString("#"+values[i]);
            Colors["Vinyl"]=vinyl==null?DefaultVinyl:(Color)ColorConverter.ConvertFromString("#"+vinyl);
            Colors["RecordPaper"]=recordPaper!=null?(Color)ColorConverter.ConvertFromString("#"+recordPaper):LabelPaper(Colors["Accent"],Colors["Second"],Colors["Panel"].R>145);
            Colors["RecordLogo"]=recordLogo!=null?(Color)ColorConverter.ConvertFromString("#"+recordLogo):LabelLogo(Colors["RecordPaper"]);
            // Deep fills can use lighter ink for small labels and icons.
            Colors["AccentText"]=accentText==null?Colors["Accent"]:(Color)ColorConverter.ConvertFromString("#"+accentText);
            foreach(string key in new[]{"Text","Subtle","Accent","Second","AccentText"})Colors["Ui"+key]=Colors[key];
            Colors["ButtonText"]=Colors["UiText"];
            Colors["PlayedInk"]=playedInk!=null?(Color)ColorConverter.ConvertFromString("#"+playedInk):PlayedColor(Colors["AccentText"],Colors["Panel"]);
            Colors["RecordingLight"]=DefaultRecordingLight;
            Colors["RepeatLight"]=DefaultRepeatLight(Colors["Accent"]);
            Colors["RecordingOff"]=OffColor(Colors["Control"]);
            Colors["IndicatorOff"]=OffColor(Colors["Control"]);
            Colors["PendingInk"]=PendingInk??pendingBase??Colors["Text"];
            Colors["RecordMe"]=Colors["SmartButton"]=Colors["Accent"];
            Colors["SmartText"]=Colors["OnAccent"];

            Colors["RecordSecond"]=Colors["SheetSecond"]=Colors["Second"];
            Colors["SheetMe"]=Colors["AccentText"];
            Colors["SheetSelection"]=SelectionColor(Colors["Accent"],Colors["Panel"]);
            Colors["LivePreview"]=Colors["Accent"];
            Colors["LivePreviewText"]=Colors["OnAccent"];
            Colors["FolderIcon"]=Colors["Second"];
            Colors["GearIcon"]=Colors["Text"];
            bool darkLogo=name=="Dark Red"||name=="Mono Black";
            Colors["BrandTile"]=darkLogo?Colors["Text"]:Color.FromRgb(255,137,111);
            Colors["BrandMark"]=darkLogo?Colors["Canvas"]:Color.FromRgb(37,27,35);
            if(name=="Studio"){
                Colors["BrandTile"]=(Color)ColorConverter.ConvertFromString(LogoTile);
                Colors["BrandMark"]=(Color)ColorConverter.ConvertFromString(LogoWave);
            }
            if(name=="Listening Room"){
                Colors["BrandTile"]=Colors["Handle"];
                Colors["BrandMark"]=Colors["OnSecond"];
                Colors["RepeatLight"]=Color.FromRgb(191,127,82);
                // Brass and rose on the cream sheet, independent of the TV and controls.
                Colors["SheetMe"]=Color.FromRgb(133,96,28);
                Colors["SheetSecond"]=Color.FromRgb(164,62,88);
                if(playedInk==null)Colors["PlayedInk"]=Color.FromRgb(25,15,13);
                Colors["SheetSelection"]=Color.FromRgb(0,90,151);
                Colors["RecordMe"]=Color.FromRgb(233,200,162);
                Colors["RecordSecond"]=Color.FromRgb(231,170,226);
            }
            else if(name==NightRoom){
                Colors["BrandTile"]=Colors["Accent"];
                Colors["BrandMark"]=Colors["Canvas"];
                Colors["RepeatLight"]=Color.FromRgb(230,208,181);
                // The automatic warm selection looks too close to the lead singer.
                Colors["SheetSelection"]=Color.FromRgb(241,166,190);
            }
            Colors["TabTrack"]=Colors["Track"];
            Colors["TabShadow"]=System.Windows.Media.Colors.Black;
            Colors["TabRim"]=System.Windows.Media.Colors.White;
            Colors["TabHighlight"]=name==NightRoom?Colors["Accent"]:System.Windows.Media.Colors.White;
            Colors["SwitchOff"]=Colors["Tray"];
            Colors["SwitchOn"]=name=="Listening Room"?Colors["Slider"]:DefaultSwitchOn(Colors["Accent"],Colors["Tray"],Colors["Text"]);
            Colors["SliderShadow"]=Colors["ToggleShadow"]=System.Windows.Media.Colors.Black;
            Colors["LeadIn"]=leadIn==null?(Colors["Panel"].R>145?Color.FromRgb(64,64,64):Color.FromRgb(208,208,208)):
                (Color)ColorConverter.ConvertFromString("#"+leadIn);
            Item=new PaletteItem(name,Colors["Canvas"],Colors["Accent"],Colors["Second"],Colors["Coral"]);
        }
    }
    internal static readonly Color DefaultRecordingLight=Color.FromRgb(186,56,63);
    internal static Color OffColor(Color face){return Blend(face,Colors.Black,.45);}
    internal static Color DefaultSwitchOn(Color accent,Color tray,Color text){
        double contrast=Math.Abs(.299*(accent.R-tray.R)+.587*(accent.G-tray.G)+.114*(accent.B-tray.B));
        return contrast>=65?accent:Blend(accent,text,.62);
    }
    internal static Color DefaultRepeatLight(Color accent){
        // Lift dark preset accents, but keep explicit user colors exact.
        int peak=Math.Max(accent.R,Math.Max(accent.G,accent.B));
        if(peak-Math.Min(accent.R,Math.Min(accent.G,accent.B))<12)return Color.FromRgb(0,202,125);
        return peak<180?Blend(accent,Colors.White,(180.0-peak)/(255-peak)):accent;
    }
    // The light source here is the LED itself, independent of the stage.
    static Color LensLight(Color c,double lift){
        return Blend(c,Colors.White,RedHighlights?lift*.57:lift);
    }
    internal static RadialGradientBrush LampLens(Color c){
        var lens=new RadialGradientBrush();
        lens.GradientStops.Add(new GradientStop(LensLight(c,.93),0));
        lens.GradientStops.Add(new GradientStop(LensLight(c,.50),.34));
        lens.GradientStops.Add(new GradientStop(c,.68));
        lens.GradientStops.Add(new GradientStop(Blend(c,Colors.Black,.28),1));
        lens.Freeze();return lens;
    }
    internal static RadialGradientBrush LampGlow(Color lamp){
        var halo=new RadialGradientBrush(lamp,Color.FromArgb(0,lamp.R,lamp.G,lamp.B));
        halo.GradientStops[0].Offset=.32;
        halo.Opacity=.45;halo.Freeze();return halo;
    }
    static LinearGradientBrush IdleLens(Color c,bool soft=false){
        var brush=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        brush.GradientStops.Add(new GradientStop(Blend(c,Colors.Black,soft?.16:.45),0));
        brush.GradientStops.Add(new GradientStop(c,.45));
        brush.GradientStops.Add(new GradientStop(LensLight(c,.17),1));
        brush.Freeze();return brush;
    }
    // Used only to restore custom copies saved before Black was retired.
    internal static Color DefaultVinyl{get{return Color.FromRgb(10,12,20);}}
    internal static readonly Look LegacyBlack=new Look("Black","000000 060101 020000 0C0202 100302 3C120F 240A08 210907 75241F  B60C1C B20C1B  6A211C DC383C 100303  B10C1C 000000 050101 A83C32  461512 D3363A D03539 220A08",pending:"C60A1C",accentText:"B60C1C",leadIn:"6A0A0B");
    static Look MonoWhite(){
        var look=new Look("Mono White","D4D4D4 E9E9E9 CDCDCD D3D3D3 E9E9E9 C2C2C2 D3D3D3 CACACA CECECE 7C7C7C 747474 A7A7A7 3B3B3B C0C0C0 909090 747474 C4C4C4 AAAAAA 757575 874242 6D6D6D D0D0D0",
            pending:"949494",accentText:"8E8E8E",leadIn:"595959",recordPaper:"CBC9C9",recordLogo:"B1B1B1",playedInk:"B1B1B1",vinyl:"E9E9E9");
        look.Colors["RecordingLight"]=(Color)ColorConverter.ConvertFromString("#AB3C42");
        look.Colors["RecordingOff"]=(Color)ColorConverter.ConvertFromString("#686868");
        look.Colors["LivePreview"]=(Color)ColorConverter.ConvertFromString("#C1C0C0");
        look.Colors["LivePreviewText"]=(Color)ColorConverter.ConvertFromString("#676767");
        look.Colors["SliderShadow"]=(Color)ColorConverter.ConvertFromString("#2B2B2B");
        look.Colors["ToggleShadow"]=(Color)ColorConverter.ConvertFromString("#C0C0C0");
        look.Colors["RepeatLight"]=(Color)ColorConverter.ConvertFromString("#C7ECDF");
        look.Colors["RecordMe"]=(Color)ColorConverter.ConvertFromString("#7A7A7A");
        look.Colors["RecordSecond"]=(Color)ColorConverter.ConvertFromString("#909090");
        look.Colors["SheetMe"]=(Color)ColorConverter.ConvertFromString("#8E8E8E");
        look.Colors["SheetSecond"]=(Color)ColorConverter.ConvertFromString("#ABABAB");
        look.Colors["SheetSelection"]=(Color)ColorConverter.ConvertFromString("#2D4864");
        look.Colors["SmartButton"]=(Color)ColorConverter.ConvertFromString("#A7A7A7");
        look.Colors["SmartText"]=(Color)ColorConverter.ConvertFromString("#666666");
        look.Colors["SwitchOn"]=(Color)ColorConverter.ConvertFromString("#969696");
        look.Colors["SwitchOff"]=(Color)ColorConverter.ConvertFromString("#D3D3D3");
        look.Colors["TabTrack"]=(Color)ColorConverter.ConvertFromString("#CACACA");
        look.Colors["TabShadow"]=(Color)ColorConverter.ConvertFromString("#7C7C7C");
        look.Colors["TabRim"]=(Color)ColorConverter.ConvertFromString("#E9E9E9");
        look.Colors["UiText"]=(Color)ColorConverter.ConvertFromString("#4F4F4F");
        look.Colors["UiSubtle"]=(Color)ColorConverter.ConvertFromString("#808080");
        look.Colors["UiAccent"]=(Color)ColorConverter.ConvertFromString("#A7A7A7");
        look.Colors["UiSecond"]=(Color)ColorConverter.ConvertFromString("#8E8E8E");
        look.Colors["UiAccentText"]=(Color)ColorConverter.ConvertFromString("#404040");
        look.Colors["FolderIcon"]=(Color)ColorConverter.ConvertFromString("#4F4F4F");
        look.Colors["ButtonText"]=(Color)ColorConverter.ConvertFromString("#4F4F4F");
        look.Colors["TabHighlight"]=(Color)ColorConverter.ConvertFromString("#E9E9E9");
        look.Colors["GearIcon"]=(Color)ColorConverter.ConvertFromString("#4F4F4F");
        look.Colors["BrandTile"]=(Color)ColorConverter.ConvertFromString("#A3A1A1");
        look.Colors["BrandMark"]=(Color)ColorConverter.ConvertFromString("#CDCDCD");
        look.Colors["IndicatorOff"]=(Color)ColorConverter.ConvertFromString("#868686");
        return look;
    }
    static Look MonoBlack(){
        var look=new Look("Mono Black","111111 111111 131313 161616 131313 2F2F2F 424242 2B2B2B 4B4B4B 4B4B4B 919191 232323 A6A6A6 080808 878787 F7F7F7 383838 676767 1B1B1B 411C1C FFFFFF 222222",
            pending:"989898",accentText:"CBCBCB",leadIn:"F8F8F8",recordPaper:"353537",recordLogo:"25221E",playedInk:"424242",vinyl:"000000");
        look.Colors["UiText"]=Color.FromRgb(146,146,146);
        look.Colors["UiSubtle"]=Color.FromRgb(139,139,139);
        look.Colors["UiAccent"]=Color.FromRgb(43,43,43);
        look.Colors["UiAccentText"]=Color.FromRgb(114,114,114);
        look.Colors["ButtonText"]=Color.FromRgb(143,143,143);
        look.Colors["GearIcon"]=Color.FromRgb(134,134,134);
        look.Colors["RecordingLight"]=Color.FromRgb(212,114,119);
        look.Colors["RecordingOff"]=Color.FromRgb(23,23,23);
        look.Colors["SliderShadow"]=look.Colors["ToggleShadow"]=look.Colors["TabShadow"]=Color.FromRgb(17,17,17);
        look.Colors["RepeatLight"]=Color.FromRgb(131,78,0);
        look.Colors["RecordMe"]=Color.FromRgb(81,81,81);
        look.Colors["RecordSecond"]=Color.FromRgb(227,227,227);
        look.Colors["SheetSecond"]=Color.FromRgb(97,97,97);
        look.Colors["SheetMe"]=Color.FromRgb(173,173,173);
        look.Colors["SheetSelection"]=Color.FromRgb(239,244,248);
        look.Colors["SwitchOn"]=Color.FromRgb(99,99,99);
        look.Colors["TabTrack"]=Color.FromRgb(40,40,40);
        look.Colors["TabRim"]=Color.FromRgb(166,166,166);
        return look;
    }
    internal static Look PreviousMonoBlack(){
        var look=new Look("Mono Black","111111 111111 131313 161616 131313 2F2F2F 3C3C3C 2B2B2B 424242 3A3A3A 616161 232323 707070 181818 5C5C5C EAEAEA 363636 525252 1B1B1B 411C1C FFFFFF 222222",
            pending:"6E6E6E",accentText:"949494",leadIn:"EDEDED",recordPaper:"333335",recordLogo:"25221E",playedInk:"3C3C3C",vinyl:"000000");
        look.Colors["ButtonText"]=Color.FromRgb(115,115,115);
        look.Colors["UiText"]=Color.FromRgb(98,98,98);
        look.Colors["GearIcon"]=Color.FromRgb(91,91,91);
        look.Colors["UiSubtle"]=Color.FromRgb(94,94,94);
        look.Colors["UiAccentText"]=Color.FromRgb(80,80,80);
        look.Colors["RecordingLight"]=(Color)ColorConverter.ConvertFromString("#B5373D");
        look.Colors["RecordingOff"]=(Color)ColorConverter.ConvertFromString("#171717");
        look.Colors["SliderShadow"]=(Color)ColorConverter.ConvertFromString("#111111");
        look.Colors["ToggleShadow"]=(Color)ColorConverter.ConvertFromString("#111111");
        look.Colors["RepeatLight"]=(Color)ColorConverter.ConvertFromString("#794700");
        look.Colors["RecordMe"]=(Color)ColorConverter.ConvertFromString("#464646");
        look.Colors["RecordSecond"]=(Color)ColorConverter.ConvertFromString("#C3C3C3");
        look.Colors["SheetSecond"]=(Color)ColorConverter.ConvertFromString("#C3C3C3");
        look.Colors["SheetSelection"]=(Color)ColorConverter.ConvertFromString("#DCE6EF");
        look.Colors["SwitchOn"]=(Color)ColorConverter.ConvertFromString("#505050");
        look.Colors["TabTrack"]=(Color)ColorConverter.ConvertFromString("#282828");
        look.Colors["TabShadow"]=(Color)ColorConverter.ConvertFromString("#111111");
        look.Colors["TabRim"]=Color.FromRgb(120,120,120);
        return look;
    }
    static Look DarkRed(){
        var look=new Look("Dark Red","210000 200404 271515 150505 150505 39120E 210000 3F130D 471714 780C04 AE0C19 771A11 32090B 230707 AB0C1B 131313 220404 6B1B15 401411 D4383C D2373B 290E09",
            pending:"980715",accentText:"7D0812",leadIn:"5F080A",recordPaper:"460B0E",recordLogo:"36211E",playedInk:"3A070D",vinyl:"120404");
        look.Colors["RecordingLight"]=(Color)ColorConverter.ConvertFromString("#D31A1A");
        look.Colors["RecordingOff"]=(Color)ColorConverter.ConvertFromString("#230904");
        look.Colors["LivePreview"]=(Color)ColorConverter.ConvertFromString("#1B0605");
        look.Colors["LivePreviewText"]=(Color)ColorConverter.ConvertFromString("#87181D");
        look.Colors["SliderShadow"]=(Color)ColorConverter.ConvertFromString("#0F0F0F");
        look.Colors["ToggleShadow"]=(Color)ColorConverter.ConvertFromString("#0F0F0F");
        look.Colors["RepeatLight"]=(Color)ColorConverter.ConvertFromString("#D31A1A");
        look.Colors["RecordMe"]=(Color)ColorConverter.ConvertFromString("#4B110B");
        look.Colors["RecordSecond"]=(Color)ColorConverter.ConvertFromString("#AB0C1B");
        look.Colors["SheetMe"]=(Color)ColorConverter.ConvertFromString("#910916");
        look.Colors["SheetSecond"]=(Color)ColorConverter.ConvertFromString("#50050D");
        look.Colors["SheetSelection"]=(Color)ColorConverter.ConvertFromString("#B2251D");
        look.Colors["SmartButton"]=(Color)ColorConverter.ConvertFromString("#2D2423");
        look.Colors["SmartText"]=(Color)ColorConverter.ConvertFromString("#B92228");
        look.Colors["SwitchOn"]=(Color)ColorConverter.ConvertFromString("#591913");
        look.Colors["SwitchOff"]=(Color)ColorConverter.ConvertFromString("#280808");
        look.Colors["TabTrack"]=(Color)ColorConverter.ConvertFromString("#3F130D");
        look.Colors["TabShadow"]=(Color)ColorConverter.ConvertFromString("#0F0F0F");
        look.Colors["TabRim"]=(Color)ColorConverter.ConvertFromString("#606060");
        look.Colors["UiText"]=(Color)ColorConverter.ConvertFromString("#A61306");
        look.Colors["UiSubtle"]=(Color)ColorConverter.ConvertFromString("#910B13");
        look.Colors["UiAccent"]=(Color)ColorConverter.ConvertFromString("#771A11");
        look.Colors["UiSecond"]=(Color)ColorConverter.ConvertFromString("#B70D1C");
        look.Colors["UiAccentText"]=(Color)ColorConverter.ConvertFromString("#880A15");
        look.Colors["FolderIcon"]=(Color)ColorConverter.ConvertFromString("#A61306");
        look.Colors["ButtonText"]=(Color)ColorConverter.ConvertFromString("#A61306");
        look.Colors["TabHighlight"]=(Color)ColorConverter.ConvertFromString("#A67A7A");
        look.Colors["GearIcon"]=(Color)ColorConverter.ConvertFromString("#A61306");
        look.Colors["BrandTile"]=(Color)ColorConverter.ConvertFromString("#400C07");
        look.Colors["BrandMark"]=(Color)ColorConverter.ConvertFromString("#2E0000");
        look.Colors["IndicatorOff"]=(Color)ColorConverter.ConvertFromString("#110404");
        return look;
    }
    static Look MonoGrey(){
        var look=new Look("Mono Grey","AEAEAE B4B4B4 A5A5A5 9E9E9F 9E9E9F AEB1B5 A0A5A9 B2B2B2 C9C9D1 575757 596270 DEDEDE 6F7A85 9A9A9B A5AAB3 657285 AEAEAE 8E8E8E CCCED4 617185 DEDEDE 9F9F9F",
            pending:"D2D5D5",accentText:"707070",leadIn:"D8D8D8",recordPaper:"CBCBCE",recordLogo:"5F5D66",playedInk:"717679",vinyl:"B0B2B7");
        look.Colors["RecordingLight"]=(Color)ColorConverter.ConvertFromString("#DA8688");
        look.Colors["RecordingOff"]=(Color)ColorConverter.ConvertFromString("#7C8589");
        look.Colors["LivePreview"]=(Color)ColorConverter.ConvertFromString("#DEDEDE");
        look.Colors["LivePreviewText"]=(Color)ColorConverter.ConvertFromString("#6F7A85");
        look.Colors["SliderShadow"]=(Color)ColorConverter.ConvertFromString("#292929");
        look.Colors["ToggleShadow"]=(Color)ColorConverter.ConvertFromString("#686868");
        look.Colors["RepeatLight"]=(Color)ColorConverter.ConvertFromString("#DDDDDD");
        look.Colors["RecordMe"]=(Color)ColorConverter.ConvertFromString("#DEDEDE");
        look.Colors["RecordSecond"]=(Color)ColorConverter.ConvertFromString("#D4D8D8");
        look.Colors["SheetMe"]=(Color)ColorConverter.ConvertFromString("#989898");
        look.Colors["SheetSecond"]=(Color)ColorConverter.ConvertFromString("#CFCFCF");
        look.Colors["SheetSelection"]=(Color)ColorConverter.ConvertFromString("#D6D6D6");
        look.Colors["SmartButton"]=(Color)ColorConverter.ConvertFromString("#9D9D9D");
        look.Colors["SmartText"]=(Color)ColorConverter.ConvertFromString("#626262");
        look.Colors["SwitchOn"]=(Color)ColorConverter.ConvertFromString("#C0C0C0");
        look.Colors["SwitchOff"]=(Color)ColorConverter.ConvertFromString("#94969D");
        look.Colors["TabTrack"]=(Color)ColorConverter.ConvertFromString("#9A9A9A");
        look.Colors["TabShadow"]=(Color)ColorConverter.ConvertFromString("#686868");
        look.Colors["TabRim"]=(Color)ColorConverter.ConvertFromString("#DEDEDE");
        look.Colors["UiText"]=(Color)ColorConverter.ConvertFromString("#707070");
        look.Colors["UiSubtle"]=(Color)ColorConverter.ConvertFromString("#737373");
        look.Colors["UiAccent"]=(Color)ColorConverter.ConvertFromString("#DEDEDE");
        look.Colors["UiSecond"]=(Color)ColorConverter.ConvertFromString("#59626D");
        look.Colors["UiAccentText"]=(Color)ColorConverter.ConvertFromString("#808080");
        look.Colors["FolderIcon"]=(Color)ColorConverter.ConvertFromString("#474D55");
        look.Colors["ButtonText"]=(Color)ColorConverter.ConvertFromString("#4F4F4F");
        look.Colors["TabHighlight"]=(Color)ColorConverter.ConvertFromString("#DEDEDE");
        look.Colors["GearIcon"]=(Color)ColorConverter.ConvertFromString("#575757");
        look.Colors["BrandTile"]=(Color)ColorConverter.ConvertFromString("#9E9E9E");
        look.Colors["BrandMark"]=(Color)ColorConverter.ConvertFromString("#BDBDBD");
        look.Colors["IndicatorOff"]=(Color)ColorConverter.ConvertFromString("#585858");
        return look;
    }
    static Look Mulberry(){
        var look=new Look("Mulberry","2D193C 3D2048 341D3F 4B284D 59375F 85568B 693E69 814D81 B499BA FFFEFF EDE1E9 FCDAE6 501A38 682F4A FEEFD9 442435 613E50 F5BF8A FFC8BE 51192F FFE0D5 662D41",
            pending:"FFFEFF",accentText:"FCDAE6",leadIn:"EDEDED",recordPaper:"D1B0B3",recordLogo:"5C464F",playedInk:"FFFEFE",vinyl:"8C2551");
        look.Colors["RecordingLight"]=(Color)ColorConverter.ConvertFromString("#D7656A");
        look.Colors["RecordingOff"]=(Color)ColorConverter.ConvertFromString("#3D2441");
        look.Colors["LivePreview"]=(Color)ColorConverter.ConvertFromString("#FCDAE6");
        look.Colors["LivePreviewText"]=(Color)ColorConverter.ConvertFromString("#501A38");
        look.Colors["SliderShadow"]=(Color)ColorConverter.ConvertFromString("#1A1A1A");
        look.Colors["ToggleShadow"]=(Color)ColorConverter.ConvertFromString("#1A1A1A");
        look.Colors["RepeatLight"]=(Color)ColorConverter.ConvertFromString("#FCDAE6");
        look.Colors["RecordMe"]=(Color)ColorConverter.ConvertFromString("#FCDAE6");
        look.Colors["RecordSecond"]=(Color)ColorConverter.ConvertFromString("#FEEFD9");
        look.Colors["SheetMe"]=(Color)ColorConverter.ConvertFromString("#FCDAE6");
        look.Colors["SheetSecond"]=(Color)ColorConverter.ConvertFromString("#FEEFD9");
        look.Colors["SheetSelection"]=(Color)ColorConverter.ConvertFromString("#FBD6E3");
        look.Colors["SmartButton"]=(Color)ColorConverter.ConvertFromString("#FCDAE6");
        look.Colors["SmartText"]=(Color)ColorConverter.ConvertFromString("#501A38");
        look.Colors["SwitchOn"]=(Color)ColorConverter.ConvertFromString("#FCDAE6");
        look.Colors["SwitchOff"]=(Color)ColorConverter.ConvertFromString("#4B284D");
        look.Colors["TabTrack"]=(Color)ColorConverter.ConvertFromString("#814D81");
        look.Colors["TabShadow"]=(Color)ColorConverter.ConvertFromString("#1A1A1A");
        look.Colors["TabRim"]=(Color)ColorConverter.ConvertFromString("#FFFFFF");
        look.Colors["UiText"]=(Color)ColorConverter.ConvertFromString("#FFFEFF");
        look.Colors["UiSubtle"]=(Color)ColorConverter.ConvertFromString("#EDE1E9");
        look.Colors["UiAccent"]=(Color)ColorConverter.ConvertFromString("#FCDAE6");
        look.Colors["UiSecond"]=(Color)ColorConverter.ConvertFromString("#FEEFD9");
        look.Colors["UiAccentText"]=(Color)ColorConverter.ConvertFromString("#FCDAE6");
        look.Colors["FolderIcon"]=(Color)ColorConverter.ConvertFromString("#FEEFD9");
        look.Colors["ButtonText"]=(Color)ColorConverter.ConvertFromString("#FFFEFF");
        look.Colors["TabHighlight"]=(Color)ColorConverter.ConvertFromString("#FFFFFF");
        look.Colors["GearIcon"]=(Color)ColorConverter.ConvertFromString("#FFFEFF");
        look.Colors["BrandTile"]=(Color)ColorConverter.ConvertFromString("#FF9281");
        look.Colors["BrandMark"]=(Color)ColorConverter.ConvertFromString("#2C1F29");
        look.Colors["IndicatorOff"]=(Color)ColorConverter.ConvertFromString("#311F35");
        return look;
    }
    static Look DayRoomPreset(){
        var look=new Look("Listening Room","D8BDA0 D9C4AA D9C4AA DDC3A4 E5C7AD B6AA9E D8BDA0 D6B99C 927765 564843 79665E D2A079 553E34 E4C3A8 985843 FFE7CA E8CEB7 B87E51 C17855 4F3427 AF4535 E1B5A8",
            pending:"FFE8BF",accentText:"9D512E",leadIn:"E4CCAC",recordPaper:"E4B487",recordLogo:"69473A",playedInk:"452925",vinyl:"4D3C36");
        look.Colors["RecordingLight"]=(Color)ColorConverter.ConvertFromString("#C64047");
        look.Colors["RecordingOff"]=(Color)ColorConverter.ConvertFromString("#8F8279");
        look.Colors["LivePreview"]=(Color)ColorConverter.ConvertFromString("#D8B292");
        look.Colors["LivePreviewText"]=(Color)ColorConverter.ConvertFromString("#654333");
        look.Colors["SliderShadow"]=(Color)ColorConverter.ConvertFromString("#615047");
        look.Colors["ToggleShadow"]=(Color)ColorConverter.ConvertFromString("#615047");
        look.Colors["RepeatLight"]=(Color)ColorConverter.ConvertFromString("#FF9441");
        look.Colors["RecordMe"]=(Color)ColorConverter.ConvertFromString("#E6BF94");
        look.Colors["RecordSecond"]=(Color)ColorConverter.ConvertFromString("#BF816F");
        look.Colors["SheetMe"]=(Color)ColorConverter.ConvertFromString("#A57723");
        look.Colors["SheetSecond"]=(Color)ColorConverter.ConvertFromString("#B54561");
        look.Colors["SheetSelection"]=(Color)ColorConverter.ConvertFromString("#0073C0");
        look.Colors["SmartButton"]=(Color)ColorConverter.ConvertFromString("#D8B292");
        look.Colors["SmartText"]=(Color)ColorConverter.ConvertFromString("#654333");
        look.Colors["SwitchOn"]=(Color)ColorConverter.ConvertFromString("#A6623F");
        look.Colors["SwitchOff"]=(Color)ColorConverter.ConvertFromString("#C7B8A3");
        look.Colors["TabTrack"]=(Color)ColorConverter.ConvertFromString("#C2A78B");
        look.Colors["TabShadow"]=(Color)ColorConverter.ConvertFromString("#2E241E");
        look.Colors["TabRim"]=(Color)ColorConverter.ConvertFromString("#FFE9C7");
        look.Colors["UiText"]=(Color)ColorConverter.ConvertFromString("#554742");
        look.Colors["UiSubtle"]=(Color)ColorConverter.ConvertFromString("#79685D");
        look.Colors["UiAccent"]=(Color)ColorConverter.ConvertFromString("#9E4C2B");
        look.Colors["UiSecond"]=(Color)ColorConverter.ConvertFromString("#92533D");
        look.Colors["UiAccentText"]=(Color)ColorConverter.ConvertFromString("#9D512E");
        look.Colors["FolderIcon"]=(Color)ColorConverter.ConvertFromString("#7D5C4D");
        look.Colors["ButtonText"]=(Color)ColorConverter.ConvertFromString("#5D493E");
        look.Colors["TabHighlight"]=(Color)ColorConverter.ConvertFromString("#FFC499");
        look.Colors["GearIcon"]=(Color)ColorConverter.ConvertFromString("#745A4E");
        look.Colors["BrandTile"]=(Color)ColorConverter.ConvertFromString("#A25637");
        look.Colors["BrandMark"]=(Color)ColorConverter.ConvertFromString("#FFE6B5");
        look.Colors["IndicatorOff"]=(Color)ColorConverter.ConvertFromString("#8F8279");
        return look;
    }
    static Look NightRoomPreset(){
        var look=new Look(NightRoom,"36261A 473122 39291C 543B29 45311A 725840 513F32 4E3B22 6D491C F5A549 CFB18C E2A665 F59E39 4E381E E4A763 F59E39 4B3E30 AC7235 E5A663 F59E39 F59E39 512C30",
            pending:"EBD4BA",accentText:"DDA669",leadIn:"DAB991",recordPaper:"A97246",recordLogo:"26221D",playedInk:"5E452A",vinyl:"241E2B");
        look.Colors["RecordingLight"]=(Color)ColorConverter.ConvertFromString("#A63238");
        look.Colors["RecordingOff"]=(Color)ColorConverter.ConvertFromString("#29231E");
        look.Colors["LivePreview"]=(Color)ColorConverter.ConvertFromString("#E2A665");
        look.Colors["LivePreviewText"]=(Color)ColorConverter.ConvertFromString("#F59E39");
        look.Colors["SliderShadow"]=(Color)ColorConverter.ConvertFromString("#090605");
        look.Colors["ToggleShadow"]=(Color)ColorConverter.ConvertFromString("#090605");
        look.Colors["RepeatLight"]=(Color)ColorConverter.ConvertFromString("#C66A03");
        look.Colors["RecordMe"]=(Color)ColorConverter.ConvertFromString("#C8A787");
        look.Colors["RecordSecond"]=(Color)ColorConverter.ConvertFromString("#8C9FE0");
        look.Colors["SheetMe"]=(Color)ColorConverter.ConvertFromString("#C8A787");
        look.Colors["SheetSecond"]=(Color)ColorConverter.ConvertFromString("#A37951");
        look.Colors["SheetSelection"]=(Color)ColorConverter.ConvertFromString("#EA7CA0");
        look.Colors["SmartButton"]=(Color)ColorConverter.ConvertFromString("#E2A665");
        look.Colors["SmartText"]=(Color)ColorConverter.ConvertFromString("#F59E39");
        look.Colors["SwitchOn"]=(Color)ColorConverter.ConvertFromString("#7A5325");
        look.Colors["SwitchOff"]=(Color)ColorConverter.ConvertFromString("#443528");
        look.Colors["TabTrack"]=(Color)ColorConverter.ConvertFromString("#634935");
        look.Colors["TabShadow"]=(Color)ColorConverter.ConvertFromString("#090605");
        look.Colors["TabRim"]=(Color)ColorConverter.ConvertFromString("#885B5B");
        look.Colors["UiText"]=(Color)ColorConverter.ConvertFromString("#F59E39");
        look.Colors["UiSubtle"]=(Color)ColorConverter.ConvertFromString("#F59E39");
        look.Colors["UiAccent"]=(Color)ColorConverter.ConvertFromString("#F59E39");
        look.Colors["UiSecond"]=(Color)ColorConverter.ConvertFromString("#F59E39");
        look.Colors["UiAccentText"]=(Color)ColorConverter.ConvertFromString("#F59E39");
        look.Colors["FolderIcon"]=(Color)ColorConverter.ConvertFromString("#CF9D68");
        look.Colors["ButtonText"]=(Color)ColorConverter.ConvertFromString("#F59E39");
        look.Colors["TabHighlight"]=(Color)ColorConverter.ConvertFromString("#B1A49C");
        look.Colors["GearIcon"]=(Color)ColorConverter.ConvertFromString("#F49C38");
        look.Colors["BrandTile"]=(Color)ColorConverter.ConvertFromString("#47270F");
        look.Colors["BrandMark"]=(Color)ColorConverter.ConvertFromString("#1B1714");
        look.Colors["IndicatorOff"]=(Color)ColorConverter.ConvertFromString("#29231E");
        return look;
    }
    static Look GoldenPeaks(){
        var look=new Look("Golden Peaks","33394A 373F54 2F364A 3C465E 455068 666E86 555D74 666D82 949CAB  FFF8E8 D1D5E3  FFDC72 2E2107 584D3B  FF9667 311307 604444 FA903E  FF7454 310F07 FFAE98 613F48",pending:"734311",vinyl:"EFA040");
        look.Colors["RepeatLight"]=look.Colors["UiAccentText"]=Color.FromRgb(172,101,27);
        look.Colors["RecordMe"]=Color.FromRgb(226,151,72);
        look.Colors["SwitchOn"]=Color.FromRgb(190,111,0);
        return look;
    }
    internal static readonly Look[] All={
        MonoWhite(),
        MonoBlack(),
        MonoGrey(),
        DarkRed(),
        new Look("Studio",  "333439 393A45 2E3039 3E404B 464754 545566 494C5A 535466 6F728B  F6F3F0 C4C8D9  80DEB6 122D26 394D49  D3C8FF 241E34 4E4B64 BAAAF8  FF896F 291A20 FFAE9F 4A3A45",vinyl:"24203F"),
        new Look("Afterglow","403441 4B3A47 3E303C 573D4D 644352 885C6E 714D5D 845767 B37B92 FFF4ED E2C9C8 FFB46B 311D13 674838 F398BE 331528 653A4E E38BB5 FF856C 341814 FFAB9D 62383D",recordLogo:"CFA789",vinyl:"844C52"),
        ArtistColors.Fallback(),
        DayRoomPreset(),NightRoomPreset(),
        new Look("Daylight","D4E0ED E4EDF7 DCE7F2 CEDBEA CAD8E7 ACBFD6 C4D3E4 BECEE1 5E7289  15273E 435974  006765 FFFFFF D5EBEC  5142A6 FFFFFF E2E4F8 6755BA  C63F37 FFFFFF A32A38 EFE1E8",vinyl:"17375A"),
        new Look("Lagoon",  "2E354A 344056 2A354A 374962 3C536F 567291 475A75 556F89 7493B1  F3F9FF BED1E7  5FDED5 09292D 2B4E57  94C8FF 092344 395072 75B6FB  FFB989 362410 FFA494 583C4A",vinyl:"086574"),
        Mulberry(),
        new Look("Grove",   "2F3D3A 344844 2A3D3A 39504B 405A53 5C766E 4A665E 59766D 7C9D92  F5F4E4 C3D6CA  C4E699 192A17 44593D  83DDCB 10352A 355950 71CEBB  FFB573 322217 FFA995 58433A",vinyl:"164935"),
        new Look("Linen",   "E1D8C1 F0E9D8 E9E1CD DCD3BC D8D0B8 BDB69D D3CBB3 CEC6AE 6E6957  302D22 5C5645  38603D FFFFFF DEE3CC  8B4528 FFFFFF EDDCC8 9F552E  AB374B FFFFFF 9E2947 F0DBD4",vinyl:"643723"),
        new Look("Bloom",   "EAD2DE F5E4EC F0DBE5 E7CCD9 E5C7D5 D4A5B9 E1C0D0 DEBACA 905772  411D31 704259  9F285B FFFFFF F4D6E3  713F8B FFFFFF EEDBEE 924F95  B23429 FFFFFF A51A40 F7DBE1",vinyl:"9A335E"),
        new Look("Seafoam", "C7E2D7 DEF0E7 D3E9DF C0DDD2 BBD9CE 95BDB0 B4D4C8 ACCEC2 487264  113833 385F59  006657 FFFFFF C3EAD8  185788 FFFFFF D0E7EB 2772A1  BA3C28 FFFFFF 972439 EAE1DD",vinyl:"155B54"),
        new Look("Wisteria","DAD3EC EDE7FA E4DDF3 D5CDE9 D1C9E7 B6A9D8 CCC3E4 C7BCE1 6E6094  2B2048 534772  6232A0 FFFFFF E3D6F8  135A7E FFFFFF DBE2F4 1F6F93  B12A57 FFFFFF 952144 EFDCED",vinyl:"573987"),
        new Look("Sorbet",  "EDD4B5 F8E8D2 F3DEC4 EACFAD E7CBA8 D5AE7E E4C5A0 E0BF97 866038  452814 684529  973712 FFFFFF F8DAC0  126062 FFFFFF DFE6D7 187577  B82A44 FFFFFF A31736 F8DCCF",vinyl:"AD4B2B"),
        new Look("Moonstone","35384A 3D4059 33364C 434765 474D6A 636B93 555A7B 5E648A 8C92C5 F5F5FF CCD0F0 C5B0FF 221744 534874 83E1F4 092E3E 37526A 74CBE5 FF91AA 390E23 FFABAE 603749",vinyl:"514888"),
        new Look("Espresso","3E3936 4B423D 3D3634 534942 5D5149 78665A 6D5A4E 826B5D A8917B FFF6E6 DFCCB7 EDC482 302310 60513B 9CDCCD 102C28 3B5751 83CABB FF936E 381D12 FFAC98 623F3A",vinyl:"361D14"),
        new Look("Glacier","C7DFEC DBEDF6 D1E6F1 C0DAE8 BBD6E5 97B8CF B4D0E1 ADCADC 436E87  0F2D48 3B5973  005D91 FFFFFF CDE5F5  58448D FFFFFF DBE0F3 63549D  B62D52 FFFFFF A12543 EAE0EB",vinyl:"265D85"),
        new Look("Pistachio","D4E0BC E8EFD9 DEE8CB CDDAB5 C8D6B0 A1B789 C0D0A8 B8CAA0 5C6F48  25361D 485C39  3E621E FFFFFF D9E9C0  67428C FFFFFF E4E1E4 7A559C  B63D2F FFFFFF A32E34 EFE3D1",vinyl:"47642C"),
        new Look("Porcelain","D9D8D6 EAE9E7 E2E1DF D4D3D1 D0CFCE B4B4B5 CBCAC9 C5C5C4 69686C  20212B 55545E  253D78 FFFFFF DCE1ED  883951 FFFFFF ECDCE0 99506A  AD3231 FFFFFF 9B2434 EEDDDF",vinyl:"203969"),
        new Look("Black Gold","2D2D2D 353534 2D2D2C 3D3D3A 464540 736E61 5B584D 736F62 9F967E FFF9E6 DAD2BD F6D06D 281E03 554B30 E8E5DB 141411 484844 D8C9A3 FF9076 2B1009 FFA995 573A32",vinyl:"745018"),
        new Look("Neon Tide","28393F 2B454E 243940 2D4E59 2F5964 4A727D 3C636E 497482 71A9B6 E9FDFF BFDDE2 4FF0DD 032C2C 225857 B2CAFF 10244B 394E6E 79B7FF FF83B7 370D23 FFA0AE 5B3847",vinyl:"007C84"),
        new Look("Velvet","402E36 4E323F 402B35 5A3544 693B4C 8F5868 744256 8F5468 B1768A FFF4F2 EECCD3 FFA4AC 380D1A 6C3345 FAD17F 30200A 604730 F1C575 FF866C 360D09 FFB1A0 663531",vinyl:"790F30"),
        new Look("Ultraviolet","383050 40345E 352D51 493C69 56437A 7560A1 604E8B 7762A1 A48BD0 F9F5FF DDCFFB DEACFF 300D4C 603A77 7BF2E5 062D32 2C5560 63DBE5 FFA475 341505 FFACB1 633654",vinyl:"6122A0"),
        new Look("Marigold","EAD799 F7EBC4 F1E1AF E5D190 E1CD89 C6AC56 DCC67F D7C075 776829  35270C 5F5025  804200 FFFFFF F7DC98  174F70 FFFFFF DEE4D2 23668B  A42A34 FFFFFF 922235 F7D8C1",vinyl:"9E5510"),
        new Look("Blueberry","CED7F2 E2E9FA D8E0F6 C6D0EF C1CCEC 96A8DA B8C5E9 B0BEE5 516493  19254E 394F7D  293EA1 FFFFFF D4DCFA  8B285E FFFFFF E8DBF1 A03C74  B33242 FFFFFF 981F39 EDDDEC",vinyl:"283B90"),
        new Look("Rosewood","E4CEC2 F4E4DA ECD9CE DFC6B9 DBC0B3 BF9585 D6B8AA D0AFA1 7C5446  3C1F1B 6C4038  87302B FFFFFF F5D7CD  14574C FFFFFF DBE2D7 246B5F  A92A45 FFFFFF 93203B F1D6D5",vinyl:"782B26"),
        new Look("Silver Sage","CADCD3 E1ECE6 D6E4DD C2D5CC BDD1C7 92ADA1 B4CAC0 ACC3B8 4C6B5D  142F2A 3F5A51  215345 FFFFFF CCE4D9  523A77 FFFFFF DCDDE7 705294  A0332F FFFFFF 922634 EBDED9",vinyl:"33574F"),
        new Look("Neon Road","2B333F 2C3B4B 273340 2E4354 324A5E 4C6A83 3C556A 48647C 6492A9  E9FDFF BDD7E3  42F9E7 042524 265054  FF9387 351416 5D3C45 FF8276  FF5748 270908 FFAB9D 603548",vinyl:"006777"),
        new Look("Midnight City","312D45 393353 2F2A48 40365F 4B3D6B 715E96 5C4978 625384 9175B3  F8F4FF D2C8ED  FFC376 291627 5C4451  F496CF 350D29 60395E EB68BC  AB94FF 1F103C FFA9AD 61354E",vinyl:"662E72"),
        new Look("Solar Eclipse","362D31 412F35 36292D 4C3336 5C3B37 8C5749 6E413D 7F5146 BA6F4F  FFF4E9 E8C9B8  FFAC52 321203 643D2C  FF9064 300D08 683530 FF8F39  FF5632 290907 FFA68D 64312D",vinyl:"872906"),
        GoldenPeaks(),
        new Look("Meteor Orbit","332C45 3D3153 332A47 463562 4F3B70 7757A2 5F4881 725596 9C78C6  F9F5FF DBCBF2  64EEFF 062335 274B5E  F68BCE 370D29 63365C BA96FF  EA60BA 320C29 FFA0B4 63344E",vinyl:"4229A0"),
        new Look("Frozen Peaks","2A313B 2F3B4D 273240 334358 3A4D66 546E8E 435974 516885 7C9DBD  F1FAFF C7D8ED  A0EDFF 0A2736 315165  B2BDF6 161C3D 3D4669 8A96CE  79AADE 091A34 FFAEBE 583C4C",vinyl:"30699C"),
        new Look("Aurora Tide","2A343E 2B3F47 26353D 2D4951 32535C 4B727C 3A5C65 476C77 669BA7  ECFFF8 BEDFDC  75FFB0 082C21 265847  CF9DFF 230C3A 4B3A63 20DDB2  BB7DFF 210B39 FFA4B4 593949",vinyl:"087459")
    };
    static readonly Dictionary<string,SolidColorBrush> Live=new Dictionary<string,SolidColorBrush>();
    internal const string DefaultName="Mono White";
    internal const string NightRoom="Listening Room Night";
    internal static bool IsRoom(string name){return name=="Listening Room"||name==NightRoom;}
    static Look current=All.First(x=>x.Item.Name==DefaultName);
    internal static bool DimVinylBars{get{return current.Item.Name=="Mono Black";}}
    internal static bool RedHighlights{get{return current.Item.Name=="Dark Red";}}
    // Material reflections only. Singer colors, cover photos and glow masks keep their own ink.
    internal static Color StageLight{get{return RedHighlights?Color.FromRgb(255,39,31):Colors.White;}}
    internal static bool Customized(string role){
        var name=current.Item.Name;
        var basis=All.FirstOrDefault(x=>x.Item.Name==name)??ThemePalette.CustomBase(name);
        if(role=="PendingInk")return basis!=null&&current.PendingInk!=basis.PendingInk;
        return basis!=null&&current.Colors[role]!=basis.Colors[role];
    }
    internal static Color? PendingInk{get{return current.PendingInk;}}
    internal static System.Drawing.Color Drawing(string role){
        var c=current.Colors[role];
        return System.Drawing.Color.FromArgb(c.R,c.G,c.B);
    }
    // Controls constructed in code (including the waveform and EQ chart)
    // retain a live brush. Styles and templates use dynamic resources.
    [ThreadStatic] internal static bool RenderingMovie;
    internal static SolidColorBrush Get(string role){
        if(RenderingMovie)return PaletteItem.Solid(current.Colors[role]);
        SolidColorBrush value;
        if(!Live.TryGetValue(role,out value))Live[role]=value=new SolidColorBrush(current.Colors[role]);
        return value;
    }
    // The compositor may still be drawing the previous palette. Publish
    // frozen brushes in a single dictionary swap, never recolor those brushes.
    static ResourceDictionary palette;
    internal static SolidColorBrush Snapshot(string role){
        return RenderingMovie||palette==null?PaletteItem.Solid(current.Colors[role]):(SolidColorBrush)palette["Sl"+role];
    }
    internal static string BrushRole(Brush brush){
        if(brush==null)return null;
        // Listening Room draws linen over Canvas in a single tiled brush.
        if(palette!=null&&ReferenceEquals(palette["SlWindowSurface"],brush))return "Canvas";
        if(palette!=null)foreach(string role in current.Colors.Keys)
            if(ReferenceEquals(palette["Sl"+role],brush))return role;
        foreach(var pair in Live)if(ReferenceEquals(pair.Value,brush))return pair.Key;
        return null;
    }
    internal static Color Blend(Color a,Color b,double t){
        return Color.FromRgb((byte)Math.Round(a.R+(b.R-a.R)*t),
            (byte)Math.Round(a.G+(b.G-a.G)*t),(byte)Math.Round(a.B+(b.B-a.B)*t));
    }
    internal static Color SelectionColor(Color accent,Color panel){
        var hue=ThemePalette.Hsl(accent);
        bool light=ThemePalette.Luminance(panel)>.23;
        return ThemePalette.Rgb(hue[1]<8?210:hue[0],hue[1]<8?38:Math.Max(55,hue[1]),light?31:78);
    }
    internal static Color PlayedColor(Color singer,Color paper){
        bool light=paper.R*.299+paper.G*.587+paper.B*.114>144;
        var fill=Blend(singer,light?Colors.Black:Colors.White,.72);
        // A near-white singer on a dark sheet (or the reverse) has no room to brighten.
        if(Math.Max(Math.Abs(fill.R-singer.R),Math.Max(Math.Abs(fill.G-singer.G),Math.Abs(fill.B-singer.B)))<36)
            return Blend(singer,paper,.48);
        return fill;
    }
    internal static Color LabelPaper(Color a,Color b,bool light){
        return Blend(Blend(a,b,.32),light?Colors.White:Color.FromRgb(12,11,20),light?.49:.28);
    }
    internal static Color LabelInk(Color paper){
        return paper.R*.299+paper.G*.587+paper.B*.114>144?Color.FromRgb(29,26,33):Color.FromRgb(252,248,240);
    }
    internal static Color LabelLogo(Color paper){return Blend(LabelInk(paper),paper,.23);}
    static void VinylColors(ResourceDictionary resources,Look look){
        var colors=look.Colors;
        var panel=colors["Panel"];
        var accent=colors["Accent"];
        var second=colors["Second"];
        var middle=Blend(panel,Blend(accent,second,.35),.48);
        bool light=(middle.R*299+middle.G*587+middle.B*114)>=145000;
        var ink=light?Colors.Black:Colors.White;
        var gradient=new LinearGradientBrush{StartPoint=new Point(0,1),EndPoint=new Point(1,0)};
        gradient.GradientStops.Add(new GradientStop(Blend(panel,accent,.88),0));
        gradient.GradientStops.Add(new GradientStop(middle,.4));
        gradient.GradientStops.Add(new GradientStop(Blend(panel,second,.32),.78));
        gradient.GradientStops.Add(new GradientStop(Blend(panel,colors["Canvas"],.65),1));
        gradient.Freeze();
        resources["SlVinylSky"]=gradient;
        resources["SlVinylHill"]=PaletteItem.Solid(Blend(colors["Canvas"],second,.30));
        resources["SlVinylWaves"]=PaletteItem.Solid(Blend(ink,accent,.42));
        resources["SlVinylInk"]=PaletteItem.Solid(Blend(ink,middle,.16));
        resources["SlVinylChip"]=PaletteItem.Solid(Color.FromArgb(64,ink.R,ink.G,ink.B));
    }
    static void ShadowBrushes(ResourceDictionary resources,string key,Color c,Color reflection){
        // Tint the inset and its lip together, keeping the bottom light reflection.
        var well=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        well.GradientStops.Add(new GradientStop(Color.FromArgb(96,c.R,c.G,c.B),0));
        well.GradientStops.Add(new GradientStop(Color.FromArgb(16,c.R,c.G,c.B),.44));
        well.GradientStops.Add(new GradientStop(reflection,1));
        well.Freeze();resources[key+"Well"]=well;
        resources[key+"Edge"]=PaletteItem.Solid(Color.FromArgb(84,c.R,c.G,c.B));
    }
    // Frozen tiles shared across the controls. White faces lose most of the light grain.
    static readonly ImageBrush brushedMetal=MetalGrain();
    static readonly ImageBrush silverMetal=MetalGrain(true);
    static readonly Lazy<ImageBrush> redMetal=new Lazy<ImageBrush>(()=>MetalGrain(false,true));
    // Small frozen tiles keep the warm materials stable when controls resize.
    static readonly Lazy<ImageBrush> leather=new Lazy<ImageBrush>(()=>RoomTexture(false));
    static readonly Lazy<ImageBrush> linen=new Lazy<ImageBrush>(()=>RoomTexture(true));
    static ImageBrush RoomTexture(bool woven){
        const int size=128;
        var rng=new Random(404);
        var pixels=new byte[size*size*4];
        for(int y=0;y<size;y++)for(int x=0;x<size;x++){
            double grain=(rng.NextDouble()-.5)*(woven?6:32);
            if(woven)grain+=((x%3)-(y%3))*2;
            int i=(y*size+x)*4;
            pixels[i+3]=(byte)Math.Abs(grain);
            if(grain>0)pixels[i]=pixels[i+1]=pixels[i+2]=pixels[i+3];
        }
        var tile=System.Windows.Media.Imaging.BitmapSource.Create(size,size,96,96,PixelFormats.Pbgra32,null,pixels,size*4);
        tile.Freeze();
        var brush=new ImageBrush(tile){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,size,size)};
        brush.Freeze();return brush;
    }
    static ImageBrush MetalGrain(bool silver=false,bool red=false){
        const int width=256,height=64;
        var random=new Random(247);
        var pixels=new byte[width*height*4];
        for(int y=0;y<height;y++){
            double streak=0;
            for(int x=0;x<width;x++){
                streak=.88*streak+random.NextDouble()-.5;
                double grain=streak*(silver?21:14)+(random.NextDouble()-.5)*(silver?9:11);
                int i=(y*width+x)*4;
                pixels[i+3]=(byte)Math.Min(silver?37:24,Math.Abs(grain));
                if(grain>0){
                    pixels[i+2]=pixels[i+3];
                    pixels[i]=pixels[i+1]=red?(byte)(pixels[i+3]/8):pixels[i+3];
                }
            }
        }
        var tile=System.Windows.Media.Imaging.BitmapSource.Create(width,height,96,96,PixelFormats.Pbgra32,null,pixels,width*4);
        tile.Freeze();
        var brush=new ImageBrush(tile){TileMode=TileMode.FlipXY,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,width,height)};
        brush.Freeze();return brush;
    }
    internal static bool Apply(Look look){
        var prior=current;
        current=look;
        bool lyrics=prior.PendingInk!=look.PendingInk||(prior.Item.Name=="Dark Red")!=RedHighlights||(prior.Item.Name=="Mono Black")!=DimVinylBars;
        var resources=Application.Current.Resources.MergedDictionaries;
        var next=new ResourceDictionary();
        foreach(var pair in look.Colors){
            string key="Sl"+pair.Key;
            var old=palette==null?null:palette[key] as SolidColorBrush;
            next[key]=old!=null&&old.Color==pair.Value?old:PaletteItem.Solid(pair.Value);
            SolidColorBrush brush;
            if(Live.TryGetValue(pair.Key,out brush)&&brush.Color!=pair.Value)brush.Color=pair.Value;
            if(prior.Colors[pair.Key]==pair.Value)continue;
            switch(pair.Key){
            case "Panel":case "RecordMe":case "RecordSecond":case "SheetMe":case "SheetSecond":case "PendingInk":
            case "AccentWash":case "SecondWash":case "LeadIn":case "Vinyl":case "RecordLogo":case "RecordPaper":case "PlayedInk":lyrics=true;break;
            }
        }
        // A shared gradient avoids per-button opacity masks. The theme picker
        // passes through decorative gradients to the actual face brush.
        var panel=look.Colors["Panel"];
        next["SlToolTipText"]=PaletteItem.Solid(ThemePalette.Readable(look.Colors["UiText"],panel));
        var highlight=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        highlight.GradientStops.Add(new GradientStop(Color.FromArgb(150,panel.R,panel.G,panel.B),0));
        highlight.GradientStops.Add(new GradientStop(Color.FromArgb(73,panel.R,panel.G,panel.B),.56));
        highlight.GradientStops.Add(new GradientStop(Color.FromArgb(0,panel.R,panel.G,panel.B),1));
        highlight.Freeze();
        next["SlButtonHighlight"]=highlight;
        string basis;
        var bases=Preferences.Data.ThemeBases;
        string theme=bases!=null&&bases.TryGetValue(look.Item.Name,out basis)?basis:look.Item.Name;
        // Mono White keeps its silver finish through brightness edits, including
        // named copies. Crossing the pale-face cutoff used to drop the shading.
        bool silver=theme=="Mono White";
        // Leave room for both light and dark grain on very pale button faces.
        var metal=highlight;
        if(silver||(ThemePalette.Luminance(look.Colors["Control"])>.84&&ThemePalette.Luminance(panel)>.84)){
            metal=highlight.Clone();
            var shadeColor=silver?Blend(Blend(panel,look.Colors["Control"],.65),Colors.Black,.145):Blend(panel,Colors.Black,.125);
            byte[] strength={182,163,152};
            for(int i=0;i<strength.Length;i++)
                metal.GradientStops[i].Color=Color.FromArgb(strength[i],shadeColor.R,shadeColor.G,shadeColor.B);
            metal.Freeze();
        }
        next["SlRaisedHighlight"]=metal;
        next["SlRecentHighlight"]=silver?metal:highlight;
        // The switch has two more reflections than a regular button. Give the
        // grain a darker silver base without changing the shared control color.
        var selector=highlight;
        if(silver){
            selector=metal.Clone();
            var satin=Blend(look.Colors["Control"],Colors.Black,.19);
            selector.GradientStops[0].Color=satin;
            selector.GradientStops[1].Color=satin;
            selector.Freeze();
        }
        next["SlSelectorHighlight"]=selector;
        // Limit the reflected light on the lower lip against dark panels.
        var rim=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(0x34,0,0,0),0));
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(0x18,0,0,0),.46));
        bool darkPanel=ThemePalette.Luminance(panel)<=.23;
        next["SlSwitchCapEdge"]=darkPanel?PaletteItem.Solid(Blend(look.Colors["Control"],look.Colors["Edge"],.8)):next["SlSubtle"];
        next["SlRecessReflection"]=darkPanel?.32:1.0;
        next["SlButtonGloss"]=darkPanel?.46:1.0;
        next["SlGripReflection"]=darkPanel?.52:1.0;
        byte reflection=!darkPanel?(byte)0x94:(byte)0x36;
        Color polishLight=RedHighlights?Color.FromRgb(183,31,23):Colors.White;
        Func<byte,Color> glint=a=>Color.FromArgb(a,polishLight.R,polishLight.G,polishLight.B);
        foreach(byte alpha in new byte[]{0,20,28,34,44,66,96,101,133,150})
            next["SlGlint"+alpha.ToString("X2")]=glint(alpha);
        next["SlGripLip"]=PaletteItem.Solid(glint(0x70));
        next["SlRaisedLip"]=PaletteItem.Solid(glint(0x55));
        next["SlBallLight"]=StageLight;
        rim.GradientStops.Add(new GradientStop(glint(reflection),1));
        rim.Freeze();
        next["SlButtonRim"]=rim;
        // On pale faces the ordinary divider blends into the metal. Give the thumb a stronger rim.
        bool pale=ThemePalette.Luminance(look.Colors["Control"])>.5;
        int depth=look.PreviewHandleShadow??ThemePalette.HandleShadow(look.Item.Name);
        var drop=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,Direction=270,ShadowDepth=2.5,BlurRadius=5,Opacity=depth/100.0};
        drop.Freeze();next["SlHandleEffect"]=drop;
        var shine=look.Colors["TabHighlight"];
        if(silver)shine=Blend(shine,Colors.Black,.12);
        // Attenuate the reflection even for saved Mono Black palettes with a white highlight.
        if(look.Item.Name=="Mono Black")shine=Blend(shine,Colors.Black,.34);
        Func<byte,Color> tabTint=a=>Color.FromArgb(a,shine.R,shine.G,shine.B);
        next["SlSelectorGlint"]=pale?PaletteItem.Solid(tabTint(153)):Brushes.Transparent;
        var polish=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        polish.GradientStops.Add(new GradientStop(tabTint(101),0));
        polish.GradientStops.Add(new GradientStop(tabTint(28),.48));
        polish.GradientStops.Add(new GradientStop(Color.FromArgb(50,0,0,0),1));
        polish.Freeze();next["SlSelectorPolish"]=polish;
        var sheen=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        sheen.GradientStops.Add(new GradientStop(tabTint(72),0));
        sheen.GradientStops.Add(new GradientStop(tabTint(16),.18));
        sheen.GradientStops.Add(new GradientStop(tabTint(0),.5));
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb(16,0,0,0),.86));
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb(53,0,0,0),1));
        sheen.Freeze();next["SlSelectorSheen"]=sheen;
        // Lift the bottom bevel only when the face and canvas are both very dark.
        double light=Math.Max(ThemePalette.Luminance(look.Colors["Control"]),ThemePalette.Luminance(look.Colors["Canvas"]));
        double lift=Math.Max(0,Math.Min(1,(.13-light)/.075));
        var bevel=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        bevel.GradientStops.Add(new GradientStop(Colors.Transparent,.72));
        bevel.GradientStops.Add(new GradientStop(tabTint((byte)(32*lift)),.94));
        bevel.GradientStops.Add(new GradientStop(tabTint((byte)(124*lift)),1));
        bevel.Freeze();next["SlSelectorBevel"]=bevel;
        bool room=IsRoom(theme);
        next["SlMakerPaper"]=room?next["SlRecordPaper"]:PaletteItem.Solid((Color)ColorConverter.ConvertFromString(LogoTile));
        next["SlMakerMark"]=room?next["SlRecordLogo"]:PaletteItem.Solid((Color)ColorConverter.ConvertFromString(LogoWave));
        next["SlAssignMe"]=next[theme=="Listening Room"?"SlSheetMe":"SlUiAccentText"];
        next["SlAssignSecond"]=next[theme=="Listening Room"?"SlSheetSecond":"SlUiSecond"];
        next["SlBrushedMetal"]=room?leather.Value:
            silver?silverMetal:RedHighlights?redMetal.Value:brushedMetal;
        next["SlSelectorFace"]=theme=="Listening Room"?next["SlText"]:next["SlControl"];
        next["SlWindowSurface"]=next["SlCanvas"];
        if(room){
            var surface=new DrawingGroup();
            using(var dc=surface.Open()){
                var rect=new Rect(0,0,128,128);
                dc.DrawRectangle((Brush)next["SlCanvas"],null,rect);
                dc.DrawRectangle(linen.Value,null,rect);
            }
            var cloth=new DrawingBrush(surface){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,128,128)};
            cloth.Freeze();next["SlWindowSurface"]=cloth;
            next["SlRaisedHighlight"]=Brushes.Transparent;
            next["SlButtonGloss"]=.36;
        }
        // The taller tab channel needs a deeper upper recess than a slider.
        var lip=look.Colors["TabRim"];
        var shade=look.Colors["TabShadow"];
        var well=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        well.GradientStops.Add(new GradientStop(Color.FromArgb(195,shade.R,shade.G,shade.B),0));
        well.GradientStops.Add(new GradientStop(Color.FromArgb(97,shade.R,shade.G,shade.B),.2));
        well.GradientStops.Add(new GradientStop(Color.FromArgb(12,shade.R,shade.G,shade.B),.62));
        well.GradientStops.Add(new GradientStop(Color.FromArgb(50,lip.R,lip.G,lip.B),1));
        well.Freeze();next["SlTabShadowWell"]=well;
        next["SlTabShadowEdge"]=PaletteItem.Solid(Color.FromArgb(145,shade.R,shade.G,shade.B));
        var tabRim=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        tabRim.GradientStops.Add(new GradientStop(Color.FromArgb(120,0,0,0),0));
        tabRim.GradientStops.Add(new GradientStop(Color.FromArgb(22,0,0,0),.52));
        tabRim.GradientStops.Add(new GradientStop(Color.FromArgb(196,lip.R,lip.G,lip.B),1));
        tabRim.Freeze();next["SlTabRimBrush"]=tabRim;
        // Keep the inset edges warm and low-contrast on Dark Red.
        var lipColor=look.Item.Name=="Dark Red"?look.Colors["AccentText"]:Colors.White;
        Func<byte,Color> insetLight=a=>Color.FromArgb(a,lipColor.R,lipColor.G,lipColor.B);
        next["SlInsetRimColor"]=insetLight(160);
        next["SlPickerLowColor"]=insetLight(9);
        next["SlPickerLipColor"]=insetLight(35);
        ShadowBrushes(next,"SlSliderShadow",look.Colors["SliderShadow"],insetLight(44));
        ShadowBrushes(next,"SlToggleShadow",look.Colors["ToggleShadow"],insetLight(44));
        var record=look.Colors["RecordingLight"];
        var lamp=look.Colors["RepeatLight"];
        next["SlRecordLampPreview"]=false;
        next["SlRecordLitLens"]=LampLens(record);
        next["SlRecordGlow"]=LampGlow(record);
        next["SlLoopLitLens"]=LampLens(lamp);
        next["SlLoopGlow"]=LampGlow(lamp);
        // The tiny surround is neutral metal even when the controls reflect red.
        next["SlLensWellLight"]=Color.FromArgb(RedHighlights?(byte)66:(byte)187,255,255,255);
        next["SlLensRimLight"]=Color.FromArgb(RedHighlights?(byte)112:(byte)230,255,255,255);
        var idle=look.Colors["IndicatorOff"];
        bool soft=idle.R+idle.G+idle.B>420;
        next["SlLoopIdleLens"]=IdleLens(idle,soft);
        next["SlLoopIdleEdge"]=new SolidColorBrush(Color.FromArgb((byte)(soft?24:80),0,0,0));
        VinylColors(next,look);
        // Word blocks use translucent versions of the two role colors.
        foreach(string key in new[]{"SlRecordMe","SlRecordSecond"}){
            var color=((SolidColorBrush)next[key]).Color;
            foreach(int alpha in new[]{15,38,60}){
                var tint=new SolidColorBrush(color){Opacity=alpha*.01};tint.Freeze();
                next[key+alpha]=tint;
            }
        }
        int index=palette==null?-1:resources.IndexOf(palette);
        palette=next;
        if(index<0)resources.Add(next);else resources[index]=next;
        if(prior.Colors["Canvas"]!=look.Colors["Canvas"]||prior.Colors["Text"]!=look.Colors["Text"])
            foreach(Window w in Application.Current.Windows)Studio.ThemeCaption(w);
        return lyrics;
    }
 }
 internal partial class Studio {
    void RefreshPalette(){
        if(livePane!=null)livePane.RefreshWordInk();
        if(recordDisplay!=null)recordDisplay.PreviewPalette(false);
    }
    void PreviewAppearance(StudioColors.Look look){
        StudioColors.Apply(look);
        if(refreshThemeShow!=null)refreshThemeShow();
        else RefreshPalette();
    }
    void InitAppearance(){
        ThemePalette.PreserveCustomNames(Preferences.Data);
        var picker=Pick("AppColors");
        var showHellscape=Get<System.Windows.Controls.CheckBox>("ShowHellscapeTheme");
        showHellscape.IsChecked=!Preferences.Data.HideHellscape;
        // Filter before grouping so the selected index is shared by the picker,
        // customization and removal. Hidden names still belong to their owners.
        Func<StudioColors.Look[]> choices=()=>ThemePalette.Schemes()
            .Where(x=>Preferences.Data.ThemeVisible(x.Item.Name)).ToArray();
        var saved=Preferences.Data.Appearance;
        if(saved=="White")saved="Mono White";
        var schemes=choices();
        int index=Array.FindIndex(schemes,x=>x.Item.Name==saved);
        if(index<0)index=Array.FindIndex(schemes,x=>x.Item.Name==StudioColors.DefaultName);
        var remove=Btn("DeleteTheme");
        var confirm=Get<System.Windows.Controls.Border>("DeleteThemePanel");
        string pending=null;
        Action resetDelete=()=>{
            pending=null;confirm.Visibility=Visibility.Collapsed;
            bool custom=picker.SelectedIndex>=0&&ThemePalette.CustomBase(schemes[picker.SelectedIndex].Item.Name)!=null;
            remove.Visibility=custom?Visibility.Visible:Visibility.Collapsed;
        };
        bool loading=false;
        Action<int> populate=i=>{
            loading=true;
            var items=schemes.Select(x=>{
                var look=ThemePalette.Saved(x);
                look.Item.IsCustomized=ThemePalette.CustomBase(x.Item.Name)!=null||
                    (look!=x&&!ThemePalette.Read(look).SequenceEqual(ThemePalette.Read(x)));
                return look.Item;
            }).ToArray();
            var view=new System.Windows.Data.ListCollectionView(items);
            view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription("ThemeGroup"));
            picker.ItemsSource=view;
            picker.SelectedIndex=i;
            loading=false;resetDelete();
        };
        applyArtist=look=>{
            int i=Array.FindIndex(schemes,x=>x.Item.Name==ArtistColors.Name);
            if(i<0||picker.SelectedIndex!=i||ThemePalette.Read(schemes[i]).SequenceEqual(ThemePalette.Read(look)))return;
            schemes[i]=look;
            populate(i);
            PreviewAppearance(look);
        };
        Preferences.Data.Appearance=schemes[index].Item.Name;
        StudioColors.Apply(ThemePalette.Saved(schemes[index]));
        populate(index);
        picker.SelectionChanged+=delegate{
            if(loading)return;
            resetDelete();
            if(picker.SelectedIndex<0)return;
            var selected=ThemePalette.Saved(schemes[picker.SelectedIndex]);
            Preferences.Data.Appearance=selected.Item.Name;
            PreviewAppearance(selected);
            FollowArtist();
            if(!Preferences.Save())Say("The color scheme changed for this session only.");
        };
        showHellscape.Click+=delegate{
            var prefs=Preferences.Data;
            prefs.HideHellscape=showHellscape.IsChecked!=true;
            var prior=schemes.FirstOrDefault(x=>x.Item.Name==prefs.Appearance);
            schemes=choices();
            int next=Array.FindIndex(schemes,x=>x.Item.Name==prefs.Appearance);
            bool switchTheme=next<0;
            if(switchTheme){
                next=Array.FindIndex(schemes,x=>x.Item.Name==StudioColors.DefaultName);
                prefs.Appearance=schemes[next].Item.Name;
            }else if(prior!=null)schemes[next]=prior; // Keep the current Artist Colors palette.
            populate(next);
            if(switchTheme){
                PreviewAppearance(ThemePalette.Saved(schemes[next]));
                FollowArtist();
            }
            if(!Preferences.Save())Say("Theme visibility changed for this session only.");
        };
        Get<System.Windows.Controls.Primitives.Popup>("SettingsPopup").Closed+=delegate{resetDelete();};
        remove.Click+=delegate{
            int i=picker.SelectedIndex;if(i<0)return;
            var name=schemes[i].Item.Name;
            var basis=ThemePalette.CustomBase(name);
            if(basis==null)return;
            pending=name;
            Label("DeleteThemePrompt").Text="Delete “"+name+"”? Singlight will switch to “"+basis.Item.DisplayName+"”. This can’t be undone.";
            remove.Visibility=Visibility.Collapsed;
            confirm.Visibility=Visibility.Visible;
            Btn("CancelDeleteTheme").Focus();
        };
        Btn("CancelDeleteTheme").Click+=delegate{resetDelete();remove.Focus();};
        Btn("ConfirmDeleteTheme").Click+=delegate{
            int i=picker.SelectedIndex;
            if(pending==null||i<0||pending!=schemes[i].Item.Name){resetDelete();return;}
            if(!ThemePalette.DeleteCustom(pending)){
                Label("DeleteThemePrompt").Text="Couldn’t save your settings. The theme is still in your list.";
                return;
            }
            schemes=choices();
            int next=Array.FindIndex(schemes,x=>x.Item.Name==Preferences.Data.Appearance);
            populate(next);
            PreviewAppearance(ThemePalette.Saved(schemes[next]));
            FollowArtist();
            picker.Focus();
        };
        Btn("CustomizeTheme").Click+=delegate{
            resetDelete();
            int i=picker.SelectedIndex;if(i<0)return;
            Get<System.Windows.Controls.Primitives.Popup>("SettingsPopup").IsOpen=false;
            var preset=schemes[i];
            var editor=new ThemeEditor(Win,preset,ThemePalette.Saved(preset),look=>{
                if(!StudioColors.Apply(look))return;
                if(livePane!=null)livePane.RefreshWordInk();
                if(recordDisplay!=null&&recordDisplay.IsVisible)recordDisplay.PreviewPalette();
            });
            editor.RecordPreview=recordDisplay;
            editor.SheetPreview=livePane;
            editingArtist=preset.Item.Name==ArtistColors.Name;
            editor.Show(savedChanges=>{
                editingArtist=false;
                if(savedChanges){
                    schemes=choices();
                    int selected=Array.FindIndex(schemes,x=>x.Item.Name==Preferences.Data.Appearance);
                    if(selected>=0)i=selected;
                    populate(i);
                }
                PreviewAppearance(ThemePalette.Saved(schemes[i]));
                FollowArtist();
            });
        };
    }
 }
}
