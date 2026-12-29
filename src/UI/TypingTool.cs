using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

partial class WinHelper {
    const int TypeToggle=62,TypeStop=63;
    readonly TypeProfile typeProfile=new TypeProfile();
    CancellationTokenSource typeJob;
    bool typeBound,typeEsc;
    FloatWindow typeBubble;
    TextBlock typeHint,typeStatus;
    int hintVersion;
    string TypeFile{get{return Path.Combine(folder,"typing.ini");}}
    void LoadTypeSettings(){
        try{
            string source=File.Exists(TypeFile)?TypeFile:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"模拟打字","settings.ini");
            if(File.Exists(source))typeProfile.Load(File.ReadAllLines(source));
        }catch(Exception ex){RunLog.Error("打字设置读取失败",ex);}
    }
    void SyncTypeShortcut(){
#if !FLOAT_TEST
        if(quitting||petHandle==IntPtr.Zero)return;
        if(!typeBound)typeBound=BindShortcut(TypeToggle);
#endif
        UpdateTypeStatus();
    }
    void UpdateTypeStatus(){
        if(typeStatus!=null)typeStatus.Text=typeJob!=null?"Esc 停止":ShortcutHint(TypeToggle);
    }
    bool TypeCommand(int id){
        if(id==TypeStop||id==ClipEscape&&typeJob!=null){
            if(typeJob!=null)typeJob.Cancel();return true;
        }
        if(id!=TypeToggle)return false;
        if(typeJob!=null){typeJob.Cancel();return true;}
        if(typing||quitting||picker!=null)return true;
        var target=ClipboardTyper.Current();
        if(target!=null)Dispatcher.BeginInvoke(new Action(()=>StartClipText(target)));
        return true;
    }
    async void StartClipText(ClipboardTyper.Target target){
        if(typeJob!=null||quitting||typing||!target.Same())return;
        var profile=typeProfile.Copy();
        string text;
        try{text=profile.Prepare(Clipboard.GetText());}
        catch{TypeHint("剪贴板忙");return;}
        if(text.Length==0){TypeHint("没有文字");return;}
        if(!escapeOn){
            typeEsc=RegisterHotKey(petHandle,TypeStop,0x4000,27);
            if(!typeEsc){TypeHint("Esc 占用");return;}
        }
        var job=typeJob=new CancellationTokenSource();
        UpdateTypeStatus();TypeHint("0%",false);
        string result="已停止";
        try{
            int trigger=chords[4]&255;
            result=await Task.Run(()=>ClipboardTyper.Run(target,text,profile,job.Token,trigger,n=>{
                if(!quitting)Dispatcher.BeginInvoke(new Action(()=>{
                    if(typeJob==job&&!quitting)TypeHint(n+"%",false);
                }));
            }));
        }catch(Exception ex){RunLog.Error("模拟打字异常",ex);result="输入中断";}
        finally{
            if(typeEsc){UnregisterHotKey(petHandle,TypeStop);typeEsc=false;}
            typeJob=null;job.Dispose();UpdateTypeStatus();
            if(!quitting)TypeHint(result);
        }
    }
    async void TypeHint(string text,bool transient=true){
        if(!pet.IsVisible||quitting)return;
        int v=++hintVersion;
        if(typeBubble==null){
            typeBubble=new FloatWindow("浮点 · 打字",86,26){IsHitTestVisible=false};
            typeHint=new TextBlock{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                Foreground=Brushes.Gray,FontWeight=FontWeights.Normal};
            typeBubble.Content=typeHint;
            var h=new WindowInteropHelper(typeBubble).EnsureHandle();
            SetClipStyle(h,-20,ClipStyle(h,-20)|0x20);
        }
        var a=WorkArea();
        typeBubble.Left=Limit(pet.Left+(pet.Width-typeBubble.Width)/2,a.Left,a.Right-typeBubble.Width);
        typeBubble.Top=pet.Top>a.Top+32?pet.Top-30:pet.Top+pet.Height+4;
        typeHint.FontSize=transient ? 11.5 : 10;
        typeHint.Opacity=transient ? .8 : .48;
        typeHint.Text=text;
        if(!typeBubble.IsVisible)typeBubble.Show();
        if(!transient)return;
        await Task.Delay(1150);
        if(!quitting&&v==hintVersion)typeBubble.Hide();
    }
    void EndTypeService(){
        if(typeJob!=null)typeJob.Cancel();
        if(typeEsc)UnregisterHotKey(petHandle,TypeStop);
        if(typeBound)UnregisterHotKey(petHandle,TypeToggle);
        typeEsc=typeBound=false;
        if(typeBubble!=null)typeBubble.Close();
    }
    void SaveTypeSettings(){
        try{Directory.CreateDirectory(folder);AtomicFile.WriteText(TypeFile,typeProfile.Serialize());}
        catch(Exception ex){RunLog.Error("打字设置保存失败",ex);typeStatus.Text="保存失败";}
    }
    void TypingPage(){
        var page=ToolboxPage("模拟打字",ToolsPage);
        var body=new StackPanel{Margin=new Thickness(8,0,8,0)};
        typeStatus=Label("",12);UpdateTypeStatus();
        var shortcut=Row(typeStatus,Label("快捷键",12));shortcut.Height=29;body.Children.Add(shortcut);
        var speed=Label("",12);speed.Width=110;speed.TextAlignment=TextAlignment.Center;
        Action<int> step=d=>{
            typeProfile.speed=Math.Max(30,Math.Min(6000,typeProfile.speed+d));
            speed.Text=typeProfile.speed+" 字/分";
            if(d!=0)SaveTypeSettings();
        };
        step(0);
        var adjust=new StackPanel{Orientation=Orientation.Horizontal};
        var prev=Button("−",()=>step(-50));var next=Button("+",()=>step(50));
        prev.Width=next.Width=26;prev.Padding=next.Padding=new Thickness(0);
        adjust.Children.Add(prev);adjust.Children.Add(speed);adjust.Children.Add(next);
        adjust.PreviewMouseWheel+=(o,e)=>{step(e.Delta>0?50:-50);e.Handled=true;};
        body.Children.Add(Row(adjust,Label("速度",12)));
        body.Children.Add(TypeChoice("输入方式","文字","按键",typeProfile.keys,b=>typeProfile.keys=b));
        body.Children.Add(TypeChoice("输入节奏","匀速","真人",typeProfile.human,b=>typeProfile.human=b));
        body.Children.Add(TypeChoice("代码模式","关","开",typeProfile.code,b=>typeProfile.code=b));
        page.Children.Add(body);ShowMenuPage(page);
    }
    UIElement TypeChoice(string title,string off,string on,bool selected,Action<bool> set){
        var pair=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        var options=new Border[2];
        Action paint=()=>{
            for(int i=0;i<2;i++){
                bool active=(i==1)==selected;
                options[i].BorderBrush=active?controlInk:Brushes.Transparent;
                options[i].Opacity=active?1:.68;
            }
        };
        for(int i=0;i<2;i++){
            bool value=i==1;
            var b=Button(value?on:off,()=>{set(value);selected=value;paint();SaveTypeSettings();});
            b.Width=54;b.Height=25;b.Padding=new Thickness(0);b.Margin=new Thickness(3,0,0,0);
            b.BorderThickness=new Thickness(1);b.CornerRadius=new CornerRadius(9);
            pair.Children.Add(b);options[i]=b;
        }
        paint();var row=Row(pair,Label(title,12));row.Height=35;return row;
    }
}
