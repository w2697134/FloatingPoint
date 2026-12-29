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
    void Save()
    {
        try{
            Directory.CreateDirectory(folder);
            AtomicFile.WriteText(Path.Combine(folder,"position.txt"),String.Join(Environment.NewLine,new[]{Math.Round(pet.Left*D).ToString(),Math.Round(pet.Top*D).ToString(),size.ToString()}));
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    static double Limit(double x,double a,double b){return Math.Max(a,Math.Min(b,x));}
    Rect WorkArea()
    {
        var p=new System.Drawing.Point((int)((pet.Left+pet.Width/2)*D),(int)((pet.Top+pet.Height/2)*D));
        var r=Screen.FromPoint(p).WorkingArea;
        return new Rect(r.X/D,r.Y/D,r.Width/D,r.Height/D);
    }
    void Clamp(){
        var a=WorkArea();
        pet.Left=Limit(pet.Left,a.Left,a.Right-pet.Width);pet.Top=Limit(pet.Top,a.Top,a.Bottom-pet.Height);
    }
    void Place()
    {
        var target=PanelBounds();
#if FLOAT_TEST
        target.Location=new Point(-11000,-11000);
#endif
        panel.FitTo(target);
    }
    Rect PanelBounds(){
        bool chat=!menu||subpage!=null||voicePageRoot!=null;
        var a=WorkArea();
        if(chat&&chatPosition.HasValue){
            var pos=chatPosition.Value;
            var area=Screen.FromPoint(new System.Drawing.Point((int)((pos.X+chatWidth/2)*D),(int)((pos.Y+chatHeight/2)*D))).WorkingArea;
            a=new Rect(area.X/D,area.Y/D,area.Width/D,area.Height/D);
        }
        double w=Math.Min(chat?chatWidth:294,a.Width),h=Math.Min(chat?chatHeight:258,a.Height);
        double x=pet.Left+pet.Width*.5-w*.5,y=pet.Top-h+2;
        if(chat&&chatPosition.HasValue){
            x=chatPosition.Value.X;y=chatPosition.Value.Y;
        }else if(y<a.Top){
            y=pet.Top+pet.Height-2;
            if(y+h>a.Bottom){
                y=pet.Top+pet.Height/2-h/2;
                x=pet.Left+pet.Width+w<=a.Right?pet.Left+pet.Width:pet.Left-w;
            }
        }
        return new Rect(Limit(x,a.Left,a.Right-w),Limit(y,a.Top,a.Bottom-h),w,h);
    }
    UIElement WithGrips(UIElement root)
    {
        var grid=new Grid();chatFrame=Frame(root);grid.Children.Add(chatFrame);
        for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++){
            if(x==0&&y==0)continue;
            bool corner=x*y!=0;
            var hit=new Border{Background=Brushes.Transparent,
                HorizontalAlignment=x<0?HorizontalAlignment.Left:x>0?HorizontalAlignment.Right:HorizontalAlignment.Stretch,
                VerticalAlignment=y<0?VerticalAlignment.Top:y>0?VerticalAlignment.Bottom:VerticalAlignment.Stretch,
                Margin=new Thickness(x==0?23:4,y==0?23:4,x==0?23:4,y==0?23:4)};
            if(x!=0)hit.Width=corner&&y<0?12:corner?19:12;
            if(y!=0)hit.Height=y<0?8:corner?19:12;
            if(x==1&&y==1)hit.Child=new System.Windows.Shapes.Path{Data=Geometry.Parse("M 0,7 L 7,0 M 4,8 L 8,4"),
                Stroke=ColorOf("#BDBDBD"),StrokeThickness=1.4};
            Grip(hit,x,y,x==0?Cursors.SizeNS:y==0?Cursors.SizeWE:x==y?Cursors.SizeNWSE:Cursors.SizeNESW);
            if(hit.Child!=null)NormalChat((FrameworkElement)hit.Child);
            grid.Children.Add(hit);
        }
        return grid;
    }
    void Grip(Border target,int x,int y,Cursor cursor)
    {
        target.Cursor=cursor;
        Rect rect=new Rect();
        System.Drawing.Point from=new System.Drawing.Point();
        target.MouseLeftButtonDown+=(o,e)=>{
            e.Handled=true;from=CursorPos.Position;
            rect=new Rect(panel.Left,panel.Top,panel.Width,panel.Height);target.CaptureMouse();
        };
        target.MouseMove+=(o,e)=>{
            if(!target.IsMouseCaptured||Mouse.LeftButton!=MouseButtonState.Pressed)return;
            var p=CursorPos.Position;
            LayoutChat(rect,x,y,(p.X-from.X)/D,(p.Y-from.Y)/D);
        };
        target.MouseLeftButtonUp+=(o,e)=>{
            if(!target.IsMouseCaptured)return;
            e.Handled=true;target.ReleaseMouseCapture();
            if(!chatPosition.HasValue)return;
            Place();Refresh();
            try{
                Directory.CreateDirectory(folder);
                AtomicFile.WriteText(Path.Combine(folder,"chat-size.txt"),String.Join(Environment.NewLine,new[]{Math.Round(chatWidth).ToString(),
                    Math.Round(chatHeight).ToString(),Math.Round(panel.Left*D).ToString(),Math.Round(panel.Top*D).ToString()}));
            }catch(IOException){}catch(UnauthorizedAccessException){}
        };
    }
    void LayoutChat(Rect r,int x,int y,double dx,double dy)
    {
        var bounds=Screen.FromPoint(new System.Drawing.Point((int)((r.X+r.Width/2)*D),(int)((r.Y+r.Height/2)*D))).WorkingArea;
        double left=r.Left,top=r.Top,right=r.Right,bottom=r.Bottom;
        if(x==0&&y==0){left+=dx;right+=dx;top+=dy;bottom+=dy;}
        if(x<0)left=Limit(left+dx,bounds.Left/D,right-260);
        if(x>0)right=Limit(right+dx,left+260,bounds.Right/D);
        if(y<0)top=Limit(top+dy,bounds.Top/D,bottom-200);
        if(y>0)bottom=Limit(bottom+dy,top+200,bounds.Bottom/D);
        chatPosition=new Point(left,top);
        panel.Left=left;panel.Top=top;
        panel.Width=chatWidth=right-left;panel.Height=chatHeight=bottom-top;
        Refresh();
    }
}
