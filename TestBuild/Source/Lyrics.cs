using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Linq;
using System.Net;
using System.Threading;
using System.Collections.Generic;

namespace Singlight {
 public class SongName {
    public string Artist,Title;
    public static SongName Parse(string path,string artist,string title){
        string file=Path.GetFileNameWithoutExtension(path);
        var reversed=Regex.Match(file,@"(?i)^SpotiDownloader\.com\s*-\s*(.+?)\s+-\s+(.+?)(?:\(\d+\))?$");
        file=Regex.Replace(file,@"(?i)^(?:(?:y2-?mate|vidssave)(?:\.\w+)?|spotisaver)\s*[-_]\s*","").Trim();
        file=Regex.Replace(file,@"(?i)\s*(?:\((?:spotisaver(?:\.net)?|official (?:music )?video|official audio|karaoke|instrumental)\)| - (?:karaoke|instrumental))\s*(?:\(\d+\))?$","").Trim();
        file=Regex.Replace(file,@"(?i)^Ninth Key[-\u2013\u2014]\s+","Ninth Key - ");
        int split=file.IndexOf(" - ",StringComparison.Ordinal);
        if(String.IsNullOrWhiteSpace(artist))artist=reversed.Success?reversed.Groups[2].Value:split>0?file.Substring(0,split):"";
        if(String.IsNullOrWhiteSpace(title))title=reversed.Success?reversed.Groups[1].Value:split>0?file.Substring(split+3):file;
        return new SongName{Artist=artist.Trim(),Title=title.Trim()};
    }
    public static SongName Read(string path){
        string a="",t="";
        try{
            var job=new Studio{Work=Path.GetDirectoryName(Path.GetFullPath(path))};
            string meta=job.FF("-protocol_whitelist file,pipe -i "+Studio.Q(Path.GetFullPath(path))+" -map_metadata 0 -f ffmetadata pipe:1");
            a=Regex.Match(meta,@"(?im)^artist=(.*)$").Groups[1].Value;
            t=Regex.Match(meta,@"(?im)^title=(.*)$").Groups[1].Value;
        }catch{}
        return Parse(path,a,t);
    }
    public static string Clean(string s){
        s=Regex.Replace(s??"",@"[<>:""/\\|?*\x00-\x1f]+"," ").Trim();
        s=Regex.Replace(s,@"\s+"," ");
        if(s.Length>94)s=s.Substring(0,Char.IsHighSurrogate(s[93])?93:94);
        s=s.TrimEnd(' ','.');
        if(Regex.IsMatch(s,@"(?i)^(?:con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|$)"))s="_"+s;
        return s.Length==0?"Untitled":s;
    }
    public static string Stem(string artist,string title){
        artist=String.IsNullOrWhiteSpace(artist)?"Unknown Artist":artist.Trim();
        if(artist.Length>45)artist=artist.Substring(0,Char.IsHighSurrogate(artist[44])?44:45).TrimEnd();
        return Clean(artist+" - "+(String.IsNullOrWhiteSpace(title)?"Untitled":title.Trim()));
    }
 }
 // Per-line estimates for alternating singers. Use robust medians across
 // voiced frames, then require separation between two repeatable clusters.
 internal static class Duet {
    class Sample {public Line Line;public double[] Features;public int Label;}
    static double Median(List<double> a){a.Sort();return a[a.Count/2];}
    static double Distance(double[] a,double[] b){double s=0;for(int i=0;i<a.Length;i++)s+=(a[i]-b[i])*(a[i]-b[i]);return s;}
    static double[] Center(IEnumerable<Sample> set){
        var items=set.ToArray();
        return Enumerable.Range(0,5).Select(i=>items.Average(v=>v.Features[i])).ToArray();
    }
    internal static double[] Measure(float[] pcm){
        var pitch=new List<double>();
        var bands=Enumerable.Range(0,4).Select(j=>new List<double>()).ToArray();
        double[] corr=new double[114];
        for(int t=176;t<pcm.Length-176;t+=320){
            double hz=VoiceRoom.Pitch.Detect(pcm,t,corr);if(hz<76||hz>720)continue;
            double sum=0;var energy=new double[4];
            // Smoothed spectrum in broad bands above the first harmonics.
            for(int bin=4;bin<60;bin++){
                double a=2*Math.Cos(2*Math.PI*bin/128),v=0,w=0;
                for(int j=t-64;j<t+64;j++){double z=pcm[j]+a*v-w;w=v;v=z;}
                double e=Math.Max(0,w*w+v*v-a*w*v);
                energy[bin<11?0:bin<22?1:bin<37?2:3]+=e;sum+=e;
            }
            pitch.Add(12*Math.Log(hz/220,2));
            for(int j=0;j<4;j++)bands[j].Add(Math.Log(.0005+energy[j]/(.00001+sum)));
        }
        if(pitch.Count<4)return null;
        return new[]{Median(pitch)/5,Median(bands[0])*.45,Median(bands[1])*.45,Median(bands[2])*.45,Median(bands[3])*.45};
    }
    public static bool Label(List<Line> lines,string path,CancellationToken cancel){
        var samples=new List<Sample>();
        using(var reader=new BinaryReader(File.OpenRead(path))){
            foreach(var line in lines){
                cancel.ThrowIfCancellationRequested();
                long pos=(long)(16000*line.A)*2;
                int count=(int)Math.Min(Math.Min(8000*(line.B-line.A),80000),(reader.BaseStream.Length-pos)/4);
                if(count<640)continue;
                reader.BaseStream.Position=pos;var pcm=new float[count];
                for(int j=0;j<count;j++)pcm[j]=(reader.ReadInt16()+reader.ReadInt16())/65536f;
                var features=Measure(pcm);
                if(features!=null)samples.Add(new Sample{Line=line,Features=features});
            }
        }
        int n=samples.Count;if(n<4)return false;
        var sorted=samples.OrderBy(v=>v.Features[0]).ToArray();
        var a=sorted[n/5].Features;var b=sorted[n-1-n/5].Features;
        for(int step=0;step<12;step++){
            foreach(var s in samples)s.Label=Distance(s.Features,a)<=Distance(s.Features,b)?1:2;
            var first=samples.Where(s=>s.Label==1).ToArray();var second=samples.Where(s=>s.Label==2).ToArray();
            if(Math.Min(first.Length,second.Length)<Math.Max(2,n*.12))return false;
            a=Center(first);b=Center(second);
        }
        double scatter=samples.Average(s=>Distance(s.Features,s.Label==1?a:b));
        double separation=Distance(a,b),register=Math.Abs(a[0]-b[0]);
        if(separation<Math.Max(1.55,scatter*4.25)||register<.7||(register<1.8&&separation-register*register<.28))return false;
        int lead=samples[0].Label;
        foreach(var s in samples)s.Line.Singer=s.Label==lead?1:2;
        return true;
    }
 }
 public static partial class Lyrics {
    public class Record {
        public long id{get;set;}
        public string artistName{get;set;} public string trackName{get;set;}
        public double? duration{get;set;} public string plainLyrics{get;set;}
        public string syncedLyrics{get;set;} public bool instrumental{get;set;}
    }
    static string Key(string s){return Regex.Replace((s??"").Normalize().ToLowerInvariant(),@"[^\p{L}\p{M}\p{N}]","");}
    static string Fold(string text){
        return Regex.Replace((text??"").ToLowerInvariant().Normalize(NormalizationForm.FormD),@"\p{Mn}","").Replace("ø","o").Replace("ł","l").Replace("æ","ae").Replace("œ","oe").Replace("ß","ss").Normalize();
    }
    static bool Same(string left,string right){return Key(Fold(left))==Key(Fold(right));}
    // A speech recognizer can loop a short phrase over an instrumental break.
    // Ignore only that loop and its clipped fragments, never a distinct verse.
    static bool MissingVerse(List<Line> lines,double left,double right){
        if(right-left<=3)return false;
        var inside=lines.Where(x=>x.A>left+.4&&x.A<right-.5&&
            (x.B<=right+.4||x.A<right-1.25)&&!Filler(x.Text)).ToList();
        if(inside.Count<2)return false;
        var nearby=lines.Where(x=>x.A>left-4&&x.A<right-.5&&x.B>left-1).Select(x=>Key(x.Text)).ToList();
        var loops=nearby.Where(s=>s.Length>=7).GroupBy(s=>s).Where(g=>g.Count()>=3).Select(g=>g.Key).ToList();
        return !inside.All(l=>loops.Any(s=>s==Key(l.Text) ||
            (Key(l.Text).Length>=5 && s.StartsWith(Key(l.Text),StringComparison.Ordinal))));
    }
    class Word {public string Raw,Key;public double Time;}
    static IEnumerable<Word> Words(string s,double t){
        foreach(Match m in Regex.Matches(s,@"\S+")){
            string k=Key(Regex.Replace(m.Value,@"[\u0591-\u05BD\u05BF\u05C1\u05C2\u05C4\u05C5\u05C7]",""));
            if(k!="")yield return new Word{Raw=m.Value,Key=k,Time=t};
        }
    }
    // A web timestamp counts only when aligned words in this recording agree.
    // Estimate a constant lead-in from distinct lyrics throughout the track.
    static double Median(IEnumerable<double> values){
        double[] a=values.OrderBy(x=>x).ToArray();
        return .5*(a[(a.Length-1)/2]+a[a.Length/2]);
    }
    static string Synced(Project p,List<Line> reference,List<Word> spoken,List<Word> words,int[] map,string source){
        if(reference==null||reference.Count<5||spoken.Count<12||words.Count<12)return null;
        int[] matches=Enumerable.Repeat(-1,words.Count).ToArray();
        int equal=0;
        for(int i=0;i<map.Length;i++)if(map[i]>=0&&words[map[i]].Key==spoken[i].Key){matches[map[i]]=i;equal++;}
        if(equal<Math.Max(10,Math.Max(spoken.Count,words.Count)*.41))return null;
        var shifts=new List<double>();var rows=new List<int>();var starts=new List<int>();int pos=0;
        for(int j=0;j<reference.Count;j++){
            var l=reference[j];int len=Words(l.Text,0).Count();starts.Add(pos);
            if(len>=2&&matches[pos]>=0&&matches.Skip(pos).Take(len).Count(x=>x>=0)>=Math.Min(3,len)){
                double d=spoken[matches[pos]].Time-l.A;
                if(Math.Abs(d)<=8){shifts.Add(d);rows.Add(j);}
            }
            pos+=len;
        }
        starts.Add(pos);
        if(shifts.Count<Math.Max(4,reference.Count*.23))return null;
        double mid=Median(shifts);
        var support=Enumerable.Range(0,shifts.Count).Where(i=>Math.Abs(shifts[i]-mid)<.78).ToList();
        if(support.Count<Math.Max(4,shifts.Count*.68)||rows[support.First()]>reference.Count*.31||rows[support.Last()]<reference.Count*.65)return null;
        double delta=Median(support.Select(i=>shifts[i]));
        if(Math.Abs(delta)<.21)delta=0;
        if(reference[0].A+delta<-.08||reference.Last().A+delta>p.Duration-.10||
           reference[0].A+delta>p.Lines[0].A+5||reference.Last().B+delta<p.Lines.Last().A-6)return null;
        // An incomplete reference must not erase a verse or the ending.
        for(int j=0;j+1<reference.Count;j++){
            double left=reference[j].B+delta,right=reference[j+1].A+delta;
            if(MissingVerse(p.Lines,left,right))return null;
        }
        var result=new List<Line>();
        for(int row=0;row<reference.Count;row++){
            var l=reference[row];int from=starts[row],end=starts[row+1],length=end-from;
            if(length==0||l.Text.Length>180)return null;
            double a=Math.Max(0,l.A+delta),b=Math.Min(p.Duration,l.B+delta);
            if(b-a<.10)return null;
            var near=p.Lines.OrderBy(x=>Math.Abs(x.A-a)).First();
            // The speech model often splits one web line into several phrases.
            // Shorten a line only if the complete final word is in this phrase.
            if(near.B>a+.3&&near.B<b&&b-near.B<2.2&&Math.Abs(near.A-a)<.45
                &&matches[end-1]>=0&&spoken[matches[end-1]].Time<near.B
                &&Key(near.Text)==Key(l.Text))b=near.B;
            int found=0;
            var marks=Enumerable.Repeat(-1.0,length).ToArray();marks[0]=0;
            for(int i=from;i<end;i++){
                if(matches[i]<0)continue;
                double t=spoken[matches[i]].Time;
                if(t<a-.62||t>b+.55)continue;
                found++;
                if(i>from&&t>a+.045*(i-from)&&t<b-.045*(end-i))marks[i-from]=(t-a)/(b-a);
            }
            for(int i=1,previous=0;i<=length;i++){
                if(i<length&&(marks[i]<0||(marks[i]-marks[previous])*(b-a)<.045*(i-previous)))continue;
                double stop=i==length?1:marks[i];
                for(int x=previous+1;x<i;x++)marks[x]=marks[previous]+(stop-marks[previous])*(x-previous)/(i-previous);
                previous=i;
            }
            var synced=new Line(a,b,l.Text){Marks=marks,Singer=near.Singer,Check=found>=Math.Min(2,length)?"Synced":"Review"};
            if(Math.Abs(near.A-a)<.45&&Key(l.Text)!=Key(near.Text))synced.Detected=near.Text;
            result.Add(synced);
        }
        Studio.Check(new Project{Duration=p.Duration,Lines=result});
        p.Lines=result;
        return source+" · "+support.Count+" timing matches. "+(delta==0?"":"Adjusted by "+delta.ToString("+0.00;-0.00",Studio.CI)+" s. ")+result.Count(l=>l.Check=="Review")+" lines to review.";
    }
    // Monotone word alignment handles different line breaks and repeated choruses.
    public static string Compare(Project p,string reference,string source,bool online=false,bool replace=false){
        if(replace&&Regex.IsMatch(reference,@"\[\d+:\d")){
            var imported=Studio.ImportText(reference,p.Duration);
            Studio.Check(new Project{Duration=p.Duration,Lines=imported});
            p.Lines=imported;return "Imported "+imported.Count+" timed lines. Check sync before saving.";
        }
        string[] sheet=CleanSheet(reference);
        if(replace){
            var known=Profile(p);
            if(known!=null&&known.followAudio){
                var confirmed=ArtistRows(known,sheet);
                if(confirmed.Length>0){
                    if(!FollowRecording(p,known,confirmed))throw new Exception("The verified text needs more matching audio. Try a timed LRC for this recording.");
                    return "Matched the artist's description to this recording. Preview before saving.";
                }
            }
            if(sheet.Any(SectionCue))throw new Exception("A repeat cue is missing its words. Use the full artist description or a timed LRC.");
        }
        if(replace||(online&&!Regex.IsMatch(reference,@"\[\d+:\d")))reference=String.Join("\n",sheet);
        var words=new List<Word>();var spoken=new List<Word>();var ranges=new List<int>();
        foreach(var line in p.Lines){
            ranges.Add(spoken.Count);
            var group=Words(line.Text,line.A).ToArray();
            bool precise=Timing.Valid(line,group.Length);
            for(int i=0;i<group.Length;i++)group[i].Time+=(line.B-line.A)*(precise?line.Marks[i]:i/(double)group.Length);
            spoken.AddRange(group);
        }
        ranges.Add(spoken.Count);
        List<Line> timed=null;
        if(Regex.IsMatch(reference,@"\[\d+:\d")){
            try{timed=Studio.ImportText(reference,p.Duration+8);}
            catch{timed=null;}
        }
        if(timed!=null){foreach(var row in timed)words.AddRange(Words(row.Text,row.A));}
        else foreach(string row in reference.Replace("\r","").Split('\n')){
            var m=Regex.Match(row,@"^\s*\[(\d+:\d{1,2}(?:[.,]\d+)?)\]\s*");
            string s=m.Success?row.Substring(m.Length):row;
            if(Regex.IsMatch(s,@"^\s*\[[^]]*\]\s*$"))continue;
            words.AddRange(Words(s,m.Success?Studio.Parse(m.Groups[1].Value):-1));
        }
        int n=spoken.Count,k=words.Count;
        if(online&&timed!=null&&timed.Count>=5&&n<12&&timed.Last().A<p.Duration-.1&&timed.Last().A>p.Duration*.58){
            var imported=Studio.ImportText(reference,p.Duration);
            foreach(var line in imported)line.Check="Review";
            Studio.Check(new Project{Duration=p.Duration,Lines=imported});
            p.Lines=imported;return source+" | Recording metadata matched. Verify all times against the audio.";
        }
        if((n==0&&!replace)||k==0||n>6000||k>6000||(long)n*k>10000000)return "No comparable text or song too long for automatic alignment.";
        int stride=k+1;
        var trace=new byte[(n+1)*stride];var prev=new double[stride];var next=new double[stride];
        for(int j=1;j<=k;j++)prev[j]=-j;
        for(int i=1;i<=n;i++){
            next[0]=-i;
            for(int j=1;j<=k;j++){
                var a=spoken[i-1];var b=words[j-1];
                bool same=a.Key==b.Key;
                double dt=b.Time<0?0:Math.Abs(a.Time-b.Time);
                double score=prev[j-1]+(same?3:-1.2)-Math.Min(5,Math.Max(0,dt-3)*.37);
                byte dir=0;
                if(prev[j]-1>score){score=prev[j]-1;dir=1;}
                if(next[j-1]-1>score){score=next[j-1]-1;dir=2;}
                trace[i*stride+j]=dir;next[j]=score;
            }
            var t=next;next=prev;prev=t;
        }
        var map=Enumerable.Repeat(-1,n).ToArray();
        for(int a=n,b=k;a>0&&b>0;){
            byte dir=trace[a*stride+b];
            if(dir==0){map[--a]=--b;}else if(dir==1)a--;else b--;
        }
        string matched=Synced(p,timed,spoken,words,map,source);
        if(matched!=null)return matched;
        if(timed==null&&(replace||online)){
            string rebuilt=Rebuild(p,sheet,spoken,words,map,source,replace);
            if(rebuilt!=null)return rebuilt;
        }
        int ok=0,edits=0;
        for(int row=0;row<p.Lines.Count;row++){
            Line l=p.Lines[row];int first=ranges[row],end=ranges[row+1],len=end-first;
            l.Check="Review";
            if(len==0||map[first]<0||map[end-1]<0)continue;
            int start=map[first],last=map[end-1],hits=0;
            for(int t=first;t<end;t++)if(map[t]>=0&&spoken[t].Key==words[map[t]].Key)hits++;
            int count=last-start+1;
            if((double)hits/Math.Max(len,count)<.68||(hits<3&&(hits!=len||hits!=count)))continue;
            if(words[start].Time>=0&&(words[start].Time>l.B+2||words[last].Time<l.A-6))continue;
            string suggestion=String.Join(" ",words.Skip(start).Take(count).Select(w=>w.Raw));
            if(suggestion.Length>180||suggestion.Length==0)continue;
            if(Key(l.Text)!=Key(suggestion)){
                // Never replace uncertain first or last words at line boundaries.
                if(words[start].Key!=spoken[first].Key||words[last].Key!=spoken[end-1].Key)continue;
                if(String.IsNullOrWhiteSpace(l.Detected))l.Detected=l.Text;
                if(count!=len)l.Marks=null;
                l.Text=suggestion;l.Check="Updated";edits++;
            }else l.Check="Match";
            ok++;
        }
        return source+"  ·  "+ok+"/"+p.Lines.Count+" matched, "+edits+" updated, "+(p.Lines.Count-ok)+" to review.";
    }
 }
}
