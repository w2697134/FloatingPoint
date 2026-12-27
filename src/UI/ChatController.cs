using System;

using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Screen = System.Windows.Forms.Screen;
using CursorPos = System.Windows.Forms.Cursor;
using Path = System.IO.Path;

partial class WinHelper {
    string activity="",liveAction="";
    void UpdateAction(string value){
        if(pending==null||liveAction==value)return;
        liveAction=value;
        WebTheme();
        if(!webReady)ShowProgress(value);
    }
    void ShowProgress(string text)
    {
        activity=text;
        if(progress==null)return;
        progress.Text=text;progress.ToolTip=text;
        progress.Visibility=text==""?Visibility.Collapsed:Visibility.Visible;
    }
    void ResetSession(){
        if(pending!=null)pending.Cancel();
        CloseDecision();fullAccess=false;DisconnectAgent();meter=null;api.Clear();
    }
    void Append(string delta){
        if(streamingBuffer==null){
            streamingBuffer=new System.Text.StringBuilder(delta);
            pendingDelta.Clear();
            nextPaint=DateTime.UtcNow.AddMilliseconds(240);
            startingStream=true;
            try{AddMessage(delta,false);}finally{startingStream=false;}
            if(!webReady&&messages.Children.Count>0)
                streaming=(TextBox)((Border)messages.Children[messages.Children.Count-1]).Tag;
            return;
        }
        streamingBuffer.Append(delta);
        if(!webReady&&streaming!=null){
            bool bottom=scroll.ScrollableHeight-scroll.VerticalOffset<24;
            streaming.AppendText(delta);
            if(DateTime.UtcNow>=nextPaint&&Mouse.Captured==null&&bottom){
                int n=streaming.Text.Length;
                var last=(Border)messages.Children[messages.Children.Count-1];
                FormatMessage(last,n>12000);
                nextPaint=DateTime.UtcNow.AddMilliseconds(n>12000?60000:n>4000?850:280);
            }
            if(bottom)scroll.ScrollToEnd();
        }
        if(webReady)WebDelta(delta);
    }
    async void Submit()
    {
        if(importing||confirmingAccess)return;
        if(Composing){FeedPinyin(32);return;}
        string draft=box.Text;
        if((draft.Trim().Length==0&&!HasAttachments)||pending!=null||menu)return;
        string s;VoicePart[] parts;var names=attached.ToArray();
        try{s=ComposeVoice(draft.Trim(),out parts);}catch{Notice("录音已删除或转写不可用，请重新选择");DrawChips();return;}
        if(documents.Count>0&&!IsCloud&&DialogueBuffer.Estimate(s,pics.Count)+DialogueBuffer.Estimate(LocalChat.FocusPrompt,0)+128>windowK*1024){
            Notice("附件超出当前上下文，请增大 K 值或拆分文件");return;
        }
        if(pics.Count>0){
            long bytes=System.Text.Encoding.UTF8.GetByteCount(s)+1024L;
            foreach(var img in pics)bytes+=img.Data.Length+128L;
            if(bytes>(AgentMode?32L:44L)*1024*1024){
                Notice("本次请求过大，请分批发送。图片已保留。");return;
            }
        }
        var docs=documents.ToArray();documents.Clear();
        attached.Clear();expandedCards.Clear();DrawChips();
        StopPlayback();
        var photos=pics.ToArray();pics.Clear();DrawTray();
        if(current!=null){current.draft=null;current.draftPics=null;current.voiceDraft=null;current.documentDraft=null;}
        CloseCapacity();StopTyping();box.Clear();
        foreach(var picture in photos){Record(new Imported{mine=true,image=picture.Data});AddPhoto(picture);}
        if(s.Length>0){
            Record(new Imported{mine=true,text=s,voices=parts});
            RenderMessage(s,true,false);
        }
        if(!Checkpoint()){
            AddMessage("保存失败，消息未发送。",false,true);
            box.Text=draft;anchor=caret=draft.Length;pics.AddRange(photos);attached.AddRange(names);documents.AddRange(docs);DrawChips();DrawTray();
            return;
        }
        pending=new CancellationTokenSource();Refresh();
        meter=AgentMode?null:new GenerationMeter(IsCloud);
        bool delivered=false;
        liveAction=AgentMode?"正在连接模型":IsCloud?"等待云端模型回复":"等待本地模型回复";
        if(!AgentMode){
            api.Progress=UpdateAction;
            api.Measure=(delta,thinking)=>{
                meter.Observe(delta,thinking);
                if(api.CheckStage!=null)return;
                if(!thinking)delivered=true;
                UpdateAction(delivered?"正在撰写回答":"正在思考");
            };
        }
        bool received=false;
        WebTheme();
        string resultState="完成";
        try{
            PaintMeter();
            if(AgentMode)await RunAgent(s,photos,pending.Token);
            else await api.Ask(s,pending.Token,windowK,model,effort,Append,photos);
            received=true;
            if(current!=null&&!AgentMode){
                if(api.Verification!=null&&IsStreaming){
                    current.rows[current.rows.Count-1].verification=api.Verification;
                    current.rows[current.rows.Count-1].trials=api.Trials;
                    resultState=api.Verification;
                }
                current.omitted=api.OmittedTurns;
                current.inputTokens=api.InputCount;current.outputTokens=api.GeneratedCount;dirty=true;
                if(!menu)DrawSelectors();
            }
        }catch(Exception ex){

            resultState=pending.IsCancellationRequested?"已停止":"未完成";
            if(pending.IsCancellationRequested){
                if(!IsStreaming)AddMessage("已停止",false,true);
                return;
            }
            if(box.Text.Length==0&&!HasAttachments){box.Text=draft;anchor=caret=draft.Length;pics.AddRange(photos);attached.AddRange(names);documents.AddRange(docs);DrawChips();DrawTray();}
            string msg=ex is ApplicationException?ex.Message:
                ex is OperationCanceledException?"等待超时，可以稍后再试。" : "无法连接模型，请检查网络和接口设置。";
            FinishStream(false);AddMessage(msg,false,true);
        }finally{
            api.Measure=null;api.Progress=null;liveAction="";
            pending.Dispose();pending=null;FinishStream(received);Refresh();WebTheme();
            if(AgentMode)ShowProgress("");
            if(Checkpoint())PaintMeter(resultState);else meter=null;
        }
    }
}
