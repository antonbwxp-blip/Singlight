using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

namespace Singlight {
 public static partial class Lyrics {
    const string HebrewHost="https://www.nagnu.co.il";
    static string HebrewName(string text){
        return Regex.Replace(Regex.Replace(Fold(text).Replace('_',' '),@"\p{Cf}",""),@"\s+"," ").Trim();
    }
    static IEnumerable<string> HebrewArtists(string artist){
        foreach(string part in Regex.Split(artist??"", @"(?i)[,;/&]|\s+(?:feat\.?|ft\.?|featuring|x)\s+")){
            string name=HebrewName(part);
            if(Same(name,"Eden Ben Zaken"))name="עדן בן זקן";
            if(name.Length<=100&&Regex.IsMatch(name,@"[א-ת]")&&!Regex.IsMatch(name,@"[a-z\\?#]"))yield return name;
        }
    }
    static bool HebrewCredit(string name,string credits){
        name=HebrewName(name);credits=HebrewName(credits);
        if(!Regex.IsMatch(name,@"[א-ת]"))return false;
        if(Same(name,credits))return true;
        // In joint credits the conjunction is normally attached to the next name.
        return Regex.IsMatch(credits,@"(?:^|[\s,&]+ו?\s*)"+Regex.Escape(name)+@"(?=$|[\s,&])");
    }
    static string HebrewPart(string s){
        return Uri.EscapeDataString(HebrewName(s).Replace(' ','_'));
    }
    static string HebrewSongUrl(string href,string artist,string title){
        Uri url;
        if(!Uri.TryCreate(new Uri(HebrewHost),href,out url)||url.Scheme!="https"||url.Host!="www.nagnu.co.il"||
           !url.IsDefaultPort||url.UserInfo!=""||url.Query!=""||url.Fragment!="")return null;
        string[] path=Uri.UnescapeDataString(url.AbsolutePath).Trim('/').Split('/');
        if(path.Length!=3||path[0]!="אומנים"||path[1].Length>240||path[2].Length>200||
           !HebrewCredit(artist,path[1])||!Same(path[2],title)||Key(title)=="")return null;
        return url.AbsoluteUri;
    }
    internal static string HebrewLink(string html,string artist,string title){
        if(String.IsNullOrEmpty(html)||html.Length>4000000)return null;
        foreach(Match a in Regex.Matches(html,@"<a\b[^>]{0,2048}?\shref\s*=\s*(?:""([^""]+)""|'([^']+)'|([^\s>]+))",
                RegexOptions.IgnoreCase,TimeSpan.FromSeconds(1))){
            string link=HebrewSongUrl(WebUtility.HtmlDecode(a.Groups[1].Value+a.Groups[2].Value+a.Groups[3].Value),artist,title);
            if(link!=null)return link;
        }
        return null;
    }
    internal static string HebrewPage(string html,string title){
        if(String.IsNullOrEmpty(html)||html.Length>4000000||!Regex.IsMatch(title??"", @"[א-ת]"))return null;
        foreach(Match s in Regex.Matches(html,@"<section\b[^>]{0,2048}?\saria-label\s*=\s*[""']([^""']+)[""'][^>]*>(.*?)</section\s*>",
                RegexOptions.Singleline|RegexOptions.IgnoreCase,TimeSpan.FromSeconds(1))){
            if(!Same(WebUtility.HtmlDecode(s.Groups[1].Value),"מילות השיר "+title))continue;
            string body=s.Groups[2].Value;
            if(body.Length>100000||Regex.IsMatch(body,@"(?i)<(?:script|style|iframe|aside|nav)\b"))continue;
            body=Regex.Replace(body,@"(?i)<(?:br\b[^>]*|/p|/div)>","\n");
            string[] rows=HebrewRows(WebUtility.HtmlDecode(Regex.Replace(body,@"<[^>]+>","")));
            if(rows!=null&&rows.Length>0)return String.Join("\n",rows);
        }
        return null;
    }
    internal static string HebrewSource(Project p,CancellationToken ct,Func<string,CancellationToken,string> fetch){
        if(p==null||fetch==null)return null;
        string title=HebrewName(BaseTitle(p.Title));
        if(title.Length>180||!Regex.IsMatch(title,@"[א-ת]")||Regex.IsMatch(title,@"[/\\?#]"))return null;
        string[] names=HebrewArtists(p.Artist).Distinct().Take(3).ToArray();
        if(names.Length==0)return null;
        var seen=new HashSet<string>();
        Func<string,string> read=url=>{
            ct.ThrowIfCancellationRequested();
            if(url==null||!seen.Add(url))return null;
            try{string data=fetch(url,ct);ct.ThrowIfCancellationRequested();return data;}
            catch(OperationCanceledException){throw;}
            catch(Exception){ct.ThrowIfCancellationRequested();return null;}
        };
        string root=HebrewHost+"/"+HebrewPart("אומנים")+"/";
        string direct=root+HebrewPart(String.Join(" ו",names))+"/"+HebrewPart(title);
        string text=HebrewPage(read(HebrewSongUrl(direct,names[0],title)),title);
        if(text!=null)return text;
        foreach(string artist in names){
            string found=HebrewLink(read(root+HebrewPart(artist)),artist,title);
            if(found==null||!names.All(n=>HebrewSongUrl(found,n,title)!=null))continue;
            text=HebrewPage(read(found),title);
            if(text!=null)return text;
        }
        return null;
    }
 }
}
