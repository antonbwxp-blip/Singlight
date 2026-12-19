using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
namespace Singlight {
 public static partial class Lyrics {
    static string TokenDigest(IEnumerable<Word> words){
        using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(String.Join(" ",words.Select(w=>w.Key))))).Replace("-","");
    }
    // The artist's description has bare section titles, a repeated bridge line
    // and a final chorus cue. All paths must pass BOTH complete fingerprints.
    static List<Word> HappyWords(CueSheet sheet,string[] lines){
        var none=new List<Word>();
        string body=String.Join(" ",lines.Where(t=>!SectionCue(t)&&!Same(t,"Intro")));
        body=System.Text.RegularExpressions.Regex.Replace(body,@"(?i)(did)(?:\.{3}|…)(so)\b","$1... $2");
        var w=Words(body,0).ToList();
        if(w.Count==417&&TokenDigest(w)==sheet.fullKey)return w;
        if(w.Count==379&&w[366].Key=="x2"){
            w.RemoveAt(366);w.InsertRange(366,w.GetRange(361,5));
            w.AddRange(w.GetRange(sheet.repeatWord,sheet.repeatLength));
            return w;
        }
        if(w.Count<410||w.Count>8000)return none;
        // Find the opening phrase in alternate published transcripts. Do not
        // accept incomplete endings or substitute unverified transcription.
        const string opening="2B1FA9010FEA60EA87520B0B515AB0C5A84DE3E50319E4E67121E3840AAFF5D9";
        for(int i=0;i<=Math.Min(w.Count-410,2500);i++){
            if(TokenDigest(w.GetRange(i,8))!=opening)continue;
            var copy=w.GetRange(i,Math.Min(440,w.Count-i));
            if(copy[92].Key=="everyday"&&copy[206].Key=="everyday"){
                foreach(int idx in new[]{206,92}){
                    copy.RemoveAt(idx);copy.InsertRange(idx,Words("every day",0));
                }
            }else copy.Insert(53,copy[171]);
            copy.Insert(192,copy[16]);copy.Insert(205,copy[8]);
            copy[81]=Words("nothing",0).First();
            copy[150]=copy[268]=Words("cuz",0).First();
            copy[157]=copy[275];copy[159]=copy[277]=Words("high",0).First();
            var result=copy.GetRange(0,383);
            var chorus=result.GetRange(sheet.repeatWord,sheet.repeatLength);
            int hit=0;
            foreach(var word in copy.Skip(383))if(hit<chorus.Count&&word.Key==chorus[hit].Key)hit++;
            if(hit<14||!copy.Skip(383).Any(t=>t.Key==chorus.Last().Key))continue;
            result.AddRange(chorus);
            if(TokenDigest(result)==sheet.fullKey)return result;
        }
        return none;
    }
    // Only expand a section cue when the *entire* publisher input matches.
    static string[] ArtistRows(CueSheet sheet,string[] rows){
        var none=new string[0];
        var words=sheet.video=="KuenrrB5D30"?HappyWords(sheet,rows):Words(String.Join(" ",rows),0).ToList();
        int size=sheet.counts.Sum();
        if(words.Count==size-sheet.repeatLength+2&&TokenDigest(words)==sheet.cueKey){
            words.RemoveRange(words.Count-2,2);
            if(sheet.repeatWord<0||sheet.repeatWord+sheet.repeatLength>words.Count)return none;
            words.AddRange(words.GetRange(sheet.repeatWord,sheet.repeatLength));
        }
        if(words.Count!=size||TokenDigest(words)!=sheet.fullKey)return none;
        int at=0;var result=new List<string>();
        foreach(int count in sheet.counts){
            if(count<=0)return none;
            result.Add(String.Join(" ",words.GetRange(at,count).Select(w=>w.Raw)));at+=count;
        }
        return Digest(result)==sheet.digest?result.ToArray():none;
    }
    // The alternate transcript has extra ad-libs and a handful of differences.
    // Apply this edition's corrections only in memory. ArtistRows rejects the
    // entire result unless every word, in order, matches the artist fingerprint.
    static string[] AlternateWords(string[] page){
        if(page.Length!=494)return new string[0];
        var result=new List<string>();
        for(int i=0;i<page.Length;i++){
            if(i==20)result.Add(Char.ToUpperInvariant(page[64][0])+page[64].Substring(1));
            switch(i){
                case 141:case 142:case 152:case 153:case 305:case 306:case 362:case 480:case 481:continue;
                case 104:case 258:case 433:result.Add(page[49].ToLowerInvariant());break;
                case 203:result.Add(page[7].ToLowerInvariant());break;
                case 224:
                    if(page[i].Length!=6)return new string[0];
                    result.Add(page[i].Substring(0,5));break;
                default:result.Add(page[i]);break;
            }
        }
        return result.ToArray();
    }
    internal static string[] AlternateRows(CueSheet sheet,string html){
        var none=new string[0];
        if(sheet==null||(sheet.video!="s8oMtypgXOs"&&sheet.video!="KuenrrB5D30")||!sheet.followAudio||String.IsNullOrEmpty(html)||html.Length>3000000)return none;
        var limit=TimeSpan.FromSeconds(2);
        string clean=System.Text.RegularExpressions.Regex.Replace(html,@"(?is)<!--.*?-->|<(script|style|noscript)\b[^>]*>.*?</\1\s*>"," ",System.Text.RegularExpressions.RegexOptions.None,limit);
        clean=System.Text.RegularExpressions.Regex.Replace(clean,@"<[^>]*>"," ",System.Text.RegularExpressions.RegexOptions.None,limit);
        clean=System.Net.WebUtility.HtmlDecode(clean).Replace("\u200B","").Replace("\u00AD","");
        if(sheet.video=="KuenrrB5D30"){
            clean=System.Text.RegularExpressions.Regex.Replace(clean,@"\[[^\]]{1,180}\]"," ");
            return ArtistRows(sheet,new[]{clean});
        }
        var start=System.Text.RegularExpressions.Regex.Match(clean,@"(?i)\[\s*verse\s+1\b[^\]]{0,150}\]");
        if(!start.Success)return none;
        clean=clean.Substring(start.Index,Math.Min(18000,clean.Length-start.Index));
        clean=System.Text.RegularExpressions.Regex.Replace(clean,@"\[[^\]]{1,180}\]"," ");
        var page=Words(clean,0).Take(494).Select(w=>w.Raw).ToArray();
        return ArtistRows(sheet,AlternateWords(page));
    }
    static int[] AnchorMap(List<Word> heard,Word[] expected){
        int n=heard.Count,m=expected.Length,stride=m+1;
        var trace=new byte[(n+1)*stride];
        var prev=new int[stride];var next=new int[stride];
        for(int j=1;j<=m;j++)prev[j]=-j*3;
        for(int i=1;i<=n;i++){
            next[0]=-i*3;
            for(int j=1;j<=m;j++){
                bool hit=heard[i-1].Key==expected[j-1].Key;
                int score=prev[j-1]+(hit?(expected[j-1].Key.Length>3?10:6):-4);
                byte dir=0;
                if(prev[j]-3>score){score=prev[j]-3;dir=1;}
                if(next[j-1]-3>score){score=next[j-1]-3;dir=2;}
                trace[i*stride+j]=dir;next[j]=score;
            }
            var swap=prev;prev=next;next=swap;
        }
        var map=Enumerable.Repeat(-1,m).ToArray();
        for(int i=n,j=m;i>0&&j>0;){
            byte dir=trace[i*stride+j];
            if(dir==1){i--;continue;}
            if(dir==2){j--;continue;}
            i--;j--;
            if(heard[i].Key==expected[j].Key)map[j]=i;
        }
        var clean=(int[])map.Clone();
        for(int j=0;j<m;j++){
            if(map[j]<0)continue;
            bool supported=false;
            for(int k=Math.Max(0,j-3);k<=Math.Min(m-1,j+3);k++){
                if(k==j||map[k]<0||Math.Abs(map[k]-map[j])>4)continue;
                if(Math.Abs(heard[map[k]].Time-heard[map[j]].Time)<4){supported=true;break;}
            }
            if(!supported)clean[j]=-1;
        }
        return clean;
    }
    static bool FollowRecording(Project p,CueSheet sheet,string[] rows,Func<int[],bool> evidence=null){
        var original=p.Lines;
        if(original==null||original.Count==0||original.Count>3000)return false;
        var expected=Words(String.Join(" ",rows),0).ToArray();
        if(expected.Length!=sheet.counts.Sum()||TokenDigest(expected)!=sheet.fullKey)return false;
        var heard=new List<Word>();var ends=new List<double>();
        foreach(var line in original){
            if(line==null||String.IsNullOrWhiteSpace(line.Text)||line.Text.Length>500||Filler(line.Text)||
               !(line.A>=0&&line.B>line.A&&line.B<=p.Duration+.025))continue;
            var group=Words(line.Text,0).ToArray();
            bool marked=Timing.Valid(line,group.Length);
            for(int k=0;k<group.Length;k++){
                group[k].Time=line.A+(line.B-line.A)*(marked?line.Marks[k]:(double)k/group.Length);
                if(heard.Count>0&&group[k].Time<=heard[heard.Count-1].Time)continue;
                heard.Add(group[k]);
                ends.Add(line.A+(line.B-line.A)*(marked&&k+1<group.Length?line.Marks[k+1]:(double)(k+1)/group.Length));
            }
        }
        int count=expected.Length;
        if(heard.Count<24||heard.Count>6000||(long)count*heard.Count>8000000)return false;
        var map=AnchorMap(heard,expected);
        if(evidence!=null&&!evidence(map))return false;
        var anchors=Enumerable.Range(0,count).Where(i=>map[i]>=0).ToArray();
        if(anchors.Length<count*.28||anchors[0]>12||anchors.Last()<count-13)return false;
        int tail=count-sheet.repeatLength;
        foreach(int start in new[]{sheet.repeatWord,tail}){
            int hits=0,pairs=0;
            for(int j=start;j<start+sheet.repeatLength;j++)if(map[j]>=0){
                hits++;
                if(j>start&&map[j-1]>=0&&map[j]==map[j-1]+1)pairs++;
            }
            if(hits<sheet.repeatLength*.24||pairs<5)return false;
        }
        if(heard[map[anchors.Last()]].Time-heard[map[anchors[0]]].Time<p.Duration*.62)return false;
        var at=new double[count+1];
        foreach(int i in anchors)at[i]=heard[map[i]].Time;
        int first=anchors[0],last=anchors.Last();
        bool prefix=first>0&&map[first]==first&&at[first]-heard[0].Time<=first*.8;
        if(first>0)at[0]=prefix?heard[0].Time:Math.Max(0,Math.Max(map[first]>0?heard[0].Time:0,at[first]-.34*first));
        at[count]=Math.Min(p.Duration,Math.Max(ends[map[last]],at[last]+.20)+.31*(count-1-last));
        if(first>0&&at[first]-at[0]<first*.035)return false;
        int left=0;
        foreach(int right in anchors.Concat(new[]{count})){
            if(right==left)continue;
            int span=right-left;
            if(span>38||at[right]-at[left]<span*.025)return false;
            bool useTimes=right<count&&map[left]>=0&&map[right]-map[left]==span;
            for(int i=left+1;i<right;i++)
                at[i]=prefix&&left==0?heard[i].Time:useTimes?heard[map[left]+i-left].Time:at[left]+(at[right]-at[left])*(i-left)/span;
            left=right;
        }
        int index=0;var output=new List<Line>();
        for(int r=0;r<rows.Length;r++){
            int size=sheet.counts[r],next=index+size;
            double a=at[index],b=at[next];
            if(map[next-1]>=0&&b-ends[map[next-1]]>.5)
                b=Math.Min(b,Math.Max(at[next-1]+.14,ends[map[next-1]]));
            if(b-a<.08||b-a>15||b>p.Duration+.02)return false;
            var marks=Enumerable.Range(index,size).Select(i=>(at[i]-a)/(b-a)).ToArray();
            var near=original.Where(l=>l!=null).OrderBy(l=>Math.Abs(l.A-a)).First();
            var line=new Line(a,b,rows[r]){Marks=marks,Singer=near.Singer,Check=map[index]>=0?"Aligned":"Review"};
            if(!Timing.Valid(line,size))return false;
            output.Add(line);index=next;
        }
        Studio.Check(new Project{Duration=p.Duration,Lines=output});
        p.Lines=output;return true;
    }
    internal static void VerifyArtist(){
        var p=new Project{Title="Ninth Key- DARK TIME SUNSHINE",Artist="Ninth Key",Duration=226};
        var known=Profile(p);
        if(known==null||known.video!="s8oMtypgXOs"||!known.followAudio||known.counts.Sum()!=486)throw new InvalidDataException("Artist match");
        if(Profile(new Project{Artist="Ninth Key - Topic",Title="DARK TIME SUNSHINE (feat. Ekoh & Lo Spirit) (Official Video) (2)",Duration=226})!=known||
           Profile(new Project{Artist="Ninth Key",Title="DARK TIME SUNSHINE (live)",Duration=226})!=null||
           Profile(new Project{Artist="A different band",Title="DARK TIME SUNSHINE",Duration=226})!=null)
            throw new InvalidDataException("Artist credit or alternate edition");
        p.Duration=190;
        if(Profile(p)!=null)throw new InvalidDataException("Wrong recording accepted");
        const string input="Credits\r\nLYRICS-\r\n[Chorus]\r\nSilver lantern\r\nChorus 3\r\n#end";
        string json=Studio.Json().Serialize(new {shortDescription=input});
        if(VideoSheet(Description(json))!="Silver lantern\nChorus 3")throw new InvalidDataException("Artist heading");
        var unique=Enumerable.Range(0,415).Select(i=>"word"+i).ToArray();
        var all=unique.Concat(unique.Skip(243).Take(71)).ToArray();
        var raw=String.Join(" ",unique)+"\nChorus 3";
        var test=new CueSheet{counts=known.counts,followAudio=true,repeatWord=243,repeatLength=71,
            cueKey=TokenDigest(Words(raw,0)),fullKey=TokenDigest(Words(String.Join(" ",all),0)),digest=Digest(all)};
        string[] rows=ArtistRows(test,CleanSheet(raw));
        if(rows.Length!=76||!String.Join(" ",rows).Split(' ').SequenceEqual(all)||
           ArtistRows(test,CleanSheet(raw+" wrong")).Length!=0)throw new InvalidDataException("Artist repeat marker");
        var song=new Project{Duration=226};
        for(int i=0;i<all.Length;i+=6){
            var heard=String.Join(" ",all.Skip(i).Take(6).Select((w,j)=>j%3==0?"wrong":w));
            song.Lines.Add(new Line(7+i*.43,7+(i+6)*.43,heard));
        }
        if(!FollowRecording(song,test,rows)||song.Lines[5].Text!=rows[5]||Math.Abs(song.Lines[0].A-7)>.001)
            throw new InvalidDataException("Recording alignment");
        song.Lines.RemoveRange(64,12);
        if(FollowRecording(song,test,rows))throw new InvalidDataException("Missing ending accepted");
    }
 }
}