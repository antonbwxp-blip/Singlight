using System;
using System.Linq;
using System.Threading;
namespace VoiceRoom {
 internal static class Studio31Checks {
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static double Difference(float[] a,float[] b){
        double diff=0,energy=0;
        for(int i=0;i<Math.Min(a.Length,b.Length);i++){
            double v=a[i]-b[i];diff+=v*v;energy+=a[i]*a[i];
        }
        return Math.Sqrt(diff/(energy+1e-15));
    }
    static void WordChecks(){
        var ct=CancellationToken.None;
        var data=new SingerCredits.Evidence();
        string good="we sail across the ocean before the sun comes up";
        var w=good.Replace("ocean","fiction,").Split(' ');
        var keep=new bool[w.Length];
        var baseline=new Arrangement{Words=new[]{new PartWord{Text="one",Start=1,End=2},new PartWord{Text="two",Start=2,End=3},new PartWord{Text="three",Start=3,End=4}}};
        var manual=baseline.Copy();manual.Words[0].Text="legacy";
        manual.Edit(1,"two",2,3,5);manual.Words[2].Manual=true;
        Check(SingerCredits.Protected(manual,baseline).SequenceEqual(new[]{true,true,false}),"legacy edit and manual singer protection");
        data.Add("one",good);data.Add("one","[00:00.00] "+good);
        Check(data.Compare(w,keep,ct).Changed==0,"duplicate source");
        data.Add("two","[Verse: Ana]\n"+good);
        keep[4]=true;Check(data.Compare(w,keep,ct).Changed==0,"edited");
        keep[4]=false;Check(data.Compare(w,keep,ct).Changed==1&&w[4]=="ocean,","correction");
        data.Add("three",good.Replace("ocean","mountain"));w[4]="fiction";
        Check(data.Compare(w,keep,ct).Changed==0,"disagreement");
        var chorus="first we come around so what you choose in spring today";
        string song=chorus+" again "+chorus+" so I can smile";
        var repeats=song.Split(' ');
        var multiple=new SingerCredits.Evidence();
        multiple.Add("publisher",song);
        multiple.Add("first",song.Replace("so what","sow what"));
        multiple.Add("second",song.Replace("so what","sow what"));
        Check(multiple.Compare(repeats,new bool[repeats.Length],ct).Changed==2&&repeats.Count(x=>x=="sow")==2&&repeats.Count(x=>x=="so")==1,"repeated two-thirds correction");
        var punctuation=new SingerCredits.Evidence();
        var typo="Theres a new idea waiting under the tree";
        punctuation.Add("one",typo);
        punctuation.Add("two",typo.Replace("Theres","there's"));
        punctuation.Add("three",typo.Replace("Theres","There’s"));
        var fix=typo.Split(' ');
        Check(punctuation.Compare(fix,new bool[fix.Length],ct).Changed==1&&fix[0]=="There’s","contraction correction");
        Check(!SingerCredits.HasLabel("merch store: https://example.org\nLyrics:\n"+typo),"bad credit");
        var source=new SingerCredits.Evidence();
        var p=new Singlight.Project{Artist="Ana/Ben",Title="R.I.P. (feat. Ben)",Duration=200};
        Singlight.Lyrics.GatherCredits(p,ct,(url,t)=>{
            if(url.Contains("/Ana-rip-lyrics"))return "<div data-lyrics-container='true'>"+good+"</div>";
            if(url.Contains("lirik.web.id"))return "<h1>Lirik Lagu Ana R I P</h1>"+good+"</article>";
            throw new System.IO.IOException();
        },source.Add);
        Check(source.Compare(w,keep,ct).Changed==1,"unlabelled fallback");
        string he="אור חדש מעל העיר עוד מעט יאיר הבוקר";
        var h=(he+" "+he.Replace("העיר","טעות")).Split(' ');
        var repeat=new SingerCredits.Evidence();
        foreach(var site in new[]{"a","b"})repeat.Add(site,he+"\n"+he);
        Check(repeat.Compare(h,new bool[h.Length],ct).Changed==1&&h[11]=="העיר","repeat");
        Check(repeat.Compare(w,keep,ct).Sources==0,"wrong track");
        try{repeat.Compare(h,new bool[h.Length],new CancellationToken(true));throw new Exception("cancel");}catch(OperationCanceledException){}
        Console.WriteLine("PASS online word checks, plain provider fallback, conflict, duplicates, edited words, Hebrew repeats, wrong song and cancellation");
    }
    internal static void Run(){
        WordChecks();
        const int r=48000;
        var a=new Arrangement{Words=new[]{
            new PartWord{Text="You",Start=.15,End=.78,Role=PartRole.Me},
            new PartWord{Text="and",Start=1,End=1.6,Role=PartRole.Backing,BreakBefore=true},
            new PartWord{Text="me",Start=2,End=2.9,Role=PartRole.Me,Row=1}}};
        var original=a.Copy();
        a.Swap(0,2);
        Check(a.Words[0].Role==PartRole.Backing&&a.Words[1].Role==PartRole.Me&&a.Words[1].BreakBefore&&a.Words.All(w=>w.Manual),"swap");
        a.Swap(0,2);a.Swap(2,2);
        Check(a.Words[2].Role==PartRole.Backing&&a.Words[0].Role==PartRole.Me&&a.Words[2].Start==2,"selection");
        a=original.Copy();
        var first=new float[3*r];var second=new float[first.Length];
        var reference=new PartAudio{Music=new float[first.Length*2],Lead=new float[first.Length*2],Backing=new float[first.Length*2],Shared=true};
        var notes=Enumerable.Repeat((byte)116,150).ToArray();
        for(int i=0;i<first.Length;i++){
            double t=i/(double)r;
            float voice=(float)(.16*Math.Sin(2*Math.PI*223*t+.16*Math.Sin(2*Math.PI*5*t)));
            first[i]=i<r?0:voice;second[i]=i>=2*r?0:voice;
            float harmony=(float)(.072*Math.Cos(2*Math.PI*330*t));
            for(int ch=0;ch<2;ch++){
                reference.Music[i*2+ch]=(float)(.13*Math.Sin(2*Math.PI*100*t));
                reference.Lead[i*2+ch]=(float)(voice*(.62+.54*Math.Sin(2*Math.PI*3*t)));
                reference.Backing[i*2+ch]=ch==0?harmony:-harmony;
            }
        }
        reference.Shape=new ReferenceSound(reference,CancellationToken.None);
        var plan=new PartPlan(a,0,true,reference);
        var mixed=reference.Render(plan);
        Check(mixed[20024]==reference.Music[20024],"normal Me must be instrumental");
        a.Words[0].Group=3;
        var together=reference.Render(new PartPlan(a,0,true,reference));
        Check(together[20024]!=mixed[20024]&&Math.Abs(together[20024]+together[20025]-2*mixed[20024])<.000001,"joint voice, no centered lead");
        reference.Shared=false;
        var split=reference.Render(new PartPlan(a,0,false,reference));
        Check(Math.Abs(split[20024]-reference.Music[20024]-reference.Backing[20024])<.000001,"imported second voice");
        var current=new KeptVocal{File="song",Raw=first};var other=new KeptVocal{File="song",Raw=second};
        var pass=TakeComp.Combine(current,new[]{other},a,notes);
        Check(pass.Replaced==1&&pass.Checked==2&&pass.Samples[20024]==second[20024]&&first[20024]==0&&pass.Samples.Skip(r).SequenceEqual(first.Skip(r)),"best phrases");
        other.Key=1;
        Check(TakeComp.Combine(current,new[]{other},a,notes).Samples.SequenceEqual(first),"cross-key isolation");
        other.Key=0;other.File="wrong";
        Check(TakeComp.Combine(current,new[]{other},a,notes).Replaced==0,"cross-song isolation");
        Console.WriteLine("PASS role swap, selection, timing, overlap protection and reversible same-key phrase selection");
        var settings=new Settings{Guide=notes,SongGuide=notes,Shape=reference.Shape,Parts=plan,Trim=false,Reduction=0,AutoTiming=false};
        settings.Fx.Rebuild=100;settings.Fx.Blend=0;
        var raw=(float[])first.Clone();var music=reference.Music;
        settings.Tune=0;var plain=Master.Render(raw,music,settings,n=>{});
        settings.Tune=100;var tuned=Master.Render(raw,music,settings,n=>{});
        Check(Difference(plain.Vocal,tuned.Vocal)>.001,"pitch masked by legacy repair");
        settings.Fx.Follow=85;var follow=Master.Render(raw,music,settings,n=>{});
        Check(Difference(follow.Vocal,tuned.Vocal)>.002&&first.SequenceEqual(raw),"reference dynamics");
        settings.Fx.Blend=92;var match=Master.Render(raw,music,settings,n=>{});
        Check(match.Vocal.SequenceEqual(follow.Vocal)&&Difference(match.Mix,follow.Mix)>.001,"match only in Mix");
        var feed=new LiveFeed(raw,music,match,true,r);
        var block=feed.Process(r,settings,match);feed.Close();
        Check(block.Channels==2&&block.Start==r,"reference live feed");
        settings.Bypass=true;
        Check(Master.Render(raw,music,settings,n=>{}).Vocal.SequenceEqual(raw),"dry path");
        settings.Bypass=false;settings.Fx.Wet=0;
        Check(Master.Render(raw,music,settings,n=>{}).Vocal.SequenceEqual(raw),"zero wet");
        settings.Fx.Wet=100;settings.Shape=null;settings.SongGuide=settings.Guide=null;
        var missing=Master.Render(raw,music,settings,n=>{});
        settings.Fx.Follow=0;
        Check(missing.Mix.SequenceEqual(Master.Render(raw,music,settings,n=>{}).Mix),"no reference");
        settings.Shape=reference.Shape;settings.Fx.Follow=100;settings.SongGuide=settings.Guide=notes;
        var silent=Master.Render(new float[raw.Length],music,settings,n=>{});
        Check(silent.Vocal.All(x=>x==0),"reference leaked into silence");
        settings.Fx.GlobalMix();
        Check(settings.Fx.Fix==100&&settings.Fx.Rebuild==0&&settings.Fx.Follow==100,"legacy settings");
        Console.WriteLine("PASS pitch independence, reference, mix routing, live preview, silence, missing reference, dry and old presets");
    }
 }
}
