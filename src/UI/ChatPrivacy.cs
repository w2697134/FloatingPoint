using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

partial class WinHelper {
    readonly DockPanel chatActions=new DockPanel();
    readonly SolidColorBrush messageInk=new SolidColorBrush();
    Border privacyButton,chatHeader,chatFrame;
    bool PrivateChat {get{return chatActions.Visibility==Visibility.Collapsed;}}

    // A single visibility source also covers controls created mid-stream.
    T NormalChat<T>(T control) where T:FrameworkElement {
        control.SetBinding(UIElement.VisibilityProperty,new Binding("Visibility"){Source=chatActions,Mode=BindingMode.OneWay});
        return control;
    }
    void UpdateChatSurface(){
        if(chatFrame!=null)chatFrame.Background=PrivateChat&&subpage==null?ColorOf("#01808080"):paper;
    }
    // Action icons share a style so both existing and incoming replies follow the mode.
    readonly SolidColorBrush actionInk=new SolidColorBrush();
    Style actionStyle;
    Style MessageActionStyle(){
        if(actionStyle!=null)return actionStyle;
        actionStyle=new Style(typeof(System.Windows.Shapes.Path));
        actionStyle.Setters.Add(new Setter(UIElement.OpacityProperty,.34));
        var visible=new DataTrigger{Binding=new Binding("Visibility"){Source=chatActions},Value=Visibility.Collapsed};
        visible.Setters.Add(new Setter(UIElement.OpacityProperty,.92));
        actionStyle.Triggers.Add(visible);
        return actionStyle;
    }
    TextBlock privateHint;
    void UpdatePrivateHint(){
        if(privateHint==null)return;
        int count=attached.Count+documents.Count+pics.Count;
        // Never submit an attachment without a visible indication, even with the tray hidden.
        string text=count>0?"附件 × "+count:pending!=null?"…":"";
        privateHint.Text=text;
        privateHint.Visibility=PrivateChat&&text.Length>0?Visibility.Visible:Visibility.Collapsed;
    }
    static readonly Brush privateRim=ColorOf("#54808080"),privateActiveRim=ColorOf("#84808080");
    void UpdateComposerRim(){
        if(composer==null)return;
        composer.BorderBrush=PrivateChat?(typing?privateActiveRim:privateRim):(typing?activeRim:rim);
    }
    void ToggleChatPrivacy(){
        if(subpage!=null||menu)return;
        bool hide=!PrivateChat;
        bool follow=scroll.ScrollableHeight-scroll.VerticalOffset<28;
        FrameworkElement anchorRow=null;
        double top=0;
        if(!follow){
            foreach(Border row in messages.Children){
                if(!row.IsVisible||row.Tag==null)continue;
                top=row.TranslatePoint(new Point(),scroll).Y;
                if(top+row.ActualHeight>0){anchorRow=row;break;}
            }
        }
        CloseCapacity();
        chatActions.Visibility=hide?Visibility.Collapsed:Visibility.Visible;
        // Reserve the close button's slot so the eye never moves.
        chatDismiss.Visibility=hide?Visibility.Hidden:Visibility.Visible;
        chatHeader.BorderBrush=hide?Brushes.Transparent:Hairline;
        var eye=(System.Windows.Shapes.Path)privacyButton.Child;
        eye.Data=Geometry.Parse(paths[hide?"eye":"eyeOff"]);
        eye.Stroke=hide?ColorOf("#72767B"):SystemInk;
        eye.RenderTransformOrigin=new Point(.5,.5);
        eye.RenderTransform=hide?new ScaleTransform(1.14,1.14):Transform.Identity;
        privacyButton.ToolTip=hide?null:"隐私模式";
        System.Windows.Automation.AutomationProperties.SetName(privacyButton,hide?"恢复聊天界面":"隐私模式");
        conversationHost.Opacity=hide ? .68 : 1;
        composer.Opacity=hide ? .74 : 1;
        field.Margin=new Thickness(0,0,hide?0:29,0);
        placeholder.Foreground=hide?messageInk:SystemInk;
        candidateCard.Opacity=hide ? .78 : 1;
        candidateCard.BorderBrush=hide?Brushes.Transparent:rim;
        UpdateComposerRim();UpdateChatSurface();ApplyMessageColors();Refresh();RefreshConversation();
        if(Composing)DrawCandidates();
        if(follow)scroll.ScrollToEnd();
        else if(anchorRow!=null){
            scroll.UpdateLayout();
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset+anchorRow.TranslatePoint(new Point(),scroll).Y-top);
        }
    }
}
