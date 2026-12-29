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
    void AddMessage(string text,bool mine,bool error=false)
    {
        Record(new Imported{mine=mine,text=text,error=error});
        RenderMessage(text,mine,error);
    }
    Border CopyAction(bool mine,TextBox text,Action copy,StackPanel group){
        var glyph=new System.Windows.Shapes.Path{
            StrokeThickness=1.1,Stroke=actionInk,StrokeLineJoin=PenLineJoin.Round,
            StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            Style=MessageActionStyle(),IsHitTestVisible=false};
        if(text!=null)glyph.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
            new System.Windows.Data.Binding("Foreground"){Source=text,Mode=System.Windows.Data.BindingMode.OneWay});
        var sheets=Geometry.Parse("M 2,3.5 H 6.5 Q 8,3.5 8,5 V 9.5 Q 8,11 6.5,11 H 2 Q .5,11 .5,9.5 V 5 Q .5,3.5 2,3.5 Z M 3.5,1.5 Q 3.75,.5 5,.5 H 9.5 Q 11,.5 11,2 V 6.5 Q 11,7.75 10,8");
        var check=Geometry.Parse("M .5,5.5 L 4.2,9 L 11,1.8");
        glyph.Data=sheets;
        var button=new Border{Width=24,Height=20,Padding=new Thickness(0),Background=Brushes.Transparent,
            HorizontalAlignment=mine?HorizontalAlignment.Right:HorizontalAlignment.Left,
            Margin=new Thickness(text==null?0:5,0,text==null?0:5,0),Child=glyph,Cursor=Cursors.Hand};
        var reset=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(950)};
        Action fade=()=>{
            double? target=glyph.Data==check||button.IsMouseOver ? 1.0 : group.IsMouseOver&&!PrivateChat ? (double?).72 : null;
            glyph.BeginAnimation(UIElement.OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation{
                From=glyph.Opacity,To=target,Duration=TimeSpan.FromMilliseconds(110),
                FillBehavior=target.HasValue?System.Windows.Media.Animation.FillBehavior.HoldEnd:System.Windows.Media.Animation.FillBehavior.Stop});
        };
        reset.Tick+=delegate{reset.Stop();glyph.Data=sheets;fade();};
        Action runCopy=()=>{
            try{copy();}catch(Exception){Notice("复制失败，请重试");return;}
            glyph.Data=check;fade();reset.Stop();reset.Start();
        };
        button.MouseLeftButtonDown+=(o,e)=>{e.Handled=true;button.CaptureMouse();};
        button.MouseLeftButtonUp+=(o,e)=>{
            if(!button.IsMouseCaptured)return;
            e.Handled=true;button.ReleaseMouseCapture();if(button.IsMouseOver)runCopy();
        };
        group.MouseEnter+=delegate{fade();};group.MouseLeave+=delegate{fade();};
        button.MouseEnter+=delegate{fade();};button.MouseLeave+=delegate{fade();};
        System.Windows.Automation.AutomationProperties.SetName(button,"复制整条消息");
        return button;
    }
    Border MessageRow(Border body,bool mine,TextBox text,Action copy){
        var group=new StackPanel{Background=Brushes.Transparent};
        body.Margin=new Thickness(0);body.HorizontalAlignment=HorizontalAlignment.Stretch;
        group.Children.Add(body);
        var tools=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=mine?HorizontalAlignment.Right:HorizontalAlignment.Left};
        var action=CopyAction(mine,text,copy,group);
        action.Margin=new Thickness(mine?0:5,0,mine?5:0,0);
        tools.Children.Add(action);group.Children.Add(tools);
        var row=new Border{Child=group,Tag=text,MaxWidth=lastBubbleWidth>0?lastBubbleWidth:250,Margin=new Thickness(0,0,3,7),
            HorizontalAlignment=mine?HorizontalAlignment.Right:HorizontalAlignment.Left};
        return text==null?NormalChat(row):row;
    }
    Brush UserTint(){
        if(PrivateChat)return Brushes.Transparent;
        var c=ChatInk.Color;
        return new SolidColorBrush(Color.FromArgb((byte)Math.Round(c.A*Curve(.05,.13,.21,1.6)),c.R,c.G,c.B));
    }
    void RenderMessage(string text,bool mine,bool error){
        var t=new TextBox{
            Text=text,IsReadOnly=true,Focusable=false,IsTabStop=false,IsInactiveSelectionHighlightEnabled=true,
            Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0),FontSize=14,
            TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,ContextMenu=null,
            Foreground=error?SystemInk:messageInk,FontWeight=Weights[error?systemWeight:chatWeight],SelectionBrush=ColorOf(mine?"#999999":"#A8A8A8"),
            SelectionOpacity=.55,Cursor=Cursors.IBeam};
        if(!error)t.Tag=mine;
        var bubble=new Border{Child=t,Background=mine?UserTint():Brushes.Transparent,MaxWidth=Double.PositiveInfinity,
            Padding=mine?new Thickness(12,7,12,7):new Thickness(10,5,10,0),CornerRadius=new CornerRadius(15),
            BorderBrush=Brushes.Transparent,BorderThickness=new Thickness(1),
            HorizontalAlignment=mine?HorizontalAlignment.Right:HorizontalAlignment.Left,Margin=new Thickness(0,0,3,7)};
        int anchor=0,clicks=0;
        Point down=new Point();
        bubble.PreviewMouseLeftButtonDown+=(o,e)=>{
            if(bubble.Child!=t)return;
            e.Handled=true;
            foreach(Border b in messages.Children)if(b.Tag is TextBox)((TextBox)b.Tag).Select(0,0);
            clicks=e.ClickCount;down=e.GetPosition(t);anchor=CharAt(t,down);bubble.CaptureMouse();
        };
        bubble.PreviewMouseMove+=(o,e)=>{
            if(!bubble.IsMouseCaptured)return;
            var p=e.GetPosition(scroll);
            if(p.Y<6)scroll.ScrollToVerticalOffset(scroll.VerticalOffset-12);
            if(p.Y>scroll.ActualHeight-6)scroll.ScrollToVerticalOffset(scroll.VerticalOffset+12);
            int end=CharAt(t,e.GetPosition(t));
            t.Select(Math.Min(anchor,end),Math.Abs(end-anchor));
        };
        bubble.PreviewMouseLeftButtonUp+=(o,e)=>{
            if(!bubble.IsMouseCaptured)return;
            e.Handled=true;bubble.ReleaseMouseCapture();
            if((e.GetPosition(t)-down).Length<3||t.SelectionLength==0){if(clicks<2)return;t.SelectAll();}
            CopySelection(t);
        };
        bubble.PreviewMouseRightButtonUp+=(o,e)=>{if(bubble.Child!=t)return;e.Handled=true;if(t.SelectionLength==0)t.SelectAll();CopySelection(t);};
        var row=MessageRow(bubble,mine,t,()=>Clipboard.SetText(t.Text));
        messages.Children.Add(row);
        AddChatTools(row,mine,error,messages.Children.Count-1);
        row.MaxWidth=mine?Math.Max(90,(panel.Width-40)*.84):Math.Max(100,panel.Width-45);
        if(!startingStream&&!error)FormatMessage(row,false);
        if(replaying&&current!=null&&messages.Children.Count<=current.rows.Count)
            AddResult(row,current.rows[messages.Children.Count-1]);
        if(replaying)return;
        Refresh();scroll.ScrollToEnd();
    }
    static int CharAt(TextBox t,Point p){
        int index=t.GetCharacterIndexFromPoint(p,true);
        if(index<0)return p.Y<=0?0:t.Text.Length;
        var rect=t.GetRectFromCharacterIndex(index);
        var end=t.GetRectFromCharacterIndex(index,true);
        if(p.X>(rect.Left+end.Left)/2)index++;
        if(index<t.Text.Length && Char.IsLowSurrogate(t.Text[index]))index++;
        return Math.Min(index,t.Text.Length);
    }
    static void CopySelection(TextBox t)
    {
        var value=t.SelectedText;
        if(String.IsNullOrEmpty(value))return;
        try{Clipboard.SetText(value);}catch(ExternalException){return;}
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(750)};
        timer.Tick+=delegate{timer.Stop();if(Mouse.Captured==null && t.SelectedText==value)t.Select(0,0);};
        timer.Start();
    }
}
