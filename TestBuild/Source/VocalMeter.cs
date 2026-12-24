using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace VoiceRoom {
 // The audio thread only averages samples and keeps the newest 44 ms.
 // The UI reads one snapshot per tick, never the recorded take buffer.
 internal sealed class PitchWindow {
    const int Size=352;
    readonly float[] ring=new float[Size],samples=new float[Size];
    readonly double[] corr=new double[114];
    int next,filled,phase,sum,count;
    double end,last;
    internal void Write(byte[] pcm,int bytes,int rate,int start){
        lock(ring){
            for(int i=0;i+1<bytes;i+=2){
                sum+=(short)(pcm[i]|pcm[i+1]<<8);count++;
                phase+=8000;
                if(phase<rate)continue;
                phase-=rate;
                ring[next]=sum/(32768f*count);sum=count=0;
                if(++next==Size)next=0;
                if(filled<Size)filled++;
            }
            end=(start+bytes/2)/(double)rate;
        }
    }
    double Detect(){
        double mean=0;
        for(int i=0;i<Size;i++)mean+=samples[i];
        mean/=Size;
        for(int i=0;i<Size;i++)samples[i]-=(float)mean;
        return Pitch.Detect(samples,Size/2,corr,true);
    }
    // Read the isolated singer when the saved guide has no note at this time.
    double StemNote(PartAudio source,int key,double at){
        if(source==null||source.Lead==null)return 0;
        int pos=((int)(at*Audio.Rate)-Size*3)*2;
        if(pos<0||pos+Size*12>source.Lead.Length)return 0;
        for(int i=0;i<Size;i++){
            double total=0;
            for(int j=0;j<12;j++,pos++)total+=source.Lead[pos];
            samples[i]=(float)(total/12);
        }
        double hz=Detect();
        return hz>0?69+12*Math.Log(hz/440,2)+key:0;
    }
    internal static double Target(byte[] guide,double at){
        if(guide==null||at<0)return 0;
        int i=(int)Math.Round(at*50);
        if(i>=guide.Length||guide[i]==0)return 0;
        // Smooth small guide fluctuations without averaging across note changes.
        int total=guide[i],n=1;
        for(int j=i-1;j<=i+1;j+=2){
            if(j<0||j>=guide.Length||guide[j]==0||Math.Abs(guide[i]-guide[j])>3)continue;
            total+=guide[j];n++;
        }
        return 28+total/(4.0*n);
    }
    // Only bridge a brief dropout between matching notes. Never carry
    // the last pitch across an open-ended rest or into a new phrase.
    internal static double Bridge(byte[] guide,double at){
        if(guide==null||at<0)return 0;
        int i=(int)Math.Round(at*50);
        if(i>=guide.Length)return 0;
        int a=i,b=i;
        while(a>=0&&i-a<6&&guide[a]==0)a--;
        while(b<guide.Length&&b-i<6&&guide[b]==0)b++;
        if(a<0||b>=guide.Length||b<=a||b-a>7||guide[a]==0||guide[b]==0||Math.Abs(guide[b]-guide[a])>3)return 0;
        return 28+(guide[a]+(guide[b]-guide[a])*(i-a)/(double)(b-a))*.25;
    }
    internal static double Error(double hz,double target){
        if(hz<=0||target<=0)return double.NaN;
        double diff=69+12*Math.Log(hz/440,2)-target;
        // Allow singing the same melody an octave up or down.
        return 100*(diff-12*Math.Round(diff/12));
    }
    internal bool Read(double origin,byte[] guide,PartAudio stem,int key,out double cents){
        cents=double.NaN;
        lock(ring){
            if(filled<Size||end==last)return false;
            last=end;
            Array.Copy(ring,next,samples,0,Size-next);
            Array.Copy(ring,0,samples,Size-next,next);
        }
        double at=origin+last-Size/16000.0;
        cents=Compare(at,guide,stem,key);
        return true;
    }
    double Compare(double at,byte[] guide,PartAudio stem,int key){
        if(at<0)return double.NaN;
        double hz=Detect();
        if(hz>0){
            double target=Target(guide,at);
            if(target==0)target=StemNote(stem,key,at);
            if(target==0)target=Bridge(guide,at);
            return Error(hz,target);
        }
        return double.NaN;
    }
    // Read the dry take on the same song clock as the lyrics. Shift includes
    // the punch-in origin, latency compensation and final timing adjustment.
    internal double Review(float[] take,Result mix,double at,byte[] guide,PartAudio stem,int key){
        if(take==null||mix==null)return double.NaN;
        int pos=(int)Math.Round(at*Audio.Rate)-mix.Shift-Size*3;
        if(pos<0||pos<mix.From||pos+Size*6>Math.Min(take.Length,mix.To))return double.NaN;
        for(int i=0;i<Size;i++){
            double sum=0;
            for(int j=0;j<6;j++)sum+=take[pos++];
            samples[i]=(float)(sum/6);
        }
        return Compare(at,guide,stem,key);
    }
 }

 // Passive overlay. Animate only the pointer, independent of the microphone callbacks.
 internal sealed class VocalMeter:FrameworkElement {
    static SolidColorBrush Ink(byte alpha,byte r,byte g,byte b){
        return PaletteItem.Solid(Color.FromArgb(alpha,r,g,b));
    }
    static Pen Stroke(Brush ink,double thickness){
        var pen=new Pen(ink,thickness){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
        pen.Freeze();return pen;
    }
    bool light,live;
    Color accent,second,coral;
    static SolidColorBrush MeterInk(Color color,bool paper){
        // Preserve the theme hue while keeping the dot readable over the stage.
        double luma=(.2126*color.R+.7152*color.G+.0722*color.B)/255;
        double k=paper&&luma>.39?.39/luma:!paper&&luma<.68?.32/(1-luma):1;
        double baseInk=paper?0:255*(1-k);
        return Ink(255,(byte)(baseInk+k*color.R),(byte)(baseInk+k*color.G),(byte)(baseInk+k*color.B));
    }
    internal double PlaceAtEdge(double width){
        double inset=Math.Max(16,Math.Min(40,Math.Round(width*.034)));
        Margin=new Thickness(inset,0,inset,0);
        return inset+Width+4;
    }
    double value,target,velocity;
    bool voiced;
    readonly PitchTrend trend=new PitchTrend();
    long lastFrame;
    bool moving;
    Brush surface;
    Pen ticks,rail,center;
    readonly Pen[] deviation=new Pen[3];
    readonly Brush[] halo=new Brush[3];
    internal VocalMeter(){
        Visibility=Visibility.Collapsed;IsHitTestVisible=false;Width=36;
        Margin=new Thickness(6,0,6,0);
        IsVisibleChanged+=delegate{if(!IsVisible)SetReading(double.NaN);};
        System.Windows.Automation.AutomationProperties.SetName(this,"Vocal pitch relative to the song");
    }
    internal void Configure(bool enabled,bool left,bool paper,bool liveControls){
        Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
        if(!enabled){SetReading(double.NaN);return;}
        HorizontalAlignment=left?HorizontalAlignment.Left:HorizontalAlignment.Right;
        Color a=StudioColors.Snapshot("Accent").Color,b=StudioColors.Snapshot("Second").Color,cue=StudioColors.Snapshot("Coral").Color;
        if(surface!=null&&light==paper&&live==liveControls&&accent==a&&second==b&&coral==cue)return;
        accent=a;second=b;coral=cue;
        light=paper;live=liveControls;
        surface=paper?Ink(200,255,255,255):Ink(138,12,12,12);
        rail=Stroke(paper?Ink(70,45,45,45):Ink(77,234,234,234),2);
        ticks=Stroke(paper?Ink(94,45,45,45):Ink(110,234,234,234),1);
        var colors=new[]{MeterInk(second,paper),MeterInk(accent,paper),MeterInk(coral,paper)};
        for(int i=0;i<3;i++){
            deviation[i]=Stroke(colors[i],2.5);
            var c=colors[i].Color;halo[i]=Ink(48,c.R,c.G,c.B);
        }
        center=Stroke(colors[1],1.7);
        InvalidateVisual();
    }
    void StopMotion(){
        if(moving)CompositionTarget.Rendering-=MovePointer;
        moving=false;velocity=0;
    }
    // Acquire a stable note in two input buffers. Keep a longer history
    // for rejecting large pitch jumps and brief consonants.
    internal sealed class PitchTrend {
        readonly double[] recent=new double[5],ordered=new double[5];
        int count,index,missed;
        double held=double.NaN;
        internal void Clear(){count=index=missed=0;held=double.NaN;}
        internal double Add(double cents){
            if(double.IsNaN(cents)){
                if(++missed>=6)Clear();
                return held;
            }
            missed=0;
            recent[index]=cents;
            index=(index+1)%5;count=Math.Min(count+1,5);
            if(count==2&&Math.Abs(recent[0]-recent[1])<=40)
                held=(recent[0]+recent[1])*.5;
            if(count<3)return held;
            Array.Copy(recent,ordered,count);
            Array.Sort(ordered,0,count);
            double next=0;
            for(int i=1;i<count-1;i++)next+=ordered[i];
            next/=count-2;
            if(double.IsNaN(held)){
                if(ordered[count-1]-ordered[0]>80&&count<5)return held;
                if(ordered[count-2]-ordered[1]>90){
                    // A noisy attack must not lock out a new stable pair.
                    double prior=recent[(index+3)%5];
                    if(Math.Abs(prior-cents)>40)return held;
                    next=(prior+cents)*.5;
                }
            }else{
                if(Math.Abs(next-held)>45){
                    int sign=Math.Sign(next-held);
                    for(int i=1;i<=3;i++)
                        if((recent[(index+5-i)%5]-held)*sign<30)return held;
                    next=ordered[count/2];
                }
                // Follow local movement immediately, but never feed an
                // isolated pitch spike into the animation.
                if(Math.Abs(cents-held)<=45)next=.25*next+.75*cents;
                if(Math.Abs(next-held)<.4&&next!=0)return held;
            }
            held=next;
            return held;
        }
    }
    internal void Sample(double cents){
        // During brief consonants keep the last good reading. On a longer
        // rest glide back to neutral with an open circle, never a blank rail.
        MoveTo(trend.Add(cents),true);
    }
    internal void SetReading(double cents){
        trend.Clear();
        MoveTo(cents,false);
    }
    // The octave-adjusted detector spans +/-600 cents. Keep the central
    // 25 cents at full sensitivity and ease the rest into 90% of the rail.
    // Map after filtering, before animation, to preserve the pointer speed limit.
    internal static double DisplayOffset(double cents){
        double excess=Math.Abs(cents)-25;
        if(excess<=0)return cents;
        return Math.Sign(cents)*(25+excess/(2+excess/335));
    }
    void MoveTo(double cents,bool animate){
        bool signal=!double.IsNaN(cents);
        if(voiced!=signal){voiced=signal;InvalidateVisual();}
        target=signal?DisplayOffset(cents):0;
        if(!animate||!IsVisible){
            StopMotion();
            if(value!=target){value=target;InvalidateVisual();}
            return;
        }
        if(Math.Abs(target-value)<.25){StopMotion();return;}
        if(moving)return;
        lastFrame=Stopwatch.GetTimestamp();
        moving=true;
        CompositionTarget.Rendering+=MovePointer;
    }
    // Critically damped motion with a speed limit for large note changes.
    // Preserve velocity between samples so the motion flows through small changes.
    internal static double Advance(double current,double goal,ref double speed,double dt){
        const double maxSpeed=275;
        double rate=Math.Abs(current)<=25&&Math.Abs(goal)<=25?25:11;
        // Bound a delayed frame as well, so a UI stall cannot cause a jump.
        dt=Math.Min(.032,dt);
        // Limit the pull of a distant target before integrating. Even a
        // full-scale reversal must slow down before changing direction.
        double reach=2*maxSpeed/rate;
        double delta=Math.Max(-reach,Math.Min(reach,current-goal));
        double change=(speed+rate*delta)*dt,decay=Math.Exp(-rate*dt);
        speed=(speed-rate*change)*decay;
        double remaining=(delta+change)*decay;
        double step=Math.Max(-maxSpeed*dt,Math.Min(maxSpeed*dt,remaining-delta));
        double next=current+step;
        if(Math.Abs(goal-next)<.25||(current-goal)*(next-goal)<=0){speed=0;return goal;}
        return next;
    }
    void MovePointer(object sender,EventArgs e){
        if(!moving)return;
        long now=Stopwatch.GetTimestamp();
        double dt=(now-lastFrame)/(double)Stopwatch.Frequency;
        lastFrame=now;
        value=Advance(value,target,ref velocity,dt);
        if(value==target)StopMotion();
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc){
        double h=ActualHeight;
        if(h<62||surface==null)return;
        // Keep the center at half height. Allow for the Live lyrics toolbar
        // on both edges so switching sides never shifts the pitch target.
        double inset=live?52:5;
        double room=Math.Max(h-2*inset,Math.Min(62,h-inset-5));
        double height=Math.Min(room,Math.Min(550,Math.Max(176,h*.76)));
        if(height<62)return;
        double mid=Math.Max(h*.5,inset+height*.5),x=ActualWidth*.5;
        double span=height*.5-14;
        dc.DrawRoundedRectangle(surface,null,new Rect(x-17,mid-height*.5,34,height),16,16);
        dc.DrawLine(rail,new Point(x,mid-span),new Point(x,mid+span));
        for(int j=-4;j<=4;j++){
            if(j==0)continue;
            double y=mid+j*span*.25,len=j%2==0?4:2;
            dc.DrawLine(ticks,new Point(x-len,y),new Point(x+len,y));
        }
        dc.DrawRoundedRectangle(halo[1],null,new Rect(x-9,mid-span*.125,18,span*.25),4,4);
        dc.DrawLine(center,new Point(x-8,mid),new Point(x+8,mid));
        int state=!voiced?1:value>25?2:value< -25?0:1;
        var point=new Point(x,mid-span*Math.Max(-1,Math.Min(1,value/200)));
        if(voiced)dc.DrawLine(deviation[state],new Point(x,mid),point);
        dc.DrawEllipse(halo[state],null,point,9,9);
        dc.DrawEllipse(light?Brushes.White:Brushes.Black,deviation[state],point,4.8,4.8);
        if(voiced)dc.DrawEllipse(deviation[state].Brush,null,point,2.6,2.6);
    }
 }

 internal partial class Studio {
    Device previewMic,meterOutput,meterInput;
    VocalMeter activeMeter;
    PitchWindow reviewWindow;
    float[] reviewTake;
    int meterDevice;
    double meterOrigin;
    void StopVocalMeter(){
        if(meterInput!=null)meterInput.PitchInput=null;
        if(previewMic!=null)previewMic.Dispose();
        if(activeMeter!=null)activeMeter.SetReading(double.NaN);
        meterInput=previewMic=meterOutput=null;activeMeter=null;
        reviewTake=null;reviewWindow=null;
    }
    void TickVocalMeter(){
        var display=OnRecord&&recordDisplay!=null?recordDisplay.Meter:null;
        bool review=!Recording&&trackPreview==null&&play!=null&&selected==2&&result!=null;
        var output=Recording||review?play:trackPreview;
        if(!Preferences.Data.ShowVocalMeter||display==null||!display.IsVisible||output==null||
           output.Ended||calibration!=null||ToolsOpen||Win.WindowState==WindowState.Minimized){
            if(meterOutput!=null)StopVocalMeter();
            return;
        }
        var stem=recordParts==null?null:recordParts.Audio;
        var melody=guide;
        if(melody!=null&&melody.Length==0)melody=null;
        int id=review?-2:Pick("Mic").SelectedIndex-1;
        if(meterOutput!=output||meterDevice!=id||activeMeter!=display){
            StopVocalMeter();
            meterOutput=output;meterDevice=id;activeMeter=display;
            if(melody==null&&(stem==null||stem.Lead==null)){
                if(!Recording)MeterWarning("This song has no melody guide or isolated vocal.");
                return;
            }
            if(review){
                reviewTake=RenderInput;
                reviewWindow=new PitchWindow();
            }else if(Recording){
                meterInput=rec;
                meterOrigin=(recordingStart-recordingDelay)/(double)Audio.Rate;
                rec.PitchInput=new PitchWindow();
            }else{
                // Preview owns a short rolling window only. Never open a second
                // input during recording or change the Windows microphone gain.
                try{
#if PARTCHECK || PREVIEW
                    previewMic=Device.Simulate();
#else
                    previewMic=Device.Record(id,false,true);
#endif
                    var saved=Preferences.Data.Calibration;
                    int delay=saved!=null&&saved.Matches(previewMic.EndpointId,output.EndpointId,previewMic.SampleRate)?saved.Frames:0;
                    previewMic.PitchInput=new PitchWindow();
                    meterOrigin=output.Seconds-delay/(double)Audio.Rate;
#if !PARTCHECK && !PREVIEW
                    previewMic.Start();
#endif
                    meterInput=previewMic;
                }catch(Exception ex){
                    if(previewMic!=null){previewMic.Dispose();previewMic=null;}
                    MeterWarning(ex.Message);
                }
            }
        }
        if(review){
            if(reviewWindow!=null)
                activeMeter.Sample(reviewWindow.Review(reviewTake,result,VideoPosition(output.Seconds),melody,stem,sessionKey));
            return;
        }
        if(meterInput==null)return;
        if(previewMic!=null&&previewMic.Ended){
            MeterWarning(previewMic.Error??"Microphone stopped.");
            previewMic.Dispose();previewMic=meterInput=null;activeMeter.SetReading(double.NaN);
            return;
        }
        double cents;
        if(meterInput.PitchInput.Read(meterOrigin,melody,stem,sessionKey,out cents))
            activeMeter.Sample(cents);
    }
    void MeterWarning(string error){Say("Vocal meter unavailable. "+error);}
 }
}
