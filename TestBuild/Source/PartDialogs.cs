using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Globalization;
using Microsoft.Win32;

namespace VoiceRoom {
 internal sealed partial class LiveLyricsPane {
    bool Dialog(string title,string ok,Action<StackPanel> setup,Func<string> validate){
        return Dialog(Win,title,ok,setup,validate);
    }
    internal static bool Dialog(Window Win,string title,string ok,Action<StackPanel> setup,Func<string> validate){
        var form=new Window{Title=title,Owner=Win,Icon=Win.Icon,SizeToContent=SizeToContent.Height,Width=460,ResizeMode=ResizeMode.NoResize,
            FontFamily=Win.FontFamily,FontSize=14,Background=Win.Background,Foreground=Win.Foreground,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        form.Resources.MergedDictionaries.Add(Win.Resources);
        var body=new StackPanel{Margin=new Thickness(24)};form.Content=body;
        body.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,FontSize=22,Margin=new Thickness(0,0,0,12)});
        setup(body);
        var error=new TextBlock{Foreground=StudioColors.Get("Danger"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
        body.Children.Add(error);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var accept=new Button{Content=ok,IsDefault=true,Background=StudioColors.Get("Accent"),Foreground=StudioColors.Get("OnAccent")};
        accept.Click+=delegate{
            try{string reason=validate();if(String.IsNullOrEmpty(reason))form.DialogResult=true;else error.Text=reason;}
            catch(Exception ex){error.Text=ex.Message;}
        };
        actions.Children.Add(new Button{Content="Cancel",IsCancel=true,Margin=new Thickness(0,0,8,0)});
        actions.Children.Add(accept);body.Children.Add(actions);
        return form.ShowDialog()==true;
    }
    internal static void Caption(StackPanel box,string label){
        box.Children.Add(new TextBlock{Text=label,TextWrapping=TextWrapping.Wrap,Foreground=StudioColors.Get("Subtle"),Margin=new Thickness(0,7,0,6)});
    }
    TextBox Field(StackPanel box,string name,string value){
        Caption(box,name);var field=new TextBox{Text=value,FontSize=16,Padding=new Thickness(9,6,9,6),Background=playing,BorderThickness=new Thickness(0),Foreground=StudioColors.Get("Text"),CaretBrush=StudioColors.Get("Text")};
        box.Children.Add(field);return field;
    }
    static double Seconds(string text){
        var parts=text.Trim().Replace(',','.').Split(':');
        if(parts.Length>2)return -1;
        return (parts.Length==2?60*int.Parse(parts[0]):0)+Double.Parse(parts.Last(),CultureInfo.InvariantCulture);
    }
    void Edit(){
        if(L!=R)return;
        Pause();PartWord w=A.Words[L];TextBox word=null,start=null,end=null;var copy=A.Copy();int n=1;
        if(!Dialog("Edit word and timing","Apply",panel=>{
            word=Field(panel,"Word or short phrase",w.Text);word.FlowDirection=LyricStage.Flow(w.Text);word.MaxLength=180;
            start=Field(panel,"Start in seconds",w.Start.ToString("0.######",CultureInfo.InvariantCulture));
            end=Field(panel,"End in seconds",w.End.ToString("0.######",CultureInfo.InvariantCulture));
            Caption(panel,"You can also enter minutes and seconds. New words share this interval.");
            word.Loaded+=delegate{word.Focus();word.SelectAll();};
        },()=>{n=copy.Edit(L,word.Text,Seconds(start.Text),Seconds(end.Text),project.Duration);return null;}))return;
        Remember();int first=L;book.Active=copy;anchor=first;tip=first+n-1;RefreshParts();Change(true);Seek(A.Words[first].Start,false);
    }
    void InitPreviewSize(){
        ActionOn("StageSmaller",()=>PreviewSize(stage.DisplayPercent-10,true));
        ActionOn("StageLarger",()=>PreviewSize(stage.DisplayPercent+10,true));
        // Keep per-song overrides accessible without another toolbar button.
        var menu=new ContextMenu();
        var appearance=new MenuItem{Header="Song appearance…"};
        menu.Opened+=delegate{appearance.IsEnabled=book!=null&&!loading&&!inTake;};
        appearance.Click+=delegate{
            if(book==null||loading||inTake)return;
            try{Appearance();}catch(Exception e){Status(e.Message);}
        };
        menu.Items.Add(appearance);
        B("StageSmaller").ContextMenu=B("StageLarger").ContextMenu=menu;
        PreviewSize(Preferences.Data.LiveLyricPercent,false);
    }
    void PreviewSize(int percent,bool save){
        percent=LyricStage.SizeButtons(B("StageSmaller"),B("StageLarger"),percent);
        Preferences.Data.LiveLyricPercent=percent;
        stage.SetScale(percent);
        if(save)StoreLayout();
    }
    internal bool CanStyle{get{return book!=null&&!loading&&!inTake;}}
    internal static Arrangement EditStyle(Window owner,Arrangement current,Action<Arrangement> refresh){
        var copy=current.Copy();
        Action paint=()=>refresh(copy);
        bool done=Dialog(owner,"Song appearance","Apply",panel=>{
            Action<string,double,double,double,Action<double>> range=(label,value,min,max,change)=>{
                Caption(panel,label);var slider=new Slider{Minimum=min,Maximum=max,Value=value,Height=30};
                slider.ValueChanged+=delegate{change(slider.Value);paint();};panel.Children.Add(slider);
            };
            range("Text size",current.Size,25,72,v=>copy.Size=v);
            range("Vertical position",current.Height,5,95,v=>copy.Height=v);
            var shared=LyricFontChoice.Current;
            if(shared==null){
                var font=new ComboBox{ItemsSource=LyricStage.Fonts,SelectedIndex=current.Font};
                Caption(panel,"Song font");panel.Children.Add(font);
                font.SelectionChanged+=delegate{copy.Font=font.SelectedIndex;paint();};
            }else Caption(panel,"Lyric font · "+shared.Name+"\nChoose Use song font in Lyric graphics to edit this song’s typeface.");
            if(ConcertScene.Index(Preferences.Data.MusicScene)==0){
                var color=new ComboBox{ItemsSource=new[]{"Studio theme","Sunset","Blue hour","Midnight","Aurora"},SelectedIndex=current.Color};
                Caption(panel,"Background");panel.Children.Add(color);
                color.SelectionChanged+=delegate{copy.Color=color.SelectedIndex;paint();};
            }else Caption(panel,"Scene · "+Preferences.Data.MusicScene+"\nChoose Studio background in Lyric graphics to use this song’s colors.");
            var glow=new CheckBox{Content="Use the shared lyric effect",IsChecked=current.Glow,Margin=new Thickness(0,14,0,0),
                ToolTip="Turn off for plain lyrics in this song. Choose the effect and cue ball in Lyric graphics."};
            glow.Click+=delegate{copy.Glow=glow.IsChecked==true;paint();};panel.Children.Add(glow);
        },()=>null);
        return done?copy:null;
    }
    internal static void CopyStyle(Arrangement target,Arrangement copy){
        target.Font=copy.Font;target.Size=copy.Size;target.Height=copy.Height;target.Color=copy.Color;target.Glow=copy.Glow;
    }
    internal void Appearance(){
        if(!CanStyle)return;
        var original=A;
        try{
            var copy=EditStyle(Win,original,v=>{stage.Reset(v,DisplayMode);stage.Paint(now);});
            if(copy!=null&&CanStyle&&A==original){
                Remember();CopyStyle(A,copy);Change();ThemeChanged();
            }
        }finally{if(book!=null){stage.Reset(A,DisplayMode);stage.Paint(now);}}
    }
    internal static void SaveStyle(PartBook target,PartRequest request,Arrangement style){
        if(target==null||!WordTiming.Same(target.Active,request.Score))
            throw new InvalidOperationException("The arrangement changed. Reopen the project before changing its appearance.");
        var prior=target.Active;
        target.Active=prior.Copy();
        CopyStyle(target.Active,style);
        try{target.Save();}catch{target.Active=prior;throw;}
    }
    internal void StoreStyle(PartRequest request,Arrangement style){
        if(!CanStyle||!SongKey.SameFile(CurrentFile,request.File))
            throw new InvalidOperationException("Wait for the song to finish loading.");
        var before=A;
        SaveStyle(book,request,style);
        undo.Add(before);if(undo.Count>50)undo.RemoveAt(0);redo.Clear();
        dirty=false;saveLater.Stop();Info("Saved","Saved");
        stage.Reset(A,DisplayMode);ThemeChanged();State();
    }
 }
}
