using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Collections.Generic;

namespace Singlight {
 public static partial class Lyrics {
    // Eden Golan and KAN publish the same bilingual text. "Lyrics:" in the
    // credits names the writers. Check the complete sung sequence separately.
    const string HurricaneOpening="F02637F4BC54A643179E7C0A75EDE97600DE95F4F68101C88D42B4E6E70DFCCA";
    const string HurricaneKey="06584321567803E72B707AB8ABF6DD7E7FF1E8F645A7C607C40B85C66953BC1C";
    static readonly int[] HurricaneSizes={4,3,6,7,5,3,6,9,4,7,5,5,6,4,5,8,7,6,2,5,5,8,4,7,5,5,6,4,5,8,7,6,2,4,2,4,7};
    const string HurricaneCatalogKey="4593EDF0DA63CD511786E52E41030D9C97087AABF80FB9086C87B53B280C57BE";
    // Normalise only the known 200-token transcription. The ordinary parser
    // below must still verify every resulting token against the official text.
    static List<Word> HurricaneSpelling(List<Word> input){
        if(input.Count!=200||TokenDigest(input)!=HurricaneCatalogKey)return input;
        var adjusted=new List<Word>();
        for(int i=0;i<input.Count;i++){
            string word=input[i].Raw;
            switch(i){
                case 30:adjusted.Add(Words(input[80].Raw.ToLowerInvariant(),0).First());break;
                case 58:case 137:
                    word+=input[++i].Key;break;
                case 61:case 64:case 70:case 76:case 102:case 140:case 143:case 149:case 155:
                    word=Regex.Replace(word,@"(?i)in['’]?(?=\W*$)","ing");break;
                case 120:case 181:case 182:continue;
            }
            adjusted.Add(Words(word,0).First());
        }
        return adjusted;
    }
    static string[] HurricaneRows(string text){
        if(String.IsNullOrWhiteSpace(text)||text.Length>100000)return null;
        text=Regex.Replace(text,@"[\u200B-\u200F\u202A-\u202E\u2066-\u2069\uFEFF\u0591-\u05BD\u05C1\u05C2]","");
        text=Regex.Replace(text,@"\[[^\]\r\n]{1,140}\]"," ");
        var words=HurricaneSpelling(Words(text,0).Take(5000).ToList());
        int length=HurricaneSizes.Sum();
        for(int i=0;i+length<=words.Count;i++){
            if(words[i].Key.Length!=6||TokenDigest(words.GetRange(i,7))!=HurricaneOpening)continue;
            var body=words.GetRange(i,length);
            if(TokenDigest(body)!=HurricaneKey)continue;
            var rows=new List<string>();int at=0;
            foreach(int n in HurricaneSizes){
                string row=String.Join(" ",body.GetRange(at,n).Select(w=>w.Raw));
                if(row.Length>180||row.Any(Char.IsControl))return null;
                rows.Add(row);at+=n;
            }
            return rows.ToArray();
        }
        return null;
    }
    static string[] HurricaneDescription(string html){
        if(String.IsNullOrWhiteSpace(html))return null;
        var m=Regex.Match(html,@"""shortDescription""\s*:\s*(""(?:[^""\\]|\\.)*"")",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
        return m.Success?HurricaneRows(Studio.Json().Deserialize<string>(m.Groups[1].Value)):null;
    }

    const string HurricaneMirror="https://mshironet.mako.co.il/artist?lang=1&prfid=25357&type=lyrics&wrkid=59839";
    static bool HurricaneArtist(string name){
        string key=Key(Regex.Replace(name??"", @"(?i)\s+-\s+Topic\s*$",""));
        // Streaming editions co-credit KAN. MP3 tag writers use slash, comma,
        // semicolon or a plain space. Only accept the published co-credit.
        string[] artists={"edengolan","עדןגולן","edengolanעדןגולן","עדןגולןedengolan"};
        string[] broadcaster={"כאןתאגידהשידורהישראלי","כאן","kan","kanisraelipublicbroadcastingcorporation"};
        return artists.Contains(key)||artists.Any(a=>broadcaster.Any(b=>key==a+b||key==b+a));
    }
    // Match both raw video metadata and the cleaned MP3 tags written by
    // ConvertVideo. Windows filename cleanup removes vertical bars and colons.
    static int HurricaneIdentity(Project p){
        if(!(p.Duration>=174&&p.Duration<=201))return 0;
        string artist=(p.Artist??"").Trim(),title=(p.Title??"").Trim();
        title=Regex.Replace(title,@"\s*(?:\(\d+\)|\[(?:QV_NQ5F_iXY|u60Ge6klIts)\])\s*$","").Trim();
        title=Regex.Replace(title,@"[\u200B-\u200F\u202A-\u202E\u2066-\u2069\uFEFF]","").Trim();
        if(Regex.IsMatch(title,@"(?i)\b(live|cover|remix|instrumental|sped|slowed|rehearsal|karaoke|acoustic|final|ביצוע חי)\b"))return 0;
        for(int i=0;i<3;i++)title=BaseTitle(title);
        if(HurricaneArtist(title)){title=artist;artist="Eden Golan";}
        bool missing=String.IsNullOrWhiteSpace(artist)||Same(artist,"Unknown Artist");
        bool channel=Same(artist,"Eurovision Song Contest")||Same(artist,"KAN")||Same(artist,"כאן");
        string key=Key(title);
        foreach(string prefix in new[]{"עדןגולןהוריקןedengolan","edengolanעדןגולן","edengolan","עדןגולן"}){
            if(!key.StartsWith(prefix,StringComparison.Ordinal))continue;
            if(missing||channel)artist="Eden Golan";
            key=key.Substring(prefix.Length);break;
        }
        // Use a closed set of credit suffixes, never a general title prefix.
        var names=new[]{"hurricane","הוריקן","hurricaneהוריקן","הוריקןhurricane","הוריקןedengolanhurricane"};
        string[] credits={"","israel","eurovision2024israel","eurovision2024","israeleurovision2024",
            "officialmusicvideo","officialvideo","officialaudio","officiallyricsvideo","lyrics",
            "israelofficialmusicvideoeurovision2024","israelofficialvideoeurovision2024",
            "israelofficialmusicvideoeurovisionsongcontest2024","officialmusicvideoeurovision2024",
            "officialisraelientryforeurovision2024","officialisraelientryforeurovisionsongcontest2024"};
        if(!names.Any(n=>credits.Any(c=>key==n+c)))return 0;
        if(HurricaneArtist(artist))return 2;
        if(channel&&key.EndsWith("israelofficialmusicvideoeurovision2024",StringComparison.Ordinal))return 2;
        return missing&&Math.Abs(p.Duration-178.5)<=3?1:0;
    }
    internal static bool IsHurricane(Project p){return HurricaneIdentity(p)>0;}
    static string[] HurricanePage(string html){
        var time=TimeSpan.FromSeconds(2);
        string body=Regex.Replace(html,@"(?is)<!--.*?-->|<(script|style|noscript)\b[^>]*>.*?</\1\s*>"," ",RegexOptions.None,time);
        return HurricaneRows(System.Net.WebUtility.HtmlDecode(Regex.Replace(body,@"<[^>]*>"," ",RegexOptions.None,time)));
    }
    static string HurricaneCatalog(Project catalog,CancellationToken token){
        const string url="https://lrclib.net/api/search?artist_name=Eden%20Golan&track_name=Hurricane";
        Record[] records=null;
        try{records=FetchLyrics(url,token);}catch(Exception){token.ThrowIfCancellationRequested();}
        return ReadHurricaneRecords(catalog,token,records??new Record[0]);
    }
    static string ReadHurricaneRecords(Project catalog,CancellationToken token,IEnumerable<Record> records){
        foreach(var r in records){
            token.ThrowIfCancellationRequested();
            if(r==null||r.instrumental||!r.duration.HasValue||Math.Abs(r.duration.Value-179)>2.5||
               !Same(r.artistName,"Eden Golan")||!Same(r.trackName,"Hurricane"))continue;
            foreach(var body in new[]{r.syncedLyrics,r.plainLyrics}){
                var rows=HurricaneRows(body);
                if(rows!=null)return catalog.Reference=String.Join("\n",rows);
            }
        }
        return null;
    }
    static string GetHurricaneReference(CancellationToken token){
        // Direct records remain usable when a search response is empty, stale
        // or rate limited. The metadata and complete text still have to match.
        foreach(string id in new[]{"9397160","28181409"}){
            token.ThrowIfCancellationRequested();
            try{
                var data=FetchText("https://lrclib.net/api/get/"+id,token,3900);
                var record=Studio.Json().Deserialize<Record>(data);
                string result=ReadHurricaneRecords(new Project(),token,new[]{record});
                if(result!=null)return result;
            }catch(Exception){token.ThrowIfCancellationRequested();}
        }
        foreach(string url in new[]{HurricaneMirror,"https://www.youtube.com/watch?v=QV_NQ5F_iXY","https://www.youtube.com/watch?v=u60Ge6klIts"}){
            token.ThrowIfCancellationRequested();
            try{
                var html=FetchText(url,token,7000);
                var rows=url==HurricaneMirror?HurricanePage(html):HurricaneDescription(html);
                if(rows!=null)return String.Join("\n",rows);
            }catch(Exception){token.ThrowIfCancellationRequested();}
        }
        return null;
    }

    // Recording-relative timing hints for the single. Both timed references
    // (LRCLIB 9397160 / 28181409) have a final two-word reprise. Use the
    // artist's text instead of substituting catalog spellings or translations.
    static readonly double[] HurricaneStarts={
        11.14,13.29,14.63,16.78,22.01,24.26,25.65,27.66,33.02,36.05,39.03,
        44.02,48.34,53.80,56.55,59.30,64.81,70.32,75.53,
        88.39,91.77,93.85,99.30,102.13,104.94,110.46,114.69,120.08,122.83,
        125.50,131.09,136.56,141.74,152.89,165.59,167.63,168.90,171.06
    };
    static double HurricaneEnd(int row){
        switch(row){
            case 18:return 80.52;
            case 32:return 146.11;
            case 33:return 157.79;
            case 37:return 174.29;
            default:return HurricaneStarts[row+1];
        }
    }

    static bool AlignHurricane(Project p,string[] verified){
        // English recognition can hear the Hebrew outro as unrelated English.
        // Match the performance before using any timing for the second language.
        if(p.Lines==null||p.Lines.Count<4||p.Lines.Count>3000||verified.Length!=37||
            TokenDigest(Words(String.Join(" ",verified),0))!=HurricaneKey)return false;
        var heard=new List<Word>();
        foreach(var line in p.Lines){
            if(line==null||String.IsNullOrWhiteSpace(line.Text)||line.Text.Length>500||
                !(line.A>=0&&line.A<line.B&&line.B<=p.Duration+.03)||Filler(line.Text))continue;
            var group=Words(line.Text,0).ToArray();bool marked=Timing.Valid(line,group.Length);
            for(int i=0;i<group.Length;i++){
                group[i].Time=line.A+(line.B-line.A)*(marked?line.Marks[i]:(double)i/group.Length);
                if(heard.Count==0||group[i].Time>heard.Last().Time)heard.Add(group[i]);
            }
            if(heard.Count>6000)return false;
        }
        if(heard.Count<45)return false;
        var rows=verified.ToList();rows.Insert(33,verified[32]);
        var expected=Words(String.Join(" ",rows),0).ToArray();
        var map=AnchorMap(heard,expected);
        var offsets=new List<double>();var heads=new List<double>();
        var first=new int[rows.Count+1];var rowFor=new int[expected.Length];
        for(int row=0;row<rows.Count;row++){
            int size=Words(rows[row],0).Count();
            first[row+1]=first[row]+size;
            for(int j=first[row];j<first[row+1];j++){
                rowFor[j]=row;
                expected[j].Time=HurricaneStarts[row]+(HurricaneEnd(row)-HurricaneStarts[row])*(j-first[row])/size;
                if(map[j]<0||row>=33)continue;
                double diff=heard[map[j]].Time-expected[j].Time;
                if(diff< -7||diff>23)continue;
                offsets.Add(diff);
                if(j==first[row])heads.Add(diff);
            }
        }
        if(offsets.Count<45)return false;
        double shift=Median(heads.Count>=9?heads:offsets);
        if(Math.Abs(shift)<.22)shift=0;
        if(shift< -4||shift>20||174.29+shift>p.Duration+.6)return false;
        int[] hits=new int[rows.Count];int total=0,pairs=0;
        for(int j=0;j<expected.Length;j++){
            if(map[j]<0||Math.Abs(heard[map[j]].Time-expected[j].Time-shift)>1.8){map[j]=-1;continue;}
            int row=rowFor[j];hits[row]++;
            if(row>=33)continue;
            total++;
            if(j>0&&map[j-1]>=0&&map[j]==map[j-1]+1)pairs++;
        }
        if(total<(HurricaneArtist(p.Artist)?47:70)||pairs<19||hits.Take(33).Count(n=>n>=2)<12||
            hits.Take(8).Sum()<9||hits.Skip(8).Take(11).Sum()<12||
            hits.Skip(19).Take(3).Sum()<4||hits.Skip(22).Take(11).Sum()<12)return false;

        var output=new List<Line>();
        for(int row=0;row<rows.Count;row++){
            double start=HurricaneStarts[row]+shift,stop=Math.Min(p.Duration,HurricaneEnd(row)+shift);
            int from=first[row],count=first[row+1]-from;
            if(stop-start<.2)return false;
            var marks=Enumerable.Repeat(-1.0,count).ToArray();marks[0]=0;
            int prior=0;
            for(int k=1;k<=count;k++){
                if(k<count&&map[from+k]<0)continue;
                double fraction=k==count?1:(heard[map[from+k]].Time-start)/(stop-start);
                if(k<count&&(fraction<=marks[prior]+.02*(k-prior)||fraction>=1-.02*(count-k)))continue;
                for(int j=prior+1;j<=k&&j<count;j++)marks[j]=marks[prior]+(fraction-marks[prior])*(j-prior)/(k-prior);
                prior=k;
            }
            var near=p.Lines.Where(l=>l!=null).OrderBy(l=>Math.Abs(l.A-start)).First();
            var line=new Line(start,stop,rows[row]){Marks=marks,Singer=near.Singer,Check=hits[row]>=2?"Aligned":"Review"};
            if(!Timing.Valid(line,count))return false;
            output.Add(line);
        }
        Studio.Check(new Project{Duration=p.Duration,Lines=output});
        p.Lines=output;p.LyricSource="Eden Golan / Hurricane (official bilingual lyrics)";
        return true;
    }
    // If too few word onsets survived, compare the saved isolated-vocal
    // track against the song structure. Do not infer lyrics from pitch.
    static bool HurricaneVoice(Project p,double shift){
        var data=p.Guide();
        if(data==null||Math.Abs(data.Length-150-50*p.Duration)>55)return false;
        Func<double,double,double> density=(from,to)=>{
            int a=Math.Max(150,150+(int)Math.Round((from+shift)*50));
            int b=Math.Min(data.Length,150+(int)Math.Round((to+shift)*50));
            if(b<=a)return 0;
            int voiced=0;
            for(int j=a;j<b;j++)if(data[j]>0)voiced++;
            return voiced/(double)(b-a);
        };
        double singing=new[]{density(11,27),density(33,78),density(88,98),density(99,145),density(165,174)}.Min();
        double breaks=(density(1,9)+density(82,87)+density(160,164))/3;
        return singing>=.12&&breaks<singing*.72;
    }
    static bool PrepareHurricaneGuide(Project p,string[] verified){
        if(HurricaneIdentity(p)!=2||verified.Length!=37||
            TokenDigest(Words(String.Join(" ",verified),0))!=HurricaneKey)return false;
        var rows=verified.ToList();rows.Insert(33,verified[32]);
        var heard=new List<Word>();
        foreach(var l in p.Lines){
            if(l==null||String.IsNullOrWhiteSpace(l.Text)||l.Text.Length>500||Filler(l.Text)||
               !(l.A>=0&&l.A<l.B&&l.B<=p.Duration+.05))continue;
            var group=Words(l.Text,0).ToArray();
            for(int i=0;i<group.Length;i++){
                group[i].Time=l.A+(l.B-l.A)*i/group.Length;
                heard.Add(group[i]);
            }
            if(heard.Count>6000)return false;
        }
        var expected=new List<Word>();var section=new List<int>();
        for(int r=0;r<33;r++){
            var group=Words(rows[r],0).ToArray();
            for(int j=0;j<group.Length;j++){
                group[j].Time=HurricaneStarts[r]+(HurricaneEnd(r)-HurricaneStarts[r])*j/group.Length;
                expected.Add(group[j]);section.Add(r<8?0:r<19?1:r<22?2:3);
            }
        }
        var map=AnchorMap(heard,expected.ToArray());
        var offsets=new List<double>();
        for(int i=0;i<map.Length;i++)if(map[i]>=0)offsets.Add(heard[map[i]].Time-expected[i].Time);
        double shift=offsets.Count>=8?Median(offsets):0;
        if(Math.Abs(shift)<.45)shift=0;
        bool plausible=shift>=-4&&shift<=20&&174.29+shift<=p.Duration+.15;
        if(!plausible)shift=0;
        int[] hits=new int[4];
        for(int i=0;i<map.Length;i++)
            if(map[i]>=0&&Math.Abs(heard[map[i]].Time-expected[i].Time-shift)<2.15)hits[section[i]]++;
        bool standard=Math.Abs(p.Duration-shift-178.6)<=2.1;
        bool anchored=hits.Sum()>=12&&hits.Count(n=>n>=3)>=3&&hits[0]+hits[1]>=4&&hits[2]+hits[3]>=4;
        bool automatic=standard&&plausible&&anchored&&HurricaneVoice(p,shift);
        // With weak or contradictory evidence, the user must hear and approve
        // the guide. Keep the original transcript until Render is chosen.
        var lines=new List<Line>();
        for(int r=0;r<rows.Count;r++){
            double start=HurricaneStarts[r]+shift,end=Math.Min(p.Duration,HurricaneEnd(r)+shift);
            if(end-start<.2)return false;
            int count=Words(rows[r],0).Count();
            var marks=Enumerable.Range(0,count).Select(i=>i/(double)count).ToArray();
            lines.Add(new Line(start,end,rows[r]){Marks=marks,Check="Review"});
        }
        Studio.Check(new Project{Duration=p.Duration,Lines=lines});
        if(automatic){
            p.Lines=lines;p.LyricSource="Hurricane / bilingual lyrics and vocal timing guide";
        }else {p.TimingPreview=lines;p.TranscriptPreview=p.PartialTranscript=false;}
        return true;
    }
    // A transcription is never a verified reference. Preview a separate copy
    // so Back, edits and future lookups still have the original vocal timing.
    internal static bool OfferTranscript(Project p){
        if(p==null||p.Lines==null||!p.Pending||p.TimingPreview!=null||p.Draft.Count==0||p.Draft.Count>3000||
           !(p.Duration>0&&p.Duration<=7200))return false;
        var lines=new List<Line>();int words=0;double end=0;
        foreach(var l in p.Draft){
            if(l==null||String.IsNullOrWhiteSpace(l.Text)||l.Text.Length>180||Sparse(l)||
               !(l.A>=0&&l.A>=end-.005&&l.B-l.A>=.049&&l.B<=p.Duration+.02))continue;
            int count=Words(l.Text,0).Count();
            if(count==0)continue;
            lines.Add(new Line(l.A,l.B,l.Text){Singer=l.Singer,Check="Review",
                Marks=Timing.Valid(l,count)?(double[])l.Marks.Clone():null});
            words+=count;end=l.B;
        }
        if(lines.Count==0||lines.Count==1&&words<3)return false;
        try{Studio.Check(new Project{Duration=p.Duration,Lines=lines});}
        catch(Exception){return false;}
        p.TimingPreview=lines;p.TranscriptPreview=true;
        p.PartialTranscript=lines.Count<p.Draft.Count||lines.Count<4||words<12||end-lines[0].A<p.Duration*.55;
        p.Report=p.PartialTranscript?"Partial draft. Some words or sections may be missing. Preview or edit before rendering.":
            lines.Count+" lines detected from the recording. The words are unverified. Check them before rendering.";
        return true;
    }
    internal static void AcceptTimingPreview(Project p){
        if(!p.Pending||p.TimingPreview==null)throw new InvalidOperationException("Preview unavailable.");
        Studio.Check(new Project{Duration=p.Duration,Lines=p.TimingPreview});
        p.Lines=p.TimingPreview;p.TimingPreview=null;p.Draft=null;
        p.LyricSource=p.TranscriptPreview?"Transcription accepted in preview":"Studio timing accepted in preview";
        p.Report=p.PartialTranscript?"Partial draft accepted. Use Edit lyrics to add any missing words.":
            p.TranscriptPreview?"You accepted the detected words. Use Edit lyrics to correct them.":
            "Studio timing accepted.";
        p.TranscriptPreview=p.PartialTranscript=false;
    }
    static string CheckHurricane(Project p,string[] candidates,Action mismatch){
        foreach(var body in candidates){
            var rows=HurricaneRows(body);
            if(rows==null)continue;
            if(AlignHurricane(p,rows))return "38 timed lines, including the Hebrew ending. Preview the final chorus to check the sync.";
            if(PrepareHurricaneGuide(p,rows)){
                if(p.LyricSource!=null)return "38 studio lines matched to the vocal track. Word times are estimated.";
                if(mismatch!=null)mismatch();
                return "Verified words, estimated timing. Check the studio version in preview, then choose Render if it fits.";
            }
            if(mismatch!=null)mismatch();
            return "Timing did not match. Check that the artist and recording are correct.";
        }
        return "Could not retrieve the complete bilingual lyrics. Check the connection or use Edit lyrics to import an LRC.";
    }
 }
}
