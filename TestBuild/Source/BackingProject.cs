using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Singlight;

namespace VoiceRoom {
 // Inline sung responses are often attributed to the lead by a whole-line
 // voice classifier. Require a pattern in the song before suggesting them.
 internal static class ReplyWords {
    internal static bool[] Find(Arrangement score,bool automatic){
        var mask=new bool[score.Words.Length];
        int lines=0,previous=-1;
        foreach(var row in score.Rows()){
            int open=-1;
            bool found=false;
            for(int i=row.Offset;i<row.Offset+row.Count;i++){
                var text=score.Words[i].Text.TrimEnd('.',',','!','?',':','…','”','"','،','。','！','？');
                if(text.StartsWith("(")||text.StartsWith("（"))open=i;
                if(open<0||!(text.EndsWith(")")||text.EndsWith("）")))continue;
                // Some sheets place the response on its own line. Require a
                // short, immediate echo of the preceding lead in that case.
                bool tail=i==row.Offset+row.Count-1;
                bool echo=open==row.Offset&&tail&&previous>=0&&row.Count<=6&&
                    previous<=open-row.Count&&score.Words[open].Start-score.Words[open-1].End<=2&&
                    !mask[open-1]&&Enumerable.Range(open,row.Count).All(k=>
                        SingerCredits.Key(score.Words[k].Text)==SingerCredits.Key(score.Words[k-row.Count].Text));
                if(echo||open>row.Offset&&(!automatic||tail)){
                    var words=new ArraySegment<PartWord>(score.Words,open,i-open+1).Select(w=>SingerCredits.Key(w.Text)).ToArray();
                    if(words.Any(w=>w.Any(Char.IsLetter))&&!words.Any(w=>w.Any(Char.IsDigit))&&
                        !(words.Length==1&&new[]{"solo","repeat","instrumental","music","chorus","bridge","intro","outro"}.Contains(words[0]))){
                        for(int j=open;j<=i;j++)mask[j]=true;
                        found=true;
                    }
                }
                open=-1;
            }
            if(found)lines++;
            previous=row.Offset;
        }
        if(automatic&&lines<2)Array.Clear(mask,0,mask.Length);
        return mask;
    }
    internal static void Suggest(Arrangement score,int[] roles=null){
        var replies=Find(score,true);
        for(int i=0;i<replies.Length;i++){
            var w=score.Words[i];
            if(!replies[i]||w.Cast!=null||w.Voice!=null)continue;
            if(roles!=null)roles[i]=2;
            else if(!w.Manual){w.Role=PartRole.Backing;w.Group=2;}
        }
    }
 }

 internal static class BackingProject {
    internal static bool Back(PartWord w){return Arrangement.RoleFor(w.Role)==PartRole.Backing;}
    internal static Project LeadSheet(Project original,Arrangement score){
        if(!score.Words.Any(Back)||score.Words.All(Back))
            throw new InvalidOperationException("Assign some words to Me and some to Second singer first.");
        var song=Singlight.Studio.Json().Deserialize<Project>(Singlight.Studio.Json().Serialize(original));
        song.Title=original.Title+" (with backing vocals)";
        song.AudioStem=SongName.Stem(song.Artist,song.Title);
        song.VideoCopy=song.LyricsCopy=song.FullCopy=song.VocalCopy=song.ProjectCopy=0;
        song.LiveAudio=song.NoVideo=song.NamedVideo=song.OutputsSelected=true;
        song.VideoOnly=song.KeepVocals=song.VocalsOnly=song.ExplicitVocalName=song.StoredBacking=false;
        song.Dual=song.StoredOriginal=song.ACappella=false;
        song.UltraRemoval=original.UsingUltra;
        song.HarmonyBed=false;
        song.Draft=null;song.Reference=null;song.VocalReview=false;song.VerificationIssue=null;
        song.LyricSource="Live lyrics arrangement";
        song.Lines=new List<Line>();
        var paragraphs=new List<double>();
        var backing=new List<double>(original.BackingCues??new double[0]);
        var words=score.Words;
        bool paragraph=false;
        int removed=0;
        for(int i=0;i<words.Length;){
            paragraph|=words[i].BreakBefore;
            if(Back(words[i])){
                backing.Add(words[i].Start);backing.Add(words[i].End);
                removed++;i++;continue;
            }
            // A removed reply splits a line, so the lead fill never stretches
            // through the second singer's time. Keep absolute word boundaries.
            int first=i++;
            while(i<words.Length&&!score.StartsLine(i)&&!Back(words[i]))i++;
            var kept=new ArraySegment<PartWord>(words,first,i-first);
            double start=words[first].Start,end=words[i-1].End,span=end-start;
            if(span<=0)throw new InvalidDataException("Check the selected word timings and try again.");
            if(paragraph&&song.Lines.Count!=0)paragraphs.Add(Math.Round(start,5));
            paragraph=false;
            var uncertain=Enumerable.Range(0,kept.Count).Where(j=>words[first+j].Guessed&&!words[first+j].TextEdited).ToArray();
            song.Lines.Add(new Line(start,end,String.Join(" ",kept.Select(w=>w.Text))){
                Check="Edited",Marks=kept.Select(w=>(w.Start-start)/span).ToArray(),
                Releases=kept.Select(w=>(w.End-start)/span).ToArray(),
                UncertainWords=uncertain.Length==0?null:uncertain,EstimatedMarks=kept.Any(w=>w.Estimate)
            });
        }
        song.BackingCues=backing.ToArray();song.ParagraphTimes=paragraphs.ToArray();
        song.Report="Kept "+removed+" second singer words in the instrumental.";
        return song;
    }

    static byte[] Wave(float[] pcm){
        var bars=new byte[220];
        int j=0;
        for(int i=0;i<bars.Length;i++){
            int first=j,end=(int)((long)pcm.Length*(i+1)/bars.Length);
            double power=0;
            for(;j<end;j++)power+=pcm[j]*pcm[j];
            bars[i]=(byte)Math.Min(255,Math.Sqrt(power/Math.Max(1,j-first))*32768/40);
        }
        return bars;
    }
    static string ShortName(string name,int limit){
        if(name.Length<=limit)return name;
        return SongName.Clean(name.Substring(0,Char.IsHighSurrogate(name[limit-1])?limit-1:limit));
    }
    // A shared stem can contain the start of the incoming lead during a
    // normal release. Look for a clear vocal gap close to the printed cue.
    static double CenterPower(float[] voice,int first,int count){
        double energy=0;
        for(int i=2*first;i<2*(first+count);i+=2){
            double mid=(voice[i]+voice[i+1])*.5;
            energy+=mid*mid;
        }
        return energy/count;
    }
    static int QuietRelease(float[] voice,int edge,int from,int limit){
        const int ms=Audio.Rate/1000;
        if(voice==null||edge-from<360*ms||edge+330*ms>Math.Min(limit,voice.Length/2))return -1;
        int dip=edge;
        double quiet=double.MaxValue;
        for(int frame=edge-120*ms;frame<=edge+90*ms;frame+=10*ms){
            double power=CenterPower(voice,frame-40*ms,80*ms);
            if(power<quiet){quiet=power;dip=frame;}
        }
        // Require about 9 dB of contrast on both sides of an 80 ms dip.
        // Continuous harmonies and soft noise keep the standard release.
        double threshold=Math.Max(.0001,8*quiet);
        if(CenterPower(voice,dip-240*ms,160*ms)<threshold||
           CenterPower(voice,dip+80*ms,160*ms)<threshold)return -1;
        return dip;
    }
    // A short reply may actually start late and continue underneath the next
    // line. Only follow it when a new, strongly centered upper register
    // appears over a wide vocal and stays distinct across the lyric boundary.
    struct ReplyClip {internal int Start;internal float[] Samples;}
    static bool Overlap(PartAudio audio,int from,int edge,int limit,List<ReplyClip> clips){
        const int rate=Audio.Rate,block=rate/10,n=2048,hop=n/4;
        if(!audio.Shared||audio.Original==null||edge-from<10*block||edge-from>40*block)return false;
        int last=Math.Min(Math.Min(audio.Frames,limit),edge+35*block);
        if(last-edge<10*block)return false;
        int length=last-from,bins=length/block;
        var mid=new float[length];var side=new float[length];
        for(int i=0,k=from*2;i<length;i++,k+=2){
            float l=audio.Original[k]-audio.Music[k],r=audio.Original[k+1]-audio.Music[k+1];
            mid[i]=(l+r)*.5f;side[i]=(l-r)*.5f;
        }
        var fft=new VoiceMask();
        var mr=new double[n];var mi=new double[n];var sr=new double[n];var si=new double[n];
        var energy=new double[bins];var wide=new double[bins];var presence=new double[bins];
        var voice=new float[length];
        var window=new double[n];
        // Hann analysis and synthesis at fourfold overlap sum to 1.5.
        for(int j=0;j<n;j++)window[j]=(1-Math.Cos(2*Math.PI*j/n))/(3*n);
        for(int pos=0;pos+n<=length;pos+=hop){
            int b=(pos+n/2)/block;
            if(b>=bins)break;
            fft.Analyze(mid,pos,mr,mi);fft.Analyze(side,pos,sr,si);
            for(int k=0;k<=n/2;k++){
                double m=mr[k]*mr[k]+mi[k]*mi[k],s=sr[k]*sr[k]+si[k]*si[k];
                double weight=k<4?0:m/(m+12*s+1e-5);
                weight*=weight;
                energy[b]+=m;wide[b]+=s;
                if(k>=70&&k<=350)presence[b]+=m*weight*weight;
                mr[k]*=weight;mi[k]*=weight;
                if(k>0&&k<n/2){mr[n-k]=mr[k];mi[n-k]=-mi[k];}
            }
            fft.Fft(mr,mi,true);
            for(int j=0;j<n;j++)voice[pos+j]+=(float)(mr[j]*window[j]);
        }
        int boundary=(edge-from)/block;
        for(int onset=Math.Max(6,boundary-14);onset<=boundary-3;onset++){
            double prior=0,stereo=0,total=0,strong=0,current=0;
            for(int j=onset-6;j<onset;j++){prior+=presence[j];stereo+=wide[j];total+=energy[j];}
            if(stereo<total*.20||total<1000)continue;
            for(int j=onset;j<onset+6;j++){strong+=presence[j];current+=energy[j];}
            if(strong<prior*9||strong<current*.035||strong<1000)continue;
            int end=onset,quiet=0;
            for(;end<bins;end++){
                quiet=presence[end]<strong*.025?quiet+1:0;
                if(quiet==3)break;
            }
            if(end<boundary+8||quiet<3)continue;
            int attack=onset;
            while(attack<boundary&&presence[attack]<strong*.045)attack++;
            if(attack>=boundary-1)continue;
            int first=(attack-1)*block,stop=Math.Min(length,(end+1)*block);
            // Close on the first clear loss of center energy in the release.
            // A fresh lead syllable can otherwise leak into the last few frames.
            const int step=rate/100;
            for(int p=Math.Max(edge-from+5*block,stop-5*block);p+4*step<stop;p+=step){
                double before=0,after=0;
                for(int j=p-14*step;j<p;j++)before+=voice[j]*voice[j];
                for(int j=p;j<p+4*step;j++)after+=voice[j]*voice[j];
                if(before>1e-4&&after*42<before){stop=p+4*step;break;}
            }
            var clip=new float[stop-first];
            for(int t=first;t<stop;t++){
                float gain=1.25f*SingerAttack.Ease(Math.Min(1,Math.Min((t-first)/(1.8f*block),(stop-t)/(3.6f*block))));
                clip[t-first]=gain*voice[t];
            }
            clips.Add(new ReplyClip{Start=from+first,Samples=clip});
            return true;
        }
        return false;
    }
    struct ReplyTail {internal int From,End,Limit;}
    // Let the outgoing voice decay across the switch without extending the
    // incoming lead. Diffuse short taps use only pre-handoff vocal samples.
    internal static float[] MixReplies(PartAudio audio,Arrangement score,int start,int count){
        var mix=new float[count*2];
        var plan=new PartPlan(score,0,audio.Shared,audio,true);
        var tails=new List<ReplyTail>();
        var overlaps=new List<ReplyClip>();
        int[] taps={37,53,79,101,131,167,199,241,283,331,389,449,509,577,649};
        const int ms=Audio.Rate/1000;
        var words=score.Words;
        for(int i=1;i<words.Length;i++){
            if(!Back(words[i-1])||Back(words[i]))continue;
            int end=(int)Math.Ceiling(words[i-1].End*Audio.Rate);
            int first=i-1;
            while(first>0&&Back(words[first-1]))first--;
            int from=Math.Max(0,(int)Math.Ceiling(words[first].Start*Audio.Rate));
            int next=i+1;
            while(next<words.Length&&!Back(words[next]))next++;
            int limit=next==words.Length?audio.Frames:(int)(words[next].Start*Audio.Rate);
            if(first>0&&i-first>=3&&from-180*ms<start+count&&end+3500*ms>start&&audio.Shared&&audio.Original!=null){
                if(Overlap(audio,from,end,Math.Min(limit,next<words.Length?plan.Starts[next]:audio.Frames),overlaps)){
                    for(int j=first;j<i;j++)plan.Main[j]=plan.Harmony[j]=0;
                    continue;
                }
            }
            if(end-330*ms>=start+count||end+650*ms<=start)continue;
            int dip=audio.Shared?QuietRelease(audio.Lead,end,from,limit):-1;
            if(dip>=0&&dip-100*ms>=plan.Stops[first]){
                // End the dry voice inside the gap. Move redundant word
                // boundaries with the fade so short syllables cannot clip it.
                int fade=Math.Max(plan.Stops[first],dip-160*ms);
                for(int j=i-1;j>first&&plan.Starts[j]>fade;j--)plan.Starts[j]=plan.Stops[j]=fade;
                plan.Starts[i]=fade;
                plan.Stops[i]=dip+40*ms;
                end=dip-100*ms;
            }
            if(end<start+count&&end+650*ms>start)
                tails.Add(new ReplyTail{From=from,End=end,Limit=limit});
        }
        audio.Mix(start,mix,count,plan);
        foreach(var clip in overlaps){
            int stop=Math.Min(start+count,clip.Start+clip.Samples.Length);
            for(int t=Math.Max(start,clip.Start);t<stop;t++){
                int k=(t-start)*2;
                mix[k]+=clip.Samples[t-clip.Start];mix[k+1]+=clip.Samples[t-clip.Start];
            }
        }
        foreach(var tail in tails){
            int from=tail.From,end=tail.End,limit=tail.Limit;
            for(int n=0;n<taps.Length;n++){
                int delay=taps[n]*ms;
                int stop=Math.Min(limit,end+delay);
                int begin=Math.Max(end,from+delay);
                for(int t=Math.Max(start,begin);t<stop&&t<start+count;t++){
                    float age=(t-end)/(float)ms;
                    float level=.14f*SingerAttack.Ease(Math.Min(1,age/150))*
                        (float)Math.Exp(-age/315)*SingerAttack.Ease(Math.Min(1,Math.Min(t-begin,stop-t)/(45f*ms)));
                    if(n%2!=0)level=-level;
                    for(int ch=0;ch<2;ch++){
                        int k=(t-delay)*2+ch;
                        float voice=audio.Shared?(audio.Original!=null?audio.Original[k]-audio.Music[k]:audio.Lead[k]+audio.Backing[k]):audio.Backing[k];
                        mix[(t-start)*2+ch]+=voice*level;
                    }
                }
            }
        }
        return mix;
    }
    internal static void LeaveHeadroom(float[] samples){
        float peak=.98f;
        for(int i=0;i<samples.Length;i++)peak=Math.Max(peak,Math.Abs(samples[i]));
        if(peak>.98f)AudioHeadroom(samples,.98f/peak);
    }
    static void AudioHeadroom(float[] samples,float gain){
        for(int i=0;i<samples.Length;i++)samples[i]*=gain;
    }
    internal static string Build(Project original,Arrangement score,PartAudio audio,string destination,CancellationToken cancel){
        cancel.ThrowIfCancellationRequested();
        var song=LeadSheet(original,score);
        destination=Path.GetFullPath(destination);
        string root=Path.Combine(destination,ShortName(SongName.Clean(original.Title),44)+" - Backing vocals");
        string folder=root;
        for(int n=2;Directory.Exists(folder)||File.Exists(folder);n++)folder=root+" ("+n+")";
        string stage=Path.Combine(destination,".singlight-"+Guid.NewGuid().ToString("N"));
        // The final directory can be longer than the staging path on Windows.
        int limit=250-Math.Max(folder.Length,stage.Length)-@"\ - A Cappella.mp3".Length;
        if(limit<12)throw new IOException("Choose a shorter project folder path and try again.");
        song.AudioStem=ShortName(song.AudioStem,limit);
        Directory.CreateDirectory(stage);
        song.Folder=stage;
        try{
            var bed=MixReplies(audio,score,0,audio.Frames);
            LeaveHeadroom(bed);
            cancel.ThrowIfCancellationRequested();
            Audio.SaveSelected(song.PathFor("Instrumental.mp3"),bed,2,kbps:320);
            File.WriteAllBytes(song.PathFor("Wave.dat"),Wave(bed));
            cancel.ThrowIfCancellationRequested();
            string full=original.PathFor(original.KeepVocals?"Instrumental.mp3":"Original.singlight.mp3");
            string solo=original.PathFor("ACappella.mp3");
            if(File.Exists(full))SafeFiles.Copy(full,song.PathFor("Original.singlight.mp3"),cancel);
            else Audio.SaveSelected(song.PathFor("Original.singlight.mp3"),audio.Reference(1),2,kbps:320);
            song.StoredOriginal=true;
            if(File.Exists(solo))SafeFiles.Copy(solo,song.PathFor("ACappella.mp3"),cancel);
            else Audio.SaveSelected(song.PathFor("ACappella.mp3"),audio.Reference(2),2,kbps:320);
            if(File.Exists(original.PathFor("Cover.png")))SafeFiles.Copy(original.PathFor("Cover.png"),song.PathFor("Cover.png"),cancel);
            if(File.Exists(original.PathFor(original.CustomCoverName)))SafeFiles.Copy(original.PathFor(original.CustomCoverName),song.PathFor(song.CustomCoverName),cancel);
            cancel.ThrowIfCancellationRequested();
            song.Save();
            Project.Open(song.PathFor("Song.singlight"));
            cancel.ThrowIfCancellationRequested();
            Directory.Move(stage,folder);
            return Path.Combine(folder,"Song.singlight");
        }finally{
            if(Directory.Exists(stage)){
                try{foreach(string path in Directory.GetFiles(stage))File.Delete(path);Directory.Delete(stage);}
                catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
 }

 internal sealed partial class LiveLyricsPane {
    void KeepSecondSinger(){
        if(book==null||audio==null||inTake||loading||lookup!=null||recognizing!=null||calibrating!=null||!Save())return;
        ReleasePreview();Pause();
        var original=project;var source=audio;var baseline=A.Copy();
        string destination=Preferences.Data.Destination;
        if(!Directory.Exists(destination))destination=Path.GetDirectoryName(original.Folder)??original.Folder;
        int assigned=baseline.Words.Count(BackingProject.Back);
        var replies=ReplyWords.Find(baseline,false);
        int extra=baseline.Words.Where((w,i)=>replies[i]&&!BackingProject.Back(w)).Count();
        var dialog=new Window();
        var body=Studio.StudioDialog(dialog,Win,"Keep second singer",508);
        var heading=Studio.DialogHeader(dialog,body);
        heading.Children.Add(new TextBlock{Text=dialog.Title,FontSize=20,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        Caption(body,"Keep the second singer in the instrumental and show only your lyrics. This creates a new project. Your original and its takes stay unchanged.");
        var include=new CheckBox{Content="Include replies in parentheses ("+extra+(extra==1?" word)":" words)"),Margin=new Thickness(0,10,0,4),
            IsChecked=extra>0&&assigned==0&&ReplyWords.Find(baseline,true).Any(x=>x),
            ToolTip="Include replies in parentheses after a lead part, even if currently marked Me. Only affects this copy."};
        if(extra>0)body.Children.Add(include);
        var summary=new TextBlock{TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,10,0,2)};
        body.Children.Add(summary);
        if(source.Shared)Caption(body,"When both singers overlap on the same track, you may hear both voices. Preview the handoff before saving.");
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,16,0,0)};
        var listen=new Button{Content="Preview",Width=100,Height=36,Margin=new Thickness(0,0,8,0)};
        var cancel=new Button{Content="Cancel",Width=88,Height=36,Margin=new Thickness(0,0,8,0)};
        var create=new Button{Content="Create copy",Width=124,Height=36,IsDefault=true};
        actions.Children.Add(listen);actions.Children.Add(cancel);actions.Children.Add(create);body.Children.Add(actions);
        Device player=null;
        var clock=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};
        Action stop=()=>{
            clock.Stop();if(player!=null){player.Dispose();player=null;}
            listen.Content="Preview";
        };
        clock.Tick+=delegate{if(player!=null&&player.Ended)stop();};
        Arrangement score=null;
        Action update=()=>{
            stop();score=baseline.Copy();
            if(include.IsChecked==true)for(int i=0;i<replies.Length;i++)if(replies[i])score.Words[i].Role=PartRole.Backing;
            int count=score.Words.Count(BackingProject.Back);
            listen.IsEnabled=create.IsEnabled=count>0&&count<score.Words.Length;
            summary.Text=count==0?"Select words in Live lyrics and click Second singer, or use Auto recognize singers.":
                count==score.Words.Length?"Assign your own lyrics to Me before creating a copy.":
                count+" words in the backing track  ·  "+(score.Words.Length-count)+" words for you";
        };
        include.Click+=delegate{update();};update();
        listen.Click+=delegate{
            if(player!=null){stop();return;}
            try{
                if(BeforePlayback!=null)BeforePlayback();
                var word=score.Words.FirstOrDefault(w=>BackingProject.Back(w)&&w.End>now)??score.Words.First(BackingProject.Back);
                int start=(int)(Math.Max(0,word.Start-1.5)*Audio.Rate);
                int length=Math.Min(source.Frames-start,Audio.Rate*12);
                var samples=BackingProject.MixReplies(source,score,start,length);
                BackingProject.LeaveHeadroom(samples);
                player=Device.Playback(samples,2,0,Gain);player.Start();listen.Content="Stop";clock.Start();
            }catch(Exception ex){stop();summary.Text=ex.Message;}
        };
        string saved=null;
        using(var job=new CancellationTokenSource()){
            bool busy=false;
            cancel.Click+=delegate{dialog.Close();};
            dialog.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;dialog.Close();}};
            dialog.Closing+=(s,e)=>{
                stop();
                if(!busy)return;
                e.Cancel=true;job.Cancel();cancel.IsEnabled=false;summary.Text="Cancelling…";
            };
            create.Click+=async delegate{
                if(busy)return;
                stop();busy=true;create.IsEnabled=listen.IsEnabled=include.IsEnabled=false;
                summary.Text="Rebuilding the instrumental…";
                try{
                    saved=await Task.Run(()=>BackingProject.Build(original,score,source,destination,job.Token));
                }catch(OperationCanceledException){}
                catch(Exception ex){summary.Text=ex.Message;}
                finally{busy=false;}
                if(saved!=null||job.IsCancellationRequested)dialog.Close();
                else create.IsEnabled=listen.IsEnabled=include.IsEnabled=true;
            };
            dialog.ShowDialog();
        }
        if(saved==null||ended)return;
        Preferences.Data.RecentVideos=SongKey.Remember(Preferences.Data.RecentVideos,saved);
        Preferences.Save();
        AddSong(saved,true);
        int selected=files.FindIndex(f=>SongKey.SameFile(f,saved));
        if(selected<0){Status("Saved the new project in "+Path.GetDirectoryName(saved));return;}
        Pick("Songs").Items.Refresh();Pick("Songs").SelectedIndex=selected;
    }
 }
}
