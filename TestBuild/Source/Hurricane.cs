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
    static string[] HurricaneRows(string text){
        if(String.IsNullOrWhiteSpace(text)||text.Length>100000)return null;
        text=Regex.Replace(text,@"[\u200B-\u200F\u202A-\u202E\u2066-\u2069\uFEFF\u0591-\u05BD\u05C1\u05C2]","");
        text=Regex.Replace(text,@"\[[^\]\r\n]{1,140}\]"," ");
        var words=Words(text,0).Take(5000).ToList();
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
 }
}
