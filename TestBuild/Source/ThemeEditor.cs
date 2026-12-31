using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Globalization;

namespace VoiceRoom {
 // Keep the picker, saved overrides and clipboard format in the same order as Look.
 internal static class ThemePalette {
    internal static readonly string[] Keys=(StudioColors.Roles+" PendingInk AccentText LeadIn RecordPaper RecordLogo PlayedInk RecordingLight RecordingOff LivePreview LivePreviewText SliderShadow ToggleShadow RepeatLight RecordMe RecordSecond SheetMe SheetSecond SheetSelection SmartButton SmartText SwitchOn SwitchOff TabTrack TabShadow TabRim UiText UiSubtle UiAccent UiSecond UiAccentText FolderIcon Vinyl ButtonText TabHighlight GearIcon BrandTile BrandMark IndicatorOff").Split(' ');
    internal static readonly string[] Labels=("Canvas|Panels|Timeline background|Toolbars|Controls|Borders|Dividers|Slider track|Scrollbars|Main icons and graphics|Secondary icons and graphics|Primary accent and selection|Selected text|Highlight tint|Secondary accent and values|Save button text|Secondary tint|Slider fill|Record button|Record text|Delete text|Delete background|Upcoming lyrics|Icons and waveform|Count-in|Record label paper|Record logo|Played lyrics (Live lyrics)|Recording light|Recording light (off)|Preview button (Live lyrics)|Preview text (Live lyrics)|Slider inner shadow|Toggle inner shadow|Repeat light|Me (Record lyrics)|Second singer (Record lyrics)|Me (Live lyrics)|Second singer (Live lyrics)|Selected words (Live lyrics)|Smart AI button|Smart AI text|Toggle track (on)|Toggle track (off)|Tab track|Tab track shadow|Tab track rim|Main text|Small labels|Accent labels|Secondary labels and values|Highlighted text|Open folder icon|Vinyl color|Button text|Tab handle highlight|Gear icons and section arrows|Singlight logo background|Singlight logo waveform|Indicator lights (off)").Split('|');
    internal static readonly int[] Against={9,9,23,9,9,1,1,17,1,4,4,12,11,23,16,14,14,7,19,18,21,20,1,13,1,26,25,1,4,4,31,30,7,3,4,1,1,1,1,1,41,40,43,42,4,44,44,1,1,1,1,1,3,1,4,4,4,58,57,4};
    internal static readonly int[] MainTextRoles=new[]{"UiText","ButtonText","GearIcon","FolderIcon"}.Select(k=>Array.IndexOf(Keys,k)).ToArray();
    internal static readonly int[] InterfaceText=new[]{"UiText","UiSubtle","UiAccent","UiSecond","UiAccentText","OnAccent","OnSecond","OnCoral","Danger","LivePreviewText","SmartText"}.Select(k=>Array.IndexOf(Keys,k)).Union(MainTextRoles).ToArray();
    static readonly int[][] Groups={new[]{9,10,14,23},new[]{11,18,20},new[]{12,19},new[]{13,16,21},new[]{1,2,3,4},new[]{5,6,7},new[]{8,17}};
    internal static int[] Related(int role){return Groups.FirstOrDefault(g=>g.Contains(role))??new[]{role};}
    internal static string Hex(Color c){return c.R.ToString("X2")+c.G.ToString("X2")+c.B.ToString("X2");}
    internal static bool Parse(string value,out Color c){
        c=Colors.Black;
        string s=(value??"").Trim();
        if(s.StartsWith("#"))s=s.Substring(1);
        int n;
        if(s.Length!=6||!int.TryParse(s,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out n))return false;
        c=Color.FromRgb((byte)(n>>16),(byte)(n>>8),(byte)n);return true;
    }
    internal static bool TryPalette(string text,out Color[] palette){
        palette=null;
        if(String.IsNullOrWhiteSpace(text)||text.Length>2048)return false;
        var parts=System.Text.RegularExpressions.Regex.Split(text.Trim().Replace(@"\#","#"),@"\s*[,;]\s*|\s+");
        if(parts.Length<2||parts.Length>32)return false;
        var parsed=new Color[parts.Length];
        for(int i=0;i<parts.Length;i++)if(!Parse(parts[i],out parsed[i]))return false;
        palette=parsed;return true;
    }
    // Keep the original swatch when it reads clearly. Otherwise tint it toward
    // the higher-contrast endpoint just enough to work on the chosen surface.
    internal static Color Readable(Color ink,Color paper,double ratio=4.5){
        double bg=Luminance(paper);
        var target=bg>.23?Colors.Black:Colors.White;
        for(int step=0;step<=20;step++){
            var c=StudioColors.Blend(ink,target,step/20.0);
            double fg=Luminance(c);
            if(Math.Max(fg,bg)>=ratio*Math.Min(fg,bg))return c;
        }
        return target;
    }
    // Perceptual lightness (CIE L*) lets a red and a yellow occupy the same
    // visual step even when their RGB averages or HSL lightness differ.
    internal static double ToneOf(Color c){
        double y=Luminance(c)-.05;
        return y<=.008856?903.3*y:116*Math.Pow(y,1.0/3)-16;
    }
    internal static Color AtTone(Color paint,double tone,double strength){
        byte grey=(byte)Math.Round(255*(tone/100));
        Color tint=StudioColors.Blend(Color.FromRgb(grey,grey,grey),paint,strength);
        if(Math.Abs(ToneOf(tint)-tone)<.001)return tint;
        bool lighter=ToneOf(tint)<tone;
        Color end=lighter?Colors.White:Colors.Black;
        double lo=0,hi=1;
        for(int i=0;i<10;i++){
            double mid=(lo+hi)/2;
            if((ToneOf(StudioColors.Blend(tint,end,mid))<tone)==lighter)lo=mid;
            else hi=mid;
        }
        return StudioColors.Blend(tint,end,(lo+hi)/2);
    }
    static double HueDistance(Color a,Color b){
        double d=Math.Abs(Hsl(a)[0]-Hsl(b)[0]);
        return Math.Min(d,360-d)/180;
    }
    internal static Color[] ApplyPalette(Color[] source,Color[] palette,Color[] guide=null){
        guide=guide??source;
        var result=(Color[])source.Clone();
        var scale=palette.Distinct().OrderBy(ToneOf).ToArray();
        Func<string,int> index=k=>Array.IndexOf(Keys,k);
        bool light=Luminance(guide[index("Panel")])>.23;
        // Match the existing scheme's primary and secondary families to the new
        // swatches. Favor a different hue for roles that had one in the guide.
        Color accent=guide[index("Accent")],second=guide[index("Second")];
        Color primary=scale.OrderBy(c=>Math.Abs(ToneOf(c)-ToneOf(accent))-.12*Hsl(c)[1]).First();
        double separation=HueDistance(accent,second)*Math.Min(1,Math.Min(Hsl(accent)[1],Hsl(second)[1])/35);
        Color secondary=scale.OrderBy(c=>Math.Abs(ToneOf(c)-ToneOf(second))-55*separation*HueDistance(primary,c)).First();
        // Start with actual swatches. A weighted average collapsed distinct
        // earth-tone palettes into almost identical gray surfaces.
        var tones=scale.ToDictionary(c=>c,ToneOf);
        var end=light?scale.Reverse().ToArray():scale;
        Color baseTint=end[0],face=end[Math.Min(1,end.Length-1)];
        if(Hsl(baseTint)[1]<5)baseTint=StudioColors.Blend(baseTint,face,.38);
        Func<double,double,double,double> clamp=(v,min,max)=>Math.Max(min,Math.Min(max,v));
        Func<string,double> depth=key=>ToneOf(guide[index(key)]);
        double canvas=light?clamp(ToneOf(baseTint),71,91):clamp(ToneOf(baseTint)*.43,6,24);
        double guideCanvas=depth("Canvas");
        // Transfer the guide's relative relief onto the new base, with room
        // for labels on very dark, very pale or low-contrast input palettes.
        Action<string,double,double> surface=(key,min,max)=>{
            double relief=depth(key)-guideCanvas;
            double tone=clamp(canvas+relief,min,max);
            result[index(key)]=AtTone(baseTint,tone,1);
        };
        surface("Canvas",0,100);
        surface("Panel",light?Math.Max(88,canvas+5):9,light?97:30);
        surface("Tray",light?76:11,light?94:32);
        surface("Inset",light?70:7,light?92:30);
        double faceTone=clamp(tones[face],light?70:16,light?90:39);
        double guided=clamp(canvas+depth("Control")-guideCanvas,light?70:16,light?90:39);
        if(Math.Abs(guided-faceTone)>12)faceTone+=(guided-faceTone)*.25;
        result[index("Control")]=AtTone(face,faceTone,1);
        Action<string,Color,double,double> tint=(roles,swatch,strength,pull)=>{
            foreach(string key in roles.Split(' ')){
                int i=index(key);
                double tone=ToneOf(guide[i]);
                double delta=Math.Max(-16,Math.Min(16,ToneOf(swatch)-tone));
                double target=tone+delta*pull;
                double colorfulness=strength*(.80+.20*Math.Min(1,Hsl(guide[i])[1]/45));
                result[i]=AtTone(swatch,target,colorfulness);
            }
        };
        tint("Line SwitchOff",baseTint,.75,.32);
        tint("SliderShadow ToggleShadow TabShadow TabRim TabHighlight",baseTint,.40,.12);
        tint("IndicatorOff RecordingOff",baseTint,.32,.08);
        tint("AccentWash",primary,.68,.26);
        tint("SecondWash",secondary,.68,.26);
        tint("Accent SmartButton LivePreview",primary,1,.90);
        tint("Second",secondary,1,.86);
        // Spread similarly bright swatches across details instead of picking
        // the same nearest color for every control. Limit changes of depth.
        var uses=scale.ToDictionary(c=>c,c=>0);
        foreach(string key in new[]{"BrandTile","RecordPaper","Slider","SwitchOn","Handle","Coral","RepeatLight","TabTrack","Track","Edge"}){
            int i=index(key);
            double tone=ToneOf(guide[i]);
            Color nearest=scale.OrderBy(c=>Math.Abs(tones[c]-tone)+uses[c]*12).First();
            uses[nearest]++;
            bool muted=key=="TabTrack"||key=="Track"||key=="Edge";
            result[i]=muted?AtTone(nearest,tone+.35*clamp(tones[nearest]-tone,-20,20),.85):
                Math.Abs(tones[nearest]-tone)<=10?nearest:AtTone(nearest,tone,.94);
        }
        // Independent singer inks, recording light and warning colors survive.
        Color ink=light?scale.First():scale.Last();
        tint("Text UiText ButtonText Subtle UiSubtle FolderIcon GearIcon",ink,.90,.46);
        tint("UiAccent UiAccentText AccentText",primary,.94,.20);
        tint("UiSecond",secondary,.94,.20);
        tint("SmartText LivePreviewText OnAccent OnSecond OnCoral RecordLogo BrandMark",ink,.52,.08);
        Action<string,string,double> ensure=(keys,background,ratio)=>{
            foreach(string key in keys.Split(' ')){
                int i=index(key);
                result[i]=Readable(result[i],result[index(background)],ratio);
            }
        };
        ensure("UiText UiSubtle UiAccent UiAccentText UiSecond Text Subtle AccentText","Panel",4.5);
        ensure("UiText UiSubtle UiAccent UiAccentText UiSecond Text Subtle","Canvas",4.5);
        ensure("ButtonText GearIcon FolderIcon","Control",4.5);
        ensure("Slider","Track",3);
        ensure("Handle","Panel",3);
        ensure("SwitchOn","SwitchOff",2);
        int lamp=index("RepeatLight"),off=index("IndicatorOff");
        for(int j=0;j<20&&Luminance(result[lamp])<2*Luminance(result[off]);j++){
            if(ToneOf(result[lamp])<85)result[lamp]=StudioColors.Blend(result[lamp],Colors.White,.10);
            else result[off]=StudioColors.Blend(result[off],Colors.Black,.10);
        }
        foreach(string key in new[]{"OnAccent","OnSecond","OnCoral","LivePreviewText","SmartText","RecordLogo","BrandMark"}){
            int i=index(key);
            result[i]=Readable(result[i],result[Against[i]]);
        }
        return result;
    }
    internal static Color[] Read(StudioColors.Look look){
        return Keys.Select(k=>look.Colors[k]).ToArray();
    }
    internal static Dictionary<string,string> Map(Color[] colors){
        var data=new Dictionary<string,string>();
        for(int i=0;i<Keys.Length;i++)data.Add(Keys[i],"#"+Hex(colors[i]));
        return data;
    }
    internal static Color[] Decode(Dictionary<string,string> data,Color? vinyl=null){
        if(data==null||data.Count!=Keys.Length&&data.Count!=59&&data.Count!=57&&data.Count!=56&&data.Count!=55&&data.Count!=54&&data.Count!=53&&data.Count!=52&&data.Count!=47&&data.Count!=44&&data.Count!=42&&data.Count!=35&&data.Count!=34&&data.Count!=32&&data.Count!=30&&data.Count!=28&&data.Count!=27&&data.Count!=25)return null;
        var colors=new Color[Keys.Length];
        for(int i=0;i<data.Count;i++){
            string s;if(!data.TryGetValue(Keys[i],out s)||!Parse(s,out colors[i]))return null;
        }
        if(data.Count<=42){
            colors[42]=StudioColors.DefaultSwitchOn(colors[11],colors[3],colors[9]);
            colors[43]=colors[3];
        }
        if(data.Count==25){
            colors[25]=StudioColors.LabelPaper(colors[11],colors[14],colors[1].R>145);
            colors[26]=StudioColors.LabelLogo(colors[25]);
        }
        if(data.Count<28)colors[27]=StudioColors.PlayedColor(colors[23],colors[1]);
        if(data.Count<=28){
            colors[28]=StudioColors.DefaultRecordingLight;
            colors[29]=StudioColors.OffColor(colors[4]);
        }
        if(data.Count<=35){
            // Snapshot the previously shared colors once when importing older palettes.
            colors[35]=colors[40]=colors[11];colors[36]=colors[38]=colors[14];
            colors[37]=colors[23];colors[39]=StudioColors.SelectionColor(colors[11],colors[1]);colors[41]=colors[12];
        }
        if(data.Count<=34)colors[34]=StudioColors.DefaultRepeatLight(colors[11]);
        if(data.Count<=32)colors[32]=colors[33]=Colors.Black;
        if(data.Count<=30){colors[30]=colors[11];colors[31]=colors[12];}
        if(data.Count<=53)colors[53]=vinyl??StudioColors.DefaultVinyl;
        if(data.Count<=52)colors[52]=colors[14];
        if(data.Count<=47){
            // Older palettes shared text brushes with icons, controls and waveform graphics.
            for(int i=47;i<52;i++)colors[i]=colors[Array.IndexOf(Keys,Keys[i].Substring(2))];
        }
        if(data.Count<=59)colors[59]=StudioColors.OffColor(colors[4]);
        if(data.Count<=57){colors[57]=Color.FromRgb(255,137,111);colors[58]=Color.FromRgb(37,27,35);}
        if(data.Count<=56)colors[56]=colors[9];
        if(data.Count<=55)colors[55]=Colors.White;
        if(data.Count<=54)colors[54]=colors[47];
        if(data.Count<=44){colors[44]=colors[7];colors[45]=colors[32];colors[46]=Colors.White;}
        return colors;
    }
    internal static StudioColors.Look Make(StudioColors.Look preset,Color[] colors){
        // Most schemes derive pending text from the effect unless explicitly customized.
        string pending=!preset.PendingInk.HasValue&&colors[22]==preset.Colors["PendingInk"]?null:Hex(colors[22]);
        var look=new StudioColors.Look(preset.Item.Name,String.Join(" ",colors.Take(22).Select(Hex)),pending,
            Hex(colors[23]),Hex(colors[24]),pendingBase:colors[22]);
        look.Colors["RecordPaper"]=colors[25];look.Colors["RecordLogo"]=colors[26];
        look.Colors["PlayedInk"]=colors[27];
        look.Colors["RecordingLight"]=colors[28];look.Colors["RecordingOff"]=colors[29];
        look.Colors["LivePreview"]=colors[30];look.Colors["LivePreviewText"]=colors[31];
        look.Colors["SliderShadow"]=colors[32];look.Colors["ToggleShadow"]=colors[33];
        for(int i=34;i<Keys.Length;i++)look.Colors[Keys[i]]=colors[i];
        return look;
    }
    internal static StudioColors.Look Saved(StudioColors.Look preset){
        var all=Preferences.Data.ThemeColors;
        Dictionary<string,string> data;
        if(all==null||!all.TryGetValue(preset.Item.Name,out data))return preset;
        var colors=Decode(data,preset.Colors["Vinyl"]);
        // Only update the old default ink set as a whole. Keep custom surfaces intact.
        if(colors!=null&&preset.Item.Name=="Mono Black"){
            var prior=Read(StudioColors.PreviousMonoBlack());
            var updated=Read(preset);
            var ink=Enumerable.Range(0,Keys.Length).Where(i=>prior[i]!=updated[i]).ToArray();
            if(ink.All(i=>colors[i]==prior[i]))foreach(int i in ink)colors[i]=updated[i];
        }
        if(colors!=null&&data.Count<=59&&preset.Item.Name=="Mono White")colors[59]=preset.Colors["IndicatorOff"];
        if(colors!=null&&data.Count<=57&&(preset.Item.Name=="Dark Red"||preset.Item.Name=="Mono Black")){
            colors[57]=colors[9];colors[58]=colors[0];
        }
        if(colors!=null&&data.Count<=55)colors[55]=preset.Colors["TabHighlight"];
        // Older themes inherited their button lettering from main text.
        if(colors!=null&&data.Count<=54&&colors[47]==preset.Colors["UiText"])
            colors[54]=preset.Colors["ButtonText"];
        // Older Mono Black saves may already contain the automatic white-on-white fill.
        if(colors!=null&&preset.Item.Name=="Mono Black"&&colors[27]==colors[23]&&colors[23]==Colors.White)
            colors[27]=StudioColors.PlayedColor(colors[23],colors[1]);
        return colors==null?preset:Make(preset,colors);
    }
    // A newly shipped preset can share a name with an older personal copy.
    // Keep both, and retain the active colors even if the two palettes differ.
    internal static void PreserveCustomNames(Preferences prefs){
        var names=prefs.ThemeBases;
        if(prefs.Appearance=="Black"&&(names==null||!names.ContainsKey("Black")))prefs.Appearance="Dark Red";
        if(names==null)names=new Dictionary<string,string>();
        foreach(var name in names.Where(e=>e.Value=="Black").Select(e=>e.Key).ToArray()){
            // A saved copy with no overrides used to inherit the entire palette.
            if(prefs.ThemeColors==null)prefs.ThemeColors=new Dictionary<string,Dictionary<string,string>>();
            if(!prefs.ThemeColors.ContainsKey(name))prefs.ThemeColors[name]=Map(Read(StudioColors.LegacyBlack));
            names[name]="Dark Red";
        }
        var used=new HashSet<string>(names.Keys,StringComparer.OrdinalIgnoreCase);
        used.UnionWith(StudioColors.All.Select(x=>x.Item.Name));
        if(prefs.ThemeColors!=null)used.UnionWith(prefs.ThemeColors.Keys);
        foreach(var entry in names.ToArray()){
            var preset=StudioColors.All.FirstOrDefault(x=>String.Equals(x.Item.Name,entry.Key,StringComparison.OrdinalIgnoreCase));
            if(preset==null)continue;
            string copy=entry.Key+" (custom)";
            for(int n=2;!used.Add(copy);n++)copy=entry.Key+" (custom "+n+")";
            names.Remove(entry.Key);
            names.Add(copy,entry.Value);
            Dictionary<string,string> data=null;
            if(prefs.ThemeColors!=null&&prefs.ThemeColors.TryGetValue(entry.Key,out data)){
                prefs.ThemeColors.Remove(entry.Key);
                prefs.ThemeColors.Add(copy,data);
            }
            if(prefs.Appearance==entry.Key){
                var colors=Decode(data);
                prefs.Appearance=colors!=null&&Read(preset).SequenceEqual(colors)?preset.Item.Name:copy;
            }
        }
        // Adopt the new light only for a saved copy of the entire former preset.
        // Run once so manually choosing the old red later also survives a restart.
        if(!prefs.DarkRedLampMigrated){
            Dictionary<string,string> red;
            if(prefs.ThemeColors!=null&&prefs.ThemeColors.TryGetValue("Dark Red",out red)&&red!=null&&red.Count==Keys.Length){
                var previous=Map(Read(StudioColors.All.Single(x=>x.Item.Name=="Dark Red")));
                previous["RecordingLight"]="#AC363B";
                if(red.All(pair=>previous.ContainsKey(pair.Key)&&previous[pair.Key]==pair.Value))
                    prefs.ThemeColors.Remove("Dark Red");
            }
            prefs.DarkRedLampMigrated=true;
        }
        // Resolve any personal copy called Mono Grey before moving the former preset.
        foreach(var key in names.Where(x=>x.Value=="Cool Gray").Select(x=>x.Key).ToArray())names[key]="Mono Grey";
        if(!names.ContainsKey("Cool Gray")){
            if(prefs.Appearance=="Cool Gray")prefs.Appearance="Mono Grey";
            var saved=prefs.ThemeColors;
            if(saved!=null&&saved.ContainsKey("Cool Gray")&&!saved.ContainsKey("Mono Grey")){
                saved["Mono Grey"]=saved["Cool Gray"];
                saved.Remove("Cool Gray");
            }
        }
    }
    internal static readonly string[] ThemeGroups={"Official","Special","Light","Dark","Custom"};
    internal static string GroupFor(string name){
        switch(name){
            case "Mono White":case "Mono Black":case "Mono Grey":case "Dark Red":case "Studio":case "Afterglow":case ArtistColors.Name:case "Listening Room":case StudioColors.NightRoom:return ThemeGroups[0];
        }
        if(CustomBase(name)!=null)return ThemeGroups[4];
        if(ConcertScene.Index(name)>0)return ThemeGroups[1];
        // Keep groups stable while a user previews changes to the palette.
        var basis=StudioColors.All.FirstOrDefault(x=>x.Item.Name==name);
        return basis!=null&&Luminance(basis.Colors["Panel"])>.23?ThemeGroups[2]:ThemeGroups[3];
    }
    internal static StudioColors.Look[] Schemes(){
        var list=StudioColors.All.ToList();
        var names=Preferences.Data.ThemeBases;
        if(names!=null)foreach(var entry in names.OrderBy(x=>x.Key,StringComparer.CurrentCultureIgnoreCase)){
            var basis=StudioColors.All.FirstOrDefault(x=>x.Item.Name==entry.Value);
            if(basis==null||String.IsNullOrWhiteSpace(entry.Key)||list.Any(x=>String.Equals(x.Item.Name,entry.Key,StringComparison.OrdinalIgnoreCase)))continue;
            list.Add(new StudioColors.Look(entry.Key,basis));
        }
        // Keep selection, edit and delete indices aligned with the grouped view.
        return list.OrderBy(x=>Array.IndexOf(ThemeGroups,x.Item.ThemeGroup)).ToArray();
    }
    internal static bool Taken(string name){
        return String.Equals(name,"White",StringComparison.OrdinalIgnoreCase)||
            Schemes().Any(x=>String.Equals(x.Item.Name,name,StringComparison.OrdinalIgnoreCase)||String.Equals(x.Item.DisplayName,name,StringComparison.OrdinalIgnoreCase));
    }
    internal static StudioColors.Look CustomBase(string name){
        string basis;
        var names=Preferences.Data.ThemeBases;
        if(String.IsNullOrWhiteSpace(name)||names==null||!names.TryGetValue(name,out basis)||
            StudioColors.All.Any(x=>String.Equals(name,x.Item.Name,StringComparison.OrdinalIgnoreCase)))return null;
        return StudioColors.All.FirstOrDefault(x=>x.Item.Name==basis);
    }
    internal static bool DeleteCustom(string name){
        var basis=CustomBase(name);
        var prefs=Preferences.Data;
        if(basis==null||prefs.Appearance!=name)return false;
        var names=new Dictionary<string,string>(prefs.ThemeBases);
        names.Remove(name);
        // A named copy can have no color overrides if it matches its base.
        var colors=prefs.ThemeColors==null?null:new Dictionary<string,Dictionary<string,string>>(prefs.ThemeColors);
        if(colors!=null)colors.Remove(name);
        return Commit(basis.Item.Name,names,colors,name,DefaultHandleShadow);
    }
    internal const int DefaultHandleShadow=27;
    internal static int HandleShadow(string name){
        var map=Preferences.Data.TabHandleShadows;
        int n;
        return map!=null&&map.TryGetValue(name,out n)?Math.Max(0,Math.Min(100,n)):DefaultHandleShadow;
    }
    static bool Commit(string name,Dictionary<string,string> names,Dictionary<string,Dictionary<string,string>> colors,string editedName,int shadow,ThemeEditor.Tuning tuning=null){
        var prefs=Preferences.Data;
        var previous=prefs.Appearance;
        var priorNames=prefs.ThemeBases;
        var prior=prefs.ThemeColors;
        var oldShadows=prefs.TabHandleShadows;
        var shadows=oldShadows==null?new Dictionary<string,int>():new Dictionary<string,int>(oldShadows);
        if(shadow==DefaultHandleShadow)shadows.Remove(editedName);else shadows[editedName]=shadow;
        var oldTuning=prefs.ThemeTuning;
        var settings=oldTuning==null?new Dictionary<string,ThemeEditor.Tuning>():new Dictionary<string,ThemeEditor.Tuning>(oldTuning);
        if(tuning==null)settings.Remove(editedName);else settings[editedName]=tuning;
        prefs.ThemeTuning=settings;
        prefs.TabHandleShadows=shadows;
        prefs.ThemeBases=names;prefs.ThemeColors=colors;prefs.Appearance=name;
        if(Preferences.Save())return true;
        prefs.ThemeTuning=oldTuning;
        prefs.TabHandleShadows=oldShadows;
        prefs.ThemeColors=prior;prefs.ThemeBases=priorNames;prefs.Appearance=previous;return false;
    }
    internal static bool Save(StudioColors.Look preset,Color[] colors,int shadow,string newName=null,ThemeEditor.Tuning tuning=null){
        var prefs=Preferences.Data;
        var prior=prefs.ThemeColors;
        var names=prefs.ThemeBases;
        string name=newName??preset.Item.Name;
        if(newName!=null){
            if(String.IsNullOrWhiteSpace(name)||name.Length>32||name.Any(Char.IsControl)||Taken(name))return false;
            names=names==null?new Dictionary<string,string>():new Dictionary<string,string>(names);
            string basis;
            names.Add(name,names.TryGetValue(preset.Item.Name,out basis)?basis:preset.Item.Name);
        }
        var copy=prior==null?new Dictionary<string,Dictionary<string,string>>():new Dictionary<string,Dictionary<string,string>>(prior);
        if(preset.Item.Name!=ArtistColors.Name&&tuning==null&&Read(preset).SequenceEqual(colors))copy.Remove(name);
        else copy[name]=Map(colors);
        return Commit(name,names,copy,name,shadow,tuning);
    }
    internal static Color[] Import(string json){
        if(String.IsNullOrWhiteSpace(json)||json.Length>16384)return null;
        var payload=Singlight.Studio.Json().Deserialize<PaletteData>(json);
        return payload==null?null:Decode(payload.colors);
    }
    sealed class PaletteData { public Dictionary<string,string> colors {get;set;} }
    internal static string Export(string name,Color[] colors){
        return Singlight.Studio.Json().Serialize(new{theme="Singlight "+name,colors=Map(colors)});
    }
    internal static double Luminance(Color c){
        return .05+.2126*Linear(c.R)+.7152*Linear(c.G)+.0722*Linear(c.B);
    }
    static double Linear(byte b){
        double x=b/255.0;return x<=.04045?x/12.92:Math.Pow((x+.055)/1.055,2.4);
    }
    internal static double[] Hsl(Color c){
        var rgb=System.Drawing.Color.FromArgb(c.R,c.G,c.B);
        double h=rgb.GetHue();
        return new[]{h>180?h-360:h,rgb.GetSaturation()*100.0,rgb.GetBrightness()*100.0};
    }
    internal static Color Rgb(double hue,double sat,double light){
        double l=Math.Max(0,Math.Min(100,light))/100;
        double a=Math.Min(l,1-l)*Math.Max(0,Math.Min(100,sat))/100;
        Func<int,byte> channel=n=>{
            double k=(n+(hue+720)/30)%12;
            return (byte)Math.Round(255*(l-a*Math.Max(-1,Math.Min(k-3,Math.Min(9-k,1)))));
        };
        return Color.FromRgb(channel(0),channel(8),channel(4));
    }
 }
 // Intercept input above the studio, but inspect the original visual tree
 // underneath. A pick must never start playback, change a slider or delete a take.
 internal sealed class ThemePicker:Adorner {
    internal sealed class LyricWord:Border {
        internal bool Guessed;
        protected override void OnRender(DrawingContext dc){
            base.OnRender(dc);
            if(!Guessed)return;
            double r=Math.Max(1.5,Math.Min(2.5,ActualHeight*.048));
            dc.DrawEllipse(Brushes.DarkGoldenrod,null,new Point(ActualWidth-r-1,r+1),r,r);
        }
        internal string InkRole;
        internal double Played;
        internal bool Selected;
        internal string PickInk(UIElement root,Point point){
            if(Selected)return "SheetSelection";
            if(Played>=1)return "PlayedInk";
            if(Played<=0)return InkRole;
            var glyph=(TextBlock)Child;
            var a=glyph.TranslatePoint(new Point(),root);
            var b=glyph.TranslatePoint(new Point(glyph.ActualWidth,0),root);
            double x=(point.X-Math.Min(a.X,b.X))/Math.Max(1,Math.Abs(b.X-a.X));
            if(LyricStage.Flow(glyph.Text)==FlowDirection.RightToLeft)x=1-x;
            return x<=Played?"PlayedInk":InkRole;
        }
    }
    internal ThemePicker(UIElement root):base(root){
        Cursor=Cursors.Cross;
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this,true);
    }
    Point pointer;
    SolidColorBrush swatch;
    internal void PreviewColor(Point at,Color? color){
        if(!color.HasValue){
            if(swatch==null)return;
            swatch=null;
        }else{
            if(swatch==null||swatch.Color!=color.Value)swatch=PaletteItem.Solid(color.Value);
            pointer=at;
        }
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc){
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        if(swatch==null)return;
        // Leave the crosshair clear and flip inward along the window edges.
        var center=new Point(pointer.X+(pointer.X+29>ActualWidth?-18:18),
                             pointer.Y+(pointer.Y+29>ActualHeight?-18:18));
        dc.DrawEllipse(Brushes.Black,null,center,9,9);
        dc.DrawEllipse(Brushes.White,null,center,8,8);
        dc.DrawEllipse(swatch,null,center,7,7);
    }
    internal static string Pick(UIElement root,Point point){
        string role=null;
        // A collapsed tab can retain its old bounds over a visible transport.
        VisualTreeHelper.HitTest(root,node=>{
            var ui=node as UIElement;
            return ui!=null&&ui.Visibility!=Visibility.Visible?HitTestFilterBehavior.ContinueSkipSelfAndChildren:HitTestFilterBehavior.Continue;
        },hit=>{
            var element=hit.VisualHit as FrameworkElement;
            if(element==null)return HitTestResultBehavior.Continue;
            for(DependencyObject node=element;node!=null;node=VisualTreeHelper.GetParent(node)){
                var button=node as Button;
                if(button!=null&&Equals(button.Tag,"LivePreviewButton")){
                    role=element is TextBlock?"LivePreviewText":"LivePreview";
                    return HitTestResultBehavior.Stop;
                }
                var lamp=node as Grid;
                if(lamp!=null&&lamp.Name=="LoopLensTarget"){
                    role=(string)lamp.Tag;return HitTestResultBehavior.Stop;
                }
                if(lamp!=null&&lamp.Name=="RecordingLensTarget"){
                    role=Equals(lamp.Tag,"Recording")?"RecordingLight":"IndicatorOff";return HitTestResultBehavior.Stop;
                }
                var word=node as LyricWord;
                if(word!=null){
                    role=word.PickInk(root,point);
                    return HitTestResultBehavior.Stop;
                }
                var inset=node as Border;
                string shadow=inset==null?null:inset.Tag as string;
                if(inset!=null&&inset.Name=="PageSelector"){
                    role=root.TranslatePoint(point,inset).Y<inset.ActualHeight*.4?"TabHighlight":"Control";
                    return HitTestResultBehavior.Stop;
                }
                if(shadow=="TabTrack"){
                    double y=root.TranslatePoint(point,inset).Y;
                    role=y<5?"TabShadow":y>=inset.ActualHeight-2?"TabRim":"TabTrack";
                    return HitTestResultBehavior.Stop;
                }
                if(shadow=="GearIcon"||shadow=="FolderIcon"||shadow=="TabRim"||shadow=="Control"||shadow=="SliderShadow"||shadow=="ToggleShadow"||shadow=="SwitchOn"||shadow=="SwitchOff"){
                    role=shadow;return HitTestResultBehavior.Stop;
                }
                var slider=node as Slider;
                if(slider!=null){
                    var grip=slider.Template==null?null:slider.Template.FindName("VolumeGrip",slider) as FrameworkElement;
                    if(grip!=null){
                        double x=root.TranslatePoint(point,grip).X;
                        role=x>=0&&x<=grip.ActualWidth?"Slider":
                            root.TranslatePoint(point,slider).Y<=slider.ActualHeight/2?"SliderShadow":"Track";
                        return HitTestResultBehavior.Stop;
                    }
                    double f=(slider.Value-slider.Minimum)/Math.Max(.0001,slider.Maximum-slider.Minimum);
                    role=root.TranslatePoint(point,slider).X<slider.ActualWidth*f?"Slider":"Track";
                    return HitTestResultBehavior.Stop;
                }
                var stage=node as LyricStage;
                if(stage!=null){
                    role=stage.PickInk(root.TranslatePoint(point,stage));
                    return HitTestResultBehavior.Stop;
                }
                if(node==root)break;
            }
            var p=root.TranslatePoint(point,element);
            var text=element as TextBlock;
            var shape=element as System.Windows.Shapes.Shape;
            var border=element as Border;
            var panel=element as Panel;
            var control=element as Control;
            Brush brush=null;
            if(text!=null){
                var pos=text.GetPositionFromPoint(p,false);
                brush=pos==null?text.Background:pos.Parent.GetValue(TextElement.ForegroundProperty) as Brush;
                if(pos!=null&&StudioColors.BrushRole(brush)==null)brush=text.Foreground;
            }else if(shape!=null){
                brush=shape.Fill;
                if(StudioColors.BrushRole(brush)==null)brush=shape.Stroke;
            }else if(border!=null){
                var t=border.BorderThickness;
                bool edge=p.X<t.Left||p.Y<t.Top||p.X>=border.ActualWidth-t.Right||p.Y>=border.ActualHeight-t.Bottom;
                brush=edge?border.BorderBrush:border.Background;
            }else if(panel!=null)brush=panel.Background;
            else if(control!=null)brush=control.Background;
            else if(element is Image)return HitTestResultBehavior.Stop;
            role=StudioColors.BrushRole(brush);
            return role!=null?HitTestResultBehavior.Stop:HitTestResultBehavior.Continue;
        },new PointHitTestParameters(point));
        return role;
    }
 }
 internal sealed class ThemeEditor {
    readonly Window win;
    internal LyricStage RecordPreview;
    internal LiveLyricsPane SheetPreview;
    readonly StudioColors.Look preset;
    readonly Action<StudioColors.Look> preview;
    readonly DispatcherTimer refresh=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
    // Each local edit establishes a fresh reference for just the edited colors.
    // Always recalculate from that reference, never from the last rounded frame.
    internal struct Ranges {
        internal double Whites,Highlights,Blacks,Shadows,Saturation;
        static double Smooth(double x){
            x=Math.Max(0,Math.Min(1,x));
            return x*x*(3-2*x);
        }
        internal double Apply(double l,Ranges origin){
            // Broad falloffs keep neighboring colors in order, even at full strength.
            double black=1-Smooth(l/.32),white=Smooth((l-.56)/.44);
            double shadow=(1-black)*(1-Smooth((l-.32)/.35));
            // Include lighter grey labels on dark themes, tapering away at pure white.
            double highlight=Smooth((l-.16)/.39)*(1-Smooth((l-.64)/.36));
            double shift=(Whites-origin.Whites)*.002*white+
                (Highlights-origin.Highlights)*.0015*highlight+
                (Blacks-origin.Blacks)*.001*black+(Shadows-origin.Shadows)*.001*shadow;
            return Math.Max(0,Math.Min(1,l+shift));
        }
    }
    struct Tone {
        internal readonly Ranges basis;
        internal readonly Color source;
        internal readonly double brightness,contrast;
        internal Tone(Color c,double b,double k,Ranges ranges=default(Ranges)){basis=ranges;source=c;brightness=b;contrast=k;}
        internal Color At(double b,double k,Ranges ranges){
            var hsl=ThemePalette.Hsl(source);
            double l=hsl[2]/100,delta=(b-brightness)*.0035;
            l+=delta*(delta>0?1-l:l);
            double strength=(k-contrast)/100;
            if(strength<0)l=.5+(l-.5)*Math.Pow(.40,-strength);
            else if(strength>0){
                double edge=.5*Math.Pow(2*Math.Min(l,1-l),1+strength);
                l=l<.5?edge:1-edge;
            }
            l=ranges.Apply(l,basis);
            double saturation=hsl[1]*(1+(ranges.Saturation-basis.Saturation)/100);
            if(Math.Abs(100*l-hsl[2])<1e-8&&saturation==hsl[1])return source;
            return ThemePalette.Rgb(hsl[0],saturation,100*l);
        }
    }
    // The palette remains the authoritative rendered result. The editor also keeps
    // the unrounded starting point so reopening it never reapplies the adjustments.
    internal sealed class Tuning {
        public double[] Sliders;
        public Dictionary<string,string> Sources;
        public Dictionary<string,double[]> LocalEdits;
        static double[] Pack(double b,double c,Ranges r){
            return new[]{b,c,r.Whites,r.Highlights,r.Blacks,r.Shadows,r.Saturation};
        }
        static bool Valid(double[] v){return v!=null&&v.Length==7&&v.All(n=>n>=-100&&n<=100);}
        static Ranges Unpack(double[] v){
            return new Ranges{Whites=v[2],Highlights=v[3],Blacks=v[4],Shadows=v[5],Saturation=v[6]};
        }
        internal static Tuning Capture(ThemeEditor editor){
            var values=Pack(editor.lightOffset,editor.contrastOffset,editor.levels);
            if(values.All(n=>n==0))return null;
            var saved=new Tuning{Sliders=values,Sources=ThemePalette.Map(editor.tones.Select(t=>t.source).ToArray()),
                LocalEdits=new Dictionary<string,double[]>()};
            for(int i=0;i<editor.tones.Length;i++){
                var tone=editor.tones[i];
                var anchor=Pack(tone.brightness,tone.contrast,tone.basis);
                if(anchor.Any(n=>n!=0))saved.LocalEdits[ThemePalette.Keys[i]]=anchor;
            }
            return saved;
        }
        internal void Restore(ThemeEditor editor){
            if(!Valid(Sliders))return;
            var source=ThemePalette.Decode(Sources);
            if(source==null)return;
            editor.lightOffset=Sliders[0];editor.contrastOffset=Sliders[1];editor.levels=Unpack(Sliders);
            for(int i=0;i<source.Length;i++){
                double[] v;
                var tone=LocalEdits!=null&&LocalEdits.TryGetValue(ThemePalette.Keys[i],out v)&&Valid(v)?
                    new Tone(source[i],v[0],v[1],Unpack(v)):new Tone(source[i],0,0);
                // Respect any per-color changes saved by an older build or a migration.
                editor.tones[i]=tone.At(Sliders[0],Sliders[1],editor.levels)==editor.colors[i]?tone:
                    new Tone(editor.colors[i],Sliders[0],Sliders[1],editor.levels);
            }
        }
    }
    sealed class Edit {
        internal int Shadow;
        internal Tone[] Tones;
        internal double Brightness,Contrast;
        internal Ranges Levels;
    }
    readonly Stack<Edit> undo=new Stack<Edit>();
    readonly Color[] paletteGuide;
    int shadow;
    readonly Slider handleShadow;
    readonly Slider brightness,contrast,whites,highlights,blacks,shadows,themeSat;
    Ranges levels;
    Tone[] tones;
    bool globalDrag;
    double lightOffset,contrastOffset;
    readonly Border[] swatches=new Border[ThemePalette.Keys.Length];
    readonly Slider[] sliders;
    readonly TextBox hex;
    readonly ComboBox roles;
    readonly CheckBox linked;
    Color[] colors,anchor;
    bool syncing,queued,hexValid=true;
    static readonly int mainText=Array.IndexOf(ThemePalette.Keys,"UiText");
    // Keep the bulk action next to the individual text choices without changing saved palette order.
    // Preserve the saved palette slots for older builds, but hide unused overrides.
    static bool VisibleRole(int i){return i<0||(ThemePalette.Keys[i]!="SmartButton"&&ThemePalette.Keys[i]!="SmartText"&&ThemePalette.Keys[i]!="RecordingOff");}
    static readonly int[] roleOrder=new[]{-1}.Concat(ThemePalette.InterfaceText).Concat(Enumerable.Range(0,ThemePalette.Keys.Length).Except(ThemePalette.InterfaceText)).Where(VisibleRole).ToArray();
    bool AllText{get{return roles.SelectedIndex==0;}}
    int role=mainText,paintedRole=-1;
    bool confirmed;
    T Find<T>(string id)where T:class{return (T)win.FindName(id);}
    Button Btn(string id){return Find<Button>(id);}
    TextBlock Text(string id){return Find<TextBlock>(id);}
    internal ThemeEditor(Window owner,StudioColors.Look basis,StudioColors.Look selected,Action<StudioColors.Look> show){
        preset=basis;colors=ThemePalette.Read(selected);tones=colors.Select(c=>new Tone(c,0,0)).ToArray();
        var saved=Preferences.Data.ThemeTuning;
        Tuning tuning;
        if(saved!=null&&saved.TryGetValue(preset.Item.Name,out tuning)&&tuning!=null)tuning.Restore(this);
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("ThemeEditor.xaml"))
            win=(Window)XamlReader.Load(stream);
        win.Owner=owner;
        Text("EditorHeading").MouseLeftButtonDown+=delegate{win.DragMove();};
        win.Resources.MergedDictionaries.Add(owner.Resources);
        UpdateEditorInk(selected);
        preview=look=>{look.PreviewHandleShadow=shadow;UpdateEditorInk(look);show(look);};
        var area=SystemParameters.WorkArea;
        Find<ScrollViewer>("Scroll").MaxHeight=Math.Max(230,area.Height-230);
        win.Left=owner.Left+owner.ActualWidth-win.Width-35;win.Top=owner.Top+65;
        win.SourceInitialized+=delegate{
            var hwnd=new System.Windows.Interop.WindowInteropHelper(win).Handle;
            var working=System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
            var matrix=PresentationSource.FromVisual(win).CompositionTarget.TransformFromDevice;
            var bounds=Rect.Transform(new Rect(working.X,working.Y,working.Width,working.Height),matrix);
            Find<ScrollViewer>("Scroll").MaxHeight=Math.Max(230,bounds.Height-230);
            win.Left=Math.Max(bounds.Left,Math.Min(bounds.Right-win.Width,win.Left));
            win.SizeChanged+=delegate{
                win.Top=Math.Max(bounds.Top,Math.Min(bounds.Bottom-win.ActualHeight,win.Top));
            };
        };
        Text("Scheme").Text=preset.Item.DisplayName;
        linked=Find<CheckBox>("Linked");hex=Find<TextBox>("Hex");roles=Find<ComboBox>("Role");
        sliders=new[]{Find<Slider>("Hue"),Find<Slider>("Sat"),Find<Slider>("Light")};
        var grid=Find<System.Windows.Controls.Primitives.UniformGrid>("Colors");
        for(int i=0;i<swatches.Length;i++){
            int k=i;
            var swatch=new Border{Width=23,Height=22,CornerRadius=new CornerRadius(5),Child=new Border()};
            swatch.SetResourceReference(Border.BackgroundProperty,"SlPanel");
            swatches[k]=swatch;
            if(!VisibleRole(k))continue;
            var button=new Button{Template=(ControlTemplate)win.FindResource("ImageTarget"),Content=swatch,Background=Brushes.Transparent,Height=26,Padding=new Thickness(0),ToolTip=ThemePalette.Labels[k]};
            System.Windows.Automation.AutomationProperties.SetName(button,ThemePalette.Labels[k]);
            button.Click+=delegate{roles.SelectedIndex=Array.IndexOf(roleOrder,k);};grid.Children.Add(button);
        }
        roles.ItemsSource=roleOrder.Select(i=>i<0?"All the text":ThemePalette.Labels[i]).ToArray();
        roles.SelectedIndex=Array.IndexOf(roleOrder,role);
        roles.SelectionChanged+=delegate{if(roles.SelectedIndex<0)return;role=AllText?mainText:roleOrder[roles.SelectedIndex];Sync();};
        linked.Click+=delegate{Sync();};
        shadow=ThemePalette.HandleShadow(preset.Item.Name);
        handleShadow=Find<Slider>("HandleShadow");Connect(handleShadow,true);
        foreach(var slider in sliders)Connect(slider);
        brightness=Find<Slider>("Brightness");contrast=Find<Slider>("Contrast");
        Connect(brightness,true);Connect(contrast,true);
        whites=Find<Slider>("Whites");highlights=Find<Slider>("Highlights");blacks=Find<Slider>("Blacks");shadows=Find<Slider>("Shadows");
        themeSat=Find<Slider>("ThemeSat");Connect(themeSat,true);
        Connect(whites,true);Connect(highlights,true);Connect(blacks,true);Connect(shadows,true);
        hex.TextChanged+=delegate{
            if(syncing)return;
            Color c;hexValid=ThemePalette.Parse(hex.Text,out c);
            Btn("Save").IsEnabled=hexValid;
            if(!hexValid){Notice("Enter six hex digits, for example #B60C1C.");return;}
            Change(c,ThemePalette.Hsl(c));Sync(true);
        };
        hex.LostKeyboardFocus+=delegate{anchor=null;};
        hex.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;if(hexValid){Sync();hex.SelectAll();}}};
        Btn("Undo").Click+=delegate{
            if(undo.Count==0)return;
            var edit=undo.Pop();
            shadow=edit.Shadow;tones=edit.Tones;lightOffset=edit.Brightness;contrastOffset=edit.Contrast;levels=edit.Levels;
            ApplyTones();
        };
        Btn("Reset").Click+=delegate{
            Remember();
            tones=ThemePalette.Read(preset).Select(c=>new Tone(c,0,0)).ToArray();
            shadow=ThemePalette.DefaultHandleShadow;lightOffset=contrastOffset=0;levels=new Ranges();
            ApplyTones();
        };
        bool custom=ThemePalette.CustomBase(preset.Item.Name)!=null;
        // Freeze the guide across previews. Saved user themes supply their own
        // shading, while built-in schemes keep their original reference values.
        paletteGuide=ThemePalette.Read(custom?selected:preset);
        string saveLabel=custom?"Save changes":"Confirm";
        Btn("Save").Content=saveLabel;
        Btn("Save").ToolTip=custom?"Update "+preset.Item.DisplayName+" in the color scheme list.":"Save edits to this color scheme.";
        var nameBox=Find<TextBox>("ThemeName");
        Btn("PastePalette").Click+=delegate{PastePalette(false);};
        Btn("FindPalettes").Click+=delegate{
            const string link="https://hueframe-palettes.antonbwxp.chatgpt.site/#studio";
            try{
                using(System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link){UseShellExecute=true})){}
            }catch(System.ComponentModel.Win32Exception){
                Notice("Could not open your browser. Visit "+link);
            }
        };
        win.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.V&&Keyboard.Modifiers==ModifierKeys.Control&&!nameBox.IsKeyboardFocusWithin)
                e.Handled=PastePalette(hex.IsKeyboardFocusWithin);
        };
        var namePanel=Find<FrameworkElement>("NamePanel");
        // Keep the automatic scheme live. Edits belong to a named snapshot.
        if(preset.Item.Name==ArtistColors.Name){
            namePanel.Visibility=Visibility.Visible;
            Btn("SaveAs").Visibility=Visibility.Collapsed;
            Btn("Save").Content="Save copy";
            Btn("Save").ToolTip="Save these colors as a separate theme. Artist Colors keeps following the artwork.";
        }
        Btn("SaveAs").Click+=delegate{
            bool open=namePanel.Visibility!=Visibility.Visible;
            namePanel.Visibility=open?Visibility.Visible:Visibility.Collapsed;
            Btn("SaveAs").Content=open?"Back":"Save as…";
            Btn("Save").Content=open?"Save copy":saveLabel;
            Btn("Save").ToolTip=open?"Add a separate theme to the list.":"Update "+preset.Item.DisplayName+" in the color scheme list.";
            if(open){nameBox.Focus();nameBox.SelectAll();}
            if(hexValid)Notice("");
        };
        Action save=delegate{
            if(!hexValid)return;
            string name=null;
            if(namePanel.Visibility==Visibility.Visible){
                name=nameBox.Text.Trim();
                if(name.Length==0||name.Any(Char.IsControl)){Notice("Enter a theme name.");nameBox.Focus();return;}
                if(ThemePalette.Taken(name)){Notice("That name is in use. Choose another.");nameBox.Focus();nameBox.SelectAll();return;}
            }
            if(!ThemePalette.Save(preset,colors,shadow,name,Tuning.Capture(this))){Notice("Couldn't save settings. Try again or copy the palette.");return;}
            confirmed=true;win.Close();
        };
        nameBox.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;save();}};
        Btn("Save").Click+=delegate{save();};
        // Render immediately, then coalesce fast mouse moves without waiting for mouse-up.
        refresh.Tick+=delegate{
            if(!queued){refresh.Stop();return;}
            queued=false;preview(ThemePalette.Make(preset,colors));
        };
        Sync();
    }
    // Only the editor's own labels get a contrast fallback. The sample, the
    // rest of the studio and the saved palette always use the exact colors.
    void UpdateEditorInk(StudioColors.Look look){
        var c=look.Colors;
        SetInk("EditorTitle",c["UiText"],c["Tray"]);
        SetInk("EditorLabel",c["UiText"],c["Panel"]);
        SetInk("EditorHex",c["UiText"],c["Inset"]);
        SetInk("SlUiText",c["UiText"],c["Control"]);
        SetInk("SlButtonText",c["ButtonText"],c["Control"]);
        SetInk("SlOnAccent",c["OnAccent"],c["Accent"]);
        SetInk("SlUiSubtle",c["UiSubtle"],c["Panel"]);
        SetInk("SlDanger",c["Danger"],c["Panel"]);
    }
    void SetInk(string key,Color ink,Color surface){
        double bg=ThemePalette.Luminance(surface);
        double fg=ThemePalette.Luminance(ink);
        if(Math.Max(fg,bg)/Math.Min(fg,bg)<2.5){
            var hsl=ThemePalette.Hsl(ink);
            bool lighten=bg<Math.Sqrt(.05*1.05);
            for(int i=1;i<=100;i++){
                ink=ThemePalette.Rgb(hsl[0],hsl[1],hsl[2]+(lighten?i:-i));
                fg=ThemePalette.Luminance(ink);
                if(Math.Max(fg,bg)/Math.Min(fg,bg)>=4.5)break;
            }
        }
        var old=win.Resources[key] as SolidColorBrush;
        if(old==null||old.IsFrozen)win.Resources[key]=new SolidColorBrush(ink);
        else if(old.Color!=ink)old.Color=ink;
    }
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc,int x,int y);
    static Color? ScreenColor(System.Drawing.Point at){
        IntPtr dc=GetDC(IntPtr.Zero);
        if(dc==IntPtr.Zero)return null;
        try{
            uint rgb=GetPixel(dc,at.X,at.Y);
            if(rgb==0xffffffff)return null;
            return Color.FromRgb((byte)(rgb&255),(byte)((rgb>>8)&255),(byte)((rgb>>16)&255));
        }finally{ReleaseDC(IntPtr.Zero,dc);}
    }
    void MatchColor(Color value){
        anchor=null;
        Change(value,ThemePalette.Hsl(value),false);
        Sync();
    }
    void BindMatch(ThemePicker picker,UIElement root,Func<Point,int> colorAt){
        var match=Btn("MatchColor");
        var ownerHandle=new System.Windows.Interop.WindowInteropHelper(win.Owner).Handle;
        bool active=false;
        Cursor previous=null;
        Action stop=()=>{
            if(!active)return;
            active=false;
            if(win.IsMouseCaptured)win.ReleaseMouseCapture();
            Mouse.OverrideCursor=previous;
            picker.PreviewColor(new Point(),null);
            match.Content="Match with";
            Find<Border>("Swatch").Background=PaletteItem.Solid(colors[role]);
        };
        Func<bool,Color?> sample=previewOnly=>{
            var pos=System.Windows.Forms.Cursor.Position;
            var screen=new Point(pos.X,pos.Y);
            var target=WindowFromPoint(pos);
            if(target==ownerHandle){
                int index=colorAt(root.PointFromScreen(screen));
                if(index>=0)return colors[index];
            }else if(target==new System.Windows.Interop.WindowInteropHelper(win).Handle){
                var hit=win.InputHitTest(win.PointFromScreen(screen)) as DependencyObject;
                for(var node=hit;node is Visual;node=VisualTreeHelper.GetParent(node)){
                    var button=node as Button;
                    if(button==null)continue;
                    var chip=button.Content as Border;
                    int k=chip==null?-1:Array.IndexOf(swatches,chip);
                    if(k>=0)return colors[k];
                    break;
                }
            }
            return previewOnly?(Color?)null:ScreenColor(pos);
        };
        match.Click+=delegate{
            if(active)return;
            match.Focus();
            if(!Mouse.Capture(win,CaptureMode.Element)){Notice("Could not start the color picker.");return;}
            active=true;previous=Mouse.OverrideCursor;
            Mouse.OverrideCursor=Cursors.Cross;
            match.Content="Pick color…";
            Notice("");
        };
        win.PreviewMouseMove+=(s,e)=>{
            if(!active)return;
            var c=sample(true);
            picker.PreviewColor(e.GetPosition(picker),c);
            Find<Border>("Swatch").Background=PaletteItem.Solid(c??colors[role]);
        };
        win.PreviewMouseDown+=(s,e)=>{
            if(!active)return;
            e.Handled=true;
            if(e.ChangedButton!=MouseButton.Left){stop();return;}
            var color=sample(false);
            stop();
            if(color.HasValue)MatchColor(color.Value);
            else Notice("Could not read that screen color.");
        };
        win.PreviewKeyDown+=(s,e)=>{
            if(!active)return;
            e.Handled=true;
            if(e.Key==Key.Escape)stop();
        };
        win.LostMouseCapture+=delegate{if(active&&!win.IsMouseCaptured)stop();};
        win.Deactivated+=delegate{stop();};
        win.Closed+=delegate{stop();};
    }
    internal void Show(Action<bool> done){
        var owner=win.Owner;
        var root=(UIElement)owner.Content;
        var layer=AdornerLayer.GetAdornerLayer(root);
        var picker=new ThemePicker(root);
        bool wasHitTestVisible=root.IsHitTestVisible;
        Func<Point,int> colorAt=point=>{
            string sheet=SheetPreview==null?null:SheetPreview.PickSheetInk(root,point);
            // Stage overlays may be the first visual under the cursor.
            string record=RecordPreview!=null&&RecordPreview.IsVisible&&root.IsAncestorOf(RecordPreview)?
                RecordPreview.PickPreview(root.TranslatePoint(point,RecordPreview)):null;
            int index=Array.IndexOf(ThemePalette.Keys,sheet??record??ThemePicker.Pick(root,point));
            return index>=0&&VisibleRole(index)?index:-1;
        };
        BindMatch(picker,root,colorAt);
        picker.MouseMove+=(s,e)=>{
            int index=colorAt(e.GetPosition(root));
            picker.PreviewColor(e.GetPosition(picker),index<0?(Color?)null:colors[index]);
        };
        picker.MouseLeave+=delegate{picker.PreviewColor(new Point(),null);};
        picker.MouseDown+=(s,e)=>{
            e.Handled=true;
            if(e.ChangedButton!=MouseButton.Left)return;
            int index=colorAt(e.GetPosition(root));
            win.Activate();
            if(index<0){Notice("This part has no editable theme color.");return;}
            int choice=Array.IndexOf(roleOrder,index);
            if(roles.SelectedIndex==choice)Sync();
            else roles.SelectedIndex=choice;
        };
        picker.MouseUp+=(s,e)=>e.Handled=true;
        picker.MouseWheel+=(s,e)=>e.Handled=true;
        Btn("CloseEditor").Click+=delegate{win.Close();};
        Btn("Cancel").Click+=delegate{win.Close();};
        win.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape&&!roles.IsDropDownOpen){e.Handled=true;win.Close();}
        };
        KeyEventHandler blockKeys=(s,e)=>{e.Handled=true;win.Activate();};
        owner.PreviewKeyDown+=blockKeys;
        if(layer!=null)layer.Add(picker);
        else root.IsHitTestVisible=false;
        win.Closed+=delegate{
            refresh.Stop();
            owner.Resources.Remove("SlRecordLampPreview");
            owner.PreviewKeyDown-=blockKeys;
            if(layer!=null)layer.Remove(picker);
            else root.IsHitTestVisible=wasHitTestVisible;
            done(confirmed);
        };
        win.Show();
    }
    bool PastePalette(bool editingHex){
        string text;
        try{text=Clipboard.GetText();}
        catch(ExternalException){Notice("The clipboard is busy. Try pasting again.");return true;}
        Color single;
        if(editingHex&&ThemePalette.Parse(text,out single))return false;
        Color[] palette;
        if(!ThemePalette.TryPalette(text,out palette)){
            Notice("Copy 2–32 colors like #DEA265, #C69031, then paste again.");
            return true;
        }
        var next=ThemePalette.ApplyPalette(colors,palette,paletteGuide);
        Remember();
        tones=next.Select(c=>new Tone(c,0,0)).ToArray();
        lightOffset=contrastOffset=0;levels=new Ranges();
        ApplyTones();
        return true;
    }
    void Notice(string s){
        Text("Message").Text=s;Text("Message").Visibility=s.Length==0?Visibility.Collapsed:Visibility.Visible;
    }
    void Changed(){
        Btn("Undo").IsEnabled=undo.Count>0;
        Notice("");
        if(refresh.IsEnabled){queued=true;return;}
        preview(ThemePalette.Make(preset,colors));
        refresh.Start();
    }
    void Remember(){
        undo.Push(new Edit{Shadow=shadow,Tones=(Tone[])tones.Clone(),Brightness=lightOffset,Contrast=contrastOffset,Levels=levels});
    }
    void ApplyTones(){
        colors=tones.Select(t=>t.At(lightOffset,contrastOffset,levels)).ToArray();
        Changed();Sync();
    }
    internal static bool NeedsSaturation(string key,double saturation){
        if(Array.IndexOf(ThemePalette.Keys,key)>=35||key=="RecordLogo"||key=="RecordPaper"||key=="PendingInk"||key=="LeadIn"||key=="Accent"||key=="Second")return saturation<8;
        return saturation<8&&(key=="AccentText"||key=="PlayedInk"||key=="IndicatorOff"||key=="RepeatLight"||key=="RecordingLight"||key=="RecordingOff"||key=="LivePreview"||key=="LivePreviewText"||key=="SliderShadow"||key=="ToggleShadow");
    }
    void Connect(Slider slider,bool global=false){
        if(global)slider.PreviewMouseRightButtonDown+=(s,e)=>{
            e.Handled=true;
            if(slider.IsMouseCaptured)slider.ReleaseMouseCapture();
            slider.Value=slider==handleShadow?ThemePalette.DefaultHandleShadow:0;
        };
        Action<MouseEventArgs> move=e=>{
            double x=(e.GetPosition(slider).X-8)/Math.Max(1,slider.ActualWidth-16);
            slider.Value=slider.Minimum+Math.Max(0,Math.Min(1,x))*(slider.Maximum-slider.Minimum);
        };
        slider.PreviewMouseLeftButtonDown+=(s,e)=>{
            slider.Focus();
            if(global&&e.ClickCount==2){slider.Value=slider==handleShadow?ThemePalette.DefaultHandleShadow:0;e.Handled=true;return;}
            slider.CaptureMouse();move(e);e.Handled=true;
        };
        slider.PreviewMouseMove+=(s,e)=>{if(slider.IsMouseCaptured&&e.LeftButton==MouseButtonState.Pressed)move(e);};
        slider.PreviewMouseLeftButtonUp+=(s,e)=>{
            if(!slider.IsMouseCaptured)return;
            move(e);slider.ReleaseMouseCapture();e.Handled=true;
        };
        slider.LostMouseCapture+=delegate{anchor=null;globalDrag=false;};
        slider.ValueChanged+=delegate{
            if(syncing)return;
            if(global){
                if(!globalDrag)Remember();
                globalDrag=slider.IsMouseCaptured;
                if(slider==handleShadow){
                    shadow=(int)Math.Round(slider.Value);
                    Text("HandleShadowValue").Text=shadow+"%";
                    Changed();return;
                }
                lightOffset=brightness.Value;contrastOffset=contrast.Value;
                levels=new Ranges{Whites=whites.Value,Highlights=highlights.Value,Blacks=blacks.Value,Shadows=shadows.Value,Saturation=themeSat.Value};
                ApplyTones();return;
            }
            double[] v=sliders.Select(t=>t.Value).ToArray();
            // A neutral singer color otherwise stays gray across the whole hue strip.
            if(slider==sliders[0]&&NeedsSaturation(ThemePalette.Keys[role],v[1])){
                syncing=true;
                sliders[1].Value=v[1]=55;
                if((role==32||role==33||role>=44)&&(v[2]<1||v[2]>99)||ThemePalette.Keys[role]=="Vinyl"&&v[2]<12)sliders[2].Value=v[2]=45;
                syncing=false;
            }
            Change(ThemePalette.Rgb(v[0],v[1],v[2]),v);
            if(!slider.IsMouseCaptured)anchor=null;
            Paint(v,false);
        };
    }
    void Change(Color color,double[] hsl,bool adjustRelated=true){
        if(anchor==null){anchor=colors;Remember();}
        colors=(Color[])anchor.Clone();colors[role]=color;
        tones[role]=new Tone(color,lightOffset,contrastOffset,levels);
        if(role==mainText){
            foreach(int i in AllText?ThemePalette.InterfaceText:ThemePalette.MainTextRoles){colors[i]=color;tones[i]=tones[role];}
        }else if(adjustRelated&&linked.IsChecked==true){
            var origin=ThemePalette.Hsl(anchor[role]);
            foreach(int i in ThemePalette.Related(role)){
                if(i==role)continue;
                var t=ThemePalette.Hsl(anchor[i]);
                colors[i]=ThemePalette.Rgb(t[0]+hsl[0]-origin[0],t[1]+hsl[1]-origin[1],t[2]+hsl[2]-origin[2]);
                tones[i]=new Tone(colors[i],lightOffset,contrastOffset,levels);
            }
        }
        Changed();
    }
    void Sync(bool typing=false){
        var v=ThemePalette.Hsl(colors[role]);
        if(!typing){anchor=null;Notice("");}
        syncing=true;
        handleShadow.Value=shadow;Text("HandleShadowValue").Text=shadow+"%";
        brightness.Value=lightOffset;contrast.Value=contrastOffset;
        whites.Value=levels.Whites;highlights.Value=levels.Highlights;blacks.Value=levels.Blacks;shadows.Value=levels.Shadows;
        themeSat.Value=levels.Saturation;
        Text("ThemeSatValue").Text=levels.Saturation.ToString("+0;-0;0")+"%";
        Text("HighlightsValue").Text=levels.Highlights.ToString("+0;-0;0")+"%";
        Text("WhitesValue").Text=levels.Whites.ToString("+0;-0;0")+"%";
        Text("BlacksValue").Text=levels.Blacks.ToString("+0;-0;0")+"%";
        Text("ShadowsValue").Text=levels.Shadows.ToString("+0;-0;0")+"%";
        Text("BrightnessValue").Text=lightOffset.ToString("+0;-0;0")+"%";
        Text("ContrastValue").Text=contrastOffset.ToString("+0;-0;0")+"%";
        for(int i=0;i<3;i++)sliders[i].Value=v[i];
        syncing=false;
        Paint(v,typing);
    }
    void Paint(double[] v,bool typing){
        syncing=true;
        if(!typing){hex.Text="#"+ThemePalette.Hex(colors[role]);hexValid=true;Btn("Save").IsEnabled=true;}
        Btn("Undo").IsEnabled=undo.Count>0;
        for(int i=0;i<colors.Length;i++){
            var swatch=swatches[i];
            var chip=(Border)swatch.Child;
            var brush=chip.Background as SolidColorBrush;
            if(brush==null||brush.Color!=colors[i])chip.Background=PaletteItem.Solid(colors[i]);
            if(paintedRole>=0&&(paintedRole==role||i!=role&&i!=paintedRole))continue;
            chip.CornerRadius=new CornerRadius(i==role?2:4);
            swatch.Padding=new Thickness(i==role?2:0);
            swatch.BorderThickness=new Thickness(i==role?2:1);
            swatch.SetResourceReference(Border.BorderBrushProperty,i==role?"EditorLabel":"SlEdge");
        }
        // The recording lamp can be previewed without starting a take.
        bool changedRole=paintedRole!=role;
        if(changedRole){
            if(ThemePalette.Keys[role]=="RecordingLight")win.Owner.Resources["SlRecordLampPreview"]=true;
            else if(paintedRole>=0&&ThemePalette.Keys[paintedRole]=="RecordingLight")win.Owner.Resources.Remove("SlRecordLampPreview");
        }
        paintedRole=role;
        Find<Border>("Swatch").Background=PaletteItem.Solid(colors[role]);
        int against=ThemePalette.Against[role];
        bool bg=role<9||role==11||role==13||role==16||role==18||role==21||role==25||role==30||role==40||ThemePalette.Keys[role]=="Vinyl";
        Find<Border>("Sample").Background=PaletteItem.Solid(colors[bg?role:against]);
        Text("SampleText").Foreground=PaletteItem.Solid(colors[bg?against:role]);
        var group=ThemePalette.Related(role);
        linked.IsEnabled=!AllText&&group.Length>1;
        linked.Visibility=AllText?Visibility.Collapsed:Visibility.Visible;
        Text("AllTextHint").Visibility=AllText?Visibility.Visible:Visibility.Collapsed;
        if(changedRole)linked.ToolTip=linked.IsEnabled?"Linked colors: "+String.Join(", ",group.Select(i=>ThemePalette.Labels[i])):"This color is independent.";
        Text("HVal").Text=Math.Round(v[0],1)+"°";Text("SVal").Text=Math.Round(v[1],1)+"%";Text("LVal").Text=Math.Round(v[2],1)+"%";
        for(int i=0;i<3;i++){
            if(i==0&&sliders[i].Background is LinearGradientBrush)continue;
            var ramp=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
            int count=i==0?6:2;
            for(int j=0;j<=count;j++){
                double x=(double)j/count;
                var c=i==0?ThemePalette.Rgb(x*360-180,82,52):i==1?ThemePalette.Rgb(v[0],x*100,v[2]):ThemePalette.Rgb(v[0],v[1],x*100);
                ramp.GradientStops.Add(new GradientStop(c,x));
            }
            ramp.Freeze();sliders[i].Background=ramp;
        }
        syncing=false;
    }
 }
}

