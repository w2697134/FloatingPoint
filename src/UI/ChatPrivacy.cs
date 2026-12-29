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
        CloseCapacity();StopTyping();
        chatActions.Visibility=hide?Visibility.Collapsed:Visibility.Visible;
        // Reserve the close button's slot so the eye never moves.
        chatDismiss.Visibility=hide?Visibility.Hidden:Visibility.Visible;
        chatHeader.BorderBrush=hide?Brushes.Transparent:Hairline;
        var eye=(System.Windows.Shapes.Path)privacyButton.Child;
        eye.Data=Geometry.Parse(paths[hide?"eye":"eyeOff"]);
        eye.Stroke=hide?Brushes.Gray:SystemInk;
        eye.Opacity=hide ? .62 : 1;
        privacyButton.ToolTip=hide?null:"隐私模式";
        System.Windows.Automation.AutomationProperties.SetName(privacyButton,hide?"恢复聊天界面":"隐私模式");
        conversationHost.Opacity=hide ? .32 : 1;
        messages.IsHitTestVisible=!hide;
        UpdateChatSurface();ApplyMessageColors();RefreshConversation();
        if(follow)scroll.ScrollToEnd();
        else if(anchorRow!=null){
            scroll.UpdateLayout();
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset+anchorRow.TranslatePoint(new Point(),scroll).Y-top);
        }
    }
}
