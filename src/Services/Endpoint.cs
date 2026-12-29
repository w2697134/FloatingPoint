using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

sealed partial class Endpoint {
    public string Protocol,Url,Key,Model;
#if FLOAT_TEST
    internal HttpClient TestClient;
#endif
    public bool CloudRelay {get;set;}
    internal bool LocalModel(string id){
        if(CloudRelay||!BaseAddress().IsLoopback)return false;
        return !(id??"").EndsWith(":cloud",StringComparison.OrdinalIgnoreCase)&&
               !(id??"").EndsWith("-cloud",StringComparison.OrdinalIgnoreCase);
    }
    internal bool LocalService {get{return LocalModel(Model);}}
    internal void ApplyLifetime(Map body){
        if(!LocalService)return;
        if(Protocol=="Ollama")body["keep_alive"]=OllamaRuntime.KeepAlive;
        if(Protocol=="LM Studio")body["ttl"]=600;
    }
    public string ProviderId {get;set;}
    public List<string> Models {get;set;}
    public string Label {get;set;}
    internal string Preferred;
    internal string Caption {get{return String.IsNullOrWhiteSpace(Label)?Protocol+" · "+new Uri(Url).Host:Label;}}
    public static Endpoint Active;
    #if FLOAT_TEST
    public static readonly string Root=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString());
#else
    public static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WinHelper","ModelProviders");
 #endif
    static readonly HttpClient client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromMinutes(6)};
    static readonly HttpClient local=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false}){Timeout=TimeSpan.FromMinutes(6)};
    static object Get(object obj,params string[] keys){
        foreach(var k in keys){
            var d=obj as Map;
            var a=obj as object[];
            if(k=="0"&&a!=null&&a.Length>0)obj=a[0];
            else if(d==null||!d.TryGetValue(k,out obj))return null;
        }
        return obj;
    }
    internal ApplicationException Failure(int code,string detail,bool image){
        string d=(detail??"").ToLowerInvariant();
        string reason=code==401||code==403?"检查密钥和模型分组权限":
            code==413||d.Contains("image too large")?"请求过大，请缩小图片或分批发":
            code==429?"检查限流或可用额度":
            code==402?"请检查账户额度":
            code==404||code==405?"核对接口路径和模型 ID":
            d.Contains("context_length")||d.Contains("context size")?"上下文不足，请新建会话或调整容量":
            d.Contains("unsupported_image")||d.Contains("does not support image")||d.Contains("not support vision")?"模型或上游不接受图片，请切换视觉模型":
            d.Contains("invalid_image")||d.Contains("decode image")?"图片解码失败，请换 PNG 或 JPEG":
            d.Contains("reasoning_effort")||d.Contains("does not support thinking")?"模型拒绝思考参数":
            code>=500?"上游服务异常，请核对网关日志":
            image?"图片请求失败，请核对协议并测试识图":"请求未通过，请核对接口与模型";
        return new ApplicationException(Protocol+" · "+(code>0?"HTTP "+code:"流式错误")+" · "+reason);
    }
    [ScriptIgnore] public int Input {get;private set;}
    [ScriptIgnore] public int Output {get;private set;}
    readonly HashSet<string> unsupported=new HashSet<string>();
    public async Task<string> Send(string system,List<object> history,int k,string effort,Action<string> emit,CancellationToken token,Action<string> onThought=null,object schema=null){
        var json=new JavaScriptSerializer{MaxJsonLength=80000000};
        bool gem=Protocol=="Gemini",ant=Protocol=="Anthropic",oll=Protocol=="Ollama";
        bool vision=false;var messages=new List<object>();
        if(!gem&&!ant&&!Responses)messages.Add(new{role="system",content=system});
        foreach(var raw in history){
            var row=json.DeserializeObject(json.Serialize(raw));
            string role=(string)Get(row,"role"),text=(string)Get(row,"content");
            var imgs=Get(row,"images") as object[];
            if(oll){vision|=imgs!=null&&imgs.Length>0;messages.Add(raw);continue;}
            var parts=new List<object>();
            if(imgs!=null&&imgs.Length>0)vision=true;
            if(imgs!=null)foreach(string data in imgs){
                string mime=data.StartsWith("/9j/")?"image/jpeg":"image/png";
                if(Responses)parts.Add(new{type="input_image",image_url="data:"+mime+";base64,"+data});
                else if(gem)parts.Add(new{inline_data=new{mime_type=mime,data}});
                else if(ant)parts.Add(new{type="image",source=new{type="base64",media_type=mime,data}});
                else parts.Add(new{type="image_url",image_url=new{url="data:"+mime+";base64,"+data}});
            }
            if(gem){
                if(!String.IsNullOrEmpty(text))parts.Add(new{text});
                messages.Add(new{role=role=="assistant"?"model":role,parts});
            }else if(parts.Count==0)messages.Add(new{role,content=text});
            else{
                if(!String.IsNullOrEmpty(text))parts.Insert(0,new{type=Responses?"input_text":"text",text});
                messages.Add(new{role,content=parts});
            }
        }
        var body=new Map{{"model",Model},{"messages",messages},{"stream",true}};
        if(gem)body=new Map{{"system_instruction",new{parts=new[]{new{text=system}}}},{"contents",messages}};
        if(ant){body["system"]=system;body["max_tokens"]=Model.StartsWith("claude-3-",StringComparison.OrdinalIgnoreCase)?4096:8192;}
        if((oll||Protocol=="LM Studio")&&!CloudRelay&&BaseAddress().IsLoopback){
#if FLOAT_TEST
            if(TestClient==null)
#endif
            await OllamaRuntime.Ensure(BaseAddress(),token,Protocol=="LM Studio");
        }
        ApplyLifetime(body);
        if(oll){body["options"]=schema==null?(object)new{num_ctx=k*1024}:new{num_ctx=k*1024,temperature=0,num_predict=2048};body["think"]=effort=="on";}
        if(Responses){
            body=new Map{{"model",Model},{"input",messages},{"instructions",system},{"stream",true},{"store",false}};
            if(effort=="low"||effort=="medium"||effort=="high")body["reasoning"]=new{effort};
        }else if(!gem&&!ant&&!oll){
            bool enabled=effort!="auto"&&effort!="off";
            if(Address().Host=="api.deepseek.com"||Model.StartsWith("deepseek-v4",StringComparison.OrdinalIgnoreCase))
            {body["thinking"]=new{type=enabled?"enabled":"disabled"};if(enabled)body["reasoning_effort"]=effort;}
            else if(enabled)body["reasoning_effort"]=effort;
            else if(Model.StartsWith("gpt-5.",StringComparison.OrdinalIgnoreCase)&&!Model.Contains("pro"))body["reasoning_effort"]="none";
        }
        Input=Output=0;
        bool chat=!gem&&!ant&&!oll&&!Responses;
        if(schema!=null){
            if(oll)body["format"]=schema;
            if(gem)body["generationConfig"]=new{responseMimeType="application/json"};
            if(chat)body["response_format"]=new{type="json_object"};
        }
        if(chat)body["stream_options"]=new{include_usage=true};
        lock(unsupported)foreach(var field in unsupported)body.Remove(field);
        // Retry only explicit unsupported parameters, before any stream data.
        while(true){
        using(var req=new HttpRequestMessage(HttpMethod.Post,Address())){
            Authenticate(req);
            var encoded=json.Serialize(body);
            req.Content=new StringContent(encoded,Encoding.UTF8,"application/json");
            req.Headers.ExpectContinue=false;
            if(!oll)req.Headers.Accept.ParseAdd("text/event-stream");
            var http=req.RequestUri.IsLoopback?local:client;
#if FLOAT_TEST
            http=TestClient??http;
#endif
            using(var res=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,token)){
                if(!res.IsSuccessStatusCode){
                    string detail="";
                    using(var fail=await res.Content.ReadAsStreamAsync())
                    using(token.Register(fail.Dispose))
                    using(var reader=new StreamReader(fail)){
                        var brief=new char[4096];
                        try{detail=new string(brief,0,await reader.ReadAsync(brief,0,brief.Length));}catch(IOException){}
                    }
                    int status=(int)res.StatusCode;
                    string rejected=null;
                    if(status==400||status==422){
                        foreach(string field in new[]{"stream_options","response_format","generationConfig","format","ttl","think"})
                            if(body.ContainsKey(field)&&(field!="think"||effort=="off")&&(detail.IndexOf(field,StringComparison.OrdinalIgnoreCase)>=0||
                               (field=="stream_options"&&detail.Contains("include_usage"))||
                               (field=="generationConfig"&&detail.Contains("responseMimeType")))){
                                rejected=field;break;
                            }
                    }
                    if(rejected==null)throw Failure(status,detail,vision);
                    body.Remove(rejected);lock(unsupported)unsupported.Add(rejected);
                    continue;
                }
                bool complete=!oll;
                var answer=new StringBuilder();
                using(var stream=await res.Content.ReadAsStreamAsync())
                using(token.Register(stream.Dispose))
                using(var reader=new StreamReader(stream)){
                    while(true){
                        token.ThrowIfCancellationRequested();
                        var line=await StreamReaderGuard.ReadFrame(reader,token);
                        if(line==null)break;
                        if(line.StartsWith("data:"))line=line.Substring(5).Trim();
                        if(line=="[DONE]")break;
                        if(!line.StartsWith("{"))continue;
                        var row=json.DeserializeObject(line);
                        string kind=Get(row,"type") as string;
                        if(Get(row,"error")!=null||kind=="response.failed"||kind=="error"||kind=="response.incomplete")
                            throw Failure(0,line,vision);
                        var usage=Get(row,"response","usage")??Get(row,"usage")??Get(row,"message","usage")??Get(row,"usageMetadata")??row;
                        Input=Convert.ToInt32(Get(usage,"prompt_tokens")??Get(usage,"input_tokens")??Get(usage,"promptTokenCount")??Get(usage,"prompt_eval_count")??Input);
                        Output=Convert.ToInt32(Get(usage,"completion_tokens")??Get(usage,"output_tokens")??Get(usage,"candidatesTokenCount")??Get(usage,"eval_count")??Output);
                        string piece="",thought=null;
                        if(kind=="response.reasoning_summary_text.delta")thought=Get(row,"delta") as string;
                        else if(ant)thought=Get(row,"delta","thinking") as string;
                        else if(oll)thought=Get(row,"message","thinking") as string;
                        else if(!gem&&!Responses)thought=(Get(row,"choices","0","delta","reasoning_content")??Get(row,"choices","0","delta","reasoning")) as string;
                        if(!String.IsNullOrEmpty(thought)&&onThought!=null)onThought(thought);
                        if(Responses){
                            if(kind=="response.output_text.delta"||kind=="response.refusal.delta")piece=Get(row,"delta") as string;
                            else if(answer.Length==0&&(kind=="response.completed"||Get(row,"output")!=null)){
                                var output=(Get(row,"response","output")??Get(row,"output")) as object[];
                                if(output!=null)foreach(var message in output){
                                    var blocks=Get(message,"content") as object[];
                                    if(blocks!=null)foreach(var part in blocks)if(Object.Equals(Get(part,"type"),"output_text"))piece+=Get(part,"text") as string;
                                }
                            }
                        }else if(gem){
                            var blocks=Get(row,"candidates","0","content","parts") as object[];
                            if(blocks!=null)foreach(var part in blocks){
                                var fragment=Get(part,"text") as string;
                                if(!Object.Equals(Get(part,"thought"),true))piece+=fragment;
                                else if(!String.IsNullOrEmpty(fragment)&&onThought!=null)onThought(fragment);
                            }
                        }else if(ant)piece=Get(row,"delta","text") as string;
                        else if(oll)piece=Get(row,"message","content") as string;
                        else piece=(Get(row,"choices","0","delta","content")??Get(row,"choices","0","message","content")) as string;
                        if(!String.IsNullOrEmpty(piece)){answer.Append(piece);emit(piece);}
                        if(answer.Length>2000000)throw new ApplicationException("回复过长");
                        if(oll&&Object.Equals(Get(row,"done"),true)){
                            if(Object.Equals(Get(row,"done_reason"),"length"))throw new ApplicationException("回复达到长度上限，已保留已生成的部分。");
                            complete=true;
                        }
                        if(kind=="response.completed"||Object.Equals(Get(row,"done"),true)||Object.Equals(Get(row,"type"),"message_stop"))break;
                    }
                }
                token.ThrowIfCancellationRequested();
                if(!complete)throw new ApplicationException("本地回复中断，请检查模型服务。");
                if(answer.Length==0)throw new ApplicationException("没有收到正文，请核对模型与协议。");
                return answer.ToString();
            }
            }
        }
    }
}
