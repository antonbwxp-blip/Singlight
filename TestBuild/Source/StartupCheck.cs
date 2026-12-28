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
    static void CheckCalibration(int rate){
        var probe=MicCalibration.Signal();var heard=new float[rate*3];
        var cancel=System.Threading.CancellationToken.None;
        Check(MicCalibration.Estimate(probe,heard,cancel)<0,"reject silent calibration");
        const int lag=4817;
        var noise=new Random(810);
        for(int i=lag;i<heard.Length;i++){
            heard[i]=(float)(.006*(noise.NextDouble()-.5)-.38*probe[2*(i-lag)]);
            if(i>=lag+960)heard[i]+=.11f*probe[2*(i-lag-960)];
        }
        Check(Math.Abs(MicCalibration.Estimate(probe,heard,cancel)-lag)<=2,"round trip with noise and echo");
        var route=new MicCalibration{Input="mic",Output="speakers",Rate=rate,Frames=lag};
        Check(route.Matches("mic","speakers",rate)&&!route.Matches("mic","other",rate)&&!route.Matches("other","speakers",rate)&&!route.Matches("mic","speakers",44100),"device-specific correction");
        var pulse=new float[rate*3];pulse[rate+lag]=.25f;
        var silence=new float[2*pulse.Length];
        var timingCfg=new Settings{Bypass=true,Trim=false,MicDelay=lag};
        var aligned=Master.Render(pulse,silence,timingCfg,i=>{});
        Check(aligned.Shift==-lag&&aligned.Mix[rate*2]>.2&&aligned.Vocal.SequenceEqual(pulse),"delay correction preserves original");
        var preview=new LiveFeed(pulse,silence,aligned,true,rate);
        var page=preview.Process(rate,timingCfg,aligned);preview.Close();
        Check(page.At(rate,0)>.2&&page.At(rate+lag,0)==0,"live correction once");
        timingCfg.Delay=25;
        var manual=Master.Render(pulse,silence,timingCfg,i=>{});
        Check(manual.Shift==1200-lag&&manual.Mix[2*(rate+1200)]>.2,"manual timing on top of calibration");
    }
    internal static void Run(){
        var asm=Assembly.GetExecutingAssembly();
        Check(FinishTone.MagicSounds.Distinct().Count()==3&&FinishTone.MagicSounds.Contains(FinishTone.DefaultMagic),"magic sound choices");
        foreach(string choice in FinishTone.MagicSounds)using(var magic=FinishTone.Magic(choice))using(var sound=new System.Media.SoundPlayer(magic)){
            sound.Load();
            Check(magic.Length==705678,"magic reveal sound");
        }
        var tone=FinishTone.Sunrise();
        Check(tone.Length==105884&&BitConverter.ToInt16(tone,44)==0&&BitConverter.ToInt16(tone,tone.Length-2)==0&&
            tone.Skip(44).Any(v=>v!=0),"Sunrise completion sound");
        using(var player=new System.Media.SoundPlayer(new MemoryStream(tone)))player.Load();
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
        var section=new Singlight.Project{Duration=8};
        section.Lines.Add(new Singlight.Line(1,5,"test"));
        var noisy=new byte[550];
        for(int i=150;i<550;i++)noisy[i]=(byte)(i>=200&&i<400&&i%10!=0?120:60);
        var clean=SongKey.SingingNotes(section,noisy);
        Check(clean.Count(n=>n==120)>=175&&clean[220]==0&&clean.All(n=>n==120||n==0)&&noisy[220]==60,
            "exclude jumps and non-lyric music after count-in without changing playback");
        Check(SongKey.Recommend(voice,clean).Backing==-3,"stable lead determines key");
        section.Lines[0].B=1.1;
        Check(SongKey.SingingNotes(section,noisy)==noisy,"sparse lyric fallback");
        var fit=SongKey.Recommend(voice,notes);
        Check(fit.Backing==-3&&fit.Octaves==0&&SongKey.Recommend(null,notes)==null,"key suggestion");
        Check(SongKey.Recommend(voice,new byte[500])==null&&SongKey.Recommend(voice,notes.Take(99).ToArray())==null,"insufficient pitched audio");
        var low=new SingerProfile{Count=3,Center=46,LowNote=40,HighNote=52};
        var down=SongKey.Recommend(low,notes);
        Check(down.Backing==0&&down.Octaves==-1&&down.Hint(1,0,low).Contains("one octave below"),"low voice in original key");
        var across=SongKey.Recommend(low,Enumerable.Repeat((byte)104,200).ToArray());
        Check(across.Backing==4&&across.Octaves==-1&&across.Hint(1,4,low).Contains("one octave below"),"separate backing and octave");
        Check(across.Hint(1,4,low).Contains("8 semitones below")&&!across.LowerBacking.HasValue,"net vocal transposition");
        var twoRegisters=Enumerable.Repeat((byte)128,36).Concat(Enumerable.Repeat((byte)136,110))
            .Concat(Enumerable.Repeat((byte)168,125)).Concat(Enumerable.Repeat((byte)184,25))
            .Concat(Enumerable.Repeat((byte)188,30)).ToArray();
        var alto=new SingerProfile{Count=4,Center=48,LowNote=40.6,HighNote=54.5};
        var highLead=SongKey.Recommend(alto,twoRegisters);
        Check(highLead.LowerBacking<0&&highLead.Hint(1,0,alto).Contains("20 semitones below")&&
            highLead.Hint(1,0,alto).Contains("one octave below"),"alternative register");
        var high=new SingerProfile{Count=3,Center=70,LowNote=64,HighNote=76};
        Check(SongKey.Recommend(high,notes).Octaves==1,"higher octave");
        var spread=Enumerable.Repeat((byte)56,30).Concat(notes).Concat(Enumerable.Repeat((byte)175,30)).ToArray();
        var wide=Enumerable.Repeat((byte)96,100).Concat(Enumerable.Repeat((byte)144,180))
            .Concat(Enumerable.Repeat((byte)172,120)).ToArray();
        var balance=SongKey.Recommend(new SingerProfile{Count=4,Center=48,LowNote=41,HighNote=55},wide);
        Check(balance.Octaves==-1&&balance.Backing>=-3&&balance.Backing<=0,"protect low phrases in a wide melody");
        var robust=SongKey.Recommend(low,spread);
        Check(robust.Backing==0&&robust.Octaves==-1,"sustained melody outweighs extreme notes");
        Check(SongKey.Guide(new byte[]{0,120},-3).SequenceEqual(new byte[]{0,108}),"transposed guide");
        using(var stream=asm.GetManifestResourceStream("Maker.xaml")){
            var panel=(FrameworkElement)XamlReader.Load(stream);
            Check(panel.FindName("LrcHelp")==null&&panel.FindName("Lrc")==null&&panel.FindName("SongOptions")!=null&&panel.FindName("GlowPreview")==null&&panel.FindName("ReadySound")==null&&panel.FindName("Sync")==null,"streamlined maker");
            foreach(string name in new[]{"Theme","PreviewColors","ColorPreview","PreviewStage","ColorList","ColorsDone"})
                Check(panel.FindName(name)!=null,name);
            Check(panel.FindName("Options") is System.Windows.Controls.Grid&&panel.FindName("SetupCard") is System.Windows.Controls.Grid&&
                panel.FindName("FindSongBar")!=null&&panel.FindName("SetupHelp")!=null&&panel.FindName("MakerFooter")!=null,"karaoke workspace");
            Check(panel.FindName("LightColors")!=null&&panel.FindName("DarkColors")!=null,"palette tabs");
            Check(Singlight.Video.Palettes.Count(c=>c.Paper)>=6&&Singlight.Video.Palette(null).Name=="Aurora","video palettes");
            Check(panel.FindName("VideoVersions")==null&&panel.FindName("CreateLive")==null,"live-only maker");
        }
        using(var editor=asm.GetManifestResourceStream("ThemeEditor.xaml")){
            var customize=(Window)XamlReader.Load(editor);
            Check(customize.FindName("FindPalettes")!=null&&customize.FindName("PastePalette")!=null,"palette actions");
            customize.Close();
        }
        using(var parts=asm.GetManifestResourceStream("Parts.xaml")){
            var livePanel=(FrameworkElement)XamlReader.Load(parts);
            Check(livePanel.FindName("Sheet")!=null&&livePanel.FindName("PreviewPane")==null&&livePanel.FindName("Player")!=null,"Live lyrics sheet");
            Check(livePanel.FindName("Expand")==null&&livePanel.FindName("Songs")!=null&&livePanel.FindName("StageGraphics")==null&&
                livePanel.FindName("StageArt")==null&&livePanel.FindName("RecordMix")==null,"Live lyrics header");
            Check(livePanel.FindName("Mode")!=null&&livePanel.FindName("FinalMode")!=null&&livePanel.FindName("CreateVideo")==null&&livePanel.FindName("CalibrateTiming")!=null&&livePanel.FindName("KeepSecond")!=null,"Live lyrics calibration and second singer");
        }
        using(var stream=asm.GetManifestResourceStream("Studio.xaml")){
            var window=(Window)XamlReader.Load(stream);
            foreach(string name in new[]{"VoiceGain","Music"}){
                var gain=(System.Windows.Controls.Slider)window.FindName(name);
                Check(gain.Minimum==0&&gain.Maximum==200&&gain.TickFrequency==1,"centered mix slider "+name);
            }
            Check(window.FindName("AppColors")!=null&&StudioColors.All.Length>=10,"studio colors");
            Check(window.FindName("HebrewTimingOptions")==null&&window.FindName("HebrewDownload")==null,"no Hebrew download setting");
            foreach(string name in new[]{"RecordGraphics","GraphicsPopup","GraphicsCard","GraphicsScroll","CloseGraphics","SceneArtwork"})
                Check(window.FindName(name)!=null,name);
            foreach(string name in new[]{"ProjectsTab","ProjectsPane","ProjectCards","CardSize","DeleteSelected","ReadySound","MagicSound","ListenMagic","GlowPreview","TransitionPreview","SkipLongIntros","LyricFont","LyricEffect","MusicBackground","BackgroundOff","LayerCount","LetterOutline","ResetOutline","OutlineOptions","RecordTransport","ShowCueBall","ThemeShow","LyricPosition","ResetPosition","BallOptions","BallSize","BallSample","DefaultBallSize","SettingsScroll","DeleteTheme","DeleteThemePanel","DeleteThemePrompt","CancelDeleteTheme","ConfirmDeleteTheme","SettingsButton","SettingsPopup","CloseSettings","SmallerFont","DefaultFont","LargerFont","Workspace","PageScroll","OpenCalibration","CalibratePanel","StartCalibration","TestResult","BackSettings","ClearCalibration"})
                Check(window.FindName(name)!=null,name);
            var general=(System.Windows.Controls.StackPanel)window.FindName("GeneralSettings");
            foreach(string action in new[]{"UpdateMenu","Feedback"})Check(general.IsAncestorOf((System.Windows.Controls.Button)window.FindName(action)),"Settings "+action);
            foreach(string name in new[]{"Feedback","Mic","KeyGroup","SessionWidthGrip","TrackFirst","MonitorLabel","Monitor","PreviewVolume","RecordFull","RecordFullView","FullActions","BackingMode","FinalMode","RecentItems","RecentGroup","RecoverProjects","BackingOriginal","BackingKey","SuggestKey","ProfileOn","DirectorStatus","LearnVoice","ForgetVoice","PhraseList","RackRows","EssentialsOn","SmartAI","UndoSmart","UseAdvice","AutoMic","CaptionVersion","BrandLogo","CreateVideo","TakeExports"})
                Check(window.FindName(name)!=null,name);
            var play=(System.Windows.Controls.Button)window.FindName("Play");
            var full=(System.Windows.Controls.Button)window.FindName("FullPlay");
            var source=full.GetBindingExpression(System.Windows.Controls.ContentControl.ContentProperty).ParentBinding;
            Check(source.ElementName==play.Name&&source.Path.Path=="Content","full screen follows playback label");
            foreach(bool playing in new[]{false,true})foreach(bool processed in new[]{false,true})for(int v=0;v<3;v++){
                string label=Studio.PlaybackLabel(playing,true,v,processed);
                Check(label[0]==(playing?'\u2161':'\u25B6'),"playback symbol");
            }
            window.Close();
        }
        const int rate=48000;
        CheckCalibration(rate);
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
        var rebuild=cfg.Copy();rebuild.Fx.ExperimentalOn=true;rebuild.Fx.Wet=100;rebuild.Fx.Rebuild=78;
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
        var masked=cfg.Copy();
        masked.Fx.EssentialsOn=masked.Fx.MicrophoneOn=masked.Fx.HarmoniesOn=masked.Fx.DynamicsOn=masked.Fx.SpaceOn=false;
        Check(Master.Render(raw,music,masked,i=>{}).Vocal.SequenceEqual(raw),"all groups bypass");
        masked.Fx.ExperimentalOn=true;masked.Fx.Rebuild=75;
        var rendered=Master.Render(raw,music,masked,i=>{});
        Check(!rendered.Analysis.AutoOn&&!rendered.Analysis.Adjusted&&rendered.Analysis.PeakCut==0&&masked.Fx.AutoEq>0,"rebuild respects disabled EQ");
        masked.Fx.ExperimentalOn=false;masked.Fx.MicrophoneOn=true;
        var effective=masked.ForPlayback();
        Check(!effective.Bypass&&effective.Tune==0&&effective.Reduction==0&&effective.Fx.Harmony==0&&effective.Fx.Comp==0&&effective.Fx.Echo==0&&effective.Fx.Reverb==0&&effective.Fx.AutoEq>0&&effective.Fx.Rebuild==0,"independent filter bypasses");
        var old=Singlight.Studio.Json().Deserialize<Effects>("{\"Fix\":9}");
        Check(old.EssentialsOn&&old.MicrophoneOn&&old.HarmoniesOn&&old.DynamicsOn&&old.SpaceOn,"old preset compatibility");
        old.Follow=51;
        var trial=new Settings{Fx=old,Tune=63};
        var off=trial.ForPlayback();
        Check(!old.ExperimentalOn&&off.Tune==0&&off.Fx.Fix==0&&off.Fx.Follow==0,"experimental off for existing presets");
        old.ExperimentalOn=true;old.EssentialsOn=false;
        var on=trial.ForPlayback();
        Check(on.Tune==63&&on.Fx.Fix==9&&on.Fx.Follow==51,"experimental independent of essentials");
        var pulse=SongSound.Measure(music);
        Check(pulse!=null&&SongSound.Measure(new float[96000])==null,"music and silence");
        var changes=new Snapshot{Fx=Effects.Preset(0)};
        var practice=new Performance{Guided=true,SteadyOffset=true,EntryMs=140,PitchDrift=true,Uneven=true,LevelRange=20};
        var inactive=changes.Tune;
        MixAdvice.Correct(changes,practice,0,false,false);
        Check(changes.Tune==inactive,"director leaves experimental tuning off");
        changes.Fx.ExperimentalOn=true;
        changes.Fx.DynamicsOn=false;int level=changes.Fx.Level;
        MixAdvice.Correct(changes,practice,-6720,true,false);
        Check(changes.Delay==-140&&changes.Tune==58&&changes.Fx.Level==level&&MixAdvice.Timing(practice,-6720,5)==0&&MixAdvice.Timing(practice,6720,0)==0,"selective Director and manual timing");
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
