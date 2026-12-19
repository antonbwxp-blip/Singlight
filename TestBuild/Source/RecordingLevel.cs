using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace VoiceRoom {
    // Recording exports only. Measure the complete take, never a playback slice.
    // Measurements use the EBU R128 meter in the bundled FFmpeg executable.
    internal static class RecordingLevel {
        internal const double Target=-14.0;
        const double Ceiling=-1.0,MaxBoost=30.0;
        static readonly CultureInfo CI=CultureInfo.InvariantCulture;
        internal sealed class Reading {
            public double Integrated,Peak;
            public bool Measurable{get{return Integrated>-69.9&&!Double.IsInfinity(Peak);}}
            public string Summary{
                get{
                    if(!Measurable)return "Too short or quiet to measure loudness";
                    return Integrated.ToString("0.0",CI)+" LUFS  ·  "+Peak.ToString("0.0",CI)+" dBTP";
                }
            }
        }

        internal static bool Applies(int version,Result result){
            return version==2||(version==1&&result!=null&&result.Analysis!=null);
        }

        static string Run(string args,float[] samples){
            var info=new ProcessStartInfo(Audio.Ffmpeg,"-nostdin -hide_banner -nostats -y "+args){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,
                RedirectStandardInput=samples!=null
            };
            using(var process=Process.Start(info)){
                var log=process.StandardError.ReadToEndAsync();
                IOException error=null;
                try{
                    if(samples!=null){
                        // Float input avoids clipping or quantization before measuring.
                        using(var stream=process.StandardInput.BaseStream){
                            var data=new byte[65536];
                            for(int i=0;i<samples.Length;){
                                int n=Math.Min(samples.Length-i,data.Length/4);
                                Buffer.BlockCopy(samples,i*4,data,0,n*4);
                                stream.Write(data,0,n*4);i+=n;
                            }
                        }
                    }
                }catch(IOException ex){error=ex;}
                finally{process.WaitForExit();}
                if(process.ExitCode!=0||error!=null){
                    string reason=log.Result.Trim();
                    throw new IOException("Unable to level this recording. "+reason.Substring(Math.Max(0,reason.Length-350)),error);
                }
                return log.Result;
            }
        }
        static string Raw(int channels){
            return "-f f32le -ar 48000 -ac "+channels+" -i pipe:0 ";
        }
        static Reading Measure(string input,float[] samples){
            string log=Run("-loglevel info "+input+" -map 0:a:0 -vn -af ebur128=peak=true:framelog=verbose -f null -",samples);
            var i=Regex.Match(log,@"Integrated loudness:\s+I:\s+(-?[0-9.]+|-inf)\s+LUFS");
            var pk=Regex.Match(log,@"True peak:\s+Peak:\s+(-?[0-9.]+|-inf)\s+dB");
            if(!i.Success||!pk.Success)throw new InvalidDataException("Could not verify loudness. Use the engine supplied with Singlight Studio.");
            return new Reading{
                Integrated=i.Groups[1].Value=="-inf"?Double.NegativeInfinity:Double.Parse(i.Groups[1].Value,CI),
                Peak=pk.Groups[1].Value=="-inf"?Double.NegativeInfinity:Double.Parse(pk.Groups[1].Value,CI)
            };
        }
        internal static Reading Inspect(string file){
            return Measure("-protocol_whitelist file,pipe -i \""+file+"\"",null);
        }
        static string Number(double value){return value.ToString("0.#######",CI);}
        static void Encode(string temp,float[] data,int channels,double gain,double limit,bool protect,bool mp3){
            int frames=data.Length/channels;
            string chain="volume="+Number(gain)+"dB:precision=double";
            // Apply a single gain to both channels. Only transients that need
            // extra headroom engage the linked, latency-compensated limiter.
            if(protect)chain+=",aresample=192000,alimiter=limit="+Number(Math.Pow(10,limit/20))+
                ":attack=5:release=90:level=false:latency=true,aresample=48000,apad=whole_len="+frames+",atrim=end_sample="+frames;
            string codec=mp3?"-c:a libmp3lame -b:a 256k":"-c:a pcm_s16le -fflags +bitexact -flags:a +bitexact";
            Run("-loglevel error "+Raw(channels)+"-af "+chain+" -ar 48000 -ac "+channels+" "+codec+" \""+temp+"\"",data);
            var file=new FileInfo(temp);
            if(!file.Exists||file.Length==0||!mp3&&file.Length!=44L+2L*data.Length)
                throw new InvalidDataException("The recording could not be saved at its original length.");
        }

        internal static Reading Export(string temp,float[] data,int channels,Action<int> progress){
            if(channels<1||channels>2||data==null||data.Length==0||data.Length%channels!=0)
                throw new InvalidDataException("Choose a mono or stereo recording first.");
            if(!Directory.Exists(Path.GetDirectoryName(temp)))throw new DirectoryNotFoundException("The save folder is unavailable.");
            bool mp3=String.Equals(Path.GetExtension(temp),".mp3",StringComparison.OrdinalIgnoreCase);
            var input=Measure(Raw(channels),data);
            if(progress!=null)progress(32);
            // Very short or gated-out takes get peak protection only. Never
            // raise an unmeasurable noise floor to full performance volume.
            bool level=input.Measurable&&input.Integrated>=-55&&data.Length/channels>=Audio.Rate*4/10;
            double gain=level?Math.Min(MaxBoost,Target-input.Integrated):0;
            double limit=mp3?-1.9:-1.4;
            if(!level)gain=Math.Min(0,limit-input.Peak);
            for(int pass=0;pass<3;pass++){
                // Always start from the mix in memory, never transcode an MP3.
                Encode(temp,data,channels,gain,limit,input.Peak+gain>limit,mp3);
                if(progress!=null)progress(65+pass*12);
                var output=Inspect(temp);
                // The meter reports tenths. Leave a tenth for rounding.
                bool over=output.Peak>Ceiling-.1;
                if(pass==2){
                    if(over)throw new InvalidDataException("Cannot keep the encoded peaks below -1 dBTP. Lower the mix level and save again.");
                    return output;
                }
                if(over){
                    // MP3 reconstruction and resampling can create new peaks.
                    double adjust=output.Peak-Ceiling+.55;
                    limit=Math.Max(-12,limit-adjust);
                    if(pass>0||!level)gain-=adjust;
                    continue;
                }
                if(!level||!output.Measurable||Math.Abs(Target-output.Integrated)<=.3)return output;
                double correction=Math.Max(-2,Math.Min(2,Target-output.Integrated));
                double next=Math.Min(MaxBoost,gain+correction);
                if(Math.Abs(next-gain)<.1)return output;
                gain=next;
            }
            throw new InvalidDataException("Could not verify recording levels.");
        }
    }
}
