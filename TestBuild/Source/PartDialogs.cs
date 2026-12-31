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
        box.Children.Add(new TextBlock{Text=label,TextWrapping=TextWrapping.Wrap,Foreground=StudioColors.Get("UiSubtle"),Margin=new Thickness(0,7,0,6)});
    }
    TextBox Field(StackPanel box,string name,string value){
        Caption(box,name);var field=new TextBox{Text=value,FontSize=16,Padding=new Thickness(9,6,9,6),Background=playing,BorderThickness=new Thickness(0),Foreground=StudioColors.Get("UiText"),CaretBrush=StudioColors.Get("UiText")};
        box.Children.Add(field);return field;
    }
    static double Seconds(string text){
        var parts=text.Trim().Replace(',','.').Split(':');
        if(parts.Length>2)return -1;
        return (parts.Length==2?60*int.Parse(parts[0]):0)+Double.Parse(parts.Last(),CultureInfo.InvariantCulture);
    }
    void Edit(){
        if(L<0||L!=R)return;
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
    static bool MatchesPositionSource(Arrangement saved,PartRequest request){
        if(WordTiming.Same(saved,request.Score))return true;
        // Record can shorten a held word for a harmony when loading the audio.
        // Compare the same playback cues, but persist only the new height.
        if(request.Audio==null)return false;
        var playback=saved.Copy();
        return request.Audio.ApplyStops(playback)&&WordTiming.Same(playback,request.Score);
    }
    internal static void SavePosition(PartBook target,PartRequest request){
        if(target==null||!MatchesPositionSource(target.Active,request))
            throw new InvalidOperationException("The arrangement changed. Reopen the project before moving its lyrics.");
        var prior=target.Active;
        target.Active=prior.Copy();
        target.Active.Height=request.Score.Height;
        try{target.Save();}catch{target.Active=prior;throw;}
    }
    internal void StorePosition(PartRequest request){
        if(!CanStyle||!SongKey.SameFile(CurrentFile,request.File))
            throw new InvalidOperationException("Wait for the song to finish loading.");
        var before=A;
        SavePosition(book,request);
        undo.Add(before);if(undo.Count>50)undo.RemoveAt(0);redo.Clear();
        dirty=false;saveLater.Stop();Info("Saved","Saved");
        State();
    }
    internal bool CanStyle{get{return book!=null&&!loading&&!inTake;}}
 }
}
