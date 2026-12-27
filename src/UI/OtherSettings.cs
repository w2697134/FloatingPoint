using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

partial class WinHelper {
    const string AutoStartReg=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AutoStartName="FloatingPoint";
    static bool SkipLaunch(string dir){return Bootstrap.SkipLaunch(dir);}
    bool SaveLaunchChoice(bool skip){
        try{
            Directory.CreateDirectory(folder);
            AtomicFile.WriteText(Path.Combine(folder,"skip-launch.txt"),skip?"1":"0");
            return true;
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return false;
    }
    static bool GetAutoStart(){
        try{
            using(var key=Registry.CurrentUser.OpenSubKey(AutoStartReg,false)){
                var val=key==null?null:key.GetValue(AutoStartName) as string;
                return !String.IsNullOrWhiteSpace(val);
            }
        }catch{return false;}
    }
    static bool SetAutoStart(bool enable){
        try{
            using(var key=Registry.CurrentUser.CreateSubKey(AutoStartReg)){
                if(enable)key.SetValue(AutoStartName,"\""+Assembly.GetExecutingAssembly().Location+"\"");
                else key.DeleteValue(AutoStartName,false);
                return true;
            }
        }catch{return false;}
    }
    Border ToggleRow(string title,Func<bool> get,Func<bool,bool> set,TextBlock warning){
        bool value=get();
        var rail=new Border{Width=36,Height=21,CornerRadius=new CornerRadius(11),BorderThickness=new Thickness(1),BorderBrush=controlInk};
        var knob=new Border{Width=13,Height=13,Margin=new Thickness(3),CornerRadius=new CornerRadius(7)};
        rail.Child=knob;
        Action paint=()=>{
            rail.Background=value?controlInk:Brushes.Transparent;
            knob.Background=value?(Light(controlInk.Color)?Brushes.Black:Brushes.White):controlInk;
            knob.HorizontalAlignment=value?HorizontalAlignment.Right:HorizontalAlignment.Left;
            System.Windows.Automation.AutomationProperties.SetName(rail,value?"已开启":"已关闭");
        };
        var toggle=Button(title,()=>{
            if(!set(!value)){warning.Text="设置保存失败";return;}
            warning.Text="";value=!value;paint();
        });
        toggle.Height=40;toggle.Padding=new Thickness(8,0,8,0);
        toggle.Child=Row(rail,Label(title,13));
        paint();
        return toggle;
    }
    void OtherPage(){
        var page=ToolboxPage("其他");
        var warning=Label("",12);warning.Margin=new Thickness(9,2,0,0);
        page.Children.Add(ToggleRow("跳过开场动画",()=>SkipLaunch(folder),SaveLaunchChoice,warning));
        page.Children.Add(ToggleRow("开机自启动",GetAutoStart,SetAutoStart,warning));
        page.Children.Add(ToolboxItem("运行日志","M3,2 H15 Q16,2 16,3 V15 Q16,16 15,16 H3 Q2,16 2,15 V3 Q2,2 3,2 Z M5,6 H13 M5,9.5 H13 M5,13 H10","›",RunLogsPage));
        page.Children.Add(warning);
        ShowMenuPage(page);
    }
    void RunLogsPage(){
        var page=ToolboxPage("运行日志",OtherPage);
        var items=RunLog.Recent();
        var list=new StackPanel();
        if(items.Count==0){
            list.Children.Add(Label("暂无运行日志",12));
        }else{
            var clear=Button("清空日志",()=>{RunLog.Clear();RunLogsPage();});
            clear.Height=26;clear.HorizontalAlignment=HorizontalAlignment.Right;clear.Margin=new Thickness(0,0,2,4);
            ((TextBlock)clear.Child).FontSize=12;
            page.Children.Add(clear);
            foreach(var item in items){
                var currentItem=item;
                string badge=String.IsNullOrEmpty(item.state)?"":" ["+item.state+"]";
                var b=Button("",()=>LogDetailPage(currentItem));
                b.Height=42;b.Padding=new Thickness(6,2,6,2);
                var stack=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                var line1=Label(item.title+badge,12,Ink,true);
                line1.TextWrapping=TextWrapping.NoWrap;line1.TextTrimming=TextTrimming.CharacterEllipsis;
                var line2=Label(item.stamp+"  #"+item.key.Substring(0,8),11,"#555555");
                stack.Children.Add(line1);stack.Children.Add(line2);
                b.Child=new Border{Child=stack,BorderThickness=new Thickness(0,0,0,1),BorderBrush=Hairline};
                list.Children.Add(b);
            }
        }
        page.Children.Add(new ScrollViewer{Content=list,MaxHeight=185,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false});
        ShowMenuPage(page);
    }
    void LogDetailPage(RunLog.Item item){
        var page=ToolboxPage("日志详情",RunLogsPage);
        var stack=new StackPanel();
        try{
            foreach(var row in RunLog.Read(item)){
                var t=Label(row,11.5);
                t.Margin=new Thickness(2,2,2,6);
                stack.Children.Add(new Border{Child=t,BorderThickness=new Thickness(0,0,0,1),BorderBrush=Hairline});
            }
        }catch{stack.Children.Add(Label("无法读取日志内容",12));}
        page.Children.Add(new ScrollViewer{Content=stack,MaxHeight=195,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false});
        ShowMenuPage(page);
    }
}
