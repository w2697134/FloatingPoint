using System;
using System.IO;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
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
    const string DesktopLock=@"Local\WinHelper.A6425.Panel";
    const string WakeName=@"Local\FloatWake.A6425";
    const string AdminStart="--elevated-start";
    internal const string AdminRestore="--elevated-restore";

    static bool AccessWake(string name,bool notify){
        try{
            using(var signal=EventWaitHandle.OpenExisting(name,EventWaitHandleRights.Modify)){
                if(notify)signal.Set();
                return true;
            }
        }catch(WaitHandleCannotBeOpenedException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }
    internal static void RequestDesktop(string name,Func<Process> startElevated){
        // The shortcut runs as the caller. A running desktop only needs a wake
        // signal, with no command arguments or privileges passed to it.
        if(AccessWake(name,true))return;
        bool first;
        using(var gate=new Mutex(false,name+".Starting",out first)){
            if(!first||AccessWake(name,true))return;
            try{
                using(var child=startElevated()){
                    // Keep double-clicks from prompting again during cold startup.
                    if(child!=null)for(int i=0;i<100;i++)
                        if(AccessWake(name,false)||child.WaitForExit(50))break;
                }
            }catch(Win32Exception ex){
                if(ex.NativeErrorCode!=1223)throw; // User declined elevation.
            }
        }
    }
    internal static ProcessStartInfo ElevatedStartInfo(string[] args){
        string exe=typeof(Bootstrap).Assembly.Location;
        bool restore=args.Length==1&&args[0]=="--restore";
        return new ProcessStartInfo(exe,restore?AdminRestore:AdminStart){
            UseShellExecute=true,Verb="runas",WorkingDirectory=Path.GetDirectoryName(exe)
        };
    }
    static bool IsAdmin(){
        using(var id=WindowsIdentity.GetCurrent())
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }
    [STAThread] static void Main(string[] args)
    {
        // Children inherit this process-local setting: report loader errors instead of blocking on system dialogs.
        SetErrorMode(GetErrorMode()|1u);
        if(!IsAdmin()){
            try{
                if(args.Length==1&&(args[0]==AdminStart||args[0]==AdminRestore))
                    throw new InvalidOperationException("未获得管理员权限。");
                RequestDesktop(WakeName,()=>Process.Start(ElevatedStartInfo(args)));
            }catch(Exception ex){
                System.Windows.Forms.MessageBox.Show("浮点启动失败。"+ex.Message,"浮点");
            }
            return;
        }
        RunSingle(DesktopLock,WakeName,signal=>{
            if(String.IsNullOrEmpty(Connection.LoadDefault())&&!Connection.Edit(true))return;
            var card=new LaunchCard();
            var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WinHelper");
            if(SkipLaunch(dir))card.finished=true;
            else{card.tint=InitialTint(dir);card.Begin();}
            try{
                WinHelper.StartDesktop(signal,card);
            }finally{card.cancelled=true;}
        });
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
