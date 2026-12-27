using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

// x64 Windows. The job and its inherited handles are fixed at process creation.
internal sealed class NativeJob : IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct Startup {
        public int size; public IntPtr reserved,desktop,title;
        public int x,y,w,h,cols,rows,fill,flags;
        public short show,extra;public IntPtr bytes,input,output,error,attrs;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Proc {public IntPtr process,thread; public uint pid,tid;}
    [StructLayout(LayoutKind.Sequential)]
    struct Group {public IntPtr sid; public uint attrs;}
    [StructLayout(LayoutKind.Sequential)]
    struct Limits {
        public long user,total;public uint flags;
        public UIntPtr min,max;
        public uint count;public UIntPtr mask;
        public uint priority,schedule;
        public ulong op1,op2,op3,b1,b2,b3;
        public UIntPtr processBytes,jobBytes,peakProcess,peakJob;
    }
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr CreateJobObject(IntPtr security,string name);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetInformationJobObject(IntPtr job,int kind,ref Limits data,int size);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetInformationJobObject(IntPtr job,int kind,ref long data,int size);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool QueryInformationJobObject(IntPtr job,int kind,IntPtr data,int size,IntPtr written);
    [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr job,uint code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h,uint ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h,out uint code);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool InitializeProcThreadAttributeList(IntPtr list,int count,int flags,ref IntPtr bytes);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool UpdateProcThreadAttribute(IntPtr list,int flags,IntPtr key,IntPtr value,IntPtr size,IntPtr prev,IntPtr ret);
    [DllImport("kernel32.dll")] static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool CreateRestrictedToken(IntPtr original,uint flags,int disabled,ref Group group,int del,IntPtr privileges,int restrict,IntPtr groups,out IntPtr token);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool SetTokenInformation(IntPtr token,int kind,ref Group group,int size);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool CreateProcessAsUser(IntPtr token,string exe,StringBuilder line,IntPtr pa,IntPtr ta,bool inherit,uint flags,IntPtr env,string cwd,ref Startup info,out Proc process);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string s,int rev,out IntPtr sd,IntPtr length);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool GetSecurityDescriptorSacl(IntPtr sd,out bool present,out IntPtr acl,out bool def);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)] static extern uint SetNamedSecurityInfo(string path,int kind,uint flags,IntPtr owner,IntPtr group,IntPtr dacl,IntPtr sacl);
    [DllImport("kernel32.dll")]static extern IntPtr LocalFree(IntPtr mem);
    static void Require(bool ok){if(!ok)throw new Win32Exception(Marshal.GetLastWin32Error());}
    internal static void AllowLowWrites(string dir){
        IntPtr sd;
        Require(ConvertStringSecurityDescriptorToSecurityDescriptor("S:(ML;OICI;NW;;;LW)",1,out sd,IntPtr.Zero));
        try{
            bool present,def;IntPtr acl;
            Require(GetSecurityDescriptorSacl(sd,out present,out acl,out def)&&present);
            uint error=SetNamedSecurityInfo(dir,1,0x10,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,acl);
            if(error!=0)throw new Win32Exception((int)error);
        }finally{LocalFree(sd);}
    }
    static IntPtr Sid(string s){
        var id=new SecurityIdentifier(s);
        byte[] b=new byte[id.BinaryLength];id.GetBinaryForm(b,0);
        var mem=Marshal.AllocHGlobal(b.Length);Marshal.Copy(b,0,mem,b.Length);return mem;
    }
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool GetSecurityDescriptorDacl(IntPtr sd,out bool present,out IntPtr acl,out bool def);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool SetTokenInformation(IntPtr token,int kind,ref IntPtr dacl,int size);
    // An elevated token's default ACL can depend on Administrators, which is
    // deny-only in this child. Set only the child's TokenDefaultDacl (6).
    static void SetChildAccess(IntPtr child,SecurityIdentifier user){
        IntPtr sd;
        Require(ConvertStringSecurityDescriptorToSecurityDescriptor("D:(A;;GA;;;SY)(A;;GA;;;"+user.Value+")",1,out sd,IntPtr.Zero));
        try{
            bool present,def;IntPtr acl;
            Require(GetSecurityDescriptorDacl(sd,out present,out acl,out def)&&present&&acl!=IntPtr.Zero);
            Require(SetTokenInformation(child,6,ref acl,IntPtr.Size));
        }finally{LocalFree(sd);}
    }
    IntPtr job,token,handles,attrs;
    bool initialized;
    Proc proc;
    readonly bool agent;

    internal NativeJob():this(false){}
    internal NativeJob(bool forAgent){

        agent=forAgent;
        try{
            job=CreateJobObject(IntPtr.Zero,null);Require(job!=IntPtr.Zero);
            var limits=new Limits{flags=0x2000|0x200|0x400|8,count=12,jobBytes=(UIntPtr)(512u*1024*1024)};
            Require(SetInformationJobObject(job,9,ref limits,Marshal.SizeOf(typeof(Limits))));
            long cpu=5L|(2500L<<32);
            Require(SetInformationJobObject(job,15,ref cpu,8));
            long ui=255;
            Require(SetInformationJobObject(job,4,ref ui,4));
            var admin=new Group{sid=Sid("S-1-5-32-544")};
            var low=new Group{sid=Sid(agent?"S-1-16-8192":"S-1-16-4096"),attrs=32};
            try{
                using(var user=WindowsIdentity.GetCurrent()){
                    Require(CreateRestrictedToken(user.Token,1,1,ref admin,0,IntPtr.Zero,0,IntPtr.Zero,out token));
                    SetChildAccess(token,user.User);
                }
                Require(SetTokenInformation(token,25,ref low,Marshal.SizeOf(typeof(Group))));
            }finally{Marshal.FreeHGlobal(admin.sid);Marshal.FreeHGlobal(low.sid);}
        }catch{Dispose();throw;}
    }
    static string EnvironmentBlock(string exe,string cwd){
        string win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return "LANG=C.UTF-8\0PATH="+Path.GetDirectoryName(exe)+";"+win+"\\System32;"+win+
           "\0SystemRoot="+win+"\0TEMP="+cwd+"\0TMP="+cwd+"\0USERPROFILE="+cwd+"\0WINDIR="+win+"\0\0";
    }
    void Start(string exe,string args,string cwd,AnonymousPipeServerStream input,AnonymousPipeServerStream output,AnonymousPipeServerStream error){
        IntPtr bytes=IntPtr.Zero;InitializeProcThreadAttributeList(IntPtr.Zero,2,0,ref bytes);
        attrs=Marshal.AllocHGlobal(bytes);Require(InitializeProcThreadAttributeList(attrs,2,0,ref bytes));initialized=true;
        var info=new Startup{size=Marshal.SizeOf(typeof(Startup)),flags=0x101,attrs=attrs,
            input=input.ClientSafePipeHandle.DangerousGetHandle(),output=output.ClientSafePipeHandle.DangerousGetHandle(),error=error.ClientSafePipeHandle.DangerousGetHandle()};
        handles=Marshal.AllocHGlobal(32);
        Marshal.Copy(new[]{info.input,info.output,info.error,job},0,handles,4);
        Require(UpdateProcThreadAttribute(attrs,0,(IntPtr)0x20002,handles,(IntPtr)24,IntPtr.Zero,IntPtr.Zero));
        Require(UpdateProcThreadAttribute(attrs,0,(IntPtr)0x2000D,IntPtr.Add(handles,24),(IntPtr)8,IntPtr.Zero,IntPtr.Zero));
        var env=Marshal.StringToHGlobalUni(EnvironmentBlock(exe,cwd));
        try{
            Require(CreateProcessAsUser(token,exe,new StringBuilder("\""+exe+"\" "+args),IntPtr.Zero,IntPtr.Zero,true,
                0x08080400,env,cwd,ref info,out proc));
        }finally{Marshal.FreeHGlobal(env);}
        input.DisposeLocalCopyOfClientHandle();output.DisposeLocalCopyOfClientHandle();error.DisposeLocalCopyOfClientHandle();
    }
    internal class Result {public string stdout,stderr,limit;public uint exit,pid;}
    int bytesRead;
    const int MaxBytes=65536;
    Task<string> Drain(Stream pipe){
        return Task.Factory.StartNew(()=>{
            using(var data=new MemoryStream()){
                var b=new byte[4096];
                try{
                    int n;
                    while((n=pipe.Read(b,0,b.Length))>0){
                        int total=Interlocked.Add(ref bytesRead,n);
                        data.Write(b,0,Math.Max(0,n-Math.Max(0,total-MaxBytes)));
                        if(total>MaxBytes){Kill();break;}
                    }
                }catch(IOException){}
                return Encoding.UTF8.GetString(data.ToArray());
            }
        },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }
    void Kill(){if(job!=IntPtr.Zero)TerminateJobObject(job,1);}
    internal Result Execute(string exe,string args,string cwd,string stdin,int ms,CancellationToken cancel){
        using(var input=new AnonymousPipeServerStream(PipeDirection.Out,HandleInheritability.Inheritable))
        using(var output=new AnonymousPipeServerStream(PipeDirection.In,HandleInheritability.Inheritable))
        using(var error=new AnonymousPipeServerStream(PipeDirection.In,HandleInheritability.Inheritable)){
            cancel.ThrowIfCancellationRequested();
            Start(exe,args,cwd,input,output,error);
            using(cancel.Register(Kill)){
                var stdout=Drain(output);var stderr=Drain(error);
                var write=Task.Factory.StartNew(()=>{
                    try{var b=Encoding.UTF8.GetBytes(stdin);input.Write(b,0,b.Length);}catch(IOException){}finally{input.Close();}
                },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
                uint wait=WaitForSingleObject(proc.process,(uint)ms);
                Kill(); // Also remove children left behind after a normal parent exit.
                WaitForSingleObject(proc.process,1500);
                WaitForTree();
                if(!Task.WaitAll(new Task[]{stdout,stderr,write},2000))throw new IOException("管道关闭超时");
                cancel.ThrowIfCancellationRequested();
                uint exit;Require(GetExitCodeProcess(proc.process,out exit));
                return new Result{pid=proc.pid,exit=exit,stdout=stdout.Result,stderr=stderr.Result,
                    limit=bytesRead>MaxBytes?"输出超过 64 KiB":wait==258?"超时（"+ms/1000+" 秒）":wait!=0?"进程等待失败":null};
            }
        }
    }
    void WaitForTree(){
        IntPtr p=Marshal.AllocHGlobal(48);
        try{
            for(int i=0;i<150;i++){
                Require(QueryInformationJobObject(job,1,p,48,IntPtr.Zero));
                if(Marshal.ReadInt32(p,40)==0)return;
                Thread.Sleep(10);
            }
            throw new IOException("进程树清理超时");
        }finally{Marshal.FreeHGlobal(p);}
    }
    public void Dispose(){
        Kill();
        if(initialized)DeleteProcThreadAttributeList(attrs);
        if(handles!=IntPtr.Zero)Marshal.FreeHGlobal(handles);
        if(attrs!=IntPtr.Zero)Marshal.FreeHGlobal(attrs);
        foreach(var h in new[]{proc.thread,proc.process,token,job})if(h!=IntPtr.Zero)CloseHandle(h);
        job=IntPtr.Zero;
    }
}
