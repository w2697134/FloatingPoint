using System;
using System.IO;
using System.Threading;

// Keep the entry point free of WPF types until the launch thread is running.
static class Bootstrap {
    internal static bool SkipLaunch(string dir){
        try{
            var path=Path.Combine(dir,"skip-launch.txt");
            return File.Exists(path)&&File.ReadAllText(path).Trim()=="1";
        }
        catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }
    internal static int InitialTint(string dir){
        try{
            using(var reader=new StreamReader(Path.Combine(dir,"colors.txt"))){
                string hex=reader.ReadLine();
                int rgb;
                if(hex!=null&&hex.Length==7&&hex[0]=='#'&&Int32.TryParse(hex.Substring(1),
                    System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture,out rgb))
                    return unchecked((int)0xff000000)|rgb;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return unchecked((int)0xff4285F4);
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint GetErrorMode();
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);
    [STAThread] static void Main()
    {
        // Children inherit this process-local setting: report loader errors instead of blocking on system dialogs.
        EnableModernTls();
        SetErrorMode(GetErrorMode()|1u);
        RunSingle(@"Local\WinHelper.Public01.Panel",@"Local\FloatWake.Public01",signal=>{
            if(!Connection.Start())return;
            var card=new LaunchCard();
            var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FloatingPoint.Public");
            if(SkipLaunch(dir))card.finished=true;
            else{card.tint=InitialTint(dir);card.Begin();}
            try{
                WinHelper.StartDesktop(signal,card);
            }finally{card.cancelled=true;}
        });
    }
    internal static void EnableModernTls(){
        try{System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.SystemDefault;}
        catch{System.Net.ServicePointManager.SecurityProtocol|=System.Net.SecurityProtocolType.Tls12;}
    }
    internal static void RunSingle(string lockName,string signalName,Action<EventWaitHandle> run){
        // Publish the wake event before the first instance can own the lock.
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,signalName))
        using(var mutex=new Mutex(false,lockName)){
            bool owner;
            try{owner=mutex.WaitOne(0);}
            catch(AbandonedMutexException){owner=true;}
            if(!owner){signal.Set();return;}
            try{run(signal);}
            finally{mutex.ReleaseMutex();}
        }
    }
}
