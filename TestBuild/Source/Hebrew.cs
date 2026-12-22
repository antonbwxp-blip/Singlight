using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;

namespace Singlight {
 public static partial class Lyrics {
    static bool HebrewTitle(Project p){
        return p!=null&&Regex.IsMatch(p.Title??"", @"[א-ת]");
    }
    // Keep the validated text, transferring only spaces between stanzas.
    static string HebrewLayout(string body,string[] rows){
        if(rows==null)return null;
        int i=0;bool gap=false;
        foreach(var raw in body.Replace("\r","").Split('\n')){
            if(i==rows.Length)break;
            if(String.IsNullOrWhiteSpace(raw)||Regex.IsMatch(raw.Trim(),@"^\[(?:בית|פזמון|גשר|פתיחה|מעבר|סיום)\b.*\]$")){
                gap=i>0;continue;
            }
            if(VoiceRoom.SingerCredits.Key(raw)!=VoiceRoom.SingerCredits.Key(rows[i]))continue;
            if(gap)rows[i]="\n"+rows[i];
            i++;gap=false;
        }
        return String.Join("\n",rows);
    }
    static string[] HebrewRows(string body){
        if(String.IsNullOrWhiteSpace(body)||body.Length>100000)return null;
        var rows=CleanSheet(Regex.Replace(body,@"[\u200e\u200f\u202a-\u202e\u2066-\u2069]","").Replace('־',' '));
        if(rows.Length<4||rows.Length>700||rows.Any(l=>l.Length>180||Filler(l)||SectionCue(l)||
            Regex.IsMatch(l,@"^(?:מילים(?: ולחן)?|לחן|עיבוד|ביצוע|קרדיטים|הפקה מוזיקלית)\s*[:\-]")))return null;
        if(rows.Count(l=>Regex.IsMatch(l,@"[א-ת]"))<rows.Length*.55)return null;
        return rows;
    }
    // Check credits and edition before considering the catalog clock. A title
    // by itself may identify several unrelated recordings.
    static string HebrewCatalog(Project p,CancellationToken token,Func<string,CancellationToken,Record[]> fetch){
        string title=BaseTitle(p.Title);
        var names=HebrewArtists(p.Artist).Distinct().ToArray();
        var urls=new[]{"https://lrclib.net/api/search?track_name="+Uri.EscapeDataString(title)}
            .Concat(Queries(p)).Distinct().Take(3);
        string backup=null;
        foreach(string url in urls){
            token.ThrowIfCancellationRequested();
            Record[] results;
            try{results=fetch(url,token);}catch(Exception){token.ThrowIfCancellationRequested();continue;}
            if(results==null)continue;
            foreach(var r in results.Where(r=>r!=null&&r.duration.HasValue&&!r.instrumental&&
                Math.Abs(r.duration.Value-p.Duration)<=2.5&&Same(BaseTitle(r.trackName),title)&&
                ((!String.IsNullOrWhiteSpace(p.Artist)&&SharedArtist(p.Artist,r.artistName))||
                   names.Any(a=>HebrewCredit(a,r.artistName??""))))
                .OrderByDescending(r=>!String.IsNullOrWhiteSpace(r.syncedLyrics)).ThenBy(r=>Math.Abs(r.duration.Value-p.Duration)).Take(6)){
                token.ThrowIfCancellationRequested();
                VoiceRoom.SingerCredits.Capture(p.Artist,p.Title,r.plainLyrics);
                VoiceRoom.SingerCredits.Capture(p.Artist,p.Title,r.syncedLyrics);
                KeepPreviewClock(p,r);
                if(!String.IsNullOrWhiteSpace(r.syncedLyrics)&&r.syncedLyrics.Length<=100000){
                    try{
                        var lrc=Studio.ImportText(r.syncedLyrics,p.Duration+5);
                        if(lrc.Count>=5&&lrc.Count<=700&&lrc.All(l=>l.Text.Length<=180)){
                            string body=String.Join("\n",lrc.Select(l=>l.Text));
                            var rows=HebrewRows(body);
                            if(rows==null||rows.Length!=lrc.Count)continue;
                            var candidate=new Project{Lines=lrc,Reference=body};
                            if(TimedHebrew(CloneDraft(p),candidate,null)!=null){
                                p.Lines=lrc;return p.Reference=body;
                            }
                            if(backup==null)backup=body;
                        }
                    }catch(Exception){token.ThrowIfCancellationRequested();}
                }
                if(backup==null&&HebrewRows(r.plainLyrics)!=null)backup=r.plainLyrics;
            }
            if(backup!=null)break;
        }
        p.Lines=new List<Line>();return p.Reference=backup;
    }
    static bool RecordingEvidence(Project p,string[] rows,out List<Word> heard,out Word[] expected,out int[] map){
        heard=new List<Word>();expected=Words(String.Join(" ",rows),0).ToArray();map=null;
        if(p.Lines==null||p.Lines.Count>3000||expected.Length<12||expected.Length>5000)return false;
        foreach(var l in p.Lines){
            if(l==null||String.IsNullOrWhiteSpace(l.Text)||l.Text.Length>500||Filler(l.Text)||
               !(l.A>=0&&l.B>l.A&&l.B<=p.Duration+.03))continue;
            var group=Words(l.Text.Replace('־',' '),0).ToArray();
            bool timed=Timing.Valid(l,group.Length);
            for(int j=0;j<group.Length;j++){
                group[j].Time=l.A+(l.B-l.A)*(timed?l.Marks[j]:j/(double)group.Length);
                heard.Add(group[j]);
            }
        }
        int n=expected.Length,m=heard.Count;
        if(m<12||m>6000||(long)n*m>8000000||n<m*.80||n>m*1.40)return false;
        map=AnchorMap(heard,expected);
        int[] hits=map.Where(i=>i>=0).ToArray();
        if(hits.Length<Math.Max(10,.42*Math.Max(n,m))||hits[0]>Math.Max(5,m*.09)||
            hits.Last()<m-1-Math.Max(6,m*.10)||heard[hits.Last()].Time-heard[hits[0]].Time<p.Duration*.57)return false;
        int gap=-1,prior=-1;
        for(int i=0;i<n;i++)if(map[i]>=0){
            if(i-gap>Math.Max(12,n*.15)||map[i]-prior>Math.Max(12,m*.15))return false;
            gap=i;prior=map[i];
        }
        if(gap<n-1-Math.Max(6,n*.10))return false;
        // Repeated choruses alone cannot corroborate a different verse.
        for(int i=0;i<4;i++)
            if(map.Skip(i*n/4).Take((i+1)*n/4-i*n/4).Count(x=>x>=0)<Math.Max(2,n*.042))return false;
        return true;
    }
    static bool HebrewAgreement(string[] a,string[] b){
        if(a==null||b==null)return false;
        var left=Words(String.Join(" ",a),0).ToList();
        var right=Words(String.Join(" ",b),0).ToArray();
        int n=left.Count,m=right.Length;
        if(n<12||m<12||(long)n*m>8000000||Math.Min(n,m)<Math.Max(n,m)*.89)return false;
        return AnchorMap(left,right).Count(x=>x>=0)>=Math.Max(n,m)*.89;
    }
    static string TimedHebrew(Project p,Project catalog,string[] local,string provider="Nagnu"){
        var rows=HebrewRows(catalog.Reference);
        if(rows==null||catalog.Lines==null||catalog.Lines.Count!=rows.Length||rows.Length<5)return null;
        List<Word> heard;Word[] words;int[] map;
        if(!RecordingEvidence(p,rows,out heard,out words,out map))return null;
        bool agree=HebrewAgreement(local,rows);
        var timed=catalog.Lines.Select((l,i)=>new Line(l.A,l.B,rows[i])).ToList();
        var reverse=Enumerable.Repeat(-1,heard.Count).ToArray();
        for(int i=0;i<map.Length;i++)if(map[i]>=0)reverse[map[i]]=i;
        var copy=CloneDraft(p);
        string source=agree?"LRCLIB timing + "+provider+" cross-check":"LRCLIB timing + recorded vocals";
        string message=Synced(copy,timed,heard,words.ToList(),reverse,source);
        if(message==null||copy.Lines.Count(l=>l.Check=="Synced")<copy.Lines.Count*(agree?.42:.48))return null;
        p.Lines=copy.Lines;p.LyricSource=source;return message;
    }
    static string MatchHebrew(Project p,Project catalog,string native,string video,string genius,string plain,string israel=null){
        string[] local=HebrewRows(native),second=HebrewRows(israel);
        string message=TimedHebrew(p,catalog,local??second,local==null?"Shironet":"Nagnu");
        if(message!=null)return message;
        foreach(var pair in new[]{new{Rows=local,Name="Nagnu"},new{Rows=second,Name="Shironet"},new{Rows=HebrewRows(catalog.Reference),Name="LRCLIB"},
                    new{Rows=HebrewRows(video),Name="Video description"},new{Rows=HebrewRows(genius),Name="Genius"},
                    new{Rows=HebrewRows(plain),Name="Lyrics.ovh"}}){
            if(pair.Rows==null)continue;
            List<Word> heard;Word[] words;int[] map;
            if(!RecordingEvidence(p,pair.Rows,out heard,out words,out map)||map.Count(x=>x>=0)<words.Length*.50)continue;
            var trial=CloneDraft(p);
            string body=String.Join("\n",pair.Rows);
            try{Compare(trial,body,pair.Name,false,true);Studio.Check(trial);}catch{continue;}
            if(!FullText(trial,body)||trial.Lines.Count(l=>l.Check=="Aligned")<pair.Rows.Length*.40||
                trial.Lines.Any(l=>l.B-l.A>12))continue;
            p.Lines=trial.Lines;p.LyricSource=pair.Name+" + recorded vocals";
            return p.LyricSource+". "+p.Lines.Count+" lines, "+p.Lines.Count(l=>l.Check=="Review")+" estimated starts.";
        }
        return null;
    }
 }
}
