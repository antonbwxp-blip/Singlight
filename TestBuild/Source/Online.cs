using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Linq;
using System.Net;
using System.Threading;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Singlight {
 public static partial class Lyrics {
    // Search aliases are for discovery only. Collaborative and approximate
    // matches must pass the full recording-wide timing check before use.
    static string Lead(string artist){
        return Regex.Split(artist??"", @"(?i)\s*(?:,\s+|;|/|\s+[&+]\s+|\s+(?:feat\.?|ft\.?|featuring|x)\s+)")[0].Trim();
    }
    internal static string BaseTitle(string title){
        // Strip only complete, trailing presentation tags. Keep edition names
        // (live, acoustic, remix, etc.) to avoid matching a different recording.
        string value=(title??"").Trim();
        const string tag=@"(?i)\s*[\[(]\s*(?:(?:feat\.?|ft\.?|featuring)\s+[^\])]+|(?:official\s+)?(?:(?:hd|4k|uhd|1080p)\s+)?(?:(?:(?:music|lyrics?)\s+)?video|audio|visuali[sz]er|lyrics?)(?:\s+(?:hd|4k|uhd|1080p))?|hd|4k|uhd|1080p|spotisaver(?:\.net)?)\s*[\])]$";
        for(int i=0;i<6;i++){
            string next=Regex.Replace(value,tag,"").Trim();
            if(next.Length==0||next==value)break;
            value=next;
        }
        return value;
    }
    static string CatalogTitle(string artist,string title){
        string clean=BaseTitle(title);
        var prefix=Regex.Match(clean,@"^(.{1,120}?)\s+[-–—]\s+(.+)$");
        return prefix.Success&&Key(artist)!=""&&Same(prefix.Groups[1].Value,artist)?prefix.Groups[2].Value.Trim():clean;
    }
    static bool SharedArtist(string a,string b){
        if(String.IsNullOrWhiteSpace(a)||String.IsNullOrWhiteSpace(b))return false;
        if(ArtistMatches(a,b))return true;
        Func<string,IEnumerable<string>> names=s=>Regex.Split(s??"", @"(?i)\s*(?:,|;|/|\s+[&+]\s+|\s+(?:feat\.?|ft\.?|featuring|x)\s+)")
            .Select(t=>Key(Fold(t))).Where(t=>t.Length>=4);
        return names(a).Intersect(names(b)).Any();
    }
    // Accept localized joiners only when the entire ordered credit agrees.
    // A shared lead singer alone is insufficient for a timed edition.
    internal static bool SameCredit(string a,string b){
        if(String.IsNullOrWhiteSpace(a)||String.IsNullOrWhiteSpace(b))return false;
        if(Same(a,b))return true;
        const string join=@"(?i)\s+(?:\+|&|und|and)\s+|[,;]\s+";
        var left=Regex.Split(a,join);var right=Regex.Split(b,join);
        return left.Length>1&&left.Length==right.Length&&left.Select(x=>Key(Fold(x))).All(x=>x.Length>0)&&
            left.Select(x=>Key(Fold(x))).SequenceEqual(right.Select(x=>Key(Fold(x))));
    }
    static bool Strict(Project p,Record r){
        return SameCredit(p.Artist,r.artistName)&&Same(p.Title,r.trackName)&&Math.Abs(p.Duration-r.duration.Value)<=2.1;
    }
    static IEnumerable<Record> Candidates(Project p,IEnumerable<Record> records){
        if(records==null||Key(p.Title)=="")return Enumerable.Empty<Record>();
        string lead=Lead(p.Artist),title=CatalogTitle(p.Artist,p.Title);
        return records.Where(r=>r!=null&&!r.instrumental&&r.duration.HasValue&&r.duration.Value>0
            &&(!String.IsNullOrWhiteSpace(r.plainLyrics)||!String.IsNullOrWhiteSpace(r.syncedLyrics))
            &&(Strict(p,r)||(Math.Abs(p.Duration-r.duration.Value)<=(String.IsNullOrWhiteSpace(r.syncedLyrics)?2.1:5)
                &&Same(title,CatalogTitle(r.artistName,r.trackName))&&Key(title)!=""&&
                (SharedArtist(p.Artist,r.artistName)||(Key(p.Artist)==""&&Key(title).Length>=4&&Math.Abs(p.Duration-r.duration.Value)<=2.1)))))
            .OrderByDescending(r=>!String.IsNullOrWhiteSpace(r.syncedLyrics))
            .ThenByDescending(r=>Strict(p,r)).ThenBy(r=>Math.Abs(p.Duration-r.duration.Value));
    }
    internal static Record Match(Project p,Record[] records){
        return Candidates(p,records).FirstOrDefault(r=>Strict(p,r));
    }
    internal static IEnumerable<string> Queries(Project p){
        const string url="https://lrclib.net/api/search?";
        var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lead=Lead(p.Artist);var title=CatalogTitle(p.Artist,p.Title);
        if(Key(p.Artist)==""){yield return url+"track_name="+Uri.EscapeDataString(title);yield break;}
        var forms=new[]{new[]{p.Artist,title},new[]{lead,title},new[]{Fold(lead),Fold(title)},new[]{p.Artist,p.Title}}
            .Concat(ArtistAliases(p.Artist).Select(a=>new[]{a,title})).Concat(new[]{new[]{Fold(p.Artist),Fold(p.Title)}});
        foreach(var pair in forms){
            if(String.IsNullOrWhiteSpace(pair[0])||String.IsNullOrWhiteSpace(pair[1]))continue;
            string query=url+"artist_name="+Uri.EscapeDataString(pair[0])+"&track_name="+Uri.EscapeDataString(pair[1]);
            if(used.Add(query))yield return query;
            if(used.Count>=4)break;
        }
        if(Key(title).Length>=4)yield return url+"track_name="+Uri.EscapeDataString(title);
        yield return url+"q="+Uri.EscapeDataString(Fold(lead)+" "+Fold(title));
    }
    static string FetchText(string url,CancellationToken cancel){return FetchText(url,cancel,7000);}
    static string FetchText(string url,CancellationToken cancel,int timeoutMs){
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        var q=(HttpWebRequest)WebRequest.Create(url);
        q.Timeout=timeoutMs;q.ReadWriteTimeout=timeoutMs-500;q.AllowAutoRedirect=false;
        q.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
        q.UserAgent="SinglightStudio/2.20 (https://antonbwxp-blip.github.io/Singlight/)";
        using(cancel.Register(q.Abort))
        using(var response=q.GetResponse())
        using(var sr=new StreamReader(response.GetResponseStream(),Encoding.UTF8)){
            var b=new StringBuilder();var buffer=new char[8192];int n;
            while((n=sr.Read(buffer,0,buffer.Length))!=0){
                cancel.ThrowIfCancellationRequested();b.Append(buffer,0,n);
                if(b.Length>3000000)throw new InvalidDataException();
            }
            return b.ToString();
        }
    }
    static Record[] FetchLyrics(string url,CancellationToken cancel){return Studio.Json().Deserialize<Record[]>(FetchText(url,cancel));}
    sealed class SheetText {public string lyrics{get;set;}}
    static Project CloneDraft(Project p){
        return new Project{Artist=p.Artist,Title=p.Title,Duration=p.Duration,Hash=p.Hash,PitchGuide=p.PitchGuide,Lines=p.Lines.Select(l=>
            new Line(l.A,l.B,l.Text){Marks=l.Marks==null?null:(double[])l.Marks.Clone(),Singer=l.Singer,Detected=l.Detected,Check=l.Check}).ToList()};
    }
    static string Plain(Project p,CancellationToken cancel,Func<string,CancellationToken,string> read=null){
        foreach(string artist in new[]{Lead(p.Artist)}.Concat(ArtistAliases(p.Artist)).Concat(new[]{p.Artist}).Distinct().Take(4)){
            cancel.ThrowIfCancellationRequested();
            if(String.IsNullOrWhiteSpace(artist))continue;
            try{
                string path="https://api.lyrics.ovh/v1/"+Uri.EscapeDataString(artist)+"/"+Uri.EscapeDataString(BaseTitle(p.Title));
                var response=Studio.Json().Deserialize<SheetText>(read==null?FetchText(path,cancel):read(path,cancel));
                if(response!=null&&!String.IsNullOrWhiteSpace(response.lyrics)&&response.lyrics.Length<100000)
                    return Regex.Replace(response.lyrics,@"(?i)^\s*Paroles de la chanson [^\r\n]*[\r\n]+","");
            }catch(WebException e){using(var response=e.Response as HttpWebResponse){if(response==null||(int)response.StatusCode!=404)break;}}
            catch(Exception){break;}
        }
        return null;
    }
    internal static string Lookup(Project p,CancellationToken cancel,Func<string,CancellationToken,Record[]> fetch){
        cancel.ThrowIfCancellationRequested();
        if(String.IsNullOrWhiteSpace(p.Title))
            return Flag(p,"Enter artist and title, then choose Check online.");
        var timer=Stopwatch.StartNew();
        var tried=new HashSet<string>();int replies=0,errors=0,examined=0;
        Project best=null;string status=null;double score=0;bool matched=false;
        foreach(var url in Queries(p).Take(6)){
            cancel.ThrowIfCancellationRequested();
            if(timer.Elapsed.TotalSeconds>15||examined>=8||errors>=4)break;
            Record[] records;
            try{records=fetch(url,cancel);replies++;}
            catch(WebException ex){
                cancel.ThrowIfCancellationRequested();errors++;
                using(var resp=ex.Response as HttpWebResponse){
                    if(resp!=null&&((int)resp.StatusCode==429||(int)resp.StatusCode==403))break;
                }
                continue;
            }catch(Exception){cancel.ThrowIfCancellationRequested();errors++;continue;}
            foreach(var r in Candidates(p,records)){
                cancel.ThrowIfCancellationRequested();
                bool exact=Strict(p,r),timed=!String.IsNullOrWhiteSpace(r.syncedLyrics);
                string text=timed?r.syncedLyrics:r.plainLyrics;
                matched=true;
                if(text.Length>100000||!tried.Add((exact?"exact":"related")+text))continue;
                if(timed)KeepPreviewClock(p,r);
                if(++examined>8)break;
                var draft=new Project{Artist=p.Artist,Title=p.Title,Duration=p.Duration,
                    Lines=p.Lines.Select(l=>new Line(l.A,l.B,l.Text){Marks=l.Marks,Singer=l.Singer,Detected=l.Detected}).ToList()};
                try{
                    string report=Compare(draft,text,"LRCLIB #"+r.id,true);
                    cancel.ThrowIfCancellationRequested();
                    Studio.Check(draft);
                    int anchored=draft.Lines.Count(l=>l.Check=="Synced");
                    if(!exact&&timed&&(anchored<5||anchored<draft.Lines.Count*.50))continue;
                    int good=draft.Lines.Count(l=>l.Check=="Aligned"||l.Check=="Match"||l.Check=="Updated"||l.Check=="Synced");
                    double ratio=good/(double)draft.Lines.Count;
                    if(!exact&&!timed&&(good<5||ratio<.52))continue;
                    if(Key(p.Artist)==""&&(good<8||ratio<.70))continue;
                    bool complete=anchored>0;
                    bool aligned=draft.Lines.Any(l=>l.Check=="Aligned");
                    if(!complete&&!aligned&&good==0&&!(timed&&draft.Lines.Count>=5&&report.Contains("Recording metadata matched")))continue;
                    double rank=(complete?6:aligned?3:0)+ratio+(exact?.10:0);
                    if(rank>score){
                        best=draft;score=rank;status=report;
                        best.Reference=ReferenceText(text,p.Duration);
                        if(complete)status=report.Replace("LRCLIB #"+r.id,"LRCLIB #"+r.id+" | "+draft.Lines.Count+" timed lines");
                    }
                    
                }catch(Exception){cancel.ThrowIfCancellationRequested();}
            }
            if(score>=6.75||score>=3.80&&score<5)break;
        }
        cancel.ThrowIfCancellationRequested();
        if(best!=null){
            p.Lines=best.Lines;p.Reference=best.Reference;
            return status;
        }
        string why=matched?"Online lyrics found, but the words or timing did not match reliably.":replies==0?"LRCLIB unavailable. Retry Check online.":"No compatible LRCLIB recording found.";
        foreach(var l in p.Lines)if(String.IsNullOrEmpty(l.Check))l.Check="Review";
        return Flag(p,why+" Local draft retained.");
    }
 }
}
