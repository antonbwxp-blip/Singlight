using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Audio=VoiceRoom.Audio;
using Pitch=VoiceRoom.Pitch;

namespace Singlight {
 internal class MatchInfo {
    internal SongName Name;
    internal double Score;
    internal string Reason;
    internal bool WebMatch;
    public override string ToString(){return Name.Artist+" - "+Name.Title+"     ·     "+Reason;}
 }
 internal class Recognition {
    internal string Words="",Note="";
    internal byte[] Melody;
    internal bool Searched;
    internal List<MatchInfo> Results=new List<MatchInfo>();
    internal MatchInfo Winner {
        get{
            if(Results.Count==0||Results[0].Score<.8)return null;
            return Results.Count==1||Results[0].Score-Results[1].Score>.09?Results[0]:null;
        }
    }
 }
 internal static class Identify {
    static HashSet<string> opened=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    internal static void Remember(Project p){
        if(p==null||String.IsNullOrWhiteSpace(p.Folder))return;
        lock(opened)opened.Add(p.PathFor("Song.singlight"));
    }
    static IEnumerable<string> Paths(){
        var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock(opened)files.UnionWith(opened);
        foreach(string root in new[]{VoiceRoom.Preferences.Data.Destination,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"Singlight")}.Distinct(StringComparer.OrdinalIgnoreCase)){
        try{
            if(Path.IsPathRooted(root)&&Directory.Exists(root)){
                foreach(string folder in Directory.EnumerateDirectories(root)){
                    try{
                        if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)continue;
                        var f=Path.Combine(folder,"Song.singlight");
                        if(File.Exists(f))files.Add(f);
                    }catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return files;
    }
    // Pick a contiguous excerpt with sustained singing, reducing the influence
    // of accidental loud impulses and silence around the recording.
    internal static float[] Excerpt(float[] raw){int start;return Excerpt(raw,out start);}
    internal static float[] Excerpt(float[] raw,out int start){
        start=0;
        const int block=4800;int n=raw.Length/block;
        if(n<30)return null;
        var levels=new double[n];
        for(int k=0;k<n;k++){
            double sum=0;
            for(int j=k*block;j<(k+1)*block;j+=4)sum+=raw[j]*raw[j];
            levels[k]=Math.Sqrt(sum*4/block);
        }
        var sorted=levels.OrderBy(x=>x).ToArray();
        double top=Math.Max(sorted[(int)(.95*n)],sorted[n-10]*.4);
        if(top<.001)return null;
        int len=Math.Min(230,n),bestStart=0;
        double current=0,best=0;
        for(int k=0;k<n;k++){
            levels[k]=Math.Min(1,Math.Max(0,levels[k]/top-.06)*2.3);
            current+=levels[k];if(k>=len)current-=levels[k-len];
            if(k>=len-1&&current>best){best=current;bestStart=k+1-len;}
        }
        if(best<15)return null;
        start=bestStart*block;
        var samples=new float[len*block/3];double lp=0;double gain=Math.Min(16,.16/top);
        for(int j=0,k=bestStart*block;j<samples.Length;j++,k+=3){
            double v=(raw[k]+raw[k+1]+raw[k+2])/3;lp+=.025*(v-lp);
            samples[j]=(float)Math.Min(.98,Math.Max(-.98,(v-lp)*gain));
        }
        return samples;
    }
    internal static string Transcribe(float[] mono,CancellationToken token){
        token.ThrowIfCancellationRequested();
        string args="-l auto -m "+Studio.Q(Studio.Engine("lyrics.bin"))+" -t "+Math.Min(5,Math.Max(1,Environment.ProcessorCount-2))+" -nt -np -sns -otxt -f -";
        var info=new ProcessStartInfo(Studio.Engine("whisper-cli.exe"),args){
            WorkingDirectory=Studio.Engine(""),UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        // '-' on this whisper.cpp build reads WAV from stdin and writes the
        // -otxt result on stdout. No audio file or transcript is created.
        using(var proc=Process.Start(info))
        using(var exp=new CancellationTokenSource(TimeSpan.FromSeconds(100)))
        using(var cancel=CancellationTokenSource.CreateLinkedTokenSource(token,exp.Token))
        using(cancel.Token.Register(()=>{try{if(!proc.HasExited)proc.Kill();}catch{}})){
            var read=proc.StandardOutput.ReadToEndAsync();var err=proc.StandardError.ReadToEndAsync();
            using(var stream=proc.StandardInput.BaseStream){
                byte[] buf=new byte[mono.Length*2];
                Audio.Pack(mono,0,buf);
                using(var header=new MemoryStream()){Audio.Header(header,1,16000,buf.Length);header.WriteTo(stream);}
                stream.Write(buf,0,buf.Length);
            }
            proc.WaitForExit();token.ThrowIfCancellationRequested();
            if(proc.ExitCode!=0||exp.IsCancellationRequested)throw new IOException("The local speech model could not read this take.");
            Task.WaitAll(read,err);
            string text=Regex.Replace(read.Result,@"\[[^\]]{0,60}\]|\([^)]{0,60}\)|[♪♫]"," ");
            text=Regex.Replace(text,@"\s+"," ").Trim();
            if(Regex.IsMatch(text,@"(?i)^(thank you for watching|thanks for watching|music|silence|subtitles by .*)[. !]*$"))return "";
            return text.Length>1500?text.Substring(0,1500):text;
        }
    }
    internal static byte[] Contour(float[] mono){
        var small=new float[mono.Length/2];
        for(int i=0;i<small.Length;i++)small[i]=.5f*(mono[2*i]+mono[2*i+1]);
        var data=new byte[small.Length/160];double[] corr=new double[114];
        for(int j=0;j<data.Length;j++){
            double hz=Pitch.Detect(small,j*160,corr);
            if(hz>0)data[j]=(byte)Math.Round((69+12*Math.Log(hz/440,2)-28)*4);
        }
        return data;
    }
    static int[] Down(byte[] data){
        if(data==null)return new int[0];
        var result=new int[data.Length/5];var group=new byte[5];
        for(int i=0;i<result.Length;i++){
            int count=0;for(int j=0;j<5;j++)if(data[i*5+j]!=0)group[count++]=data[i*5+j];
            if(count<2)continue;
            Array.Sort(group,0,count);result[i]=group[count/2];
        }
        return result;
    }
    // Compare pitch every 100 ms. Vote for a common key shift, testing
    // different starts and tempos. Require variation as well as overlap.
    internal static double Tune(byte[] query,byte[] reference,CancellationToken token){
        int[] x=Down(query),y=Down(reference);
        var voiced=Enumerable.Range(0,x.Length).Where(i=>x[i]>0).ToArray();
        int n=voiced.Length;
        if(n<38||y.Length<38)return 0;
        var ranks=voiced.Select(i=>x[i]).OrderBy(v=>v).ToArray();
        if(ranks[n*9/10]-ranks[n/10]<10)return 0;
        int[] hist=new int[49];double best=0;
        foreach(double rate in new[]{1.0,.97,1.03,.94,1.06,.90,1.10,.86,1.14,.82,1.18,.78,1.22}){
            token.ThrowIfCancellationRequested();
            int[] offsets=voiced.Select(i=>(int)Math.Round((i-voiced[0])*rate)).ToArray();
            for(int start=-Math.Min(20,n/6);start<=y.Length-n*.72*rate;start++){
                int overlap=0,mode=0,max=0;
                Array.Clear(hist,0,hist.Length);
                for(int k=0;k<n;k++){
                    int j=start+offsets[k];if(j<0||j>=y.Length||y[j]==0)continue;
                    int d=(y[j]-x[voiced[k]]+98)/4;
                    if(d<1||d>47)continue;
                    overlap++;int v=++hist[d];
                    if(v>max){max=v;mode=d;}
                }
                if(overlap<n*.68||max<n*.19)continue;
                int peak=mode;
                for(int h=Math.Max(1,mode-2);h<=Math.Min(47,mode+2);h++)
                    if(hist[h]+.6*(hist[h-1]+hist[h+1])>hist[peak]+.6*(hist[peak-1]+hist[peak+1]))peak=h;
                double score=(hist[peak]+.77*(hist[peak-1]+hist[peak+1]))/Math.Sqrt(n*overlap);
                best=Math.Max(best,score);
            }
            if(best>.965)break;
        }
        return best;
    }
    static string[] Tokens(string s){
        string normal=Regex.Replace((s??"").Normalize().ToLowerInvariant(),"['’]","");
        return Regex.Matches(normal,@"[\p{L}\p{M}\p{N}]+").Cast<Match>().Select(m=>m.Value).ToArray();
    }
    internal static double TextScore(string words,string lyrics){
        var a=Tokens(words).Take(100).ToArray();var b=Tokens(lyrics).Take(4500).ToArray();
        if(a.Length<5||b.Length<5||a.Distinct().Count()<4)return 0;
        int best=0;int[] prev=new int[b.Length+1],cur=new int[b.Length+1];
        foreach(string w in a){
            for(int j=1;j<=b.Length;j++){
                cur[j]=Math.Max(0,Math.Max(prev[j-1]+(w==b[j-1]?3:-2),Math.Max(prev[j],cur[j-1])-2));
                best=Math.Max(best,cur[j]);
            }
            var tmp=prev;prev=cur;cur=tmp;
        }
        // A long distinctive phrase can be sufficient even with a noisy intro.
        return Math.Min(1,best/(3.0*Math.Min(a.Length,13)))*Math.Min(1,best/21.0);
    }
    internal static void Compare(Recognition r,Project p,CancellationToken token){
        if(p==null||String.IsNullOrWhiteSpace(p.Title)||String.IsNullOrWhiteSpace(p.Artist)||p.Artist=="Unknown Artist")return;
        string lyrics=p.Lines==null?"":String.Join(" ",p.Lines.Where(x=>x!=null).Select(x=>x.Text));
        var guide=p.Guide();
        double text=TextScore(r.Words,lyrics),tune=Tune(r.Melody,guide,token);
        // Without accompaniment the tempo may drift. Check two phrases at
        // independent tempos. A single isolated hit stays a suggestion.
        if(tune<.8&&guide!=null&&r.Melody!=null&&r.Melody.Length>=800){
            int mid=r.Melody.Length/2;
            double first=Tune(r.Melody.Take(mid).ToArray(),guide,token);
            double last=Tune(r.Melody.Skip(mid).ToArray(),guide,token);
            tune=Math.Max(tune,Math.Max(.76*Math.Max(first,last),.95*Math.Min(first,last)));
        }
        double score=Math.Min(1,Math.Max(text,tune)+.29*Math.Min(text,tune));
        if(score<.52)return;
        string reason=text>=.43&&tune>=.48?"Lyrics and melody":text>tune?"Lyrics in project":"Melody in project";
        r.Results.Add(new MatchInfo{Name=new SongName{Artist=p.Artist,Title=p.Title},Score=score,Reason=reason});
    }
    internal static Recognition Analyze(float[] raw,CancellationToken token,IEnumerable<string> files=null){
        var r=new Recognition();float[] sample=Excerpt(raw);
        if(sample==null){r.Note="Try at least 10 seconds of clear singing.";return r;}
        r.Melody=Contour(sample);
        try{r.Words=Transcribe(sample,token);}catch(Exception){token.ThrowIfCancellationRequested();r.Note="Speech model unavailable. Checked melody only.";}
        foreach(string f in files??Paths()){
            token.ThrowIfCancellationRequested();
            try{
                var item=new FileInfo(f);
                if(!item.Exists||item.Length>4000000||(item.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                Compare(r,Studio.Json().Deserialize<Project>(File.ReadAllText(f)),token);
            }catch(OperationCanceledException){throw;}catch(Exception){}
        }
        r.Results=r.Results.OrderByDescending(m=>m.Score).GroupBy(m=>m.Name.Artist+"\n"+m.Name.Title,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).Take(6).ToList();
        if(r.Note=="")r.Note=r.Winner!=null?"Strong match in your Singlight projects.":r.Results.Count>0?"Possible matches. Check the singer and version.":"No clear project match. Check the words, then search online.";
        return r;
    }
    internal static string Phrase(string words){
        var parts=Regex.Split(words??"",@"[.,!?\r\n。؛]+").Select(s=>s.Trim()).OrderByDescending(s=>Tokens(s).Distinct().Take(9).Count()).ToArray();
        string text=parts.FirstOrDefault()??"";
        if(Tokens(text).Length<5)text=words??"";
        var parts2=Regex.Split(text.Trim(),@"\s+").Take(110).ToArray();
        // Prefer a varied phrase to repetitions or filler at the start of a take.
        return Enumerable.Range(0,Math.Max(1,parts2.Length-9))
            .Select(i=>String.Join(" ",parts2.Skip(i).Take(10)))
            .Where(x=>x.Length<=120).OrderByDescending(x=>Tokens(x).Distinct().Count()).FirstOrDefault()??"";
    }
    // Genius web search returns metadata under response.sections[].hits[].
    // A suggestion alone never sets the export name.
    public class Artist {public string name{get;set;}}
    public class Song {public string path{get;set;}public string title{get;set;}public string artist_names{get;set;}public Artist primary_artist{get;set;}}
    public class Hit {public Song result{get;set;}}
    public class Section {public Hit[] hits{get;set;}}
    public class Results {public Section[] sections{get;set;}public Hit[] hits{get;set;}}
    public class Envelope {public Results response{get;set;}}
    internal static List<MatchInfo> ParseWeb(string json){
        var root=Studio.Json().Deserialize<Envelope>(json);
        var data=root==null?null:root.response;
        if(data==null)throw new InvalidDataException("No results returned.");
        var hits=(data.hits??new Hit[0]).Concat((data.sections??new Section[0]).Where(s=>s!=null&&s.hits!=null).SelectMany(s=>s.hits));
        var found=new List<MatchInfo>();
        foreach(var h in hits){
            Song song=h==null?null:h.result;if(song==null)continue;
            string artist=song.primary_artist==null?song.artist_names:song.primary_artist.name;
            if(String.IsNullOrWhiteSpace(artist)||String.IsNullOrWhiteSpace(song.title)||artist.Length>160||song.title.Length>180)continue;
            if(Regex.IsMatch(artist+song.title,@"[\p{Cc}]")||found.Any(x=>x.Name.Artist==artist&&x.Name.Title==song.title))continue;
            found.Add(new MatchInfo{Reason="Genius suggestion",Name=new SongName{Artist=artist.Trim(),Title=song.title.Trim()}});
            if(found.Count==8)break;
        }
        return found;
    }
    internal static List<MatchInfo> Online(string phrase,CancellationToken token){
        if(phrase.Length>120||String.IsNullOrWhiteSpace(phrase))throw new ArgumentException("Check the search phrase.");
        return ParseWeb(Fetch(SearchUrl(phrase),token));
    }
    static string SearchUrl(string phrase){
        return "https://genius.com/api/search/lyric?per_page=8&q="+Uri.EscapeDataString(phrase);
    }
    static string Fetch(string url,CancellationToken token){
        token.ThrowIfCancellationRequested();
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        var request=(HttpWebRequest)WebRequest.Create(url);
        request.UserAgent="SinglightStudio/2.17 (https://antonbwxp-blip.github.io/Singlight/)";
        request.Timeout=10500;request.ReadWriteTimeout=8000;request.AllowAutoRedirect=false;
        request.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
        using(token.Register(request.Abort))
        using(var response=request.GetResponse())
        using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8)){
            var text=new StringBuilder();var buf=new char[4096];int n;
            while((n=reader.Read(buf,0,buf.Length))>0){
                token.ThrowIfCancellationRequested();text.Append(buf,0,n);
                if(text.Length>1500000)throw new InvalidDataException();
            }
            return text.ToString();
        }
    }
    static string Key(string text){return String.Concat(Tokens(text));}
    static string Identity(MatchInfo m){return Key(m.Name.Artist)+"\n"+Key(m.Name.Title);}
    static bool Useful(string text){
        string[] words=Tokens(text);
        return words.Length>=5&&words.Distinct().Count()>=4&&words.Count(w=>w.Length>=3)>=2
            &&!Regex.IsMatch(text,@"(?i)@|https?://|www\.|\d{4,}|(?:\d[\s.-]*){6}|thanks? (you )?for watching|subtitles by");
    }
    static double Agreement(string words,SongName name,string json){
        var list=Studio.Json().Deserialize<Lyrics.Record[]>(json);
        if(list==null||Key(name.Artist)==""||Key(name.Title)=="")return 0;
        double best=0;
        foreach(var r in list.Take(20)){
            if(r==null||r.instrumental||Key(r.artistName)!=Key(name.Artist)||Key(r.trackName)!=Key(name.Title))continue;
            string lyric=r.plainLyrics;
            if(String.IsNullOrWhiteSpace(lyric))lyric=Regex.Replace(r.syncedLyrics??"",@"(?:\[\d{1,3}:\d\d(?:\.\d+)?\])"," ");
            if(lyric.Length>100000||String.IsNullOrWhiteSpace(lyric))continue;
            double score=TextScore(words,lyric);
            if(score>=.8&&Tokens(words).Intersect(Tokens(lyric)).Count()<6)score=.72;
            best=Math.Max(best,score);
        }
        return best;
    }
    internal static void AutoSearch(Recognition report,CancellationToken token,Func<string,CancellationToken,string> fetch=null){
        token.ThrowIfCancellationRequested();
        if(report.Searched||report.Winner!=null)return;
        string phrase=Phrase(report.Words);
        if(!Useful(phrase)){
            report.Note="Too few clear words for online search. Review matches to enter a line.";
            return;
        }
        if(fetch==null)fetch=Fetch;
        report.Searched=true;
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            var stop=limit.Token;
            List<MatchInfo> hits;
            try{
                hits=ParseWeb(fetch(SearchUrl(phrase),stop)).GroupBy(Identity).Select(g=>g.First()).ToList();
            }catch(Exception){
                token.ThrowIfCancellationRequested();
                report.Note="Lyrics search unavailable. Review matches to retry or enter a name.";
                return;
            }
            // Cross-check up to three candidates locally against the longer transcript.
            // LRCLIB only receives artist/title pairs, never the transcribed passage.
            bool incomplete=false;
            foreach(var hit in hits.Take(3)){
                token.ThrowIfCancellationRequested();
                var name=hit.Name;
                string url="https://lrclib.net/api/search?artist_name="+Uri.EscapeDataString(name.Artist)+"&track_name="+Uri.EscapeDataString(name.Title);
                try{
                    stop.ThrowIfCancellationRequested();
                    hit.Score=Agreement(report.Words,name,fetch(url,stop));
                    if(hit.Score>=.8){
                        hit.WebMatch=true;
                        hit.Reason="Lyrics match online";
                    }
                }catch(Exception){token.ThrowIfCancellationRequested();incomplete=true;break;}
            }
            token.ThrowIfCancellationRequested();
            foreach(var hit in hits.Where(m=>m.WebMatch)){
                // A cover with the same name may have identical words, even if
                // the other artist's lyrics are missing from the database.
                if(incomplete||hits.Any(other=>other!=hit&&Key(other.Name.Title)==Key(hit.Name.Title))){
                    hit.Score=.79;hit.Reason="Check artist and version";
                }
            }
            report.Results=report.Results.Concat(hits).OrderByDescending(m=>m.Score)
                .GroupBy(Identity).Select(g=>g.First()).ToList();
            report.Note=report.Winner!=null?"Matched the lyrics online. Check the artist and version before saving.":
                hits.Count==0?"No online match. Review matches to search a different line.":
                incomplete?"Found suggestions but could not verify them. Select Review matches.":
                "No unique match. Select Review matches to choose an artist and title.";
        }
    }
 }
}

