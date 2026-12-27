using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Text;
using System.Reflection;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.Media;

sealed class VoiceCapture : IDisposable {
    WasapiCapture device;
    FileStream stream;
    WaveFileWriter writer;
    readonly TaskCompletionSource<long> stopped=new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
    bool closing,resample;
    WaveFormat sourceFormat;
    double sampleCursor;
    public Task<long> Done {get{return stopped.Task;}}
    public void Start(string partPath){
        var target=new WaveFormat(16000,16,1);
        stream=new FileStream(partPath,FileMode.Create,FileAccess.Write,FileShare.None,16384);
        writer=new WaveFileWriter(stream,target);
        try{
            device=new WasapiLoopbackCapture();
            device.WaveFormat=target;
            BindAndStart();
        }catch{
            if(device!=null){try{device.Dispose();}catch{}device=null;}
            device=new WasapiLoopbackCapture();
            sourceFormat=device.WaveFormat;
            resample=true;
            BindAndStart();
        }
    }
    void BindAndStart(){
        device.DataAvailable+=(s,e)=>{
            if(e.BytesRecorded<=0||writer==null)return;
            if(!resample){writer.Write(e.Buffer,0,e.BytesRecorded);return;}
            WriteResampled(e.Buffer,e.BytesRecorded);
        };
        device.RecordingStopped+=(s,e)=>{
            try{
                long size=0;
                if(writer!=null){writer.Flush();size=stream.Length;writer.Dispose();writer=null;stream=null;}
                else if(stream!=null){size=stream.Length;stream.Dispose();stream=null;}
                if(e.Exception!=null)stopped.TrySetException(e.Exception);
                else stopped.TrySetResult(size);
            }catch(Exception err){stopped.TrySetException(err);}
        };
        device.StartRecording();
    }
    void WriteResampled(byte[] buf,int count){
        int channels=Math.Max(1,sourceFormat.Channels);
        int bps=sourceFormat.BitsPerSample/8;
        int frameBytes=channels*bps;
        if(frameBytes<=0)return;
        int frames=count/frameBytes;
        if(frames<=0)return;
        bool isFloat=sourceFormat.Encoding==WaveFormatEncoding.IeeeFloat&&bps==4;
        var mono=new float[frames];
        for(int i=0;i<frames;i++){
            float sum=0;
            int offset=i*frameBytes;
            for(int c=0;c<channels;c++){
                int p=offset+c*bps;
                if(isFloat)sum+=BitConverter.ToSingle(buf,p);
                else if(bps==2)sum+=BitConverter.ToInt16(buf,p)/32768f;
                else if(bps==4)sum+=BitConverter.ToInt32(buf,p)/2147483648f;
            }
            mono[i]=sum/channels;
        }
        double step=sourceFormat.SampleRate/16000.0;
        var outBytes=new byte[(int)Math.Ceiling(frames/step+2)*2];
        int pos=0;
        while(sampleCursor<frames){
            int i0=(int)sampleCursor;
            int i1=Math.Min(i0+1,frames-1);
            float frac=(float)(sampleCursor-i0);
            float sample=mono[i0]+(mono[i1]-mono[i0])*frac;
            int pcm=(int)Math.Round(Math.Max(-1f,Math.Min(1f,sample))*32767f);
            outBytes[pos++]=(byte)(pcm&0xFF);
            outBytes[pos++]=(byte)((pcm>>8)&0xFF);
            sampleCursor+=step;
        }
        sampleCursor-=frames;
        if(pos>0)writer.Write(outBytes,0,pos);
    }
    public void Stop(){if(!closing&&device!=null){closing=true;device.StopRecording();}}
    public void Dispose(){
        if(device!=null){device.Dispose();device=null;}
        if(writer!=null){writer.Dispose();writer=null;stream=null;}
        else if(stream!=null){stream.Dispose();stream=null;}
    }
}
static class VoiceText {
    static Process worker;
    static DateTime idle;
    static readonly StringBuilder lastError=new StringBuilder();
    public static void Warm(bool cpu=false){
        if(worker!=null&&!worker.HasExited)return;
        Release();
        string python=SpeechPack.ExistingPython();
        if(!File.Exists(python))throw new ApplicationException("未找到本地转写环境");
        string script;
        using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("speech.py")))script=r.ReadToEnd();
        string run="import base64;exec(base64.b64decode('"+Convert.ToBase64String(Encoding.UTF8.GetBytes(script))+"'))";
        var start=new ProcessStartInfo(python,"-I -X utf8 -c \""+run+"\""+(SpeechPack.Installed?" --bundled":cpu?" --cpu":"")){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,
            RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,
            WorkingDirectory=Path.GetDirectoryName(python)};
        lock(lastError)lastError.Clear();
        worker=Process.Start(start);
        worker.ErrorDataReceived+=(s,e)=>{
            if(e.Data==null)return;
            lock(lastError){if(lastError.Length<1500)lastError.AppendLine(e.Data);}
        };
        worker.BeginErrorReadLine();idle=DateTime.UtcNow;
    }
    public static void Cool(){if(worker!=null&&(DateTime.UtcNow-idle).TotalMinutes>=3)Release();}
    public static void Release(){
        var p=worker;worker=null;if(p==null)return;
        try{if(!p.HasExited)p.Kill();}catch{}p.Dispose();
    }
    public static async Task<string> ConvertSpeech(byte[] audio,CancellationToken cancel){
        for(int attempt=0;attempt<2;attempt++){
            cancel.ThrowIfCancellationRequested();
            try{
                Warm(attempt>0);
                var proc=worker;
                using(cancel.Register(()=>{try{if(!proc.HasExited)proc.Kill();}catch{}})){
                    var stream=proc.StandardInput.BaseStream;
                    await stream.WriteAsync(BitConverter.GetBytes(audio.Length),0,4,cancel);
                    await stream.WriteAsync(audio,0,audio.Length,cancel);
                    await stream.FlushAsync(cancel);
                    var line=await proc.StandardOutput.ReadLineAsync();
                    cancel.ThrowIfCancellationRequested();
                    if(line==null||!line.StartsWith("OK ")){
                        string err;lock(lastError)err=lastError.ToString().Trim();
                        if(err.Length>0)new RunLog().Add("离线转写 stderr",err);
                        throw new IOException();
                    }
                    idle=DateTime.UtcNow;
                    return Encoding.UTF8.GetString(Convert.FromBase64String(line.Substring(3))).Trim();
                }
            }catch{Release();cancel.ThrowIfCancellationRequested();if(attempt!=0)throw;}
        }
        throw new ApplicationException("离线转写失败");
    }
}
