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
    double lastBubbleWidth;
    Border newChatButton;
    DockPanel subpage;
    Grid chatPages;
    DockPanel chatPageRoot,voicePageRoot;
    void PageHeader(DockPanel root){
        var handle=chatHeader=HeaderLine();
        var line=new DockPanel();
        chatDismiss=IconButton("close","收起 · "+Shortcut(HotkeyId),CloseChat);Add(line,chatDismiss,Dock.Right);
        privacyButton=IconButton("eyeOff","隐私模式",ToggleChatPrivacy,true);
        Add(line,privacyButton,Dock.Right);
        Add(chatActions,MakeClipButton(),Dock.Right);
        Add(chatActions,IconButton("audio","录音列表",VoicePage),Dock.Right);
        newChatButton=IconButton("new","新会话",NewSession,true);
        newChatButton.Width=32;
        Add(chatActions,newChatButton,Dock.Left);
        Add(chatActions,IconButton("history","历史会话",History),Dock.Left);
        chatActions.Children.Add(HandleMark());line.Children.Add(chatActions);
        handle.Child=line;
        Add(root,handle,Dock.Top);
    }
    void Chat()
    {
        StopPlayback();menu=false;
        if(chatShell!=null){
            CloseCapacity();StopTyping();
            if(subpage!=null){var old=subpage;subpage=null;SwitchPage(chatPages,old,chatPageRoot,-1);}
            voicePageRoot=null;recordings=null;recordControl=null;
            chatPageRoot.Visibility=Visibility.Visible;UpdateChatSurface();
            if(panel.Content!=chatShell||!panel.IsVisible)
                PresentShell(chatShell);
            DrawSelectors();DrawChips();DrawTray();Refresh();ShowProgress(activity);
            return;
        }
        var root=new DockPanel();
        PageHeader(root);
        progress=Label("",11,"#656565");
        progress.TextWrapping=TextWrapping.NoWrap;progress.TextTrimming=TextTrimming.CharacterEllipsis;
        progress.Margin=new Thickness(2,0,2,6);
        progress.Visibility=Visibility.Collapsed;
        Add(root,NormalChat(new Border{Child=progress}),Dock.Top);
        sendButton=Button("",()=>{
            if(pending!=null){pending.Cancel();return;}
            if(String.IsNullOrWhiteSpace(box.Text)&&!HasAttachments)StartTyping();else Submit();
        },true);
        sendButton.Background=Brushes.Transparent;
        sendButton.MouseLeave+=(o,e)=>sendButton.Background=Brushes.Transparent;
        arrow.Stroke=SystemInk;
        sendButton.Width=sendButton.Height=28;sendButton.Padding=new Thickness(0);
        sendButton.CornerRadius=new CornerRadius(14);

        field=InputField();
        field.Margin=new Thickness(0,0,29,0);field.Background=Brushes.Transparent;
        selectors=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        DrawSelectors();
        var fit=new Viewbox{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Left,Child=selectors};
        fit.Height=27;
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        actions.Children.Add(MakeAudioAttach());actions.Children.Add(sendButton);
        var controls=new DockPanel{Margin=new Thickness(3,0,4,4)};
        Add(controls,actions,Dock.Right);controls.Children.Add(fit);
        var input=new DockPanel();Add(input,NormalChat(controls),Dock.Bottom);
        NormalChat(fit); // Compact windows move the selectors outside the toolbar.
        Action adapt=()=>{
            bool small=panel.Width<290&&panel.Height>320;
            if(small&&controls.Children.Contains(fit)){
                controls.Children.Remove(fit);fit.Margin=new Thickness(5,0,0,1);
                DockPanel.SetDock(fit,Dock.Bottom);input.Children.Insert(1,fit);
            }else if(!small&&input.Children.Contains(fit)){
                input.Children.Remove(fit);fit.Margin=new Thickness(0);controls.Children.Add(fit);
            }
        };
        input.SizeChanged+=delegate{adapt();};
        var entry=new Grid();entry.Children.Add(field);
        System.Windows.Automation.AutomationProperties.SetName(box,"输入消息");
        System.Windows.Automation.AutomationProperties.SetName(sendButton,"发送或停止");
        placeholder=Label("输入消息…",13);
        placeholder.Margin=new Thickness(12,0,0,0);placeholder.IsHitTestVisible=false;
        entry.Children.Add(placeholder);entry.Children.Add(NormalChat(LanguageButton()));
        privateHint=Label("",11);privateHint.Foreground=messageInk;privateHint.Visibility=Visibility.Collapsed;
        privateHint.Margin=new Thickness(3,0,8,0);privateHint.IsHitTestVisible=false;
        var inputLine=new DockPanel();Add(inputLine,privateHint,Dock.Right);inputLine.Children.Add(entry);
        input.Children.Add(inputLine);
        composer=new Border{Child=input,Background=Brushes.Transparent,CornerRadius=new CornerRadius(14),
            BorderThickness=new Thickness(1),BorderBrush=rim,Margin=new Thickness(0,5,0,0),SnapsToDevicePixels=true};
        Add(root,composer,Dock.Bottom);
        chips=new StackPanel();
        chips.Margin=new Thickness(0,1,0,1);
        DrawChips();
        tray=new WrapPanel{Orientation=Orientation.Horizontal};
        // The two attachment types share one scroll budget on compact windows.

        var attachments=new StackPanel();attachments.Children.Add(tray);attachments.Children.Add(chips);
        var media=new ScrollViewer{Content=attachments,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false};
        root.SizeChanged+=delegate{media.MaxHeight=Math.Min(138,Math.Max(24,root.ActualHeight*.26));};
        media.MaxHeight=96;Add(root,NormalChat(media),Dock.Bottom);
        var jump=Button("↓",()=>scroll.ScrollToEnd());jump.Width=28;jump.Height=22;jump.Padding=new Thickness(0);
        jump.ToolTip="回到最新消息";jump.HorizontalAlignment=HorizontalAlignment.Right;
        jump.Visibility=Visibility.Collapsed;latest=jump;
        Add(root,NormalChat(new Border{Child=jump}),Dock.Bottom);
        scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Hidden;
        scroll.Focusable=false;scroll.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
        MountConversation(root);
        chatPageRoot=root;chatPages=new Grid{ClipToBounds=true};chatPages.Children.Add(root);
        MountCandidates();
        chatShell=WithGrips(chatPages);PresentShell(chatShell);DrawTray();scroll.ScrollToEnd();
        ShowProgress(activity);
    }
    void Refresh()
    {
        if(menu||field==null||selectors==null||sendButton==null)return;
        UpdatePrivateHint();
        if(placeholder!=null)placeholder.Visibility=box.Text.Length==0&&!typing?Visibility.Visible:Visibility.Collapsed;
        var desired=pending==null?(UIElement)arrow:stopGlyph;
        if(sendButton.Child!=desired)sendButton.Child=desired;
        sendButton.IsEnabled=!importing;if(audioAttach!=null)audioAttach.IsEnabled=pending==null&&!importing;
        sendButton.ToolTip=pending==null?"发送 · Shift + Enter 换行":"停止生成";
        selectors.IsEnabled=pending==null;selectors.Opacity=selectors.IsEnabled?1:.63;
        

        sendButton.Opacity=pending==null&&box.Text.Length==0&&!HasAttachments ? .6:1;
        measure.Text=box.Text.EndsWith("\n")?box.Text+" ":box.Text;
        measure.Measure(new Size(Math.Max(20,panel.Width-99),Double.PositiveInfinity));
        field.Height=PrivateChat?38:Limit(Math.Ceiling(measure.DesiredSize.Height)+14,38,Limit(panel.Height-(pics.Count>0?191:143),38,100));
        double width=Math.Floor((panel.Width-40)*.84);
        if(width!=lastBubbleWidth){
            lastBubbleWidth=width;
            foreach(Border b in messages.Children){
                var text=b.Tag as TextBox;
                b.MaxWidth=text!=null&&text.Tag is bool&&!(bool)text.Tag?Math.Max(100,panel.Width-45):width;
            }
        }
        if(typing)Dispatcher.BeginInvoke(new Action(PlaceCaret),DispatcherPriority.Loaded);
    }
}
