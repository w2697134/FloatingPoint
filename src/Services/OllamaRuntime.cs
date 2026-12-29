using System;
using System.IO;
using System.Net.Sockets;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

internal static class OllamaRuntime {
    internal const string KeepAlive="10m";
    internal const string DefaultUrl="http://127.0.0.1:11434/api";
    static readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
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
    static async Task<bool> Listening(int port,CancellationToken token){
        using(var tcp=new TcpClient())
        using(token.Register(tcp.Close)){
            try{await tcp.ConnectAsync("127.0.0.1",port).ConfigureAwait(false);return true;}
            catch(SocketException ex){token.ThrowIfCancellationRequested();if(ex.SocketErrorCode==SocketError.ConnectionRefused)return false;throw;}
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
    internal static async Task StartOnce(Func<CancellationToken,Task<bool>> check,Func<CancellationToken,Task> launch,CancellationToken token){
        await gate.WaitAsync(token).ConfigureAwait(false);
        try{
            if(await check(token).ConfigureAwait(false))return;
            token.ThrowIfCancellationRequested();
            await launch(token).ConfigureAwait(false);
            var clock=Stopwatch.StartNew();
            while(clock.Elapsed.TotalSeconds<20){
                await Task.Delay(300,token).ConfigureAwait(false);
                if(await check(token).ConfigureAwait(false))return;
            }
            throw new ApplicationException("本机服务启动超时，请在对应应用中检查服务状态。");
        }finally{gate.Release();}
    }
    internal static bool ManagedStudio(Uri root){
        return root.Scheme=="http"&&root.Port==1234&&(root.Host=="127.0.0.1"||root.Host=="localhost")&&root.AbsolutePath.TrimEnd('/')=="/v1";
    }
    internal static Task Ensure(Uri root,CancellationToken token,bool studio=false){
        if(!(studio?ManagedStudio(root):Managed(root)))return Task.FromResult(0);
        return StartOnce(t=>Listening(root.Port,t),t=>Launch(studio,t),token);
    }
}
