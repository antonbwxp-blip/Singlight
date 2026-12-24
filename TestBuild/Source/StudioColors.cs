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
    internal const string Roles="Canvas Panel Inset Tray Control Edge Line Track Handle Text Subtle Accent OnAccent AccentWash Second OnSecond SecondWash Slider Coral OnCoral Danger DangerWash";
    internal sealed class Look {
        internal readonly Dictionary<string,Color> Colors=new Dictionary<string,Color>();
        internal readonly PaletteItem Item;
        internal readonly Color? PendingInk;
        internal Look(string name,Look source){
            foreach(var c in source.Colors)Colors.Add(c.Key,c.Value);
            PendingInk=source.PendingInk;
            Item=new PaletteItem(name,Colors["Canvas"],Colors["Accent"],Colors["Second"],Colors["Coral"]);
        }
        internal Look(string name,string tones,string pending=null,string accentText=null,string leadIn=null,
            string recordPaper=null,string recordLogo=null,string playedInk=null){
            if(pending!=null)PendingInk=(Color)ColorConverter.ConvertFromString("#"+pending);
            var keys=Roles.Split(' ');var values=tones.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            if(keys.Length!=values.Length)throw new ArgumentException(name);
            for(int i=0;i<keys.Length;i++)Colors[keys[i]]=(Color)ColorConverter.ConvertFromString("#"+values[i]);
            Colors["RecordPaper"]=recordPaper!=null?(Color)ColorConverter.ConvertFromString("#"+recordPaper):LabelPaper(Colors["Accent"],Colors["Second"],Colors["Panel"].R>145);
            Colors["RecordLogo"]=recordLogo!=null?(Color)ColorConverter.ConvertFromString("#"+recordLogo):LabelLogo(Colors["RecordPaper"]);
            // Deep fills can use lighter ink for small labels and icons.
            Colors["AccentText"]=accentText==null?Colors["Accent"]:(Color)ColorConverter.ConvertFromString("#"+accentText);
            Colors["PlayedInk"]=playedInk!=null?(Color)ColorConverter.ConvertFromString("#"+playedInk):PlayedColor(Colors["AccentText"],Colors["Panel"]);
            Colors["RecordingLight"]=DefaultRecordingLight;
            Colors["RecordingOff"]=OffColor(Colors["Control"]);
            Colors["LivePreview"]=Colors["Accent"];
            Colors["LivePreviewText"]=Colors["OnAccent"];
            Colors["SliderShadow"]=Colors["ToggleShadow"]=System.Windows.Media.Colors.Black;
            Colors["LeadIn"]=leadIn==null?(Colors["Panel"].R>145?Color.FromRgb(64,64,64):Color.FromRgb(208,208,208)):
                (Color)ColorConverter.ConvertFromString("#"+leadIn);
            Item=new PaletteItem(name,Colors["Canvas"],Colors["Accent"],Colors["Second"],Colors["Coral"]);
        }
    }
    internal static readonly Color DefaultRecordingLight=Color.FromRgb(186,56,63);
    internal static Color OffColor(Color face){return Blend(face,Colors.Black,.45);}
    internal static RadialGradientBrush LitLens(Color c){
        var brush=new RadialGradientBrush{Center=new Point(.48,.4),GradientOrigin=new Point(.35,.22),RadiusX=.63,RadiusY=.72};
        brush.GradientStops.Add(new GradientStop(Blend(c,Colors.White,.60),0));
        brush.GradientStops.Add(new GradientStop(Blend(c,Colors.White,.21),.35));
        brush.GradientStops.Add(new GradientStop(c,.72));
        brush.GradientStops.Add(new GradientStop(Blend(c,Colors.Black,.19),1));
        brush.Freeze();return brush;
    }
    static LinearGradientBrush IdleLens(Color c){
        var brush=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        brush.GradientStops.Add(new GradientStop(Blend(c,Colors.Black,.45),0));
        brush.GradientStops.Add(new GradientStop(c,.45));
        brush.GradientStops.Add(new GradientStop(Blend(c,Colors.White,.17),1));
        brush.Freeze();return brush;
    }
    // Used only to restore custom copies saved before Black was retired.
    internal static readonly Look LegacyBlack=new Look("Black","000000 060101 020000 0C0202 100302 3C120F 240A08 210907 75241F  B60C1C B20C1B  6A211C DC383C 100303  B10C1C 000000 050101 A83C32  461512 D3363A D03539 220A08",pending:"C60A1C",accentText:"B60C1C",leadIn:"6A0A0B");
    internal static readonly Look[] All={
        new Look("Mono White","E8E8E8 FCFCFC E0E0E0 E7E7E7 D0D0D0 D4D4D4 E6E6E6 B4B4B4 B8B8B8 262626 7F7F7F 818181 E8E8E8 D2D2D2 1F1313 E8E8E8 D6D6D6 959595 D9D9D9 944848 777777 E3E3E3",
            pending:"A2A2A2",accentText:"9B9B9B",leadIn:"616161",recordPaper:"C1BFBF",recordLogo:"A39FA6",playedInk:"545454"),
        new Look("Studio",  "101118 1B1D29 12141E 242633 30313F 404154 343747 404155 626681  F6F3F0 B9BDD2  80DEB6 122D26 253B37  D3C8FF 241E34 3D3955 BAAAF8  FF896F 291A20 FFAE9F 382633"),
        new Look("Dark Red","1A0000 180404 0A0A0A 1C0505 210604 3C120F 240A08 45130F 75241F  FA7B70 B20C1B  811B14 2E0809 100303  B10C1C 000000 050101 A83C32  461512 D3363A D03539 220A08",pending:"C60A1C",accentText:"B60C1C",leadIn:"6A0A0B"),
        new Look("Mono Black","000000 0E0E0E 161616 171717 3D3D3D 444444 525252 404040 888888 A5A5A5 8E8E8E 2E2E2E 767676 242424 A6A6A6 CCCCCC 4C4C4C 818181 292929 5F2828 FFFFFF 353535",
            pending:"969696",accentText:"898989",leadIn:"D0D0D0",recordPaper:"48484B",recordLogo:"D3D0CA",playedInk:"353535"),
        new Look("Cool Gray","242629 2E3135 202225 383C41 44484E 656A71 50555B 64696F A0A6AD F3F5F7 C9CED4 FAFCFF 202327 41484F C2C7CC 16191D 383C41 E1E5E9 ADB5BD 111417 F5F7FA 4D5055","9FA5AC"),
        new Look("Daylight","D4E0ED E4EDF7 DCE7F2 CEDBEA CAD8E7 ACBFD6 C4D3E4 BECEE1 5E7289  15273E 435974  006765 FFFFFF D5EBEC  5142A6 FFFFFF E2E4F8 6755BA  C63F37 FFFFFF A32A38 EFE1E8"),
        new Look("Lagoon",  "0B132B 16243D 0D1931 1C304D 243E5E 426184 314765 425F7C 688AAA  F3F9FF B2C8E2  5FDED5 09292D 163D46  94C8FF 092344 253F64 75B6FB  FFB989 362410 FFA494 482938"),
        new Look("Mulberry","1B1023 2B1933 211328 382039 472D4C 6C486F 543455 674167 98759F  FFF3FA D6BCCD  F4A7C3 391529 51273D  F8D6A3 301B26 4D3440 F1BD8A  FF917B 3A1422 FFB499 512535"),
        new Look("Grove",   "0C1C19 162D28 0D221F 1E3832 29463E 48665D 35544B 46675D 719588  F5F4E4 B7CEC0  C4E699 192A17 31492A  83DDCB 10352A 21493F 71CEBB  FFB573 322217 FFA995 483027"),
        new Look("Linen",   "E1D8C1 F0E9D8 E9E1CD DCD3BC D8D0B8 BDB69D D3CBB3 CEC6AE 6E6957  302D22 5C5645  38603D FFFFFF DEE3CC  8B4528 FFFFFF EDDCC8 9F552E  AB374B FFFFFF 9E2947 F0DBD4"),
        new Look("Bloom",   "EAD2DE F5E4EC F0DBE5 E7CCD9 E5C7D5 D4A5B9 E1C0D0 DEBACA 905772  411D31 704259  9F285B FFFFFF F4D6E3  713F8B FFFFFF EEDBEE 924F95  B23429 FFFFFF A51A40 F7DBE1"),
        new Look("Seafoam", "C7E2D7 DEF0E7 D3E9DF C0DDD2 BBD9CE 95BDB0 B4D4C8 ACCEC2 487264  113833 385F59  006657 FFFFFF C3EAD8  185788 FFFFFF D0E7EB 2772A1  BA3C28 FFFFFF 972439 EAE1DD"),
        new Look("Wisteria","DAD3EC EDE7FA E4DDF3 D5CDE9 D1C9E7 B6A9D8 CCC3E4 C7BCE1 6E6094  2B2048 534772  6232A0 FFFFFF E3D6F8  135A7E FFFFFF DBE2F4 1F6F93  B12A57 FFFFFF 952144 EFDCED"),
        new Look("Sorbet",  "EDD4B5 F8E8D2 F3DEC4 EACFAD E7CBA8 D5AE7E E4C5A0 E0BF97 866038  452814 684529  973712 FFFFFF F8DAC0  126062 FFFFFF DFE6D7 187577  B82A44 FFFFFF A31736 F8DCCF"),
        new Look("Afterglow","201221 301D2C 241421 402335 512C3D 7A495D 60384A 764456 AC7088 FFF4ED DCBFBE FFB46B 311D13 583624 F398BE 331528 56273D E38BB5 FF856C 341814 FFAB9D 53242A"),
        new Look("Moonstone","13162B 202440 171B34 292E50 313758 505986 41476C 4C537D 8289C0 F5F5FF C2C7ED C5B0FF 221744 423666 83E1F4 092E3E 23415B 74CBE5 FF91AA 390E23 FFABAE 502337"),
        new Look("Espresso","1D1714 302620 231B18 3C3028 493C33 685446 5C4739 745B4B A08770 FFF6E6 D9C2A9 EDC482 302310 504028 9CDCCD 102C28 284640 83CABB FF936E 381D12 FFAC98 522C26"),
        new Look("Glacier","C7DFEC DBEDF6 D1E6F1 C0DAE8 BBD6E5 97B8CF B4D0E1 ADCADC 436E87  0F2D48 3B5973  005D91 FFFFFF CDE5F5  58448D FFFFFF DBE0F3 63549D  B62D52 FFFFFF A12543 EAE0EB"),
        new Look("Pistachio","D4E0BC E8EFD9 DEE8CB CDDAB5 C8D6B0 A1B789 C0D0A8 B8CAA0 5C6F48  25361D 485C39  3E621E FFFFFF D9E9C0  67428C FFFFFF E4E1E4 7A559C  B63D2F FFFFFF A32E34 EFE3D1"),
        new Look("Porcelain","D9D8D6 EAE9E7 E2E1DF D4D3D1 D0CFCE B4B4B5 CBCAC9 C5C5C4 69686C  20212B 55545E  253D78 FFFFFF DCE1ED  883951 FFFFFF ECDCE0 99506A  AD3231 FFFFFF 9B2434 EEDDDF"),
        new Look("Black Gold","090909 171716 10100F 23221F 302E29 625D4E 484438 635F50 978D73 FFF9E6 D3CAB1 F6D06D 281E03 44391C E8E5DB 141411 363632 D8C9A3 FF9076 2B1009 FFA995 46261E"),
        new Look("Neon Tide","03181F 0B2933 061E26 103642 164551 34616D 25515D 356474 65A2B0 E9FDFF B3D7DD 4FF0DD 032C2C 0C4846 B2CAFF 10244B 253C60 79B7FF FF83B7 370D23 FFA0AE 4B2435"),
        new Look("Velvet","200B14 341322 260E19 441A2A 572336 824456 642C42 824157 AA6A80 FFF4F2 EBC2CB FFA4AC 380D1A 5E1F33 FAD17F 30200A 50351B F1C575 FF866C 360D09 FFB1A0 57211D"),
        new Look("Ultraviolet","160D32 241646 1A1039 302155 412C6A 654D96 4D397D 685097 9C81CC F9F5FF D6C6FA DEACFF 300D4C 502769 7BF2E5 062D32 174450 63DBE5 FFA475 341505 FFACB1 542243"),
        new Look("Marigold","EAD799 F7EBC4 F1E1AF E5D190 E1CD89 C6AC56 DCC67F D7C075 776829  35270C 5F5025  804200 FFFFFF F7DC98  174F70 FFFFFF DEE4D2 23668B  A42A34 FFFFFF 922235 F7D8C1"),
        new Look("Blueberry","CED7F2 E2E9FA D8E0F6 C6D0EF C1CCEC 96A8DA B8C5E9 B0BEE5 516493  19254E 394F7D  293EA1 FFFFFF D4DCFA  8B285E FFFFFF E8DBF1 A03C74  B33242 FFFFFF 981F39 EDDDEC"),
        new Look("Rosewood","E4CEC2 F4E4DA ECD9CE DFC6B9 DBC0B3 BF9585 D6B8AA D0AFA1 7C5446  3C1F1B 6C4038  87302B FFFFFF F5D7CD  14574C FFFFFF DBE2D7 246B5F  A92A45 FFFFFF 93203B F1D6D5"),
        new Look("Silver Sage","CADCD3 E1ECE6 D6E4DD C2D5CC BDD1C7 92ADA1 B4CAC0 ACC3B8 4C6B5D  142F2A 3F5A51  215345 FFFFFF CCE4D9  523A77 FFFFFF DCDDE7 705294  A0332F FFFFFF 922634 EBDED9"),
        new Look("Neon Road","07101E 0D1E30 091726 12293D 19344B 365874 254158 34536D 5688A1  E9FDFF B0CFDE  42F9E7 042524 103F43  FF9387 351416 4D2933 FF8276  FF5748 270908 FFAB9D 502136"),
        new Look("Midnight City","0E0925 1B1439 130D2F 261B49 352559 604B89 493468 504076 8769AC  F8F4FF C9BDE9  FFC376 291627 4C3240  F496CF 350D29 50254E EB68BC  AB94FF 1F103C FFA9AD 51213C"),
        new Look("Solar Eclipse","14090E 251017 1B0C10 34171B 48231F 7E4333 5D2B26 713E31 B46340  FFF4E9 E4BFAA  FFAC52 321203 552A17  FF9064 300D08 59211B FF8F39  FF5632 290907 FFA68D 551D18"),
        new Look("Golden Peaks","10172B 19223B 131B31 212D48 2F3B56 545D77 414A64 555D74 8B93A4  FFF8E8 C8CDDE  FFDC72 2E2107 473B28  FF9667 311307 503132 FA903E  FF7454 310F07 FFAE98 512C36"),
        new Look("Meteor Orbit","100825 201239 170D2E 2D194D 3A235F 674397 4C3272 62428A 936CC1  F9F5FF D4C1EF  64EEFF 062335 12394E  F68BCE 370D29 54224C BA96FF  EA60BA 320C29 FFA0B4 54203D"),
        new Look("Frozen Peaks","060E1A 101E32 0A1626 172941 223854 405D80 2D4664 3E5777 7195B7  F1FAFF BCD0E9  A0EDFF 0A2736 1D4056  B2BDF6 161C3D 2A345A 8A96CE  79AADE 091A34 FFAEBE 47293A"),
        new Look("Aurora Tide","06111D 0B222C 081923 103039 193E48 35616C 234953 325C68 59929F  ECFFF8 B2D9D5  75FFB0 082C21 114735  CF9DFF 230C3A 392654 20DDB2  BB7DFF 210B39 FFA4B4 492537")
    };
    static readonly Dictionary<string,SolidColorBrush> Live=new Dictionary<string,SolidColorBrush>();
    internal const string DefaultName="Mono White";
    static Look current=All.First(x=>x.Item.Name==DefaultName);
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
        if(palette!=null)foreach(string role in current.Colors.Keys)
            if(ReferenceEquals(palette["Sl"+role],brush))return role;
        foreach(var pair in Live)if(ReferenceEquals(pair.Value,brush))return pair.Key;
        return null;
    }
    internal static Color Blend(Color a,Color b,double t){
        return Color.FromRgb((byte)Math.Round(a.R+(b.R-a.R)*t),
            (byte)Math.Round(a.G+(b.G-a.G)*t),(byte)Math.Round(a.B+(b.B-a.B)*t));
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
    static void ShadowBrushes(ResourceDictionary resources,string key,Color c){
        // Tint the inset and its lip together, keeping the bottom light reflection.
        var well=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        well.GradientStops.Add(new GradientStop(Color.FromArgb(96,c.R,c.G,c.B),0));
        well.GradientStops.Add(new GradientStop(Color.FromArgb(16,c.R,c.G,c.B),.44));
        well.GradientStops.Add(new GradientStop(Color.FromArgb(44,255,255,255),1));
        well.Freeze();resources[key+"Well"]=well;
        resources[key+"Edge"]=PaletteItem.Solid(Color.FromArgb(84,c.R,c.G,c.B));
    }
    internal static bool Apply(Look look){
        var prior=current;
        current=look;
        bool lyrics=prior.PendingInk!=look.PendingInk;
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
            case "Panel":case "Text":case "Accent":case "AccentText":case "Second":
            case "AccentWash":case "SecondWash":case "LeadIn":case "RecordLogo":case "RecordPaper":case "PlayedInk":lyrics=true;break;
            }
        }
        // A shared gradient avoids per-button opacity masks. The theme picker
        // passes through decorative gradients to the actual face brush.
        var panel=look.Colors["Panel"];
        var highlight=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        highlight.GradientStops.Add(new GradientStop(Color.FromArgb(150,panel.R,panel.G,panel.B),0));
        highlight.GradientStops.Add(new GradientStop(Color.FromArgb(73,panel.R,panel.G,panel.B),.56));
        highlight.GradientStops.Add(new GradientStop(Color.FromArgb(0,panel.R,panel.G,panel.B),1));
        highlight.Freeze();
        next["SlButtonHighlight"]=highlight;
        ShadowBrushes(next,"SlSliderShadow",look.Colors["SliderShadow"]);
        ShadowBrushes(next,"SlToggleShadow",look.Colors["ToggleShadow"]);
        next["SlLitLens"]=LitLens(look.Colors["RecordingLight"]);
        next["SlIdleLens"]=IdleLens(look.Colors["RecordingOff"]);
        // A dark accent can disappear against a dark trough. Keep the theme
        // hue where possible and borrow contrast from its text otherwise.
        var accent=look.Colors["Accent"];var tray=look.Colors["Tray"];
        double contrast=Math.Abs(.299*(accent.R-tray.R)+.587*(accent.G-tray.G)+.114*(accent.B-tray.B));
        next["SlSwitchOn"]=contrast>=65?next["SlAccent"]:PaletteItem.Solid(Blend(accent,look.Colors["Text"],.62));
        VinylColors(next,look);
        // Word blocks use translucent versions of the two role colors.
        foreach(string key in new[]{"SlAccent","SlSecond"}){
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
        RefreshPalette();
    }
    void InitAppearance(){
        ThemePalette.PreserveCustomNames(Preferences.Data);
        var picker=Pick("AppColors");
        // On upgrade, remember the regular theme before matching a saved scene.
        var prefs=Preferences.Data;
        if(ConcertScene.Index(prefs.MusicScene)>0&&prefs.StudioAppearance==null)
            prefs.Appearance=prefs.ThemeForScene(prefs.MusicScene);
        var saved=prefs.Appearance;
        if(saved=="White")saved="Mono White";
        var schemes=ThemePalette.Schemes();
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
            picker.ItemsSource=schemes.Select(x=>ThemePalette.Saved(x).Item).ToArray();
            picker.SelectedIndex=i;
            loading=false;resetDelete();
        };
        StudioColors.Apply(ThemePalette.Saved(schemes[index]));
        populate(index);
        picker.SelectionChanged+=delegate{
            if(loading)return;
            resetDelete();
            if(picker.SelectedIndex<0)return;
            var selected=ThemePalette.Saved(schemes[picker.SelectedIndex]);
            PreviewAppearance(selected);
            Preferences.Data.Appearance=selected.Item.Name;
            if(!Preferences.Save())Say("The color scheme changed for this session only.");
        };
        Get<System.Windows.Controls.Primitives.Popup>("SettingsPopup").Closed+=delegate{resetDelete();};
        remove.Click+=delegate{
            int i=picker.SelectedIndex;if(i<0)return;
            var name=schemes[i].Item.Name;
            var basis=ThemePalette.CustomBase(name);
            if(basis==null)return;
            pending=name;
            Label("DeleteThemePrompt").Text="Delete “"+name+"”? Singlight will switch to “"+basis.Item.Name+"”. This can’t be undone.";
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
            schemes=ThemePalette.Schemes();
            int next=Array.FindIndex(schemes,x=>x.Item.Name==Preferences.Data.Appearance);
            populate(next);
            PreviewAppearance(ThemePalette.Saved(schemes[next]));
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
            editor.Show(savedChanges=>{
                if(savedChanges){
                    schemes=ThemePalette.Schemes();
                    int selected=Array.FindIndex(schemes,x=>x.Item.Name==Preferences.Data.Appearance);
                    if(selected>=0)i=selected;
                    populate(i);
                }
                PreviewAppearance(ThemePalette.Saved(schemes[i]));
            });
        };
    }
 }
}
