using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static class LocalCompiler {
    const int CompileMs=15000,SampleMs=3000;
    static readonly CancellationTokenSource lifetime=new CancellationTokenSource();
    static readonly object gate=new object();
    static int active;
    internal static void StopAll(){
        lifetime.Cancel();
        lock(gate){
            var timer=Stopwatch.StartNew();
            while(active>0&&timer.ElapsedMilliseconds<4000)Monitor.Wait(gate,50);
        }
    }
    internal static string Find(string tool){
        string bin=tool+".exe";
        var choices=new List<string>();
        if(tool=="javac"||tool=="java"){
            string home=Environment.GetEnvironmentVariable("JAVA_HOME");
            if(!String.IsNullOrEmpty(home))choices.Add(Path.Combine(home,"bin"));
        }
        foreach(var path in (Environment.GetEnvironmentVariable("PATH")??"").Split(';'))choices.Add(path.Trim().Trim('"'));
        if(tool=="python"){
            string pyRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Python");
            try{
                if(Directory.Exists(pyRoot)){
                    var dirs=Directory.GetDirectories(pyRoot,"Python3*");
                    Array.Sort(dirs,(a,b)=>StringComparer.OrdinalIgnoreCase.Compare(b,a));
                    choices.AddRange(dirs);
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        foreach(var dir in choices){
            if(dir.Length<3||dir[1]!=':'||dir[2]!='\\'||dir.IndexOf("\\WindowsApps",StringComparison.OrdinalIgnoreCase)>=0)continue;
            try{var file=Path.Combine(dir,bin);if(File.Exists(file))return Path.GetFullPath(file);}catch(ArgumentException){}
        }
        return null;
    }
    static CodeCheck.Report Skip(string reason){
        return new CodeCheck.Report{error=reason,skip=true};
    }
    static NativeJob.Result Execute(string exe,string args,string cwd,string input,int timeout,CancellationToken token,RunLog log,string stage){
        using(var job=new NativeJob()){
            var clock=Stopwatch.StartNew();
            var r=job.Execute(exe,args,cwd,input,timeout,token);
            log.Add(stage+" · PID "+r.pid,clock.ElapsedMilliseconds+" ms · "+(r.limit??"退出码 "+r.exit));
            return r;
        }
    }
    static string Diagnostics(NativeJob.Result r){
        string msg=(r.stderr.Length>0?r.stderr:r.stdout).Trim();
        if(msg.Length==0)return "退出码 "+r.exit;
        return msg.Length>2048?msg.Substring(0,2048):msg;
    }
    static void RemoveTree(string dir){
        // Never follow a junction or symlink created by a program.
        if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0){
            foreach(var child in Directory.EnumerateFileSystemEntries(dir)){
                var flags=File.GetAttributes(child);
                if((flags&FileAttributes.Directory)!=0)RemoveTree(child);
                else{
                    if((flags&(FileAttributes.ReadOnly|FileAttributes.ReparsePoint))==FileAttributes.ReadOnly)
                        File.SetAttributes(child,FileAttributes.Normal);
                    File.Delete(child);
                }
            }
        }
        Directory.Delete(dir,false);
    }
    static void Clean(string dir){
        for(int attempt=0;attempt<8;attempt++){
            try{if(Directory.Exists(dir))RemoveTree(dir);return;}
            catch(Exception e){if(attempt==7)RunLog.Error("验证目录清理失败",e);else Thread.Sleep(60);}
        }
    }
    static CodeCheck.Report Run(CodeCheck.Plan plan,string code,CancellationToken token,RunLog log,IProgress<string> stage,Func<string,string> resolve){
        string compiler,args,source,runArgs="",runtime=null,language;
        switch(plan.lang){
            case "java":
                language="Java";source="Main.java";compiler="javac";
                args="-J-Dstderr.encoding=UTF-8 -J-Dstdout.encoding=UTF-8 -J-Xmx192m -J-XX:ActiveProcessorCount=1 -J-XX:+UseSerialGC -J-XX:-UsePerfData -encoding UTF-8 -proc:none Main.java";
                runArgs="-Xmx128m -XX:ActiveProcessorCount=1 -XX:+UseSerialGC -XX:-UsePerfData -Dfile.encoding=UTF-8 -Dstdin.encoding=UTF-8 -Dstdout.encoding=UTF-8 -Dstderr.encoding=UTF-8 -cp . Main";break;
            case "python":
                language="Python";source="main.py";compiler="python";
                args="-I -S -X utf8 -m py_compile main.py";runArgs="-I -S -B -X utf8 main.py";break;
            case "c":
                language="C";source="main.c";compiler="gcc";args="-std=c17 -static main.c -o program.exe -lm";break;
            case "cpp":
                language="C++";source="main.cpp";compiler="g++";args="-std=c++17 -static main.cpp -o program.exe";break;
            default:return Skip("语言不支持");
        }
        string exe=resolve(compiler);
        if(exe==null)return Skip("未找到 "+compiler+".exe");
        if(plan.lang=="java"){
            runtime=Path.Combine(Path.GetDirectoryName(exe),"java.exe");
            if(!File.Exists(runtime))return Skip("JDK 缺少 java.exe");
        }else if(plan.lang=="python")runtime=exe;
        token.ThrowIfCancellationRequested();
        string dir=Path.Combine(Path.GetTempPath(),"FloatCheck-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            NativeJob.AllowLowWrites(dir);
            File.WriteAllText(Path.Combine(dir,source),code,new UTF8Encoding(false));
            stage.Report("正在编译 "+language+" 代码");
            var build=Execute(exe,args,dir,"",CompileMs,token,log,compiler);
            token.ThrowIfCancellationRequested();
            if(build.limit!=null)return new CodeCheck.Report{error="编译"+build.limit,limit=true};
            if(build.exit==0xC0000142u)return Skip(compiler+".exe 初始化失败（0xC0000142）");
            if(build.exit!=0)return new CodeCheck.Report{error="编译失败 "+Diagnostics(build)};
            var outputs=new List<string>();
            for(int i=0;i<plan.tests.Length;i++){
                token.ThrowIfCancellationRequested();
                string label="用例 "+(i+1);
                stage.Report("正在运行样例 "+(i+1)+" / "+plan.tests.Length);
                string cwd=Path.Combine(dir,Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(cwd);NativeJob.AllowLowWrites(cwd);
                if(plan.lang=="java"){
                    foreach(string file in Directory.GetFiles(dir,"*.class"))
                        File.Copy(file,Path.Combine(cwd,Path.GetFileName(file)));
                }else{
                    string file=plan.lang=="python"?source:"program.exe";
                    File.Copy(Path.Combine(dir,file),Path.Combine(cwd,file));
                }
                var r=Execute(runtime??Path.Combine(cwd,"program.exe"),runArgs,cwd,plan.tests[i][0],SampleMs,token,log,label);
                if(r.exit==0xC0000142u)return Skip("程序初始化失败（0xC0000142）");
                if(r.limit!=null||r.exit!=0)return new CodeCheck.Report{limit=r.limit!=null,
                    error=label+" "+(r.limit??"运行失败 "+Diagnostics(r)),results=outputs.ToArray(),partial=r.stdout};
                outputs.Add(r.stdout);
            }
            return new CodeCheck.Report{results=outputs.ToArray()};
        }finally{Clean(dir);}
    }
    internal static async Task<CodeCheck.Report> Check(CodeCheck.Plan plan,string source,CancellationToken cancel,RunLog log,Action<string> progress,Func<string,string> resolve=null){
        bool reporting=true;
        var stages=new Progress<string>(s=>{if(reporting&&!cancel.IsCancellationRequested&&progress!=null)progress(s);});
        using(var linked=CancellationTokenSource.CreateLinkedTokenSource(cancel,lifetime.Token)){
            var token=linked.Token;
            try{
                return await Task.Run(()=>{
                    lock(gate){token.ThrowIfCancellationRequested();active++;}
                    try{return Run(plan,source,token,log,stages,resolve??Find);}
                    finally{lock(gate){active--;Monitor.PulseAll(gate);}}
                },token);
            }catch(OperationCanceledException){throw;}
            catch(Exception e){
                log.Failure("本地验证环境异常",e);
                var native=e as Win32Exception;
                return Skip(native!=null?"本机工具启动失败 · "+native.NativeErrorCode:"本地验证环境异常 · "+e.GetType().Name);
            }finally{reporting=false;}
        }
    }
}
