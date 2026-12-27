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

[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]
[assembly: AssemblyTitle("浮点")]
[assembly: AssemblyProduct("浮点")]
[assembly: AssemblyDescription("桌面悬浮对话工具")]

class FloatWindow : Window
{
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h,int index,int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int height,uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint cmd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    IntPtr hwnd;
    // Never activated: clicking or typing into the pet leaves the focus with the user's app.
    public FloatWindow(string title,double width,double height)
    {
        Title=title; Width=width; Height=height;
        WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize;
        AllowsTransparency=true; Background=Brushes.Transparent;
        ShowInTaskbar=false; ShowActivated=false; Topmost=true; Focusable=false;
        WindowStartupLocation=WindowStartupLocation.Manual;
        FontFamily=new FontFamily("Microsoft YaHei UI"); FontSize=13;
        SourceInitialized+=delegate {
            hwnd=new WindowInteropHelper(this).Handle;
            SetWindowLong(hwnd,-20,GetWindowLong(hwnd,-20)|0x80|0x08000000);
            Privacy.Hide(hwnd);
            HwndSource.FromHwnd(hwnd).AddHook(Filter);
            IsVisibleChanged+=delegate{if(IsVisible)Privacy.Hide(hwnd);};
        };
    }
    IntPtr Filter(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled)
    {
        if(msg==0x21){handled=true;return new IntPtr(3);}
        if(msg==0x112 && (w.ToInt64()&0xfff0)==0xf020) handled=true;
        if(msg==0x02E0){
            int dpi=w.ToInt32()&0xFFFF;
            if(dpi>=48&&dpi<=960)Scale=dpi/96.0;
        }
        return IntPtr.Zero;
    }
    internal static void RefreshScale(IntPtr h){
        var src=h!=IntPtr.Zero?HwndSource.FromHwnd(h):null;
        if(src!=null&&src.CompositionTarget!=null){
            double m=src.CompositionTarget.TransformToDevice.M11;
            if(m>=0.5&&m<=10)Scale=m;
        }
    }
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    public bool Covered(){
        RECT self,other;
        if(!IsVisible||WindowState==WindowState.Minimized||!GetWindowRect(hwnd,out self))return true;
        uint mine,pid;GetWindowThreadProcessId(hwnd,out mine);
        IntPtr h=hwnd;
        for(int i=0;i<256;i++){
            h=GetWindow(h,3);
            if(h==IntPtr.Zero)break;
            if(!IsWindowVisible(h)||!GetWindowRect(h,out other))continue;
            GetWindowThreadProcessId(h,out pid);
            if(pid!=mine&&self.left<other.right&&self.right>other.left&&self.top<other.bottom&&self.bottom>other.top)return true;
        }
        return false;
    }
    public void FitTo(Rect rect){
        // Set size and both coordinates in one non-activating HWND operation.
        if(IsVisible && hwnd!=IntPtr.Zero){
            var device=HwndSource.FromHwnd(hwnd).CompositionTarget.TransformToDevice;
            var origin=device.Transform(rect.TopLeft);
            var extent=device.Transform(new Vector(rect.Width,rect.Height));
            if(SetWindowPos(hwnd,IntPtr.Zero,(int)Math.Round(origin.X),(int)Math.Round(origin.Y),
                (int)Math.Round(extent.X),(int)Math.Round(extent.Y),0x0014))return;
        }
        Width=rect.Width;Height=rect.Height;Left=rect.Left;Top=rect.Top;
    }
    internal FloatWindow KeepAbove;
    internal bool IsAbove(FloatWindow other){
        if(!IsVisible||!other.IsVisible)return false;
        var h=other.hwnd;
        for(int n=0;n<256;n++){
            h=GetWindow(h,3); // GW_HWNDPREV, toward the top
            if(h==IntPtr.Zero)return false;
            if(h==hwnd)return true;
        }
        return false;
    }
    public void Raise()
    {
        if(IsVisible&&WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        if(!IsVisible)return;
        SetWindowPos(hwnd,new IntPtr(-1),0,0,0,0,0x13);
        if(KeepAbove!=null&&KeepAbove.IsVisible)KeepAbove.Raise();
    }
    public void CheckTop()
    {
        if(!IsVisible||hwnd==IntPtr.Zero)return;
        // Only repair lost state. Avoid reordering other topmost windows each tick.
        int style=GetWindowLong(hwnd,-20);
        if((style&0x08000000)==0)SetWindowLong(hwnd,-20,style|0x08000000);
        if((style&8)==0||WindowState==WindowState.Minimized)Raise();
    }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int left,top,right,bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out RECT r);
    public static double Scale=1;
}

partial class WinHelper : Application
{
    readonly FloatWindow pet=new FloatWindow("浮点 · 面板",132,124.5);
    double chatWidth=336,chatHeight=500;
    Point? chatPosition;
    readonly FloatWindow panel=new FloatWindow("浮点 · 对话",336,500);
    public WinHelper(){panel.KeepAbove=pet;}
    readonly LocalChat api=new LocalChat();
    string model="chat",effort="off";
    bool IsCloud {get{return AgentMode||LocalChat.IsCloud(model);}}
    int Capacity {get{return windowK*1024;}}
    string EffortLabel {get{return effort=="medium"?"中":effort=="low"?"低":effort=="high"?"高":effort=="max"?"最高":effort=="on"?"开":"关";}}

    const int DefaultWindowK=16;
    int windowK=DefaultWindowK;
    System.Windows.Controls.Primitives.Popup capacityPopup;
    Window capacityWindow;
    void DismissNumber(){
        var w=capacityWindow;capacityWindow=null;
        if(w!=null&&w.IsVisible)w.Close();
    }
    void CloseCapacity(){DismissNumber();if(capacityPopup!=null)capacityPopup.IsOpen=false;}
    StackPanel selectors;
    TextBlock progress;

    TextBox streaming;
    System.Text.StringBuilder streamingBuffer;
    bool IsStreaming {get{return streamingBuffer!=null;}}
    string StreamingText {get{return streamingBuffer==null?"":streamingBuffer.ToString();}}
    bool startingStream;
    DateTime nextPaint,nextOverlayCheck;


#if FLOAT_TEST
    readonly string folder=Path.Combine(Path.GetTempPath(),"FloatTests-"+Guid.NewGuid().ToString("N"));
#else
    readonly string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FloatingPoint.Public");
#endif
    readonly StackPanel messages=new StackPanel();
    readonly ScrollViewer scroll=new ScrollViewer();
    readonly TextBox box=new TextBox();
    readonly DispatcherTimer beat=new DispatcherTimer();
    readonly double[] sizes={.56,.75,1.0,1.3};
    int size=1, ticks;
#if !FLOAT_TEST
    bool dragged;
    System.Drawing.Point start;
    double oldX,oldY;
#endif
    bool menu;

    CancellationTokenSource pending;
    Border field,sendButton,composer,latest;
    readonly Border stopGlyph=new Border{Width=11,Height=11,CornerRadius=new CornerRadius(2),Background=ColorOf(Accent),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    readonly System.Windows.Shapes.Path arrow=new System.Windows.Shapes.Path{
        Data=Geometry.Parse("M 2,9 L 9,2 L 16,9 M 9,2 L 9,17"),Stroke=Brushes.White,StrokeThickness=2,
        StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
        HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    static double D {get{return FloatWindow.Scale;}}
    const string Ink="#242932", Peach="#E2E2E2", Accent="#474747";
    const double DotBase=26;
    const double DotMarkBase=18;
    string dotColor="#4285F4", chatColor="#01FFFFFF", systemTextColor="#C4242932", chatTextColor="#C4242932";
    System.Windows.Shapes.Path dot=null;
    System.Windows.Shapes.Path DesktopMark(){
        var shape=new System.Windows.Shapes.Path{
            Data=new EllipseGeometry(new Point(50,50),50,50),
            Stretch=Stretch.Uniform,Width=DotMarkBase*sizes[size],Height=DotMarkBase*sizes[size],
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            Stroke=new SolidColorBrush(Colors.White),StrokeThickness=.65,Opacity=.72,IsHitTestVisible=false};
        SetDotTint(shape);
        shape.IsVisibleChanged+=delegate{
            var glow=(System.Windows.Media.Effects.DropShadowEffect)shape.Effect;
            if(!shape.IsVisible||!SystemParameters.ClientAreaAnimation){
                glow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty,null);
                shape.Stroke.BeginAnimation(Brush.OpacityProperty,null);
                return;
            }
            var pulse=new System.Windows.Media.Animation.DoubleAnimation(.22,1,TimeSpan.FromSeconds(1.8)){
                AutoReverse=true,RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever,
                EasingFunction=new System.Windows.Media.Animation.SineEase{EasingMode=System.Windows.Media.Animation.EasingMode.EaseInOut}};
            glow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty,pulse);
            shape.Stroke.BeginAnimation(Brush.OpacityProperty,pulse);
        };
        return shape;
    }
    void SetDotTint(System.Windows.Shapes.Path shape){
        var c=Shade(dotColor);
        var glow=shape.Effect as System.Windows.Media.Effects.DropShadowEffect;
        if(glow==null){
            glow=new System.Windows.Media.Effects.DropShadowEffect{ShadowDepth=0,Opacity=.55};
            shape.Effect=glow;
        }
        glow.BlurRadius=(DotBase-DotMarkBase)*sizes[size];
        shape.Fill=ColorOf(dotColor);
        glow.Color=Mix(c,Colors.White,.32);
    }
    LaunchCard launch;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static void StartDesktop(EventWaitHandle signal,LaunchCard card){
        ChatLibraries.Init();
        var app=new WinHelper{wake=signal,launch=card};
        card.Current=LaunchCard.Stage.Desktop;
        app.Run();
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode=ShutdownMode.OnExplicitShutdown;
        RunLog.Initialize(folder);
        DispatcherUnhandledException+=(s,ev)=>RunLog.Error("界面异常",ev.Exception);
        AppDomain.CurrentDomain.UnhandledException+=(s,ev)=>RunLog.Error("程序异常",ev.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException+=(s,ev)=>RunLog.Error("后台任务异常",ev.Exception.GetBaseException());
#if FLOAT_TEST
        RunProductTests();
#else
        Privacy.Watch();
        var handle=new WindowInteropHelper(pet).EnsureHandle();
        FloatWindow.Scale=HwndSource.FromHwnd(handle).CompositionTarget.TransformToDevice.M11;
        launch.Current=LaunchCard.Stage.Shortcuts;
        SetupTray(handle);LoadTypeSettings();SyncTypeShortcut();pet.Closing+=KeepAlive;panel.Closing+=KeepAlive;
        launch.Current=LaunchCard.Stage.Preferences;
        var area=Screen.PrimaryScreen.WorkingArea;
        pet.Left=area.Right/D-162; pet.Top=area.Bottom/D-164;
        try{
            var p=File.ReadAllLines(Path.Combine(folder,"position.txt"));
            int i=Int32.Parse(p[2]); if(i>=0&&i<sizes.Length)size=i;
            pet.Left=Int32.Parse(p[0])/D;pet.Top=Int32.Parse(p[1])/D;
        }catch{}
        try{
            var settings=File.ReadAllLines(Path.Combine(folder,"chat-size.txt"));
            chatWidth=Limit(Int32.Parse(settings[0]),260,10000);
            chatHeight=Limit(Int32.Parse(settings[1]),200,10000);
            if(settings.Length==4)chatPosition=new Point(Int32.Parse(settings[2])/D,Int32.Parse(settings[3])/D);
        }catch{}
        LoadColors();
        launch.tint=System.Drawing.ColorTranslator.FromHtml(dotColor).ToArgb();
        dot=DesktopMark();
        pet.Content=new Border{Background=Brushes.Transparent,Child=dot};
        pet.Cursor=Cursors.Hand;
        pet.Width=DotBase*sizes[size];pet.Height=DotBase*sizes[size]; Clamp();
        bool doublePress=false;
        pet.MouseLeftButtonDown+=(sender,mouse)=>{
            doublePress=mouse.ClickCount>=2;
            start=CursorPos.Position;oldX=pet.Left;oldY=pet.Top;dragged=false;
            pet.CaptureMouse();
        };
        pet.MouseMove+=delegate {
            if(!pet.IsMouseCaptured || Mouse.LeftButton!=MouseButtonState.Pressed)return;
            var p=CursorPos.Position;double dx=(p.X-start.X)/D,dy=(p.Y-start.Y)/D;
            if(!dragged && Math.Abs(dx)+Math.Abs(dy)<4)return;
            dragged=true;pet.Left=oldX+dx;pet.Top=oldY+dy;
            if(panel.IsVisible)Place();
        };
        pet.MouseLeftButtonUp+=delegate {
            if(!pet.IsMouseCaptured)return;
            pet.ReleaseMouseCapture();
            if(dragged){Clamp();Save();Place();return;}
            
            PetClick(doublePress);
        };
        panel.PreviewMouseDown+=delegate{DismissNumber();};
        pet.PreviewMouseDown+=delegate{DismissNumber();};
        panel.IsVisibleChanged+=(o,ev)=>{if(!panel.IsVisible)CloseCapacity();};
        pet.MouseRightButtonUp+=delegate { if(panel.IsVisible&&menu&&panel.Content==menuShell&&menuShell!=null&&activeMenu==toolboxHome)HidePanel();else Menu(); };
        launch.Current=LaunchCard.Stage.Input;
        BuildInput();ApplyColors();EnablePictures();
        scroll.ScrollChanged+=delegate{if(!webReady&&latest!=null)latest.Visibility=scroll.ScrollableHeight-scroll.VerticalOffset>70?Visibility.Visible:Visibility.Collapsed;};
        scroll.PreviewMouseWheel+=(o,ev)=>{scroll.ScrollToVerticalOffset(scroll.VerticalOffset-ev.Delta*.55);ev.Handled=true;};
        beat.Interval=TimeSpan.FromMilliseconds(75);beat.Tick+=Animate;beat.Start();
        launch.Current=LaunchCard.Stage.Drawing;
        pet.ContentRendered+=PetDrawn;
        pet.Show();pet.Raise();
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>PetDrawn(null,EventArgs.Empty)));
        Restore(e.Args);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=DisplayChanged;
#endif
    }
    void PetDrawn(object sender,EventArgs args){
        pet.ContentRendered-=PetDrawn;
        if(launch.Current==LaunchCard.Stage.Ready)return;
        if(!pet.IsVisible||launch.finished){launch.cancelled=true;return;}
        var center=pet.PointToScreen(new Point(pet.ActualWidth/2,pet.ActualHeight/2));
        dot.Visibility=Visibility.Hidden;
        LandingWatchdog();
        pet.LocationChanged+=CancelLanding;
        pet.IsVisibleChanged+=PetVisibilityChanged;
        launch.Complete(new System.Drawing.Point((int)Math.Round(center.X),(int)Math.Round(center.Y)),
            (float)(dot.Width*D),()=>{if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(new Action(FinishLanding));});
    }
    async void LandingWatchdog(){
        await Task.Delay(2400);
        if(!quitting)CancelLanding(null,EventArgs.Empty);
    }
    void PetVisibilityChanged(object sender,DependencyPropertyChangedEventArgs e){CancelLanding(null,EventArgs.Empty);}
    void CancelLanding(object sender,EventArgs args){
        if(launch==null||dot==null||dot.Visibility==Visibility.Visible)return;
        launch.cancelled=true;FinishLanding();
    }
    void FinishLanding(){
        pet.LocationChanged-=CancelLanding;pet.IsVisibleChanged-=PetVisibilityChanged;
        dot.Visibility=Visibility.Visible;
    }
    void DisplayChanged(object sender,EventArgs args){Dispatcher.BeginInvoke(new Action(()=>{FloatWindow.RefreshScale(petHandle);FitClip();Clamp();Place();PositionVoice();}));}
    void CheckOverlays(){
        bool anyVisible=pet.IsVisible||panel.IsVisible||(voiceBadge!=null&&voiceBadge.IsVisible);
        if(anyVisible)Privacy.Recheck();
        foreach(Window w in Windows){
            var overlay=w as FloatWindow;
            if(overlay!=null&&overlay.IsVisible&&!overlay.IsMouseCaptureWithin)overlay.CheckTop();
        }
        if(panel.IsAbove(pet))pet.Raise();
    }
    void TuneBeat(){
        var want=(pending!=null||recording!=null||typing)?TimeSpan.FromMilliseconds(75):TimeSpan.FromMilliseconds(600);
        if(beat.Interval!=want)beat.Interval=want;
    }
    void Animate(object sender,EventArgs args)
    {
        ticks=(ticks+1)%100000;
        TuneBeat();
        var now=DateTime.UtcNow;
        if(now>=nextOverlayCheck){
            nextOverlayCheck=now.AddMilliseconds(1800);
            CheckOverlays();SyncTypeShortcut();
        }
        WatchFocus();VoiceTick();
        if(pending!=null&&meter!=null&&meter.Due())PaintMeter();
        if(!webReady&&pending!=null&&!IsStreaming&&progress!=null)
            progress.Text=activity+"  "+new[]{"·  ","·· ","···"}[(ticks/4)%3];

    }
    void PetClick(bool twice){
        if(panel.IsVisible&&!menu){
            if(twice){panel.Raise();RestoreClip();}
            else HidePanel();
        }else Chat();
    }
    void HidePanel(){
        if(confirmingAccess)CloseDecision();
        StopPlayback();CloseCapacity();StopTyping();
        if(pending==null&&!SaveDraft())return;
        FinishTransition();panel.Hide();
    }
    // A page change must not resize, reposition or re-show the native window.
    Border menuShell;
    Grid menuPages;
    StackPanel activeMenu;
    UIElement chatShell;
    void ShowMenuPage(StackPanel page){
        if(confirmingAccess)CloseDecision();
        FinishTransition();StopTyping();CloseCapacity();
        if(subpage!=null){
            chatPages.Children.Remove(subpage);subpage=null;
            chatPageRoot.Visibility=Visibility.Visible;
        }
        voicePageRoot=null;recordings=null;recordControl=null;
        bool switching=menuShell!=null&&panel.Content==menuShell&&panel.IsVisible;
        if(menuShell==null){menuPages=new Grid{ClipToBounds=true};menuShell=Frame(menuPages);}
        var prior=activeMenu;activeMenu=page;
        menuPages.Children.Add(page);
        if(switching&&(prior==toolboxHome||page==toolboxHome)){
            SwitchPage(menuPages,prior,page,page==toolboxHome?-1:1);
        }else{
            if(prior!=null)menuPages.Children.Remove(prior);
            if(!switching)Reveal(page);
        }
        if(switching)return;
        PresentShell(menuShell);
    }
    void PresentShell(UIElement shell){
        if(shell==chatShell)Reveal(chatPageRoot);
        if(panel.IsVisible&&panel.Content!=shell)OpenShell((FrameworkElement)shell);
        CancelLanding(null,EventArgs.Empty);
        panel.Content=shell;
        Place();
        if(!panel.IsVisible)panel.Show();
        panel.Raise();
        if(!menu)RestoreClip();
    }
    // Read the legacy message format.
    public sealed class Imported {public System.Collections.Generic.List<CodeCheck.Trial> trials{get;set;} public string verification{get;set;} public bool incomplete{get;set;} public VoicePart[] voices{get;set;} public string image{get;set;} public bool mine{get;set;} public bool error{get;set;} public string text{get;set;} public string session{get;set;} }
    void Restore(string[] args){
        if(args.Length!=1||args[0]!="--restore")return;
        string file=Path.Combine(folder,"upgrade.bin");
        try{
            var bytes=System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(file),null,System.Security.Cryptography.DataProtectionScope.CurrentUser);
            var rows=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Imported[]>(System.Text.Encoding.UTF8.GetString(bytes));

            foreach(var item in rows)AddMessage(item.text,item.mine);
            Chat();if(Checkpoint())File.Delete(file);
        }catch(Exception){AddMessage("未能导入上一版的对话。",false,true);Chat();}
    }
    protected override void OnExit(ExitEventArgs e)
    {
#if !FLOAT_TEST
        if(pending!=null)pending.Cancel();DisconnectAgent();LocalCompiler.StopAll();
        CloseVoice();if(pane!=null)pane.Dispose();
        EndTypeService();SaveDraft();CleanupTray();beat.Stop();keys.Stop();ResetSession();Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=DisplayChanged;
#endif
        Privacy.Stop();pinyin.Dispose();
        base.OnExit(e);
    }
}

