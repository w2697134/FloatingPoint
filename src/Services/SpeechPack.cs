using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;

static class SpeechPack {
    static SpeechPack(){}
    static readonly string Home=Path.Combine(Endpoint.Root,"Speech-Medium-v1");
    internal static readonly string Python=Path.Combine(Home,"runtime","python.exe");
    static readonly string Cache=Path.Combine(Home,"downloads");
    internal static bool Installed {get{return File.Exists(Python)&&File.Exists(Path.Combine(Home,"ready"))&&File.Exists(Path.Combine(Home,"model","model.bin"));}}
    internal static string ExistingPython(){
        if(Installed)return Python;
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".cache","huggingface","hub","models--Systran--faster-whisper-medium","snapshots");
        try{if(Directory.Exists(root))foreach(string d in Directory.GetDirectories(root))if(File.Exists(Path.Combine(d,"model.bin")))return LocalCompiler.Find("python");}catch(IOException){}catch(UnauthorizedAccessException){}
        return null;
    }
    internal static string Status;
    internal static int Percent;
    static readonly HttpClient client=new HttpClient{Timeout=TimeSpan.FromMinutes(20)};
    static bool Valid(string path,string hash,long size){
        if(!File.Exists(path)||new FileInfo(path).Length!=size)return false;
        using(var f=File.OpenRead(path))using(var sha=SHA256.Create())
            return String.Equals(BitConverter.ToString(sha.ComputeHash(f)).Replace("-",""),hash,StringComparison.OrdinalIgnoreCase);
    }
    static async Task<int> ReadWithTimeout(Stream source,byte[] buf,CancellationToken ct){
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct)){
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using(timeout.Token.Register(()=>{try{source.Dispose();}catch{}})){
                try{return await source.ReadAsync(buf,0,buf.Length,timeout.Token);}
                catch(ObjectDisposedException){ct.ThrowIfCancellationRequested();throw new TimeoutException("下载连接超时");}
                catch(OperationCanceledException){ct.ThrowIfCancellationRequested();throw new TimeoutException("下载连接超时");}
            }
        }
    }
    static async Task Fetch(string file,string url,long size,string hash,long done,long total,CancellationToken ct){
        string part=file+".part";
        if(Valid(file,hash,size))return;
        if(File.Exists(file))File.Delete(file);
        int[] delays={2000,5000,10000};
        for(int attempt=0;attempt<=delays.Length;attempt++){
            ct.ThrowIfCancellationRequested();
            Exception retryErr=null;
            try{
                long offset=File.Exists(part)?new FileInfo(part).Length:0;
                if(offset>=size)offset=0;
                using(var request=new HttpRequestMessage(HttpMethod.Get,url)){
                    if(offset>0)request.Headers.Range=new System.Net.Http.Headers.RangeHeaderValue(offset,null);
                    using(var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct)){
                        response.EnsureSuccessStatusCode();
                        if(response.RequestMessage.RequestUri.Scheme!="https")throw new IOException();
                        if(response.StatusCode==System.Net.HttpStatusCode.OK)offset=0;
                        using(var source=await response.Content.ReadAsStreamAsync())
                        using(ct.Register(()=>{try{source.Dispose();}catch{}}))
                        using(var target=new FileStream(part,offset>0?FileMode.Append:FileMode.Create,FileAccess.Write,FileShare.None)){
                            var buf=new byte[131072];
                            int read;
                            while((read=await ReadWithTimeout(source,buf,ct))>0){
                                if(target.Length+read>size)throw new IOException();
                                target.Write(buf,0,read);
                                Percent=(int)((done+target.Length)*97/total);
                                Status="正在下载   "+((done+target.Length)/1000000)+" / "+(total/1000000)+" MB";
                            }
                        }
                    }
                }
                break;
            }catch(Exception ex){
                ct.ThrowIfCancellationRequested();
                if(attempt>=delays.Length)throw;
                retryErr=ex;
            }
            if(retryErr!=null){
                new RunLog().Failure("离线包下载重试 "+(attempt+1)+"/"+delays.Length,retryErr);
                Status="网络波动，正在续传重试（"+(attempt+1)+"/"+delays.Length+"）…";
                await Task.Delay(delays[attempt],ct);
            }
        }
        Status="正在校验";
        if(!Valid(part,hash,size)){
            if(File.Exists(part)&&new FileInfo(part).Length>=size)File.Delete(part);
            throw new IOException("校验失败");
        }
        File.Move(part,file);
    }
    static void Expand(string file,string dest,CancellationToken ct){
        using(var zip=ZipFile.OpenRead(file)){
            foreach(var item in zip.Entries){
                ct.ThrowIfCancellationRequested();
                if(item.Name.Length==0)continue;
                var path=Path.GetFullPath(Path.Combine(dest,item.FullName));
                if(!path.StartsWith(dest+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                item.ExtractToFile(path,true);
            }
        }
    }
    internal static async Task Install(CancellationToken ct){
        if(Installed)return;
        Status="准备下载";Percent=0;
        var runtime=Path.GetDirectoryName(Python);
        var model=Path.Combine(Home,"model");
        Directory.CreateDirectory(Cache);Directory.CreateDirectory(model);
        File.Delete(Path.Combine(Home,"ready"));
        string[] rows;
        using(var input=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("speech.lock")))
            rows=input.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
        long total=0,done=0;
        foreach(var row in rows)total+=long.Parse(row.Split(' ')[2]);
        foreach(var row in rows){
            ct.ThrowIfCancellationRequested();
            var fields=row.Split(' ');
            long size=long.Parse(fields[2]);
            var name=Path.GetFileName(new Uri(fields[3]).AbsolutePath);
            var file=Path.Combine(fields[0]=="model"?model:Cache,name);
            await Fetch(file,fields[3],size,fields[1],done,total,ct);
            done+=size;
            if(fields[0]!="model")Expand(file,fields[0]=="wheel"?Path.Combine(runtime,"Lib","site-packages"):runtime,ct);
        }
        File.WriteAllText(Path.Combine(runtime,"python314._pth"),"python314.zip\n.\nLib/site-packages\nimport site\n");
        Status="正在检查离线模型";Percent=98;
        var info=new ProcessStartInfo(Python,"-I -c \"from faster_whisper import WhisperModel;WhisperModel('model',device='cpu',compute_type='int8',local_files_only=True)\""){
            WorkingDirectory=Home,UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
        var err=new System.Text.StringBuilder();
        using(var process=Process.Start(info)){
            process.ErrorDataReceived+=(s,e)=>{if(e.Data!=null&&err.Length<1500)err.AppendLine(e.Data);};
            process.BeginErrorReadLine();
            using(ct.Register(()=>{try{process.Kill();}catch{}})){
                if(!process.WaitForExit(120000)){process.Kill();throw new TimeoutException();}
                ct.ThrowIfCancellationRequested();
                if(process.ExitCode!=0){
                    if(err.Length>0)new RunLog().Add("离线模型校验失败",err.ToString());
                    throw new IOException("模型加载失败");
                }
            }
        }
        File.WriteAllText(Path.Combine(Home,"ready"),"1");Percent=100;
        foreach(var row in rows)if(!row.StartsWith("model "))try{File.Delete(Path.Combine(Cache,Path.GetFileName(new Uri(row.Split(' ')[3]).AbsolutePath)));}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
