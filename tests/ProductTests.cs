using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

partial class WinHelper {void RunProductTests(){Shutdown();}}
class ProductTests {
    static void Check(bool pass,string label){if(!pass)throw new Exception(label);Console.WriteLine("OK "+label);}
    static async Task Test(string protocol,string path,string auth,string body,string response,string expectedThought=null,int expectedInput=0,int expectedOutput=0){
        var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        try{
            var e=new Endpoint{Model="demo",Key="dummy",Protocol=protocol,Url="http://"+server.LocalEndpoint};
            var token=new CancellationTokenSource(10000).Token;
            var thought=new StringBuilder();
            var client=e.Send("test",new List<object>{DialogueBuffer.User("ping",new List<string>{"AAAA"})},16,"off",delegate{},token,t=>thought.Append(t));
            using(var socket=await server.AcceptTcpClientAsync()){
                var stream=socket.GetStream();
                var reader=new StreamReader(stream);
                string headers="",line;
                int len=0;
                while(!String.IsNullOrEmpty(line=await reader.ReadLineAsync())){
                    headers+=line+"\n";
                    if(line.StartsWith("Content-Length:"))len=int.Parse(line.Split(':')[1]);
                }
                var cont=Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");stream.Write(cont,0,cont.Length);
                var data=new char[len];reader.ReadBlock(data,0,len);
                Check(headers.Contains("POST "+path+" ")&&headers.ToLowerInvariant().Contains(auth)&&new string(data).Contains(body),protocol+" protocol");
                var bytes=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\n"+response+"\n");
                stream.Write(bytes,0,bytes.Length);
            }
            Check(await client=="OK",protocol+" output");
            if(expectedThought!=null)Check(thought.ToString()==expectedThought,protocol+" thinking");
            if(expectedInput>0)Check(e.Input==expectedInput&&e.Output==expectedOutput,protocol+" usage");
        }finally{server.Stop();}
    }
    static async Task TestStreamOptionsFallback(){
        var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        try{
            var e=new Endpoint{Model="legacy-proxy",Key="dummy",Protocol="OpenAI",Url="http://"+server.LocalEndpoint};
            var token=new CancellationTokenSource(10000).Token;
            var client=e.Send("test",new List<object>{DialogueBuffer.User("ping",null)},16,"off",delegate{},token);
            int seen=0;
            for(int i=0;i<2;i++){
                using(var socket=await server.AcceptTcpClientAsync()){
                    var stream=socket.GetStream();
                    var reader=new StreamReader(stream);
                    string line;int len=0;
                    while(!String.IsNullOrEmpty(line=await reader.ReadLineAsync()))
                        if(line.StartsWith("Content-Length:"))len=int.Parse(line.Split(':')[1]);
                    var cont=Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");stream.Write(cont,0,cont.Length);
                    var data=new char[len];reader.ReadBlock(data,0,len);
                    string payload=new string(data);
                    seen++;
                    if(i==0){
                        Check(payload.Contains("stream_options"),"stream_options first try");
                        var err=Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\nConnection: close\r\n\r\n{\"error\":{\"message\":\"unknown field stream_options\"}}");
                        stream.Write(err,0,err.Length);
                    }else{
                        Check(!payload.Contains("stream_options"),"stream_options fallback");
                        var ok=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\ndata: {\"choices\":[{\"delta\":{\"content\":\"OK\"}}]}\n\ndata: [DONE]\n");
                        stream.Write(ok,0,ok.Length);
                    }
                }
            }
            Check(seen==2&&await client=="OK","stream_options retry succeeded");
        }finally{server.Stop();}
    }
    static async Task TestErrorMessageSurfacing(){
        var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        try{
            var e=new Endpoint{Model="demo",Key="dummy",Protocol="OpenAI",Url="http://"+server.LocalEndpoint};
            var token=new CancellationTokenSource(10000).Token;
            var client=e.Send("test",new List<object>{DialogueBuffer.User("ping",null)},16,"off",delegate{},token);
            using(var socket=await server.AcceptTcpClientAsync()){
                var stream=socket.GetStream();
                var reader=new StreamReader(stream);
                string line;int len=0;
                while(!String.IsNullOrEmpty(line=await reader.ReadLineAsync()))
                    if(line.StartsWith("Content-Length:"))len=int.Parse(line.Split(':')[1]);
                var cont=Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");stream.Write(cont,0,cont.Length);
                var data=new char[len];reader.ReadBlock(data,0,len);
                var err=Encoding.ASCII.GetBytes("HTTP/1.1 429 Too Many Requests\r\nConnection: close\r\n\r\n{\"error\":{\"message\":\"quota exceeded\"}}");
                stream.Write(err,0,err.Length);
            }
            bool matched=false;
            try{await client;}
            catch(ApplicationException ex){matched=ex.Message.Contains("429")&&ex.Message.Contains("quota exceeded");}
            Check(matched,"HTTP error detail surfaced");
        }finally{server.Stop();}
    }
    static void SetupTest(){
        var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        var worker=Task.Run(async delegate{
            using(var socket=await server.AcceptTcpClientAsync()){
                var stream=socket.GetStream();
                var input=new StreamReader(stream);
                string header;
                int len=0;
                while(!String.IsNullOrEmpty(header=await input.ReadLineAsync()))
                    if(header.StartsWith("Content-Length:"))len=int.Parse(header.Split(':')[1]);
                var data=new char[len];input.ReadBlock(data,0,len);
                var bytes=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\ndata: {\"choices\":[{\"delta\":{\"content\":\"OK\"}}]}\n\ndata: [DONE]\n");
                stream.Write(bytes,0,bytes.Length);
            }
        });
        int ticks=0;
        using(var timer=new System.Windows.Forms.Timer{Interval=150}){
            timer.Tick+=delegate{
                if(System.Windows.Forms.Application.OpenForms.Count==0)return;
                var f=System.Windows.Forms.Application.OpenForms[0];
                if(++ticks>60){f.Close();return;}
                if(ticks!=1)return;
                var fields=new List<System.Windows.Forms.TextBox>();
                foreach(System.Windows.Forms.Control c in f.Controls)if(c is System.Windows.Forms.TextBox)fields.Add((System.Windows.Forms.TextBox)c);
                fields[0].Text="http://"+server.LocalEndpoint;
                fields[1].Text="dummy-test-key";f.Controls["model"].Text="demo";
                f.AcceptButton.PerformClick();
            };
            timer.Start();Check(Connection.Start(),"first setup");
        }
        server.Stop();worker.Wait();
        Endpoint.Active=null;
        Check(Connection.Start()&&Endpoint.Active.Key=="dummy-test-key","encrypted settings reload");
        // Verify multi-profile save + switch + legacy single-object reload compatibility.
        var second=new Endpoint{Protocol="Ollama",Url="http://127.0.0.1:11434/api",Key="",Model="qwen3:8b"};
        Connection.SaveAll(second);
        Check(Connection.Profiles.Count==2&&Endpoint.Active.Model=="qwen3:8b","multi-profile save");
        string firstId=Connection.Profiles[0].Id;
        Check(Connection.Select(firstId)&&Endpoint.Active.Model=="demo","multi-profile select");
        // Legacy format migration test
        var legacy=new Endpoint{Protocol="OpenAI",Url="https://api.openai.com/v1",Key="legacy-key",Model="gpt-4o"};
        string connPath=Path.Combine(Endpoint.Root,"connection.bin");
        AtomicFile.Write(connPath,ProtectedData.Protect(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(legacy)),null,DataProtectionScope.CurrentUser));
        Endpoint.Active=null;Connection.Profiles.Clear();
        Check(Connection.LoadSaved()&&Endpoint.Active.Key=="legacy-key"&&Connection.Profiles.Count==1,"legacy connection migration");
    }
    static void TestCodeCheckAndStore(){
        string problem="样例输入\n1 2\n样例输出\n3\n";
        string fenced="```json\n{\"samples\":[{\"input\":[\"1 2\"],\"output\":[\"3\"]}]}\n```";
        var plan=CodeCheck.Samples(problem,"python",fenced);
        Check(plan!=null&&plan.tests.Length==1&&plan.tests[0][0]=="1 2"&&plan.tests[0][1]=="3","CodeCheck fenced JSON samples");
        var fake=CodeCheck.Samples(problem,"python","{\"samples\":[{\"input\":[\"9 9\"],\"output\":[\"18\"]}]}");
        Check(fake==null,"CodeCheck rejects fabricated samples");

        Check(WinHelper.Command("ordinary text")==null,"plain reply");
        Check(WinHelper.Command("```json\n{\"powershell\":\"Get-Date\"}\n```")=="Get-Date","Agent fenced JSON command");

        // ConversationStore index + delete test
        var store=new ConversationStore(Path.Combine(Endpoint.Root,"conv-test"));
        var c=new WinHelper.Conversation{id=Guid.NewGuid().ToString(),title="测试会话",model="chat",windowK=16,time=DateTime.UtcNow};
        c.rows.Add(new WinHelper.Imported{mine=true,text="你好世界"});
        store.Save(c);
        int failed;
        var list=store.ListSummaries(out failed);
        Check(failed==0&&list.Count==1&&list[0].title=="测试会话"&&list[0].search.Contains("你好世界"),"ConversationStore index");
        Check(store.Delete(c.id),"ConversationStore delete");
        Check(store.ListSummaries(out failed).Count==0,"ConversationStore empty after delete");

        // Picture.FromEncoded without re-encoding
        const string png1x1="iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        var pic=Picture.FromEncoded(png1x1);
        Check(pic.Data==png1x1&&pic.Mime=="image/png"&&pic.Preview.PixelWidth==1,"Picture.FromEncoded lossless");

        // GenerationMeter thinking state transition
        var meter=new GenerationMeter(true);
        meter.Observe("thinking step",true);
        string detail;
        string s1=meter.Status(null,0,0,out detail);
        Check(s1.Contains("思考中")&&detail.Contains("思考"),"GenerationMeter thinking state");
        meter.Observe("final answer",false);
        string s2=meter.Status(null,0,0,out detail);
        Check(s2.Contains("回答中"),"GenerationMeter answer state");
    }
    [STAThread] static void Main(){
        Bootstrap.EnableModernTls();
        SetupTest();
        TestCodeCheckAndStore();
        if(Environment.GetEnvironmentVariable("FLOAT_TEST_OLLAMA")=="1"){
            var list=Endpoint.DetectOllama("http://127.0.0.1:11434/api",CancellationToken.None).GetAwaiter().GetResult();
            Check(list.Length>0,String.Join(", ",list));
        }
        if(Environment.GetEnvironmentVariable("FLOAT_TEST_PACK")=="1"){
            Console.WriteLine("Testing optional speech download");
            Console.WriteLine(Endpoint.Root);
            string cache=Environment.GetEnvironmentVariable("FLOAT_TEST_MODEL");
            if(!String.IsNullOrEmpty(cache)){
                string path=Path.Combine(Endpoint.Root,"Speech-Medium-v1","model");
                Directory.CreateDirectory(path);
                string dst=Path.Combine(path,"model.bin.part");
                File.Copy(cache,dst);
                using(var file=File.OpenWrite(dst))file.SetLength(file.Length-1048576);
            }
            var job=Task.Run(()=>SpeechPack.Install(CancellationToken.None));
            while(!job.IsCompleted){Thread.Sleep(3000);Console.WriteLine(SpeechPack.Status);}
            if(job.IsFaulted){for(Exception ex=job.Exception;ex!=null;ex=ex.InnerException)Console.WriteLine(ex.GetType().Name+" "+ex.Message);Environment.Exit(2);}job.GetAwaiter().GetResult();
            Check(SpeechPack.Installed,"model installed");
            var audio=File.ReadAllBytes(Environment.GetEnvironmentVariable("FLOAT_TEST_WAV"));
            using(var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(2))){
                try{
                    string transcript=VoiceText.ConvertSpeech(audio,cancel.Token).GetAwaiter().GetResult();
                    Check(transcript.Length>0,"transcription "+transcript);
                }finally{VoiceText.Release();}
            }
        }
        Test("OpenAI","/v1/chat/completions","authorization: bearer dummy","image_url",
            "data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"plan\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"OK\"}}]}\n\ndata: {\"usage\":{\"prompt_tokens\":12,\"completion_tokens\":5}}\n\ndata: [DONE]",
            "plan",12,5).GetAwaiter().GetResult();
        Test("Anthropic","/v1/messages","x-api-key: dummy","media_type",
            "data: {\"delta\":{\"type\":\"thinking_delta\",\"thinking\":\"ponder\"}}\n\ndata: {\"delta\":{\"type\":\"text_delta\",\"text\":\"OK\"}}",
            "ponder").GetAwaiter().GetResult();
        Test("Gemini","/v1beta/models/demo:streamGenerateContent?alt=sse","x-goog-api-key: dummy","inline_data",
            "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"idea\",\"thought\":true},{\"text\":\"OK\"}]}}]}",
            "idea").GetAwaiter().GetResult();
        Test("Ollama","/api/chat","authorization: bearer dummy","\"think\":false",
            "{\"message\":{\"thinking\":\"hmm\",\"content\":\"OK\"},\"done\":true}",
            "hmm").GetAwaiter().GetResult();
        TestStreamOptionsFallback().GetAwaiter().GetResult();
        TestErrorMessageSurfacing().GetAwaiter().GetResult();

        var cmd=WinHelper.Command("{\"powershell\":\"Write-Output (123+456)\"}");
        Directory.CreateDirectory(Path.Combine(Endpoint.Root,"Workspace"));
        var result=WinHelper.ExecuteTool(cmd,CancellationToken.None);
        Check(result.Contains("579"),"PowerShell "+result);

        var b=new DialogueBuffer();b.Commit("hello",new List<string>(),"hi");int skip;
        Check(b.Select(1024,out skip).Count==2,"history");
    }
}
