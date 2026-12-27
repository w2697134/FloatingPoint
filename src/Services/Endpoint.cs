using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

sealed class Endpoint {
    public string Id,Protocol,Url,Key,Model;
    public string Name {get;set;}
    public bool TestCode;
    public string DisplayName {
        get {
            if(!String.IsNullOrWhiteSpace(Name))return Name;
            return (String.IsNullOrWhiteSpace(Model)?"未命名":Model)+" · "+(Protocol??"");
        }
    }
    public static Endpoint Active;
    #if FLOAT_TEST
    public static readonly string Root=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString());
#else
    public static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FloatingPoint.Public");
 #endif
    static readonly HttpClient client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromMinutes(6)};
    static readonly HttpClient local=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false}){Timeout=TimeSpan.FromMinutes(6)};
    internal static async Task<string[]> DetectOllama(string address,CancellationToken token){
        Uri uri;
        if(!Uri.TryCreate(address,UriKind.Absolute,out uri)||!uri.IsLoopback||
           (uri.Scheme!="http"&&uri.Scheme!="https")||uri.UserInfo!=""||uri.Query!=""||uri.Fragment!="")
            throw new ApplicationException("自动检测仅支持本机地址");
        string path=uri.AbsolutePath.TrimEnd('/');
        if(path.EndsWith("/chat"))path=path.Substring(0,path.Length-5);
        var target=uri.GetLeftPart(UriPartial.Authority)+(path==""?"/api":path)+"/tags";
        using(var response=await local.GetAsync(target,token)){
            response.EnsureSuccessStatusCode();
            var payload=new JavaScriptSerializer().DeserializeObject(await response.Content.ReadAsStringAsync());
            var names=new List<string>();
            var items=Get(payload,"models") as object[];
            if(items!=null)foreach(var item in items){
                string id=(Get(item,"name")??Get(item,"model")) as string;
                if(!String.IsNullOrWhiteSpace(id)&&!names.Contains(id))names.Add(id);
            }
            return names.ToArray();
        }
    }
    public Uri Address(){
        Uri u;
        if(String.IsNullOrWhiteSpace(Model)||!Uri.TryCreate(Url,UriKind.Absolute,out u)||u.UserInfo!=""||u.Query!=""||u.Fragment!=""||
           (u.Scheme!="https"&&!(u.Scheme=="http"&&u.IsLoopback)))throw new ApplicationException("请填写模型和 HTTPS 地址，本机可用 HTTP。");
        string path=u.AbsolutePath.TrimEnd('/');
        string suffix;
        switch(Protocol){
            case "OpenAI":suffix="/chat/completions";break;
            case "Anthropic":suffix="/messages";break;
            case "Gemini":
                if(!System.Text.RegularExpressions.Regex.IsMatch(Model,@"^[\w.-]+$"))throw new ApplicationException("请填写 Gemini 模型 ID。");
                suffix="/models/"+Model+":streamGenerateContent";break;
            case "Ollama":suffix="/chat";break;
            default:throw new ApplicationException("请选择协议");
        }
        if(path==""&&u.Host!="api.deepseek.com")path=Protocol=="Ollama"?"/api":Protocol=="Gemini"?"/v1beta":"/v1";
        if(!path.EndsWith(suffix,StringComparison.Ordinal))path+=suffix;
        return new Uri(u.GetLeftPart(UriPartial.Authority)+path+(Protocol=="Gemini"?"?alt=sse":""));
    }
    static object Get(object obj,params string[] keys){
        foreach(var k in keys){
            var d=obj as Map;
            var a=obj as object[];
            if(k=="0"&&a!=null&&a.Length>0)obj=a[0];
            else if(d==null||!d.TryGetValue(k,out obj))return null;
        }
        return obj;
    }
    static readonly object compatGate=new object();
    static readonly HashSet<string> noStreamOptions=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> noResponseFormat=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static string ErrorSnippet(JavaScriptSerializer json,string raw){
        if(String.IsNullOrWhiteSpace(raw))return "";
        string text=raw.Trim();
        try{
            var doc=json.DeserializeObject(text);
            string msg=(Get(doc,"error","message")??Get(doc,"error","type")??Get(doc,"message")??Get(doc,"error")) as string;
            if(!String.IsNullOrWhiteSpace(msg))text=msg.Trim();
        }catch{}
        text=RunLog.Clean(text).Replace('\r',' ').Replace('\n',' ').Trim();
        return text.Length>120?text.Substring(0,120)+"…":text;
    }
    static bool LegacyClaude3(string model){
        if(String.IsNullOrEmpty(model))return false;
        return model.StartsWith("claude-3-opus",StringComparison.OrdinalIgnoreCase)||
               model.StartsWith("claude-3-sonnet",StringComparison.OrdinalIgnoreCase)||
               model.StartsWith("claude-3-haiku",StringComparison.OrdinalIgnoreCase);
    }
    [ScriptIgnore] public int Input {get;private set;}
    [ScriptIgnore] public int Output {get;private set;}
    public async Task<string> Send(string system,List<object> history,int k,string effort,Action<string> emit,CancellationToken token,Action<string> emitThought=null,object responseSchema=null){
        var json=new JavaScriptSerializer{MaxJsonLength=80000000};
        bool gem=Protocol=="Gemini",ant=Protocol=="Anthropic",oll=Protocol=="Ollama";
        var uri=Address();
        string compatKey=uri.Authority+"|"+Model;
        var messages=new List<object>();
        if(!gem&&!ant)messages.Add(new ChatMessage{role="system",content=system});
        foreach(var raw in history){
            if(oll){messages.Add(raw);continue;}
            string role,text;
            string[] imgs=null;
            var typed=raw as ChatMessage;
            if(typed!=null){
                role=typed.role;text=typed.content;
                var withImg=typed as ChatImageMessage;
                if(withImg!=null)imgs=withImg.images;
            }else{
                var row=json.DeserializeObject(json.Serialize(raw));
                role=(string)Get(row,"role");text=(string)Get(row,"content");
                var arr=Get(row,"images") as object[];
                if(arr!=null){
                    imgs=new string[arr.Length];
                    for(int idx=0;idx<arr.Length;idx++)imgs[idx]=arr[idx] as string;
                }
            }
            var parts=new List<object>();
            if(imgs!=null)foreach(string data in imgs){
                if(String.IsNullOrEmpty(data))continue;
                string mime=data.StartsWith("/9j/")?"image/jpeg":"image/png";
                if(gem)parts.Add(new{inline_data=new{mime_type=mime,data}});
                else if(ant)parts.Add(new{type="image",source=new{type="base64",media_type=mime,data}});
                else parts.Add(new{type="image_url",image_url=new{url="data:"+mime+";base64,"+data}});
            }
            if(gem){
                if(!String.IsNullOrEmpty(text))parts.Add(new{text});
                messages.Add(new{role=role=="assistant"?"model":role,parts});
            }else if(parts.Count==0)messages.Add(new ChatMessage{role=role,content=text});
            else{
                if(!String.IsNullOrEmpty(text))parts.Add(new{type="text",text});
                messages.Add(new{role,content=parts});
            }
        }
        for(int attempt=0;attempt<3;attempt++){
            bool useStreamOpts=false,useSchema=false;
            var body=new Map{{"model",Model},{"messages",messages},{"stream",true}};
            if(gem){
                body=new Map{{"system_instruction",new{parts=new[]{new{text=system}}}},{"contents",messages}};
                if(responseSchema!=null)body["generationConfig"]=new{responseMimeType="application/json"};
            }
            if(ant){
                body["system"]=system;
                body["max_tokens"]=LegacyClaude3(Model)?4096:8192;
            }
            if(oll){
                body["options"]=new{num_ctx=k*1024};
                body["think"]=effort=="on";
                if(responseSchema!=null)body["format"]=responseSchema;
            }
            if(!gem&&!ant&&!oll){
                bool enabled=effort!="auto"&&effort!="off";
                if(uri.Host=="api.deepseek.com"||Model.StartsWith("deepseek-v4",StringComparison.OrdinalIgnoreCase))
                    body["thinking"]=new{type=enabled?"enabled":"disabled"};
                else if(enabled)body["reasoning_effort"]=effort;
                else if(Model.StartsWith("gpt-5.",StringComparison.OrdinalIgnoreCase)&&!Model.Contains("pro"))body["reasoning_effort"]="none";
                lock(compatGate){
                    if(responseSchema!=null&&!noResponseFormat.Contains(compatKey))useSchema=true;
                    if(!noStreamOptions.Contains(compatKey))useStreamOpts=true;
                }
                if(useSchema)body["response_format"]=new{type="json_schema",json_schema=new{name="samples",strict=true,schema=responseSchema}};
                if(useStreamOpts)body["stream_options"]=new{include_usage=true};
            }
            Input=Output=0;
            using(var req=new HttpRequestMessage(HttpMethod.Post,uri)){
                if(ant)req.Headers.Add("anthropic-version","2023-06-01");
                if(!String.IsNullOrEmpty(Key))req.Headers.Add(ant?"x-api-key":gem?"x-goog-api-key":"Authorization",(ant||gem?"":"Bearer ")+Key);
                req.Content=new StringContent(json.Serialize(body),Encoding.UTF8,"application/json");
                using(var res=await (req.RequestUri.IsLoopback?local:client).SendAsync(req,HttpCompletionOption.ResponseHeadersRead,token)){
                    if(!res.IsSuccessStatusCode){
                        int code=(int)res.StatusCode;
                        if(code==400&&!gem&&!ant&&!oll&&(useSchema||useStreamOpts)){
                            lock(compatGate){
                                if(useSchema)noResponseFormat.Add(compatKey);
                                else if(useStreamOpts)noStreamOptions.Add(compatKey);
                            }
                            continue;
                        }
                        string errBody="";
                        try{
                            using(var es=await res.Content.ReadAsStreamAsync())
                            using(var er=new StreamReader(es,Encoding.UTF8)){
                                var buf=new char[2048];
                                int n=await er.ReadAsync(buf,0,buf.Length);
                                if(n>0)errBody=new string(buf,0,n);
                            }
                        }catch{}
                        string detail=ErrorSnippet(json,errBody);
                        throw new ApplicationException("HTTP "+code+(detail.Length>0?" · "+detail:" · 请核对协议、地址、密钥和模型"));
                    }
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
                            var errObj=Get(row,"error");
                            if(errObj!=null){
                                string detail=ErrorSnippet(json,line);
                                throw new ApplicationException("模型返回错误"+(detail.Length>0?" · "+detail:"，请检查配置。"));
                            }
                            var usage=Get(row,"usage")??Get(row,"message","usage")??Get(row,"usageMetadata")??row;
                            Input=Convert.ToInt32(Get(usage,"prompt_tokens")??Get(usage,"input_tokens")??Get(usage,"promptTokenCount")??Get(usage,"prompt_eval_count")??Input);
                            Output=Convert.ToInt32(Get(usage,"completion_tokens")??Get(usage,"output_tokens")??Get(usage,"candidatesTokenCount")??Get(usage,"eval_count")??Output);
                            string piece="",thought="";
                            if(gem){
                                var blocks=Get(row,"candidates","0","content","parts") as object[];
                                if(blocks!=null)foreach(var part in blocks){
                                    var txt=Get(part,"text") as string;
                                    if(String.IsNullOrEmpty(txt))continue;
                                    if(Object.Equals(Get(part,"thought"),true))thought+=txt;
                                    else piece+=txt;
                                }
                            }else if(ant){
                                string deltaType=Get(row,"delta","type") as string;
                                if(deltaType=="thinking_delta")thought=Get(row,"delta","thinking") as string;
                                else piece=Get(row,"delta","text") as string;
                            }else if(oll){
                                thought=Get(row,"message","thinking") as string;
                                piece=Get(row,"message","content") as string;
                            }else{
                                thought=(Get(row,"choices","0","delta","reasoning_content")??Get(row,"choices","0","delta","reasoning")??Get(row,"choices","0","message","reasoning_content")) as string;
                                piece=(Get(row,"choices","0","delta","content")??Get(row,"choices","0","message","content")) as string;
                            }
                            if(!String.IsNullOrEmpty(thought)&&emitThought!=null)emitThought(thought);
                            if(!String.IsNullOrEmpty(piece)){answer.Append(piece);emit(piece);}
                            if(answer.Length>2000000)throw new ApplicationException("回复过长");
                            if(Object.Equals(Get(row,"done"),true)||Object.Equals(Get(row,"type"),"message_stop"))break;
                        }
                    }
                    token.ThrowIfCancellationRequested();
                    if(answer.Length==0)throw new ApplicationException("没有收到正文，请核对模型与协议。");
                    return answer.ToString();
                }
            }
        }
        throw new ApplicationException("请求失败，请检查模型配置。");
    }
}
