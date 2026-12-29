using System;
using System.IO;
using System.Net.Sockets;
using System.Net.Http;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

internal static class OllamaRuntime {
    internal const string KeepAlive="10m";
    internal const string DefaultUrl="http://127.0.0.1:11434/api";
    static readonly SemaphoreSlim ollamaGate=new SemaphoreSlim(1,1),studioGate=new SemaphoreSlim(1,1);
    static readonly HttpClient probe=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}){
        Timeout=TimeSpan.FromSeconds(4),MaxResponseContentBufferSize=4*1024*1024
    };
    internal static bool Managed(Uri root){
        return root.Scheme=="http"&&root.Port==11434&&
            (root.Host=="127.0.0.1"||root.Host=="localhost")&&root.AbsolutePath.TrimEnd('/')=="/api";
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct SignedFile {public int size;public string path;public IntPtr handle,subject;}
    [StructLayout(LayoutKind.Sequential)]
    struct Trust {
        public int size;
        public IntPtr policy,client;
        public uint ui,revocation,choice;
        public IntPtr file;
        public uint action;
        public IntPtr state,url;
        public uint flags,context;
        public IntPtr signature;
    }
    [DllImport("wintrust.dll",ExactSpelling=true)]
    static extern int WinVerifyTrust(IntPtr hwnd,ref Guid action,ref Trust data);
    internal static string Locate(bool studio){
        string exe=LocalCompiler.Find(studio?"lms":"ollama");
        if(!File.Exists(exe))exe=studio?
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".lmstudio","bin","lms.exe"):
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Ollama","ollama.exe");
        return File.Exists(exe)?exe:null;
    }
    internal static bool Installed(bool studio){
        return Locate(studio)!=null||studio&&File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","LM Studio","LM Studio.exe"));
    }
    internal static string Find(bool studio=false){
        string exe=Locate(studio);
        if(exe==null)throw new ApplicationException(studio?"请在 LM Studio 中开启本地服务器，或安装 lms CLI。":"未找到 Ollama，请安装后重试或手动启动服务。");
        var file=new SignedFile{size=Marshal.SizeOf(typeof(SignedFile)),path=exe};
        var ptr=Marshal.AllocHGlobal(file.size);
        Marshal.StructureToPtr(file,ptr,false);
        try{
            var action=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
            var trust=new Trust{size=Marshal.SizeOf(typeof(Trust)),ui=2,choice=1,file=ptr,flags=0x1000};
            if(WinVerifyTrust(new IntPtr(-1),ref action,ref trust)==0){
                using(var cert=new X509Certificate2(X509Certificate.CreateFromSignedFile(exe)))
                {
                    string issuer=cert.GetNameInfo(X509NameType.SimpleName,false).TrimEnd('.');
                    if(studio?(issuer=="Element Labs, Inc"||issuer=="Element Labs Inc"||issuer=="LM Studio AI, Inc"):issuer=="Ollama Inc")return exe;
                }
            }
            throw new ApplicationException("无法确认 "+(studio?"lms":"Ollama")+" 官方签名，请手动启动服务。");
        }finally{Marshal.DestroyStructure(ptr,typeof(SignedFile));Marshal.FreeHGlobal(ptr);}
    }
    // Check the engine before sending a private chat to a well-known port.
    // A non-Ollama/LM Studio process on that port must not trigger a second launch.
    internal static async Task<bool> Ready(HttpClient http,Uri root,bool studio,CancellationToken token,string localModel=null,string key=null){
        var path=studio?"/v1/models":"/api/tags";
        string engine=studio?"LM Studio":"Ollama";
        try{
            using(var request=new HttpRequestMessage(HttpMethod.Get,new Uri(root,path))){
                if(!String.IsNullOrWhiteSpace(key))request.Headers.Add("Authorization","Bearer "+key);
                using(var res=await http.SendAsync(request,token).ConfigureAwait(false)){
                    int status=(int)res.StatusCode;
                    if(status==401||status==403)throw new ApplicationException(engine+" 拒绝访问，请核对本机服务密钥。");
                    if(!res.IsSuccessStatusCode)throw new ApplicationException(engine+" 服务检查失败 · HTTP "+status+"，请核对端口。");
                    var text=await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Dictionary<string,object> json=null;
                    try{json=new JavaScriptSerializer{MaxJsonLength=4194304}.DeserializeObject(text) as Dictionary<string,object>;}
                    catch(ArgumentException){}catch(InvalidOperationException){}
                    object value;
                    if(json!=null&&json.TryGetValue(studio?"data":"models",out value)&&value is object[]){
                        if(!studio&&localModel!=null&&Endpoint.RemoteAlias((object[])value,localModel))
                            throw new ApplicationException("该模型由 Ollama 转发到云端，已停止发送。请在模型管理重新获取模型并确认。");
                        return true;
                    }
                    throw new ApplicationException("端口 "+root.Port+" 未返回有效的 "+engine+" 响应，请检查服务。");
                }
            }
        }catch(HttpRequestException ex){
            token.ThrowIfCancellationRequested();
            var socket=ex.GetBaseException() as SocketException;
            if(socket!=null&&socket.SocketErrorCode==SocketError.ConnectionRefused)return false;
            throw new ApplicationException(engine+" 连接异常，请检查端口 "+root.Port+"。");
        }catch(OperationCanceledException){
            token.ThrowIfCancellationRequested();
            throw new ApplicationException(engine+" 未及时响应，请检查本机服务。");
        }
    }
    static async Task Launch(bool studio,CancellationToken token){
        string exe=await Task.Run(()=>Find(studio),token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var info=new ProcessStartInfo(exe,studio?"server start --bind 127.0.0.1 --port 1234":"serve"){WorkingDirectory=Path.GetDirectoryName(exe),CreateNoWindow=true,UseShellExecute=false};
        if(!studio)info.EnvironmentVariables["OLLAMA_HOST"]="127.0.0.1:11434";
        info.EnvironmentVariables.Remove("DEEPSEEK_API_KEY");
        using(Process.Start(info)){}
    }
    internal static async Task StartOnce(Func<CancellationToken,Task<bool>> check,Func<CancellationToken,Task> launch,CancellationToken token,bool studio=false){
        var gate=studio?studioGate:ollamaGate;
        await gate.WaitAsync(token).ConfigureAwait(false);
        try{
            if(await check(token).ConfigureAwait(false))return;
            token.ThrowIfCancellationRequested();
            await launch(token).ConfigureAwait(false);
            var clock=Stopwatch.StartNew();
            while(clock.Elapsed.TotalSeconds<20){
                await Task.Delay(300,token).ConfigureAwait(false);
                try{if(await check(token).ConfigureAwait(false))return;}
                catch(ApplicationException){if(clock.Elapsed.TotalSeconds>=18)throw;}
            }
            throw new ApplicationException("本机服务启动超时，请在对应应用中检查服务状态。");
        }finally{gate.Release();}
    }
    internal static bool ManagedStudio(Uri root){
        return root.Scheme=="http"&&root.Port==1234&&(root.Host=="127.0.0.1"||root.Host=="localhost")&&root.AbsolutePath.TrimEnd('/')=="/v1";
    }
    internal static Task Ensure(Uri root,CancellationToken token,bool studio=false,string localModel=null,string key=null){
        if(!(studio?ManagedStudio(root):Managed(root)))return Task.FromResult(0);
        return StartOnce(t=>Ready(probe,root,studio,t,localModel,key),t=>Launch(studio,t),token,studio);
    }
}
