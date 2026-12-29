using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

partial class WinHelper {
    // One WPF visual tree for the input, messages and empty state. No browser surface.
    readonly Grid conversationHost=new Grid{ClipToBounds=true};
    readonly TextBlock welcome=new TextBlock{
        Text="有什么想问的？",HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
        FontSize=14,Opacity=.88,Margin=new Thickness(0,0,0,36),IsHitTestVisible=false,TextWrapping=TextWrapping.Wrap
    };
    readonly StackPanel timeline=new StackPanel();
    readonly StackPanel waiting=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(10,0,0,9),Visibility=Visibility.Collapsed};
    readonly TextBlock waitingLabel=new TextBlock{FontSize=12,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,0,0)};
    void MountConversation(DockPanel root){
        var parent=conversationHost.Parent as Panel;
        if(parent!=null)parent.Children.Remove(conversationHost);
        if(scroll.Parent==null){
            timeline.Children.Add(messages);timeline.Children.Add(waiting);
            scroll.Background=Brushes.Transparent; // Keep wheel input when messages are read-only.
            scroll.Content=timeline;
            conversationHost.Children.Add(scroll);conversationHost.Children.Add(welcome);
            for(int n=0;n<3;n++){
                var dot=new System.Windows.Shapes.Ellipse{Width=4,Height=4,Fill=messageInk,Margin=new Thickness(0,0,4,0)};
                waiting.Children.Add(dot);
            }
            waitingLabel.Foreground=messageInk;waiting.Children.Add(waitingLabel);
            waiting.IsVisibleChanged+=delegate{
                for(int n=0;n<3;n++){
                    var dot=waiting.Children[n];
                    DoubleAnimation pulse=null;
                    if(waiting.IsVisible&&SystemParameters.ClientAreaAnimation)
                        pulse=new DoubleAnimation(.24,1,TimeSpan.FromMilliseconds(450)){
                            AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,BeginTime=TimeSpan.FromMilliseconds(110*n)};
                    dot.BeginAnimation(UIElement.OpacityProperty,pulse);
                }
            };
        }
        welcome.Foreground=messageInk;welcome.FontWeight=Weights[chatWeight];
        root.Children.Add(conversationHost);
        RefreshConversation();
    }
    void RefreshConversation(){
        bool empty=current==null||current.rows.Count==0;
        welcome.Visibility=empty?Visibility.Visible:Visibility.Collapsed;
        if(empty&&latest!=null)latest.Visibility=Visibility.Collapsed;
        waitingLabel.Text=liveAction;
        waiting.Visibility=!PrivateChat&&!empty&&pending!=null?Visibility.Visible:Visibility.Collapsed;
    }
    void RefreshDisplay(){
        if(!conversationHost.IsVisible)return;
        conversationHost.InvalidateMeasure();
        conversationHost.InvalidateVisual();
        RefreshConversation();
    }
    // Preserve the full original text for copying. Fold only the visual representation.
    UIElement Disclosure(string title,Func<UIElement> build){
        var stack=new StackPanel();
        Border head=null;
        var area=new Border{Margin=new Thickness(7,2,0,6),Padding=new Thickness(7,0,0,0),
            BorderBrush=Hairline,BorderThickness=new Thickness(1,0,0,0),Visibility=Visibility.Collapsed};
        head=Button("›  "+title,()=>{
            bool show=area.Visibility!=Visibility.Visible;
            if(show&&area.Child==null)area.Child=build();
            area.Visibility=show?Visibility.Visible:Visibility.Collapsed;
            ((TextBlock)head.Child).Text=(show?"⌄  ":"›  ")+title;
        });
        head.Height=25;head.Padding=new Thickness(1,0,1,0);head.HorizontalAlignment=HorizontalAlignment.Left;
        var caption=(TextBlock)head.Child;
        caption.TextWrapping=TextWrapping.NoWrap;caption.TextTrimming=TextTrimming.CharacterEllipsis;
        caption.FontSize=12;caption.Foreground=messageInk;head.ToolTip=title;
        stack.Children.Add(head);stack.Children.Add(area);
        return NormalChat(stack);
    }
    UIElement TextDetail(string value,bool source=false){
        var text=Label(String.IsNullOrEmpty(value)?"（空）":value,12);
        text.Foreground=messageInk;text.TextWrapping=TextWrapping.Wrap;
        text.Margin=new Thickness(1,2,1,5);
        if(source)text.FontFamily=new FontFamily("Consolas, Microsoft YaHei UI");
        var group=new StackPanel();
        var copy=CopyAction(false,null,()=>Clipboard.SetText(value??""),group);
        copy.HorizontalAlignment=HorizontalAlignment.Left;
        group.Children.Add(text);group.Children.Add(copy);
        return group;
    }
    UIElement AttachmentView(Imported message){
        var panel=new StackPanel();
        string text=message.text??"";
        int end=text.Length;
        var parts=message.voices;
        for(int n=parts.Length-1;n>=0;n--){
            var item=parts[n];
            if(item==null||item.length<0||item.length>end)return TextDetail(text);
            string part=text.Substring(end-item.length,item.length);
            end-=item.length;
            if(end>0&&text[end-1]=='\n')end--;
            if(end>0&&text[end-1]=='\r')end--;
            string name=item.title??"附件";
            if(item.document&&part.StartsWith(name+"\n",StringComparison.Ordinal))part=part.Substring(name.Length+1);
            panel.Children.Insert(0,Disclosure(name,()=>TextDetail(part)));
        }
        if(end>0)panel.Children.Add(TextDetail(text.Substring(0,end)));
        return panel;
    }
    void AddResult(Border row,Imported message){
        if(message==null||message.mine)return;
        var group=(StackPanel)row.Child;
        if(message.incomplete){
            var interrupted=Label("未完成",12);interrupted.Margin=new Thickness(10,0,0,3);
            group.Children.Insert(1,NormalChat(interrupted));
        }
        if(String.IsNullOrWhiteSpace(message.verification))return;
        var trials=message.trials;
        UIElement detail=trials==null||trials.Count==0?(UIElement)Label(message.verification,12):Disclosure(message.verification,()=>{
            var panel=new StackPanel();int round=0;
            foreach(var trial in trials){
                if(trial==null)continue;
                var t=trial;
                var heading=Label("第 "+(++round)+" 轮 · "+t.lang,12,Ink,true);heading.Foreground=messageInk;
                panel.Children.Add(heading);
                panel.Children.Add(Disclosure("送测源码",()=>TextDetail(t.source,true)));
                if(t.samples==null||t.samples.Length==0)panel.Children.Add(Label("未运行样例",12));
                else for(int i=0;i<t.samples.Length;i++){
                    var pair=t.samples[i];if(pair==null||pair.Length<2)continue;
                    int done=t.actual==null?0:t.actual.Length;
                    string actual=i<done?t.actual[i]:i==done?t.partial:null;
                    string state=i>=done?(i==done&&!String.IsNullOrEmpty(t.error)?"运行异常":"未运行"):
                        (actual??"").Replace("\r\n","\n").TrimEnd('\n')==(pair[1]??"").Replace("\r\n","\n").TrimEnd('\n')?"通过":"不匹配";
                    string content="输入\n"+(pair[0]==""?"（空）":pair[0])+"\n预期输出\n"+pair[1]+"\n实际输出\n"+(actual??"未运行");
                    panel.Children.Add(Disclosure("样例 "+(i+1)+" · "+state,()=>TextDetail(content,true)));
                }
                if(!String.IsNullOrEmpty(t.error))panel.Children.Add(TextDetail(t.error,true));
                if(!String.IsNullOrEmpty(t.review))panel.Children.Add(TextDetail(t.review));
            }
            return panel;
        });
        group.Children.Insert(1,NormalChat(new Border{Child=detail,Margin=new Thickness(9,0,4,3)}));
    }
}
