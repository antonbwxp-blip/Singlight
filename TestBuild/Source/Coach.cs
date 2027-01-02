using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VoiceRoom {
 internal partial class Studio {
    Performance displayedStudy;
    bool learned,checkingVoice;
    string profileIssue;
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
        Btn("LearnVoice").Click+=async delegate{
            if(!CanLearn())return;
            // A preview can be transposed, edited or a combination of takes.
            // Learn only from the selected take in its original recording key.
            var take=activeTake;var selectedSource=source;
            var raw=take==null?source:take.Raw??source;
            var leakage=take==null?null:take.Leakage;
            var prior=data.Singer;
            checkingVoice=true;profileIssue=null;ShowCoach();
            try{
                string reason=null;
                var next=await Task.Run(()=>(prior??new SingerProfile()).LearnTake(
                    leakage==null?raw:leakage.Protect(raw),out reason));
                if(!Win.IsLoaded||Locked||take!=activeTake||source!=selectedSource||data.Singer!=prior)return;
                if(next==null){profileIssue=reason;Say(reason);return;}
                data.Singer=next;data.UseSinger=true;box.IsChecked=true;learned=true;Change();
                Say(Preferences.Save()?"Updated your personal profile. Only averages are stored on this computer.":"Profile updated in memory only. Could not save preferences.");
            }catch(Exception ex){if(Win.IsLoaded)Say("Could not learn this take. "+ex.Message);}
            finally{checkingVoice=false;if(Win.IsLoaded)ShowCoach();}
        };
        Btn("ForgetVoice").Click+=delegate{
            if(MessageBox.Show(Win,"Forget the saved voice and microphone averages? Your recordings and presets will stay as they are.","Clear voice profile",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
            data.Singer=null;data.UseSinger=false;box.IsChecked=false;learned=false;Change();
            Say(Preferences.Save()?"Personal voice profile cleared.":"Could not clear the saved profile on disk.");
        };
    }
    bool CanLearn(){
        return Have&&!Locked&&!checkingVoice&&!learned&&source.Length>=3*Audio.Rate;
    }
    void ShowCoach(){
        var data=Preferences.Data;
        var p=data.Singer;bool has=p!=null&&p.Usable();
        Get<CheckBox>("ProfileOn").IsEnabled=has&&!Locked;
        Btn("LearnVoice").IsEnabled=CanLearn();Btn("ForgetVoice").IsEnabled=has&&!Locked;
        Label("ProfileInfo").Text=has?p.Count+(p.Count==1?" example":" examples")+"   /   Typical pitch "+Math.Round(440*Math.Pow(2,(p.Center-69)/12))+" Hz\nUses your usual tone, level variation and brightness. Only averages are saved.":
            "Teach Singlight with clear solo vocals from the same mic. Only averages are saved on this PC.";
        if(Have&&!Locked&&!learned&&!checkingVoice){
            if(source.Length<3*Audio.Rate)Label("ProfileInfo").Text+="\nRecord at least three seconds of solo singing.";
            else if(profileIssue!=null)Label("ProfileInfo").Text+="\n"+profileIssue;
        }
        Btn("LearnVoice").Content=learned?"Take added":checkingVoice?"Checking voice…":"Learn this take";
        var study=result==null||result.ReferenceGuide!=guide?null:result.Study;
        Get<StackPanel>("PhraseList").IsEnabled=!Locked;
        if(displayedStudy==study)return;
        displayedStudy=study;
        Label("DirectorStatus").Text=study==null?"Record or import a solo vocal so I can listen.":(result.Peak>=.9999?"Some loud notes hit the mic’s limit. If they sound rough, turn the mic down and record that line again.\n\n":"")+study.Summary;
    }
 }
}
