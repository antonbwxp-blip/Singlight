using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Singlight {
 internal sealed class SongHit {
    public string Title{get;set;}
    public string Artist{get;set;}
    public string Id{get;set;}
    public int Seconds{get;set;}
    public string ProjectFile{get;set;}
    public string Length{get{return Seconds/60+":"+(Seconds%60).ToString("00");}}
    public string Detail{get{return ProjectFile!=null?"My projects":"YouTube";}}
    public string Url{get{return "https://www.youtube.com/watch?v="+Id;}}
    public override string ToString(){return Title+"   /   "+Artist;}
 }
 internal static class SongSearch {
    internal static string Key(string s){
        return Regex.Replace((s??"").ToLowerInvariant(),@"[^\p{L}\p{N}]+"," ").Trim();
    }
    internal static bool Allowed(string s){
        return s.Length>=2&&s.Length<=140&&Regex.IsMatch(s,@"[\p{L}\p{N}]")&&
            !Regex.IsMatch(s,@"(?i)://|[\\/@]|^www\.|^spotify:|\b[\w-]+\.(com|net|org|be|io|mp3|wav|singlight)\b|[\x00-\x1f]");
    }
    static object Field(object value,string key){
        var d=value as Dictionary<string,object>;object x;
        return d!=null&&d.TryGetValue(key,out x)?x:null;
    }
    static string Read(object item){
        if(item is string)return (string)item;
        var parts=Field(item,"runs") as object[];
        return parts==null?(Field(item,"simpleText") as string??""):String.Concat(parts.Select(x=>Field(x,"text") as string));
    }
    static SongHit Parse(object row,bool flat){
        string id=Read(Field(row,flat?"id":"videoId"));
        string title=Read(Field(row,"title")),artist=Read(Field(row,flat?"channel":"ownerText"));
        if(artist=="")artist=Read(Field(row,flat?"uploader":"longBylineText"));
        if(!Regex.IsMatch(id,"^[A-Za-z0-9_-]{11}$")||title.Trim()==""||title.Length>240||artist.Length>160)return null;
        double seconds;
        if(flat){
            if(!Double.TryParse(Convert.ToString(Field(row,"duration"),CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out seconds))return null;
        }else{
            string t=Read(Field(row,"lengthText"));
            if(!Regex.IsMatch(t,@"^\d{1,3}(:\d\d){1,2}$"))return null;
            seconds=Studio.Parse(t);
        }
        if(!(seconds>=20&&seconds<=7200))return null;
        return new SongHit{Id=id,Artist=artist.Trim(),Title=title.Trim(),Seconds=(int)Math.Round(seconds)};
    }
    internal static SongHit[] ParseResults(string html,bool flat){
        var hits=new List<SongHit>();var json=Studio.Json();
        Action<string> add=s=>{
            try{
                var hit=Parse(json.DeserializeObject(s),flat);
                if(hit!=null&&!hits.Any(h=>h.Id==hit.Id))hits.Add(hit);
            }catch(ArgumentException){}catch(InvalidOperationException){}catch(FormatException){}
        };
        if(flat){
            foreach(string row in html.Split('\n').Take(20))if(row.Trim().StartsWith("{"))add(row);
        }else{
            // Parse just the visible video cards. No page script is executed.
            foreach(Match match in Regex.Matches(html,"\"videoRenderer\"\\s*:\\s*\\{").Cast<Match>().Take(24)){
                int start=match.Index+match.Length-1,depth=0;bool quoted=false;
                for(int i=start;i<html.Length&&i-start<140000;i++){
                    char c=html[i];
                    if(quoted&&c=='\\'){i++;continue;}
                    if(c=='"')quoted=!quoted;
                    if(quoted)continue;
                    if(c=='{')depth++;
                    if(c=='}'&&--depth==0){add(html.Substring(start,i-start+1));break;}
                }
            }
        }
        return hits.ToArray();
    }
    internal static SongHit[] Online(string query,CancellationToken token){
        if(!Allowed(query))return new SongHit[0];
        try{
            ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            var r=(HttpWebRequest)WebRequest.Create("https://www.youtube.com/results?search_query="+Uri.EscapeDataString(query));
            r.UserAgent="Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0.0.0 Safari/537.36";
            r.Timeout=3500;r.ReadWriteTimeout=3500;r.AllowAutoRedirect=false;
            r.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
            using(token.Register(r.Abort))
            using(var response=r.GetResponse())
            using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8)){
                var buf=new char[8192];var data=new StringBuilder();int n;
                while(data.Length<4000000&&(n=reader.Read(buf,0,buf.Length))>0){
                    token.ThrowIfCancellationRequested();data.Append(buf,0,n);
                }
                var found=ParseResults(data.ToString(),false);
                if(found.Length>0)return found;
            }
        }catch(WebException){}catch(IOException){}
        token.ThrowIfCancellationRequested();
        // If the search page changed, fall back to the already enabled importer.
        if(!YouTube.Configured)return new SongHit[0];
        var job=new Studio{Work=Studio.Temp(),Cancel=token};
        try{
            string tool=job.W("yt-dlp.exe");
            SafeFiles.Copy(Path.Combine(YouTube.Cache,"yt-dlp.exe"),tool,token);
            if(!YouTube.Matches(tool,YouTube.ExtractorHash))return new SongHit[0];
            string log=job.Run(tool,"--ignore-config --no-plugin-dirs --no-remote-components --no-js-runtimes --no-cache-dir --flat-playlist --skip-download --socket-timeout 4 --retries 0 --encoding utf-8 --print \"%(.{id,title,uploader,channel,duration})j\" -- "+Studio.Q("ytsearch12:"+query));
            return ParseResults(log,true);
        }finally{Studio.Cleanup(job.Work);}
    }
 }
}
namespace VoiceRoom {
 using Singlight;
 internal sealed partial class KaraokePane {
    CancellationTokenSource suggest;
    readonly Dictionary<string,SongHit[]> searches=new Dictionary<string,SongHit[]>(StringComparer.OrdinalIgnoreCase);
    internal Func<string,CancellationToken,SongHit[]> LookupSongs=SongSearch.Online;
    ListBox Suggestions{get{return Get<ListBox>("SongSuggestions");}}
    void DismissSearch(){
        var c=suggest;suggest=null;if(c!=null)c.Cancel();
        Get<Border>("SearchMenu").Visibility=Visibility.Collapsed;
        Suggestions.ItemsSource=null;
    }
    bool Searching{get{return SongSearch.Allowed(address.Text.Trim());}}
    void DisplayHits(SongHit[] list){
        Suggestions.ItemsSource=list;Suggestions.SelectedIndex=list.Length>0?0:-1;
        Get<Border>("SearchMenu").Visibility=list.Length==0?Visibility.Collapsed:Visibility.Visible;
        if(list.Length>0)Suggestions.ScrollIntoView(list[0]);
    }
    void InitSearch(){
        address.TextChanged+=delegate{UpdateLink();SuggestSongs();};
        address.GotKeyboardFocus+=delegate{if(Searching)SuggestSongs();};
        address.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape){DismissSearch();e.Handled=true;return;}
            if((e.Key==Key.Down||e.Key==Key.Up)&&Suggestions.Items.Count>0){
                int i=Math.Max(0,Math.Min(Suggestions.Items.Count-1,Suggestions.SelectedIndex+(e.Key==Key.Down?1:-1)));
                Suggestions.SelectedIndex=i;Suggestions.ScrollIntoView(Suggestions.SelectedItem);e.Handled=true;return;
            }
            if(e.Key==Key.Enter&&!e.IsRepeat){e.Handled=true;SubmitSearch();}
        };
        Suggestions.PreviewMouseLeftButtonDown+=(s,e)=>{
            var row=ItemsControl.ContainerFromElement(Suggestions,e.OriginalSource as DependencyObject) as ListBoxItem;
            if(row==null)return;
            e.Handled=true;Suggestions.SelectedItem=row.Content;SubmitSearch();
        };
        owner.PreviewMouseDown+=(s,e)=>{
            if(!Get<Border>("SearchMenu").IsMouseOver&&!address.IsMouseOver&&!Btn("Fetch").IsMouseOver)DismissSearch();
        };
        owner.Deactivated+=delegate{DismissSearch();};
        View.IsVisibleChanged+=delegate{if(!View.IsVisible)DismissSearch();};
        address.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Tab)DismissSearch();};
    }
    void SubmitSearch(){
        if(active!=null||Busy||disposed)return;
        var link=TrackLink.Parse(address.Text);
        if(link!=null){Begin(link,true);return;}
        var hit=Suggestions.SelectedItem as SongHit;
        if(hit==null){if(Searching){address.Focus();SuggestSongs();}return;}
        DismissSearch();
        if(hit.ProjectFile!=null){address.Clear();Open(hit.ProjectFile);}
        else Begin(TrackLink.Parse(hit.Url),true);
    }
    async void SuggestSongs(){
        DismissSearch();
        if(!Searching||disposed||Busy||active!=null||!View.IsVisible)return;
        string q=address.Text.Trim();var key=SongSearch.Key(q);
        if(key.Length<2)return;
        var local=(Preferences.Data.RecentVideos??new string[0]).Where(f=>!String.IsNullOrEmpty(f)&&f.EndsWith(".singlight",StringComparison.OrdinalIgnoreCase))
            .Where(f=>key.Split(' ').All(k=>SongSearch.Key(Path.GetFileName(Path.GetDirectoryName(f))).Contains(k)))
            .Take(3).ToArray();
        var c=suggest=new CancellationTokenSource();c.CancelAfter(10500);
        try{
            SongHit[] result;bool cached=searches.TryGetValue(q,out result);
            if(!cached)LinkNote("Looking for songs on YouTube…");
            var recent=await Task.Run(()=>local.Select(f=>{
                try{
                    var p=Project.Open(f);
                    return new SongHit{Title=p.Title,Artist=p.Artist,ProjectFile=f,Seconds=(int)p.Duration};
                }catch{return null;}
            }).Where(h=>h!=null).ToArray());
            if(suggest!=c||disposed)return;
            if(!cached){
                if(recent.Length>0)DisplayHits(recent);
                await Task.Delay(245,c.Token);
                result=await Task.Run(()=>LookupSongs(q,c.Token),c.Token);
                if(suggest!=c||disposed)return;
                if(result.Length>0){
                    if(searches.Count>=32)searches.Clear();
                    searches[q]=result;
                }
            }
            if(suggest!=c||disposed)return;
            var list=recent.Concat(result).Take(7).ToArray();
            var selected=Suggestions.SelectedItem as SongHit;
            DisplayHits(list);
            if(selected!=null&&list.Contains(selected))Suggestions.SelectedItem=selected;
            LinkNote(list.Length==0?"No results. Try the artist and song title, or paste a link.":"Select a song or use ↑ ↓ and Enter. Only import audio you have permission to use.");
        }catch(Exception){if(suggest==c&&!disposed)LinkNote("Online search unavailable. Choose a project, paste a link or open an MP3 or WAV.");}
        finally{if(suggest==c)suggest=null;c.Dispose();}
    }
 }
}

namespace Singlight {
 internal static partial class YouTube {
    internal static bool SameTitle(SongHit hit,SongName original,double length){
        if(Math.Abs(hit.Seconds-length)>2)return false;
        string artist=SongSearch.Key(original.Artist),title=SongSearch.Key(original.Title);
        if(artist==""||title==""||artist=="unknown artist")return false;
        string channel=SongSearch.Key(Regex.Replace(hit.Artist,@"(?i)\s*(?:- Topic|VEVO)$",""));
        if(channel!=artist&&channel.Replace(" ","")!=artist.Replace(" ",""))return false;
        string name=SongSearch.Key(Regex.Replace(CleanTitle(hit.Title),@"(?i)\s*[\[(](?:official (?:music )?(?:audio|video)|official visuali[sz]er)[\])]\s*$",""));
        return name==title||name==artist+" "+title;
    }
    static double SourceRate(Metadata m){
        return m.abr??(m.vcodec=="none"?m.tbr:null)??0;
    }
    static double UpgradeRate(double original){return Math.Max(original+20,original*1.15);}
    internal static bool Upgrade(double original,Metadata m){
        return original>0&&SourceRate(m)>=UpgradeRate(original)&&
            (m.asr??0)>=44100&&(m.audio_channels??0)>=2;
    }
    // Compare three separated windows at one consistent delay. Matching titles
    // alone are insufficient for covers, clean edits and live performances.
    internal static bool SameAudio(Studio job,string first,string second,double length){
        if(length<24||length>1200)return false;
        var a=new short[3][];var b=new short[3][];
        for(int i=0;i<3;i++){
            double at=length*(.17+.30*i);
            a[i]=Clip(job,first,at);b[i]=Clip(job,second,at);
            if(a[i].Length<7900||b[i].Length<7900)return false;
        }
        int best=0;double high=0;
        for(int lag=-480;lag<=480;lag++){
            double v=Similarity(a[1],b[1],lag,5);
            if(v>high){high=v;best=lag;}
        }
        if(high<.8)return false;
        for(int i=0;i<3;i++)if(Similarity(a[i],b[i],best,1)<.8)return false;
        return true;
    }
    static double Similarity(short[] a,short[] b,int lag,int step){
        double aa=0,bb=0,ab=0;
        for(int i=500;i<7400;i+=step){
            double x=a[i],y=b[i+lag];aa+=x*x;bb+=y*y;ab+=x*y;
        }
        return Math.Min(aa,bb)<6900.0/step*1600?0:ab/Math.Sqrt(aa*bb);
    }
    static short[] Clip(Studio job,string path,double start){
        job.FF("-protocol_whitelist file,pipe -ss "+Studio.F(start)+" -i "+Studio.Q(path)+" -map 0:a:0 -t 2 -ar 4000 -ac 1 -f s16le match.pcm");
        var data=File.ReadAllBytes(job.W("match.pcm"));var clip=new short[data.Length/2];
        Buffer.BlockCopy(data,0,clip,0,clip.Length*2);return clip;
    }
    internal static string CompareImport(string path,TrackLink link,Metadata source,CancellationToken cancel,Action<string> note){
        if(!Configured)return path;
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
            limit.CancelAfter(22000);
            var job=new Studio{Cancel=limit.Token};
            try{
                job.Work=Studio.Temp();
                var song=SongName.Read(path);
                if(String.IsNullOrWhiteSpace(song.Artist)||String.IsNullOrWhiteSpace(song.Title))return path;
                string log=job.Run("ffmpeg.exe","-hide_banner -nostdin -protocol_whitelist file,pipe -i "+Studio.Q(path)+" -t 0.1 -map 0:a:0 -f null -");
                var time=Regex.Match(log,@"Duration:\s*(\d+:\d+:\d+[.]\d+)");
                if(!time.Success)return path;
                double duration=Studio.Parse(time.Groups[1].Value);
                double rate=source==null?new FileInfo(path).Length*.008/Math.Max(1,duration):SourceRate(source);
                if(rate<=0||rate>=192||duration<24||duration>1200)return path;
                note("Checking matching audio sources…");
                string query=song.Artist+" "+song.Title+" official audio";
                var results=SongSearch.Online(query,job.Cancel).Where(h=>h.Url!=link.Source&&SameTitle(h,song,duration))
                    .OrderByDescending(h=>h.Artist.EndsWith(" - Topic",StringComparison.OrdinalIgnoreCase))
                    .ThenBy(h=>Math.Abs(h.Seconds-duration)).Take(2).ToArray();
                if(results.Length==0)return path;
                Prepare(job.Work,job.Cancel,delegate{});
                string best=null;double bestRate=rate;
                foreach(var hit in results){
                    job.Cancel.ThrowIfCancellationRequested();
                    var alt=TrackLink.Parse(hit.Url);
                    if(alt==null)continue;
                    var test=new Studio{Work=Studio.Temp(),Cancel=job.Cancel};
                    try{
                        var args=Arguments(alt,job.W("deno.exe"),Math.Max(bestRate,UpgradeRate(rate)));
                        test.Run(job.W("yt-dlp.exe"),args);
                        var info=new FileInfo(test.W("video.json"));
                        if(!info.Exists||info.Length>100000)continue;
                        var m=Studio.Json().Deserialize<Metadata>(File.ReadAllText(info.FullName).Trim());
                        if(m==null||m.id!=hit.Id||!m.duration.HasValue||Math.Abs(m.duration.Value-duration)>1.5||
                            !Upgrade(rate,m)||SourceRate(m)<=bestRate)continue;
                        string candidate=ConvertVideo(test,alt,test.Work);
                        if(!SameAudio(test,path,candidate,duration))continue;
                        var found=job.W(hit.Id+".mp3");SafeFiles.Copy(candidate,found,job.Cancel);
                        best=found;bestRate=SourceRate(m);
                        if(bestRate>=192)break;
                    }catch(Exception){job.Cancel.ThrowIfCancellationRequested();}
                    finally{Studio.Cleanup(test.Work);}
                }
                if(best==null)return path;
                cancel.ThrowIfCancellationRequested();
                string dest=source==null?Path.Combine(Downloads.Imports(),SongName.Stem(song.Artist,song.Title)+" (HQ "+Guid.NewGuid().ToString("N").Substring(0,6)+").mp3"):Path.Combine(Path.GetDirectoryName(path),"higher.mp3");
                File.Copy(best,dest,false);
                return dest;
            }catch(Exception){cancel.ThrowIfCancellationRequested();return path;}
            finally{if(job.Work!=null)Studio.Cleanup(job.Work);}
        }
    }
 }
}
