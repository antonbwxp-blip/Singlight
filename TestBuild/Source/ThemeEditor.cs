using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
    internal static readonly string[] Keys=(StudioColors.Roles+" PendingInk AccentText LeadIn").Split(' ');
    internal static readonly string[] Labels=("Canvas|Panels|Timeline background|Toolbars|Controls|Borders|Dividers|Slider track|Scrollbars|Main text|Small labels|Lyric fill and selection|Selected text|Highlight tint|Second singer and values|Save button text|Secondary tint|Slider fill|Record button|Record text|Delete text|Delete background|Upcoming lyrics|Icons and waveform|Count-in").Split('|');
    internal static readonly int[] Against={9,9,23,9,9,1,1,17,1,4,4,12,11,23,16,14,14,7,19,18,21,20,1,13,1};
    static readonly int[][] Groups={new[]{9,10,14,22,23,24},new[]{11,18,20},new[]{12,19},new[]{13,16,21},new[]{1,2,3,4},new[]{5,6,7},new[]{8,17}};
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
    internal static Color[] Read(StudioColors.Look look){
        return Keys.Select(k=>k=="PendingInk"?look.PendingInk??look.Colors["Text"]:look.Colors[k]).ToArray();
    }
    internal static Dictionary<string,string> Map(Color[] colors){
        var data=new Dictionary<string,string>();
        for(int i=0;i<Keys.Length;i++)data.Add(Keys[i],"#"+Hex(colors[i]));
        return data;
    }
    internal static Color[] Decode(Dictionary<string,string> data){
        if(data==null||data.Count!=Keys.Length)return null;
        var colors=new Color[Keys.Length];
        for(int i=0;i<Keys.Length;i++){
            string s;if(!data.TryGetValue(Keys[i],out s)||!Parse(s,out colors[i]))return null;
        }
        return colors;
    }
    internal static StudioColors.Look Make(StudioColors.Look preset,Color[] colors){
        // Most schemes derive pending text from the effect unless explicitly customized.
        string pending=!preset.PendingInk.HasValue&&colors[22]==colors[9]?null:Hex(colors[22]);
        return new StudioColors.Look(preset.Item.Name,String.Join(" ",colors.Take(22).Select(Hex)),pending,
            Hex(colors[23]),Hex(colors[24]));
    }
    internal static StudioColors.Look Saved(StudioColors.Look preset){
        var all=Preferences.Data.ThemeColors;
        Dictionary<string,string> data;
        if(all==null||!all.TryGetValue(preset.Item.Name,out data))return preset;
        var colors=Decode(data);
        return colors==null?preset:Make(preset,colors);
    }
    internal static StudioColors.Look[] Schemes(){
        var list=StudioColors.All.ToList();
        var names=Preferences.Data.ThemeBases;
        if(names!=null)foreach(var entry in names.OrderBy(x=>x.Key,StringComparer.CurrentCultureIgnoreCase)){
            var basis=StudioColors.All.FirstOrDefault(x=>x.Item.Name==entry.Value);
            if(basis==null||String.IsNullOrWhiteSpace(entry.Key)||list.Any(x=>String.Equals(x.Item.Name,entry.Key,StringComparison.OrdinalIgnoreCase)))continue;
            list.Add(new StudioColors.Look(entry.Key,basis));
        }
        return list.ToArray();
    }
    internal static bool Taken(string name){
        return String.Equals(name,"White",StringComparison.OrdinalIgnoreCase)||
            Schemes().Any(x=>String.Equals(x.Item.Name,name,StringComparison.OrdinalIgnoreCase));
    }
    internal static bool Save(StudioColors.Look preset,Color[] colors,string newName=null){
        var prefs=Preferences.Data;
        var prior=prefs.ThemeColors;
        var priorNames=prefs.ThemeBases;
        string previous=prefs.Appearance,name=newName??preset.Item.Name;
        if(newName!=null){
            if(String.IsNullOrWhiteSpace(name)||name.Length>32||name.Any(Char.IsControl)||Taken(name))return false;
            var names=priorNames==null?new Dictionary<string,string>():new Dictionary<string,string>(priorNames);
            string basis;
            names.Add(name,names.TryGetValue(preset.Item.Name,out basis)?basis:preset.Item.Name);
            prefs.ThemeBases=names;
        }
        var copy=prior==null?new Dictionary<string,Dictionary<string,string>>():new Dictionary<string,Dictionary<string,string>>(prior);
        if(Read(preset).SequenceEqual(colors))copy.Remove(name);
        else copy[name]=Map(colors);
        prefs.ThemeColors=copy;
        prefs.Appearance=name;
        if(Preferences.Save())return true;
        prefs.ThemeColors=prior;prefs.ThemeBases=priorNames;prefs.Appearance=previous;return false;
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
    internal ThemePicker(UIElement root):base(root){
        Cursor=Cursors.Cross;
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this,true);
    }
    protected override void OnRender(DrawingContext dc){
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
    }
    internal static string Pick(UIElement root,Point point){
        string role=null;
        VisualTreeHelper.HitTest(root,null,hit=>{
            var element=hit.VisualHit as FrameworkElement;
            if(element==null)return HitTestResultBehavior.Continue;
            for(DependencyObject node=element;node!=null;node=VisualTreeHelper.GetParent(node)){
                var slider=node as Slider;
                if(slider!=null){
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
    readonly StudioColors.Look preset,original;
    readonly Action<StudioColors.Look> preview;
    readonly DispatcherTimer refresh=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
    readonly Stack<Color[]> undo=new Stack<Color[]>();
    readonly Border[] swatches=new Border[ThemePalette.Keys.Length];
    readonly Slider[] sliders;
    readonly TextBox hex;
    readonly ComboBox roles;
    readonly CheckBox linked;
    Color[] colors,anchor;
    bool syncing,compare,queued,hexValid=true;
    int role=9,paintedRole=-1;
    bool confirmed;
    T Find<T>(string id)where T:class{return (T)win.FindName(id);}
    Button Btn(string id){return Find<Button>(id);}
    TextBlock Text(string id){return Find<TextBlock>(id);}
    internal ThemeEditor(Window owner,StudioColors.Look basis,StudioColors.Look selected,Action<StudioColors.Look> show){
        preset=basis;original=selected;colors=ThemePalette.Read(original);
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("ThemeEditor.xaml"))
            win=(Window)XamlReader.Load(stream);
        win.Owner=owner;win.Icon=owner.Icon;
        win.Resources.MergedDictionaries.Add(owner.Resources);
        UpdateEditorInk(selected);
        preview=look=>{UpdateEditorInk(look);show(look);};
        var area=SystemParameters.WorkArea;
        Find<ScrollViewer>("Scroll").MaxHeight=Math.Max(230,area.Height-190);
        win.Left=owner.Left+owner.ActualWidth-win.Width-35;win.Top=owner.Top+65;
        win.SourceInitialized+=delegate{
            Studio.ThemeCaption(win);
            var hwnd=new System.Windows.Interop.WindowInteropHelper(win).Handle;
            var working=System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
            var matrix=PresentationSource.FromVisual(win).CompositionTarget.TransformFromDevice;
            var bounds=Rect.Transform(new Rect(working.X,working.Y,working.Width,working.Height),matrix);
            Find<ScrollViewer>("Scroll").MaxHeight=Math.Max(230,bounds.Height-180);
            win.Left=Math.Max(bounds.Left,Math.Min(bounds.Right-win.Width,win.Left));
            win.Top=Math.Max(bounds.Top,Math.Min(bounds.Bottom-625,win.Top));
        };
        Text("Scheme").Text=preset.Item.Name;
        linked=Find<CheckBox>("Linked");hex=Find<TextBox>("Hex");roles=Find<ComboBox>("Role");
        sliders=new[]{Find<Slider>("Hue"),Find<Slider>("Sat"),Find<Slider>("Light")};
        var grid=Find<System.Windows.Controls.Primitives.UniformGrid>("Colors");
        for(int i=0;i<swatches.Length;i++){
            int k=i;
            var swatch=new Border{Width=21,Height=22,CornerRadius=new CornerRadius(5),Child=new Border()};
            swatch.SetResourceReference(Border.BackgroundProperty,"SlPanel");
            swatches[k]=swatch;
            var button=new Button{Content=swatch,Background=Brushes.Transparent,Height=26,Padding=new Thickness(0),ToolTip=ThemePalette.Labels[k]};
            System.Windows.Automation.AutomationProperties.SetName(button,ThemePalette.Labels[k]);
            button.Click+=delegate{roles.SelectedIndex=k;};grid.Children.Add(button);
        }
        roles.ItemsSource=ThemePalette.Labels;roles.SelectedIndex=role;
        roles.SelectionChanged+=delegate{if(roles.SelectedIndex<0)return;role=roles.SelectedIndex;Sync();};
        linked.Click+=delegate{Sync();};
        foreach(var slider in sliders)Connect(slider);
        hex.TextChanged+=delegate{
            if(syncing)return;
            Color c;hexValid=ThemePalette.Parse(hex.Text,out c);
            Btn("Save").IsEnabled=hexValid;
            if(!hexValid){Notice("Enter six hex digits, for example #B60C1C.");return;}
            Change(c,ThemePalette.Hsl(c));Sync(true);
        };
        hex.LostKeyboardFocus+=delegate{anchor=null;};
        hex.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;if(hexValid){Sync();hex.SelectAll();}}};
        Btn("Undo").Click+=delegate{if(undo.Count>0){colors=undo.Pop();Changed();Sync();}};
        Btn("Reset").Click+=delegate{Replace(ThemePalette.Read(preset));};
        Btn("Compare").Click+=delegate{
            compare=!compare;refresh.Stop();queued=false;
            Btn("Save").IsEnabled=hexValid&&!compare;
            preview(compare?original:ThemePalette.Make(preset,colors));
            Btn("Compare").Content=compare?"Show edits":"Compare";
            Notice(compare?"Showing the saved theme. Editing resumes the preview.":"");
        };
        Btn("Copy").Click+=delegate{
            try{Clipboard.SetText(ThemePalette.Export(preset.Item.Name,colors));Notice("Palette copied.");}
            catch(System.Runtime.InteropServices.ExternalException){Notice("Clipboard busy. Try again.");}
        };
        Btn("Paste").Click+=delegate{
            Color[] data=null;
            try{data=ThemePalette.Import(Clipboard.GetText());}
            catch(Exception ex){if(ex is OutOfMemoryException)throw;}
            if(data==null){Notice("Copy a Singlight palette with all 25 colors first.");return;}
            Replace(data);Notice("Palette loaded for preview.");
        };
        var nameBox=Find<TextBox>("ThemeName");
        var namePanel=Find<FrameworkElement>("NamePanel");
        Btn("SaveAs").Click+=delegate{
            bool open=namePanel.Visibility!=Visibility.Visible;
            namePanel.Visibility=open?Visibility.Visible:Visibility.Collapsed;
            Btn("SaveAs").Content=open?"Back":"Save as…";
            Btn("Save").Content=open?"Save copy":"Confirm";
            if(open){nameBox.Focus();nameBox.SelectAll();}
            if(hexValid&&!compare)Notice("");
        };
        Action save=delegate{
            if(!hexValid||compare)return;
            string name=null;
            if(namePanel.Visibility==Visibility.Visible){
                name=nameBox.Text.Trim();
                if(name.Length==0||name.Any(Char.IsControl)){Notice("Enter a theme name.");nameBox.Focus();return;}
                if(ThemePalette.Taken(name)){Notice("That name is in use. Choose another.");nameBox.Focus();nameBox.SelectAll();return;}
            }
            if(!ThemePalette.Save(preset,colors,name)){Notice("Couldn't save settings. Try again or copy the palette.");return;}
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
        SetInk("EditorLabel",c["Text"],c["Panel"]);
        SetInk("EditorHex",c["Text"],c["Inset"]);
        SetInk("SlText",c["Text"],c["Control"]);
        SetInk("SlOnAccent",c["OnAccent"],c["Accent"]);
        SetInk("SlSubtle",c["Subtle"],c["Panel"]);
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
    internal void Show(Action<bool> done){
        var owner=win.Owner;
        var root=(UIElement)owner.Content;
        var layer=AdornerLayer.GetAdornerLayer(root);
        var picker=new ThemePicker(root);
        bool wasHitTestVisible=root.IsHitTestVisible;
        picker.MouseDown+=(s,e)=>{
            e.Handled=true;
            win.Activate();
            if(e.ChangedButton!=MouseButton.Left)return;
            int index=Array.IndexOf(ThemePalette.Keys,ThemePicker.Pick(root,e.GetPosition(root)));
            if(index<0){Notice("This part has no editable theme color.");return;}
            if(roles.SelectedIndex==index)Sync();
            else roles.SelectedIndex=index;
        };
        picker.MouseUp+=(s,e)=>e.Handled=true;
        picker.MouseWheel+=(s,e)=>e.Handled=true;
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
            owner.PreviewKeyDown-=blockKeys;
            if(layer!=null)layer.Remove(picker);
            else root.IsHitTestVisible=wasHitTestVisible;
            done(confirmed);
        };
        win.Show();
    }
    void Notice(string s){
        Text("Message").Text=s;Text("Message").Visibility=s.Length==0?Visibility.Collapsed:Visibility.Visible;
    }
    void Changed(){
        compare=false;Btn("Compare").Content="Compare";Btn("Undo").IsEnabled=undo.Count>0;
        Notice("");
        if(refresh.IsEnabled){queued=true;return;}
        preview(ThemePalette.Make(preset,colors));
        refresh.Start();
    }
    void Replace(Color[] next){
        if(!next.SequenceEqual(colors))undo.Push(colors);
        colors=next;Changed();Sync();
    }
    void Connect(Slider slider){
        Action<MouseEventArgs> move=e=>{
            double x=(e.GetPosition(slider).X-8)/Math.Max(1,slider.ActualWidth-16);
            slider.Value=slider.Minimum+Math.Max(0,Math.Min(1,x))*(slider.Maximum-slider.Minimum);
        };
        slider.PreviewMouseLeftButtonDown+=(s,e)=>{
            slider.Focus();slider.CaptureMouse();move(e);e.Handled=true;
        };
        slider.PreviewMouseMove+=(s,e)=>{if(slider.IsMouseCaptured&&e.LeftButton==MouseButtonState.Pressed)move(e);};
        slider.PreviewMouseLeftButtonUp+=(s,e)=>{
            if(!slider.IsMouseCaptured)return;
            move(e);slider.ReleaseMouseCapture();e.Handled=true;
        };
        slider.LostMouseCapture+=delegate{anchor=null;};
        slider.ValueChanged+=delegate{
            if(syncing)return;
            double[] v=sliders.Select(t=>t.Value).ToArray();
            Change(ThemePalette.Rgb(v[0],v[1],v[2]),v);
            if(!slider.IsMouseCaptured)anchor=null;
            Paint(v,false);
        };
    }
    void Change(Color color,double[] hsl){
        if(anchor==null){anchor=colors;undo.Push(anchor);}
        colors=(Color[])anchor.Clone();colors[role]=color;
        if(linked.IsChecked==true){
            var origin=ThemePalette.Hsl(anchor[role]);
            foreach(int i in ThemePalette.Related(role)){
                if(i==role)continue;
                var t=ThemePalette.Hsl(anchor[i]);
                colors[i]=ThemePalette.Rgb(t[0]+hsl[0]-origin[0],t[1]+hsl[1]-origin[1],t[2]+hsl[2]-origin[2]);
            }
        }
        Changed();
    }
    void Sync(bool typing=false){
        var v=ThemePalette.Hsl(colors[role]);
        if(!typing){anchor=null;if(!compare)Notice("");}
        syncing=true;for(int i=0;i<3;i++)sliders[i].Value=v[i];syncing=false;
        Paint(v,typing);
    }
    void Paint(double[] v,bool typing){
        syncing=true;
        if(!typing){hex.Text="#"+ThemePalette.Hex(colors[role]);hexValid=true;Btn("Save").IsEnabled=!compare;}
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
        bool changedRole=paintedRole!=role;
        paintedRole=role;
        Find<Border>("Swatch").Background=PaletteItem.Solid(colors[role]);
        int against=ThemePalette.Against[role];
        double a=ThemePalette.Luminance(colors[role]),b=ThemePalette.Luminance(colors[against]);
        double ratio=Math.Max(a,b)/Math.Min(a,b);
        bool bg=role<9||role==11||role==13||role==16||role==18||role==21;
        Find<Border>("Sample").Background=PaletteItem.Solid(colors[bg?role:against]);
        Text("SampleText").Foreground=PaletteItem.Solid(colors[bg?against:role]);
        Text("Ratio").Text=ratio.ToString("0.00")+" : 1 against "+ThemePalette.Labels[against].ToLowerInvariant()+
            (ratio<4.5?" · Low contrast":"");
        var group=ThemePalette.Related(role);
        linked.IsEnabled=group.Length>1;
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

