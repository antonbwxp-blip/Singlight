using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Net;
using System.Threading;

namespace Singlight {
 public static partial class Lyrics {
    // The acoustic release has different words, line breaks and running time
    // from the official studio video. Never take timing from the other edition.
    static bool IsEverlastingAcoustic(Project p){
        if(!(p.Duration>=213 && p.Duration<=219))return false;
        string artist=Regex.Replace(p.Artist??"", @"(?i)\s+-\s+Topic\s*$","").Trim();
        string title=Regex.Replace(p.Title??"", @"\s*\(\d+\)\s*$","").Trim();
        for(int i=0;i<3;i++)title=BaseTitle(title);
        var prefix=Regex.Match(title,@"(?i)^Seafret\s*[-\u2013\u2014]\s*(.+)$");
        if(prefix.Success){
            if(artist==""||Same(artist,"Unknown Artist"))artist="Seafret";
            title=prefix.Groups[1].Value;
        }
        if(Same(title,"Seafret")){title=artist;artist="Seafret";}
        return Same(artist,"Seafret")&&(Same(title,"Everlasting Acoustic")||Same(title,"Everlasting Acoustic Version"));
    }

    // No song text is stored. These digests cover every word in sequence.
    // Sources sometimes show the final phrase once and sometimes twice.
    static readonly int[] AcousticCounts={
        9,8,8,9,8,7,5,6,6,5,5,9,6,6,2,4,6,8,4,5,6,
        7,10,7,7,7,9,4,5,6,6,6,2,4,6,8,4,5,
        8,8,8,7,5,7,7,5,5,5,6,6,6,2,4,6,8,4,5,6
    };
    const string AcousticOpening="612E8B56891271DF3414E530C1F34A3A52FE43B7882225E0D1D4D466DA3D806C";
    const string AcousticBody="93BA72F8696779A2E627147F34978B6987B44346A80371DE8BF52DC11BEA1F88";
    const string AcousticEncore="2E942FCABBACCFF30674666F2CC6388EA6EF8E1D88CA88923D7BF5384C05E7BD";
    const string AcousticTone="https://tone.tr/en/song/everlasting-acoustic";


    static string[] AcousticRows(string input,bool html){
        var rows=ParseAcoustic(input,html,false);
        if(rows==null&&html)rows=ParseAcoustic(input,true,true);
        return rows;
    }
    static string[] ParseAcoustic(string input,bool html,bool inline){
        if(String.IsNullOrWhiteSpace(input)||input.Length>3000000)return null;
        var time=TimeSpan.FromSeconds(1);
        if(html){
            input=Regex.Replace(input,@"(?is)<!--.*?-->|<(script|style|noscript|svg)\b[^>]*>.*?</\1\s*>"," ",RegexOptions.None,time);
            if(inline)input=Regex.Replace(input,@"(?i)</?(?:em|strong|b|span|i|a|mark|u|small)\b[^>]*>","",RegexOptions.None,time);
            input=WebUtility.HtmlDecode(Regex.Replace(input,@"<[^>]*>"," ",RegexOptions.None,time));
        }
        // Normalize the two visually identical letter forms used on these pages.
        input=input.Replace('\u0435','e').Replace("\u200b","").Replace("\u00ad","").Replace('\u2014','-');
        input=Regex.Replace(input,@"\[[^\]]{1,160}\]"," ",RegexOptions.None,time);
        var words=Words(input,0).Take(5000).ToList();
        int length=AcousticCounts.Sum();
        for(int start=0;start<=words.Count-length;start++){
            if(words[start].Key.Length!=5||TokenDigest(words.GetRange(start,9))!=AcousticOpening)continue;
            var body=new List<Word>(length);
            int at=start;
            foreach(int count in AcousticCounts){
                // Only a boundary can carry a heading. A section name inside
                // a sung phrase is an ordinary word and must be preserved.
                if(at<words.Count){
                    string key=words[at].Key;
                    if(key=="pre"&&at+1<words.Count&&words[at+1].Key=="chorus"){at++;key="chorus";}
                    if(key=="prechorus"||key=="chorus"||key=="verse"||key=="verse2"||key=="bridge"){
                        at++;
                        if(at<words.Count&&Regex.IsMatch(words[at].Key,@"^[1-9]$"))at++;
                    }
                }
                if(at+count>words.Count)break;
                body.AddRange(words.GetRange(at,count));at+=count;
            }
            if(body.Count!=length||TokenDigest(body)!=AcousticBody)continue;
            var rows=new List<string>();int pos=0;
            foreach(int count in AcousticCounts){
                var row=String.Join(" ",body.GetRange(pos,count).Select(w=>w.Raw));
                if(row.Length>180||row.Any(c=>Char.IsControl(c)||c=='<'||c=='>'))return null;
                if(Char.IsLower(row[0]))row=Char.ToUpperInvariant(row[0])+row.Substring(1);
                rows.Add(row);pos+=count;
            }
            return rows.ToArray();
        }
        return null;
    }
    static string GetAcousticReference(CancellationToken token){
        token.ThrowIfCancellationRequested();
        string page;
        try{page=FetchText(AcousticTone,token);}
        catch(WebException ex){
            token.ThrowIfCancellationRequested();
            if(ex.Status!=WebExceptionStatus.Timeout)throw;
            page=FetchText(AcousticTone,token);
        }
        var rows=AcousticRows(page,true);
        return rows==null?null:String.Join("\n",rows);
    }

    // Require adjacent word matches throughout both verses, the bridge and
    // the closing chorus. A repeated chorus alone cannot identify the take.
    static bool AcousticEvidence(int[] map,bool twice){
        int[] bounds={0,85,132,194,235,290,347,353};
        if(map.Length!=(twice?359:353)||map.Count(i=>i>=0)<map.Length*.36)return false;
        for(int k=1;k<bounds.Length;k++){
            int left=bounds[k-1],right=bounds[k],hits=0,pairs=0;
            for(int i=left;i<right;i++)if(map[i]>=0){
                hits++;
                if(i>left&&map[i-1]>=0&&map[i]==map[i-1]+1)pairs++;
            }
            if(hits<(right-left)*.22||pairs<Math.Max(1,(right-left)/17))return false;
        }
        if(twice){
            // Both performances must be separately audible, not two halves of one.
            foreach(int from in new[]{347,353}){
                int pairs=0;
                for(int i=from+1;i<from+6;i++)if(map[i-1]>=0&&map[i]==map[i-1]+1)pairs++;
                if(pairs<2)return false;
            }
        }
        return true;
    }
    static bool AlignAcoustic(Project p,string[] rows,int[] counts,string bodyKey,string encoreKey){
        foreach(bool twice in new[]{true,false}){
            string[] lines=twice?rows.Concat(new[]{rows.Last()}).ToArray():rows;
            var guide=new CueSheet{followAudio=true,counts=twice?counts.Concat(new[]{counts.Last()}).ToArray():counts,
                fullKey=twice?encoreKey:bodyKey,repeatWord=85,repeatLength=41};
            if(FollowRecording(p,guide,lines,map=>AcousticEvidence(map,twice)))return true;
        }
        return false;
    }
    static string CheckAcoustic(Project p,string reference,string catalog,string genius,string plain,string video){
        foreach(string text in new[]{reference,catalog,genius,plain,video}){
            var rows=AcousticRows(text,false);
            if(rows==null)continue;
            if(!AlignAcoustic(p,rows,AcousticCounts,AcousticBody,AcousticEncore))
                return "Acoustic lyrics found, but the vocals did not match throughout. Use the full recording or import a timed LRC.";
            p.LyricSource="Everlasting (Acoustic) / checked against vocals";
            return "Acoustic version matched. "+p.Lines.Count+" lines timed to your recording. "+p.Lines.Count(l=>l.Check=="Review")+" estimated starts to review.";
        }
        return "Acoustic lyrics unavailable. Retry lyrics or open Edit lyrics to paste the acoustic version or import an LRC.";
    }
 }
}
