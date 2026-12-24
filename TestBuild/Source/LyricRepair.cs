using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;

namespace Singlight {
 public static partial class Lyrics {
    // Optional timing profiles contain line boundaries, never lyrics or audio.
    internal class CueSheet {
        public bool followAudio{get;set;}
        public string[] aliases{get;set;}
        public string cueKey{get;set;} public string fullKey{get;set;}
        public int repeatWord{get;set;} public int repeatLength{get;set;}
        public string digest{get;set;} public string audioHash{get;set;}
        public string sourceKey{get;set;} public int[] sourceOffsets{get;set;}
        public string artist{get;set;} public string title{get;set;} public string video{get;set;}
        public double duration{get;set;} public double[] starts{get;set;}
        public double[] stops{get;set;} public int[] counts{get;set;} public double[][] onsets{get;set;}
        public string Url{get{return "https://www.youtube.com/watch?v="+video;}}
    }
    static readonly Lazy<CueSheet[]> Sheets=new Lazy<CueSheet[]>(()=>{
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("CueSheets.json"))
        using(var reader=new StreamReader(stream))return Studio.Json().Deserialize<CueSheet[]>(reader.ReadToEnd());
    });
    internal static CueSheet Profile(Project p){
        foreach(var s in Sheets.Value){
            if(!Regex.IsMatch(s.video,@"^[\w-]{11}$")||Math.Abs(p.Duration-s.duration)>(s.followAudio?3:.399999))continue;
            if(s.audioHash!=null&&s.audioHash==p.Hash)return s;
            string title=BaseTitle(p.Title),artist=p.Artist;
            if(s.followAudio){
                title=Regex.Replace(title,@"(?i)\s*\(\d+\)$","").Trim();
                // Downloaders can append both a feature credit and a video label.
                // Preserve release identifiers such as "live", "edit" and "remix".
                for(int k=0;k<3;k++)title=BaseTitle(title);
                artist=Regex.Replace(artist??"", @"(?i)\s+-\s+Topic\s*$","").Trim();
                var m=Regex.Match(title,@"^(.+?)\s*[-\u2013\u2014]\s+(.+)$");
                if(m.Success&&Same(m.Groups[1].Value,s.artist)){
                    title=m.Groups[2].Value;
                    if(String.IsNullOrWhiteSpace(artist))artist=s.artist;
                }
                if(s.video=="KuenrrB5D30"&&Same(title,"What Happy Feels Like"))title=s.title;
                if(Same(title,s.title)&&(String.IsNullOrWhiteSpace(artist)||Same(artist,"Unknown Artist")||
                    s.aliases!=null&&s.aliases.Any(a=>SharedArtist(artist,a))))return s;
                if(Same(title,s.artist)&&Same(artist,s.title))return s;
            }
            if(Same(title,s.title)&&SharedArtist(artist,s.artist))return s;
        }
        return null;
    }
    // Count across timed rows: a single decoder loop may be split into
    // many short lines. Never penalize a chorus for repeating elsewhere.
    internal static IEnumerable<Tuple<int,int>> VocalLoops(List<Line> lines){
        var bad=new bool[lines.Count];
        int first=0,last=0,run=0;string prior=null;
        Action finish=()=>{
            if(run>=16&&(run>=40||run>3*(lines[last].B-lines[first].A)))
                for(int j=first;j<=last;j++)bad[j]=true;
            run=0;prior=null;
        };
        for(int i=0;i<lines.Count;i++){
            var line=lines[i];
            if(line==null||line.Check=="Edited"||line.Check=="Restored"){finish();continue;}
            if(run>0&&line.A-lines[last].B>1)finish();
            if(Regex.IsMatch(line.Text??"",@"(?i)(\p{L})\1{11,}"))bad[i]=true;
            foreach(var token in Words(line.Text??"",0)){
                if(token.Key!=prior){finish();first=i;prior=token.Key;}
                last=i;run++;
            }
        }
        finish();
        for(int i=0;i<bad.Length;i++){
            if(!bad[i])continue;
            int start=i;
            while(i+1<bad.Length&&bad[i+1]&&lines[i+1].A-lines[i].B<=1)i++;
            yield return Tuple.Create(start,i);
        }
    }
    internal static bool Filler(string text){
        return Regex.IsMatch(text??"",@"(?i)\b(thanks? (you )?for watching|thank you for watching|please like and subscribe|subtitles by|hope you enjoyed this video)\b|^\s*the end[.! ]*$");
    }
    internal static bool Sparse(Line l){
        int n=Regex.Matches(l.Text??"","\\S+").Count;
        return Filler(l.Text)||(l.B-l.A>7.5&&n<=2)||(l.B-l.A>12&&n<=5)||Regex.IsMatch(l.Text??"",@"(?i)^\s*(the end|thanks? for watching|subscribe|subtitles by .*)[.! ]*$");
    }
    static string Flag(Project p,string message){
        foreach(var l in p.Lines)if(Sparse(l))l.Check="Review";
        return message;
    }
    internal static bool NeedsReview(Project p){
        return p.Lines.Count==0||p.Lines.Any(Sparse)||p.Lines.Any(l=>l.Check=="Gap")||p.Lines.Count(x=>x.Check=="Review")>=p.Lines.Count*.33||
            (Profile(p)!=null&&p.LyricSource==null&&!p.Lines.Any(x=>x.Check=="Synced"))||
            (p.Duration>=60&&p.Lines.Sum(x=>x.Text.Length)<p.Duration*.55);
    }
    internal const string LyricsHeader=@"(?im)^[ \t]*(?:(?:(?:official|song)[ \t]+)?lyrics|מילים:|מילות השיר)[ \t]*[:\-\u2013\u2014\uff1a]?[ \t]*\r?$";
    static bool SectionCue(string text){
        return Regex.IsMatch(text??"", @"(?i)^(?:repeat[ \t]+)?(?:chorus|verse|bridge|pre[ -]?chorus|refrain|פזמון(?: חוזר)?|בית|גשר)(?:[ \t]+(?:x[ \t]*)?\d+)?[ \t]*:?$");
    }
    internal static string[] CleanSheet(string content){
        string text=content.Replace("\r","").Replace("\u200b","").Trim('\uFEFF',' ','\n');
        Match heading=Regex.Match(text,LyricsHeader);
        if(heading.Success)text=text.Substring(heading.Index+heading.Length);
        var rows=new List<string>();
        foreach(var raw in text.Split('\n')){
            string row=Regex.Replace(raw,@"\s+"," ").Trim();
            if(row==""||Regex.IsMatch(row,@"^\[[^\]]+\]$"))continue;
            if(Regex.IsMatch(row,@"(?i)^(#\w|https?://|©|℗|credits:|(?:מילים ולחן|לחן|עיבוד|ביצוע|הפקה מוזיקלית)\s*:|follow us\b)"))break;
            if(!Regex.IsMatch(row,@"[\p{L}\p{N}]"))continue;
            rows.Add(row);
        }
        return rows.ToArray();
    }
    // Only use publisher IDs from the embedded timing profiles.
    internal static string Description(string html){
        var m=Regex.Match(html,@"""shortDescription""\s*:\s*(""(?:[^""\\]|\\.)*"")",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
        if(!m.Success)throw new InvalidDataException();
        string text=Studio.Json().Deserialize<string>(m.Groups[1].Value);
        if(!Regex.IsMatch(text,LyricsHeader)){
            text=VerifiedBlock(text);
            if(text==null)throw new InvalidDataException();
        }
        return text;
    }
    internal static string Publisher(CueSheet sheet,System.Threading.CancellationToken token=default(System.Threading.CancellationToken)){
        try{return ReadPublisher(sheet,token);}
        catch(Exception){
            token.ThrowIfCancellationRequested();
            if(sheet.sourceOffsets!=null){
                try{return YouTube.PublisherDescription(sheet.Url,token);}
                catch(Exception){token.ThrowIfCancellationRequested();return null;}
            }
            if(sheet.video=="KuenrrB5D30"&&sheet.followAudio){
                foreach(var url in new[]{
                    "https://www.lyricsbull.com/happy-feels-like-lyrics-ninth-key-ekoh/",
                    "https://tfaparty.com/lyrics/ninth-key-ninth-key-happy-feels-like-KuenrrB5D30",
                    "https://lyricstranslate.com/en/ninth-key-happy-feels-lyrics",
                    "https://music.bugs.co.kr/track/132954335"}){
                    token.ThrowIfCancellationRequested();
                    try{
                        var verified=AlternateRows(sheet,FetchText(url,token));
                        if(Fits(sheet,verified))return String.Join("\n",verified);
                    }catch(Exception){token.ThrowIfCancellationRequested();}
                }
            }
            if(sheet.video=="s8oMtypgXOs"&&sheet.followAudio){
                try{
                    const string url="https://www.lyricsbull.com/dark-time-sunshine-lyrics-ninth-key-ekoh-lo-spirit/";
                    var backup=AlternateRows(sheet,FetchText(url,token));
                    if(Fits(sheet,backup))return String.Join("\n",backup);
                }catch(Exception){token.ThrowIfCancellationRequested();}
            }
            if(!YouTube.Configured)throw;
            string text=YouTube.PublisherDescription(sheet.Url,token);
            if(String.IsNullOrWhiteSpace(text))throw;
            var rows=ProfileRows(sheet,CleanSheet(text));
            if(!Fits(sheet,rows))throw new InvalidDataException();
            return String.Join("\n",rows);
        }
    }
    static string ReadPublisher(CueSheet sheet,System.Threading.CancellationToken token){
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        var q=(HttpWebRequest)WebRequest.Create(sheet.Url);
        q.UserAgent="SinglightStudio/2.20 (https://antonbwxp-blip.github.io/Singlight/)";
        q.Timeout=10000;q.ReadWriteTimeout=9000;q.AllowAutoRedirect=false;
        q.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
        using(token.Register(q.Abort))
        using(var resp=q.GetResponse())
        using(var reader=new StreamReader(resp.GetResponseStream(),Encoding.UTF8)){
            var sb=new StringBuilder();char[] buf=new char[16384];int n;
            while((n=reader.Read(buf,0,buf.Length))>0){
                sb.Append(buf,0,n);if(sb.Length>6000000)throw new InvalidDataException();
            }
            string description=Description(sb.ToString());
            VoiceRoom.SingerCredits.Capture(sheet.artist,sheet.title,description);
            var rows=ProfileRows(sheet,CleanSheet(description));
            if(!Fits(sheet,rows))throw new InvalidDataException();
            return String.Join("\n",rows);
        }
    }
    static bool Fits(CueSheet s,string[] rows){
        return s!=null&&(s.digest==null||Digest(rows)==s.digest)&&rows.Length==s.counts.Length&&rows.Select((t,i)=>Math.Abs(Words(t,0).Count()-s.counts[i])).Sum()<=3;
    }
    static double Weight(string s){return Math.Sqrt(Math.Max(1,Key(s).Length));}
    // Map each reference row to a reliable onset, then interpolate only the spans
    // missing from the transcript. Long silent gaps should remain empty.
    static string Rebuild(Project p,string[] sheet,List<Word> spoken,List<Word> words,int[] map,string source,bool replace){
        if(sheet.Length==0||sheet.Any(s=>s.Length>180)){if(!replace)return null;throw new Exception("Copy one lyric per line, up to 180 characters each.");}
        var offsets=new List<int>();int pos=0;
        foreach(string row in sheet){offsets.Add(pos);pos+=Words(row,0).Count();}
        offsets.Add(pos);if(pos!=words.Count||pos==0)return null;
        if(Enumerable.Range(0,sheet.Length).Any(i=>offsets[i]==offsets[i+1])){if(!replace)return null;throw new Exception("Check for empty lines or symbols in the copied lyrics.");}
        int[] found=Enumerable.Repeat(-1,pos).ToArray();
        for(int i=0;i<map.Length;i++)if(map[i]>=0&&spoken[i].Key==words[map[i]].Key)found[map[i]]=i;
        int total=found.Count(i=>i>=0),n=sheet.Length;
        var profile=Profile(p);
        bool guided=replace&&profile!=null&&!profile.followAudio&&Fits(profile,sheet)&&(spoken.Count<12||total>=Math.Min(spoken.Count,pos)*.26);
        if(!replace&&(n<5||total<Math.Max(12,Math.Max(spoken.Count,pos)*.53)||pos<spoken.Count*.84||pos>spoken.Count*1.65))return null;
        if(replace&&!guided&&spoken.Count>=12&&total<Math.Min(spoken.Count,pos)*.21)
            throw new Exception("Too few matching words. Check the song and copy the complete lyrics, including repeated sections.");
        double left=p.Lines.Count==0?0:p.Lines.First().A,right=p.Lines.Count==0?p.Duration:p.Lines.Last().B;
        if(right-left<n*.16)throw new Exception("Too many lines for this recording. Check the text and times.");
        double[] at=Enumerable.Repeat(-1.0,n+1).ToArray(),mass=new double[n+1];
        var anchored=new bool[n];at[n]=right;at[0]=left;int last=0;
        for(int r=0;r<n;r++){
            int a=offsets[r],b=offsets[r+1],count=b-a;
            mass[r+1]=mass[r]+Math.Max(2,words.Skip(a).Take(count).Sum(w=>Weight(w.Key)));
            if(count==0)continue;
            int hits=found.Skip(a).Take(count).Count(x=>x>=0);
            if(hits<Math.Min(2,count)||count==1&&words[a].Key.Length<4)continue;
            int first=found[a];
            if(first<0){
                // Recover a misheard initial word only when bounded by matching
                // neighbors and a contiguous run of words on the same phrase.
                int skip=1;
                while(skip<count&&found[a+skip]<0)skip++;
                if(skip>2||skip+1>=count||found[a+skip+1]!=found[a+skip]+1)continue;
                first=found[a+skip]-skip;
                if(first<0||spoken[first+skip].Time-spoken[first].Time>1.1*skip)continue;
                int prior=a-1;while(prior>=0&&found[prior]<0)prior--;
                if(prior>=0&&found[prior]>=first)continue;
                if(prior<0||found[prior]+a-prior!=first){
                    if(!p.Lines.Any(l=>Math.Abs(l.A-spoken[first].Time)<.05))continue;
                }
            }
            var start=spoken[first].Time;
            if((r==0&&start>right-.17*n)||(r>0&&start-at[last]<.17*(r-last))||right-start<.17*(n-r))continue;
            if(start-left>(right-left)*.2&&r==0)continue;
            at[r]=start;anchored[r]=true;last=r;
        }
        if(!replace&&(anchored.Count(x=>x)<Math.Max(4,n*.42)||!anchored.Take(2).Any(x=>x)||!anchored.Skip(n-2).Any(x=>x)))return null;
        if(guided){for(int i=0;i<n;i++)at[i]=profile.starts[i];}
        else for(int a=0;a<n;){
            int b=a+1;while(b<n&&at[b]<0)b++;
            for(int i=a+1;i<b;i++){
                double f=(mass[i]-mass[a])/(mass[b]-mass[a]);
                double t=at[a]+(at[b]-at[a])*f;
                var local=p.Lines.Where(l=>!Sparse(l)&&Math.Abs(l.A-t)<.75).OrderBy(l=>Math.Abs(l.A-t)).FirstOrDefault();
                if(local!=null)t=local.A;
                at[i]=Math.Max(at[i-1]+.15,Math.Min(at[b]-.15*(b-i),t));
            }
            a=b;
        }
        var result=new List<Line>();
        for(int r=0;r<n;r++){
            double start=at[r],stop=guided?profile.stops[r]:Math.Min(at[r+1],start+Math.Min(10,Math.Max(3.4,1.12*(offsets[r+1]-offsets[r]))));
            var near=p.Lines.OrderBy(l=>Math.Abs(l.A-start)).FirstOrDefault();
            if(!guided){
                var tail=p.Lines.LastOrDefault(l=>l.A>=start-.15&&l.A<stop&&l.B<=stop&&l.B>start+.25);
                if(tail!=null&&stop-tail.B>.55&&(!Sparse(tail)&&tail.B>=start+.6*(stop-start)||anchored[r]&&anchored.ElementAtOrDefault(r+1)))stop=tail.B;
            }
            int begin=offsets[r],size=offsets[r+1]-begin,hits=0;
            var marks=new double[size];int prev=0;
            for(int k=0;k<=size;k++){
                double f=1;
                if(k<size){
                    int j=found[begin+k];if(j<0)continue;
                    f=(spoken[j].Time-start)/(stop-start);
                    if(f<-.1||f>=1)continue;
                    hits++;if(k==0||f<=marks[prev]+.01||f>.99)continue;
                    marks[k]=f;
                }
                for(int j=prev+1;j<k;j++)marks[j]=marks[prev]+(f-marks[prev])*(j-prev)/(k-prev);
                prev=k;
            }
            if(guided&&profile.onsets!=null&&r<profile.onsets.Length&&profile.onsets[r].Length==size)
                marks=profile.onsets[r].Select(t=>(t-start)/(stop-start)).ToArray();
            var line=new Line(start,stop,sheet[r]){Singer=near==null?1:near.Singer,Marks=marks,Check=anchored[r]&&hits>=size*.65?"Aligned":"Review"};
            result.Add(line);
        }
        Studio.Check(new Project{Lines=result,Duration=p.Duration});
        p.Lines=result;
        return source+" | "+n+" complete lines. "+result.Count(x=>x.Check=="Review")+" estimated starts to review. Check sync before saving.";
    }
 }
}
