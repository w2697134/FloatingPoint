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
    void ChooseConnection(){
        if(managingProviders||importing||pending!=null)return;
        OpenOptions(modelTarget,Options(true));
    }
    void SwitchLocation(bool cloud){
        CloseCapacity();
        if(managingProviders||importing||pending!=null)return;
        string id;
        var selected=Connection.Recent(cloud,out id);
        if(selected!=null){PickProvider(selected,id);return;}
        StopTyping();managingProviders=true;
        try{
            if(!Connection.Edit(true,null,cloud))return;
        }finally{managingProviders=false;StartTyping();}
        selected=Connection.Recent(cloud,out id);
        if(selected!=null)PickProvider(selected,id);
    }
    Border LocationButton(bool cloud){
        string id;
        var saved=Connection.Recent(cloud,out id);
        string caption=cloud?"云端":"本地";
        var b=Button("",()=>SwitchLocation(cloud));
        bool selected=CustomModel&&model==Connection.ActiveId&&saved==Endpoint.Active&&id==saved.Model;
        var row=new DockPanel();
        var title=Label((selected?"✓  ":"")+caption,12,Ink,true);
        title.Width=66;
        Add(row,title,Dock.Left);
        var detail=Label(saved==null?"＋ 配置":id,11,Ink);
        detail.TextWrapping=TextWrapping.NoWrap;detail.TextTrimming=TextTrimming.CharacterEllipsis;
        detail.TextAlignment=TextAlignment.Right;
        detail.Opacity=.78;row.Children.Add(detail);
        b.Child=row;b.Height=31;b.Padding=new Thickness(7,0,7,0);
        b.ToolTip=saved==null?"配置"+caption+"模型":saved.Caption+" · "+id;
        System.Windows.Automation.AutomationProperties.SetName(b,caption+" "+detail.Text);
        return b;
    }
    Border modelTarget;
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
    bool managingProviders;
    void ManageProviders(){
        if(managingProviders||importing||pending!=null){if(pending!=null)Notice("请先等待当前回复结束");return;}
        if(!SaveDraft())return;
        CloseCapacity();StopTyping();
        var before=Endpoint.Active;
        managingProviders=true;
        try{Connection.Manage();}
        finally{managingProviders=false;}
        if(before!=Endpoint.Active){
            if(!LeaveConversation(false))return;
            model=Connection.ActiveId;
            effort="off";
            if(chatShell!=null){DrawSelectors();Refresh();}
        }
        OtherPage();
    }
    void PickProvider(Endpoint profile,string id){
        CloseCapacity();
        if(pending!=null||importing||managingProviders)return;
        bool same=model==Connection.ActiveId&&CustomModel&&profile==Endpoint.Active&&profile.Model==id;
        if(!same&&(current!=null||CustomModel)&&!SaveDraft())return;
        try{Connection.Remember(profile,id);}catch{Notice("无法保存模型选择，请检查磁盘权限");return;}
        if(same){StartTyping();return;}
        if((current!=null||CustomModel)&&!LeaveConversation(false))return;
        Connection.Activate(profile,id);model=Connection.ActiveId;
        effort="off";
        DrawSelectors();Refresh();RefreshConversation();StartTyping();
    }
    Border Options(bool models){
        var list=new StackPanel{Width=models?235:108};
        var heading=Label(models?"模型":"思考",11,"#626262",true);
        heading.Margin=new Thickness(5,3,0,7);list.Children.Add(heading);
        bool remoteStyle=CustomModel&&Endpoint.Active!=null&&Endpoint.Active.Protocol!="Ollama";
        bool deep=remoteStyle&&Endpoint.Active.Protocol=="DeepSeek";
        string[] ids=models?new string[0]:deep?new[]{"off","low","high","max"}:remoteStyle?new[]{"off","low","medium","high"}:new[]{"off","on"};
        string[] names=models?new string[0]:deep?new[]{"关","低","高","最高"}:remoteStyle?new[]{"关","低","中","高"}:new[]{"关","开"};
        for(int i=0;i<ids.Length;i++){
            string id=ids[i];bool active=id==(models?model:effort);
            var b=MenuChoice(names[i],()=>{
                if(pending==null){effort=id;SaveSelection();}
            },active);
            b.Margin=new Thickness(0,0,0,1);list.Children.Add(b);
        }
        if(models){
            list.Children.Add(LocationButton(false));
            list.Children.Add(LocationButton(true));
            if(Connection.Groups.Count>0){
                list.Children.Add(new Border{Height=1,Background=Hairline,Margin=new Thickness(6,4,6,4)});
                AddModelGroups(list);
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
        string name=CustomModel?Connection.ModelName(model):"";
        modelTarget=provider=CompactButton(CustomModel?(name.Length>10?name.Substring(0,9)+"…":name):"选择模型",ChooseConnection,CustomModel);
        provider.ToolTip=CustomModel?(IsCloud?"云端 · ":"本地 · ")+name:"配置本地或云端模型";
        capacity=CompactButton(windowK+"K",()=>OpenCapacity(capacity),false);
        capacity.ToolTip="对话上下文预算";
        level=CompactButton("思考"+EffortLabel,()=>OpenOptions(level,Options(false)),effort!="off");
        if(CustomModel&&Endpoint.Active!=null&&(Endpoint.Active.Protocol=="Gemini"||Endpoint.Active.Protocol=="Anthropic"))level.Visibility=Visibility.Collapsed;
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
