﻿using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Reflection;
using System.Threading.Tasks;
using System.Collections.Generic;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

partial class WinHelper {
    readonly Grid conversationHost=new Grid{ClipToBounds=true};
    bool webReady,webAttempted;
    WebPane pane;
    int revision,blankPending=-1;
    async void WaitForBlank(int id){
        blankPending=id;
        pane.RevealMessages(false);
        await Task.Delay(750);
        if(quitting||!webReady||blankPending!=id||id!=revision)return;
        blankPending=-1;
        new RunLog().Add("新会话 · 页面未确认清屏","已切换至本地文本视图");
        Fallback("reset timeout");
    }
    DateTime nextDelta;
    string webFailure;
    void MountConversation(DockPanel root){
        var parent=conversationHost.Parent as Panel;
        if(parent!=null)parent.Children.Remove(conversationHost);
        if(scroll.Parent==null)conversationHost.Children.Add(scroll);
        root.Children.Add(conversationHost);
        if(!webAttempted){
            webAttempted=true;
            conversationHost.Loaded+=StartWeb;
        }
        if(webReady)WebTheme();
    }
    async void StartWeb(object sender,RoutedEventArgs ev){
        conversationHost.Loaded-=StartWeb;
        try{pane=new WebPane(this);await pane.Start();}
        catch(Exception ex){Fallback(ex.GetBaseException().Message);}
    }
    readonly System.Text.StringBuilder pendingDelta=new System.Text.StringBuilder();
    void Fallback(string reason){
        webFailure=reason;webReady=false;
        if(pane!=null)pane.Hide();
        if(current!=null&&messages.Children.Count==0&&current.rows.Count>0){
            replaying=true;
            try{
                if(streamingBuffer!=null&&current.rows.Count>0)current.rows[current.rows.Count-1].text=streamingBuffer.ToString();
                foreach(var row in current.rows){
                    if(row.image==null)RenderMessage(row.text??"",row.mine,row.error);
                    else try{AddPhoto(Picture.FromEncoded(row.image));}catch{RenderMessage("图片无法显示",false,true);}
                }
                if(streamingBuffer!=null&&messages.Children.Count>0)
                    streaming=(TextBox)((Border)messages.Children[messages.Children.Count-1]).Tag;
            }finally{replaying=false;}
        }
        scroll.Visibility=Visibility.Visible;
        scroll.ScrollToEnd();
    }
    static string CssInk(SolidColorBrush brush){
        var c=brush.Color;return String.Format("#{0:X2}{1:X2}{2:X2}{3:X2}",c.R,c.G,c.B,c.A);
    }
    void SendPage(object data){
        if(!webReady)return;
        try{pane.Post(codec.Serialize(data));}catch(Exception e){Fallback(e.Message);}
    }
    void WebTheme(){
        SendPage(new{op="theme",id=revision,agent=AgentMode,action=liveAction,bubble=Curve(5,13,21,1.6),ink=CssInk(ChatInk),ui=CssInk(SystemInk),weight=Weights[chatWeight].ToOpenTypeWeight(),sysWeight=Weights[systemWeight].ToOpenTypeWeight(),busy=pending!=null,live=IsStreaming});
    }
    void WebReset(){
        blankPending=-1;pendingDelta.Clear();
        revision++;
        if(webReady)pane.RevealMessages(true);
        if(!webReady)return;
        if(IsStreaming&&current!=null&&current.rows.Count>0)current.rows[current.rows.Count-1].text=StreamingText;
        SendPage(new{op="reset",id=revision,agent=AgentMode,action=liveAction,rows=current==null?new List<Imported>():current.rows,bubble=Curve(5,13,21,1.6),ink=CssInk(ChatInk),ui=CssInk(SystemInk),weight=Weights[chatWeight].ToOpenTypeWeight(),sysWeight=Weights[systemWeight].ToOpenTypeWeight(),busy=pending!=null,live=IsStreaming});
    }
    void WebAppend(Imported row){
        if(blankPending==revision){blankPending=-1;if(webReady)pane.RevealMessages(true);}
        if(!replaying)SendPage(new{op="append",id=revision,row=row,busy=pending!=null,live=startingStream});
    }
    void WebDelta(string chunk){
        if(!webReady||current==null||current.rows.Count==0)return;
        pendingDelta.Append(chunk);
        if(DateTime.UtcNow<nextDelta)return;
        FlushWebDelta();
    }
    void FlushWebDelta(){
        if(!webReady||current==null||current.rows.Count==0||pendingDelta.Length==0)return;
        nextDelta=DateTime.UtcNow.AddMilliseconds(75);
        string chunk=pendingDelta.ToString();pendingDelta.Clear();
        SendPage(new{op="delta",id=revision,index=current.rows.Count-1,chunk=chunk,busy=pending!=null,live=true});
    }
    void WebUpdate(bool finished){
        if(!webReady||current==null||current.rows.Count==0)return;
        if(!finished&&DateTime.UtcNow<nextDelta)return;
        nextDelta=DateTime.UtcNow.AddMilliseconds(85);
        pendingDelta.Clear();
        var row=current.rows[current.rows.Count-1];
        if(IsStreaming)row.text=StreamingText;
        SendPage(new{op="update",id=revision,index=current.rows.Count-1,row=row,busy=pending!=null,live=!finished});
    }
    async void TrySetClipboardText(string text){
        for(int i=0;i<4;i++){
            try{Clipboard.SetText(text);return;}
            catch(System.Runtime.InteropServices.ExternalException){}
            await Task.Delay(45);
        }
        if(!quitting)Notice("复制失败，剪贴板被占用");
    }
    async void TrySetClipboardImage(string base64){
        System.Windows.Media.Imaging.BitmapSource img;
        try{using(var ms=new MemoryStream(Convert.FromBase64String(base64)))img=Picture.Read(ms);}
        catch{Notice("复制图片失败");return;}
        for(int i=0;i<4;i++){
            try{Clipboard.SetImage(img);return;}
            catch(System.Runtime.InteropServices.ExternalException){}
            await Task.Delay(45);
        }
        if(!quitting)Notice("复制图片失败，剪贴板被占用");
    }
    public class ViewEvent{public string op{get;set;}public int generation{get;set;}public int index{get;set;}public string text{get;set;}}
    void Receive(string json){
        if(json.Length>2500000)return;
        var e=codec.Deserialize<ViewEvent>(json);
        if(e==null)return;
        if(e.op=="cleared"){
            if(e.generation==revision&&blankPending==revision){blankPending=-1;pane.RevealMessages(true);}
            return;
        }
        if(e.op=="ready"){
            webReady=true;scroll.Visibility=Visibility.Collapsed;
            if(latest!=null)latest.Visibility=Visibility.Collapsed;
            messages.Children.Clear();streaming=null;
            WebReset();return;
        }
        if(!webReady||e.generation!=revision||menu)return;
        if(e.op=="blur"){CloseCapacity();StopTyping();return;}
        if(e.op=="selection"){if(!String.IsNullOrEmpty(e.text))TrySetClipboardText(e.text);return;}
        if(current==null||e.index<0||e.index>=current.rows.Count)return;
        var item=current.rows[e.index];
        if(e.op=="copy"){
            if(item.image!=null)TrySetClipboardImage(item.image);
            else if(!String.IsNullOrEmpty(item.text))TrySetClipboardText(item.text);
            return;
        }
        if(pending!=null)return;
        if(e.op=="branch"&&!item.mine&&!item.error)Branch(e.index,0);
        if(e.op=="edit"&&item.mine)Branch(e.index,1);
        if(e.op=="retry"&&!item.mine)Branch(e.index,2);
    }
    sealed class WebPane:IDisposable{
        const string Origin="https://chat.invalid/";
        const string Home=Origin+"index.html";
        readonly WinHelper host;
        readonly WebView2CompositionControl view; readonly Grid surface=new Grid{Opacity=0,IsHitTestVisible=false};
        internal WebPane(WinHelper owner){
            host=owner;
            view=new WebView2CompositionControl{MinWidth=8,MinHeight=8,DefaultBackgroundColor=System.Drawing.Color.Transparent,Focusable=false,IsTabStop=false};
            surface.Children.Add(view);host.conversationHost.Children.Add(surface);
        }
        internal async Task Start(){
            CoreWebView2Environment.SetLoaderDllFolderPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"native"));
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(host.folder,"ChatRuntime"));
            await view.EnsureCoreWebView2Async(env);
            var core=view.CoreWebView2;
            var cfg=core.Settings;
            cfg.AreDefaultContextMenusEnabled=false;cfg.AreDevToolsEnabled=false;
            cfg.AreHostObjectsAllowed=false;cfg.AreBrowserAcceleratorKeysEnabled=false;
            cfg.IsZoomControlEnabled=false;cfg.IsStatusBarEnabled=false;cfg.AreDefaultScriptDialogsEnabled=false;
            view.AllowExternalDrop=false;
            core.NavigationStarting+=(sender,e)=>{if(e.Uri!=Home)e.Cancel=true;};
            core.NewWindowRequested+=(sender,e)=>e.Handled=true;
            core.PermissionRequested+=(sender,e)=>e.State=CoreWebView2PermissionState.Deny;
            core.DownloadStarting+=(sender,e)=>e.Cancel=true;
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested+=(sender,e)=>{
                string url=e.Request.Uri;
                string file=url.StartsWith(Origin,StringComparison.Ordinal)?url.Substring(Origin.Length):"";
                string mime=file=="index.html"?"text/html":file=="app.js"?"application/javascript":file=="app.css"?"text/css":null;
                if(mime==null){e.Response=env.CreateWebResourceResponse(new MemoryStream(),403,"Forbidden","");return;}
                var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("chat."+file);
                e.Response=env.CreateWebResourceResponse(stream,200,"OK","Content-Type: "+mime+"; charset=utf-8\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
            };
            core.WebMessageReceived+=(sender,e)=>{
                if(e.Source!=Home)return;
                string packet=e.WebMessageAsJson;
                host.Dispatcher.BeginInvoke(new Action(()=>{
                    try{if(host.quitting)return;host.Receive(packet);if(host.webReady&&host.blankPending<0){view.Visibility=Visibility.Visible;RevealMessages(true);}}
                    catch(Exception ex){host.webFailure=ex.Message;}
                }));
            };
            core.ProcessFailed+=(sender,e)=>host.Dispatcher.BeginInvoke(new Action(()=>host.Fallback(e.ProcessFailedKind.ToString())));
            core.Navigate(Home);
            await Task.Delay(10000);
            if(!host.webReady&&host.webFailure==null)host.Fallback("renderer timeout");
        }
        internal void Post(string data){view.CoreWebView2.PostWebMessageAsJson(data);}

#if FLOAT_TEST
        internal Task<string> Inspect(string script){return view.CoreWebView2.ExecuteScriptAsync(script);}
        internal Task Capture(Stream f){return view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,f);}
#endif
        internal void RevealMessages(bool visible){
            surface.Opacity=visible?1:0;surface.IsHitTestVisible=visible;
        }
        internal void Hide(){view.Visibility=Visibility.Collapsed;}
        public void Dispose(){view.Dispose();}
    }
}

