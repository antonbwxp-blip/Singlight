using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Reflection;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Diagnostics;

namespace VoiceRoom {
 internal sealed class EffectsPanel {
    public readonly Window Dialog;
    public Effects Values{get;private set;}
    public int Index{get{return preset.SelectedIndex;}}
    readonly ComboBox preset;
    readonly List<Action> loads=new List<Action>();
    readonly float[] excerpt;
    readonly int reduction;
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(70)};
    string note;
    Device audio;
    bool closed,rendering,loading;
    Button Button(string n){return (Button)Dialog.FindName(n);}
    TextBlock Text(string n){return (TextBlock)Dialog.FindName(n);}
    readonly int strength;
    readonly float previewLevel;
    readonly byte[] guide;
    readonly int guideOffset;
    public EffectsPanel(Window parent,Effects current,int id,float[] raw,int start,int reduce,int tune=60,float monitor=1f,byte[] melody=null,int delay=0){
        strength=tune;previewLevel=monitor;
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Effects.xaml"))Dialog=(Window)XamlReader.Load(s);
        Dialog.Resources.MergedDictionaries.Add(parent.Resources);Dialog.Icon=parent.Icon;Dialog.Owner=parent;
        Dialog.Width=Math.Min(952,SystemParameters.WorkArea.Width*.95);
        Dialog.Height=Math.Min(690,SystemParameters.WorkArea.Height*.95);
        Values=current.Copy();reduction=reduce;
        preset=(ComboBox)Dialog.FindName("Preset");preset.ItemsSource=Effects.Names;preset.SelectedIndex=id;
        Row("Dynamics","AI mastering",0,100,1,"%",()=>Values.LearnedMaster,x=>Values.LearnedMaster=x,"Adjust tone and strong notes using the local vocal model. Zero turns it off.");
        Row("Dynamics","Body",-6,6,1," dB",()=>Values.Body,x=>Values.Body=x,"At 175 Hz, add fullness to a thin voice or cut boom from close miking.");
        Row("Dynamics","Presence",-6,6,1," dB",()=>Values.Clarity,x=>Values.Clarity=x,"Around 3 kHz, add definition to lyrics. Reduce this if high notes sound harsh.");
        Row("Dynamics","Air",-6,6,1," dB",()=>Values.Air,x=>Values.Air=x,"Lift or soften the top end above 9 kHz. Too much can emphasize hiss.");
        Row("Dynamics","De-esser",0,100,1,"%",()=>Values.Ess,x=>Values.Ess=x,"Soften sharp S and T sounds. Back off if consonants lose clarity.");
        Row("Dynamics","Soften breaths",0,100,1,"%",()=>Values.Breath,x=>Values.Breath=x,"Lower detected breaths between phrases. Set to 0% to leave them unchanged.");
        Row("Dynamics","Leveling",0,100,1,"%",()=>Values.Level,x=>Values.Level=x,"Smooth volume differences between phrases. Keep this low for expressive dynamics.");
        Row("Dynamics","Compression",0,100,1,"%",()=>Values.Comp,x=>Values.Comp=x,"Tame louder peaks and keep the lead forward. High values can flatten the performance.");
        Row("Space","Saturation",0,100,1,"%",()=>Values.Drive,x=>Values.Drive=x,"Blend in soft harmonic distortion. Start low for warmth or push it for a rock vocal.");
        Row("Space","Doubler",0,70,1,"%",()=>Values.Width,x=>Values.Width=x,"Add two gently modulated voices to the sides while the main vocal stays centered.");
        Row("Space","Reverb",0,45,1,"%",()=>Values.Reverb,x=>Values.Reverb=x,"Add a diffuse stereo space behind the lead. Use less in a reflective room.");
        Row("Space","Decay",40,320,5,"s",()=>Values.Decay,x=>Values.Decay=x,"Set the reverb tail length. Short works well for busy arrangements.");
        Row("Space","Echo",0,45,1,"%",()=>Values.Echo,x=>Values.Echo=x,"Add filtered repeats that recede during phrases and come forward between lines.");
        Row("Space","Echo time",65,650,5," ms",()=>Values.Time,x=>Values.Time=x,"Try 90–120 ms for slapback, or 250–400 ms for a longer rhythmic repeat.");
        UpdateSliders();
        preset.SelectionChanged+=delegate{Reset();};
        Button("Reset").Click+=delegate{Reset();};
        Button("Dry").Click+=async delegate{await Preview(false);};
        Button("Wet").Click+=async delegate{await Preview(true);};
        Button("Stop").Click+=delegate{Stop();};
        Button("Use").Click+=delegate{Dialog.DialogResult=true;};
        Dialog.Closed+=delegate{closed=true;Stop();};
        if(raw!=null){
            int len=Math.Min(raw.Length,Audio.Rate*10);
            if(start<=0&&raw.Length>len){
                // Choose an active section to avoid previewing the count-in or an instrumental intro.
                double highest=0;int best=0;
                for(int i=0;i<raw.Length;i+=Audio.Rate){
                    double e=0;
                    for(int j=i;j<Math.Min(raw.Length,i+Audio.Rate);j+=8)e+=raw[j]*raw[j];
                    if(e>highest){highest=e;best=i;}
                }
                start=best-len/3;
            }
            start=Math.Max(0,Math.Min(raw.Length-len,start));
            guide=melody;guideOffset=start+delay*48;
            excerpt=new float[len];Array.Copy(raw,start,excerpt,0,len);
            note=String.Format("{0:0.#} s from {1:00}:{2:00}  •  Volume-matched vocal preview",len/(double)Audio.Rate,start/Audio.Rate/60,start/Audio.Rate%60);
        }else{
            note="Record or import a take to compare the sound.";
            Button("Use").Content="Use settings";
        }
        timer.Tick+=delegate{if(audio!=null&&audio.Ended)Stop();};Stop();
    }
    void Row(string box,string title,int min,int max,int tick,string unit,Func<int> read,Action<int> write,string hint){
        var line=new Grid{Height=box=="Dynamics"?31.5:43,Background=Brushes.Transparent,ToolTip=hint};
        var name=new TextBlock{Text=title,VerticalAlignment=VerticalAlignment.Center};
        var value=new TextBlock{HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,
            Foreground=Studio.BrushFor("UiSecond"),FontSize=13};
        var slider=new Slider{Minimum=min,Maximum=max,SmallChange=tick,LargeChange=tick*4,
            TickFrequency=tick,Margin=new Thickness(116,0,66,0),VerticalAlignment=VerticalAlignment.Center};
        System.Windows.Automation.AutomationProperties.SetName(slider,title);
        Action display=()=>{
            int n=(int)slider.Value;
            value.Text=unit=="s"?(n/100.0).ToString("0.00")+" s":(n>0&&min<0?"+":"")+n+unit;
        };
        loads.Add(()=>{slider.Value=read();display();});
        slider.ValueChanged+=delegate{
            display();if(loading)return;
            Stop();write((int)slider.Value);
            Text("Description").Text="Custom settings based on "+Effects.Names[Index]+".";
        };
        slider.GotKeyboardFocus+=delegate{Text("Tip").Text=hint;};
        line.MouseEnter+=delegate{Text("Tip").Text=hint;};
        line.Children.Add(name);line.Children.Add(value);line.Children.Add(slider);
        ((StackPanel)Dialog.FindName(box)).Children.Add(line);
    }
    void UpdateSliders(){
        loading=true;foreach(var load in loads)load();loading=false;
        Text("Description").Text=Effects.Descriptions[Index];
    }
    void Reset(){Stop();Values=Effects.Preset(Index);UpdateSliders();}
    void Stop(){
        timer.Stop();if(audio!=null){audio.Dispose();audio=null;}
        if(closed)return;
        Button("Dry").IsEnabled=Button("Wet").IsEnabled=excerpt!=null&&!rendering;
        Button("Stop").IsEnabled=false;Text("Notice").Text=note;
    }
    internal static float[] Match(float[] data,int count,int channels=1){
        var output=new float[count];double energy=0,peak=.00001;
        for(int i=0;i<count;i++){energy+=data[i]*data[i];peak=Math.Max(peak,Math.Abs(data[i]));}
        double gain=Math.Min(10,Math.Min(.84/peak,.086/Math.Sqrt(energy/count+1e-10)));
        for(int i=0;i<count;i++){
            int edge=Math.Min(i/channels,(count-1-i)/channels);
            double fade=edge>=480?1:.5-.5*Math.Cos(Math.PI*edge/480);
            output[i]=(float)(data[i]*gain*fade);
        }
        return output;
    }
    async Task Preview(bool after){
        if(rendering||excerpt==null)return;
        Stop();rendering=true;Dialog.IsEnabled=false;
        Text("Notice").Text="Preparing the preview…";
        try{
            var fx=Values.Copy();
            int channels=1;
            var samples=await Task.Run(()=>{
                if(!after)return Match(excerpt,excerpt.Length);
                var r=Master.Render(excerpt,null,new Settings{Trim=false,Reduction=reduction,Tune=strength,Fx=fx,Guide=guide,GuideOffset=guideOffset},n=>{});
                channels=r.VocalChannels;
                return Match(r.Vocal,excerpt.Length*channels,channels);
            });
            if(closed)return;
            audio=Device.Playback(samples,channels,0,previewLevel);audio.Start();timer.Start();
            Text("Notice").Text=after?"After  •  Current effect settings":"Before  •  Original vocal";
            Button("Stop").IsEnabled=true;
        }catch(Exception ex){Stop();if(!closed)MessageBox.Show(Dialog,ex.Message,"Singlight Studio");}
        finally{rendering=false;if(!closed){Dialog.IsEnabled=true;Button("Dry").IsEnabled=Button("Wet").IsEnabled=true;}}
    }
#if PREVIEW
    internal void TestPreset(int index){preset.SelectedIndex=index;}
    internal Task TestPreview(bool after){return Preview(after);}
    internal bool IsPlaying{get{return audio!=null;}}
#endif
 }
}
