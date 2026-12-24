using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Singlight {
 public static partial class Lyrics {
    // A spelling used in a credit is a discovery hint. Lyrics still need the
    // correct song version and enough matching words in the local recording.
    static readonly Dictionary<string,string[]> ArtistSpellings=BuildArtistSpellings();
    static Dictionary<string,string[]> BuildArtistSpellings(){
        var table=new Dictionary<string,string[]>();
        foreach(var group in new[]{
            "עדן בן זקן|Eden Ben Zaken|Eden Ben-Zaken",
            "ששון איפרם שאולוב|Sasson Ifram Shaulov|Sasson Efram Shaulov|Sason Ifram Shaulov",
            "עדן גולן|Eden Golan|Эден Голан",
            "אייל גולן|Eyal Golan","עומר אדם|Omer Adam","נועה קירל|Noa Kirel",
            "ישי ריבו|Ishay Ribo|Ishai Ribo","עידן רייכל|Idan Raichel",
            "אריק איינשטיין|Arik Einstein","שלמה ארצי|Shlomo Artzi",
            "שרית חדד|Sarit Hadad","אושר כהן|Osher Cohen","אודיה|Odeya",
            "איתי לוי|Itay Levi|Itai Levy","חנן בן ארי|Hanan Ben Ari",
            "אביתר בנאי|Eviatar Banai|Evyatar Banai","יהודית רביץ|Yehudit Ravitz",
            "שלום חנוך|Shalom Hanoch","מירי מסיקה|Miri Mesika",
            "רביד פלוטניק|Ravid Plotnik","אנה זק|Anna Zak","עברי לידר|Ivri Lider",
            "קרן פלס|Keren Peles","עדן חסון|Eden Hason|Eden Hasson",
            "משה פרץ|Moshe Peretz","עידן עמדי|Idan Amedi"
        }){
            var forms=group.Split('|').Distinct().ToArray();
            foreach(string form in forms)table[Key(Fold(form))]=forms;
        }
        return table;
    }
    static IEnumerable<string> ArtistMembers(string credits){
        if(String.IsNullOrWhiteSpace(credits)||credits.Length>1000)yield break;
        string clean=Regex.Replace(credits.Normalize(NormalizationForm.FormKC),@"\p{Cf}","").Replace('_',' ');
        clean=Regex.Replace(clean,@"(?i)\s*[\[(]\s*(?:feat\.?|ft\.?|featuring)\s+([^\]\)]+)[\]\)]"," / $1");
        // A native spelling is often printed in parentheses after a Latin name.
        clean=Regex.Replace(clean,@"(?i)([a-z])\s*\(([א-תа-яё][^()]{0,100})\)","$1 / $2");
        clean=Regex.Replace(clean,@"(?i)([א-תа-яё])\s*\(([a-z][^()]{0,100})\)","$1 / $2");
        foreach(string part in Regex.Split(clean,@"(?i)\s*[,;/&、，]\s*|\s+(?:feat\.?|ft\.?|featuring|x|\+|עם|ו|и)\s+").Take(12)){
            string name=Regex.Replace(part,@"\s+"," ").Trim();
            if(name.Length>160||Key(name)=="")continue;
            // Hebrew prefixes the conjunction to the next name. Avoid
            // splitting a surname that merely starts with the letter vav.
            int start=0;
            foreach(Match m in Regex.Matches(name,@" ו(?=[א-ת])")){
                string left=name.Substring(start,m.Index-start).Trim(),right=name.Substring(m.Index+2);
                if(!Regex.IsMatch(left,@"[א-תa-zA-Z]")||!Regex.IsMatch(right,@"^[א-ת]{2,}\s+[א-ת]")&&
                   !ArtistSpellings.ContainsKey(Key(Fold(right))))continue;
                yield return left;start=m.Index+2;
            }
            yield return name.Substring(start).Trim();
        }
    }
    static string RussianLatin(string name){
        if(!Regex.IsMatch(name,@"[а-яёА-ЯЁ]"))return null;
        const string letters="абвгдеёжзийклмнопрстуфхцчшщъыьэюя";
        string[] roman={"a","b","v","g","d","e","yo","zh","z","i","y","k","l","m","n","o","p","r","s","t","u","f","kh","ts","ch","sh","shch","","y","","e","yu","ya"};
        var result=new StringBuilder();
        foreach(char c in name.ToLowerInvariant()){
            int i=letters.IndexOf(c);
            if(i<0&&Char.IsLetter(c))return null;
            result.Append(i<0?c.ToString():roman[i]);
        }
        return result.ToString();
    }
    static IEnumerable<string> ArtistVariants(string name){
        string[] forms;
        if(ArtistSpellings.TryGetValue(Key(Fold(name)),out forms))
            foreach(string s in forms)yield return s;
        string roman=RussianLatin(name);
        if(roman!=null&&Key(roman).Length>=5)yield return roman;
    }
    internal static IEnumerable<string> ArtistAliases(string artist){
        var members=ArtistMembers(artist).ToArray();
        return members.Concat(members.SelectMany(ArtistVariants)).Distinct(StringComparer.OrdinalIgnoreCase);
    }
    // Unknown Hebrew artists can be compared to a Latin catalog credit without
    // inventing a native spelling or using partial first/surname matches.
    static string ArtistConsonants(string word){
        if(Regex.IsMatch(word,@"^[א-ת]+$")){
            const string alphabet="אבגדהוזחטיכךלמםנןסעפףצץקרשת";
            string[] sounds={"","b","g","d","h","","z","kh","t","","k","k","l","m","m","n","n","s","","p","p","ts","ts","k","r","sh","t"};
            var result=new StringBuilder();
            foreach(char c in word.TrimEnd('ה'))result.Append(sounds[alphabet.IndexOf(c)]);
            return result.ToString();
        }
        string latin=word.Replace("ch","kh").Replace("tz","ts").Replace("ph","f");
        return Regex.Replace(Regex.Replace(latin,"[aeiouy]",""),@"(.)\1+","$1");
    }
    static bool CrossScriptName(string a,string b){
        if(!Regex.IsMatch(a,@"^[א-ת ]+$")||!Regex.IsMatch(b,@"^[a-z ]+$"))return false;
        var left=a.Split(' ');var right=b.Split(' ');
        if(left.Length<2||left.Length!=right.Length)return false;
        int strength=0;
        for(int j=0;j<left.Length;j++){
            string part=ArtistConsonants(left[j]);
            if(part.Length<1||part!=ArtistConsonants(right[j]))return false;
            strength+=part.Length;
        }
        return strength>=5;
    }
    internal static bool ArtistMatches(string a,string b){
        if(String.IsNullOrWhiteSpace(a)||String.IsNullOrWhiteSpace(b)||a.Length>1000||b.Length>1000)return false;
        if(Same(a,b)&&Key(a)!="")return true;
        var left=ArtistAliases(a).Select(Fold).Distinct().ToArray();
        var right=ArtistAliases(b).Select(Fold).Distinct().ToArray();
        if(left.Select(Key).Intersect(right.Select(Key)).Any(k=>k.Length>=3))return true;
        foreach(string x in left)foreach(string y in right){
            if(ArtistSpellings.ContainsKey(Key(x))||ArtistSpellings.ContainsKey(Key(y)))continue;
            if(CrossScriptName(x,y)||CrossScriptName(y,x))return true;
        }
        return false;
    }
 }
}
