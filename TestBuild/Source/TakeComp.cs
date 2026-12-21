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
    internal int Key,Start,Latency,Correction,Number;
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
    // Comparing may find that this take already wins every phrase.
    bool bestUnchanged;
    bool BestActive{get{return composite!=null||bestUnchanged;}}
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
        activeTake.Number=AvailableTakes().Select(t=>t.Number).DefaultIfEmpty(0).Max()+1;keeps.Add(activeTake);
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
    KeptVocal[] shownTakes=new KeptVocal[0];
    KeptVocal highlighted;
    TextBlock playingMark;
    void RefreshComp(bool idle){
        var button=Get<CheckBox>("BestTake");
        button.Visibility=!Recording&&(composite!=null||CanCompare())?Visibility.Visible:Visibility.Collapsed;
        if(idle)button.IsChecked=BestActive;
        button.IsEnabled=idle&&!ToolsOpen;
        var rows=Get<StackPanel>("TakeRows");
        var items=AvailableTakes().Reverse().ToArray();
        var current=composite==null?activeTake:null;
        rows.IsEnabled=idle&&!ToolsOpen;
        Btn("ClearTakes").IsEnabled=rows.IsEnabled&&items.Length>0;
        Label("TakeHeader").Text=items.Length==0?"Takes":"Takes ("+items.Length+")";
        Label("NoTakes").Visibility=items.Length==0?Visibility.Visible:Visibility.Collapsed;
        if(highlighted!=current||!items.SequenceEqual(shownTakes)){
            rows.Children.Clear();playingMark=null;highlighted=current;shownTakes=items;
            foreach(var item in items)rows.Children.Add(TakeRow(item,item==current));
        }
        if(playingMark!=null)playingMark.Text=play!=null&&!Recording?"Ⅱ":"▶";
    }
    bool CanCompare(){
        return recordParts!=null&&Have&&activeTake!=null&&activeTake.Recorded&&
            AvailableTakes().Contains(activeTake)&&AvailableTakes().Any(t=>t!=activeTake&&t.Recorded);
    }
    void InitComp(){
        Win.Closed+=delegate{EndTakeSession();};
        var best=Get<CheckBox>("BestTake");
        best.Click+=async delegate{
            if(ToolsOpen||Locked){best.IsChecked=BestActive;return;}
            bool use=best.IsChecked==true;
            if(!use&&bestUnchanged){bestUnchanged=false;Say("Using this take alone.");}
            else if(use!=BestActive)await CombineTakes();
            Preferences.Data.DisableAutoBestTake=!BestActive;
            Preferences.Save();
            best.IsChecked=BestActive;
        };
        Btn("ClearTakes").Click+=delegate{ConfirmRemoval(null);};
    }
    DockPanel TakeRow(KeptVocal item,bool current){
        var row=new DockPanel{Margin=new Thickness(0,0,0,4)};
        string name=(item.Recorded?"Take ":"Import ")+item.Number;
        var trash=new Button{Width=29,Height=32,Padding=new Thickness(0),Margin=new Thickness(5,0,0,0),
            FontFamily=new System.Windows.Media.FontFamily("Segoe MDL2 Assets"),FontSize=15,Content="\uE74D",
            ToolTip="Remove "+name+" from this session"};
        trash.SetResourceReference(Control.BackgroundProperty,"SlDangerWash");
        trash.SetResourceReference(Control.ForegroundProperty,"SlDanger");
        System.Windows.Automation.AutomationProperties.SetName(trash,"Remove "+name);
        trash.Click+=delegate{ConfirmRemoval(item);};
        DockPanel.SetDock(trash,Dock.Right);row.Children.Add(trash);
        var content=new DockPanel();
        var mark=new TextBlock{Text="▶",Width=21,FontSize=12,VerticalAlignment=VerticalAlignment.Center};
        mark.SetResourceReference(TextBlock.ForegroundProperty,current?"SlAccent":"SlSecond");
        if(current)playingMark=mark;
        content.Children.Add(mark);
        var time=new TextBlock{Text=Time(item.Length/48000.0),FontSize=12,VerticalAlignment=VerticalAlignment.Center};
        DockPanel.SetDock(time,Dock.Right);content.Children.Add(time);
        content.Children.Add(new TextBlock{Text=name,FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
        var listen=new Button{Content=content,Padding=new Thickness(8,0,8,0),Height=32,HorizontalContentAlignment=HorizontalAlignment.Stretch,
            ToolTip=current?"Play or pause this take":"Select and play "+name};
        listen.SizeChanged+=delegate{content.Width=Math.Max(40,listen.ActualWidth-20);};
        listen.SetResourceReference(Control.BackgroundProperty,current?"SlAccentWash":"SlTray");
        System.Windows.Automation.AutomationProperties.SetName(listen,"Play or pause "+name+" "+time.Text);
        listen.Click+=async delegate{await ListenToTake(item);};
        row.Children.Add(listen);return row;
    }
    async Task ListenToTake(KeptVocal item){
        if(Locked||ToolsOpen||!OnRecord||!AvailableTakes().Contains(item))return;
        if(item!=activeTake||composite!=null){
            if(!await RestoreLane(item)||!OnRecord)return;
            if(selected==2)position=Math.Min(seconds,Math.Max(0,(takeStart-result.MixFrom)/48000.0));
        }
        Listen();
    }
    void ConfirmRemoval(KeptVocal item){
        if(Locked||ToolsOpen||!OnRecord)return;
        var items=AvailableTakes().Where(t=>item==null||t==item).ToArray();
        if(items.Length==0)return;
        string which=item==null?"all "+items.Length+" takes for this song and key":(item.Recorded?"Take ":"Import ")+item.Number;
        if(MessageBox.Show(Win,"Remove "+which+" from this session? This cannot be undone. Saved files stay on disk.",
            "Session takes",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
            RemoveSessionTakes(items);
    }
    void RemoveSessionTakes(KeptVocal[] items){
        if(Locked||ToolsOpen||items.Length==0||items.Any(t=>!AvailableTakes().Contains(t)))return;
        if(items.Contains(activeTake)){
            ForgetRecognition();ClearPriorTake();
        }else if(composite!=null){
            StopPlaying();CancelUpdate();composite=null;result=null;dirty=true;
            saved[1]=saved[2]=false;Choose(0);
        }
        bestUnchanged=false;
        foreach(var item in items){keeps.Remove(item);item.Dispose();}
        Refresh();Say("Removed from this session. Your files are unchanged.");
    }


    async Task<bool> RestoreLane(KeptVocal take){
        if(Locked||!AvailableTakes().Contains(take))return false;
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
            await Render();Say("Restored this take. Save a version to keep it after closing.");return true;
        }catch(Exception ex){Recover(ex);return false;}finally{busy=false;Refresh();}
    }
    async Task PrepareTake(){
        var latest=activeTake;var all=keeps.ToArray();
        await Task.Run(()=>LimitTakeMemory(all,latest,SessionSamples));
        await Render();
        if(!Preferences.Data.DisableAutoBestTake&&CanCompare())await CombineTakes(true);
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
                    bestUnchanged=picked.Checked>0;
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
