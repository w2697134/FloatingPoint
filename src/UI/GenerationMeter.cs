using System;
using System.Diagnostics;
using System.Windows.Threading;
using System.Collections.Generic;

sealed class GenerationMeter {
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly bool cloud;
    double first=-1,last=-1,thought=-1,answer=-1,units;
    long next;
    readonly Queue<Tuple<double,double>> samples=new Queue<Tuple<double,double>>();
    public GenerationMeter(bool remote){cloud=remote;}
    public void Observe(string part,bool reasoning){
        if(String.IsNullOrEmpty(part))return;
        double t=clock.Elapsed.TotalSeconds;
        if(first<0)first=t;
        if(reasoning&&thought<0&&answer<0)thought=t;
        if(!reasoning&&answer<0)answer=t;
        last=t;
        double weight=0;
        foreach(char c in part)if(!Char.IsLowSurrogate(c))weight+=c<128?.27:.82;
        units+=cloud?weight:Math.Max(1,Math.Round(weight));
        samples.Enqueue(Tuple.Create(t,units));
        while(samples.Count>1&&samples.Peek().Item1<t-4)samples.Dequeue();
    }
    static string Duration(double seconds){
        int s=(int)Math.Max(0,seconds);
        return (s/60).ToString("00")+":"+(s%60).ToString("00");
    }
    public bool Due(){
        if(clock.ElapsedMilliseconds<next)return false;
        next=clock.ElapsedMilliseconds+240;
        return true;
    }
    public string Status(string finished,int tokens,double evalSeconds,out string detail){
        double now=clock.Elapsed.TotalSeconds;
        bool final=finished!=null;
        string state=finished??(first<0?(cloud?"等待云端":"等待模型"):answer<0?"思考中":"回答中");
        double gap=last<0?now:now-last;
        if(!final&&first>=0&&gap>=5)state="等待数据";
        string text=state+"  "+Duration(now);
        detail="总耗时 "+Duration(now);
        if(first<0)return text;
        if(thought>=0){
            string elapsed=Duration((answer>=0?answer:now)-thought);
            detail+=" · 思考 "+elapsed;
            if(!final&&answer<0&&gap<5)text=state+"  "+elapsed;
        }
        bool exact=final&&tokens>0;
        double count=exact?tokens:Math.Max(1,Math.Round(units));
        double rate=0;
        if(final){
            double span=evalSeconds>0?evalSeconds:last-first;
            if(span>0.04)rate=count/span;
        }else if(gap<5&&samples.Count>1){
            var sample=samples.Peek();
            if(now-sample.Item1>=.4)rate=(units-sample.Item2)/(now-sample.Item1);
        }
        text+="   "+(exact?"":"≈")+count.ToString("0")+" tok";
        if(rate>0)text+="   "+(exact&&evalSeconds>0?"":"≈")+rate.ToString("0.0")+" t/s";
        detail+="\n"+(exact?"实际生成":"估算生成")+" "+count.ToString("0")+" tokens（含思考）";
        if(!final&&gap>=5)detail+="\n已 "+(int)gap+" 秒未收到新数据";
        return text;
    }
}
partial class WinHelper {
    GenerationMeter meter;
    void PaintMeter(string state=null){
        if(meter==null)return;
        string detail;
        string line=meter.Status(state,api.GeneratedCount,api.EvalSeconds,out detail);
        ShowProgress(line);
        if(progress!=null)progress.ToolTip=detail;
        if(state==null)return;
        var shown=meter;
        var hide=new DispatcherTimer{Interval=TimeSpan.FromSeconds(7)};
        hide.Tick+=delegate{
            hide.Stop();
            if(meter==shown&&pending==null){
                if(activity==line)ShowProgress("");
                meter=null;
            }
        };
        hide.Start();
    }
}
