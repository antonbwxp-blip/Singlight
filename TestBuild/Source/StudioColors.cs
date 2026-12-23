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
        internal Look(string name,string tones,string pending=null,string accentText=null,string leadIn=null){
            if(pending!=null)PendingInk=(Color)ColorConverter.ConvertFromString("#"+pending);
            var keys=Roles.Split(' ');var values=tones.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            if(keys.Length!=values.Length)throw new ArgumentException(name);
            for(int i=0;i<keys.Length;i++)Colors[keys[i]]=(Color)ColorConverter.ConvertFromString("#"+values[i]);
            // Deep fills can use lighter ink for small labels and icons.
            Colors["AccentText"]=accentText==null?Colors["Accent"]:(Color)ColorConverter.ConvertFromString("#"+accentText);
            Colors["LeadIn"]=leadIn==null?(Colors["Panel"].R>145?Color.FromRgb(64,64,64):Color.FromRgb(208,208,208)):
                (Color)ColorConverter.ConvertFromString("#"+leadIn);
            Item=new PaletteItem(name,Colors["Canvas"],Colors["Accent"],Colors["Second"],Colors["Coral"]);
        }
    }
    // Used only to restore custom copies saved before Black was retired.
    internal static readonly Look LegacyBlack=new Look("Black","000000 060101 020000 0C0202 100302 3C120F 240A08 210907 75241F  B60C1C B20C1B  6A211C DC383C 100303  B10C1C 000000 050101 A83C32  461512 D3363A D03539 220A08",pending:"C60A1C",accentText:"B60C1C",leadIn:"6A0A0B");
    internal static readonly Look[] All={
        new Look("Studio",  "101118 1B1D29 12141E 242633 30313F 404154 343747 404155 626681  F6F3F0 B9BDD2  80DEB6 122D26 253B37  D3C8FF 241E34 3D3955 BAAAF8  FF896F 291A20 FFAE9F 382633"),
        new Look("Dark Red","1A0000 180404 0A0A0A 1C0505 210604 3C120F 240A08 45130F 75241F  FA7B70 B20C1B  811B14 2E0809 100303  B10C1C 000000 050101 A83C32  461512 D3363A D03539 220A08",pending:"C60A1C",accentText:"B60C1C",leadIn:"6A0A0B"),
        new Look("Mono Black","000000 0E0E0E 050505 171717 242424 444444 303030 404040 888888  A5A5A5 8E8E8E  2E2E2E 101010 242424  C9C9C9 080808 191919 EEEEEE  999999 000000 FFFFFF 353535",pending:"969696",accentText:"FFFFFF",leadIn:"D0D0D0"),
        new Look("Cool Gray","242629 2E3135 202225 383C41 44484E 656A71 50555B 64696F A0A6AD F3F5F7 C9CED4 FAFCFF 202327 41484F C2C7CC 16191D 383C41 E1E5E9 ADB5BD 111417 F5F7FA 4D5055","9FA5AC"),
        new Look("Mono White","E3E3E3 E3E3E3 E3E3E3 E1E1E1 DDDDDD C8C8C8 D5D5D5 A0A0A0 A4A4A4 484848 5E5E5E A1A1A1 E3E3E3 E0E0E0 666666 E3E3E3 DFDFDF 7A7A7A CECECE 4A4A4A 555555 DBDBDB",pending:"7C7C7C",accentText:"545454",leadIn:"393939"),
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
        new Look("Silver Sage","CADCD3 E1ECE6 D6E4DD C2D5CC BDD1C7 92ADA1 B4CAC0 ACC3B8 4C6B5D  142F2A 3F5A51  215345 FFFFFF CCE4D9  523A77 FFFFFF DCDDE7 705294  A0332F FFFFFF 922634 EBDED9")
    };
    static readonly Dictionary<string,SolidColorBrush> Live=new Dictionary<string,SolidColorBrush>();
    static Look current=All[0];
    internal static Color? PendingInk{get{return current.PendingInk;}}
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
    static readonly Dictionary<Brush,string> resourceRoles=new Dictionary<Brush,string>();
    internal static string BrushRole(Brush brush){
        if(brush==null)return null;
        string role;
        if(resourceRoles.TryGetValue(brush,out role))return role;
        foreach(var pair in Live)if(ReferenceEquals(pair.Value,brush))return pair.Key;
        return null;
    }
    internal static bool Apply(Look look){
        var prior=current;
        current=look;
        bool lyrics=prior.PendingInk!=look.PendingInk;
        var resources=Application.Current.Resources;
        // Keep DynamicResource references intact. Replacing each resource walks
        // both windows even when only one color in the palette actually changed.
        foreach(var pair in look.Colors){
            var brush=Get(pair.Key);
            if(brush.Color!=pair.Value)brush.Color=pair.Value;
            string key="Sl"+pair.Key;
            if(!resources.Contains(key)){
                // WPF freezes shared application resources. A one-way binding
                // leaves the source mutable and preserves the role's identity.
                var resource=new SolidColorBrush();
                System.Windows.Data.BindingOperations.SetBinding(resource,SolidColorBrush.ColorProperty,
                    new System.Windows.Data.Binding("Color"){Source=brush,Mode=System.Windows.Data.BindingMode.OneWay});
                resourceRoles.Add(resource,pair.Key);
                resources[key]=resource;
            }
            if(prior.Colors[pair.Key]==pair.Value)continue;
            switch(pair.Key){
            case "Panel":case "Text":case "Accent":case "Second":
            case "AccentWash":case "SecondWash":case "LeadIn":lyrics=true;break;
            }
        }
        if(prior.Colors["Canvas"]!=look.Colors["Canvas"]||prior.Colors["Text"]!=look.Colors["Text"])
            foreach(Window w in Application.Current.Windows)Studio.ThemeCaption(w);
        return lyrics;
    }
 }
 internal partial class Studio {
    void PreviewAppearance(StudioColors.Look look){
        StudioColors.Apply(look);
        if(livePane!=null)livePane.ThemeChanged();
        if(recordDisplay!=null)recordDisplay.ThemeChanged();
    }
    void InitAppearance(){
        ThemePalette.PreserveCustomNames(Preferences.Data);
        var picker=Pick("AppColors");
        var saved=Preferences.Data.Appearance;
        if(saved=="White")saved="Mono White";
        var schemes=ThemePalette.Schemes();
        int index=Math.Max(0,Array.FindIndex(schemes,x=>x.Item.Name==saved));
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
                if(recordDisplay!=null&&recordDisplay.IsVisible)recordDisplay.PreviewPalette();
                if(livePane!=null)livePane.PreviewPalette();
            });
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
