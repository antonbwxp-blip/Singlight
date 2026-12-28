using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.IO;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using Singlight;

namespace VoiceRoom {
 // Preserve the old numeric values so existing arrangements and their backups still load.
 public enum PartRole { Me=0, Original=1, Together=2, Muted=3, Backing=4 }
 public sealed class PartWord {
    public string Text,Voice,Section,Cast;
    public double Start,End;
    public int Row,Group;
    public bool Guessed,HarmonyAfter;
    public bool TextEdited,Manual,Estimate,BreakBefore,BreakEdited,Sound,TimingEdited;
    public PartRole Role;
    public string Label(){return Cast??Voice??(Group==3?"Both":Group==2?"Voice B":"Voice A");}
    internal PartWord Copy(){return (PartWord)MemberwiseClone();}
 }
 public sealed class Arrangement {
    public string Title="My part",Lead;
    public PartWord[] Words;
    internal double FirstLineCue{get{return Words==null||Words.Length==0?0:Math.Max(0,Words[0].Start-1.5);}}
    public bool Glow=true;
    public double Size=44,Height=50;
    public int Color,Font;
    internal Arrangement Copy(){
        var c=(Arrangement)MemberwiseClone();c.Words=Words.Select(w=>w.Copy()).ToArray();return c;
    }
    // Paragraphs are layout markers. The source row remains stable for
    // repeat matching, and each token retains its original audio interval.
    internal bool StartsLine(int index){
        return index==0||Words[index].BreakBefore||Words[index-1].Row!=Words[index].Row;
    }
    internal IEnumerable<ArraySegment<PartWord>> Rows(){
        for(int i=0;i<Words.Length;){
            int first=i++;
            while(i<Words.Length&&!StartsLine(i))i++;
            yield return new ArraySegment<PartWord>(Words,first,i-first);
        }
    }
    internal static PartRole RoleFor(PartRole old){
        return old==PartRole.Me||old==PartRole.Muted?PartRole.Me:PartRole.Backing;
    }
    internal static Arrangement Create(Project song){
        var source=song.Lines.Count>0?song.Lines:song.TimingPreview??song.Draft;
        if(source==null)throw new InvalidDataException("This project has no lyrics yet. Import a timed LRC first.");
        bool draft=song.TranscriptPreview||song.LyricSource=="Automatic transcription"||
            song.LyricSource=="Transcription accepted in preview"||song.Pending&&song.TimingPreview==null;
        var words=new List<PartWord>();int row=0;
        foreach(var line in source.Where(t=>t!=null&&t.A>=0&&t.B>t.A&&t.A<song.Duration).OrderBy(t=>t.A)){
            var tokens=Regex.Split(SingerCredits.CleanLine(line.Text),@"\s+").Where(t=>t.Length>0).ToArray();
            if(tokens.Length==0)continue;
            double start=Math.Max(line.A,words.Count==0?0:words.Last().Start+.001);
            double end=Math.Min(song.Duration,line.B);
            if(end<=start)continue;
            if(words.Count>0&&words.Last().End>start)words.Last().End=start;
            int n=tokens.Length;
            bool timed=line.Marks!=null&&line.Marks.Length==n&&line.Marks.All(x=>x>=0&&x<1)&&
                Enumerable.Range(1,n-1).All(i=>line.Marks[i]>line.Marks[i-1]);
            double total=tokens.Sum(t=>Math.Max(2,t.Length)),pos=0;
            for(int j=0;j<n;j++){
                double a=timed?line.Marks[j]:pos/total;
                pos+=Math.Max(2,tokens[j].Length);
                double b=j==n-1?1:timed?line.Marks[j+1]:pos/total;
                if(timed&&line.Releases!=null&&line.Releases.Length==n&&
                    line.Releases[j]>a&&line.Releases[j]<b)b=line.Releases[j];
                bool harmony=j==n-1&&song.HarmonyStops!=null&&song.HarmonyStops.Any(t=>Math.Abs(t-(start+b*(end-start)))<.002);
                words.Add(new PartWord{HarmonyAfter=harmony,Text=tokens[j],Guessed=(draft&&line.Check!="Edited"&&line.UncertainWords==null)||tokens[j].Contains("****")||(line.UncertainWords!=null&&line.UncertainWords.Contains(j)),Row=row,Group=line.Singer,Start=start+a*(end-start),End=start+b*(end-start),
                    Role=line.Singer==2||line.Singer==3?PartRole.Backing:PartRole.Me,Estimate=(!timed||line.EstimatedMarks)&&n>1});
            }
            row++;
        }
        if(words.Count==0||words.Count>15000)throw new InvalidDataException("Open a project with timed lyrics and up to 15,000 words.");
        if(song.ParagraphTimes!=null){
            var breaks=new HashSet<double>(song.ParagraphTimes);
            for(int i=1;i<words.Count;i++)words[i].BreakBefore=breaks.Contains(Math.Round(words[i].Start,5));
        }
        return new Arrangement{Words=words.ToArray()};
    }
    internal int AddParagraphs(IEnumerable<int> starts){
        int count=0;
        foreach(int i in starts){
            if(i<=0||i>=Words.Length||Words[i].BreakBefore||Words[i].BreakEdited)continue;
            Words[i].BreakBefore=true;count++;
        }
        return count;
    }
    internal string[] Voices(){
        return Words.SelectMany(w=>SingerCredits.Names(w.Label())).Where(s=>!SingerCredits.Shared(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal void Credits(SingerCredits.Mapping map){
        for(int i=0;i<Words.Length;i++){
            if(map.Names[i]!=null)Words[i].Voice=map.Names[i];
            if(map.Sections[i]!=null)Words[i].Section=map.Sections[i];
        }
        var solo=Words.Where(w=>w.Voice!=null&&!SingerCredits.Shared(w.Voice)).ToArray();
        var names=solo.Select(w=>w.Voice).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        // Follow the user's examples. Otherwise start with the opening voice,
        // even when a guest performs more words in a fast verse.
        var preferred=solo.Where(w=>w.Manual&&w.Role==PartRole.Me).GroupBy(w=>w.Voice)
            .OrderByDescending(g=>g.Count()).Select(g=>g.Key).FirstOrDefault();
        if(preferred!=null)Lead=preferred;
        else if(!names.Contains(Lead,StringComparer.OrdinalIgnoreCase))Lead=names.FirstOrDefault();
        if(names.Length<2)return;
        for(int i=0;i<Words.Length;i++){
            var word=Words[i];
            if(word.Manual||word.Voice==null||word.Cast!=null||map.Names[i]==null)continue;
            if(SingerCredits.Shared(word.Voice)){
                // Keep a named duet singable by either lead in the two-role editor.
                if(SingerCredits.Names(word.Voice).Contains(Lead,StringComparer.OrdinalIgnoreCase)){
                    word.Role=PartRole.Me;word.Sound=false;word.Group=3;
                }
                continue;
            }
            word.Sound=false;
            word.Role=String.Equals(word.Voice,Lead,StringComparison.OrdinalIgnoreCase)?PartRole.Me:PartRole.Backing;
            word.Group=word.Role==PartRole.Me?1:2;
        }
    }
    internal int Swap(int left,int right){
        for(int i=left;i<=right;i++){
            var word=Words[i];
            word.Role=RoleFor(word.Role)==PartRole.Me?PartRole.Backing:PartRole.Me;
            word.Manual=true;
        }
        return right-left+1;
    }
    internal int Assign(int left,int right,PartRole role){
        for(int i=left;i<=right;i++){Words[i].Role=RoleFor(role);Words[i].Manual=true;}
        return right-left+1;
    }
    internal bool DeleteWords(int first,int last){
        if(first<0||last<first||last>=Words.Length||last-first+1==Words.Length)return false;
        // Leave the removed interval empty. Timings and source row IDs stay stable.
        if(last+1<Words.Length){
            var next=Words[last+1];
            if(first==0)next.BreakBefore=false;
            else if(!next.BreakBefore){
                for(int i=first;i<=last;i++)if(Words[i].BreakBefore){
                    next.BreakBefore=true;next.BreakEdited=true;break;
                }
            }
        }
        Words=Words.Take(first).Concat(Words.Skip(last+1)).ToArray();
        return true;
    }
    internal int Edit(int index,string text,double start,double end,double duration){
        if(String.IsNullOrWhiteSpace(text)||text.Length>180)throw new ArgumentException("Enter a word or a short phrase.");
        if(!(start>=0&&end>start+.01&&end<=duration+.00001)||
            index>0&&start<=Words[index-1].Start||index+1<Words.Length&&end>=Words[index+1].End)
            throw new ArgumentException("Keep this word between its neighbors, with its end after its start.");
        var target=Words[index];
        if(index>0&&(Words[index-1].End>start||Math.Abs(Words[index-1].End-target.Start)<.001))Words[index-1].End=start;
        if(index+1<Words.Length&&(Words[index+1].Start<end||Math.Abs(Words[index+1].Start-target.End)<.001))Words[index+1].Start=end;
        var tokens=Regex.Split(text.Trim(),@"\s+");
        var newWords=tokens.Select((t,i)=>{var w=target.Copy();w.TextEdited=true;w.Text=t;w.BreakBefore=i==0&&target.BreakBefore;w.BreakEdited=i==0&&target.BreakEdited;w.Start=start+(end-start)*i/tokens.Length;
            w.End=start+(end-start)*(i+1)/tokens.Length;w.Estimate=tokens.Length>1;return w;}).ToArray();
        Words=Words.Take(index).Concat(newWords).Concat(Words.Skip(index+1)).ToArray();return newWords.Length;
    }
    internal int At(double t){
        int lo=0,hi=Words.Length;
        while(lo<hi){int mid=(lo+hi)/2;if(Words[mid].End<=t)lo=mid+1;else hi=mid;}
        return Math.Min(lo,Words.Length-1);
    }
 }
 // Private corrections are keyed by the same project and transcript identity as the arrangement.
 internal static class LocalWordEdits {
    internal sealed class Entry {
        public double Start{get;set;}
        public string Before{get;set;}
        public string After{get;set;}
    }
    internal static Entry[] Read(string path){
        var file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"WordEdits",Path.GetFileName(path));
        try{
            if(File.Exists(file)&&new FileInfo(file).Length<262144)
                return Singlight.Studio.Json().Deserialize<Entry[]>(File.ReadAllText(file))??new Entry[0];
        }catch(Exception){ /* Optional notes must not block loading a song. */ }
        return new Entry[0];
    }
    internal static void Apply(Arrangement a,Entry[] notes){
        // Clear the bogus metadata label on older projects, leaving the singer role untouched.
        if(SingerCredits.Promo(a.Lead))a.Lead=null;
        foreach(var w in a.Words)if(SingerCredits.Promo(w.Voice))w.Voice=null;
        foreach(var e in notes){
            if(e==null||String.IsNullOrWhiteSpace(e.After)||!Regex.IsMatch(e.After,@"^[\p{L}\p{M}'’\-]{1,45}$"))continue;
            var w=a.Words.FirstOrDefault(t=>!t.TextEdited&&Math.Abs(t.Start-e.Start)<.00001&&t.Text==e.Before);
            if(w!=null){w.Text=e.After;w.TextEdited=true;}
        }
    }
 }
 public sealed class PartBook {
    public List<Arrangement> Versions=new List<Arrangement>();
    public int Current;
    public string BackingFile,LeadFile;
    public bool LookedUp;
    internal string FileName;
    internal bool LoadedFromDisk;
    internal Arrangement Active{get{return Versions[Current];}set{Versions[Current]=value;}}
    #if PREVIEW || PARTCHECK || VERIFYAUDIO
    internal static string Storage=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Arrangements");
#else
    internal static string Storage=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Singlight Studio","Arrangements");
#endif
    // A portable installation may have a persistent Arrangements directory
    // even when the user profile is read-only or temporary.
#if PREVIEW || PARTCHECK || VERIFYAUDIO
    internal static string Portable;
#else
    internal static string Portable=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Arrangements");
#endif
    internal string Alternate;
    static string Newest(string path,string other){
        string a=SafeFiles.SettingsInput(path);
        if(other==null)return a;
        string b=SafeFiles.SettingsInput(other);
        return File.Exists(b)&&(!File.Exists(a)||File.GetLastWriteTimeUtc(b)>File.GetLastWriteTimeUtc(a))?b:a;
    }
    internal static PartBook Read(Project song,string file){
        // The new key uses only the project and the original transcript.
        // Singer metadata, the order of JSON properties, and all editor changes
        // must leave a saved assignment reachable from both tabs.
        string projectPath=Path.GetFullPath(file).ToUpperInvariant();
        var rows=song.Lines.Count>0?song.Lines:song.TimingPreview??song.Draft;
        string path;
        using(var sha=SHA256.Create())
        using(var data=new MemoryStream())
        using(var writer=new BinaryWriter(data,Encoding.UTF8)){
            writer.Write(projectPath);writer.Write(song.Hash??"");
            if(rows!=null)foreach(var row in rows){
                if(row==null)continue;
                writer.Write(row.A);writer.Write(row.B);writer.Write(row.Text??"");
                writer.Write(row.Marks==null?0:row.Marks.Length);
                if(row.Marks!=null)foreach(double v in row.Marks)writer.Write(v);
                if(row.Releases!=null){writer.Write(row.Releases.Length);foreach(double v in row.Releases)writer.Write(v);}
            }
            writer.Flush();data.Position=0;
            path=Path.Combine(Storage,"live-"+BitConverter.ToString(sha.ComputeHash(data)).Replace("-","")+".json");
        }
        string alternate=null;
        if(!String.IsNullOrEmpty(Portable)){
            string local=Path.Combine(Portable,Path.GetFileName(path));
            if(!String.Equals(path,local,StringComparison.OrdinalIgnoreCase)){
                if(Directory.Exists(Portable)){alternate=path;path=local;}
                else alternate=local;
            }
        }
        string read=Newest(path,alternate);
        if(!File.Exists(read)){
            // Reconstruct the exact pre-word-calibration JSON for legacy file names.
            string original=projectPath+"\n"+song.Hash+"\n"+Singlight.Studio.Json().Serialize(song.Lines.Count>0?song.Lines:song.Draft).Replace("\"EstimatedMarks\":false,","").Replace("\"Releases\":null,","").Replace("\"UncertainWords\":null,","");
            using(var sha=SHA256.Create())read=Path.Combine(Storage,BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(original))).Replace("-","")+".json");
        }
        PartBook book;
        if(File.Exists(read)){
            book=Singlight.Studio.Json().Deserialize<PartBook>(File.ReadAllText(read));
            if(book==null||book.Versions==null||book.Current<0||book.Current>=book.Versions.Count||
               book.Versions.Any(v=>v==null||v.Words==null||v.Words.Length==0||v.Words.Any(w=>w==null||w.Start<0||w.End<=w.Start||w.End>song.Duration+.001||(uint)w.Role>4)))
                throw new InvalidDataException("Could not read this arrangement. Your project is unchanged.");
            book.LoadedFromDisk=true;
        }else{
            book=new PartBook();book.Versions.Add(Arrangement.Create(song));
            string lrc=song.PathFor("Lyrics.lrc");
            var sheets=SingerCredits.Cached(song);
            if(File.Exists(lrc)&&new FileInfo(lrc).Length<200000)sheets.Add(File.ReadAllText(lrc));
            sheets.Add(String.Join("\n",song.Lines.Select(l=>l.Text)));
            var text=book.Active.Words.Select(w=>w.Text).ToArray();
            if(song.ParagraphTimes==null)
                book.Active.AddParagraphs(SingerCredits.Paragraphs(text,sheets,System.Threading.CancellationToken.None));
            if(song.LeadLyricsOnly)book.LookedUp=true;
            else{
                var map=SingerCredits.Best(text,sheets);
                if(map!=null)book.Active.Credits(map);
                ReplyWords.Suggest(book.Active);
            }
        }
        var edits=LocalWordEdits.Read(path);
        foreach(var version in book.Versions){
            LocalWordEdits.Apply(version,edits);
            version.Words[0].BreakBefore=false;
            foreach(var w in version.Words)w.Role=Arrangement.RoleFor(w.Role);
        }
        book.FileName=path;book.Alternate=alternate;return book;
    }
    internal void Save(){
        string data=Singlight.Studio.Json().Serialize(this);
        // Atomic draft/rename with .next recovery. Do not run the export
        // retry loop on the WPF dispatcher for every singer assignment.
        try{WriteSnapshot(FileName,data);}
        catch(Exception e){
            if(Alternate==null||!(e is IOException||e is UnauthorizedAccessException||e is System.ComponentModel.Win32Exception))throw;
            WriteSnapshot(Alternate,data);
            var prior=FileName;FileName=Alternate;Alternate=prior;
        }
    }
    static void WriteSnapshot(string path,string data){
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        SafeFiles.WriteSettings(path,data,true);
    }
 }
}
