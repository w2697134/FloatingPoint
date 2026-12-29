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
    static Brush ColorOf(string s){var b=(Brush)new BrushConverter().ConvertFromString(s);b.Freeze();return b;}
    void LoadColors(){
        try{
            var p=File.ReadAllLines(Path.Combine(folder,"colors.txt"));
            if(p.Length<4)return;
            int v;visibilityLevel=p.Length>6&&int.TryParse(p[6],out v)&&v>=0&&v<=100?v:50;
            var six=new System.Text.RegularExpressions.Regex("^#[0-9A-Fa-f]{6}$");var eight=new System.Text.RegularExpressions.Regex("^#[0-9A-Fa-f]{8}$");
            if(!six.IsMatch(p[0])||!eight.IsMatch(p[1])||!eight.IsMatch(p[2])||!eight.IsMatch(p[3]))return;
            dotColor=p[0];chatColor=p[1];systemTextColor=p[2];chatTextColor=p[3];
            if(p.Length>=6){systemWeight=LoadWeight(p[4],1);chatWeight=LoadWeight(p[5],0);}
        }catch{}
    }
    void SaveColors(){
        try{
            Directory.CreateDirectory(folder);
            AtomicFile.WriteText(Path.Combine(folder,"colors.txt"),String.Join(Environment.NewLine,new[]{dotColor,chatColor,systemTextColor,chatTextColor,systemWeight.ToString(),chatWeight.ToString(),visibilityLevel.ToString()}));
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void ApplyColors(){
        if(dot!=null)SetDotTint(dot);
        UpdateVisibility();
        box.Foreground=messageInk;box.FontWeight=measure.FontWeight=Weights[chatWeight];
        if(cursor!=null)cursor.Fill=messageInk;
        ApplyMessageColors();
    }
    void ApplyMessageColors(){
        actionInk.Color=PrivateChat?Color.FromRgb(112,116,120):SystemInk.Color;
        messageInk.Color=PrivateChat?Color.FromRgb(116,118,121):ChatInk.Color;
        welcome.Foreground=messageInk;welcome.FontWeight=Weights[chatWeight];
        foreach(Border b in messages.Children){
            var t=b.Tag as TextBox;
            if(t!=null&&t.Tag is bool){
                t.Foreground=messageInk;t.FontWeight=Weights[chatWeight];
                if((bool)t.Tag)((Border)((StackPanel)b.Child).Children[0]).Background=UserTint();
            }
        }
    }
    static TextBlock Label(string s,double font=13,string color=Ink,bool bold=false)
    {
        return new TextBlock{Text=s,FontSize=Math.Max(11.5,font),Foreground=SystemInk,VerticalAlignment=VerticalAlignment.Center,
            FontWeight=bold&&systemWeight==1?FontWeights.SemiBold:Weights[systemWeight],TextWrapping=TextWrapping.Wrap};
    }
    Border Frame(UIElement child)
    {
        return new Border{Background=paper,BorderBrush=Brushes.Transparent,BorderThickness=new Thickness(1),
            Margin=new Thickness(10),Padding=new Thickness(9),CornerRadius=new CornerRadius(19),Child=child};
    }
    static void Emphasize(Border button,TextBlock text){
        FontWeight original=text.FontWeight;
        button.MouseEnter+=delegate{original=text.FontWeight;text.FontWeight=FontWeights.Bold;};
        button.MouseLeave+=delegate{text.FontWeight=original;};
    }
    static Border Button(string label,Action click,bool main=false)
    {
        var t=Label(label,13,main?"#171717":"#555555",main);t.HorizontalAlignment=HorizontalAlignment.Center;
        var b=new Border{Child=t,Height=34,CornerRadius=new CornerRadius(11),Cursor=Cursors.Hand,Padding=new Thickness(10,0,10,0)};
        b.Background=Brushes.Transparent;
        if(label.Length>0)System.Windows.Automation.AutomationProperties.SetName(b,label);
        Emphasize(b,t);
        b.MouseLeftButtonDown+=(o,e)=>{e.Handled=true;b.CaptureMouse();};
        b.MouseLeftButtonUp+=(o,e)=>{
            e.Handled=true;if(!b.IsMouseCaptured)return;
            var point=e.GetPosition(b);
            bool inside=b.IsVisible&&point.X>=0&&point.X<b.ActualWidth&&point.Y>=0&&point.Y<b.ActualHeight;
            b.ReleaseMouseCapture();if(inside)click();
        };
        return b;
    }
    static DockPanel Row(UIElement right,UIElement fill)
    {
        var r=new DockPanel();DockPanel.SetDock(right,Dock.Right);r.Children.Add(right);r.Children.Add(fill);return r;
    }
    static void Add(DockPanel d,UIElement c,Dock side){DockPanel.SetDock(c,side);d.Children.Add(c);}
}
