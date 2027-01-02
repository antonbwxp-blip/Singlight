using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace VoiceRoom {
 // Raw 48 kHz mono float WAVs are immutable. Edits replace only the small
 // index file, so undo never rewrites (or loses precision in) a recording.
 internal static class ProjectTakes {
    internal sealed class Edit {
        public int Start,End;
        public double Gain;
    }
    internal sealed class Index {
        public string CustomName;
        public int Version,Number,CleanedFrom,BoostedFrom,Key,Start,Latency,Correction,Length,From,To;
        public bool Recorded,Crop,Stitched,PunchClip;
        public Edit[] Edits;
    }
    static string Prefix(string file){
        return "Take-"+(file.StartsWith("live:")?"Live-":"Track-")+
            Path.GetFileNameWithoutExtension(file.Substring(file.IndexOf(':')+1))+"-";
    }
    static void Plain(string path,bool dir){
        var attr=File.GetAttributes(path);
        if((attr&FileAttributes.ReparsePoint)!=0||((attr&FileAttributes.Directory)!=0)!=dir)
            throw new IOException("Unexpected link in the project take folder.");
    }
    static void CheckFolder(string dir){
        Plain(Path.GetDirectoryName(dir),true);Plain(dir,true);
    }
    static byte[] Header(int samples){
        using(var s=new MemoryStream())using(var w=new BinaryWriter(s)){
            w.Write(0x46464952);w.Write(36+samples*4);w.Write(0x45564157);
            w.Write(0x20746d66);w.Write(16);w.Write((short)3);w.Write((short)1);
            w.Write(Audio.Rate);w.Write(Audio.Rate*4);w.Write((short)4);w.Write((short)32);
            w.Write(0x61746164);w.Write(samples*4);return s.ToArray();
        }
    }
    static void CheckAudio(Stream s,int length){
        if(s.Length!=44L+4L*length||!new BinaryReader(s).ReadBytes(44).SequenceEqual(Header(length)))
            throw new InvalidDataException("The stored take is missing samples or has changed.");
    }
    internal static float[] Read(KeptVocal take,int start,int count){
        CheckFolder(Path.GetDirectoryName(take.Stored));
        string path=take.Stored+".wav";Plain(path,false);
        using(var s=File.OpenRead(path)){
            CheckAudio(s,take.StoredLength);
            s.Position=44L+4L*start;
            var samples=new float[count];var buf=new byte[65536];
            for(int pos=0;pos<count*4;){
                int n=s.Read(buf,0,Math.Min(buf.Length,count*4-pos));
                if(n==0)throw new EndOfStreamException();
                Buffer.BlockCopy(buf,0,samples,pos,n);pos+=n;
            }
            for(int i=0;i<count;i++)if(!(Math.Abs(samples[i])<=32))throw new InvalidDataException("Invalid audio in saved take.");
            return samples;
        }
    }
    static string Describe(KeptVocal take){
        return Singlight.Studio.Json().Serialize(new Index{Version=1,CustomName=take.CustomName,Number=take.Number,CleanedFrom=take.CleanedFrom,BoostedFrom=take.BoostedFrom,Key=take.Key,
            Stitched=take.Stitched,PunchClip=take.PunchClip,Recorded=take.Recorded,Start=take.Start,Latency=take.Latency,Correction=take.Correction,
            Length=take.Length,From=take.From,To=take.To,Crop=take.Crop,
            Edits=take.Repairs.Select(e=>new Edit{Start=e.Start,End=e.End,Gain=e.Gain}).ToArray()});
    }
    internal static void SaveNew(string dir,KeptVocal take){
        if(take.Stored!=null)return;
        Plain(Path.GetDirectoryName(dir),true);
        Directory.CreateDirectory(dir);CheckFolder(dir);
        string root=Path.Combine(dir,Prefix(take.File)+Guid.NewGuid().ToString("N"));
        string wav=root+".wav",index=root+".json";
        string text=Describe(take);
        string tmp=wav+".tmp";
        try{
            using(var s=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                var head=Header(take.Length);s.Write(head,0,head.Length);
                var buf=new byte[65536];
                for(int offset=0;offset<take.Length*4;){
                    int n=Math.Min(buf.Length,take.Length*4-offset);
                    Buffer.BlockCopy(take.Raw,offset,buf,0,n);s.Write(buf,0,n);offset+=n;
                }
                s.Flush(true);
            }
            File.Move(tmp,wav);
        }finally{Singlight.SafeFiles.Discard(tmp);}
        // Publish the index only when the entire audio file is durable.
        WriteIndex(index,text,false);
        take.StoredLength=take.Length;take.Stored=root;take.Snapshot=text;
    }
    static void WriteIndex(string path,string text,bool replace){
        var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(tmp,text,new System.Text.UTF8Encoding(false));
            if(replace)File.Replace(tmp,path,null);else File.Move(tmp,path);
        }finally{Singlight.SafeFiles.Discard(tmp);}
    }
    static string ReadIndex(string path){
        Plain(path,false);
        if(new FileInfo(path).Length>2000000)throw new InvalidDataException("Take index too large.");
        return File.ReadAllText(path);
    }
    internal static void Update(KeptVocal take){
        string text=Describe(take);
        if(text==take.Snapshot)return;
        if(text.Length>2000000||take.Repairs.Count>10000||
           take.Repairs.Sum(e=>(long)e.End-e.Start)>10L*take.Length+4800000)
            throw new IOException("There are too many edits to store on this take.");
        CheckFolder(Path.GetDirectoryName(take.Stored));
        string file=take.Stored+".json";
        if(ReadIndex(file)!=take.Snapshot)throw new IOException("This take changed in another window.");
        WriteIndex(file,text,true);take.Snapshot=text;
    }
    internal static void Remove(KeptVocal take){
        if(take.Stored==null)return;
        CheckFolder(Path.GetDirectoryName(take.Stored));
        string file=take.Stored+".json",wav=take.Stored+".wav";
        if(ReadIndex(file)!=take.Snapshot)throw new IOException("This take changed in another window.");
        Plain(wav,false);
        using(var s=File.OpenRead(wav))CheckAudio(s,take.StoredLength);
        File.Delete(wav);File.Delete(file);
    }
    internal static List<KeptVocal> Find(string dir,string file,out int skipped){
        var found=new List<KeptVocal>();skipped=0;
        if(!Directory.Exists(dir))return found;
        CheckFolder(dir);
        var prefix=Prefix(file);
        foreach(string path in Directory.EnumerateFiles(dir,prefix+"*.json")){
            string stem=Path.GetFileNameWithoutExtension(path);Guid id;
            if(!stem.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)||!Guid.TryParseExact(stem.Substring(prefix.Length),"N",out id))continue;
            try{
                string text=ReadIndex(path),root=Path.Combine(dir,stem);
                var x=Singlight.Studio.Json().Deserialize<Index>(text);
                if(x==null||x.Version!=1||x.Length<8000||x.Length>Audio.Rate*Audio.MaxSeconds||
                   x.Number<1||x.Number>1000000||x.Key!=SongKey.Clamp(x.Key)||x.Start<0||x.Start>7200*Audio.Rate||
                   Math.Abs((long)x.Latency)>10*Audio.Rate||Math.Abs((long)x.Correction)>10*Audio.Rate||
                   !(x.From==-1&&x.To==-1||x.From>=0&&x.To>x.From&&x.To<=x.Length)||
                   x.Edits==null||x.Edits.Length>10000||x.Edits.Sum(e=>(long)e.End-e.Start)>10L*x.Length+4800000)
                    throw new InvalidDataException();
                Plain(root+".wav",false);
                using(var s=File.OpenRead(root+".wav"))CheckAudio(s,x.Length);
                var take=new KeptVocal{File=file,Stored=root,Snapshot=text,StoredLength=x.Length,
                    Start=x.Start,Latency=x.Latency,Correction=x.Correction,Number=x.Number,CustomName=x.CustomName,CleanedFrom=x.CleanedFrom,BoostedFrom=x.BoostedFrom,Key=x.Key,
                    From=x.From,To=x.To,Crop=x.Crop,Stitched=x.Stitched,PunchClip=x.PunchClip,Recorded=x.Recorded};
                foreach(var e in x.Edits){
                    if(e.Start<0||e.End<=e.Start||e.End>x.Length||!(e.Gain>=0&&e.Gain<=1))throw new InvalidDataException();
                    take.Repairs.Add(new VocalEdit(e.Start,e.End,e.Gain));
                }
                found.Add(take);
            }catch(Exception ex){if(ex is OutOfMemoryException)throw;skipped++;}
        }
        return found.OrderBy(t=>t.Number).ToList();
    }
 }
}

