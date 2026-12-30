using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// Only consumes the clipboard snapshot taken by an explicit typing shortcut.
internal sealed class TypeProfile {
    public int speed=3000;
    public bool human=true,keys=true,code=true;
    public TypeProfile Copy(){return (TypeProfile)MemberwiseClone();}
    public void Load(IEnumerable<string> lines){
        foreach(var row in lines){
            var pair=row.Split('=');
            if(pair.Length!=2)continue;
            int value;
            if(!int.TryParse(pair[1],out value))continue;
            switch(pair[0].Trim()){
                case "cpm": speed=Math.Max(30,Math.Min(value,6000));break;
                case "keys":keys=value==1;break;
                case "human":human=value==1;break;
                case "code":code=value==1;break;
            }
        }
    }
    public string Serialize(){
        return String.Format("cpm={0}\nhuman={1}\nkeys={2}\ncode={3}",speed,human?1:0,keys?1:0,code?1:0);
    }
    public string Prepare(string raw){
        string text=raw.Replace("\r\n","\n").Replace('\r','\n');
        if(!code)return text;
        var lines=new List<string>(text.Split('\n'));
        bool python=false;
        int last=lines.Count-1;
        while(last>0&&String.IsNullOrWhiteSpace(lines[last]))last--;
        if(last>0&&lines[0].Trim().StartsWith("```")&&lines[last].Trim()=="```"){
            python=lines[0].Trim().ToLowerInvariant().StartsWith("```py");
            lines.RemoveRange(last,lines.Count-last);lines.RemoveAt(0);
        }
        // Editors with auto-indent add indentation after Enter. Preserve Python blocks.
        if(!python)for(int i=0;i<lines.Count;i++)lines[i]=lines[i].TrimStart(' ','\t','　');
        return String.Join("\n",lines);
    }
}
internal static class ClipboardTyper {
    // Win64 INPUT union: KEYBDINPUT starts at offset 8.
    [StructLayout(LayoutKind.Explicit,Size=40)]
    internal struct Stroke {
        [FieldOffset(0)] public uint kind;
        [FieldOffset(8)] public ushort key;
        [FieldOffset(10)] public ushort scan;
        [FieldOffset(12)] public uint flags;
    }
    [DllImport("user32.dll")]static extern uint SendInput(uint count,Stroke[] events,int bytes);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")]static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]static extern short GetKeyState(int key);
    [DllImport("user32.dll")]static extern short VkKeyScanExW(char c,IntPtr layout);
    [DllImport("user32.dll")]static extern uint MapVirtualKeyExW(uint key,uint mode,IntPtr layout);
    [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint thread,ref Gui info);
    [DllImport("user32.dll")]static extern IntPtr GetShellWindow();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder text,int capacity);
    [StructLayout(LayoutKind.Sequential)]
    struct Gui {
        public int size,flags;
        public IntPtr active,focus,capture,menu,move,caret;
        public int l,t,r,b;
    }
    internal sealed class Target {
        internal IntPtr window,focus,layout;
        internal uint thread;
        internal bool caps;
        public bool Same(){
            if(window!=GetForegroundWindow())return false;
            var g=new Gui{size=Marshal.SizeOf(typeof(Gui))};
            return GetGUIThreadInfo(thread,ref g)&&focus==g.focus;
        }
    }
    public static Target Current(){
        var h=GetForegroundWindow();
        if(h==IntPtr.Zero||h==GetShellWindow())return null;
        uint pid;uint tid=GetWindowThreadProcessId(h,out pid);
        if(tid==0||pid==Process.GetCurrentProcess().Id)return null;
        var name=new StringBuilder(128);GetClassName(h,name,128);
        switch(name.ToString()){
            case "Progman":case "WorkerW":case "Shell_TrayWnd":case "Shell_SecondaryTrayWnd":
            case "NotifyIconOverflowWindow":case "MultitaskingViewFrame":return null;
        }
        var g=new Gui{size=Marshal.SizeOf(typeof(Gui))};
        if(!GetGUIThreadInfo(tid,ref g)||g.focus==IntPtr.Zero)return null;
        return new Target{window=h,thread=tid,focus=g.focus,layout=GetKeyboardLayout(tid),caps=(GetKeyState(20)&1)!=0};
    }
    static void Pair(List<Stroke> seq,ushort scan,uint flags){
        seq.Add(new Stroke{kind=1,scan=scan,flags=flags});
        seq.Add(new Stroke{kind=1,scan=scan,flags=flags|2});
    }
    internal static Stroke[] Encode(string unit,bool keys,IntPtr layout,bool caps){
        var seq=new List<Stroke>(4);
        char c=unit[0];
        if(c=='\n'||c=='\t')Pair(seq,(ushort)(c=='\n'?28:15),8);
        else{
            int vk=keys&&unit.Length==1?VkKeyScanExW(c,layout):-1;
            int scan=vk>=0&&(vk&0x600)==0?(int)MapVirtualKeyExW((uint)(vk&255),0,layout):0;
            bool shift=((vk&256)!=0)^(caps&&Char.IsLetter(c));
            if(scan==0||scan>255){
                foreach(char value in unit)Pair(seq,value,4);
            }else{
                if(shift)seq.Add(new Stroke{kind=1,scan=42,flags=8});
                Pair(seq,(ushort)scan,8);
                if(shift)seq.Add(new Stroke{kind=1,scan=42,flags=10});
            }
        }
        return seq.ToArray();
    }
    // Pairing can happen on the opener or on a later Enter. Intercept only
    // the opener in code mode and always emit the supplied closing braces.
    internal static Stroke[] EncodeForTyping(string unit,TypeProfile profile,IntPtr layout,bool caps){
        var key=Encode(unit,profile.keys,layout,caps);
        if(!profile.code||unit!="{")return key;

        // A digit to the right prevents both immediate pairing and Ace's deferred
        // close-on-Enter. Remove the digit in the same SendInput batch. Never
        // discard a trailing brace or send Delete into the rest of the document.
        const uint unicode=4,scan=8,extended=1;
        var seq=new List<Stroke>(key.Length+8);
        Pair(seq,'0',unicode);
        Pair(seq,0x4b,scan|extended); // Left
        seq.AddRange(key);
        Pair(seq,0x4d,scan|extended); // Right
        Pair(seq,0x0e,scan); // Backspace over the temporary digit
        return seq.ToArray();
    }
    static bool Modified(){
        return GetAsyncKeyState(16)<0||GetAsyncKeyState(17)<0||GetAsyncKeyState(18)<0||GetAsyncKeyState(91)<0||GetAsyncKeyState(92)<0;
    }
    public static string Run(Target target,string text,TypeProfile profile,CancellationToken stop,int trigger,Action<int> progress){
        var clock=Stopwatch.StartNew();
        while(Modified()||(trigger!=0&&GetAsyncKeyState(trigger)<0)){
            if(stop.WaitHandle.WaitOne(12)||clock.ElapsedMilliseconds>5000)return "已停止";
        }
        return Play(text,profile,stop,target.Same,unit=>{
            // Wait for the full stop chord before sending another character.
            var held=Stopwatch.StartNew();
            while(Modified()){
                if(stop.WaitHandle.WaitOne(10)||!target.Same()||held.ElapsedMilliseconds>5000)return false;
            }
            var keys=EncodeForTyping(unit,profile,target.layout,target.caps);
            return target.Same()&&!stop.IsCancellationRequested&&SendInput((uint)keys.Length,keys,40)==keys.Length;
        },progress);
    }
    // Randomize the rate, not its reciprocal. Punctuation follows the same range.
    internal static double IntervalMs(TypeProfile profile,double sample){
        double rate=Math.Max(30,Math.Min(6000,profile.speed));
        if(profile.human)rate*=1+(sample-.5)*.4;
        return 60000.0/rate;
    }

    // At 6000 cpm the whole range falls below a typical 15.6 ms system tick.
    // Keep the timer local to this job and wake immediately for cancellation.
    sealed class KeyTimer:WaitHandle {
        [DllImport("kernel32.dll",EntryPoint="CreateWaitableTimerExW",ExactSpelling=true)]
        static extern Microsoft.Win32.SafeHandles.SafeWaitHandle CreateTimer(IntPtr attr,IntPtr name,uint flags,uint access);
        [DllImport("kernel32.dll",ExactSpelling=true)]
        static extern bool SetWaitableTimer(Microsoft.Win32.SafeHandles.SafeWaitHandle timer,ref long due,int period,IntPtr callback,IntPtr state,bool resume);
        readonly WaitHandle[] signals;
        public KeyTimer(CancellationToken stop){
            const uint highResolution=2,modifyAndWait=0x00100002;
            SafeWaitHandle=CreateTimer(IntPtr.Zero,IntPtr.Zero,highResolution,modifyAndWait);
            signals=new WaitHandle[]{stop.WaitHandle,this};
        }
        internal bool Elapsed(double ms){
            long due=-(long)Math.Ceiling(ms*TimeSpan.TicksPerMillisecond);
            if(!SafeWaitHandle.IsInvalid&&SetWaitableTimer(SafeWaitHandle,ref due,0,IntPtr.Zero,IntPtr.Zero,false))
                return WaitAny(signals)==1;
            return !signals[0].WaitOne((int)Math.Ceiling(ms));
        }
    }
    internal static string Play(string text,TypeProfile opt,CancellationToken stop,Func<bool> focused,Func<string,bool> emit,Action<int> progress){
        var timer=Stopwatch.StartNew();long last=-100;
        var random=opt.human?new Random():null;
        var it=StringInfo.GetTextElementEnumerator(text);
        using(var pacing=new KeyTimer(stop)){
            while(it.MoveNext()){
                if(stop.IsCancellationRequested||!focused())return "已停止";
                string unit=it.GetTextElement();
                if(!emit(unit))return stop.IsCancellationRequested||!focused()?"已停止":"输入中断";
                // Never catch up a stalled editor by sending a burst of characters.
                double next=timer.Elapsed.TotalMilliseconds+IntervalMs(opt,random==null ? .5 : random.NextDouble());
                int n=it.ElementIndex+unit.Length;
                if(timer.ElapsedMilliseconds-last>=50||n==text.Length){progress((int)(n*100L/text.Length));last=timer.ElapsedMilliseconds;}
                if(n==text.Length)return "已完成";
                double remaining;
                while((remaining=next-timer.Elapsed.TotalMilliseconds)>0)
                    if(!pacing.Elapsed(remaining))return "已停止";
            }
        }
        return "已完成";
    }
}
