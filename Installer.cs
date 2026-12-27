using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]
[assembly: AssemblyTitle("浮点安装程序")]
[assembly: AssemblyProduct("浮点")]

class Installer {
    const string AppVersion="1.2.0";
    const string UninstallReg=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\FloatingPoint";
    const string RunReg=@"Software\Microsoft\Windows\CurrentVersion\Run";
    static string InstallDir {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","FloatingPoint"); }
    }
    static string DesktopShortcut {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"浮点 · 通用版.lnk"); }
    }
    static string StartMenuShortcut {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),"Programs","浮点.lnk"); }
    }
    static List<Process> FindRunning(string dir){
        var list=new List<Process>();
        string target=Path.GetFullPath(Path.Combine(dir,"浮点.exe"));
        foreach(var p in Process.GetProcessesByName("浮点")){
            try{
                if(String.Equals(Path.GetFullPath(p.MainModule.FileName),target,StringComparison.OrdinalIgnoreCase))
                    list.Add(p);
                else p.Dispose();
            }catch{p.Dispose();}
        }
        return list;
    }
    static bool EnsureStopped(string dir,bool silent){
        var procs=FindRunning(dir);
        if(procs.Count==0)return true;
        try{
            if(!silent&&MessageBox.Show("检测到旧版「浮点」正在运行。\n是否自动关闭旧版并继续？","浮点",MessageBoxButtons.YesNo)!=DialogResult.Yes)
                return false;
            foreach(var p in procs){
                try{if(!p.HasExited){p.CloseMainWindow();if(!p.WaitForExit(1500))p.Kill();p.WaitForExit(3000);}}
                catch{}
            }
            Thread.Sleep(300);
            var remaining=FindRunning(dir);
            bool ok=remaining.Count==0;
            foreach(var p in remaining)p.Dispose();
            if(!ok&&!silent)MessageBox.Show("未能关闭正在运行的浮点进程，请手动退出后重试。","浮点");
            return ok;
        }finally{foreach(var p in procs)p.Dispose();}
    }
    static void CreateShortcut(string linkPath,string targetPath,string workDir){
        Directory.CreateDirectory(Path.GetDirectoryName(linkPath));
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link=shell.CreateShortcut(linkPath);
        link.TargetPath=targetPath;
        link.WorkingDirectory=workDir;
        link.Description="浮点 · Windows 桌面 AI 助手";
        link.Save();
    }
    static void CopyTree(string src,string dst){
        Directory.CreateDirectory(dst);
        foreach(var file in Directory.GetFiles(src)){
            File.Copy(file,Path.Combine(dst,Path.GetFileName(file)),true);
        }
        foreach(var sub in Directory.GetDirectories(src)){
            CopyTree(sub,Path.Combine(dst,Path.GetFileName(sub)));
        }
    }
    static void RegisterUninstall(string dir,string app,string uninstaller){
        using(var key=Registry.CurrentUser.CreateSubKey(UninstallReg)){
            key.SetValue("DisplayName","浮点 · 通用版");
            key.SetValue("DisplayVersion",AppVersion);
            key.SetValue("Publisher","FloatingPoint");
            key.SetValue("InstallLocation",dir);
            key.SetValue("DisplayIcon",app);
            key.SetValue("UninstallString","\""+uninstaller+"\" --uninstall");
            key.SetValue("NoModify",1,RegistryValueKind.DWord);
            key.SetValue("NoRepair",1,RegistryValueKind.DWord);
        }
    }
    static int RunUninstall(string dir,bool verify){
        if(!verify&&MessageBox.Show("确定卸载「浮点 · 通用版」？\n（对话和录音数据默认保留）","卸载浮点",MessageBoxButtons.OKCancel)!=DialogResult.OK)
            return 1;
        if(!EnsureStopped(dir,verify))return 1;
        bool deleteData=false;
        string dataDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FloatingPoint.Public");
        if(!verify&&Directory.Exists(dataDir)){
            deleteData=MessageBox.Show("是否同时删除本机对话、配置与录音数据？\n目录："+dataDir,"清理用户数据",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }
        if(!verify){
            try{if(File.Exists(DesktopShortcut))File.Delete(DesktopShortcut);}catch{}
            try{if(File.Exists(StartMenuShortcut))File.Delete(StartMenuShortcut);}catch{}
            try{Registry.CurrentUser.DeleteSubKeyTree(UninstallReg,false);}catch{}
            try{
                using(var run=Registry.CurrentUser.OpenSubKey(RunReg,true))
                    if(run!=null)run.DeleteValue("FloatingPoint",false);
            }catch{}
            if(deleteData)try{Directory.Delete(dataDir,true);}catch{}
        }
        string self=Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
        string fullDir=Path.GetFullPath(dir);
        bool inside=self.StartsWith(fullDir+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
        if(Directory.Exists(fullDir)){
            if(!inside){
                Directory.Delete(fullDir,true);
            }else{
                foreach(var entry in Directory.GetFileSystemEntries(fullDir)){
                    if(String.Equals(Path.GetFullPath(entry),self,StringComparison.OrdinalIgnoreCase))continue;
                    try{
                        if(Directory.Exists(entry))Directory.Delete(entry,true);
                        else File.Delete(entry);
                    }catch{}
                }
                Process.Start(new ProcessStartInfo("cmd.exe","/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \""+fullDir+"\""){
                    UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden
                });
            }
        }
        if(!verify)MessageBox.Show("卸载完成。","浮点");
        return 0;
    }
    [STAThread] static int Main(string[] args){
        bool test=args.Length==1&&args[0]=="--verify";
        bool uninstall=args.Length>=1&&args[0]=="--uninstall";
        if(uninstall){
            try{return RunUninstall(InstallDir,false);}
            catch(Exception ex){MessageBox.Show(ex.Message,"卸载失败");return 2;}
        }
        string dir=test?Path.Combine(Path.GetTempPath(),"FloatInstall-"+Guid.NewGuid().ToString("N")):InstallDir;
        if(!test){
            if(MessageBox.Show("安装浮点 "+AppVersion+" 到当前账户并创建快捷方式？","浮点",MessageBoxButtons.OKCancel)!=DialogResult.OK)return 1;
            if(!EnsureStopped(dir,false))return 1;
        }
        string staging=dir+".staging-"+Guid.NewGuid().ToString("N");
        try{
            Directory.CreateDirectory(staging);
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("app.zip"))
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)){
                foreach(var file in zip.Entries){
                    string dst=Path.GetFullPath(Path.Combine(staging,file.FullName));
                    if(!dst.StartsWith(staging+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("非法压缩路径");
                    if(file.Name.Length==0)continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    file.ExtractToFile(dst,true);
                }
            }
            if(!File.Exists(Path.Combine(staging,"浮点.exe"))||!File.Exists(Path.Combine(staging,"native","WebView2Loader.dll")))
                throw new IOException("安装包校验失败");
            CopyTree(staging,dir);
            string app=Path.Combine(dir,"浮点.exe");
            string uninstaller=Path.Combine(dir,"Uninstall.exe");
            string self=Assembly.GetExecutingAssembly().Location;
            if(!String.Equals(Path.GetFullPath(self),Path.GetFullPath(uninstaller),StringComparison.OrdinalIgnoreCase))
                File.Copy(self,uninstaller,true);
            if(!File.Exists(app)||!File.Exists(uninstaller))throw new IOException("安装结果不完整");
            if(test){
                int rc=RunUninstall(dir,true);
                if(rc!=0||Directory.Exists(dir))throw new IOException("卸载校验失败");
                return 0;
            }
            CreateShortcut(DesktopShortcut,app,dir);
            CreateShortcut(StartMenuShortcut,app,dir);
            RegisterUninstall(dir,app,uninstaller);
            if(MessageBox.Show("安装完成，立即打开？","浮点",MessageBoxButtons.YesNo)==DialogResult.Yes)Process.Start(app);
            return 0;
        }catch(Exception ex){
            if(!test)MessageBox.Show(ex.Message,"安装失败");
            return 2;
        }finally{
            try{if(Directory.Exists(staging))Directory.Delete(staging,true);}catch{}
            if(test)try{if(Directory.Exists(dir))Directory.Delete(dir,true);}catch{}
        }
    }
}
