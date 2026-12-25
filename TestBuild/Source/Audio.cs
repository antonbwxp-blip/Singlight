using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using P=System.IntPtr;

namespace VoiceRoom {
 internal static class Audio {
    public const int Rate=48000,MaxSeconds=1200;
    internal static string Ffmpeg=Singlight.Studio.Engine("ffmpeg.exe");
    public static float[] Decode(string input,bool stereo,bool timestamps=false,double from=0,int sampleSeconds=0,int shift=0,bool leadIn=false){
        return DecodeCore(input,stereo,timestamps,from,sampleSeconds,shift,leadIn,false);
    }
    static float[] DecodeCore(string input,bool stereo,bool timestamps,double from,int sampleSeconds,int shift,bool leadIn,bool legacy){
        if(!File.Exists(Ffmpeg))throw new Exception("Extract the whole ZIP including the engine folder.");
        string filter=timestamps?"aresample=48000:async=1:first_pts=0,":"";
        if(shift!=0){
            if(leadIn)filter+="atrim=start=3,asetpts=PTS-STARTPTS,";
            filter+=SongKey.Filter(shift,legacy);
            if(leadIn)filter+="adelay=3000:all=1,";
        }
        string args="-hide_banner -loglevel error -nostdin -y -protocol_whitelist file,pipe -i \""+input+"\" -map 0:a:0 -vn -ar 48000 "+(from>0?"-ss "+Singlight.Studio.F(from):"")+" -t "+(sampleSeconds>0?sampleSeconds:1201)+" -ac "+(stereo?"2":"1")+
            (filter.Length==0?"":" -af "+filter.TrimEnd(','))+
            " -c:a pcm_s16le -f s16le pipe:1";
        var start=new ProcessStartInfo(Ffmpeg,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
        using(var p=Process.Start(start))using(var pcm=new MemoryStream()){
            var errors=p.StandardError.ReadToEndAsync();
            p.StandardOutput.BaseStream.CopyTo(pcm);p.WaitForExit();
            if(p.ExitCode!=0||pcm.Length==0){
                string error=errors.Result;
                // Some installations use a custom FFmpeg without Rubber Band.
                if(shift!=0&&!legacy&&(error.IndexOf("No such filter",StringComparison.OrdinalIgnoreCase)>=0||
                    error.IndexOf("Option not found",StringComparison.OrdinalIgnoreCase)>=0))
                    return DecodeCore(input,stereo,timestamps,from,sampleSeconds,shift,leadIn,true);
                throw new Exception("Could not open audio. "+error.Substring(0,Math.Min(240,error.Length)));
            }
            if(pcm.Length/2>Rate*MaxSeconds*(stereo?2:1))throw new Exception("Choose a recording up to 20 minutes long.");
            return Unpack(pcm,Rate);
        }
    }
    public static float[] Unpack(MemoryStream pcm,int rate){
        int n=(int)pcm.Length/2;
        var a=pcm.GetBuffer();var v=new float[n];
        for(int i=0;i<n;i++)v[i]=(short)(a[2*i]|a[2*i+1]<<8)/32768f;
        if(rate==Rate||n==0)return v;
        // Some mono devices provide only 44.1 kHz. Interpolate to the studio rate.
        var output=new float[(int)Math.Round(n*(double)Rate/rate)];
        for(int i=0;i<output.Length;i++){
            double t=i*(double)rate/Rate;int j=Math.Min(n-1,(int)t);double u=t-j;
            double p=v[Math.Max(0,j-1)],q=v[j],r=v[Math.Min(n-1,j+1)],s=v[Math.Min(n-1,j+2)];
            output[i]=(float)(q+.5*u*(r-p+u*(2*p-5*q+4*r-s+u*(3*(q-r)+s-p))));
        }
        return output;
    }
    public static int Pack(float[] v,int start,byte[] b,float volume=1f,int limit=int.MaxValue){
        int n=Math.Min(limit,Math.Min(v.Length-start,b.Length/2));
        for(int j=0;j<n;j++){int x=(int)Math.Round(Math.Min(1,Math.Max(-1,v[start+j]*volume))*32767);b[j*2]=(byte)x;b[j*2+1]=(byte)(x>>8);}
        return n*2;
    }
    static void WritePcm(Stream output,float[] v){
        var b=new byte[65536];
        for(int i=0;i<v.Length;){int bytes=Pack(v,i,b);output.Write(b,0,bytes);i+=bytes/2;}
    }
    internal static readonly int[] Mp3Rates={320,256,192,128};
    internal static int Mp3Rate(int kbps){return Array.IndexOf(Mp3Rates,kbps)>=0?kbps:256;}
    internal static string Mp3Codec(int kbps){return "-c:a libmp3lame -b:a "+Mp3Rate(kbps)+"k";}
    public static RecordingLevel.Reading SaveSelected(string target,float[] v,int channels,bool level=false,Action<int> progress=null,int kbps=256){
        RecordingLevel.Reading reading=null;
        string ext=Path.GetExtension(target).ToLowerInvariant();
        if(ext!=".mp3"&&ext!=".wav")throw new Exception("Choose a .wav or .mp3 filename.");
        string temp=Path.Combine(Path.GetDirectoryName(target),"VoiceRoom-"+Guid.NewGuid().ToString("N")+ext);
        try{
            if(level)reading=RecordingLevel.Export(temp,v,channels,progress,kbps);
            else if(ext==".wav")Save(temp,v,channels);
            else{
                var info=new ProcessStartInfo(Ffmpeg,"-loglevel error -nostdin -f s16le -ar 48000 -ac "+channels+" -i pipe:0 "+Mp3Codec(kbps)+" \""+temp+"\""){
                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true};
                using(var p=Process.Start(info)){
                    var errors=p.StandardError.ReadToEndAsync();
                    try{using(var stream=p.StandardInput.BaseStream)WritePcm(stream,v);}
                    finally{p.WaitForExit();}
                    if(p.ExitCode!=0||!File.Exists(temp)||new FileInfo(temp).Length==0)throw new Exception("Cannot save MP3. "+errors.Result);
                }
            }
            if(File.Exists(target))File.Replace(temp,target,null);else File.Move(temp,target);
            return reading;
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static void Header(Stream f,int channels,int rate,int bytes){
        f.Position=0;var w=new BinaryWriter(f,Encoding.ASCII,true);
        w.Write(0x46464952);w.Write(bytes+36);w.Write(0x45564157);w.Write(0x20746d66);w.Write(16);
        w.Write((short)1);w.Write((short)channels);w.Write(rate);w.Write(rate*channels*2);
        w.Write((short)(channels*2));w.Write((short)16);w.Write(0x61746164);w.Write(bytes);w.Flush();f.Position=f.Length;
    }
    public static void Save(string name,float[] v,int channels){
        using(var f=new FileStream(name,FileMode.Create,FileAccess.Write,FileShare.Read)){
            Header(f,channels,Rate,v.Length*2);
            WritePcm(f,v);
        }
    }
    public static float[] ReadWave(string path){
        using(var f=File.OpenRead(path)){
            f.Position=44;var v=new float[(f.Length-44)/2];byte[] b=new byte[65536];
            int n,o=0;while((n=f.Read(b,0,b.Length))>0)for(int j=0;j<n;j+=2)v[o++]=(short)(b[j]|b[j+1]<<8)/32768f;
            return v;
        }
    }
 }
 // Pinned native wave buffers stay valid until unprepared. No callback enters the CLR from WinMM.
 internal sealed class Device:IDisposable {
    [StructLayout(LayoutKind.Sequential,Pack=2)] struct Format {
        public ushort tag,channels;public uint rate,bytes;public ushort align,bits,size;
        public Format(int n,int r){tag=1;channels=(ushort)n;rate=(uint)r;align=(ushort)(n*2);bytes=rate*align;bits=16;size=0;}
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Caps {
        public ushort mid,pid;public uint ver;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string name;
        public uint formats;public ushort channels,unused;
    }
    [StructLayout(LayoutKind.Sequential)] struct Header {
        public P data;public uint length,recorded;public P user;public uint flags,loops;public P next,reserved;
    }
    const string lib="winmm.dll";
    [DllImport(lib)] static extern uint waveInGetNumDevs();
    [DllImport(lib,CharSet=CharSet.Unicode)] static extern int waveInGetDevCapsW(P id,out Caps cap,int size);
    [DllImport(lib)] static extern int waveInOpen(out P h,int id,ref Format f,P cb,P instance,int flags);
    [DllImport(lib)] static extern int waveInPrepareHeader(P h,P a,int len);
    [DllImport(lib)] static extern int waveInUnprepareHeader(P h,P a,int len);
    [DllImport(lib)] static extern int waveInAddBuffer(P h,P a,int len);
    [DllImport(lib)] static extern int waveInStart(P h);
    [DllImport(lib)] static extern int waveInReset(P h);
    [DllImport(lib)] static extern int waveInClose(P h);
    [DllImport(lib)] static extern int waveOutOpen(out P h,int id,ref Format f,P cb,P instance,int flags);
    [DllImport(lib)] static extern int waveOutPrepareHeader(P h,P a,int len);
    [DllImport(lib)] static extern int waveOutUnprepareHeader(P h,P a,int len);
    [DllImport(lib)] static extern int waveOutWrite(P h,P a,int len);
    [DllImport(lib)] static extern int waveOutPause(P h);
    [DllImport(lib)] static extern int waveOutRestart(P h);
    [DllImport(lib)] static extern int waveOutReset(P h);
    [DllImport(lib)] static extern int waveOutClose(P h);
    public static string[] Inputs(){
        var a=new string[waveInGetNumDevs()+1];a[0]="Windows default microphone";
        for(int i=1;i<a.Length;i++){
            Caps c;a[i]=waveInGetDevCapsW((P)(i-1),out c,Marshal.SizeOf(typeof(Caps)))==0?c.name:"Input "+i;
        }
        return a;
    }
#if VERIFYAUDIO
    // Query format support without opening the microphone or starting capture.
    public static void TestAudio(string folder){
        P unused;var fmt=new Format(1,48000);
        int status=waveInOpen(out unused,-1,ref fmt,P.Zero,P.Zero,1);
        Console.WriteLine("Wave input 48 kHz format query: "+status);
        using(var speaker=Playback(new float[48000],2,0)){
            speaker.Start();var sw=Stopwatch.StartNew();
            while(!speaker.Ended&&sw.ElapsedMilliseconds<3000)Thread.Sleep(10);
            if(speaker.Error!=null||!speaker.Ended||speaker.Samples!=48000)throw new Exception("Playback test failed. "+speaker.Error);
            Console.WriteLine("Playback passed, including final partial buffer.");
        }
        // Drive the same receive routine with generated samples, without any input device.
        var d=new Device{capture=true,channels=1,rate=48000,chunk=1920,buffer=new byte[1920]};
        using(d){
            d.captureBuffer=new MemoryStream();
            d.data[0]=Marshal.AllocHGlobal(d.chunk);d.heads[0]=Marshal.AllocHGlobal(d.size);
            Marshal.StructureToPtr(new Header{data=d.data[0],length=1920,recorded=1920},d.heads[0],false);
            var bytes=new byte[1920];for(int i=0;i<960;i++){short z=(short)(12000*Math.Sin(i*Math.PI/48));bytes[2*i]=(byte)z;bytes[2*i+1]=(byte)(z>>8);}
            Marshal.Copy(bytes,0,d.data[0],bytes.Length);
            for(int i=0;i<100;i++)d.Receive();
        }
        if(d.Samples!=96000||d.Level<.3||d.Take().Length!=96000)throw new Exception("Simulated input failed.");
        Console.WriteLine("Simulated in-memory capture passed.");
    }
#endif
    readonly int size=Marshal.SizeOf(typeof(Header)),flag=Marshal.OffsetOf(typeof(Header),"flags").ToInt32();
    readonly P[] heads=new P[8],data=new P[8];readonly bool[] prepared=new bool[8];
    P handle;
    bool capture,disposed;
    int index,channels,rate,chunk,queued,offset;
    byte[] buffer;
    MemoryStream captureBuffer;
    internal volatile PitchWindow PitchInput;
    float[] playback;
    internal LiveFeed Feed;
    internal OutputWindow Output;
    PartPipe parts;
    Thread worker;
    volatile bool stopping;
    public volatile float Level;
    public volatile int Samples;
    public volatile bool Ended,Clipped;
    public volatile string Error;
    public int SampleRate{get{return rate;}}
    internal string EndpointId{
        get{
            if(disposed||handle==P.Zero)return null;
            try{return WindowsMic.Endpoint(handle,capture);}catch(Exception){return null;}
        }
    }
#if PREVIEW || PARTCHECK
    public static Device Simulate(){
        var pcm=new MemoryStream();pcm.SetLength(Audio.Rate*8*2);
        return new Device{capture=true,channels=1,rate=Audio.Rate,Samples=Audio.Rate*8,captureBuffer=pcm};
    }
#endif
    public double Seconds{get{return Math.Max(0,Samples/(double)(rate*channels)+(Feed==null?0:Feed.Offset));}}
    static void Check(int code,bool mic){
        if(code!=0)throw new Exception((mic?"Cannot access the microphone. Check Windows microphone permissions for desktop apps and the input device.":"Cannot open audio output. Check your playback device.")+" (Audio error "+code+")");
    }
    public float[] Take(){
        if(!disposed||captureBuffer==null)throw new InvalidOperationException("Stop the microphone first.");
        using(var pcm=captureBuffer){captureBuffer=null;return Audio.Unpack(pcm,rate);}
    }
    internal MicLevel Auto;
    int peakSinceTick;
    public float MeterPeak(){
        float peak=Interlocked.Exchange(ref peakSinceTick,0)/32768f;
        if(Auto!=null)Auto.Watch(peak,Seconds);
        return Math.Max(peak,Level);
    }
    public static Device Record(int id,bool automatic=false,bool monitorOnly=false){
        var d=new Device{capture=true,channels=1,rate=48000};
        try {
            int code=1,selected=WindowsMic.ResolveIndex(id,true);
            foreach(int hz in new int[]{48000,44100}){
                d.rate=hz;var fmt=new Format(1,hz);
                code=waveInOpen(out d.handle,selected,ref fmt,P.Zero,P.Zero,0);
                if(code!=0&&selected!=id)code=waveInOpen(out d.handle,id,ref fmt,P.Zero,P.Zero,0);
                if(code==0)break;
            }
            Check(code,true);
            if(!monitorOnly)d.captureBuffer=new MemoryStream();
            d.Allocate();
            if(automatic){
                WindowsMic endpoint=null;
                try{endpoint=WindowsMic.Open(d.handle);}catch(Exception){}
                d.Auto=new MicLevel(endpoint);
            }
            return d;
        }catch{d.Dispose();throw;}
    }
    public volatile float Volume=1f;
    public static Device Playback(float[] samples,int channels,double seconds,float volume=1f,LiveFeed feed=null,PartPipe pipe=null,bool visualize=false){
        var d=new Device{rate=48000,channels=feed==null?channels:2,playback=samples,Volume=volume,Feed=feed,parts=pipe};
        try{
            d.offset=Math.Max(0,Math.Min(feed==null?samples.Length:feed.Frames*2,(int)(seconds*d.rate)*d.channels));d.Samples=d.offset;
            if(visualize)d.Output=new OutputWindow(d.channels,d.offset);
            var fmt=new Format(d.channels,d.rate);
            int selected=WindowsMic.ResolveIndex(-1,false);
            int code=waveOutOpen(out d.handle,selected,ref fmt,P.Zero,P.Zero,0);
            if(code!=0&&selected!=-1)code=waveOutOpen(out d.handle,-1,ref fmt,P.Zero,P.Zero,0);
            Check(code,false);
            Check(waveOutPause(d.handle),false);d.Allocate();return d;
        }catch{d.Dispose();throw;}
    }
    void Allocate(){
        chunk=(rate/(Feed==null&&parts==null?50:100))*2*channels;buffer=new byte[chunk];
        for(int i=0;i<heads.Length;i++){
            data[i]=Marshal.AllocHGlobal(chunk);heads[i]=Marshal.AllocHGlobal(size);
            Header a=new Header{data=data[i],length=(uint)chunk};Marshal.StructureToPtr(a,heads[i],false);
            Check(capture?waveInPrepareHeader(handle,heads[i],size):waveOutPrepareHeader(handle,heads[i],size),capture);
            prepared[i]=true;Queue(i);
        }
    }
    void Queue(int i){
        if(capture)Check(waveInAddBuffer(handle,heads[i],size),true);
        else{
            int n=parts!=null?parts.Read(offset/2,buffer,Volume):Feed==null?Audio.Pack(playback,offset,buffer,Volume):Feed.Read(offset/2,buffer,Volume);if(n==0)return;
            if(Output!=null)Output.Write(buffer,n);
            offset+=n/2;
            Marshal.Copy(buffer,0,data[i],n);Marshal.WriteInt32(heads[i],P.Size,n);
            Check(waveOutWrite(handle,heads[i],size),false);
        }
        queued++;
    }
    public void Start(){
        Check(capture?waveInStart(handle):waveOutRestart(handle),capture);
        worker=new Thread(Pump){IsBackground=true,Priority=ThreadPriority.AboveNormal};worker.Start();
    }
    void Receive(){
        int n=Marshal.ReadInt32(heads[index],P.Size+(capture?4:0));
        if(capture&&n>0){
            Marshal.Copy(data[index],buffer,0,n);
            if(captureBuffer!=null)captureBuffer.Write(buffer,0,n);
            var pitch=PitchInput;
            if(pitch!=null)pitch.Write(buffer,n,rate,Samples);
            int high=0;for(int j=0;j<n;j+=2)high=Math.Max(high,Math.Abs((int)(short)(buffer[j]|buffer[j+1]<<8)));
            Level=high/32768f;if(high>=32760)Clipped=true;
            int last;
            do{last=Volatile.Read(ref peakSinceTick);if(last>=high)break;}
            while(Interlocked.CompareExchange(ref peakSinceTick,high,last)!=last);
        }
        Samples+=n/2;queued--;
    }
    void Pump(){
        try {
            while(!stopping&&queued>0){
                if((Marshal.ReadInt32(heads[index],flag)&1)==0){Thread.Sleep(4);continue;}
                Receive();Queue(index);index=(index+1)%heads.Length;
                if(capture&&Seconds>=Audio.MaxSeconds-.25)break;
            }
        }catch(Exception ex){
            Error=ex.Message;
            CrashReports.Log(capture?"Microphone error":parts!=null?"Live audio error":"Playback device error",ex);
        }finally{Ended=true;}
    }
    public void Dispose(){
        if(disposed)return;disposed=true;stopping=true;if(Feed!=null)Feed.Close();if(worker!=null)worker.Join();
        try{
            if(handle!=P.Zero){
                if(capture){
                    waveInReset(handle);
                    if(captureBuffer!=null&&Error==null)while(queued>0&&(Marshal.ReadInt32(heads[index],flag)&1)!=0){
                        Receive();index=(index+1)%heads.Length;
                    }
                }else waveOutReset(handle);
            }
        }finally{
            for(int i=0;i<heads.Length;i++){
                if(prepared[i]){
                    int result=capture?waveInUnprepareHeader(handle,heads[i],size):waveOutUnprepareHeader(handle,heads[i],size);
                    if(result!=0)continue;
                }
                if(heads[i]!=P.Zero)Marshal.FreeHGlobal(heads[i]);
                if(data[i]!=P.Zero)Marshal.FreeHGlobal(data[i]);
            }
            if(handle!=P.Zero){if(capture)waveInClose(handle);else waveOutClose(handle);}
            if(Auto!=null)Auto.Dispose();
            playback=null;
        }
    }
 }
}
