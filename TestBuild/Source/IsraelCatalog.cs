using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

namespace Singlight {
 public static partial class Lyrics {
    const string ShironetRoot="https://mshironet.mako.co.il";
    const string ShironetArtist=ShironetRoot+"/artist?lang=1&prfid=";
    const string HebrewAlphabet="אבגדהוזחטיכלמנסעפצקרשת";
    static readonly TimeSpan ShironetLimit=TimeSpan.FromSeconds(1);
    // Optional shortcuts into the artist directory. Always verify the song page.
    static readonly Dictionary<string,string> ShironetDirectory=new Dictionary<string,string>{
        {"עדן בן זקן","16843"},{"אריק איינשטיין","166"},{"אייל גולן","92"},
        {"אביתר בנאי","41"},{"אביב גפן","34"},{"ברי סחרוף","202"},{"עברי לידר","764"}
    };
    static string ShironetText(string html){
        return Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html,@"<[^>]{1,1500}>","",RegexOptions.None,ShironetLimit)),
            @"[\u200e\u200f\u202a-\u202e\u2066-\u2069]","").Trim();
    }
    // Never request an href directly. Reconstruct each request from numeric IDs.
    static IEnumerable<string> ShironetLinks(string html,string caption,string performer,bool song){
        if(String.IsNullOrEmpty(html)||html.Length>3000000)yield break;
        foreach(Match m in Regex.Matches(html,@"(?is)<a\b[^>]{0,1600}?\shref\s*=\s*([""'])([^""'<>]{1,800})\1[^>]*>(.{1,900}?)</a\s*>",RegexOptions.None,ShironetLimit)){
            if(!Same(ShironetText(m.Groups[3].Value),caption))continue;
            Uri uri;
            if(!Uri.TryCreate(new Uri(ShironetRoot),WebUtility.HtmlDecode(m.Groups[2].Value),out uri)
                ||uri.Scheme!="https"||!uri.IsDefaultPort||uri.UserInfo!=""||
                (uri.Host!="mshironet.mako.co.il"&&uri.Host!="shironet.mako.co.il")||uri.AbsolutePath!="/artist")continue;
            var args=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(string field in uri.Query.TrimStart('?').Split('&')){
                var pair=field.Split('=');
                if(pair.Length!=2||args.ContainsKey(pair[0])){args.Clear();break;}
                args.Add(pair[0],pair[1]);
            }
            string id,work,type,lang;
            if(!args.TryGetValue("prfid",out id)||!Regex.IsMatch(id,@"^[1-9]\d{0,8}$")||
               (args.TryGetValue("lang",out lang)&&lang!="1")||(performer!=null&&id!=performer))continue;
            args.TryGetValue("type",out type);
            if(!song){
                if(!args.ContainsKey("wrkid")&&(type==null||type=="works"))yield return id;
            }else if(type=="lyrics"&&args.TryGetValue("wrkid",out work)&&Regex.IsMatch(work,@"^[1-9]\d{0,8}$"))
                yield return ShironetArtist+id+"&type=lyrics&wrkid="+work;
        }
    }
    static string ShironetPage(string html,string title,string[] names){
        if(String.IsNullOrEmpty(html)||html.Length>3000000)return null;
        string heading=ShironetText(Regex.Match(html,@"(?is)<h1\b[^>]*>(.{1,500}?)</h1\s*>",RegexOptions.None,ShironetLimit).Groups[1].Value);
        string[] parts=Regex.Split(heading,@"\s+[-–־]\s+",RegexOptions.None,ShironetLimit);
        if(parts.Length<2||!Same(String.Join(" - ",parts.Skip(1)),title)||!names.Any(n=>HebrewCredit(n,parts[0])))return null;
        foreach(Match m in Regex.Matches(html,@"(?is)<(span|div|p)\b[^>]{0,1200}?\b(?:class|id)\s*=\s*[""'][^""']*\b(?:artist_lyrics_text|artist_lyrics_txt|lyrics_text|lyrics_txt|song_lyrics|lyrics)\b[^""']*[""'][^>]*>(.*?)</\1\s*>",RegexOptions.None,ShironetLimit)){
            var body=m.Groups[2].Value;
            if(body.Length>100000||Regex.IsMatch(body,@"(?i)<(?:script|iframe|style|aside|nav|a)\b"))continue;
            body=Regex.Replace(body,@"(?i)</p\s*>","\n\n");
            string text=ShironetText(Regex.Replace(body,@"(?i)<br\b[^>]*>","\n"));
            var rows=HebrewRows(text);
            if(rows!=null)return HebrewLayout(text,rows);
        }
        return null;
    }
    internal static string IsraelSource(Project p,CancellationToken ct,Func<string,CancellationToken,string> fetch){
        ct.ThrowIfCancellationRequested();
        if(p==null||fetch==null)return null;
        string title=Fold(BaseTitle(p.Title));
        if(title.Length>180||!Regex.IsMatch(title,@"[א-ת]"))return null;
        var names=HebrewArtists(p.Artist).Distinct().Take(3).ToArray();
        if(names.Length==0)return null;
        var visited=new HashSet<string>();bool unavailable=false;
        Func<string,string> read=url=>{
            ct.ThrowIfCancellationRequested();
            if(unavailable||visited.Count>=6||!visited.Add(url))return null;
            try{
                var data=fetch(url,ct);ct.ThrowIfCancellationRequested();
                if(!String.IsNullOrEmpty(data)&&Regex.IsMatch(data,@"(?i)<title[^>]*>\s*(?:access denied|captcha|just a moment|security check)")){
                    unavailable=true;return null;
                }
                return data;
            }
            catch(OperationCanceledException){throw;}
            catch(WebException ex){
                ct.ThrowIfCancellationRequested();
                using(var resp=ex.Response as HttpWebResponse)unavailable=resp==null||resp.StatusCode!=HttpStatusCode.NotFound;
                return null;
            }
            catch(Exception){ct.ThrowIfCancellationRequested();unavailable=true;return null;}
        };
        Func<string,string,string> find=(html,id)=>{
            foreach(var song in ShironetLinks(html,title,id,true).Distinct().Take(2)){
                string result=ShironetPage(read(song),title,names);
                if(result!=null)return result;
            }
            return null;
        };
        foreach(string name in names){
            string id;
            if(!ShironetDirectory.TryGetValue(name,out id))continue;
            string body=find(read(ShironetArtist+id),id);
            if(body!=null)return body;
        }
        string results=read(ShironetRoot+"/search?q="+Uri.EscapeDataString(title));
        string matched=find(results,null);
        if(matched!=null)return matched;
        foreach(string name in names){
            int letter=HebrewAlphabet.IndexOf(name[0]);
            if(letter<0)continue;
            string id=ShironetLinks(results,name,null,false).FirstOrDefault()??
                ShironetLinks(read(ShironetRoot+"/html/indexes/performers/heb_"+letter+"_popular.html"),name,null,false).FirstOrDefault();
            if(id==null)continue;
            string body=find(read(ShironetArtist+id),id)??find(read(ShironetArtist+id+"&type=works"),id);
            if(body!=null)return body;
        }
        return null;
    }
 }
}
