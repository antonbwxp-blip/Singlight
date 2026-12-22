using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Singlight {
 internal static class Timing {
    // Keep the sung line out of both the preview and the main display
    // during an instrumental. Leave normal phrase-to-phrase cues alone.
    internal const double InstrumentalGap=3.3,LyricLead=2;
    sealed class Beat {
        internal string Text;
        internal double At,Raw,End;
        internal bool Phrase;
    }
    internal static bool Valid(Line line,int count){
        if(count==0||line.Marks==null||line.Marks.Length!=count||line.Marks[0]!=0)return false;
        double prev=-1;
        foreach(double d in line.Marks){
            if(double.IsNaN(d)||d<0||d>=1||d<=prev)return false;
            prev=d;
        }
        return true;
    }
    internal static int[] Centiseconds(Line line,string text){
        var words=Regex.Matches(text,@"\S+\s*");
        int n=words.Count;
        var durations=new int[n];
        int total=Math.Max(n,(int)(Math.Round(line.B*100)-Math.Round(line.A*100)));
        bool valid=Valid(line,n);int last=0;
        for(int i=0;i<n;i++){
            double part=i+1==n?1:valid?line.Marks[i+1]:words[i+1].Index/(double)text.Length;
            int stop=Math.Max(last+1,Math.Min(total-(n-i-1),(int)Math.Round(total*part)));
            durations[i]=stop-last;last=stop;
        }
        return durations;
    }
    // Whisper's alignment positions in full JSON are in 10 ms units.
    // Its peaks are usually inside a word, not at the beginning of the sound.
    // Seek a nearby attack after a quiet interval, bounded by the current clip.
    static double Attack(double estimate,double lo,double hi,List<double> levels,double threshold){
        int low=Math.Max(2,(int)(Math.Max(lo,estimate-.43)*20));
        int high=Math.Min(levels.Count-2,(int)(Math.Min(hi,estimate+.42)*20));
        double best=.54,at=estimate;
        for(int i=low;i<=high;i++){
            if(levels[i]<threshold||levels[i-1]>=threshold||levels[i-2]>=threshold||levels[i+1]<threshold*.8)continue;
            double time=i*.05-.035;
            double score=Math.Abs(time-estimate);
            if(i>=5&&levels[i-3]+levels[i-4]+levels[i-5]<threshold*2.4)score-=.13;
            if(score<best){best=score;at=time;}
        }
        return Math.Max(lo,Math.Min(at,hi));
    }
    static double Tail(double min,double stop,List<double> rms,double gate){
        int i=Math.Min(rms.Count,(int)Math.Floor(stop*20));
        while(i>0&&(i-1)*.05>=min&&rms[i-1]<gate)i--;
        return Math.Min(stop,Math.Max(min,i*.05+.055));
    }
    static bool Audible(double a,double b,List<double> rms,double gate){
        int n=0;
        for(int i=Math.Max(0,(int)(a*20));i<Math.Min(rms.Count,b*20);i++)if(rms[i]>gate*.78&&++n>=2)return true;
        return false;
    }
    static bool Punct(string s){return Regex.IsMatch(s,@"[,.!?;:،。！？]$");}
    internal static List<Line> FromVoice(Studio.Result result,double lo,double hi,List<double> levels,double threshold){
        var list=new List<Beat>();
        int missing=0,seen=0;
        foreach(var phrase in result.transcription){
            if(phrase.tokens==null)return null;
            var text=phrase.text.Trim();
            if(Regex.IsMatch(text,@"(?i)^(\[.*?\]|\(.*?\)|music|thank you for watching[.!]?|subtitles by .*)$"))continue;
            bool first=true;
            foreach(var token in phrase.tokens){
                if(String.IsNullOrEmpty(token.text)||token.text.StartsWith("[_"))continue;
                string t=token.text.Trim().Trim('♪','♫');
                if(t=="")continue;
                if(!Regex.IsMatch(t,@"[\p{L}\p{N}\p{M}]")){
                    if(list.Count>0)list.Last().Text+=t;
                    continue;
                }
                seen++;
                if(token.t_dtw<0||token.t_dtw*.01>hi-lo+.65){missing++;continue;}
                double time=Math.Min(hi,lo+.01*token.t_dtw);
                if(!first&&!char.IsWhiteSpace(token.text[0])&&list.Count>0){
                    var last=list.Last();last.Text+=t;last.End=time;continue;
                }
                list.Add(new Beat{Text=t,Raw=time,End=time,Phrase=first});first=false;
            }
        }
        if(list.Count==0||missing>seen*.17||list.Any(b=>b.Text.Length>100))return null;
        if(list.Count>1&&list.Last().Raw-list[0].Raw<.035*(list.Count-1))return null;
        for(int i=0;i<list.Count;i++){
            var x=list[i];var prev=i==0?null:list[i-1];
            double gap=prev==null?1:x.Raw-prev.End;
            double estimate=x.Raw-Math.Min(.47,Math.Max(.10,gap+.045));
            if(prev!=null&&gap<-.08)return null;
            if(prev!=null&&Punct(prev.Text)&&gap>.75)estimate-=.06;
            double earliest=prev==null?lo:prev.At+.045;
            double latest=hi-.08-.045*(list.Count-1-i);
            if(latest<earliest)return null;
            if(x.Phrase||gap>.54||prev==null||Punct(prev.Text))estimate=Attack(estimate,earliest,Math.Min(latest,x.Raw+.03),levels,threshold);
            x.At=Math.Min(latest,Math.Max(earliest,estimate));
        }
        if(Lyrics.Filler(String.Join(" ",list.Select(x=>x.Text))))return null;
        var output=new List<Line>();
        int from=0;
        while(from<list.Count){
            int stop=from+1,chars=list[from].Text.Length;
            for(;stop<list.Count;stop++){
                var b=list[stop];var a=list[stop-1];
                double length=b.At-list[from].At,gap=b.Raw-a.End;
                if(b.Phrase&&length>.53||gap>1.04&&length>.82||
                    Punct(a.Text)&&length>1.14&&chars>=8||
                    (chars+b.Text.Length>=42||length>5.7)&&length>.65)break;
                if(chars+b.Text.Length>150)break;
                chars+=1+b.Text.Length;
            }
            var last=list[stop-1];
            double start=list[from].At,end=stop<list.Count?list[stop].At:hi;
            double floor=last.At+.075;
            if(end-floor>.18)end=Tail(floor,end,levels,threshold);
            if(end-start>=.105&&Audible(start,end,levels,threshold)){
                var words=list.GetRange(from,stop-from);
                var line=new Line(start,end,string.Join(" ",words.Select(w=>w.Text)));
                line.Marks=words.Select(w=>(w.At-start)/(end-start)).ToArray();
                output.Add(line);
            }
            from=stop;
        }
        return output.Count>0?output:null;
    }
    // Preserve a single offset for the entire take. Reject rather than
    // silently dropping a line or clamping all early words to zero.
    internal static List<Line> Shift(List<Line> lines,double seconds,double duration){
        if(double.IsNaN(seconds)||double.IsInfinity(seconds))throw new ArgumentException("Enter a timing adjustment in seconds.");
        var moved=new List<Line>();
        foreach(var line in lines){
            double a=Math.Round(line.A+seconds,3),b=Math.Min(duration,Math.Round(line.B+seconds,3));
            if(a<0||b-a<.05)throw new ArgumentException("That shift would push a lyric outside the song. Choose a smaller adjustment.");
            moved.Add(new Line(a,b,line.Text){Marks=line.Marks,Releases=line.Releases,EstimatedMarks=line.EstimatedMarks,Singer=line.Singer,Check=line.Check,Detected=line.Detected});
        }
        Studio.Check(new Project{Duration=duration,Lines=moved});
        return moved;
    }
 }
}
