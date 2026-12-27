using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;

public sealed class LocalDocument {
    public string name,text;
    internal static LocalDocument Read(string path){
        var file=new FileInfo(path);
        string ext=file.Extension.ToLowerInvariant();
        bool rich=ext==".pdf"||ext==".docx";
        if(ext==".doc")throw new ApplicationException("请将旧版 Word 另存为 .docx");
        if(file.Length>(rich?20971520:524288))throw new ApplicationException("文件过大，请拆分后添加");
        string body;
        if(rich)body=Extract(file.FullName);
        else{
            byte[] bytes=File.ReadAllBytes(file.FullName);
            try{
                using(var r=new StreamReader(new MemoryStream(bytes),new UTF8Encoding(false,true),true))body=r.ReadToEnd();
            }catch(DecoderFallbackException){
                body=Encoding.GetEncoding(936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback).GetString(bytes);
            }
            foreach(char c in body)if(Char.IsControl(c)&&!Char.IsWhiteSpace(c))throw new ApplicationException("请选择文本或代码文件");
        }
        if(String.IsNullOrWhiteSpace(body))throw new ApplicationException("文件没有可读取的文字");
        if(body.Length>65536)throw new ApplicationException("文件过长，请拆分后添加");
        return new LocalDocument{name=file.Name,text=body};
    }
    static string Extract(string path){
        string python=LocalCompiler.Find("python");
        if(!File.Exists(python))throw new ApplicationException("未找到本地文档解析环境");
        string src;
        using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("extract.py")))src=r.ReadToEnd();
        string run="import base64;exec(base64.b64decode('"+Convert.ToBase64String(Encoding.UTF8.GetBytes(src))+"'))";
        var opts=new ProcessStartInfo(python,"-I -X utf8 -c \""+run+"\""){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,WorkingDirectory=Path.GetDirectoryName(python)};
        var err=new StringBuilder();
        using(var p=Process.Start(opts)){
            p.ErrorDataReceived+=(s,e)=>{if(e.Data!=null&&err.Length<1500)err.AppendLine(e.Data);};
            p.BeginErrorReadLine();
            var output=p.StandardOutput.ReadToEndAsync();
            p.StandardInput.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(path)));p.StandardInput.Close();
            if(!p.WaitForExit(25000)){p.Kill();throw new ApplicationException("读取超时，请拆分后添加");}
            string reply=output.GetAwaiter().GetResult().Trim();
            if(!reply.StartsWith("OK ")){
                if(err.Length>0)new RunLog().Add("文档解析 stderr",err.ToString());
                throw new ApplicationException(reply.Length>0&&reply.Length<80?reply:"文档解析失败");
            }
            return Encoding.UTF8.GetString(Convert.FromBase64String(reply.Substring(3)));
        }
    }
}
