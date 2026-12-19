using System;
using System.Linq;
using System.Collections.Generic;

namespace Singlight {
 public static partial class Lyrics {
    // When almost no words were detected, a matching timed edition is still
    // useful in the preview. It never counts as a verified lyric source.
    static bool KeepPreviewClock(Project p,Record r){
        if(p.TimingPreview!=null||p.Lines==null||p.Lines.Where(l=>l!=null&&!Sparse(l)).Sum(l=>Words(l.Text,0).Count())>=12||
           !r.duration.HasValue||Math.Abs(p.Duration-r.duration.Value)>2.1||
           String.IsNullOrWhiteSpace(r.syncedLyrics)||r.syncedLyrics.Length>100000||
           !Same(BaseTitle(r.trackName),BaseTitle(p.Title))||!SharedArtist(r.artistName,p.Artist))return false;
        try{
            var lines=Studio.ImportText(r.syncedLyrics,p.Duration+1);
            if(lines.Count<5||lines.Count>700||lines.First().A>p.Duration*.32||lines.Last().A<p.Duration*.55||
               lines.Any(l=>l.A>p.Duration-.10||SectionCue(l.Text)||Filler(l.Text)))return false;
            foreach(var l in lines){l.B=Math.Min(l.B,p.Duration);l.Check="Review";}
            Studio.Check(new Project{Lines=lines,Duration=p.Duration});
            p.TimingPreview=lines;return true;
        }catch(Exception){return false;}
    }
    // Compare complete references. Each provider has one vote, even if it
    // answered several attempts. Never replace a lyric with a speech guess.
    sealed class Reading {
        public string Name;
        public string[] Rows;
        public Word[] Tokens;
        public List<Word> Heard;
        public int[] OnRecording,Starts;
        public List<Line> Lines;
        public HashSet<string> Sources=new HashSet<string>();
        public HashSet<int> Supported=new HashSet<int>();
        public HashSet<int> Disputed=new HashSet<int>();
        public bool[] Repeat;
        public int Repeats,Matches;
        public bool Clock;
        public double Score;
    }
    static Reading ReadCandidate(Project p,Project catalog,string name,string text,bool hebrew){
        if(String.IsNullOrWhiteSpace(text)||text.Length>100000)return null;
        var rows=hebrew?HebrewRows(text):CleanSheet(text);
        if(rows==null||rows.Length<4||rows.Length>700||rows.Any(l=>l.Length>180||SectionCue(l)||Filler(l)))return null;
        List<Word> heard;Word[] words;int[] map;
        if(!RecordingEvidence(p,rows,out heard,out words,out map))return null;
        var result=new Reading{Name=name,Rows=rows,Tokens=words,Heard=heard,OnRecording=map,
            Matches=map.Count(i=>i>=0),Starts=new int[rows.Length+1],Repeat=new bool[rows.Length]};
        for(int i=0;i<rows.Length;i++){
            int count=Words(rows[i],0).Count();
            if(count==0)return null;
            result.Starts[i+1]=result.Starts[i]+count;
        }
        if(result.Starts.Last()!=words.Length)return null;
        var trial=CloneDraft(p);
        string body=String.Join("\n",rows);
        if(name=="LRCLIB"&&catalog.Lines!=null&&catalog.Lines.Count==rows.Length&&
            (hebrew||catalog.Lines.Any(l=>l.Check=="Synced"))){
            var reverse=Enumerable.Repeat(-1,heard.Count).ToArray();
            for(int i=0;i<map.Length;i++)if(map[i]>=0)reverse[map[i]]=i;
            var cues=catalog.Lines.Select((l,i)=>new Line(l.A,l.B,rows[i])).ToList();
            result.Clock=Synced(trial,cues,heard,words.ToList(),reverse,name)!=null;
        }
        if(!result.Clock)Compare(trial,body,name,false,true);
        Studio.Check(trial);
        if(!FullText(trial,body)||trial.Lines.Count!=rows.Length||trial.Lines.Any(l=>l.B-l.A>12))return null;
        int strong=trial.Lines.Count(l=>l.Check=="Synced"||l.Check=="Aligned");
        if(strong<Math.Max(3,rows.Length*.38))return null;
        result.Lines=trial.Lines;
        result.Score=2.0*result.Matches/(heard.Count+words.Length)+.09*strong/rows.Length+(result.Clock?.075:0);
        return result;
    }
    // Find matching verse openings, then compare the saved vocal contours over
    // whole phrases. A tune may be transposed between repetitions. Require
    // word anchors at both occurrences before using the melody as evidence.
    static void CheckRepetitions(Project p,Reading r){
        if(String.IsNullOrEmpty(p.PitchGuide))return;
        var openings=new Dictionary<string,List<int>>();
        int budget=48;
        for(int i=0;i<r.Rows.Length-1&&budget>0;i++){
            int first=r.Starts[i];
            if(first+3>=r.Tokens.Length)break;
            string key=String.Join(" ",r.Tokens.Skip(first).Take(3).Select(w=>w.Key));
            List<int> prior;
            if(!openings.TryGetValue(key,out prior))openings[key]=prior=new List<int>();
            foreach(int j in prior.Take(4)){
                if(r.Repeat[i]||budget<=0)break;
                int limit=Math.Min(15,Math.Min(i-j,r.Rows.Length-i)),last=0,agree=0,all=0;
                for(int k=0;k<limit;k++){
                    int v=r.Starts[i+k],u=r.Starts[j+k];
                    int n=r.Starts[i+k+1]-v,m=r.Starts[j+k+1]-u;
                    all+=Math.Max(n,m);
                    for(int t=0;t<Math.Min(n,m);t++)if(r.Tokens[v+t].Key==r.Tokens[u+t].Key)agree++;
                    if(agree>=all*.77&&agree>=6)last=k+1;
                    if(all>10&&agree<all*.55)break;
                }
                for(int k=last;k>=2&&budget>0;k--){
                    double a=r.Lines[j].A,b=j+k<r.Lines.Count?r.Lines[j+k].A:r.Lines.Last().B;
                    double c=r.Lines[i].A,d=i+k<r.Lines.Count?r.Lines[i+k].A:r.Lines.Last().B;
                    if(Math.Min(b-a,d-c)<2.4||Math.Max(b-a,d-c)>Math.Min(b-a,d-c)*1.12)continue;
                    int x=r.Starts[j],y=r.Starts[i],n=r.Starts[j+k]-x,m=r.Starts[i+k]-y;
                    if(n<6||m<6||r.OnRecording.Skip(x).Take(n).Count(t=>t>=0)<Math.Max(2,n*.22)||
                       r.OnRecording.Skip(y).Take(m).Count(t=>t>=0)<Math.Max(2,m*.22))continue;
                    budget--;
                    if(!RepeatedVocal(p,a,b,c,d))continue;
                    for(int z=0;z<k;z++){r.Repeat[i+z]=true;r.Repeat[j+z]=true;}
                    r.Repeats++;break;
                }
            }
            prior.Add(i);
        }
    }
    // Score an omitted or substituted word only where the original vocal
    // timing also supports it. Never give a longer sheet an automatic bonus.
    static void CompareSide(Reading r,int[] relative){
        int row=0;
        for(int i=0;i<relative.Length;i++){
            if(relative[i]>=0)continue;
            while(row+1<r.Rows.Length&&i>=r.Starts[row+1])row++;
            int at=r.OnRecording[i];
            if(at>=0&&r.Heard[at].Time>=r.Lines[row].A-.65&&r.Heard[at].Time<=r.Lines[row].B+.55){
                r.Supported.Add(i);continue;
            }
            r.Disputed.Add(row);
        }
    }
    static void CompareReadings(Reading a,Reading b){
        int n=a.Tokens.Length,m=b.Tokens.Length;
        if((long)n*m>8000000||Math.Min(n,m)<.68*Math.Max(n,m))return;
        var map=AnchorMap(a.Tokens.ToList(),b.Tokens);
        int shared=map.Count(i=>i>=0);
        // Different beginnings/endings can mean a radio edit or a live take.
        if(map[0]!=0||map[m-1]!=n-1||shared<.84*Math.Min(m,n))return;
        if(shared<.87*Math.Max(m,n)&&a.Repeats==0&&b.Repeats==0)return;
        var back=Enumerable.Repeat(-1,n).ToArray();
        for(int i=0;i<m;i++)if(map[i]>=0)back[map[i]]=i;
        a.Sources.Add(b.Name);b.Sources.Add(a.Name);
        CompareSide(a,back);CompareSide(b,map);
    }
    // A site may print a chorus only once. A shortened sheet can corroborate
    // the rest of a longer one, but only where the missing block is a sung
    // repeat. Do not insert words or extrapolate a verse from melody alone.
    static void CheckShortSheet(Reading r,string provider,string body){
        if(r.Repeats==0||String.IsNullOrWhiteSpace(body)||body.Length>100000||
           r.Name==provider||r.Sources.Contains(provider))return;
        var shortForm=Words(String.Join(" ",CleanSheet(body)),0).ToArray();
        int n=r.Tokens.Length,m=shortForm.Length;
        if(m<16||m<n*.50||m>n-6||(long)m*n>8000000)return;
        var map=AnchorMap(r.Tokens.ToList(),shortForm);
        if(map.Count(x=>x>=0)<m*.94||map[0]!=0||map.Last()!=n-1)return;
        int last=-1,gaps=0;
        var heard=new List<int>();
        foreach(int match in map.Where(x=>x>=0)){
            if(match-last>5){
                int row=0,hits=0;
                for(int i=last+1;i<match;i++){
                    while(row+1<r.Rows.Length&&i>=r.Starts[row+1])row++;
                    if(!r.Repeat[row])return;
                    if(r.OnRecording[i]>=0){hits++;heard.Add(i);}
                }
                if(hits<Math.Max(3,(match-last-1)*.30))return;
                gaps++;
            }
            last=match;
        }
        if(gaps==0)return;
        r.Sources.Add(provider);
        foreach(int i in heard)r.Supported.Add(i);
    }
    static string CompareRecordings(Project p,Project catalog,string label,string israel,string video,string genius,string plain,string extra=null,bool expanded=false){
        if(p.Lines==null||p.Lines.Count<2)return null;
        bool he=HebrewTitle(p);
        var input=new[]{new{Name="LRCLIB",Text=catalog.Reference},new{Name="Nagnu",Text=he?label:null},
            new{Name="Shironet",Text=he?israel:null},new{Name="Genius",Text=genius},
            new{Name="Video description",Text=video},new{Name="Lyrics.ovh",Text=plain},new{Name="Lirik",Text=extra}};
        var candidates=new List<Reading>();
        foreach(var src in input){
            Reading r;
            try{r=ReadCandidate(p,catalog,src.Name,src.Text,he);}
            catch(Exception){continue;}
            if(r==null)continue;
            CheckRepetitions(p,r);
            foreach(var prior in candidates)CompareReadings(r,prior);
            candidates.Add(r);
        }
        foreach(var r in candidates){
            foreach(var src in input)CheckShortSheet(r,src.Name,src.Text);
            r.Score+=.035*r.Sources.Count+.015*Math.Min(3,r.Repeats)+
                Math.Min(.18,2.0*r.Supported.Count/r.Tokens.Length)-.025*r.Disputed.Count/r.Rows.Length;
        }
        // A single sheet can win only after the deeper pass and independent
        // confirmation across the full vocal, including both ends.
        var best=candidates.Where(r=>r.Sources.Count>0||
                (expanded&&candidates.Count==1&&r.Matches>=Math.Max(20,.76*Math.Max(r.Heard.Count,r.Tokens.Length))&&
                 r.Lines.Count(l=>l.Check=="Aligned"||l.Check=="Synced")>=r.Rows.Length*.70&&
                 r.OnRecording.Take(6).Any(t=>t>=0)&&r.OnRecording.Reverse().Take(6).Any(t=>t>=0))||
                (r.Clock&&r.Matches>=r.Tokens.Length*.64&&r.Lines.Count(l=>l.Check=="Synced")>=r.Rows.Length*.60))
            .OrderByDescending(r=>r.Score).ThenByDescending(r=>r.Matches).FirstOrDefault();
        if(best==null)return null;
        // If a competing source supplies additional words actually heard in
        // the gap, prefer it over a truncated but precisely timestamped copy.
        var richer=candidates.Where(r=>r.Sources.Contains(best.Name)&&r.Supported.Count>best.Supported.Count&&
            r.Matches>best.Matches&&r.Score>=best.Score-.09).OrderByDescending(r=>r.Supported.Count).FirstOrDefault();
        if(richer!=null)best=richer;
        foreach(int row in best.Disputed)best.Lines[row].Check="Review";
        p.Lines=best.Lines;
        p.LyricSource=best.Name+(best.Sources.Count>0?" + "+String.Join(" + ",best.Sources.OrderBy(s=>s)):"")+" + recorded vocals";
        return p.LyricSource+". "+best.Matches+" matching words. "+
          (best.Repeats>0?best.Repeats+" repeated sections matched by melody. ":"")+
          (best.Supported.Count>0?best.Supported.Count+" words supported by the recording where sources differ. ":"")+
          p.Lines.Count(l=>l.Check=="Review")+" lines to review.";
    }
 }
}
