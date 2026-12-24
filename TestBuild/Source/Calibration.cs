using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace VoiceRoom {
 // A calibration belongs to the actual input and output used by WinMM.
 // A device index or "Windows default" can refer to different hardware later.
 internal sealed class MicCalibration {
    public string Input,Output,Name;
    public int Rate,Frames;
    internal string Duration{get{return Math.Round(Frames/48.0)+" ms";}}
    internal bool Matches(string input,string output,int rate){
        return Frames>=0&&Frames<=MaxDelay&&!String.IsNullOrEmpty(input)&&!String.IsNullOrEmpty(output)&&
            rate==Rate&&String.Equals(input,Input,StringComparison.OrdinalIgnoreCase)&&
            String.Equals(output,Output,StringComparison.OrdinalIgnoreCase);
    }
    const int R=Audio.Rate, MaxDelay=R*650/1000, Length=R*72/1000;
    static readonly int[] Starts={R*480/1000,R*1300/1000,R*2120/1000};
    // Spaced, gently faded sweeps. Each is distinct, so delayed sound from
    // an earlier sweep can't stand in for a later one.
    internal static float[] Signal(){
        var stereo=new float[6*R];
        for(int k=0;k<Starts.Length;k++){
            double from=k==1?3050:k==0?650:1100, to=k==1?750:k==0?2750:3450;
            for(int j=0;j<Length;j++){
                double t=j/(double)R,f=j/(double)Length;
                double window=.5-.5*Math.Cos(2*Math.PI*f);
                float tone=(float)(.16*window*Math.Sin(2*Math.PI*t*(from+(to-from)*f*.5)));
                int i=2*(Starts[k]+j);stereo[i]=stereo[i+1]=tone;
            }
        }
        return stereo;
    }
    // Normalized correlation, independent of microphone gain and polarity.
    // Coarse search at 12 kHz, then refine at the studio sample rate.
    static double Score(float[] mic,int at,float[] refTone,int step){
        double dot=0,power=0;
        for(int i=0;i<Length;i+=step){
            double x=mic[at+i];dot+=x*refTone[i];power+=x*x;
        }
        return power<Length/step*1e-8?0:Math.Abs(dot)/Math.Sqrt(power);
    }
    internal static int Estimate(float[] signal,float[] mic,CancellationToken cancel){
        if(mic==null||mic.Length<Starts[2]+Length+MaxDelay)return -1;
        int[] found=new int[3];
        var tone=new float[Length];var scores=new double[MaxDelay/4+1];
        for(int k=0;k<Starts.Length;k++){
            int start=Starts[k],peak=0;
            double norm=0;
            for(int i=0;i<Length;i++){
                tone[i]=signal[2*(start+i)];
                if(i%4==0)norm+=tone[i]*tone[i];
            }
            for(int lag=0;lag<=MaxDelay;lag+=4){
                if((lag&1023)==0)cancel.ThrowIfCancellationRequested();
                double score=scores[lag/4]=Score(mic,start+lag,tone,4);
                if(score>scores[peak/4])peak=lag;
            }
            double best=scores[peak/4];
            if(best<.28*Math.Sqrt(norm))return -1;
            // Reject similarly strong but widely separated echoes.
            for(int i=0;i<scores.Length;i++)
                if(Math.Abs(i*4-peak)>R/125&&scores[i]>.88*best)return -1;
            best=0;
            for(int lag=Math.Max(0,peak-6);lag<=Math.Min(MaxDelay,peak+6);lag++){
                double score=Score(mic,start+lag,tone,1);
                if(score>best){best=score;found[k]=lag;}
            }
        }
        Array.Sort(found);
        return found[2]-found[0]<=R/125?found[1]:-1;
    }
    internal static MicCalibration Identify(Device mic,Device speaker){
        var profile=new MicCalibration{Input=mic.EndpointId,Output=speaker.EndpointId,Rate=mic.SampleRate};
        if(String.IsNullOrEmpty(profile.Input))
            throw new InvalidOperationException("I couldn’t identify the mic. Choose it by name on the Record tab and try again.");
        if(String.IsNullOrEmpty(profile.Output))
            throw new InvalidOperationException("I couldn’t identify the playback device. Select your speakers or headphones in Windows Sound settings and try again.");
        return profile;
    }
    internal static MicCalibration Measure(int index,float volume,CancellationToken cancel){
        cancel.ThrowIfCancellationRequested();
        var signal=Signal();
        MicCalibration profile;
        Device mic;
        // Use the same channel counts, buffering and start order as Record.
        // Do not adjust the Windows gain or write test audio to disk.
        using(var speaker=Device.Playback(signal,2,0,volume))
        using(mic=Device.Record(index,false)){
            profile=Identify(mic,speaker);
            cancel.ThrowIfCancellationRequested();
            var clock=Stopwatch.StartNew();
            mic.Start();speaker.Start();
            while(!speaker.Ended||mic.Seconds<2.90){
                if(mic.Ended||mic.Error!=null||speaker.Error!=null||clock.ElapsedMilliseconds>6500)
                    throw new InvalidOperationException("Audio stopped too soon. Check your mic and playback device, then retry.");
                if(cancel.WaitHandle.WaitOne(20))cancel.ThrowIfCancellationRequested();
            }
            if(mic.Error!=null||speaker.Error!=null)throw new InvalidOperationException("Audio was interrupted. Please retry.");
        }
        cancel.ThrowIfCancellationRequested();
        if(mic.Clipped)throw new InvalidOperationException("The mic was too loud. Move it a little farther away and retry.");
        profile.Frames=Estimate(signal,mic.Take(),cancel);
        if(profile.Frames<0)throw new InvalidOperationException("I couldn’t hear three clear tones. Check the volume, move the mic closer and retry.");
        return profile;
    }
 }
 internal partial class Studio {
    int takeDelay,recordingDelay;
    CancellationTokenSource calibration;
    Func<int,float,CancellationToken,MicCalibration> runTest=MicCalibration.Measure;
    void ShowCalibration(bool setup){
        var saved=Preferences.Data.Calibration;
        var current=Convert.ToString(Pick("Mic").SelectedItem);
        Label("SettingsTitle").Text=setup?"Microphone calibration":"Settings";
        Get<StackPanel>("GeneralSettings").Visibility=setup?Visibility.Collapsed:Visibility.Visible;
        Get<StackPanel>("CalibratePanel").Visibility=setup?Visibility.Visible:Visibility.Collapsed;
        Label("TestInput").Text=current;
        Label("TestInput").ToolTip=current;
        Label("CalibrationSummary").Text=saved==null?"Measure and correct recording delay.":saved.Duration+" saved for "+saved.Name;
        Btn("OpenCalibration").Content=saved==null?"Set up":"Review";
        Btn("ClearCalibration").Visibility=saved==null?Visibility.Collapsed:Visibility.Visible;
        if(calibration!=null)return;
        Btn("StartCalibration").Content=saved==null?"Start test":"Test again";
        Label("TestResult").Text=saved==null?"Singlight will line up new vocals with the backing track automatically.":
            saved.Duration+" saved for "+saved.Name+". Applied only to new takes with the same mic and output.";
    }
    void InitCalibration(Popup popup){
        popup.Opened+=delegate{ShowCalibration(false);Btn("DefaultFont").Focus();};
        popup.Closed+=delegate{if(calibration!=null)calibration.Cancel();ShowCalibration(false);};
        Btn("OpenCalibration").Click+=delegate{ShowCalibration(true);Btn("StartCalibration").Focus();};
        Btn("BackSettings").Click+=delegate{ShowCalibration(false);Btn("OpenCalibration").Focus();};
        Btn("ClearCalibration").Click+=delegate{
            if(calibration!=null)return;
            Preferences.Data.Calibration=null;
            bool written=Preferences.Save();ShowCalibration(true);
            Label("TestResult").Text=written?"Delay cleared for future takes.":"Delay cleared for this session only.";
        };
        Btn("StartCalibration").Click+=async delegate{await CalibrateMic();};
    }
    async Task CalibrateMic(){
        if(calibration!=null){calibration.Cancel();return;}
        var status=Label("TestResult");
        if(Locked||maker.Busy||ToolsOpen||analyzing||identifying!=null||rebuilding){
            status.Text="Finish recording or processing audio before starting the test.";return;
        }
        int index=Pick("Mic").SelectedIndex-1;
        if(index< -1){status.Text="Choose an input on the Record tab first.";return;}
        string name=Convert.ToString(Pick("Mic").SelectedItem);
        float volume=(float)(Slide("Monitor").Value/100);
        if(volume<=0){status.Text="Turn up Monitor on the Record tab so the mic can hear the tones.";return;}
        var popup=Get<Popup>("SettingsPopup");
        var bar=Get<ProgressBar>("TestProgress");
        var token=new CancellationTokenSource();
        StopVocalMeter();
        calibration=token;
        try{
            FinishTone.Stop();maker.Stop();
            if(play!=null){position=play.Seconds;StopPlaying();}
            if(stage!=null)stage.StopPreview();
            Btn("StartCalibration").Content="Cancel";
            Btn("BackSettings").IsEnabled=Btn("ClearCalibration").IsEnabled=false;
            Get<Border>("TopBar").IsEnabled=Get<ScrollViewer>("PageScroll").IsEnabled=false;
            bar.Visibility=Visibility.Visible;bar.IsIndeterminate=true;
            Refresh();
            status.Text="Listening for three tones… Stay quiet for a moment.";
            var test=await Task.Run(()=>runTest(index,volume,token.Token));
            token.Token.ThrowIfCancellationRequested();
            if(!popup.IsOpen)return;
            test.Name=name;Preferences.Data.Calibration=test;
            bool written=Preferences.Save();
            ShowCalibration(true);
            status.Text=test.Duration+(written?" saved. ":" measured for this session only. ")+
                "New vocals will move earlier by this amount with the same mic and output.";
        }catch(OperationCanceledException){status.Text="Test cancelled. Your settings are unchanged.";}
        catch(Exception ex){status.Text=ex.Message+(Preferences.Data.Calibration==null?"":" Previous delay kept.");}
        finally{
            calibration=null;token.Dispose();
            bar.IsIndeterminate=false;bar.Visibility=Visibility.Collapsed;
            Get<Border>("TopBar").IsEnabled=Get<ScrollViewer>("PageScroll").IsEnabled=true;
            Btn("BackSettings").IsEnabled=Btn("ClearCalibration").IsEnabled=true;
            Btn("StartCalibration").Content="Test again";
            if(Win.IsVisible){Refresh();if(Have&&dirty&&result!=null)settle.Start();}
        }
    }
 }
}
