using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.IO;

namespace VoiceRoom {
 // Raw session audio is independent of both the mixed result and exports.
 internal sealed class KeptVocal : IDisposable {
    internal float[] Raw;
    internal bool Recorded;
    internal TakeComp.Lane Analysis;
    FileStream cache;
    internal int Length{get{return Raw!=null?Raw.Length:(int)(cache.Length/4);}}
    internal bool Park(){
        if(cache!=null){Raw=null;return true;}
        FileStream temp=null;
        try{
            temp=new FileStream(Path.Combine(Path.GetTempPath(),Path.GetRandomFileName()),
                FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,FileOptions.DeleteOnClose);
            var block=new byte[65536];
            for(int i=0;i<Raw.Length;){
                int n=Math.Min(Raw.Length-i,block.Length/4);
                Buffer.BlockCopy(Raw,i*4,block,0,n*4);
                temp.Write(block,0,n*4);i+=n;
            }
            temp.Flush();cache=temp;temp=null;Raw=null;return true;
        }catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
        finally{if(temp!=null)temp.Dispose();}
    }
    internal float[] Read(int start,int count){
        var samples=new float[count];
        var block=new byte[65536];
        cache.Position=start*4L;
        for(int offset=0;offset<count*4;){
            int n=cache.Read(block,0,Math.Min(block.Length,count*4-offset));
            if(n==0)throw new EndOfStreamException();
            Buffer.BlockCopy(block,0,samples,offset,n);offset+=n;
        }
        return samples;
    }
    internal float[] Load(){return Raw??(Raw=Read(0,Length));}
    public void Dispose(){if(cache!=null)cache.Dispose();cache=null;Raw=null;Analysis=null;}
    internal string File;
    internal int Key,Start,Latency,Correction;
    internal int Origin{get{return Start-Latency+Correction;}}
 }
 internal static class TakeComp {
    const int Rate=48000,Hop=960;
    internal sealed class Selection {internal float[] Samples;internal int Replaced,Checked;}
    internal sealed class Lane {
        internal KeptVocal Take;
        internal double[] Rms,Note,Clip;
        internal double Average;
        internal Lane(KeptVocal take){
            Take=take;var x=take.Raw??take.Read(0,take.Length);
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
        var pool=prior.Where(p=>p.Raw!=current.Raw&&p.Key==current.Key&&String.Equals(p.File,current.File,StringComparison.OrdinalIgnoreCase)).Select(p=>p.Analysis??(p.Analysis=new Lane(p))).ToList();
        var baseline=current.Analysis??(current.Analysis=new Lane(current));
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
                if(from<item.Take.Origin||to>item.Take.Origin+item.Take.Length)continue;
                double quality=item.Score(a,b,guide);
                if(quality>score&&quality>.16){score=quality;best=item;}
            }
            answer.Checked++;
            if(best==baseline)continue;
            double gain=Math.Max(.72,Math.Min(1.38,baseline.Average/best.Average));
            int fade=Math.Min(1680,(to-from)/4);
            int offset=from-best.Take.Origin;
            var samples=best.Take.Raw;
            if(samples==null){samples=best.Take.Read(offset,to-from);offset=0;}
            for(int t=from;t<to;t++){
                int j=t-current.Origin;
                double u=Math.Min(1,Math.Min(t-from,to-1-t)/(double)fade);
                u=u*u*(3-2*u);
                double sample=samples[offset+t-from]*gain;
                answer.Samples[j]=(float)(current.Raw[j]*(1-u)+Math.Max(-1,Math.Min(1,sample))*u);
            }
            answer.Replaced++;
        }
        return answer;
    }
 }
 internal partial class Studio {
    const long SessionSamples=64000000L;
    readonly List<KeptVocal> keeps=new List<KeptVocal>();
    KeptVocal activeTake;
    float[] composite;
    float[] RenderInput{get{return composite??source;}}
    string TakeSong {
        get {
            if(!HasTrack)return "";
            if(recordParts!=null)return "live:"+recordParts.File;
            return songProject!=null?"project:"+songProject.PathFor("Song.singlight"):"track:"+backingPath;
        }
    }
    IEnumerable<KeptVocal> AvailableTakes(){
        string file=TakeSong;int key=HasTrack?sessionKey:0;
        return keeps.Where(t=>String.Equals(t.File,file,StringComparison.OrdinalIgnoreCase)&&t.Key==key);
    }
    void RememberTake(KeptVocal restored,bool recorded){
        activeTake=restored;
        if(restored!=null)return;
        activeTake=new KeptVocal{Raw=source,File=TakeSong,Key=HasTrack?sessionKey:0,
            Start=takeStart,Latency=takeDelay,Recorded=recorded};
        keeps.Add(activeTake);
    }
    void EndTakeSession(){
        foreach(var take in keeps)take.Dispose();
        keeps.Clear();activeTake=null;composite=null;source=null;result=null;
    }
    // Keep the latest take hot. Older audio above the RAM budget moves to
    // private delete-on-close handles, never into the project or export folder.
    static void LimitTakeMemory(KeptVocal[] takes,KeptVocal current,long budget){
        long used=takes.Sum(t=>t.Raw==null?0L:t.Raw.Length);
        foreach(var take in takes){
            if(used<=budget)break;
            if(take==current||take.Raw==null)continue;
            int size=take.Length;
            if(take.Park())used-=size;
        }
    }
    void RefreshComp(bool idle){
        var button=Btn("Comp");
        int count=AvailableTakes().Count();
        button.Visibility=!Recording&&(composite!=null||count>1||count==1&&(!Have||!AvailableTakes().Contains(activeTake)))?Visibility.Visible:Visibility.Collapsed;
        button.IsEnabled=idle;
        button.Content="Takes ("+count+") ▾";
        button.ToolTip="Restore a take or change the best mix. Only exported files are kept after closing.";
    }
    bool CanCompare(){
        return recordParts!=null&&Have&&activeTake!=null&&activeTake.Recorded&&
            AvailableTakes().Contains(activeTake)&&AvailableTakes().Any(t=>t!=activeTake&&t.Recorded);
    }
    void InitComp(){
        Win.Closed+=delegate{EndTakeSession();};
        var b=Btn("Comp");
        b.Click+=delegate{OpenTakes(b);};
        b.PreviewMouseRightButtonUp+=(s,e)=>{OpenTakes(b);e.Handled=true;};
    }
    void OpenTakes(Button button){
        if(Locked)return;
        var menu=new ContextMenu();
        if(composite!=null||CanCompare()){
            var best=new MenuItem{Header=composite!=null?"Undo best takes":"Build best take"};
            best.Click+=async delegate{await CombineTakes();};
            menu.Items.Add(best);menu.Items.Add(new Separator());
        }
        var choices=AvailableTakes().ToList();
        for(int i=choices.Count-1;i>=0;i--){
            var item=choices[i];
            var restore=new MenuItem{Header="Take "+(i+1)+"   ·   "+Time(item.Length/48000.0),
                IsChecked=item==activeTake&&composite==null,IsEnabled=item!=activeTake||composite!=null};
            restore.Click+=async delegate{await RestoreLane(item);};
            menu.Items.Add(restore);
        }
        if(menu.Items.Count==0)return;
        menu.PlacementTarget=button;menu.IsOpen=true;
    }
    async Task RestoreLane(KeptVocal take){
        if(Locked||!AvailableTakes().Contains(take))return;
        Working("Restoring");
        try{
            var all=keeps.ToArray();
            var raw=await Task.Run(()=>{
                var samples=take.Load();
                LimitTakeMemory(all,take,SessionSamples);
                return samples;
            });
            Adopt(raw,take.Latency,take.Start,take);
            takeShift=(int)Math.Round(take.Correction/48.0);
            await Render();Say("Restored this take. Save a version to keep it after closing.");
        }catch(Exception ex){Recover(ex);}finally{busy=false;Refresh();}
    }
    async Task PrepareTake(){
        var latest=activeTake;var all=keeps.ToArray();
        await Task.Run(()=>LimitTakeMemory(all,latest,SessionSamples));
        await Render();
        if(CanCompare())await CombineTakes(true);
    }
    async Task CombineTakes(bool automatic=false){
        if((!automatic&&Locked)||!Have)return;
        if(composite==null&&!CanCompare())return;
        var previous=composite;var before=result;
        try{
            string message="Using this take alone.";
            if(previous==null){
                var raw=activeTake;var arrangement=recordParts.Score.Copy();var melody=guide;
                var choices=AvailableTakes().Where(t=>t!=raw&&t.Recorded).ToArray();
                Working("Comparing");Say("Comparing pitch, phrase coverage and clipping in your parts…");
                var picked=await Task.Run(()=>TakeComp.Combine(raw,choices,arrangement,melody));
                if(picked.Replaced==0){
                    if(!automatic)Say(picked.Checked>0?"This take already has the strongest phrases.":"No complete Me phrases to compare in this recording.");
                    return;
                }
                composite=picked.Samples;
                message="Best takes used "+picked.Replaced+" of "+picked.Checked+" phrases from earlier takes. Original plays this take alone.";
            }else composite=null;
            result=null;dirty=true;await Render();Say(message);
        }catch(Exception ex){
            composite=previous;result=before;
            if(automatic)Say("Using this take alone. Could not compare earlier takes. "+ex.Message);
            else Recover(ex);
        }finally{if(!automatic){busy=false;Refresh();}}
    }
 }
}
