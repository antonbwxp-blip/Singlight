using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VoiceRoom {
 // A take retained explicitly in this process. No files and no project writes.
 internal sealed class KeptVocal {
    internal float[] Raw;
    internal string File;
    internal int Key,Start,Latency,Correction;
    internal int Origin{get{return Start-Latency+Correction;}}
 }
 internal static class TakeComp {
    const int Rate=48000,Hop=960;
    internal sealed class Selection {internal float[] Samples;internal int Replaced,Checked;}
    sealed class Lane {
        internal KeptVocal Take;
        internal double[] Rms,Note,Clip;
        internal double Average;
        internal Lane(KeptVocal take){
            Take=take;var x=take.Raw;
            int n=x.Length/Hop;
            Rms=new double[n];Note=new double[n];Clip=new double[n];
            var down=new float[x.Length/6];
            for(int j=0;j<down.Length;j++){
                double sum=0;
                for(int z=0;z<6;z++)sum+=x[j*6+z];
                down[j]=(float)(sum/6);
            }
            double[] corr=new double[114];
            for(int j=0;j<n;j++){
                double p=0;
                for(int i=j*Hop;i<(j+1)*Hop;i++){
                    double v=x[i];p+=v*v;if(Math.Abs(v)>.995)Clip[j]++;
                }
                Rms[j]=Math.Sqrt(p/Hop);
                if(Rms[j]<.002)continue;
                double hz=Pitch.Detect(down,j*160+80,corr);
                if(hz>0)Note[j]=69+12*Math.Log(hz/440,2);
            }
            var loud=Rms.Where(p=>p>.003).OrderBy(p=>p).ToArray();
            Average=loud.Length==0?.02:loud[loud.Length*2/3];
        }
        internal double Score(int first,int end,byte[] guide){
            double total=0,penalty=0;
            int count=0,active=0;
            for(int t=first;t<end;t+=Hop){
                int i=(t-Take.Origin)/Hop;
                if(t<Take.Origin||i>=Rms.Length)return -10;
                count++;
                bool expected=t>=0&&guide!=null&&t/Hop<guide.Length&&guide[t/Hop]>0;
                if(Rms[i]<Math.Max(.002,Average*.09)){
                    if(expected)penalty+=.7;
                    continue;
                }
                active++;
                total+=.48;
                if(Note[i]!=0){
                    total+=.28;
                    if(expected){
                        double d=Note[i]-(28+guide[t/Hop]*.25);
                        d-=12*Math.Round(d/12);
                        total+=.64*Math.Max(-.65,1-Math.Abs(d)*.74);
                    }
                }else if(expected)penalty+=.13;
                penalty+=Math.Min(1.3,Clip[i]*.09);
                if(Rms[i]>Average*3)penalty+=.08;
            }
            return active<Math.Max(3,count/6)?-5:(total-penalty)/Math.Max(1,count);
        }
    }
    internal static Selection Combine(KeptVocal current,IEnumerable<KeptVocal> prior,Arrangement arrangement,byte[] guide){
        var pool=prior.Where(p=>p.Raw!=current.Raw&&p.Key==current.Key&&String.Equals(p.File,current.File,StringComparison.OrdinalIgnoreCase)).Select(p=>new Lane(p)).ToList();
        var baseline=new Lane(current);
        var answer=new Selection{Samples=(float[])current.Raw.Clone()};
        var words=arrangement.Words;
        for(int i=0;i<words.Length;){
            int first=i++;
            if(Arrangement.RoleFor(words[first].Role)!=PartRole.Me)continue;
            // Never cut an uninterrupted word. Prefer silence or a line boundary.
            while(i<words.Length&&Arrangement.RoleFor(words[i].Role)==PartRole.Me&&
                  words[i].Start-words[i-1].End<.33&&(!arrangement.StartsLine(i)||words[i].Start-words[i-1].End<.085))i++;
            int a=(int)Math.Round(words[first].Start*Rate),b=(int)Math.Round(words[i-1].End*Rate);
            if(b-a<Hop*6||a<current.Origin||b>current.Origin+current.Raw.Length)continue;
            int left=first==0?a-4800:(int)Math.Round(words[first-1].End*Rate);
            int right=i==words.Length?b+4800:(int)Math.Round(words[i].Start*Rate);
            int from=Math.Max(current.Origin,a-Math.Min(4800,Math.Max(0,(a-left)/2)));
            int to=Math.Min(current.Origin+current.Raw.Length,b+Math.Min(4800,Math.Max(0,(right-b)/2)));
            var best=baseline;double score=baseline.Score(a,b,guide)+.085;
            foreach(var item in pool){
                if(from<item.Take.Origin||to>item.Take.Origin+item.Take.Raw.Length)continue;
                double quality=item.Score(a,b,guide);
                if(quality>score&&quality>.16){score=quality;best=item;}
            }
            answer.Checked++;
            if(best==baseline)continue;
            double gain=Math.Max(.72,Math.Min(1.38,baseline.Average/best.Average));
            int fade=Math.Min(1680,(to-from)/4);
            for(int t=from;t<to;t++){
                int j=t-current.Origin;
                double u=Math.Min(1,Math.Min(t-from,to-1-t)/(double)fade);
                u=u*u*(3-2*u);
                double sample=best.Take.Raw[t-best.Take.Origin]*gain;
                answer.Samples[j]=(float)(current.Raw[j]*(1-u)+Math.Max(-1,Math.Min(1,sample))*u);
            }
            answer.Replaced++;
        }
        return answer;
    }
 }
 internal partial class Studio {
    readonly List<KeptVocal> keeps=new List<KeptVocal>();
    float[] composite;
    float[] RenderInput{get{return composite??source;}}
    KeptVocal CurrentLane(){
        int correction=takeShift.HasValue?48*takeShift.Value:result==null?0:result.AutoShift;
        return new KeptVocal{Raw=source,File=recordParts.File,Key=sessionKey,Start=takeStart,Latency=takeDelay,Correction=correction};
    }
    IEnumerable<KeptVocal> AvailableTakes(){
        return keeps.Where(t=>recordParts!=null&&String.Equals(t.File,recordParts.File,StringComparison.OrdinalIgnoreCase)&&t.Key==sessionKey);
    }
    bool CurrentKept{get{return Have&&composite==null&&AvailableTakes().Any(t=>t.Raw==source);}}
    void RefreshComp(bool idle){
        var button=Btn("Comp");
        int count=AvailableTakes().Count();
        button.Visibility=recordParts!=null&&(Have||count>0)&&!Recording?Visibility.Visible:Visibility.Collapsed;
        button.IsEnabled=idle;
        button.Content=composite!=null?"Undo best":!Have?"Restore take":count==0?"Keep take":
            CurrentKept&&count==1?"Kept ✓":"Best takes";
        button.ToolTip=composite!=null?"Return Mastered and Mix to this take alone. Original is always untouched.":
            !Have?"Restore your most recent kept take. Right-click to choose another.":
            count==0?"Keep this recording in memory until you close Singlight. Record another, then choose Best takes.":
            "Compare your phrases in this song and key. Shift-click to keep another take. Right-click to restore a kept take. Kept takes last until you close Singlight.";
    }
    void KeepCurrent(){
        if(CurrentKept){Say("This take is in memory. Press New take to record another.");return;}
        if(keeps.Count>=8||keeps.Sum(t=>(long)t.Raw.Length)+source.Length>64000000L){
            Say("Take memory is full. Right-click Best takes to manage kept recordings.");return;
        }
        keeps.Add(CurrentLane());Refresh();
        Say("Kept in memory until you close Singlight. Press New take, then Best takes to compare.");
    }
    void InitComp(){
        var b=Btn("Comp");
        b.Click+=delegate{CombineTakes();};
        b.PreviewMouseRightButtonUp+=(s,e)=>{
            if(Locked||!AvailableTakes().Any())return;
            var menu=new ContextMenu();
            foreach(var item in AvailableTakes()){
                var copy=item;
                string title="take "+(1+keeps.IndexOf(copy))+"   ·   "+Time(copy.Raw.Length/48000.0);
                var restore=new MenuItem{Header="Restore "+title,IsEnabled=source!=item.Raw||composite!=null};
                restore.Click+=delegate{RestoreLane(copy);};menu.Items.Add(restore);
                var forget=new MenuItem{Header="Forget "+title};
                forget.Click+=delegate{
                    if(copy.Raw!=source&&MessageBox.Show(Win,"Remove this kept take from memory? Files already saved will stay on disk.","Singlight Studio",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                    keeps.Remove(copy);Refresh();
                };
                menu.Items.Add(forget);
            }
            menu.PlacementTarget=b;menu.IsOpen=true;e.Handled=true;
        };
    }
    async void RestoreLane(KeptVocal take){
        if(Locked||!AvailableTakes().Contains(take)||!CurrentKept&&!MayReplace())return;
        CancelUpdate();StopPlaying();Adopt(take.Raw,take.Latency,take.Start);
        takeShift=(int)Math.Round(take.Correction/48.0);
        try{await Render();Say("Restored the kept recording. Your saved files are unchanged.");}
        catch(Exception ex){Recover(ex);}finally{busy=false;Refresh();}
    }
    async void CombineTakes(){
        if(Locked||recordParts==null)return;
        var choices=AvailableTakes().ToList();
        if(!Have){if(choices.Count>0)RestoreLane(choices.Last());return;}
        if(composite==null&&(choices.All(t=>t.Raw==source)||(Keyboard.Modifiers&ModifierKeys.Shift)!=0)){
            KeepCurrent();return;
        }
        StopPlaying();StopTrackPreview(true);CancelUpdate();
        var previous=composite;var before=result;
        try{
            string message="Using this take alone.";
            if(previous==null){
                var raw=CurrentLane();var arrangement=recordParts.Score.Copy();var melody=guide;
                Working("Comparing");Say("Comparing pitch, phrase coverage and clipping in your parts…");
                var picked=await Task.Run(()=>TakeComp.Combine(raw,choices,arrangement,melody));
                if(picked.Replaced==0){
                    Say(picked.Checked>0?"Kept this take. No earlier phrase scored clearly better.":"No complete Me phrases to compare in this recording.");return;
                }
                composite=picked.Samples;
                message="Best takes used "+picked.Replaced+" of "+picked.Checked+" phrases from earlier takes. Original still plays your latest take.";
            }else composite=null;
            result=null;dirty=true;await Render();Say(message);
        }catch(Exception ex){composite=previous;result=before;dirty=true;Recover(ex);}
        finally{busy=false;Refresh();}
    }
 }
}
