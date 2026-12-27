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
    void SetModel(string next){
        if(pending!=null)return;
        CloseCapacity();
        if(confirmingAccess||model==next)return;
        string draft=box.Text;var files=pics.ToArray();var voiceDraft=attached.ToArray();var docs=documents.ToArray();
        if(!LeaveConversation(false))return;

        model=next;if(!IsCloud)windowK=DefaultWindowK;effort="off";attached.AddRange(voiceDraft);documents.AddRange(docs);DrawChips();
        box.Text=draft;anchor=caret=draft.Length;pics.AddRange(files);DrawTray();
        DrawSelectors();Refresh();WebTheme();
    }
    void ChangeOption(int size){
        if(pending!=null||size<4||size>32)return;
        windowK=size;SaveSelection();
    }
    void SaveSelection(){
        CloseCapacity();
        if(current!=null){current.windowK=windowK;current.thinking=effort!="off";current.effort=effort;dirty=true;Checkpoint();}
        DrawSelectors();Refresh();
    }
    Border MenuChoice(string name,Action click,bool active){
        var b=Button("",click);b.Height=29;b.Padding=new Thickness(9,0,9,0);b.CornerRadius=new CornerRadius(7);
        var mark=Label(active?"✓":"",12,Ink,true);
        var caption=Label(name,12,active?"#161616":"#555555",active);
        b.Child=Row(mark,caption);
        Emphasize(b,caption);
        return b;
    }
    Border Options(bool models){
        var list=new StackPanel{Width=models?176:108};
        var heading=Label(models?"模型":"思考",11,"#626262",true);
        heading.Margin=new Thickness(5,3,0,7);list.Children.Add(heading);
        bool oll=Endpoint.Active.Protocol=="Ollama";
        string[] ids=models?new[]{"chat",AgentId,"setup"}:oll?new[]{"off","on"}:new[]{"off","low","medium","high"};
        string[] names=models?new[]{"普通聊天","Agent","接口设置…"}:oll?new[]{"关","开"}:new[]{"关","低","中","高"};
        for(int i=0;i<ids.Length;i++){
            string id=ids[i];bool active=id==(models?model:effort);
            var b=MenuChoice(names[i],()=>{
                if(id=="setup"){
                    if(pending!=null||confirmingAccess||!SaveDraft())return;
                    CloseCapacity();StopTyping();
                    try{if(Connection.Edit()){NewSession();effort="off";DrawSelectors();}}
                    finally{StartTyping();}
                }else if(models)SetModel(id);else if(pending==null){effort=id;SaveSelection();}
            },active);
            b.Margin=new Thickness(0,0,0,1);list.Children.Add(b);
        }
        if(models&&Connection.Profiles.Count>1){
            list.Children.Add(new Border{Height=1,Background=Hairline,Margin=new Thickness(4,5,4,5)});
            var sub=Label("已保存配置",11,"#626262",true);
            sub.Margin=new Thickness(5,1,0,5);list.Children.Add(sub);
            foreach(var prof in Connection.Profiles){
                string pid=prof.Id;
                bool active=Endpoint.Active!=null&&Endpoint.Active.Id==pid;
                string label=prof.DisplayName;
                if(label.Length>18)label=label.Substring(0,17)+"…";
                var b=MenuChoice(label,()=>{
                    if(pending!=null||confirmingAccess||active)return;
                    CloseCapacity();
                    if(Connection.Select(pid)){NewSession();effort="off";DrawSelectors();}
                },active);
                b.ToolTip=prof.DisplayName;
                b.Margin=new Thickness(0,0,0,1);list.Children.Add(b);
            }
        }
        return new Border{Child=list,Background=paper,BorderBrush=Brushes.Transparent,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(8)};
    }
    Border CompactButton(string label,Action click,bool active){
        var b=Button(label,click);b.Padding=new Thickness(5,0,5,0);
        b.Height=23;b.CornerRadius=new CornerRadius(6);
        var caption=(TextBlock)b.Child;caption.FontSize=11;caption.TextWrapping=TextWrapping.NoWrap;
        caption.FontWeight=active?FontWeights.Bold:Weights[systemWeight];
        var icon=new System.Windows.Shapes.Path{Data=Geometry.Parse("M 0,0 L 3,3 L 6,0"),Stroke=caption.Foreground,StrokeThickness=1.1,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,1,0,0)};
        b.Child=null;b.Child=Row(icon,caption);
        b.Background=Brushes.Transparent;
        b.MouseLeave+=(o,e)=>b.Background=Brushes.Transparent;
        return b;
    }
    int LastUsage { get{return current==null?0:current.inputTokens+current.outputTokens;} }
    string UsageDetail(){
        if(LastUsage==0)return "暂无统计 · 上下文容量 "+Capacity.ToString("N0")+" tokens";
        return "上轮输入 "+current.inputTokens.ToString("N0")+" · 生成 "+current.outputTokens.ToString("N0")+
            "\n合计 "+LastUsage.ToString("N0")+" / 当前容量 "+Capacity.ToString("N0")+" tokens"+(current.omitted>0?"\n上轮未带入最早 "+current.omitted+" 轮":"");
    }
    static bool ReadCapacity(string text,out int k){
        return Int32.TryParse(text,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out k)&&k>=4&&k<=32;
    }
    int StepCapacity(string text,int delta){
        int k;if(!Int32.TryParse(text,out k))k=windowK;
        return Math.Max(4,Math.Min(32,k+delta));
    }
    void ConfirmCapacity(string text){
        int k;if(ReadCapacity(text,out k))ChangeOption(k);
    }
    void OpenCapacity(Border target){
        if(pending!=null)return;
        CloseCapacity();StopTyping();
        OpenEditor(target,CapacityMenu());
    }
    void OpenEditor(Border target,Border content){
        CloseCapacity();StopTyping();
        content.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        var pt=target.PointToScreen(new Point(0,target.ActualHeight));
        var area=Screen.FromPoint(new System.Drawing.Point((int)pt.X,(int)pt.Y)).WorkingArea;
        var w=new Window{Owner=panel,Topmost=true,ShowInTaskbar=false,WindowStyle=WindowStyle.None,
            ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Background=Brushes.Transparent,
            SizeToContent=SizeToContent.WidthAndHeight,FontFamily=panel.FontFamily,Content=content};
        w.Left=Limit(pt.X/D,area.Left/D,area.Right/D-content.DesiredSize.Width);
        double y=pt.Y/D+3;
        if(y+content.DesiredSize.Height>area.Bottom/D)y=pt.Y/D-target.ActualHeight-3-content.DesiredSize.Height;
        w.Top=Math.Max(area.Top/D,y);
        var limit=new PressLimit();
        w.PreviewKeyDown+=(o,e)=>{
            if(!limit.Accept((int)e.Key,true)){e.Handled=true;return;}
            if(e.Key==Key.Escape){e.Handled=true;DismissNumber();}
        };
        w.PreviewKeyUp+=(o,e)=>{limit.Accept((int)e.Key,false);};
        w.Deactivated+=delegate{if(capacityWindow==w)DismissNumber();};
        w.Closed+=delegate{if(capacityWindow==w)capacityWindow=null;};
        Privacy.Protect(w);Reveal(content);capacityWindow=w;w.Show();
    }
    Border CapacityMenu(){
        var list=new StackPanel{Width=152};
        var heading=Label("上下文",11,"#626262",true);heading.Margin=new Thickness(6,2,0,5);list.Children.Add(heading);
        foreach(int k in new[]{8,16}){
            int size=k;
            var item=MenuChoice(size+"K",()=>ChangeOption(size),windowK==size);
            item.Height=28;item.Margin=new Thickness(0,0,0,3);list.Children.Add(item);
        }
        var custom=Label("自定义  ·  4–32K",11,"#737373");
        custom.Margin=new Thickness(6,6,0,5);list.Children.Add(custom);
        var value=new TextBox{Text=windowK.ToString(),FontSize=14,FontWeight=FontWeights.SemiBold,
            Foreground=SystemInk,Background=Brushes.Transparent,BorderThickness=new Thickness(0),
            VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Center,
            SelectionBrush=ColorOf("#999999"),CaretBrush=ColorOf(Accent),FocusVisualStyle=null,ContextMenu=null,
            MaxLength=2,AllowDrop=false,IsUndoEnabled=false};
        InputMethod.SetIsInputMethodEnabled(value,false);
        var step=new StackPanel{Width=25};
        var suffix=Label("K",12,"#686868");suffix.Margin=new Thickness(0,0,6,0);
        var fieldBox=new Border{Child=Row(step,Row(suffix,value)),Height=34,CornerRadius=new CornerRadius(7),
            Background=Brushes.Transparent,BorderThickness=new Thickness(0,0,0,1),BorderBrush=ColorOf("#35606060")};
        var apply=Button("确认",()=>ConfirmCapacity(value.Text),true);
        apply.Height=34;apply.Width=51;apply.Margin=new Thickness(6,0,0,0);apply.CornerRadius=new CornerRadius(7);
        Action validate=()=>{
            int k;bool valid=ReadCapacity(value.Text,out k);
            apply.IsEnabled=valid;apply.Opacity=valid?1:0.38;
            fieldBox.BorderBrush=ColorOf(!valid?"#404040":value.IsKeyboardFocused?"#95606060":"#35606060");
        };
        Action<int> move=delta=>{
            value.Text=StepCapacity(value.Text,delta).ToString();
            value.Focus();value.SelectAll();
        };
        foreach(int dir in new[]{1,-1}){
            int d=dir;
            var b=Button("",()=>move(d));
            b.Height=16;b.Padding=new Thickness(0);b.CornerRadius=new CornerRadius(4);
            b.Background=Brushes.Transparent;b.MouseLeave+=delegate{b.Background=Brushes.Transparent;};
            b.Child=new System.Windows.Shapes.Path{
                Data=Geometry.Parse(d>0?"M 1,5 L 5,1 L 9,5":"M 1,1 L 5,5 L 9,1"),
                Stroke=SystemInk,StrokeThickness=1.5,StrokeStartLineCap=PenLineCap.Round,
                StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,
                VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
            System.Windows.Automation.AutomationProperties.SetName(b,d>0?"增加 1K":"减少 1K");
            step.Children.Add(b);
        }
        value.TextChanged+=delegate{validate();};
        value.GotKeyboardFocus+=delegate{value.SelectAll();validate();};
        value.LostKeyboardFocus+=delegate{validate();};
        value.PreviewKeyDown+=(o,e)=>{
            if(e.Key==Key.Up||e.Key==Key.Down){e.Handled=true;move(e.Key==Key.Up?1:-1);}
            if(e.Key==Key.Enter)e.Handled=true;
        };
        value.PreviewTextInput+=(o,e)=>{foreach(char ch in e.Text)if(ch<'0'||ch>'9')e.Handled=true;};
        DataObject.AddPastingHandler(value,(o,e)=>{
            string t=e.DataObject.GetData(DataFormats.UnicodeText) as string;
            if(String.IsNullOrEmpty(t)||t.Length+value.Text.Length-value.SelectionLength>2){e.CancelCommand();return;}
            foreach(char ch in t)if(ch<'0'||ch>'9')e.CancelCommand();
        });
        validate();list.Children.Add(Row(apply,fieldBox));
        list.Loaded+=delegate{value.Focus();value.SelectAll();};
        return new Border{Child=list,Background=paper,BorderBrush=Brushes.Transparent,
            BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(8)};
    }
    void OpenOptions(Border target,Border content){
        if(pending!=null)return;
        CloseCapacity();StopTyping();
        capacityPopup=new System.Windows.Controls.Primitives.Popup{PlacementTarget=target,
            Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,VerticalOffset=3,
            StaysOpen=false,AllowsTransparency=true,Focusable=false,Child=content};
        Reveal(content);Privacy.Open(capacityPopup);
    }
    void DrawSelectors(){
        selectors.Children.Clear();
        Border provider=null,capacity=null,level=null;
        string name=Endpoint.Active.Model;
        provider=CompactButton(AgentMode?"Agent":name.Length>10?name.Substring(0,9)+"…":name,()=>OpenOptions(provider,Options(true)),IsCloud);
        provider.ToolTip=name+" · "+Endpoint.Active.Protocol;
        if(AgentMode){
            var dir=IconButton("folder","打开 "+Workspace,OpenAgentWorkspace);
            dir.Height=dir.Width=25;
            level=CompactButton("思考"+EffortLabel,()=>OpenOptions(level,Options(false)),effort!="off");
        if(Endpoint.Active.Protocol=="Gemini"||Endpoint.Active.Protocol=="Anthropic")level.Visibility=Visibility.Collapsed;
            selectors.Children.Add(provider);selectors.Children.Add(dir);selectors.Children.Add(level);selectors.Children.Add(AccessButton());
            return;
        }
        capacity=CompactButton(windowK+"K",()=>OpenCapacity(capacity),false);
        capacity.ToolTip="对话上下文预算";
        level=CompactButton("思考"+EffortLabel,()=>OpenOptions(level,Options(false)),effort!="off");
        if(Endpoint.Active.Protocol=="Gemini"||Endpoint.Active.Protocol=="Anthropic")level.Visibility=Visibility.Collapsed;
        level.ToolTip="选择思考程度";
        foreach(var b in new[]{provider,capacity,level})selectors.Children.Add(b);
        double pct=100.0*LastUsage/Capacity;
        var color=ColorOf(pct>=90?"#101010":pct>=75?"#282828":Accent);
        var meter=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,0,0),
            Background=Brushes.Transparent,ToolTip=UsageDetail()};
        var bar=new Grid{Width=18,Height=4,Margin=new Thickness(0,0,3,0)};
        bar.Children.Add(new Border{Background=ColorOf("#40606060"),CornerRadius=new CornerRadius(2)});
        bar.Children.Add(new Border{Width=LastUsage==0?0:Math.Max(1,Math.Min(18,pct*.18)),HorizontalAlignment=HorizontalAlignment.Left,
            Background=color,CornerRadius=new CornerRadius(2)});
        if(panel.Width>=388)meter.Children.Add(bar);
        var label=Label(LastUsage==0?(current==null?"0%":"—"):pct<1?"<1%":pct>100?">100%":Math.Floor(pct)+"%",11,systemTextColor,true);
        if(pct>=75)label.FontWeight=FontWeights.Bold;label.TextWrapping=TextWrapping.NoWrap;
        meter.Children.Add(label);selectors.Children.Add(meter);
    }
}
