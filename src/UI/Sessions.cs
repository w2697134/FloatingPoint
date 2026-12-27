using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

partial class WinHelper
{
    public sealed class Conversation {
        public string id, title,model,effort;
        public bool thinking;
        public bool oneShot {get;set;} // Read pre-2.1 sessions without forwarding their isolated turns.
        public int contextStart {get;set;}
        internal List<Imported> ContextRows(){
            if(oneShot){contextStart=rows.Count;oneShot=false;}
            int start=Math.Max(0,Math.Min(contextStart,rows.Count));
            return start==0?rows:rows.GetRange(start,rows.Count-start);
        }
        public int windowK,inputTokens,outputTokens,omitted;
        public string draft;
        public string[] draftPics,voiceDraft;
        public LocalDocument[] documentDraft;
        public DateTime time;
        public List<Imported> rows=new List<Imported>();
    }
    Conversation current;
    ConversationStore Store {get{return new ConversationStore(Archive);}}
    bool replaying, dirty;
    string Archive {get{return Path.Combine(folder,"conversations");}}
    readonly JavaScriptSerializer codec=new JavaScriptSerializer{MaxJsonLength=Int32.MaxValue};
    void Record(Imported row){
        if(current==null)current=new Conversation{id=Guid.NewGuid().ToString(),windowK=windowK,model=model,effort=effort,thinking=effort!="off"};
        current.rows.Add(row);WebAppend(row);current.time=DateTime.UtcNow;dirty=true;
        if(row.mine && String.IsNullOrEmpty(current.title) && !String.IsNullOrWhiteSpace(row.text)){
            string s=row.text.Trim().Replace('\r',' ').Replace('\n',' ');
            current.title=s.Length>40?s.Substring(0,Char.IsHighSurrogate(s[39])?39:40)+"…":s;
        }
    }
    void FinishStream(bool complete=true){
        if(!IsStreaming || current==null)return;
        var last=current.rows[current.rows.Count-1];
        last.text=StreamingText;last.incomplete=!complete;dirty=true;streamingBuffer=null;streaming=null;
        bool follow=!webReady&&scroll.ScrollableHeight-scroll.VerticalOffset<28;
        WebUpdate(true);
        if(!webReady&&messages.Children.Count>0)FormatMessage((Border)messages.Children[messages.Children.Count-1],false);
        if(follow)scroll.ScrollToEnd();
        if(!complete&&!AgentMode)api.Restore(current.ContextRows());
    }
    bool Checkpoint(){
        if(current==null)return true;
        if(IsStreaming){
            var tail=current.rows[current.rows.Count-1];
            tail.text=StreamingText;tail.incomplete=true;dirty=true;
        }

        if(!dirty)return true;
        try{
            Store.Save(current);
            dirty=false;return true;
        }catch(Exception ex){RunLog.Error("会话保存失败",ex);if(menu)Chat();ShowProgress("保存失败，请检查磁盘空间与目录权限。");return false;}
    }
    Conversation ReadConversation(string path){
        return Store.Read(path);
    }
    bool CanSwitch(){

        if(pending==null)return true;
        Chat();ShowProgress("请等待回复结束，或点击发送键停止。");return false;
    }
    bool SaveDraft(){
        bool any=box.Text.Length>0||HasAttachments;
        if(current==null&&any)current=new Conversation{id=Guid.NewGuid().ToString(),time=DateTime.UtcNow,model=model,effort=effort,windowK=windowK};
        if(current!=null&&(any||current.draft!=null||current.draftPics!=null||current.voiceDraft!=null||current.documentDraft!=null)){
            current.documentDraft=documents.Count==0?null:documents.ToArray();
            current.voiceDraft=attached.Count==0?null:attached.ToArray();
            current.draft=any?box.Text:null;
            current.draftPics=pics.Count==0?null:pics.ConvertAll(x=>x.Data).ToArray();
            dirty=true;
        }
        return Checkpoint();
    }
    bool LeaveConversation(bool saveDraft=true,bool replacing=false){
        if(!CanSwitch()||!(saveDraft?SaveDraft():Checkpoint()))return false;
        StopTyping();ResetSession();current=null;streamingBuffer=null;streaming=null;dirty=false;
        draftVersion++;documents.Clear();attached.Clear();expandedCards.Clear();DrawChips();if(!replacing)WebReset();messages.Children.Clear();box.Clear();pics.Clear();DrawTray();ShowProgress("");return true;
    }
    void NewSession(){
        if(!LeaveConversation(replacing:true))return;
        windowK=DefaultWindowK;
        nextDelta=DateTime.MinValue;
        Chat();
        scroll.ScrollToTop();
        WebReset();
        if(webReady)WaitForBlank(revision);
        StartTyping();
    }
    void OpenConversation(string path){
        Conversation c;
        try{c=ReadConversation(path);}catch{Chat();ShowProgress("这条会话无法读取，原文件已保留。");return;}
        if(current!=null&&current.id==c.id){Chat();return;}
        if(!LeaveConversation(replacing:true))return;
        LoadThread(c);
    }
    void LoadThread(Conversation c){
        current=c;
        windowK=c.windowK>=4&&c.windowK<=32?c.windowK:DefaultWindowK;model=c.model==AgentId?AgentId:"chat";
        effort=LocalChat.Level(model,c.effort??(c.thinking?"on":"off"));
        replaying=true;
        try{
            if(!webReady){
                foreach(var row in c.rows){
                    if(row.image==null)RenderMessage(row.text??"",row.mine,row.error);
                    else try{AddPhoto(Picture.FromEncoded(row.image));}
                    catch{RenderMessage("图片无法显示",false,true);}
                }
            }
            api.Restore(c.ContextRows());
            if(c.documentDraft!=null)documents.AddRange(c.documentDraft);
            if(c.voiceDraft!=null)attached.AddRange(c.voiceDraft);
            box.Text=c.draft??"";anchor=caret=box.Text.Length;
            if(c.draftPics!=null)foreach(var img in c.draftPics){
                try{pics.Add(Picture.FromEncoded(img));}catch{}
            }
        }finally{replaying=false;}
        WebReset();
        Chat();
    }
    async void History(){
        if(!CanSwitch()||!SaveDraft())return;
        if(!panel.IsVisible||chatShell==null||panel.Content!=chatShell)Chat();
        StopPlayback();voicePageRoot=null;recordings=null;recordControl=null;
        CloseCapacity();StopTyping();menu=true;
        var root=new DockPanel();var list=new StackPanel();
        var entries=new List<Tuple<Border,string>>();
        var empty=Label("没有匹配的会话",12);empty.Visibility=Visibility.Collapsed;
        Border search=null;string activeQuery="";
        Action<string> filter=query=>{
            activeQuery=query;int hits=0;
            foreach(var pair in entries){
                bool show=pair.Item2.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
                pair.Item1.Visibility=show?Visibility.Visible:Visibility.Collapsed;
                if(show)hits++;
            }
            empty.Visibility=hits==0&&entries.Count>0?Visibility.Visible:Visibility.Collapsed;
            ((TextBlock)search.Child).Text=query.Length==0?"搜索":"清除";
        };
        search=Button("搜索",()=>{
            if(((TextBlock)search.Child).Text=="清除"){filter("");return;}
            var input=new TextBox{Width=198,Height=30,Padding=new Thickness(5),Background=Brushes.Transparent,
                Foreground=SystemInk,CaretBrush=SystemInk,FontWeight=Weights[systemWeight],BorderBrush=ColorOf("#75555555"),MaxLength=100};
            input.TextChanged+=delegate{filter(input.Text.Trim());};
            input.Loaded+=delegate{input.Focus();};
            input.PreviewKeyDown+=(o,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;DismissNumber();}};
            OpenEditor(search,new Border{Child=input,Padding=new Thickness(4),Background=paper});
        });
        SubHeader(root,"历史会话",search);
        var wait=Label("正在读取…",12);
        list.Children.Add(wait);
        root.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false});
        OpenSubpage(root);
        int failed=0;
        string confirmDeleteId=null;
        try{
            var store=Store;
            var summaries=await System.Threading.Tasks.Task.Run(()=>{int f;var s=store.ListSummaries(out f);failed=f;return s;});
            if(subpage!=root||quitting)return;
            list.Children.Remove(wait);
            foreach(var c in summaries){
                string id=c.id;
                string path=store.FileFor(id);
                string name=c.title??"图片会话";
                if(c.hasDraft)name="草稿 · "+name;
                var rowHost=new DockPanel{Margin=new Thickness(0,0,4,5)};
                Border card=null;
                Border del=null;
                del=Button("×",()=>{
                    if(confirmDeleteId!=id){
                        confirmDeleteId=id;
                        ((TextBlock)del.Child).Text="删?";
                        del.ToolTip="再次点击确认删除";
                        return;
                    }
                    if(current!=null&&current.id==id)LeaveConversation(false,true);
                    if(store.Delete(id)){
                        entries.RemoveAll(pair=>pair.Item1==card);
                        list.Children.Remove(card);
                        filter(activeQuery);
                    }else Notice("删除会话失败");
                });
                del.Width=28;del.Height=32;del.Padding=new Thickness(0);del.ToolTip="删除会话";
                ((TextBlock)del.Child).FontSize=12;
                var item=Button("",()=>OpenConversation(path));item.Height=56;item.Padding=new Thickness(6,0,6,0);
                var stack=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                var title=Label(name,13,Ink,true);
                title.TextWrapping=TextWrapping.NoWrap;title.TextTrimming=TextTrimming.CharacterEllipsis;
                stack.Children.Add(title);stack.Children.Add(Label(c.time.ToLocalTime().ToString("yyyy-MM-dd HH:mm")+(c.model==AgentId?"   Agent":c.windowK>0?"   "+LocalChat.ModelLabel(c.model)+" · "+(c.windowK+"K"):"   旧会话"),11,"#555555"));
                item.Child=stack;
                item.ToolTip=name.Length>80?name.Substring(0,80):name;
                Add(rowHost,del,Dock.Right);rowHost.Children.Add(item);
                card=new Border{Child=rowHost,Padding=new Thickness(0,4,0,4),BorderThickness=new Thickness(0,0,0,1),BorderBrush=Hairline};
                entries.Add(Tuple.Create(card,c.search??name));
                if((c.search??name).IndexOf(activeQuery,StringComparison.OrdinalIgnoreCase)<0)card.Visibility=Visibility.Collapsed;
                list.Children.Add(card);
            }
        }catch{failed++;}
        if(subpage!=root||quitting)return;
        list.Children.Remove(wait);
        if(failed>0)list.Children.Add(Label("部分记录无法读取，原文件已保留。"));
        if(list.Children.Count==0)list.Children.Add(Label("发送消息后，会话会自动保存在这里。"));
        list.Children.Add(empty);filter(activeQuery);
    }
}

partial class WinHelper {
    Border ChatTool(string tip,string pathData,Action run,StackPanel owner){
        var b=Button("",run);b.Width=24;b.Height=20;b.Padding=new Thickness(0);b.ToolTip=tip;
        var icon=new System.Windows.Shapes.Path{Data=Geometry.Parse(pathData),Stroke=SystemInk,
            StrokeThickness=1.15,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            StrokeLineJoin=PenLineJoin.Round,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Opacity=.34};
        b.Child=icon;
        owner.MouseEnter+=delegate{icon.Opacity=.72;};owner.MouseLeave+=delegate{icon.Opacity=.34;};
        b.MouseEnter+=delegate{icon.Opacity=1;};b.MouseLeave+=delegate{icon.Opacity=owner.IsMouseOver?.72:.34;};
        System.Windows.Automation.AutomationProperties.SetName(b,tip);
        return b;
    }
    void AddChatTools(Border row,bool mine,bool error,int index){
        var group=(StackPanel)row.Child;var tools=(StackPanel)group.Children[1];
        if(mine){
            tools.Children.Insert(0,ChatTool("编辑并另开分支","M 1,11 L 2,7 L 9,0 L 12,3 L 5,10 Z M 7,2 L 10,5",()=>Branch(index,1),group));
            return;
        }
        if(!error)tools.Children.Add(ChatTool("原文 / 排版","M 4,2 L 0,6 L 4,10 M 9,2 L 13,6 L 9,10 M 8,0 L 5,12",()=>{
            if(pending==null)FormatMessage(row,group.Children.Count==3);
        },group));
        tools.Children.Add(ChatTool("重新生成 · 保留原会话","M 11,5 A 5,5 0 1 0 10.5,9 M 11,1 L 11,5 L 7,5",()=>Branch(index,2),group));
        if(!error)tools.Children.Add(ChatTool("从这里分支","M 2,11 L 2,0 M 2,7 C 2,4 10,7 10,1 M 7,3 L 10,0 L 13,3",()=>Branch(index,0),group));
    }
    void Branch(int index,int action){
        if(AgentMode){Notice("Agent 会话不支持分支");return;}
        if(current==null||pending!=null||index<0||index>=current.rows.Count)return;
        if(box.Text.Length>0||HasAttachments){Notice("请先发送或清空草稿");return;}
        var rows=current.rows;
        int until=index+1;string draft="";
        var files=new System.Collections.Generic.List<Picture>();
        if(action!=0){
            int end=action==1?index:index-1;
            if(end>=0&&rows[end].incomplete)end--;
            if(end<0||!rows[end].mine)return;
            until=end;
            while(until>0&&rows[until-1].mine&&rows[until-1].image!=null)until--;
            for(int j=until;j<=end;j++){
                if(rows[j].image==null)draft=rows[j].text??"";
                else try{files.Add(Picture.FromEncoded(rows[j].image));}
                catch{Notice("无法恢复图片");return;}
            }
        }
        var next=new Conversation{id=Guid.NewGuid().ToString(),time=DateTime.UtcNow,model=model,effort=effort,
            windowK=windowK,contextStart=Math.Min(current.contextStart,until),thinking=effort!="off",title="分支 · "+(current.title??"图片"),rows=rows.GetRange(0,until)};
        if(!LeaveConversation(replacing:true))return;
        LoadThread(next);
        if(until>0){dirty=true;Checkpoint();}
        box.Text=draft;anchor=caret=draft.Length;pics.AddRange(files);DrawTray();
        if(action==2)Submit();
        else if(action==1)StartTyping();
        else Notice("已另开分支");
    }
}
