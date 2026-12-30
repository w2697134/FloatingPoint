using System.Linq;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Collections.Generic;

sealed class TestTransport:HttpMessageHandler{
    public string reply,request;public int requests;
    public string errorOnce;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct){
        requests++;request=r.Content==null?r.RequestUri.AbsolutePath:await r.Content.ReadAsStringAsync();
        if(errorOnce!=null){
            var message=errorOnce;errorOnce=null;
            return new HttpResponseMessage(HttpStatusCode.BadRequest){Content=new StringContent(message)};
        }
        return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(reply)};
    }
}
class ProductTests {
    [STAThread] static int Main(){ChatLibraries.Init();return new WinHelper().Run();}
}
partial class WinHelper{
    int assertions;
    void Check(bool pass,string name){
        if(!pass)throw new Exception(name);
        assertions++;
    }
    async Task CodeChecks(){
        string candidate="```python\nprint(int(input())*2)\n```";
        string plan="输入样例\n2\n\n输出样例\n4";
        string sample="{\"samples\":[{\"input\":[\"2\"],\"output\":[\"4\"]}]}";
        var ok=CodeCheck.Samples("随便说点什么\r\n2\r\n结果\r\n4\r\n说明","python",sample);
        Check(ok!=null&&ok.tests.Length==1&&ok.tests[0][0]=="2","verbatim data only");
        Check(CodeCheck.Samples("2 \n4","c",sample)==null,"spaces preserved");
        Check(CodeCheck.Samples("2\n40","c",sample)==null,"reject partial line");
        Check(CodeCheck.Samples("2\n5","java",sample)==null,"reject invented result");
        Check(CodeCheck.Samples("4\n2","java",sample)==null,"reject reversed order");
        Check(CodeCheck.Samples("2\n4","c","invalid")==null,"bad json");
        var multi=CodeCheck.Samples("a\r\n b\r\nc\r\n2\r\n4","c","{\"samples\":[{\"input\":[\"a\",\" b\"],\"output\":[\"c\"]},{\"input\":[\"2\"],\"output\":[\"4\"]}]}");
        Check(multi!=null&&multi.tests.Length==2&&multi.tests[0][0]=="a\r\n b","exact CRLF multiple samples");
        var noInput=CodeCheck.Samples("无需输入\n输出示例\n中文","java","{\"samples\":[{\"input\":[],\"output\":[\"中文\"]}]}");
        Check(noInput!=null&&noInput.tests[0][0]==""&&noInput.tests[0][1]=="中文","empty stdin");
        var tool=new CodeCheck{Extract=audit=>Task.FromResult(sample)};
        int count=0;
        tool.Run=(p,code,ct)=>{
            if(p.tests.Length==0)return Task.FromResult(new CodeCheck.Report{results=new string[0]});
            Check(p.tests[0][1]=="4","expected fixed");
            return Task.FromResult(new CodeCheck.Report{results=new[]{++count==1?"6":"4\n"}});
        };
        string result=await tool.Verify(plan,candidate.Replace("*2","*3"),err=>Task.FromResult(candidate),CancellationToken.None);
        Check(result==candidate&&count==2&&tool.Status.Contains("通过 1"),"automatic repair");
        var entry=RunLog.Recent().Find(x=>x.key==tool.Log.id);
        Check(entry.state=="通过","summary follows latest retry");
        var trace=String.Join("|",RunLog.Read(entry));
        Check(trace.Contains("第 1 轮 · 用例 1 · 不匹配")&&trace.Contains("第 2 轮 · 用例 1 · 通过")&&trace.Contains("自动修正")&&trace.Contains("实际"),"repair trace");
        Check(!trace.Contains("print(int"),"no raw code in trace");
        Check(CodeCheck.Candidate("你好")==null&&CodeCheck.Candidate(candidate)==candidate,"route code only");
        var uncertain=new CodeCheck{Extract=audit=>Task.FromResult(audit?"{}":sample)};
        uncertain.Run=(p,code,ct)=>Task.FromResult(new CodeCheck.Report{results=p.tests.Length==0?new string[0]:new[]{"9"}});
        int attempts=0;
        await uncertain.Verify(plan,candidate,e=>{attempts++;return Task.FromResult(candidate);},CancellationToken.None);
        Check(attempts==0&&uncertain.Status.Contains("待确认"),"disputed example never drives repair");
        tool.Run=(p,code,ct)=>Task.FromResult<CodeCheck.Report>(null);
        await tool.Verify(plan,candidate,m=>Task.FromResult(""),CancellationToken.None);
        Check(tool.Status.StartsWith("样例未测"),"runner unavailable");
        if(Environment.GetEnvironmentVariable("FLOAT_VERIFY")=="1"){
            var handler=new TestTransport();
            var client=new LocalChat(new HttpClient(handler));
            handler.reply=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new{message=new{content=candidate},done=true})+"\n";
            await client.Ask("写一个 Python 程序",CancellationToken.None,16,"fixture-local","off",s=>{});
            Check(handler.requests==2&&client.Verification=="语法检查通过 · 样例未测","compile despite invalid sample response");
            await client.Ask(plan,CancellationToken.None,16,"fixture-local","off",s=>{});
            Check(handler.requests==4&&client.Verification=="语法检查通过 · 样例未测"&&handler.request.Contains("format"),"schema on extraction");
            var compiler=new CodeCheck{Extract=audit=>Task.FromResult("incorrect")};
            var javaplan=new CodeCheck.Plan{lang="java",tests=new[]{new[]{"","我点点点"}}};
            var init=await compiler.Run(javaplan,"public class Main {public static void main(String[] a){System.out.println(\"我点点点\");}}",CancellationToken.None);
            Check(!init.skip&&init.error==null&&init.results[0].TrimEnd()=="我点点点","Java empty stdin and UTF-8");
            var invalid=await compiler.Run(javaplan,"class Main { int v=missing; }",CancellationToken.None);
            Check(!invalid.skip&&invalid.error.Contains("missing")&&!invalid.error.Contains("�"),"UTF-8 compiler diagnostics");
            int fixes=0;
            string src="```java\npublic class Main { public static void main(String[] a){ System.out.println(7); } }\n```";
            await compiler.Verify("Java",src.Replace("7);","7)"),e=>{fixes++;return Task.FromResult(src);},CancellationToken.None);
            Check(fixes==1&&compiler.Status=="编译通过 · 样例未测 · 修正 1 次","compile repair without sample: "+compiler.Status+" ("+fixes+")");
            var steps=new List<string>();
            var real=new CodeCheck{Stage=steps.Add,Extract=audit=>Task.FromResult(sample)};
            await real.Verify(plan,candidate,m=>Task.FromResult(""),CancellationToken.None);
            Check(real.Status.StartsWith("通过"),"isolated python");
            var crashed=await real.Run(new CodeCheck.Plan{lang="python",tests=new[]{new[]{"0","0"},new[]{"1","1"}}},
                "n=int(input());print(n,flush=True);raise SystemExit(n)",CancellationToken.None);
            Check(crashed.results.Length==1&&crashed.partial.Trim()=="1"&&crashed.error.StartsWith("用例 2"),"preserve results on error");
            Check(steps.Contains("正在编译 Python 代码")&&steps.Contains("正在运行样例 1 / 1"),"native runner events");
        }
    }
    async Task NativeLimits(){
        var p=new CodeCheck.Plan{lang="python",tests=new[]{new[]{"1","1"}}};
        var test=new CodeCheck();
        var tooLong=await test.Run(p,"print('A'*200000)",CancellationToken.None);
        Check(tooLong.limit&&tooLong.partial.Length<=65536&&tooLong.error.Contains("输出超过"),"bounded stdout");
        var flood=await test.Run(p,"import sys\nsys.stderr.write('z'*200000)",CancellationToken.None);
        Check(flood.limit&&flood.error.Contains("输出超过"),"bounded stderr");
        var memory=await test.Run(p,"print(len(bytearray(550*1024*1024)))",CancellationToken.None);
        Check(memory.error!=null&&memory.error.Contains("MemoryError"),"512 MiB commit limit");
        test.Run=(plan,code,ct)=>LocalCompiler.Check(plan,code,ct,new RunLog(),null,tool=>null);
        foreach(var lang in new[]{"java","c","cpp","python"}){
            string value=await test.Verify("empty","```"+lang+"\nabc\n```",m=>Task.FromResult(""),CancellationToken.None);
            Check(test.Status.StartsWith("样例未测")&&test.Status.Contains("未找到"),"missing "+lang);
        }
        Console.WriteLine("Output, memory and missing-tool checks passed");
        foreach(bool shutdown in new[]{false,true}){
            using(var cancel=new CancellationTokenSource()){
                string marker="test-"+Guid.NewGuid().ToString("N")+".txt";
                string src="import os,sys,subprocess,time\np=subprocess.Popen([sys.executable,'-I','-S','-c','import time;time.sleep(60)'])\nopen('../"+marker+"','w').write(str(os.getpid())+' '+str(p.pid))\ntime.sleep(60)";
                var task=LocalCompiler.Check(p,src,cancel.Token,new RunLog(),null);
                string path=null;
                for(int i=0;i<160&&!task.IsCompleted&&path==null;i++){
                    await Task.Delay(35);
                    foreach(string temp in Directory.GetDirectories(Path.GetTempPath(),"FloatCheck-*")){
                        var f=Path.Combine(temp,marker);
                        if(File.Exists(f)&&new FileInfo(f).Length>2){path=f;break;}
                    }
                }
                Check(path!=null,"running child pair");
                string[] ids=File.ReadAllText(path).Split(' ');
                if(shutdown)LocalCompiler.StopAll();else cancel.Cancel();
                bool stopped=false;
                try{await task;}catch(OperationCanceledException){stopped=true;}
                Check(stopped&&!Directory.Exists(Path.GetDirectoryName(path)),"cancel cleans workspace");
                foreach(var id in ids){
                    bool gone;
                    try{using(var proc=System.Diagnostics.Process.GetProcessById(int.Parse(id)))gone=proc.HasExited;}
                    catch(ArgumentException){gone=true;}
                    Check(gone,"child terminated "+id);
                }
                Console.WriteLine((shutdown?"Shutdown":"Cancel")+" cleaned "+String.Join(" ",ids));
            }
        }
    }
    async Task TypingRateChecks(){
        var p=new TypeProfile();
        var random=new Random(512);
        foreach(int rate in new[]{30,80,3000,6000}){
            p.speed=rate;p.human=true;
            double min=rate*.8,max=rate*1.2;
            Check(Math.Abs(60000/ClipboardTyper.IntervalMs(p,0)-min)<1e-6&&
                Math.Abs(60000/ClipboardTyper.IntervalMs(p,1)-max)<1e-6,"human rate endpoints "+rate);
            double lo=max,hi=min;
            for(int i=0;i<25000;i++){
                double v=60000/ClipboardTyper.IntervalMs(p,random.NextDouble());
                lo=Math.Min(lo,v);hi=Math.Max(hi,v);
            }
            Check(lo>=min&&hi<=max&&hi-lo>rate*.39,"bounded random rates "+rate);
            p.human=false;
            Check(ClipboardTyper.IntervalMs(p,0)==60000.0/rate&&ClipboardTyper.IntervalMs(p,1)==60000.0/rate,"constant speed "+rate);
        }
        p.human=true;
        var content=String.Concat(Enumerable.Repeat("Aa中文😀，。\n\t42!",24));
        var typed=new System.Text.StringBuilder();
        var progress=new List<int>();
        var clock=System.Diagnostics.Stopwatch.StartNew();
        var gaps=new List<double>();double last=0;
        var status=await Task.Run(()=>ClipboardTyper.Play(content,p,CancellationToken.None,()=>true,x=>{
            double now=clock.Elapsed.TotalMilliseconds;
            if(typed.Length>0)gaps.Add(now-last);
            typed.Append(x);
            if(typed.Length==10)Thread.Sleep(75);
            last=clock.Elapsed.TotalMilliseconds;
            return true;
        },n=>progress.Add(n)));
        Check(status=="已完成"&&content==typed.ToString(),"unicode, punctuation and newlines preserved");
        Check(progress.SequenceEqual(progress.OrderBy(x=>x))&&progress.Last()==100,"monotonic progress");
        Check(gaps.Min()>=60000.0/7200-.08,"no catch-up burst");
        Console.WriteLine("CPM 6000: {0} intervals, min {1:F2} ms, median {2:F2} ms, mean {3:F2} ms",gaps.Count,gaps.Min(),gaps.OrderBy(x=>x).ElementAt(gaps.Count/2),gaps.Average());
        using(var stop=new CancellationTokenSource()){
            p.speed=30;int count=0;clock.Restart();
            status=await Task.Run(()=>ClipboardTyper.Play("ab",p,stop.Token,()=>true,x=>{count++;stop.CancelAfter(40);return true;},n=>{}));
            Check(status=="已停止"&&count==1&&clock.ElapsedMilliseconds<1200,"interrupt long random wait");
        }
        p.speed=6000;int sent=0;
        Check(ClipboardTyper.Play("abc",p,CancellationToken.None,()=>sent==0,x=>{sent++;return true;},n=>{})=="已停止"&&sent==1,"human typing stops on focus change");
    }
    void BlockTypingChecks(){
        var p=new TypeProfile{code=true,keys=false};
        string sample=p.Prepare("class Main {\r\n  void run(){\r\n    print(\"{test}\");\r\n  }\r\n}");
        foreach(string mode in new[]{"plain","immediate","onEnter"}){
            // Replay the actual scan codes with existing text on both sides.
            string value="prefix\n\nsuffix";int at=7;bool deferred=false;
            for(int i=0;i<sample.Length;i++){
                var strokes=ClipboardTyper.EncodeForTyping(sample[i].ToString(),p,IntPtr.Zero,false);
                foreach(var k in strokes){
                    if((k.flags&2)!=0)continue;
                    if(k.flags==9&&k.scan==0x4b){at--;continue;}
                    if(k.flags==9&&k.scan==0x4d){at++;continue;}
                    if(k.flags==8&&k.scan==14){
                        Check(value[at-1]=='0',"only remove our temporary digit");
                        value=value.Remove(--at,1);continue;
                    }
                    char ch=k.flags==8&&k.scan==28?'\n':(char)k.scan;
                    if(deferred&&ch=='\n')value=value.Insert(at,"\n}");
                    bool opener=ch=='{'&&value[at]=='\n';
                    deferred=opener&&mode=="onEnter";
                    if(opener&&mode=="immediate")value=value.Insert(at,"}");
                    value=value.Insert(at++,ch.ToString());
                }
            }
            Check(value=="prefix\n"+sample+"\nsuffix"&&at==7+sample.Length,"exact nested braces "+mode);
        }
        foreach(bool keys in new[]{true,false}){
            p.keys=keys;p.code=true;
            var original=ClipboardTyper.Encode("{",keys,IntPtr.Zero,false);
            foreach(string unit in new[]{"}","[",")","😀","0","\n"})
                Check(ClipboardTyper.Encode(unit,keys,IntPtr.Zero,false).SequenceEqual(ClipboardTyper.EncodeForTyping(unit,p,IntPtr.Zero,false)),"non-opener untouched");
            var batch=ClipboardTyper.EncodeForTyping("{",p,IntPtr.Zero,false);
            Check(batch.Length==original.Length+8&&batch.Skip(4).Take(original.Length).SequenceEqual(original),"single guarded key batch");
            p.code=false;
            Check(original.SequenceEqual(ClipboardTyper.EncodeForTyping("{",p,IntPtr.Zero,false)),"ordinary typing untouched");
        }
        Console.WriteLine("Code input OK: nested blocks, immediate/deferred pairing, plain text and surrounding content");
    }
    async Task TypingToolChecks(){
        BlockTypingChecks();
        await TypingRateChecks();
        var p=new TypeProfile();
        p.Load(new[]{"cpm=3000","keys=1","human=1","code=1"});
        Check(p.speed==3000&&p.keys&&p.code&&p.human,"typing preferences");
        File.WriteAllText(TypeFile,p.Serialize());LoadTypeSettings();
        Check(typeProfile.Serialize()==p.Serialize(),"typing settings restore");
        Check(p.Prepare("```java\r\n  class A {}\r\n```")=="class A {}","code formatting");
        Check(p.Prepare("```python\nif True:\n    pass\n```").Contains("    pass"),"python whitespace");
        p.code=false;p.speed=6000;p.human=false;
        Check(p.Prepare("  A\r\n  B")=="  A\n  B","preserve normal indentation");
        Check(ClipboardTyper.Encode("P",false,IntPtr.Zero,false)[0].flags==4,"text mode uppercase P");
        Check(ClipboardTyper.Encode("😀",false,IntPtr.Zero,false).Length==4,"unicode pair");
        var typed=new System.Text.StringBuilder();
        var status=await Task.Run(()=>ClipboardTyper.Play("中P😀",p,CancellationToken.None,()=>true,x=>{typed.Append(x);return true;},n=>{}));
        Check(status=="已完成"&&typed.ToString()=="中P😀","text output");
        int count=0;
        status=await Task.Run(()=>ClipboardTyper.Play("abc",p,CancellationToken.None,()=>count==0,x=>{count++;return true;},n=>{}));
        Check(status=="已停止"&&count==1,"focus change stops");
        var stop=new CancellationTokenSource();stop.Cancel();
        Check(ClipboardTyper.Play("a",p,stop.Token,()=>true,x=>{count++;return true;},n=>{})=="已停止"&&count==1,"cancel before output");
        stop.Dispose();
        typeJob=new CancellationTokenSource();
        Check(TypeCommand(TypeToggle)&&typeJob.IsCancellationRequested,"Ctrl Alt P stops active job");
        typeJob.Dispose();typeJob=new CancellationTokenSource();
        Check(TypeCommand(ClipEscape)&&typeJob.IsCancellationRequested,"Esc prioritizes active typing");
        typeJob.Dispose();typeJob=null;
        Check(!TypeCommand(ClipEscape),"Esc returned to existing clip");
        Check(ShortcutModifiers==0x4003&&TypeToggle!=VoiceKey,"typing shortcut modifiers");

    }
    async Task StreamChecks(){
        var wire=new TestTransport();
        using(var client=new HttpClient(wire)){
            var data=new List<object>{new{role="user",content="test"}};
            var ep=new Endpoint{Protocol="OpenAI",Model="basic",Url="https://example.org/v1",TestClient=client};
            Func<Task<string>> send=()=>ep.Send("test",data,16,"off",delegate{},CancellationToken.None);
            string frame="data: {\"choices\":[{\"delta\":{\"content\":\"partial\"}}]}\n\n";
            var cases=new[]{
                new[]{"OpenAI",frame,"中断"},
                new[]{"OpenAI",frame+"data: {\"choices\":[{\"finish_reason\":\"length\"}]}\n\ndata: [DONE]\n","长度"},
                new[]{"OpenAI",frame+"data: {\"choices\":[{\"finish_reason\":\"content_filter\"}]}\n","终止"},
                new[]{"OpenAI Responses","data: {\"type\":\"response.output_text.delta\",\"delta\":\"partial\"}\n","中断"},
                new[]{"Sub2API · Responses","data: {\"type\":\"response.incomplete\",\"response\":{\"incomplete_details\":{\"reason\":\"max_output_tokens\"}}}\n","长度"},
                new[]{"Gemini","data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"partial\"}]},\"finishReason\":\"MAX_TOKENS\"}]}\n\n","长度"},
                new[]{"Anthropic","data: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"partial\"}}\n","中断"},
                new[]{"Anthropic","data: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"max_tokens\"}}\n","长度"}
            };
            foreach(var entry in cases){
                ep.Protocol=entry[0];wire.reply=entry[1];bool failed=false;
                try{await send();}catch(ApplicationException ex){failed=ex.Message.Contains(entry[2]);}
                Check(failed,"reject truncated "+entry[0]+" "+entry[2]);
            }
            var valid=new[]{
                new[]{"OpenAI",frame+"data: {\"choices\":[{\"finish_reason\":\"stop\"}]}\n"},
                new[]{"OpenAI","{\"choices\":[{\"message\":{\"content\":\"partial\"}}]}\n"},
                new[]{"OpenAI Responses","data: {\"type\":\"response.output_text.delta\",\"delta\":\"partial\"}\n\ndata: {\"type\":\"response.completed\"}\n"},
                new[]{"Sub2API · Responses","{\"status\":\"completed\",\"output\":[{\"content\":[{\"type\":\"output_text\",\"text\":\"partial\"}]}]}\n"},
                new[]{"Gemini","data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"partial\"}]},\"finishReason\":\"STOP\"}]}\n"},
                new[]{"Anthropic","data: {\"type\":\"content_block_delta\",\"delta\":{\"text\":\"partial\"}}\n\ndata: {\"type\":\"message_stop\"}\n"}
            };
            foreach(var entry in valid){
                ep.Protocol=entry[0];wire.reply=entry[1];Check(await send()=="partial","accept complete "+entry[0]);
            }
            var chat=new LocalChat(client);
            wire.reply="data: {\"choices\":[{\"delta\":{\"content\":\"  Beginning\\n```python\\nprint(3)\"}}]}\n";
            string received="";int count=wire.requests;
            bool interrupted=false;
            try{await chat.Ask("question",CancellationToken.None,16,"test-cloud","off",s=>received+=s);}
            catch(ApplicationException){interrupted=true;}
            Check(interrupted&&received=="  Beginning\n```python\nprint(3)"&&chat.Verification==null&&wire.requests==count+1,"keep truncated code without execution");
            wire.reply=frame+"data: [DONE]\n";
            await chat.Ask("next",CancellationToken.None,16,"test-cloud","off",delegate{});
            Check(!wire.request.Contains("Beginning"),"exclude partial from history");
            ep.Protocol="Ollama";ep.Url=OllamaRuntime.DefaultUrl;
            wire.reply="{\"message\":{\"content\":\"ok\"},\"done\":true}\n";
            wire.errorOnce="model does not support thinking";count=wire.requests;
            Check(await send()=="ok"&&wire.requests==count+2&&!wire.request.Contains("\"think\""),"retry unsupported think off once");
            ep.Model="smart";
            await ep.Send("test",data,16,"on",delegate{},CancellationToken.None);
            Check(wire.request.Contains("\"think\":true"),"capabilities isolated between models");
            ep.Model="basic";
            await ep.Send("test",data,16,"on",delegate{},CancellationToken.None);
            Check(wire.request.Contains("\"think\":true"),"explicit thinking is never silently removed");
            wire.errorOnce="invalid context when using format";count=wire.requests;
            try{await ep.Send("test",data,16,"off",delegate{},CancellationToken.None,null,CodeCheck.Schema());}catch(ApplicationException){}
            Check(wire.requests==count+1,"do not retry unrelated 400");
        }
        Console.WriteLine("Stream termination, recovery and parameter isolation OK");
    }
    async Task HealthChecks(){
        var root=new Uri(OllamaRuntime.DefaultUrl);
        var mock=new TestTransport{reply="not a server"};
        using(var http=new HttpClient(mock)){
            int launches=0;bool rejected=false;
            try{await OllamaRuntime.StartOnce(t=>OllamaRuntime.Ready(http,root,false,t),t=>{launches++;return Task.FromResult(0);},CancellationToken.None);}
            catch(ApplicationException){rejected=true;}
            Check(rejected&&launches==0&&mock.request=="/api/tags","wrong service rejected before chat");
            mock.reply="{\"models\":[{\"name\":\"my-local\"},{\"name\":\"alias:latest\",\"remote_host\":\"https://example.org\"}]}";
            Check(await OllamaRuntime.Ready(http,root,false,CancellationToken.None,"my-local"),"native Ollama service ready");
            rejected=false;
            try{await OllamaRuntime.Ready(http,root,false,CancellationToken.None,"alias");}catch(ApplicationException){rejected=true;}
            Check(rejected,"remote alias cannot take over local history");
            mock.reply="{\"data\":[]}";
            Check(await OllamaRuntime.Ready(http,new Uri("http://localhost:1234/v1"),true,CancellationToken.None)&&mock.request=="/v1/models","LM Studio health path");
            mock.reply="{}";bool wrong=false;
            try{await OllamaRuntime.Ready(http,root,false,CancellationToken.None);}catch(ApplicationException){wrong=true;}
            Check(wrong,"wrong local service does not receive a prompt");
        }
        var profile=new Endpoint{Protocol="Ollama",Url=root.AbsoluteUri,Model="on-device",Models=new List<string>{"on-device","hosted"},RemoteModels=new List<string>{"hosted"}};
        Connection.StoreProfile(profile,null);
        var previous=Connection.LoadDefault();
        string id;
        Check(Connection.Recent(true,out id)!=null&&id=="hosted","remote metadata survives restart");
        Connection.Activate(Endpoint.Active,"hosted");
        var payload=new Dictionary<string,object>();
        Endpoint.Active.ApplyLifetime(payload);
        Check(!Endpoint.Active.LocalService&&payload.Count==0,"no lifetime for remote alias");
        var updated=new Endpoint{Protocol="Ollama",Url=root.AbsoluteUri,Model="on-device",RemoteModels=new List<string>{"on-device"}};
        Connection.StoreProfile(updated,Endpoint.Active);
        Check(!Connection.RestoreModel(previous),"changing execution location blocks old history");
        Connection.Remove(updated);
        var config=Path.Combine(Endpoint.Root,"connection.bin");
        File.WriteAllText(config,"broken-test-data");
        Check(Connection.LoadDefault()==""&&Endpoint.Active==null,"no stale endpoint after failed load");
        Connection.StoreProfile(profile,null);
        Check(Directory.GetFiles(Endpoint.Root,"connection.bin.*.bak").Length==1,"keep damaged settings before reconfiguration");
        Connection.Remove(profile);
        Console.WriteLine("Local readiness, cloud aliases, configuration recovery OK");
    }
    async Task ChatRoundTrip(){
        var local=new Endpoint{Protocol="Ollama",Url=OllamaRuntime.DefaultUrl,Model=Environment.GetEnvironmentVariable("FLOAT_TEST_MODEL_ID")};
        Connection.StoreProfile(local,null);
        model=Connection.ActiveId;
        try{
            await Task.Delay(210);PressPrivacy();StartTyping();shiftDown=ctrlDown=false;
            windowK=16;effort="off";Put("Reply only OK");
            OnKey(13,0,true);OnKey(13,0,false);
            for(int i=0;i<600&&pending!=null;i++)await Task.Delay(150);
            Check(pending==null&&current!=null&&current.rows.Count==2,"real chat finished");
            var row=current.rows[1];
            Check(!row.error&&!row.incomplete&&row.text.Contains("OK"),"real chat text arrived");
            var persisted=Store.Read(Store.FileFor(current.id));
            Check(persisted.rows[1].text==row.text,"real chat text persisted");
            bool rendered=false;
            for(int i=0;i<30&&!rendered;i++){
                await Task.Delay(100);
                rendered=messages.Children.Count==2&&Payload(1).IsVisible&&PaintedPixels()>0;
            }
            Check(rendered&&PrivateChat&&box.IsVisible&&!sendButton.IsVisible,"real reply visible in private chat");
            Snapshot("private-ollama");PressPrivacy();
            Console.WriteLine("Real UI submission, model reply, persisted and rendered OK");
            string path=Store.FileFor(current.id);
            NewSession();await Task.Delay(250);
            File.Delete(path);
        }finally{
            if(pending!=null)pending.Cancel();
            Connection.Remove(local);model=Connection.ActiveId;
        }
    }
    async Task ProviderChecks(){
        await HealthChecks();
        await StreamChecks();
        string localRef=Connection.Reference(true),cloudRef=Connection.Reference(false);
        Check(localRef.Contains("http://127.0.0.1:11434/api")&&localRef.Contains("keep_alive")&&localRef.Contains("10m")&&localRef.Contains("16384")&&!localRef.Contains("DEEPSEEK_API_KEY"),"local reference");
        Check(cloudRef.Contains("https://api.deepseek.com/v1")&&cloudRef.Contains("API Key")&&cloudRef.Contains("Responses")&&!cloudRef.Contains("127.0.0.1"),"cloud reference");
        foreach(var proto in new[]{"Ollama","LM Studio","OpenAI"}){
            var endpoint=new Endpoint{Protocol=proto,Url="http://127.0.0.1:1234",Model="test"};
            var payload=new Dictionary<string,object>();endpoint.ApplyLifetime(payload);
            Check(endpoint.LocalService&&payload.ContainsKey("keep_alive")==(proto=="Ollama")&&payload.ContainsKey("ttl")==(proto=="LM Studio"),proto+" local lifecycle");
            if(proto=="LM Studio")Check((int)payload["ttl"]==600,"LM Studio TTL in seconds");
            endpoint.Url="https://example.org";payload.Clear();endpoint.ApplyLifetime(payload);
            Check(!endpoint.LocalService&&payload.Count==0,proto+" remote untouched");
            endpoint.Url="http://localhost:11434";endpoint.Model="sample:cloud";endpoint.ApplyLifetime(payload);
            Check(!endpoint.LocalService&&payload.Count==0,"cloud alias");
        }
        var lmMock=new TestTransport{reply="data: {\"choices\":[{\"delta\":{\"content\":\"yes\"}}]}\n\ndata: [DONE]\n"};
        using(var http=new HttpClient(lmMock)){
            var lm=new Endpoint{Protocol="LM Studio",Model="demo",Url="http://127.0.0.1:1234/v1",TestClient=http};
            var messages=new List<object>{new{role="user",content="test"}};
            var response=await lm.Send("answer",messages,16,"off",delegate{},CancellationToken.None);
            Check(response=="yes"&&lmMock.request.Contains("\"ttl\":600")&&!lmMock.request.Contains("keep_alive"),"LM Studio JIT wire TTL");
            lm.CloudRelay=true;
            await lm.Send("answer",messages,16,"off",delegate{},CancellationToken.None);
            Check(!lmMock.request.Contains("\"ttl\"")&&!lmMock.request.Contains("keep_alive"),"no local lifecycle on relay wire");
        }
        var parser=new System.Web.Script.Serialization.JavaScriptSerializer();
        var metadata=parser.DeserializeObject("{\"models\":[{\"key\":\"demo\",\"type\":\"llm\",\"capabilities\":{\"vision\":true}}]}");
        Check(Endpoint.CapabilityLabel("LM Studio","demo",metadata).Contains("识图"),"LM Studio vision metadata");
        Check(OllamaRuntime.ManagedStudio(new Uri("http://127.0.0.1:1234/v1"))&&!OllamaRuntime.ManagedStudio(new Uri("http://127.0.0.1:8080/v1")),"LM default endpoint only");
        int starts=0;
        Func<CancellationToken,Task<bool>> check=t=>Task.FromResult(starts>0);
        Func<CancellationToken,Task> run=t=>{starts++;return Task.FromResult(0);};
        await Task.WhenAll(OllamaRuntime.StartOnce(check,run,CancellationToken.None),OllamaRuntime.StartOnce(check,run,CancellationToken.None));
        Check(starts==1,"one startup for concurrent requests");
        Check(!OllamaRuntime.Managed(new Uri("https://example.org/api"))&&!OllamaRuntime.Managed(new Uri("http://localhost:1234/api")),"no remote or custom launch");
        Check(Connection.LoadDefault()==""&&Endpoint.Active==null,"no personal default");
        Check(LocalChat.ModelLabel("")=="未选择模型"&&Connection.Groups.Count==0,"neutral empty state");
        Check(!localRef.Contains("内置 Qwen")&&!cloudRef.Contains("DEEPSEEK_API_KEY"),"no private presets in instructions");
        if(Environment.GetEnvironmentVariable("FLOAT_TEST_OLLAMA")=="1"){
            Check(File.Exists(OllamaRuntime.Find()),"signed ollama");
            using(var timer=new System.Windows.Forms.Timer{Interval=160}){
                int ticks=0;bool detected=false;
                timer.Tick+=delegate{
                    if(System.Windows.Forms.Application.OpenForms.Count==0)return;
                    var f=System.Windows.Forms.Application.OpenForms[0];
                    var models=(System.Windows.Forms.ComboBox)f.Controls["model"];
                    if(++ticks>70){f.Close();return;}
                    if(models.Items.Count==0||f.Controls["capabilities"].Text.Length==0)return;
                    timer.Stop();
                    detected=f.Controls["capabilities"].Text.Contains("识图");
                    Console.WriteLine("First run "+models.Items.Count+" / "+f.Controls["capabilities"].Text);
                    using(var bitmap=new System.Drawing.Bitmap(f.Width,f.Height)){
                        f.DrawToBitmap(bitmap,new System.Drawing.Rectangle(0,0,f.Width,f.Height));
                        bitmap.Save(Path.Combine(Path.GetTempPath(),"fp-first-config.png"),System.Drawing.Imaging.ImageFormat.Png);
                    }
                    f.Close();
                };
                timer.Start();Connection.Edit(true);
                Check(detected,"first page discovers local vision model");
            }
            var local=new Endpoint{Protocol="Ollama",Url=OllamaRuntime.DefaultUrl,Model=Environment.GetEnvironmentVariable("FLOAT_TEST_MODEL_ID")};
            Connection.StoreProfile(local,null);
            var reply=await new LocalChat().Ask("Reply only OK",CancellationToken.None,16,Connection.ActiveId,"off",delegate{});
            Connection.Remove(local);
            Check(reply.Trim().Contains("OK"),"real local model");
            Console.WriteLine("Ollama signed binary and generation OK");
        }
        var handler=new TestTransport();
        var apiTest=new LocalChat(new HttpClient(handler));
        handler.reply="{\"message\":{\"thinking\":\"not-sent\"}}\n{\"message\":{\"content\":\"first\"}}\n{\"done\":true,\"prompt_eval_count\":44,\"eval_count\":2}\n";
        string shown="";
        Check(windowK==16,"16K on startup");
        await apiTest.Ask("ask",CancellationToken.None,windowK,"fixture-local","off",s=>shown+=s);
        Check(shown=="first"&&apiTest.InputCount==44&&apiTest.GeneratedCount==2,"Ollama delivery");
        Check(handler.request.Contains("\"keep_alive\":\"10m\"")&&handler.request.Contains("\"num_ctx\":16384")&&handler.request.Contains("fixture-local")&&!handler.request.Contains("tools"),"local parameters");
        Check(!RunLog.Recent().Exists(x=>RunLog.Read(x).Exists(y=>y.Contains("not-sent"))),"thinking off not recorded");
        shown="";
        await apiTest.Ask("think",CancellationToken.None,16,"fixture-local","on",s=>shown+=s);
        Check(shown=="first"&&RunLog.Recent().Exists(x=>RunLog.Read(x).Exists(y=>y.Contains("本地思考")&&y.Contains("not-sent"))),"log only, no thinking in answer");
        await apiTest.Ask("again",CancellationToken.None,16,"fixture-local","off",s=>{});
        Check(!handler.request.Contains("not-sent"),"no thinking in history");
        var traceLog=new RunLog();
        using(var trace=new RunLog.ThinkingTrace(traceLog,"测试")){
            trace.Push(new string('a',3200)+"\nAuthorization: Bear");
            trace.Push("er secret-test-123\nend-of-stream");
        }
        var lines=String.Join("",RunLog.Read(RunLog.Recent().Find(x=>x.key==traceLog.id)));
        Check(lines.Contains(new string('a',3200))&&lines.Contains("end-of-stream")&&!lines.Contains("secret-test-123"),"long trace and redaction");
        var interrupted=new TestTransport{reply="{\"message\":{\"thinking\":\"partial-probe\"}}\n"};
        try{await new LocalChat(new HttpClient(interrupted)).Ask("stream",CancellationToken.None,16,"fixture-local","on",s=>{});}catch(ApplicationException){}
        Check(RunLog.Recent().Exists(x=>RunLog.Read(x).Exists(y=>y.Contains("partial-probe"))),"interruption flush");
        foreach(var label in new[]{"通过 4 个样例","未通过 · 用例 3 失败","未验证"}){
            var storage=new ConversationStore(Archive);
            var old=new Conversation{id=Guid.NewGuid().ToString()};
            old.rows.Add(new Imported{mine=true,text="Express question"});
            old.rows.Add(new Imported{text="class Express {}",verification=label,incomplete=true});
            old.rows.Add(new Imported{mine=true,text="broken question"});
            old.rows.Add(new Imported{text="partial result",incomplete=true});
            storage.Save(old);
            var file=storage.FileFor(old.id);
            var restored=storage.Read(file);
            File.Delete(file);
            Check(!restored.rows[1].incomplete&&restored.rows[3].incomplete,"legacy complete only");
            apiTest.Restore(restored.ContextRows());
            await apiTest.Ask("再试",CancellationToken.None,16,"fixture-local","off",s=>{});
            Check(handler.request.Contains("Express question")&&handler.request.Contains("class Express")&&
                handler.request.Contains(label)&&!handler.request.Contains("partial result"),"follow-up includes code and validation");
        }
        apiTest.Restore(new List<Imported>());
        handler.reply="data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"internal\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"cloud\"}}],\"usage\":{\"prompt_tokens\":31,\"completion_tokens\":2}}\n\ndata: [DONE]\n";
        shown="";
        await apiTest.Ask("cloud query",CancellationToken.None,8,"test-cloud","high",s=>shown+=s);
        Check(shown=="cloud"&&apiTest.InputCount==31&&!handler.request.Contains("first")&&!handler.request.Contains("num_ctx"),"cloud new session");
        Check(handler.request.Contains("\"reasoning_effort\":\"high\"")&&!handler.request.Contains("max_tokens"),"cloud effort");
        foreach(var end in new[]{"","{\"done\":true,\"done_reason\":\"length\"}\n"}){
            handler.reply="{\"message\":{\"content\":\"partial\"}}\n"+end;
            bool failed=false;
            try{await apiTest.Ask("bad",CancellationToken.None,8,"fixture-local","off",s=>{});}catch(ApplicationException){failed=true;}
            Check(failed,"interruption detection");
        }
        var buf=new DialogueBuffer();
        buf.Restore(new[]{new Imported{mine=true,text="a"},new Imported{text="ok"},new Imported{mine=true,text="u"},new Imported{text="part",incomplete=true}});
        int skip;Check(buf.Count==1&&buf.Select(200,out skip).Count==2,"partial turn excluded");
        Check(buf.Select(1,out skip).Count==0&&skip==1,"trim pair");
        var legacy=new Conversation{oneShot=true};
        legacy.rows.Add(new Imported{mine=true,text="before"});
        Check(legacy.ContextRows().Count==0,"legacy history isolation");
        legacy.rows.Add(new Imported{mine=true,text="after"});
        Check(legacy.ContextRows().Count==1&&legacy.ContextRows()[0].text=="after","new context");
        Check(buf.Select(200,out skip).Count==2,"reversible trim");
        Console.WriteLine("providers / context OK");
    }
    async Task Preview(string name){
        await Task.Delay(300);
        Snapshot(name);
    }
    async Task PreviewSwitch(){
        var clock=System.Diagnostics.Stopwatch.StartNew();
        for(int frame=0;frame<132;frame++){
            int delay=(int)(frame*1000/60-clock.ElapsedMilliseconds);
            if(delay>0)await Task.Delay(delay);
            if(frame==24)OtherPage();
            if(frame==86)Menu();
            Snapshot("switch"+frame.ToString("D2"));
        }
        await Task.Delay(240);
    }
    void Snapshot(string name){
        panel.UpdateLayout();
        var view=(FrameworkElement)panel.Content;
        var bmp=new RenderTargetBitmap((int)Math.Ceiling(panel.ActualWidth*1.5),(int)Math.Ceiling(panel.ActualHeight*1.5),144,144,PixelFormats.Pbgra32);
        var bg=new DrawingVisual();
        using(var dc=bg.RenderOpen()){dc.DrawRectangle(name.StartsWith("dark")?Brushes.Black:Brushes.White,null,new Rect(0,0,panel.ActualWidth,panel.ActualHeight));}
        bmp.Render(bg);bmp.Render(view);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
        using(var file=File.Create(name+".png"))enc.Save(file);
    }
    void CheckOverlay(FloatWindow overlay,string label){
        var h=new WindowInteropHelper(overlay).Handle;
        int ex=ClipStyle(h,-20);
        Check(overlay.IsVisible&&!overlay.IsActive&&!overlay.ShowActivated&&!overlay.Focusable&&
              (ex&0x08000008)==0x08000008,label+" topmost and no activation");
        Check(Privacy.IsHidden(h),label+" capture exclusion");
    }
    // Observe actual activation events, including transient activation between snapshots.
    sealed class FocusProbe:IDisposable {
        delegate void Callback(IntPtr hook,uint ev,IntPtr hwnd,int obj,int child,uint thread,uint time);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,Callback callback,uint pid,uint tid,uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool UnhookWinEvent(IntPtr hook);
        [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="GetWindowThreadProcessId")]
        static extern uint WindowOwner(IntPtr hwnd,out uint pid);
        readonly uint self=(uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        readonly Callback onActivation;
        readonly IntPtr hook,start;
        readonly uint startId;
        int activated;
        public FocusProbe(){
            onActivation=(h,e,w,o,c,t,ms)=>{activated++;};
            hook=SetWinEventHook(3,3,IntPtr.Zero,onActivation,self,0,0);
            if(hook==IntPtr.Zero)throw new Exception("Cannot observe foreground changes");
            start=GetForegroundWindow();WindowOwner(start,out startId);
        }
        public void Verify(string stage){
            var end=GetForegroundWindow();
            uint owner;WindowOwner(end,out owner);
            Console.WriteLine("Focus {0} same={1}, start={2}, end={3}, app={4}, app activations={5}",stage,start==end,startId,owner,self,activated);
            if(activated!=0||owner==self||startId==self)throw new Exception(stage+" activated the app");
        }
        public void Dispose(){UnhookWinEvent(hook);GC.KeepAlive(onActivation);}
    }
    async Task OverlayChecks(){
        using(var focus=new FocusProbe()){
        CheckOverlay(panel,"chat");
        var content=new Border{Width=12,Height=12,Background=Brushes.Transparent};
        var popup=new System.Windows.Controls.Primitives.Popup{
            AllowsTransparency=true,Focusable=false,StaysOpen=true,IsHitTestVisible=false,Child=content};
        bool early=false;
        content.Loaded+=delegate{
            var src=PresentationSource.FromVisual(content) as HwndSource;
            early=src!=null&&Privacy.Affinity(src.Handle)==0x11;
        };
        try{
            Privacy.Open(popup);await Task.Delay(100);
            var handle=((HwndSource)PresentationSource.FromVisual(content)).Handle;
            Check(early&&Privacy.Affinity(handle)==0x11,"popup protected at load");
            Check(Privacy.SimulateLoss(handle)&&Privacy.Affinity(handle)==0,"popup loss");
            CheckOverlays();
            Check(Privacy.Affinity(handle)==0x11,"popup recovered");
        }finally{popup.IsOpen=false;}
        Privacy.Watch();
        var original=panel.Content;
        ToggleVoiceBar();await Task.Delay(250);
        Check(voiceBadge.IsVisible&&!VoiceBusy&&panel.Content==original&&voicePageRoot==null,"V opens idle bar only");
        CardPreview((FrameworkElement)voiceBadge.Content,"badge");
        badgeOpen=false;DrawBadge();Check(!voiceBadge.IsVisible,"close idle bar");
        VoicePage();CheckOverlay(panel,"voice page");
        panel.Raise();Check(pet.IsAbove(panel),"dot above recording page");
        badgeOpen=true;
        try{
            DrawBadge();CheckOverlay(voiceBadge,"audio badge");
            BeginPicker();CheckOverlay(picker,"picker");EndPicker();
            clipArea=new System.Drawing.Rectangle(-12000,-12000,160,120);
            Mark(clipArea,false);ShowClipClose();
            CheckOverlay(outline,"outline");CheckOverlay(gripWindow,"handles");CheckOverlay(clipClose,"actions");
            foreach(var win in new[]{panel,pet,voiceBadge,outline,clipClose,gripWindow}){
                var handle=new WindowInteropHelper(win).Handle;
                Check(Privacy.SimulateLoss(handle)&&Privacy.Affinity(handle)==0,"overlay loss");
                CheckOverlays();
                Check(Privacy.Affinity(handle)==0x11,"overlay recovery");
            }
            var fixedArea=clipArea;
            for(int shot=1;shot<=16;shot++){
                TakeClip();
                for(int i=0;i<50&&takingClip;i++)await Task.Delay(20);
                Check(pics.Count==shot&&clipArea==fixedArea&&outline.IsVisible&&gripWindow.IsVisible&&clipClose.IsVisible,"repeat capture preserves region");
            }
            Chat();await Task.Delay(240);panel.UpdateLayout();
            Check(tray.Children.Count==16&&tray.ActualHeight>116,"all screenshots wrap");
            Check(SaveDraft(),"capture draft saved");
            var shotPath=Store.FileFor(current.id);
            NewSession();StopTyping();OpenConversation(shotPath);
            Check(pics.Count==16&&tray.Children.Count==16,"screenshot draft restored");
            pics.RemoveAt(4);DrawTray();
            Check(pics.Count==15&&tray.Children.Count==15,"remove only one screenshot");
            pics.Clear();DrawTray();NewSession();StopTyping();File.Delete(shotPath);
            HidePanel();Check(voiceBadge.IsVisible&&clipClose.IsVisible&&outline.IsVisible,"independent windows");
            voiceBadge.Topmost=false;
            await Task.Delay(60);CheckOverlays();CheckOverlay(voiceBadge,"topmost recovery");
            focus.Verify("tool windows");
            Check(!panel.IsActive&&!pet.IsActive&&!voiceBadge.IsActive,"tools stayed inactive");
            TakeClip();ClearClip();await Task.Delay(75);
            Check(clipArea.IsEmpty&&!outline.IsVisible&&!clipClose.IsVisible&&!gripWindow.IsVisible&&pics.Count==0,"cancel pending capture stays closed");
        }finally{
            ClearClip();badgeOpen=false;DrawBadge();Chat();
        }
        }
    }
    void CardPreview(FrameworkElement card,string file){
        card.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        card.Arrange(new Rect(card.DesiredSize));card.UpdateLayout();
        var image=new RenderTargetBitmap((int)Math.Ceiling(card.ActualWidth*2),(int)Math.Ceiling(card.ActualHeight*2),192,192,PixelFormats.Pbgra32);
        var white=new DrawingVisual();
        using(var dc=white.RenderOpen())dc.DrawRectangle(Brushes.White,null,new Rect(card.RenderSize));
        image.Render(white);image.Render(card);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(image));
        using(var stream=File.Create(file+".png"))enc.Save(stream);
    }
    async Task AttachmentChecks(){
        var card=AttachmentMenu();Check(((StackPanel)card.Child).Children.Count==2,"two attachment choices");
        CardPreview(card,"attach-menu");
        var recordingsCard=RecordingCard();chosen.Clear();RefreshChoices();
        Check(choiceStatus.Text=="已选 0","no footer");
        CardPreview(recordingsCard,"record-select");
        chosen.Add(attached[0]);RefreshChoices();Check(choiceStatus.Text=="已选 1","count selection");
        choices=null;chosen=null;
        string code=Path.Combine(folder,"Main.java");
        File.WriteAllText(code,"class Main { }");
        string txt=Path.Combine(folder,"笔记.txt");File.WriteAllText(txt,"附件测试");
        await ImportLocal(new[]{"fixtures/brief.pdf","fixtures/说明.docx",code,txt,txt,"empty.png"});
        Check(documents.Count==4&&pics.Count==1&&pending==null,"local import and dedup");
        VoicePart[] parts;string body=ComposeVoice("测试",out parts);
        Check(parts.Length==5&&parts[1].document&&body.Contains("Local PDF test")&&body.Contains("项目说明")&&body.Contains("表格正文")&&body.Contains("class Main")&&!body.Contains(folder),"combined attachment text");
        Check(SaveDraft(),"file draft save");
        var saved=ReadConversation(Store.FileFor(current.id));
        Check(saved.documentDraft.Length==4&&saved.documentDraft[3].text=="附件测试","file draft restore");
        documents.Clear();pics.Clear();DrawTray();DrawChips();
        var read=ImportLocal(new[]{"fixtures/brief.pdf"});
        draftVersion++;await read;
        Check(documents.Count==0&&!importing,"discard old import");
    }
    async Task NativeSubmit(){
        var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
        listener.Start();
        var modelConfig=new Endpoint{Protocol="OpenAI",Url="http://"+listener.LocalEndpoint+"/v1",Model="local-render-test"};
        var release=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try{
            Connection.StoreProfile(modelConfig,null);model=Connection.ActiveId;
            var response=Task.Run(async delegate{
                using(var socket=await listener.AcceptTcpClientAsync())
                using(var stream=socket.GetStream()){
                    var request=new List<byte>();
                    while(request.Count<16384){
                        var c=stream.ReadByte();if(c<0)return;
                        request.Add((byte)c);
                        if(request.Count>=4&&request.Skip(request.Count-4).SequenceEqual(new byte[]{13,10,13,10}))break;
                    }
                    int length=0;
                    foreach(string h in System.Text.Encoding.ASCII.GetString(request.ToArray()).Split('\n'))
                        if(h.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))length=int.Parse(h.Split(':')[1]);
                    var buf=new byte[4096];while(length>0){int n=stream.Read(buf,0,Math.Min(length,buf.Length));if(n<=0)return;length-=n;}
                    await release.Task;
                    var data=System.Text.Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\ndata: {\"choices\":[{\"delta\":{\"content\":\"rendered reply\"}}]}\n\ndata: [DONE]\n\n");
                    await stream.WriteAsync(data,0,data.Length);
                }
            });

            PressPrivacy();StartTyping();shiftDown=ctrlDown=false;
            foreach(char c in "can you see this"){OnKey(0xE7,c,true);OnKey(0xE7,c,false);}
            Check(PrivateChat&&typing&&box.IsVisible&&box.Text=="can you see this","type privately before submit");
            OnKey(13,0,true);OnKey(13,0,false);
            await Task.Delay(160);panel.UpdateLayout();
            Check(pending!=null&&box.Text==""&&scroll.IsVisible,"sent text stays visible");
            Check(messages.Children.Count==1&&((TextBox)((Border)messages.Children[0]).Tag).Text=="can you see this","sent message visible");
            Check(typing&&PrivateChat&&privateHint.IsVisible&&privateHint.Text=="…","typing remains active while answering");
            PressPrivacy();
            Check(progress.IsVisible&&progress.Text.Length>0,"activity visible in native view");
            Snapshot("surface-sending");
            PressPrivacy();Check(!progress.IsVisible&&!waiting.IsVisible&&pending!=null,"hide while waiting");
            release.TrySetResult(true);
            for(int i=0;i<60&&pending!=null;i++)await Task.Delay(50);
            Check(response.IsCompleted&&pending==null&&messages.Children.Count==2,"reply arrived");
            Check(scroll.IsVisible&&((TextBox)((Border)messages.Children[1]).Tag).Text=="rendered reply","reply visible without compositor");
            Check(PrivateChat&&composer.IsVisible&&Payload(1).IsVisible&&!privateHint.IsVisible,"receive reply in private chat");
            PressPrivacy();
            Snapshot("surface-reply");
            Check(PaintedPixels()>0&&Payload(1).IsVisible,"reply painted in window");
            Console.WriteLine("Native submission, user text, progress and reply OK");
        }finally{
            release.TrySetResult(true);listener.Stop();
            if(Connection.Groups.Contains(modelConfig))Connection.Remove(modelConfig);
            model=Connection.ActiveId;
        }
    }
    UIElement Payload(int i){
        var row=(Border)messages.Children[i];
        return ((Border)((StackPanel)row.Child).Children[0]).Child;
    }
    static int MathPaths(RichTextBox rich){
        if(rich==null)return 0;
        int count=0;
        var dir=System.Windows.Documents.LogicalDirection.Forward;
        for(var pos=rich.Document.ContentStart;pos!=null;pos=pos.GetNextContextPosition(dir)){
            if(pos.GetAdjacentElement(dir) is System.Windows.Shapes.Path)count++;
        }
        return count;
    }
    int PaintedPixels(){
        panel.UpdateLayout();
        int w=(int)conversationHost.ActualWidth,h=(int)conversationHost.ActualHeight;
        if(w<1||h<1)return -1;
        var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        bitmap.Render(conversationHost);
        var pixels=new int[w*h];bitmap.CopyPixels(pixels,w*4,0);
        return pixels.Count(x=>((uint)x>>24)>32);
    }
    void PressPrivacy(){
        panel.UpdateLayout();
        var pt=privacyButton.TranslatePoint(new Point(14,14),panel);
        Check(panel.InputHitTest(pt)==privacyButton,"privacy button hittable");
        var press=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
            Environment.TickCount,System.Windows.Input.MouseButton.Left){RoutedEvent=UIElement.PreviewMouseLeftButtonDownEvent};
        privacyButton.RaiseEvent(press);
        Check(press.Handled,"privacy press routed");
        panel.UpdateLayout();
    }
    void CheckTypingHint(){
        TypeHint("64%",false);typeBubble.UpdateLayout();
        Check(typeBubble.Content==typeHint&&typeBubble.AllowsTransparency&&typeBubble.Background==Brushes.Transparent&&typeHint.Background==null,"typing hint has no plate");
        Check(typeHint.IsVisible&&typeHint.Text=="64%"&&typeHint.FontSize==10&&typeHint.Opacity<=.5,"small faint progress");
        Check(!typeBubble.IsActive&&!typeBubble.IsHitTestVisible,"progress does not take focus");
        TypeHint("已停止");Check(typeHint.Opacity>.5&&typeBubble.Content==typeHint,"stop hint still legible");
        typeBubble.Hide();
    }
    async Task PrivateViewChecks(){
        var saved=visibilityLevel;
        var draft=box.Text="草稿保留";
        var pic=new Picture(BitmapSource.Create(6,6,96,96,PixelFormats.Bgra32,null,Enumerable.Repeat((byte)255,144).ToArray(),24));
        pics.Add(pic);DrawTray();
        ShowProgress("测试中");StartTyping();
        var eyeAt=privacyButton.TranslatePoint(new Point(),panel);
        var row=(StackPanel)((Border)messages.Children[1]).Child;
        var code=(RichTextBox)Payload(1);
        var copy=code.Document.Blocks.OfType<System.Windows.Documents.Paragraph>()
            .SelectMany(b=>b.Inlines.OfType<System.Windows.Documents.InlineUIContainer>()).Select(x=>x.Child).OfType<Border>().Single();
        Check(typing&&copy.IsVisible&&tray.IsVisible,"ordinary chat before privacy");
        PressPrivacy();await Task.Delay(80);
        Check(typing&&PrivateChat&&privacyButton.IsVisible&&!newChatButton.IsVisible&&!chatDismiss.IsVisible,"only privacy control in header");
        Check(eyeAt==privacyButton.TranslatePoint(new Point(),panel),"eye stays in place");
        Check(box.IsVisible&&composer.IsVisible&&composer.Opacity==.74&&composer.BorderBrush==privateActiveRim&&box.Foreground==messageInk,"faint editable composer");
        Check(privateHint.IsVisible&&privateHint.Text=="附件 × 1","show pending attachment count");
        Check(!selectors.IsVisible&&!sendButton.IsVisible&&!language.IsVisible&&!tray.IsVisible&&!chips.IsVisible&&!progress.IsVisible&&!latest.IsVisible,"hide all chat controls");
        var eye=(System.Windows.Shapes.Path)privacyButton.Child;
        Check(eye.RenderTransform is ScaleTransform&&((ScaleTransform)eye.RenderTransform).ScaleX>1&&eye.Opacity==1,"emphasized privacy exit");
        var tools=(StackPanel)row.Children[2];
        var messageCopy=(Border)tools.Children[0];
        Check(copy.IsVisible&&copy.IsHitTestVisible&&!row.Children[1].IsVisible&&tools.IsVisible,"private actions without test details");
        Check(code.IsHitTestVisible&&tools.Children.Count>=3&&tools.Children.Cast<Border>().All(b=>b.IsHitTestVisible&&b.Child.Opacity>=.85),"private selection and clearly visible tools");
        scroll.ScrollToEnd();panel.UpdateLayout();
        Check(panel.InputHitTest(messageCopy.TranslatePoint(new Point(12,10),panel))==messageCopy,"private copy hittable");
        Check(panel.InputHitTest(copy.TranslatePoint(new Point(12,10),panel))==copy,"private code copy hittable");
        Check(conversationHost.Opacity==.68&&PaintedPixels()>0&&Payload(0).IsVisible&&Payload(1)==code,"dim text remains with formatting");
        Check(((SolidColorBrush)chatFrame.Background).Color.A<=1&&((Border)((StackPanel)((Border)messages.Children[0]).Child).Children[0]).Background==Brushes.Transparent,"no frame or bubble");
        var hit=panel.InputHitTest(scroll.TranslatePoint(new Point(40,16),panel)) as DependencyObject;
        Check(hit!=null&&(hit==scroll||scroll.IsAncestorOf(hit)),"scroll hit in private chat");
        Snapshot("private-rich");Snapshot("dark-private-rich");
        StopTyping();panel.UpdateLayout();
        var inputHit=panel.InputHitTest(field.TranslatePoint(new Point(28,16),panel)) as DependencyObject;
        Check(inputHit!=null&&(inputHit==field||field.IsAncestorOf(inputHit))&&composer.BorderBrush==privateRim,"private field hittable");
        StartTyping();ctrlDown=false;OnKey(0xA0,0,true);OnKey(13,0,true);OnKey(13,0,false);OnKey(0xA0,0,false);
        Check(box.Text==draft+"\r\n"&&pending==null&&typing,"private shift enter");
        OnKey(8,0,true);OnKey(8,0,false);
        Check(box.Text==draft&&pending==null,"private edit without submission");
        AddPhoto(pic);Record(new Imported{mine=true,image=pic.Data});
        Append("**继续回复");Append("**");FinishStream();
        ShowProgress("reply finished");SetVisibilityLevel(100);
        await Task.Delay(70);
        Check(!messages.Children[2].IsVisible&&Payload(3).IsVisible&&!progress.IsVisible&&conversationHost.Opacity==.68,"stream and image respect privacy");
        Check(((StackPanel)((Border)messages.Children[3]).Child).Children[1].IsVisible,"new replies retain actions");
        HidePanel();Chat();StartTyping();await Task.Delay(230);
        Check(PrivateChat&&typing&&privacyButton.IsVisible&&composer.IsVisible&&!sendButton.IsVisible,"private on reopen");
        PressPrivacy();await Task.Delay(70);
        Check(typing&&composer.Opacity==1&&composer.BorderBrush==activeRim&&sendButton.IsVisible&&language.IsVisible&&selectors.IsVisible,"restore full composer");
        Check(eye.RenderTransform.Value.IsIdentity&&messageCopy.Child.Opacity==.34,"normal action appearance restored");
        Check(!PrivateChat&&copy.IsVisible&&row.Children[1].IsVisible&&row.Children[2].IsVisible&&chatDismiss.IsVisible,"restore original controls");
        Check(conversationHost.Opacity==1&&chatFrame.Background==paper&&messages.Children[2].IsVisible&&messageInk.Color==ChatInk.Color,"restore current theme");
        Check(box.Text==draft&&tray.IsVisible&&pics.Count==1&&composer.IsVisible&&current.rows[3].text=="**继续回复**","restore draft and new replies");
        SetVisibilityLevel(saved);pics.Clear();box.Clear();DrawTray();ShowProgress("");
        Console.WriteLine("Private chat OK: faint editor, Enter, Shift+Enter, stream, attachments, reopen and restore");
    }
    async Task RenderChecks(){
        Chat();NewSession();StopTyping();await Task.Delay(270);
        var composition=HwndSource.FromHwnd(new WindowInteropHelper(panel).Handle).CompositionTarget;
        Check(composition.RenderMode==RenderMode.SoftwareOnly,"chat target uses WPF software rendering");
        Check(!System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceNames().Any(x=>x.Contains("WebView2")||x.StartsWith("chat.")),"single renderer");
        Check(welcome.IsVisible&&PaintedPixels()>0,"empty chat paints");
        for(int i=0;i<5;i++){
            HidePanel();await Task.Delay(25);Chat();await Task.Delay(50);
            Check(welcome.IsVisible&&PaintedPixels()>0,"reopen empty "+i);
        }
        await NativeSubmit();
        NewSession();StopTyping();await Task.Delay(150);
        AddMessage("test",true);Append("first");Append(" second");FinishStream();
        var note=current.id;
        for(int i=0;i<12;i++){
            panel.FitTo(new Rect(-11000,-11000,310+5*i,480+3*i));
            await Task.Delay(32);
            Check(PaintedPixels()>0&&messages.Children.Count==2,"resize "+i);
        }
        DisplayChanged(null,EventArgs.Empty);await Task.Delay(260);
        for(int i=0;i<4;i++){
            Menu();Chat();VoicePage();await Task.Delay(230);Chat();await Task.Delay(240);
            Check(current.id==note&&messages.Children.Count==2&&PaintedPixels()>0,"same conversation "+i);
        }
        NewSession();StopTyping();
        AddMessage("example",true);
        Append("**bold**\n\n- $x^2$\n- a\n\n| a | b |\n|---|---|\n| 1 | 2 |\n\n```java\nclass Main {}\n```");
        var answer=current.rows[1];answer.verification="1 sample";
        answer.trials=new List<CodeCheck.Trial>{new CodeCheck.Trial{lang="java",source="class Main {}",samples=new[]{new[]{"2","4"}},actual=new[]{"4"}}};
        FinishStream();await Task.Delay(150);
        var rich=Payload(1) as RichTextBox;
        Check(rich!=null&&MathPaths(rich)==1,"inline math in list");
        Check(rich.Document.Blocks.OfType<System.Windows.Documents.Table>().Any(),"markdown table");
        Check(((StackPanel)((Border)messages.Children[1]).Child).Children.Count==3,"verification details");
        FormatMessage((Border)messages.Children[1],true);
        Check(Payload(1) is TextBox&&((TextBox)Payload(1)).Text==answer.text,"raw toggle");
        FormatMessage((Border)messages.Children[1],false);
        Check(Payload(1) is RichTextBox&&PaintedPixels()>0,"rich toggle");
        Snapshot("native-rich");
        await PrivateViewChecks();
        CheckTypingHint();
        NewSession();StopTyping();AddMessage("周末有什么安排？",true);AddMessage("上午去公园走走，下午读两章书。",false);
        await Task.Delay(110);PressPrivacy();StartTyping();Put("那下午呢？");Snapshot("privacy-chat");Snapshot("dark-privacy-chat");box.Clear();PressPrivacy();
        NewSession();StopTyping();
        for(int i=0;i<10;i++)Append(new string('x',1600)+"\n");
        FinishStream();await Task.Delay(100);
        Check(messages.Children.Count==1&&current.rows[0].text.Length==16010&&PaintedPixels()>0,"long answer");
        NewSession();StopTyping();await Task.Delay(100);
        Check(welcome.IsVisible&&messages.Children.Count==0&&PaintedPixels()>0,"new conversation visible");
        Console.WriteLine("Native frames OK: empty, resize, reopen, long text, math, table, code and result details");
    }
    void DesktopLaunchChecks(){
        string token=Guid.NewGuid().ToString("N");
        string signalName=@"Local\FloatTest.Wake."+token;
        int prompts=0;
        Bootstrap.RequestDesktop(signalName,()=>{
            prompts++;
            using(var repeated=Task.Run(()=>Bootstrap.RequestDesktop(signalName,()=>{prompts++;return null;})))
                Check(repeated.Wait(3000),"concurrent launch returns promptly");
            throw new System.ComponentModel.Win32Exception(1223);
        });
        Check(prompts==1,"one prompt on simultaneous cold start and cancel");
        Bootstrap.RequestDesktop(signalName,()=>{prompts++;return null;});
        Check(prompts==2,"cancellation releases startup gate");
        Bootstrap.RunSingle(@"Local\FloatTest.Lock."+token,signalName,signal=>{
            for(int i=0;i<3;i++){
                Bootstrap.RequestDesktop(signalName,()=>{prompts++;return null;});
                Check(signal.WaitOne(50)&&prompts==2,"running instance wakes without elevation");
            }
        });
        var info=Bootstrap.ElevatedStartInfo(new[]{"untrusted","--restore"});
        Check(info.UseShellExecute&&info.Verb=="runas"&&info.Arguments=="--elevated-start"&&info.FileName==typeof(Bootstrap).Assembly.Location,"elevate only current executable");
        Check(Bootstrap.ElevatedStartInfo(new[]{"--restore"}).Arguments==Bootstrap.AdminRestore,"keep restore startup");
        Console.WriteLine("Wake OK: single cold prompt, cancel, retry and three warm launches");
    }
    async void RunProductTests(){
        int status=1;
        try{
            Console.WriteLine("test data "+folder);
            Directory.CreateDirectory(folder);
            if(Environment.GetEnvironmentVariable("FLOAT_RENDER_ONLY")=="1"){
                var handle=new WindowInteropHelper(panel).EnsureHandle();
                FloatWindow.Scale=HwndSource.FromHwnd(handle).CompositionTarget.TransformToDevice.M11;
                pet.Left=pet.Top=-11000;pet.Width=pet.Height=24;dot=DesktopMark();pet.Content=dot;pet.Show();
                BuildInput();ApplyColors();Chat();
                await RenderChecks();
                status=0;return;
            }
            DesktopLaunchChecks();
            Check(Bootstrap.InitialTint(folder)==unchecked((int)0xff4285F4),"first launch fallback color");
            File.WriteAllText(Path.Combine(folder,"colors.txt"),"#5B866E\n#01FFFFFF");
            Check(Bootstrap.InitialTint(folder)==unchecked((int)0xff5b866e),"first frame uses saved color");
            LaunchCard.Preview();
            var boot=new LaunchCard();
            using(var focus=new FocusProbe()){
            boot.Begin();
            boot.Current=LaunchCard.Stage.Preferences;
            for(int i=0;i<60&&!boot.shown&&!boot.finished;i++)await Task.Delay(50);
            focus.Verify("launch");
            Check(boot.shown&&!boot.finished,"launch card nonactivating");
            }
            var from=new System.Drawing.Point(-11000,-11000);
            var to=new System.Drawing.Point(-10600,-10800);
            Check(LaunchCard.Center(from,to,0)==from&&LaunchCard.Center(from,to,1010)==to,"landing position");
            Check(LaunchCard.Center(from,to,560).Y<-10900,"arc");
            boot.Complete(to,16,null);
            for(int t=0;t<60&&!boot.finished;t++)await Task.Delay(50);
            Check(boot.finished,"launch card closes");
            Check(!SkipLaunch(folder),"launch enabled by default");
            Check(SaveLaunchChoice(true)&&SkipLaunch(folder),"skip persists");
            Check(SaveLaunchChoice(false)&&!SkipLaunch(folder),"restore launch");
            var log=new RunLog();
            log.Add("异常测试","Authorization: Bearer fake-secret-123");
            var sample=RunLog.Recent().Find(x=>x.key==log.id);
            Check(!RunLog.Read(sample)[0].Contains("fake-secret"),"redaction");
            var logPath=Path.Combine(folder,"RunLogs",log.id+".flog");
            Check(!File.ReadAllText(logPath).Contains("异常测试"),"encrypted at rest");
            File.SetLastWriteTimeUtc(logPath,DateTime.UtcNow.AddDays(-9));
            Check(RunLog.Recent().Count==0,"log expiry");
            await TypingToolChecks();
            await ProviderChecks();
            var requests=RunLog.Recent();
            Check(requests.Count>2&&requests.Exists(x=>RunLog.Read(x).Exists(y=>y.Contains("模型回复完成"))),"completion log");
            Check(!requests.Exists(x=>RunLog.Read(x).Exists(y=>y.Contains("unit-test")||y.Contains("Express question"))),"private request data omitted");
            await CodeChecks();
            var st=new ConversationStore(Archive);
            var c=new Conversation{id=Guid.NewGuid().ToString(),title="before"};
            st.Save(c);c.title="after";st.Save(c);
            Check(st.Read(st.FileFor(c.id)).title=="after","atomic replacement");
            Check(Directory.GetFiles(Archive,"*.tmp").Length==0,"temp cleanup");
            File.Delete(st.FileFor(c.id));
            var h=new WindowInteropHelper(panel).EnsureHandle();
            FloatWindow.Scale=HwndSource.FromHwnd(h).CompositionTarget.TransformToDevice.M11;
            pet.Left=-11000;pet.Top=-11000;pet.Width=24;pet.Height=24;
            dot=DesktopMark();pet.Content=dot;pet.Show();
            BuildInput();ApplyColors();Chat();
            Check(pet.IsAbove(panel),"dot above chat");
            if(Environment.GetEnvironmentVariable("FLOAT_TEST_OLLAMA")=="1")await ChatRoundTrip();
            await Preview("empty");
            Check(welcome.IsVisible&&welcome.Text=="有什么想问的？","native welcome without decorative dot");
            var mark=DesktopMark();
            Check(mark.Data is EllipseGeometry&&mark.Data.Bounds.Width==mark.Data.Bounds.Height&&!mark.IsHitTestVisible,"single dot");
            Check(dot.Effect is System.Windows.Media.Effects.DropShadowEffect,"dot glow");
            if(SystemParameters.ClientAreaAnimation)Check(dot.Stroke.HasAnimatedProperties,"animated rim");
            using(var icon=System.Drawing.Icon.ExtractAssociatedIcon(typeof(WinHelper).Assembly.Location)){
                Check(icon!=null,"shell icon");
            }
            await OverlayChecks();
            using(var focus=new FocusProbe()){
            StartTyping();capsOn=shiftDown=ctrlDown=false;
            Action<int> tap=k=>{OnKey(k,0,true);OnKey(k,0,false);};
            panel.UpdateLayout();
            var inputHeight=composer.ActualHeight;
            var viewHeight=conversationHost.ActualHeight;
            Action<string> stable=phase=>{
                panel.UpdateLayout();
                Check(composer.ActualHeight==inputHeight&&conversationHost.ActualHeight==viewHeight,"stationary composer "+phase);
            };
            foreach(char k in "NIHAO"){tap(k);stable("letter");}
            Console.WriteLine("choices "+pinyin.Choices.Length+" "+pinyin.Preedit);
            Check(Composing&&pinyin.Choices.Length>1,"pinyin candidates");
            PressPrivacy();
            Check(Composing&&candidateCard.IsVisible&&candidateCard.Opacity==.78&&box.IsVisible,"private pinyin visible");
            tap(32);Check(box.Text=="你好"&&!Composing,"private pinyin commit");
            tap(0xA0);Check(!chinese,"private latin input");tap(0xA0);
            box.Clear();foreach(char k in "NIHAO")tap(k);
            PressPrivacy();
            Check(Composing&&candidateCard.Opacity==1,"pinyin retained when restoring");
            await Preview("pinyin");
            stable("preedit");
            Check(candidateCard.IsVisible&&candidateCard.TranslatePoint(new Point(0,candidateCard.ActualHeight),chatPages).Y<=composer.TranslatePoint(new Point(),chatPages).Y,"candidate overlay above composer");
            tap(34);stable("page");Check(pinyin.Page==1,"next page");
            tap(33);Check(pinyin.Page==0,"previous page");
            tap(8);Check(Composing&&box.Text.Length==0&&!pinyin.Preedit.EndsWith("o"),"edit composition");
            tap('O');
            tap(32);stable("commit");Check(chatPageRoot.Clip==null&&!candidateCard.IsVisible,"overlay cleared");Check(box.Text=="你好"&&!Composing,"space commits");
            foreach(char k in "ZHONGGUO")tap(k);
            string chosen=pinyin.Choices[0];tap('1');Check(box.Text=="你好"+chosen,"select by number");
            tap('N');tap(27);stable("cancel");Check(!Composing&&typing,"cancel composition only");
            tap('A');tap(13);Check(box.Text.EndsWith("a")&&!Composing,"raw enter");
            ctrlDown=true;OnKey(32,0,true);OnKey(32,0,true);OnKey(32,0,false);ctrlDown=false;tap('B');
            Check(box.Text.EndsWith("ab")&&!chinese,"latin input");
            tap(0xA0);Check(chinese,"left shift toggles");
            tap('N');tap('I');tap(0xA1);
            Check(!chinese&&!Composing&&box.Text.EndsWith("ni"),"right shift preserves raw pinyin");
            OnKey(0xA0,0,true);tap('H');OnKey(0xA0,0,false);
            foreach(char k in "ELLO")tap(k);
            Check(!chinese&&box.Text.EndsWith("Hello"),"mixed case English");
            OnKey(0xA1,0,true);tap(13);OnKey(0xA1,0,false);
            Check(!chinese&&box.Text.EndsWith("\n"),"shift enter stays English");
            OnKey(0xA0,0,true);shiftStart=unchecked(shiftStart-800);OnKey(0xA0,0,false);
            Check(!chinese,"hold does not switch");
            OnKey(0xA0,0,true);OnKey(0xA0,0,true);OnKey(0xA0,0,false);
            Check(chinese,"shift repeat toggles once");
            focus.Verify("input");
            Check(!panel.IsActive,"no activation");
            panel.Width=260;await Task.Delay(110);
            box.Text="第一行\r\n第二行";anchor=caret=box.Text.Length;
            Refresh();panel.UpdateLayout();
            inputHeight=composer.ActualHeight;viewHeight=conversationHost.ActualHeight;
            foreach(char k in "ZHONGGUOREN")tap(k);
            stable("narrow multiline");
            Check(candidateCard.ActualWidth<=chatPages.ActualWidth&&candidateCard.ActualHeight>0,"narrow candidate bounds");
            tap(27);stable("cancel narrow");
            focus.Verify("narrow input");
            }
            panel.Width=336;await Task.Delay(80);
            StopTyping();box.Clear();anchor=caret=0;
            Check((ShortcutModifiers&0x4000)!=0,"no Y auto repeat");
            ToggleChat();Check(!panel.IsVisible,"Y hides chat");
            ToggleChat();Check(panel.IsVisible&&typing,"Y shows chat");
            StopTyping();History();ToggleChat();Check(!panel.IsVisible,"Y hides history");
            ToggleChat();Check(panel.IsVisible&&typing&&!menu&&subpage==null,"Y summons input");
            VoicePage();ToggleChat();Check(!panel.IsVisible,"Y hides recording page");
            ToggleChat();Check(panel.IsVisible&&typing&&!menu&&subpage==null,"Y reopens chat");
            StopTyping();
            AddMessage("用 Java 多态计算快递费用",true);
            pending=new CancellationTokenSource();
            UpdateAction("正在运行样例 2 / 4");
            await Preview("activity");
            Check(waiting.IsVisible&&waitingLabel.Text.Contains("2 / 4"),"inline stage");
            Append("示例");UpdateAction("正在撰写回答");await Task.Delay(160);
            Check(waiting.IsVisible,"status while streaming");
            pending.Dispose();pending=null;liveAction="";FinishStream();RefreshConversation();NewSession();
            await Task.Delay(180);
            Check(!waiting.IsVisible,"stage cleared");
            AddMessage("为什么 sin x / x 在零点的极限是 1？",true);
            Append("**用泰勒展开就能看出来。**\n\n- 当 x 趋近 0 时，$\\sin x=x+O(x^3)$。\n- 两边除以 x，余项趋近于零。\n\n");Append("$$\\lim_{x\\to0}\\frac{\\sin x}{x}=1$$");FinishStream();
            await Task.Delay(450);
            Console.WriteLine("math paths "+MathPaths(Payload(1) as RichTextBox));Snapshot("native-math");
            Check(MathPaths(Payload(1) as RichTextBox)==2,"math");
            await Preview("chat");
            var originalBg=chatColor;var originalUi=systemTextColor;
            chatColor="#ACFFFFFF";systemTextColor="#52242932";ApplyColors();
            SetVisibilityLevel(0);
            Check(paper.Color.A==1&&ChatInk.Color.A>=140&&SystemInk.Color.A>=75,"visible text at minimum");
            await Preview("low");await Preview("dark-low");
            SetVisibilityLevel(25);Check(paper.Color.A<86,"nonlinear background");
            SetVisibilityLevel(50);Check(paper.Color.A==172&&SystemInk.Color.A==82,"original colors");
            SetVisibilityLevel(100);Check(paper.Color.A>=250&&SystemInk.Color.A==255,"high contrast");
            await Preview("high");
            byte previous=0;var dotTone=((SolidColorBrush)dot.Fill).Color;
            for(int n=0;n<=100;n++){
                visibilityLevel=n;ApplyColors();
                if(dot.Opacity!=.72||((SolidColorBrush)dot.Fill).Color!=dotTone)throw new Exception("dot changed with visibility");
                if(paper.Color.A<previous)throw new Exception("non-monotonic panel");
                previous=paper.Color.A;
            }
            Check(previous==255,"all glass levels");
            Check(dot.Opacity==.72,"fixed dot opacity at all levels");
            SetVisibilityLevel(17);SaveColors();SetVisibilityLevel(80);LoadColors();
            Check(visibilityLevel==17&&systemTextColor=="#52242932","level persisted separately");
            chatColor=originalBg;systemTextColor=originalUi;SetVisibilityLevel(50);

            string bg0=GetColor(1),sys0=GetColor(2),chat0=GetColor(3);
            SetColor(1,"#01131313");SetColor(2,"#F2FFFFFF");SetColor(3,"#F2FFFFFF");
            await Preview("dark");
            Check(messages.Children.Count==2&&PaintedPixels()>0,"palette preserves messages");
            SetColor(1,bg0);SetColor(2,sys0);SetColor(3,chat0);
            Snapshot("messages");
            box.Text="保留输入";Check(SaveDraft(),"draft");
            string path=Store.FileFor(current.id);
            foreach(var w in new[]{260,336,520}){
                panel.Width=chatWidth=w;panel.Height=chatHeight=500;
                await Task.Delay(100);
                object frame=panel.Content;double left=panel.Left,top=panel.Top,width=panel.Width,height=panel.Height;
                History();await Task.Delay(150);
                Check(panel.Content==frame&&panel.Width==width&&panel.Height==height&&panel.Left==left&&panel.Top==top&&subpage!=null,"history bounds");
                if(w==336)await Preview("history");
                Chat();VoicePage();await Task.Delay(120);
                Check(panel.Content==frame&&panel.Width==width&&panel.Height==height&&panel.Left==left&&panel.Top==top&&voicePageRoot!=null,"recording bounds");
                Chat();Check(box.Text=="保留输入","return draft");
                Check(sendButton.ActualWidth>0&&field.Height>=38,"composer");
                if(w==260)await Preview("narrow");
            }
            chatWidth=336;panel.Width=336;
            ChangeOption(32);Check(windowK==32,"manual 32K selection");
            var oldShell=panel.Content;var oldInput=field;
            panel.UpdateLayout();
            foreach(var pt in new[]{new Point(16,14),new Point(4,4),new Point(27,24)}){
                var hit=panel.InputHitTest(newChatButton.TranslatePoint(pt,panel));
                Check(hit==newChatButton,"new session hit target "+pt);
            }
            await Task.Delay(300);
            Check(panel.InputHitTest(newChatButton.TranslatePoint(new Point(16,14),panel))==newChatButton,"new chat after animation");
            var press=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                Environment.TickCount,System.Windows.Input.MouseButton.Left){RoutedEvent=UIElement.PreviewMouseLeftButtonDownEvent};
            newChatButton.RaiseEvent(press);
            await Task.Delay(240);
            Check(press.Handled&&current==null&&typing&&box.Text==""&&messages.Children.Count==0,"new chat press clears native messages");
            Check(messages.Children.Count==0&&welcome.IsVisible,"new chat clears content");
            Check(welcome.IsVisible&&welcome.Text=="有什么想问的？","native welcome without decorative dot");
            Check(windowK==16,"new session resets to 16K");Check(panel.Content==oldShell&&field==oldInput,"new session stable");
            OpenConversation(path);
            Check(panel.Content==oldShell&&messages.Children.Count==2,"restore two native rows without rebuilding shell");
            Check(box.Text=="保留输入"&&current.rows.Count==2,"history restore");
            Check(windowK==32,"saved session keeps context");
            box.Clear();Branch(1,0);Check(current.rows.Count==2&&Store.FileFor(current.id)!=path,"branch");
            Check(ReadConversation(path).rows.Count==2,"branch preserves source");
            Directory.CreateDirectory(RecordingDir);
            var audio=Path.Combine(RecordingDir,"2026-12-21_14-08-18-023.wav");
            File.WriteAllBytes(audio,new byte[32000*7+44]);AtomicFile.WriteText(Path.ChangeExtension(audio,".txt"),"我们先把今天讨论的重点整理一下。");
            attached.Add(Path.GetFileName(audio));DrawChips();
            VoicePart[] parts;var body=ComposeVoice("总结",out parts);
            Check(parts.Length==1&&!body.Contains(".wav")&&body.Contains("重点"),"attachment text only");
            await AttachmentChecks();
            VoicePage();await Preview("voice");
            Check(recordings.Children.Count==1,"recording list");
            Menu();ToolsPage();ToolRecordings();await Task.Delay(220);
            Check(voicePageRoot.IsVisible&&panel.Content!=chatShell&&recordings.Children.Count==1&&recordControl.IsVisible,"tools opens dedicated recording page");
            CheckOverlay(panel,"tools recorder");
            ReloadVoices();Check(voicePageRoot.IsVisible,"reload stays in recorder");
            BackToTools();await Task.Delay(220);Check(panel.Content==menuShell&&voicePageRoot==null,"back to tools");
            Chat();VoicePage();
            DeleteVoice(audio);Check(File.Exists(audio),"delete needs confirmation");
            DeleteVoice(audio);Check(!File.Exists(audio)&&!File.Exists(Path.ChangeExtension(audio,".txt"))&&attached.Count==0,"delete pair");
            Chat();Menu();await Preview("tools-home");
            var extra=new Endpoint{Protocol="Ollama",Url="http://127.0.0.1:11434/api",Model="first",Models=new List<string>{"first","second"}};
            Connection.StoreProfile(extra,null);Connection.SetDefault(extra,"second");
            Check(Connection.LoadDefault().EndsWith("/second"),"saved default model restored");
            var custom=Connection.ActiveId;
            extra=Endpoint.Active;
            Chat();PickProvider(extra,"first");
            Check(CustomModel&&model==Connection.ActiveId&&model.EndsWith("/first"),"choose custom model");
            Check(Connection.RestoreModel(custom)&&Endpoint.Active.Model=="second","restore exact provider");
            var cloud=new Endpoint{Protocol="OpenAI",Url="https://example.org/v1",Model="team/default",Models=new List<string>{"team/default","team/fast"}};
            Connection.StoreProfile(cloud,null);
            var relay=new Endpoint{Protocol="OpenAI",Url="http://localhost:9911/v1",Model="relay",CloudRelay=true};
            Connection.StoreProfile(relay,null);
            var relayBody=new Dictionary<string,object>();relay.ApplyLifetime(relayBody);
            Check(!relay.LocalService&&relayBody.Count==0,"explicit cloud relay");
            var mixed=new Endpoint{Protocol="Ollama",Url="http://127.0.0.1:11434/api",Model="normal"};
            Check(mixed.LocalModel("normal")&&!mixed.LocalModel("remote:cloud"),"mixed server routing");
            string chosenId;
            Chat();PickProvider(extra,"first");
            box.Text="private draft";
            SwitchLocation(true);
            Check(IsCloud&&box.Text==""&&current==null&&Endpoint.Active==cloud,"switch isolates local draft");
            PickProvider(cloud,"team/fast");
            SwitchLocation(false);
            Check(!IsCloud&&Endpoint.Active==extra&&extra.Model=="first","quick local restore");
            SwitchLocation(true);
            Check(IsCloud&&Endpoint.Active==cloud&&cloud.Model=="team/fast","quick cloud restore");
            CardPreview(Options(true),"locations");
            model=Connection.LoadDefault();
            Check(model==custom&&Connection.Groups.Count==3,"startup default independent of last switch");
            Check(Connection.Recent(true,out chosenId)!=null&&chosenId=="team/fast","cloud memory survives restart");
            Check(Connection.Recent(false,out chosenId)!=null&&chosenId=="first","local memory survives restart");
            var previousCloud=Connection.Groups[1];
            Connection.Remove(previousCloud);
            Check(Connection.Recent(true,out chosenId).CloudRelay&&chosenId=="relay","deleted profile removed from recent");
            Connection.Remove(Connection.Groups[1]);
            Check(Connection.Recent(true,out chosenId)==null,"no cloud fallback to local");
            using(var timer=new System.Windows.Forms.Timer{Interval=160}){
                bool cloudForm=false;
                timer.Tick+=delegate{
                    if(System.Windows.Forms.Application.OpenForms.Count==0)return;
                    var f=System.Windows.Forms.Application.OpenForms[0];
                    cloudForm=f.Controls["protocol"].Text=="OpenAI"&&f.Controls["model"].Text=="";
                    f.Close();
                };
                timer.Start();SwitchLocation(true);
                Check(cloudForm&&Connection.ActiveId==custom,"missing cloud opens setup and cancel preserves current");
            }
            extra=Endpoint.Active;
            Connection.Remove(extra);Check(!Connection.RestoreModel(custom),"removed profile cannot redirect");
            model=Connection.ActiveId;Menu();await Task.Delay(240);
            OtherPage();ShortcutsPage();await Preview("shortcuts");
            EditShortcut(0);await Preview("edit-shortcut");
            Check(activeMenu.DesiredSize.Height<=219,"shortcut editor fits");
            var savedHandle=petHandle;
            petHandle=new WindowInteropHelper(pet).Handle;
            try{
                Check(!ValidChord('A')&&!ValidChord(27)&&ValidChord(0)&&ValidChord(112),"only valid hotkeys");
                Check(ChangeShortcut(0,DefaultChord(1))!=null,"internal duplicate rejected");
                Check(ChangeShortcut(0,0x775)==null&&hotkeyOn,"register ctrl alt shift F6");
                Check(RegisterHotKey(petHandle,777,0x4007,118),"reserve ctrl alt shift F7");
                Check(ChangeShortcut(0,0x776)!=null&&hotkeyOn&&chords[0]==0x775,"occupied retains original");
                Check(!RegisterHotKey(petHandle,778,0x4007,117),"original registration still active");
                Check(ChangeShortcut(4,0)==null&&!typeBound,"disable typing");
                chords=InitialChords();LoadShortcuts();
                Check(Shortcut(HotkeyId)=="Ctrl+Alt+Shift+F6"&&chords[4]==0,"reload hotkeys");
                Check(ChangeShortcut(0,0)==null&&RegisterHotKey(petHandle,779,0x4007,117),"disable releases chord");
            }finally{
                foreach(var id in new[]{777,778,779,HotkeyId})UnregisterHotKey(petHandle,id);
                petHandle=savedHandle;hotkeyOn=false;chords=InitialChords();
            }
            Menu();await Task.Delay(240);
            Check(Math.Abs(panel.ActualWidth-294)<1&&Math.Abs(panel.ActualHeight-258)<1,"menu size");
            if(Environment.GetEnvironmentVariable("FLOAT_PREVIEW")=="1")await PreviewSwitch();
            Check(pet.IsAbove(panel),"dot above menu");
            pet.Hide();panel.Raise();Check(!pet.IsVisible,"hidden dot stays hidden");
            ShowPet();Check(pet.IsAbove(panel),"dot above menu after restore");
            object menuFrame=panel.Content;
            var bounds=new Rect(panel.Left,panel.Top,panel.Width,panel.Height);
            int moves=0;EventHandler moved=(s,e)=>moves++;panel.LocationChanged+=moved;
            foreach(Action go in new Action[]{ToolsPage,Menu,AppearancePage,Menu,OtherPage,Menu}){
                go();await Task.Delay(40);
                Check(menuFrame==panel.Content&&bounds==new Rect(panel.Left,panel.Top,panel.Width,panel.Height)&&moves==0,"fixed menu frame");
            }
            panel.LocationChanged-=moved;
            await Task.Delay(320);
            Check(menuPages.Children.Count==1&&activeMenu==toolboxHome&&activeMenu.IsHitTestVisible,"rapid navigation settles");
            OtherPage();await Preview("other");
            Check(!System.Windows.LogicalTreeHelper.GetChildren(activeMenu).OfType<Border>().Any(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="运行日志"),"background logging only");
            Check(RunLog.Clear()&&RunLog.Recent().Count==0&&Directory.GetFiles(Archive,"*.bin").Length>0,"clear logs separately");
            Menu();
            Check(System.Windows.Automation.AutomationProperties.GetName(toolboxHome.Children[1])=="聊天","chat shortcut first");
            Bring();await Task.Delay(120);Check(Math.Abs(panel.ActualWidth-chatWidth)<1&&Math.Abs(panel.ActualHeight-chatHeight)<1,"restore chat dimensions");Check(panel.Content==oldShell&&field==oldInput&&typing&&!menu&&panel.IsVisible,"menu opens chat input");StopTyping();
            SetVisibilityLevel(0);Menu();await Preview("menu-low");await Preview("dark-menu");SetVisibilityLevel(100);Menu();await Preview("menu-high");SetVisibilityLevel(50);ToolsPage();await Preview("tools");typeBound=true;TypingPage();await Preview("typing-tool");typeBound=false;AppearancePage();await Preview("appearance");
            Check(CenterRegion(new System.Drawing.Rectangle(0,0,2560,1600)).Width==1280,"clip center");
            Check(AdjustRegion(new System.Drawing.Rectangle(10,10,200,100),1,1,20,15,new System.Drawing.Rectangle(0,0,400,400)).Width==220,"clip resize");
            Check(!KeyHook.EditorShortcut('S')&&KeyHook.EditorShortcut('V'),"key isolation");
            var repeat=new PressLimit();Check(repeat.Accept(65,true)&&repeat.Accept(65,true)&&!repeat.Accept(65,true)&&repeat.Accept(65,false)&&repeat.Accept(65,true),"press limit");
            if(Environment.GetEnvironmentVariable("FLOAT_VERIFY")=="1")await NativeLimits();
            await RenderChecks();
            Console.WriteLine("PASS "+assertions);status=0;
        }catch(Exception ex){Console.WriteLine(ex);}
        finally{quitting=true;CloseVoice();Shutdown(status);}
    }
}



