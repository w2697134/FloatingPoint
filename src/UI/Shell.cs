using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Collections.Generic;

partial class WinHelper {
    TextBlock placeholder;

    static readonly Dictionary<string,string> paths = new Dictionary<string,string>{
        {"close","M4,4 L14,14 M4,14 L14,4"},
        {"new","M3,8 V14 Q3,16 5,16 H13 Q15,16 15,14 V11 M8,3 H5 Q3,3 3,5 V8 M7,11 L8,8 L14,2 Q15,1 16,2 L17,3 L10,10 Z"},
        {"history","M2,8 A7,7 0 1 1 3,13 M2,4 V8 H6 M9,5 V9 L12,11"},
        {"audio","M2,7 V11 M5.5,4 V14 M9,1 V17 M12.5,5 V13 M16,7 V11"},
        {"back","M8,3 L2,9 L8,15 M2,9 H16"},
        {"play","M5,2 L16,9 L5,16 Z"},{"stop","M4,4 H14 V14 H4 Z"},
        {"eyeOff","M2,2 L16,16 M6.6,4.2 Q7.7,3.8 9,3.8 C12.8,3.8 15.5,6.6 17,9 Q16.3,10.4 14.8,11.8 M12.7,13.3 Q11,14.2 9,14.2 C5.2,14.2 2.5,11.4 1,9 Q2.1,6.9 4.1,5.4 M7.3,7.3 A2.4,2.4 0 0 0 10.7,10.7"},
        {"eye","M1,9 C2.5,6.6 5.2,3.8 9,3.8 C12.8,3.8 15.5,6.6 17,9 C15.5,11.4 12.8,14.2 9,14.2 C5.2,14.2 2.5,11.4 1,9 Z M11.4,9 A2.4,2.4 0 1 1 6.6,9 A2.4,2.4 0 1 1 11.4,9 Z"},
        {"paperclip","M15.5,8 L8,15.5 A4,4 0 0 1 2.35,9.85 L10.2,2 A2.8,2.8 0 0 1 14.16,5.96 L6.6,13.52 A1.5,1.5 0 0 1 4.48,11.4 L11.4,4.48"},
        {"folder","M1,5 V4 Q1,2 3,2 H7 L9,5 H15 Q17,5 17,7 V14 Q17,16 15,16 H3 Q1,16 1,14 Z M1,8 H17"},
        {"capture","M6.6,4.3 A2.55,2.55 0 1 1 1.5,4.3 A2.55,2.55 0 1 1 6.6,4.3 Z M6.6,13.7 A2.55,2.55 0 1 1 1.5,13.7 A2.55,2.55 0 1 1 6.6,13.7 Z M6,12 L16,2 M6,6 L16,16"}
    };
    static Border IconButton(string glyph,string title,Action run,bool onPress=false){
        var b=onPress?new Border{Background=ColorOf("#01808080"),Cursor=Cursors.Hand}:Button("",run);
        if(onPress)b.PreviewMouseLeftButtonDown+=(o,e)=>{
            e.Handled=true;
            if(e.ClickCount==1)run();
        };
        var line=new System.Windows.Shapes.Path{Data=Geometry.Parse(paths[glyph]),Stroke=SystemInk,
            StrokeThickness=1.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            StrokeLineJoin=PenLineJoin.Round,Stretch=Stretch.None,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
        b.Padding=new Thickness(0);b.Child=line;b.Height=b.Width=29;
        b.ToolTip=title;ToolTipService.SetInitialShowDelay(b,420);
        System.Windows.Automation.AutomationProperties.SetName(b,title);
        b.MouseEnter+=delegate{line.StrokeThickness+=.45;};
        b.MouseLeave+=delegate{line.StrokeThickness=1.5;};
        return b;
    }
    Border HeaderLine(){
        var h=new Border{Height=34,Margin=new Thickness(0,0,0,5),Padding=new Thickness(0,0,0,4),
            BorderThickness=new Thickness(0,0,0,1),BorderBrush=Hairline,Background=Brushes.Transparent};
        Grip(h,0,0,Cursors.SizeAll);return h;
    }
    static Border HandleMark(){
        return new Border{Width=20,Height=3,Background=SystemInk,Opacity=.45,
            VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,
            CornerRadius=new CornerRadius(2),IsHitTestVisible=false};
    }
    void SubHeader(DockPanel root,string title,Border right){
        var h=HeaderLine();var line=new DockPanel();
        Add(line,IconButton("back","返回聊天",Chat),Dock.Left);
        Add(line,IconButton("close","收起窗口",CloseChat),Dock.Right);
        right.Height=28;right.Padding=new Thickness(7,0,7,0);
        ((TextBlock)right.Child).FontSize=12;
        Add(line,right,Dock.Right);
        var name=Label(title,13,Ink,true);name.Margin=new Thickness(5,0,0,0);
        line.Children.Add(name);h.Child=line;Add(root,h,Dock.Top);
    }
    void OpenSubpage(DockPanel page){
        var old=subpage??chatPageRoot;
        subpage=page;UpdateChatSurface();chatPages.Children.Add(page);
        SwitchPage(chatPages,old,page,1);
    }
}

