using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;

sealed partial class Endpoint {
    internal static readonly Dictionary<string,string> Defaults=new Dictionary<string,string>{
        {"Ollama","http://127.0.0.1:11434/api"},
        {"LM Studio","http://127.0.0.1:1234/v1"},
        {"OpenAI","https://api.openai.com/v1"},
        {"OpenAI Responses","https://api.openai.com/v1"},
        {"Sub2API · Responses",""},
        {"Sub2API · Chat Completions",""},
        {"Anthropic","https://api.anthropic.com/v1"},
        {"Gemini","https://generativelanguage.googleapis.com/v1beta"},
        {"DeepSeek","https://api.deepseek.com/v1"},
        {"OpenRouter","https://openrouter.ai/api/v1"},
        {"阿里云百炼","https://dashscope.aliyuncs.com/compatible-mode/v1"},
        {"硅基流动","https://api.siliconflow.cn/v1"},
        {"Groq","https://api.groq.com/openai/v1"},
        {"Mistral","https://api.mistral.ai/v1"},
        {"自定义 · OpenAI 兼容",""}
    };
    bool Responses {get{return Protocol=="OpenAI Responses"||Protocol=="Sub2API · Responses";}}
    internal Uri BaseAddress(){
        Uri uri;
        if(!Defaults.ContainsKey(Protocol)||!Uri.TryCreate(Url,UriKind.Absolute,out uri)||
           uri.UserInfo!=""||uri.Query!=""||uri.Fragment!=""||
           (uri.Scheme!="https"&&!(uri.Scheme=="http"&&uri.IsLoopback)))
            throw new ApplicationException("请填写 HTTPS 地址，本机可用 HTTP。");
        string path=uri.AbsolutePath.TrimEnd('/');
        if(Protocol=="Gemini")path=Regex.Replace(path,@"/models/[^/]+:(streamGenerateContent|generateContent)$","");
        if(path.EndsWith("/responses")&&!Responses)throw new ApplicationException("请切换到 Responses 协议。");
        if(path.EndsWith("/chat/completions")&&(Responses||Protocol=="Ollama"||Protocol=="Anthropic"||Protocol=="Gemini"))throw new ApplicationException("请切换到 Chat Completions 协议。");
        if(path.EndsWith("/messages")&&Protocol!="Anthropic")throw new ApplicationException("请切换到 Anthropic 协议。");
        string end=Responses?"/responses":Protocol=="Ollama"?"/chat":Protocol=="Anthropic"?"/messages":"/chat/completions";
        foreach(string part in new[]{end,Protocol=="Ollama"?"/tags":"/models"}){
            if(path.EndsWith(part,StringComparison.Ordinal)) {path=path.Substring(0,path.Length-part.Length);break;}
        }
        if(Protocol.StartsWith("Sub2API")&&!path.EndsWith("/v1",StringComparison.OrdinalIgnoreCase))path+="/v1";
        if(path=="")path=Protocol=="Ollama"?"/api":Protocol=="Gemini"?"/v1beta":"/v1";
        if((path=="/openai"&&uri.Host=="api.groq.com")||(path=="/api"&&uri.Host=="openrouter.ai")||
           (path=="/anthropic"&&Protocol=="Anthropic")||path=="/compatible-mode")path+="/v1";
        return new Uri(uri.GetLeftPart(UriPartial.Authority)+path);
    }
    public Uri Address(){
        if(String.IsNullOrWhiteSpace(Model))throw new ApplicationException("请选择或填写模型 ID。");
        string path=BaseAddress().AbsoluteUri;
        if(Protocol=="Gemini"){
            if(!Regex.IsMatch(Model,@"^[\w.-]+$"))throw new ApplicationException("请填写 Gemini 模型 ID。");
            return new Uri(path+"/models/"+Model+":streamGenerateContent?alt=sse");
        }
        return new Uri(path+(Responses?"/responses":Protocol=="Ollama"?"/chat":Protocol=="Anthropic"?"/messages":"/chat/completions"));
    }
    void Authenticate(HttpRequestMessage request){
        bool ant=Protocol=="Anthropic",gem=Protocol=="Gemini";
        if(ant)request.Headers.Add("anthropic-version","2023-06-01");
        if(!String.IsNullOrEmpty(Key))
            request.Headers.Add(ant?"x-api-key":gem?"x-goog-api-key":"Authorization",(ant||gem?"":"Bearer ")+Key);
    }
    internal static string CapabilityLabel(string protocol,string id,object payload){
        var labels=new List<string>();
        if(protocol=="Ollama"){
            var caps=Get(payload,"capabilities") as object[];
            if(caps==null)return "";
            if(Array.IndexOf(caps,"completion")>=0)labels.Add("文本");
            if(Array.IndexOf(caps,"vision")>=0)labels.Add("识图");
            if(Array.IndexOf(caps,"thinking")>=0)labels.Add("思考");
            if(Array.IndexOf(caps,"embedding")>=0)labels.Add("向量");
        }else{
            foreach(var item in Get(payload,"models") as object[]??new object[0]){
                if(!Object.Equals(Get(item,"key"),id))continue;
                if(Object.Equals(Get(item,"type"),"llm"))labels.Add("文本");
                if(Object.Equals(Get(item,"capabilities","vision"),true))labels.Add("识图");
                if(Object.Equals(Get(item,"capabilities","reasoning"),true))labels.Add("思考");
                break;
            }
        }
        return String.Join(" · ",labels);
    }
    internal async Task<string> DescribeLocal(CancellationToken token){
        bool oll=Protocol=="Ollama";
        var root=BaseAddress();
        if(!LocalService||String.IsNullOrEmpty(Model)||(!oll&&Protocol!="LM Studio")||
           (!oll&&root.AbsolutePath.TrimEnd('/')!="/v1"))return "";
        var json=new JavaScriptSerializer{MaxJsonLength=4194304};
        using(var req=new HttpRequestMessage(oll?HttpMethod.Post:HttpMethod.Get,oll?
            root.AbsoluteUri+"/show":root.GetLeftPart(UriPartial.Authority)+"/api/v1/models")){
            Authenticate(req);
            if(oll)req.Content=new StringContent(json.Serialize(new{model=Model}),System.Text.Encoding.UTF8,"application/json");
            using(var res=await local.SendAsync(req,token)){
                if(!res.IsSuccessStatusCode)return "";
                return CapabilityLabel(Protocol,Model,json.DeserializeObject(await res.Content.ReadAsStringAsync()));
            }
        }
    }
    internal static bool RemoteEntry(object item){
        return !String.IsNullOrWhiteSpace(Get(item,"remote_host") as string)||
               !String.IsNullOrWhiteSpace(Get(item,"remote_model") as string);
    }
    internal static bool RemoteAlias(object[] entries,string requested){
        foreach(var item in entries){
            var name=Get(item,"name") as string;
            var id=Get(item,"model") as string;
            if((requested==name||requested==id||requested+":latest"==name||requested+":latest"==id)&&RemoteEntry(item))return true;
        }
        return false;
    }
    internal async Task<string[]> ListModels(CancellationToken token){
        var root=BaseAddress();
        bool gem=Protocol=="Gemini",ant=Protocol=="Anthropic",oll=Protocol=="Ollama";
        var ids=new List<string>();var remote=new List<string>();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        string path=root.AbsoluteUri+(oll?"/tags":"/models");
        string page="";
        var json=new JavaScriptSerializer{MaxJsonLength=16777216};
        for(int i=0;i<20;i++){
            string suffix=gem?"?pageSize=500"+(page==""?"":"&pageToken="+Uri.EscapeDataString(page)):
                ant?"?limit=100"+(page==""?"":"&after_id="+Uri.EscapeDataString(page)):"";
            using(var req=new HttpRequestMessage(HttpMethod.Get,path+suffix)){
                Authenticate(req);
                using(var res=await (root.IsLoopback?local:client).SendAsync(req,token)){
                    int code=(int)res.StatusCode;
                    if(!res.IsSuccessStatusCode)throw new ApplicationException(code==401||code==403?"请核对 API Key":
                        code==404||code==405?"接口未提供列表，请手填":"获取失败 · HTTP "+code);
                    var payload=json.DeserializeObject(await res.Content.ReadAsStringAsync());
                    var models=(Get(payload,"data")??Get(payload,"models")??payload) as object[];
                    if(models==null)throw new ApplicationException("无法读取列表，请手填");
                    foreach(var item in models){
                        if(gem){
                            var methods=Get(item,"supportedGenerationMethods") as object[];
                            if(methods!=null&&Array.IndexOf(methods,"generateContent")<0)continue;
                        }
                        string id=item as string;
                        if(id==null)foreach(var field in oll?new[]{"name","model"}:new[]{"id","slug","name","model"}){
                            id=Get(item,field) as string;if(!String.IsNullOrWhiteSpace(id))break;
                        }
                        if(String.IsNullOrWhiteSpace(id))continue;
                        if(gem&&id.StartsWith("models/"))id=id.Substring(7);
                        id=id.Trim();
                        if(oll&&RemoteEntry(item))remote.Add(id);
                        if(id.Length>0&&seen.Add(id))ids.Add(id);
                    }
                    string next=gem?Get(payload,"nextPageToken") as string:
                        ant&&Object.Equals(Get(payload,"has_more"),true)?Get(payload,"last_id") as string:null;
                    if(String.IsNullOrEmpty(next)||next==page)break;
                    page=next;
                }
            }
        }
        RemoteModels=remote;
        return ids.ToArray();
    }
}
