using System;
using System.Windows;
using System.Windows.Controls;

partial class WinHelper {
    void AddModelGroups(StackPanel list){
        var choices=new StackPanel();
        foreach(var p in Connection.Groups){
            var heading=Label(p.Caption,11,Ink,true);
            heading.Opacity=.75;heading.Margin=new Thickness(6,7,6,3);
            heading.TextWrapping=TextWrapping.NoWrap;heading.TextTrimming=TextTrimming.CharacterEllipsis;
            heading.ToolTip=p.Protocol+" · "+new Uri(p.Url).Host;
            choices.Children.Add(heading);
            foreach(string id in p.Models){
                bool active=CustomModel&&p==Endpoint.Active&&id==p.Model;
                bool preferred=p==Connection.DefaultProvider&&id==p.Preferred;
                var pick=Button("",()=>PickProvider(p,id));
                pick.Height=29;pick.Padding=new Thickness(6,0,5,0);
                var row=new DockPanel();
                var tick=Label(active?"✓":"",12,Ink,true);tick.Width=19;
                Add(row,tick,Dock.Left);
                if(preferred)Add(row,Label("★",11,Ink),Dock.Right);
                var location=Label(p.LocalModel(id)?"本地":"云端",10,Ink);
                location.Opacity=.68;location.Margin=new Thickness(4,0,2,0);Add(row,location,Dock.Right);
                var text=Label(id,12,Ink,active);
                text.TextWrapping=TextWrapping.NoWrap;text.TextTrimming=TextTrimming.CharacterEllipsis;
                row.Children.Add(text);pick.Child=row;pick.ToolTip=id;
                System.Windows.Automation.AutomationProperties.SetName(pick,id);
                choices.Children.Add(pick);
            }
        }
        list.Children.Add(new ScrollViewer{Content=choices,MaxHeight=228,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false});
    }
}
