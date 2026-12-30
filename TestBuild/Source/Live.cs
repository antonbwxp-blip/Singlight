using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace VoiceRoom {
 // A continuous stereo clock, even when a control changes the number of
 // channels. Only the producer runs the model, pitch and space processors.
 internal sealed class LiveFeed {
    const int R=48000,Fade=960;
    internal sealed class Page {
        public readonly float[] Pcm;
        public readonly int Start,Channels,End;
        public Page(float[] pcm,int channels,int start){
            Pcm=pcm;Channels=channels;Start=start;End=start+pcm.Length/channels;
        }
        public float At(int frame,int channel){
            if(frame<Start||frame>=End)return 0;
            return Pcm[(frame-Start)*Channels+(Channels==1?0:channel)];
        }
    }
    sealed class Request {
        public Settings Snapshot;
        public Result Baseline;
        public Page Full;
    }
    readonly float[] raw,music;
    readonly bool mix;
    readonly int origin;
    readonly float[] stereo=new float[1920];
    readonly object gate=new object();
    volatile Request requested;
    volatile Page pending,complete;
    Page current,outgoing;
    volatile int cursor;
    volatile bool closed;
    bool running;
    int fadeLeft;
    public volatile string Error;
    public int Frames{get{return complete.End;}}
    public double Offset{get{return -complete.Start/(double)R;}}
    int StartOf(Result r){return mix?r.MixFrom:0;}
    Page Exact(Result r){
        return new Page(mix?r.Mix:r.Vocal,mix?2:r.VocalChannels,StartOf(r)-origin);
    }
    public LiveFeed(float[] input,float[] backing,Result rendered,bool useMix,int start,bool original=false,float[] drySource=null){
        raw=input;music=backing;mix=useMix;origin=original?0:StartOf(rendered);cursor=start;
        current=complete=original?new Page(drySource??input,1,0):Exact(rendered);
        requested=new Request{Baseline=rendered,Full=complete};
    }
    // Start directly on the edited audio. Otherwise playback starts on
    // the old full mix and can pass a short repair before page one arrives.
    internal void StartEdited(Settings settings){
        current=Process(cursor,settings,requested.Baseline);
        StartProducer(settings,current.End-14400);
    }
    public void Set(Settings settings){StartProducer(settings,0);}
    void StartProducer(Settings settings,int primedUntil){
        lock(gate){
            if(closed)return;
            var job=requested=new Request{Baseline=requested.Baseline,Snapshot=settings.Copy()};
            if(!running){running=true;Task.Factory.StartNew(()=>Produce(job,primedUntil),CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);}
        }
    }
    public void Commit(Result r){
        var full=Exact(r);
        lock(gate){
            complete=full;
            requested=new Request{Baseline=r,Full=full};
            pending=full;
        }
    }
    public void Close(){closed=true;}
    internal Page Process(int frame,Settings settings,Result basis){
        // Use real audio on both sides for lookahead, pitch, echo and reverb.
        // Key offsets and the backing are tied to absolute song frames.
        settings=settings.ForPlayback();
        int start=frame/2400*2400;
        int history=settings.Fx.Echo>0?Math.Max(33600,settings.Fx.Time*96):28800;
        if(settings.Fx.MatchEffects>0){
            var space=settings.Shape.Space;
            history=Math.Max(history,Math.Max(space.MaxDelay*144,space.MaxDecay*240));
        }
        history=(history+2399)/2400*2400;
        int first=origin+start-history, count=history+43200;
        int shift=settings.Delay*48;
        if(settings.AutoTiming)shift+=basis.AutoShift;
        shift+=settings.CaptureOrigin;
        int micStart=first-(mix?shift:0);
        var x=new float[count];
        int left=Math.Max(mix?basis.From:0,micStart),right=Math.Min(mix?basis.To:raw.Length,micStart+count);
        if(right>left)Array.Copy(raw,left,x,left-micStart,right-left);
        float[] song=null;
        if(mix){
            song=new float[2*count];
            int lo=Math.Max(0,first),hi=Math.Min(music.Length/2,first+count);
            if(hi>lo)Array.Copy(music,2*lo,song,2*(lo-first),2*(hi-lo));
        }
        Settings cfg=settings.Copy();
        // This page is already aligned to the song. Do not apply the
        // microphone correction again inside the preview renderer.
        cfg.Trim=false;cfg.Delay=cfg.MicDelay=cfg.TakeStart=0;cfg.GuideOffset+=micStart+shift;cfg.SongOrigin=first;
        var r=Master.Render(x,song,cfg,n=>{},basis,micStart);
        int channels=mix?2:r.VocalChannels;
        var slice=new float[channels*33600];
        Array.Copy(mix?r.Mix:r.Vocal,channels*history,slice,0,slice.Length);
        return new Page(slice,channels,start);
    }
    void Produce(Request previous,int until){
        try{
            while(!closed){
                Request job=requested;
                if(job.Full!=null){
                    lock(gate){if(requested==job){running=false;return;}}
                    continue;
                }
                int frame=cursor;
                if(previous==job&&frame<until){Thread.Sleep(8);continue;}
                Page page=Process(frame,job.Snapshot,job.Baseline);
                lock(gate){
                    // Continuous drags must remain audible. Coalesce intermediate
                    // events, but never publish a preview over a newer full mix.
                    if(!closed&&requested.Baseline==job.Baseline&&requested.Full==null&&page.End>cursor+Fade){
                        pending=page;
                    }
                }
                until=page.End-14400;previous=job;
            }
        }catch(Exception ex){lock(gate){Error=ex.Message;running=false;}}
    }
    // Called only by the audio pump. No DSP jobs, waiting, allocation or UI calls.
    internal int Read(int frame,byte[] buffer,float gain,int limit=int.MaxValue,int destination=0){
        int length=Math.Min(limit,Math.Min((buffer.Length-destination)/4,Frames-frame));
        if(length<=0)return 0;
        if(frame<current.Start){
            current=complete;outgoing=null;fadeLeft=0;
        }
        Page next=pending;
        if(fadeLeft==0&&next!=null&&next!=current&&next.Start<=frame&&next.End>frame+Fade){
            outgoing=current;current=next;fadeLeft=Fade;
        }
        if(current!=complete&&current.End-frame<Fade+length&&fadeLeft==0){
            outgoing=current;current=complete;fadeLeft=Fade;
        }
        for(int j=0;j<length;j++){
            double a=1-fadeLeft/(double)Fade;a=a*a*(3-2*a);
            for(int k=0;k<2;k++){
                double v=current.At(frame+j,k);
                if(fadeLeft>0)v=a*v+(1-a)*outgoing.At(frame+j,k);
                stereo[2*j+k]=(float)v;
            }
            if(fadeLeft>0&&--fadeLeft==0)outgoing=null;
        }
        cursor=frame+length;
        return Audio.Pack(stereo,0,buffer,gain,length*2,destination);
    }
 }
 internal partial class Studio {
    readonly DispatcherTimer settle=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1100)};
    CancellationTokenSource background;
    bool rebuilding;
    void CancelUpdate(){
        settle.Stop();
        if(background!=null){background.Cancel();background=null;}
    }
    void EditSound(){
        CancelUpdate();dirty=true;
        saved[1]=saved[2]=false;unsaved=true;
        if(Locked||result==null)return;
        if(play!=null&&play.Feed!=null){
            if(selected==0){
                // A deliberate edit auditions the wet channel. The original
                // version remains unmodified and is always available for A/B.
                if(SelectionLooping){
                    double start=MarkA,end=MarkB;
                    selected=1;Draw(result.Vocal,result.VocalChannels);
                    RestoreSelectionLoop(start,end);
                    settle.Start();return;
                }
                selected=1;play.Feed.Commit(result);position=play.Seconds;
                play.Volume=ListeningVolume();Draw(result.Vocal,result.VocalChannels);
            }
            play.Feed.Set(Config());
        }
        Say(selected==0?"Original stays dry. Choose Mastered or Mix to hear your changes.":"Live preview. Your settings will be applied to the full take automatically.");
        settle.Start();
    }
    async void FinishEdit(){
        settle.Stop();
        if(ToolsOpen||dragWave||panWave){settle.Start();return;}
        if(!Have||!dirty||Locked||result==null)return;
        if(rebuilding){settle.Start();return;}
        var cancel=new CancellationTokenSource();background=cancel;rebuilding=true;
        var input=RenderInput;var prior=result;var music=MixMusic;
        var config=Config();
        try{
            var next=await Task.Run(()=>Master.Render(input,music,config,n=>cancel.Token.ThrowIfCancellationRequested()));
            if(cancel.IsCancellationRequested||RenderInput!=input||result!=prior||MixMusic!=music||Locked||ToolsOpen||!dirty)return;
            if(dragWave||panWave){settle.Start();return;}
            double oldClock=VideoPosition(play==null?position:play.Seconds);
            int offset=WaveOffset();
            bool changedInput=prior.Input!=null&&prior.Input.Target!=input;
            result=next;dirty=false;
            if(changedInput){
                if(activeTake!=null&&composite==null&&activeTake.File==TakeSong&&activeTake.Key==(HasTrack?sessionKey:0))
                    activeTake.Correction=takeShift.HasValue?48*takeShift.Value:next.AutoShift;
                StoreEdits();
                // Trimming and timing estimates may move the master origin.
                // Keep the current selection anchored to the same vocal samples.
                double shift=(offset-WaveOffset())/48000.0;
                if(shift!=0&&selected!=0){
                    double duration=Samples(selected).Length/(48000.0*Channels(selected));
                    if(Marked){
                        double a=Math.Max(0,MarkA+shift),b=Math.Min(duration,MarkB+shift);
                        markStart=a<b?a:-1;markEnd=a<b?b:-1;
                    }
                    viewStart+=shift;
                    if(play==null)oldClock=VideoPosition(position+shift);
                }
            }
            if(selected!=0){
                if(play!=null&&play.Feed!=null){play.Feed.Commit(next);position=play.Seconds;}
                else position=Math.Max(0,oldClock-VideoPosition(0));
                position=Math.Min(position,Samples(selected).Length/(48000.0*Channels(selected)));
                Draw(Samples(selected),Channels(selected));
            }
            if(play!=null)play.Volume=ListeningVolume();
            Refresh();Say("Sound updated. Your original recording is unchanged.");
        }catch(OperationCanceledException){}
        catch(Exception ex){if(!cancel.IsCancellationRequested)Say("Could not update the full take. "+ex.Message);}
        finally{if(background==cancel)background=null;cancel.Dispose();rebuilding=false;}
    }
    Device CreatePlayback(int repeatEnd=-1){
        LiveFeed feed=null;
        if(result!=null){
            var song=MixMusic;
            if(selected!=2||song!=null){
                feed=new LiveFeed(RenderInput,song,result,selected==2,(int)(position*48000),selected==0,source);
                if(dirty&&selected!=0){
                    if(result.Input!=null&&result.Input.Target!=RenderInput)feed.StartEdited(Config());
                    else feed.Set(Config());
                }
            }
        }
        return Device.Playback(Samples(selected),Channels(selected),position,ListeningVolume(),feed,visualize:recordDisplay!=null,repeatEnd:repeatEnd);
    }
 }
}
