using System;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Windows.Markup;
using System.Windows;

namespace VoiceRoom {
 // On the first Windows build only. No microphone, playback endpoint, user
 // preferences, networking or saved takes are used by these checks.
 internal static class StartupCheck {
    static void Check(bool pass,string name){if(!pass)throw new InvalidDataException("Check failed: "+name);}
    internal static void Run(){
        var asm=Assembly.GetExecutingAssembly();
        byte[] previousTone=null;
        for(int style=0;style<3;style++){
            var tone=FinishTone.Wave(style);
            Check(tone.Length==105884&&BitConverter.ToInt16(tone,44)==0&&BitConverter.ToInt16(tone,tone.Length-2)==0&&
                tone.Skip(44).Any(v=>v!=0)&&(previousTone==null||!tone.SequenceEqual(previousTone)),"completion sound");
            using(var player=new System.Media.SoundPlayer(new MemoryStream(tone)))player.Load();
            previousTone=tone;
        }
        Singlight.Lyrics.VerifyArtist();
        Check(KaraokePane.ImportNow(true,false)&&KaraokePane.ImportNow(false,true)&&!KaraokePane.ImportNow(false,false),"authorized imports");
        var recent=SongKey.Remember(new[]{"C","B","A"},"b");
        Check(String.Join("",recent)=="bCA","recent projects");
        const int lead=3*2*Audio.Rate;
        var pad=SongKey.Fit(new float[]{.4f,-.4f,.3f,-.3f},lead+4,true);
        Check(pad[lead-1]==0&&Math.Abs(pad[lead]-.38f)<.0001&&pad[lead+1]<0,"saved MP3 delay");
        Check(SongKey.Fit(pad,pad.Length,false)==pad,"avoid double intro");
        bool mismatch=false;
        try{SongKey.Fit(pad,2,false);}catch(InvalidDataException){mismatch=true;}
        Check(mismatch,"reject timing mismatch");
        Check(MusicalKey.Target(0,-2)=="B♭ major  (-2)"&&MusicalKey.Target(21,3)=="C minor  (+3)"&&MusicalKey.Note(69)=="A4","named keys");
        Check(MusicalKey.Estimate(new float[96000],1)==-1&&MusicalKey.Move(-1,-3)==-1,"unknown original key");
        var voice=new SingerProfile{Count=3,Center=55,LowNote=50,HighNote=60};
        var notes=Enumerable.Repeat((byte)120,200).ToArray();
        Check(SongKey.Recommend(voice,notes)==-3&&SongKey.Recommend(null,notes)==null,"key suggestion");
        Check(SongKey.Guide(new byte[]{0,120},-3).SequenceEqual(new byte[]{0,108}),"transposed guide");
        using(var stream=asm.GetManifestResourceStream("Maker.xaml")){
            var panel=(FrameworkElement)XamlReader.Load(stream);
            Check(panel.FindName("VideoOriginal")!=null&&panel.FindName("VideoKey")!=null&&panel.FindName("VideoMode")!=null,"video options");
        }
        using(var stream=asm.GetManifestResourceStream("Studio.xaml")){
            var window=(Window)XamlReader.Load(stream);
            foreach(string name in new[]{"Feedback","RecentItems","RecentGroup","BackingOriginal","BackingKey","SuggestKey","ProfileOn","DirectorStatus","LearnVoice","ForgetVoice","PhraseList","RackRows"})
                Check(window.FindName(name)!=null,name);
            window.Close();
        }
        const int rate=48000;
        var raw=new float[rate*3];var music=new float[raw.Length*2];
        for(int j=0;j<raw.Length;j++){
            raw[j]=(float)(.22*Math.Sin(j*2*Math.PI*220/rate));
            music[j*2]=music[j*2+1]=(float)(.09*Math.Sin(j*2*Math.PI*150/rate));
        }
        var unchanged=(float[])raw.Clone();
        var damaged=(float[])raw.Clone();
        Array.Clear(damaged,rate,108);
        Check(VoiceRepair.RepairDropouts(damaged,1)==1&&Math.Abs(damaged[rate+47]-raw[rate+47])<.024,"periodic dropout repair");
        var silence=new float[2*rate];
        Check(VoiceRepair.RepairDropouts(silence,1)==0&&silence.All(v=>v==0),"leave silence alone");
        var alignment=new float[2*rate];
        Array.Copy(raw,0,alignment,30*480,60*480);
        var timing=new byte[100];for(int i=19;i<=42;i++)timing[i]=100;
        VoiceRepair.AlignPhrases(alignment,timing,0,1);
        Check(Array.FindIndex(alignment,v=>Math.Abs(v)>.01)>33*480,"phrase entry correction");
        var cfg=new Settings{Trim=false,Tune=0,Reduction=0};
        cfg.Fx.Wet=0;
        var dry=Master.Render(raw,music,cfg,i=>{});
        Check(dry.Vocal.SequenceEqual(raw),"dry path");
        Check(!String.IsNullOrWhiteSpace(dry.Study.Summary)&&dry.Study.Summary.Split((char)10).Length<=5&&!dry.Study.Guided,"take overview");
        cfg.Study=dry.Study;
        cfg.Fx.Wet=100;
        var wet=Master.Render(raw,music,cfg,i=>{});
        cfg.Fx.Wet=50;
        var half=Master.Render(raw,music,cfg,i=>{});
        Check(wet.VocalChannels==2&&wet.Vocal.Length==half.Vocal.Length,"stereo width");
        for(int j=0;j<half.Vocal.Length;j+=317){
            double x=j/2<raw.Length?raw[j/2]:0;
            Check(Math.Abs(half.Vocal[j]-(wet.Vocal[j]+x)*.5)<.00001,"global blend");
        }
        var rebuild=cfg.Copy();rebuild.Fx.Wet=100;rebuild.Fx.Rebuild=78;
        var fixedTake=Master.Render(raw,music,rebuild,i=>{});
        Check(raw.SequenceEqual(unchanged)&&fixedTake.Vocal.All(v=>!float.IsNaN(v)&&!float.IsInfinity(v))&&!fixedTake.Vocal.SequenceEqual(wet.Vocal),"reconstruction and source");
        rebuild.Bypass=true;
        Check(Master.Render(raw,music,rebuild,i=>{}).Vocal.SequenceEqual(raw),"bypass reconstruction");
        var feed=new LiveFeed(raw,music,wet,true,rate);
        var buffer=new byte[1920];
        var page=feed.Process(rate,cfg,wet);
        Check(page.Start==rate&&page.End>rate+24000&&page.Channels==2,"rolling audio");
        Check(feed.Read(rate,buffer,1)==buffer.Length,"queue");
        feed.Commit(half);
        for(int j=1;j<=4;j++)Check(feed.Read(rate+j*480,buffer,1)==buffer.Length,"transition");
        var expected=new byte[buffer.Length];Audio.Pack(half.Mix,2*(rate+4*480),expected);
        Check(expected.SequenceEqual(buffer),"same output frame after a change");
        feed.Close();
        cfg.Fx.Harmony=50;cfg.Fx.HarmonyMode=2;
        var choir=Master.Render(raw,music,cfg,i=>{});
        Check(!choir.Vocal.SequenceEqual(half.Vocal)&&raw.SequenceEqual(unchanged),"harmony output and source");
        Check(Performance.Third(60,0,false)==4&&Performance.Third(60,0,true)==-3,"intervals");
        var example=new TakeAnalysis{Measured=true,HasCurve=true,Spread=10};
        example.FullEq[2]=2;
        var profile=new SingerProfile().Learn(example,dry.Study);
        example.FullEq[2]=0;profile=profile.Learn(example,dry.Study);
        Check(profile.Count==2&&Math.Abs(profile.Curve[2]-1)<.0001,"profile averages");
        var a=new TakeAnalysis{Estimated=true};profile.Apply(cfg.Fx,a);
        Check(a.Gains[2]>0,"profile adjustment");
        Check(DirectorModel.Score(1,1,1,1,1,1,1)>DirectorModel.Score(0,0,.2,0,.4,0,1),"phrase ranking");
    }
 }
}
