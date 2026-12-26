using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VoiceRoom {
 internal partial class Studio {
    Performance displayedStudy;
    bool learned;
    SingerProfile CurrentProfile(){
        var p=Preferences.Data.Singer;
        return Preferences.Data.UseSinger&&p!=null&&p.Usable()?p:null;
    }
    void InitCoach(StackPanel rows){
        var parts=Group("Intelligent harmonies",()=>fx.HarmoniesOn,on=>fx.HarmoniesOn=on);
        var mode=new ComboBox{ItemsSource=new[]{"Higher third","Lower third","Two parts"},SelectedIndex=0,Margin=new Thickness(0,4,0,4)};
        System.Windows.Automation.AutomationProperties.SetName(mode,"Harmony part");
        mode.SelectionChanged+=delegate{if(!settingPreset&&mode.SelectedIndex>=0){fx.HarmonyMode=mode.SelectedIndex;Change();}};
        reflect.Add(()=>mode.SelectedIndex=Math.Max(0,Math.Min(2,fx.HarmonyMode)));
        parts.Children.Add(mode);
        ControlRow(parts,"Harmony level","Harmony",0,100,"%","Start at 25%. Uses the song guide or estimates the scale from your voice. Zero switches harmonies off.");
        parts.Children.Add(new TextBlock{Text="Adds backing voices from your own notes. Try 25% on a chorus.",FontSize=12,TextWrapping=TextWrapping.Wrap,Foreground=BrushFor("UiSecond"),FontWeight=FontWeights.Normal});
        var box=Get<CheckBox>("ProfileOn");
        var data=Preferences.Data;
        if(data.Singer!=null&&!data.Singer.Usable()){data.Singer=null;data.UseSinger=false;}
        box.IsChecked=CurrentProfile()!=null;
        box.Click+=delegate{
            data.UseSinger=box.IsChecked==true;Change();
            if(!Preferences.Save())Say("The profile setting could not be saved.");
        };
        Btn("LearnVoice").Click+=delegate{
            if(!CanLearn())return;
            var next=(data.Singer??new SingerProfile()).Learn(result.Profile,result.Study);
            data.Singer=next;data.UseSinger=true;box.IsChecked=true;learned=true;Change();
            Say(Preferences.Save()?"Updated your personal profile. Only averages are stored on this computer.":"Profile updated in memory only. Could not save preferences.");
        };
        Btn("ForgetVoice").Click+=delegate{
            if(MessageBox.Show(Win,"Forget the saved voice and microphone averages? Your recordings and presets will stay as they are.","Clear voice profile",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
            data.Singer=null;data.UseSinger=false;box.IsChecked=false;learned=false;Change();
            Say(Preferences.Save()?"Personal voice profile cleared.":"Could not clear the saved profile on disk.");
        };
    }
    bool CanLearn(){
        return !Locked&&!dirty&&!learned&&result!=null&&result.Study!=null&&result.Study.Voiced>=150&&
            result.Profile!=null&&result.Profile.HasCurve&&result.Profile.LongClips==0&&result.Peak<.9999;
    }
    void ShowCoach(){
        var data=Preferences.Data;
        var p=data.Singer;bool has=p!=null&&p.Usable();
        Get<CheckBox>("ProfileOn").IsEnabled=has&&!Locked;
        Btn("LearnVoice").IsEnabled=CanLearn();Btn("ForgetVoice").IsEnabled=has&&!Locked;
        Label("ProfileInfo").Text=has?p.Count+(p.Count==1?" example":" examples")+"   /   Typical pitch "+Math.Round(440*Math.Pow(2,(p.Center-69)/12))+" Hz\nUses your usual tone, level variation and brightness. Only averages are saved.":
            "Teach Singlight with clear solo vocals from the same mic. Only averages are saved on this PC.";
        if(Have&&!Locked&&!learned&&!CanLearn()){
            Label("ProfileInfo").Text+="\n"+(dirty?"Wait for the sound update.":result!=null&&result.Peak>=.9999?"Try again with less mic gain.":"Use at least three seconds of clear, varied solo singing.");
        }
        Btn("LearnVoice").Content=learned?"Take added":"Learn this take";
        var study=result==null||result.ReferenceGuide!=guide?null:result.Study;
        Get<StackPanel>("PhraseList").IsEnabled=!Locked;
        if(displayedStudy==study)return;
        displayedStudy=study;
        Label("DirectorStatus").Text=study==null?"Record or import a solo vocal so I can listen.":(result.Peak>=.9999?"Some loud notes hit the mic’s limit. If they sound rough, turn the mic down and record that line again.\n\n":"")+study.Summary;
    }
 }
}
