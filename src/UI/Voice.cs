using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Text;
using System.Reflection;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.Media;

partial class WinHelper {
    VoiceCapture recording;
    CancellationTokenSource speechCancel;
    bool discardRecording,finishing;
    const int VoiceKey=31;
    bool voiceKeyOn;
    FloatWindow voiceBadge;
    TextBlock badgeText;
    Border badgeDone;
    bool badgeOpen;
    System.Windows.Shapes.Path recordGlyph;
    void VoiceToggle(){
        if(quitting)return;
        if(recording!=null){EndVoice(false);return;}
        BeginVoice();
    }
    void VoiceNotice(string message){
        if(quitting)return;
        if(panel.IsVisible&&!menu)Notice(message);
        else if(trayIcon!=null)trayIcon.ShowBalloonTip(2200,"浮点录音",message,System.Windows.Forms.ToolTipIcon.Info);
    }
    void PositionVoice(){
        if(voiceBadge==null)return;
        var r=System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        voiceBadge.Left=(r.Left+r.Width*.5)/D-voiceBadge.Width*.5;
        voiceBadge.Top=r.Top/D+18;
#if FLOAT_TEST
        voiceBadge.Left=voiceBadge.Top=-11000;
#endif
    }
    void DrawBadge(){
        if((!VoiceBusy&&!badgeOpen)||quitting){if(voiceBadge!=null)voiceBadge.Hide();return;}
        if(voiceBadge==null){
            voiceBadge=new FloatWindow("浮点 · 电脑录音",178,36);
            var row=new DockPanel{Margin=new Thickness(6,0,6,0),LastChildFill=true};
            var cancel=Button("",()=>{
                if(recording!=null)EndVoice(true);else if(speechCancel!=null)speechCancel.Cancel();else{badgeOpen=false;DrawBadge();}
            });
            cancel.Width=cancel.Height=26;cancel.Padding=new Thickness(0);
            cancel.Child=new System.Windows.Shapes.Path{Data=Geometry.Parse("M1,1 L9,9 M9,1 L1,9"),
                Stroke=Brushes.White,StrokeThickness=1.35,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Opacity=.83};
            System.Windows.Automation.AutomationProperties.SetName(cancel,"取消");
            badgeDone=Button("",VoiceToggle);
            badgeDone.Width=badgeDone.Height=26;badgeDone.Padding=new Thickness(0);
            recordGlyph=new System.Windows.Shapes.Path{HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center,Fill=ColorOf("#FF756B"),IsHitTestVisible=false};
            badgeDone.Child=recordGlyph;
            badgeDone.Margin=new Thickness(0,0,4,0);
            Add(row,cancel,Dock.Right);Add(row,badgeDone,Dock.Right);
            badgeText=new TextBlock{FontSize=12,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,
                Margin=new Thickness(5,0,0,0),FontWeight=FontWeights.Medium};
            row.Children.Add(badgeText);
            voiceBadge.Content=new Border{Child=row,Background=BadgeBrush(),CornerRadius=new CornerRadius(18),
                BorderThickness=new Thickness(1),BorderBrush=ColorOf("#B0FFFFFF")};
        }
        bool active=recording!=null;
        badgeDone.Visibility=active||speechCancel==null?Visibility.Visible:Visibility.Collapsed;
        recordGlyph.Data=Geometry.Parse(active?"M2,0 H10 Q12,0 12,2 V10 Q12,12 10,12 H2 Q0,12 0,10 V2 Q0,0 2,0 Z":"M0,7 A7,7 0 1 0 14,7 A7,7 0 1 0 0,7 Z");
        badgeDone.ToolTip=active?"停止并转写":"开始录音";
        System.Windows.Automation.AutomationProperties.SetName(badgeDone,(string)badgeDone.ToolTip);
        badgeText.Inlines.Clear();
        if(recording!=null)badgeText.Inlines.Add(new System.Windows.Documents.Run("● "){Foreground=ColorOf("#FF756B")});
        badgeText.Inlines.Add(new System.Windows.Documents.Run(recording!=null?"电脑  "+VoiceTime((int)elapsedVoice.Elapsed.TotalSeconds) :speechCancel!=null?"本地转写中…":"电脑  00:00"));
        if(!voiceBadge.IsVisible){PositionVoice();Reveal((FrameworkElement)voiceBadge.Content,0,-4);voiceBadge.Show();voiceBadge.Raise();}
    }
    string RecordingDir{get{return Path.Combine(folder,"Recordings");}}
    readonly System.Collections.Generic.Queue<string> voiceJobs=new System.Collections.Generic.Queue<string>();
    string runningFile,playingFile,deleteFile;
    readonly System.Collections.Generic.HashSet<string> expandedVoices=new System.Collections.Generic.HashSet<string>();
    static string RecordingTitle(FileInfo file){
        string stem=Path.GetFileNameWithoutExtension(file.Name);
        DateTime stamp;
        if(DateTime.TryParseExact(stem,new[]{"yyyyMMdd-HHmmss-fff","yyyy-MM-dd_HH-mm-ss-fff"},
            System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out stamp))
            return stamp.ToString("yyyy-MM-dd  HH:mm:ss");
        return stem;
    }
    void AddTranscript(StackPanel card,string path,string text){
        var body=new StackPanel{Margin=new Thickness(9,3,0,3)};
        var preview=Label(text,13);
        preview.Foreground=ChatInk;preview.FontWeight=Weights[chatWeight];
        preview.TextWrapping=TextWrapping.Wrap;
        body.Children.Add(preview);
        var line=new WrapPanel();
        var copy=Button("复制",()=>{try{Clipboard.SetText(text);}catch{VoiceNotice("剪贴板被占用");}});
        var insert=Button("填入聊天",()=>{
            if(box.Text.Length+text.Length+2>box.MaxLength){VoiceNotice("文字过长，请复制");return;}
            Chat();box.AppendText((box.Text.Length>0?"\r\n":"")+text);anchor=caret=box.Text.Length;Sync();box.ScrollToEnd();
        });
        foreach(var action in new[]{copy,insert}){
            action.Padding=new Thickness(4,0,6,0);action.Height=24;((TextBlock)action.Child).FontSize=12;
            line.Children.Add(action);
        }
        body.Children.Add(line);
        var wrap=new Border{Child=body,BorderBrush=ColorOf("#46636363"),BorderThickness=new Thickness(1,0,0,0),Margin=new Thickness(8,1,0,3)};
        Border toggle=null;
        Action draw=()=>{
            bool open=expandedVoices.Contains(path);
            ((TextBlock)toggle.Child).Text=open?"⌄  转写文字":"›  转写文字";
            wrap.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        };
        toggle=Button("",()=>{
            if(!expandedVoices.Add(path))expandedVoices.Remove(path);
            draw();
        });
        toggle.HorizontalAlignment=HorizontalAlignment.Left;
        toggle.Height=25;toggle.Padding=new Thickness(5,0,5,0);
        ((TextBlock)toggle.Child).FontSize=12;draw();
        card.Children.Add(toggle);card.Children.Add(wrap);
    }
    SoundPlayer listening;
    System.Windows.Threading.DispatcherTimer playbackEnd;
    Stopwatch elapsedVoice=new Stopwatch();
    StackPanel recordings;
    Border recordControl;
    bool VoiceBusy{get{return recording!=null||speechCancel!=null;}}
    void UpdateVoiceClock(DockPanel page){
        if(page==null)return;
        var clock=(TextBlock)page.Tag;
        string next="电脑声音   "+(recording==null?"00:00":VoiceTime((int)elapsedVoice.Elapsed.TotalSeconds));
        if(clock.Text!=next)clock.Text=next;
    }
    void VoiceTick(){
        if(!VoiceBusy)VoiceText.Cool();
        if(recording==null||finishing)return;
        UpdateVoiceClock(voicePageRoot);
        string t=VoiceTime((int)elapsedVoice.Elapsed.TotalSeconds);
        if(badgeText!=null){
            var label=badgeText.Inlines.LastInline as System.Windows.Documents.Run;
            if(label!=null&&label.Text!="电脑  "+t)label.Text="电脑  "+t;
        }
        if(elapsedVoice.Elapsed.TotalMinutes>=30)EndVoice(false);
    }
    static string VoiceTime(int seconds){return (seconds/60).ToString("00")+":"+(seconds%60).ToString("00");}
    void VoicePage(){OpenRecordings(false);}
    static bool VoiceTextAvailable(){return !String.IsNullOrEmpty(SpeechPack.ExistingPython());}
    Border speechInstallButton;
    void InstallSpeech(){
        if(SpeechDownload.Show())ReloadVoices();
    }
    void ToolRecordings(){OpenRecordings(true);}
    void BackToTools(){StopPlayback();ToolsPage();}
    void UpdateRecordControl(){
        if(recordControl==null)return;
        bool live=recording!=null;
        string caption=live?(finishing?"正在保存…":"■  停止并保存"):"●  开始录音";
        var label=(TextBlock)recordControl.Child;
        label.Text=caption;
        label.Foreground=live?ColorOf("#EA635B"):SystemInk;
        recordControl.IsEnabled=!finishing;
        System.Windows.Automation.AutomationProperties.SetName(recordControl,caption);
    }
    void OpenRecordings(bool fromTools){
        if(voicePageRoot!=null&&panel.IsVisible){panel.Raise();return;}
        if(!fromTools&&(!panel.IsVisible||chatShell==null||panel.Content!=chatShell))Chat();
        CloseCapacity();StopTyping();menu=true;deleteFile=null;
        var root=new DockPanel();
        var header=HeaderLine();var line=new DockPanel();
        Add(line,fromTools?IconButton("back","返回工具",BackToTools):IconButton("back","返回聊天",Chat),Dock.Left);
        Add(line,IconButton("close","收起窗口",CloseChat),Dock.Right);
        var title=Label("录音记录",13,Ink,true);title.Margin=new Thickness(5,0,0,0);
        line.Children.Add(title);header.Child=line;Add(root,header,Dock.Top);
        recordControl=Button("",VoiceToggle,true);
        recordControl.Height=34;recordControl.Padding=new Thickness(9,0,9,0);
        recordControl.BorderBrush=Hairline;recordControl.BorderThickness=new Thickness(1);
        UpdateRecordControl();
        var controls=new DockPanel{Margin=new Thickness(4,5,4,9)};
        Add(controls,recordControl,Dock.Right);
        var clock=Label("电脑声音   00:00",13,Ink,true);
        controls.Children.Add(clock);
        Add(root,controls,Dock.Top);
        root.Tag=clock;UpdateVoiceClock(root);
        var install=speechInstallButton=Button("下载离线转写包   ↓",InstallSpeech);
        install.HorizontalAlignment=HorizontalAlignment.Left;install.Height=28;
        ((TextBlock)install.Child).FontSize=12;
        install.Visibility=SpeechPack.Installed?Visibility.Collapsed:Visibility.Visible;
        Add(root,install,Dock.Top);
        root.Unloaded+=delegate{if(speechInstallButton==install)speechInstallButton=null;};
        recordings=new StackPanel();recordings.Loaded+=delegate{ReloadVoices();};
        root.Children.Add(new ScrollViewer{Content=recordings,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false});
        voicePageRoot=root;
        if(fromTools)PresentShell(Frame(root));else OpenSubpage(root);
        ReloadVoices();
    }
    void ReloadVoices(){
        if(choices!=null&&choices.IsVisible)RefreshChoices();
        if(recordings==null||!recordings.IsVisible)return;
        if(speechInstallButton!=null&&SpeechPack.Installed)speechInstallButton.Visibility=Visibility.Collapsed;
        UpdateRecordControl();UpdateVoiceClock(voicePageRoot);
        recordings.Children.Clear();
        try{
            var files=Directory.Exists(RecordingDir)?new DirectoryInfo(RecordingDir).GetFiles("*.wav"):new FileInfo[0];
            Array.Sort(files,(a,b)=>b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            if(files.Length==0)recordings.Children.Add(Label("暂无录音",12));
            foreach(var file in files){
                string path=file.FullName,txt=Path.ChangeExtension(path,".txt");
                bool processing=runningFile==path||voiceJobs.Contains(path);
                string text="";
                try{if(File.Exists(txt))text=File.ReadAllText(txt,Encoding.UTF8);}
                catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
                var card=new StackPanel{Margin=new Thickness(3,8,4,7)};
                var title=Label(RecordingTitle(file),12,Ink,true);
                title.TextWrapping=TextWrapping.NoWrap;title.TextTrimming=TextTrimming.CharacterEllipsis;
                var duration=Label(VoiceTime((int)Math.Round(file.Length/32000.0)),12);
                var play=IconButton(playingFile==path?"stop":"play",playingFile==path?"停止":"试听",()=>PlayFile(path));
                var line=new DockPanel();Add(line,play,Dock.Left);Add(line,duration,Dock.Right);line.Children.Add(title);
                card.Children.Add(line);
                var actions=new WrapPanel{Margin=new Thickness(24,0,0,0)};
                Action<string,Action> add=(name,run)=>{
                    var b=Button(name,run);b.Padding=new Thickness(5,0,5,0);b.Height=24;
                    ((TextBlock)b.Child).FontSize=12;actions.Children.Add(b);
                };

                if(processing){
                    var state=Label(runningFile==path?"转写中…":"排队中",12);
                    state.Margin=new Thickness(5,0,5,0);actions.Children.Add(state);
                    add("取消",()=>CancelVoiceJob(path));
                }else add(text.Length==0?"转文字":"重新转文字",()=>{if(VoiceTextAvailable()||SpeechDownload.Show())EnqueueVoice(path,true);});
                add("另存",()=>ExportFile(path));
                add(deleteFile==path?"确认删除":"删除",()=>DeleteVoice(path));
                card.Children.Add(actions);
                if(text.Length>0)AddTranscript(card,path,text);
                recordings.Children.Add(new Border{Child=card,BorderThickness=new Thickness(0,0,0,1),BorderBrush=ColorOf("#35555555")});
            }
        }catch{VoiceNotice("无法读取录音目录");}
    }
    void DeleteVoice(string path){
        if(deleteFile!=path){deleteFile=path;ReloadVoices();return;}
        deleteFile=null;
        try{
            if(playingFile==path)StopPlayback();
            CancelVoiceJob(path);
            File.Delete(path);File.Delete(Path.ChangeExtension(path,".txt"));expandedVoices.Remove(path);
            attached.Remove(Path.GetFileName(path));DrawChips();
        }catch{VoiceNotice("删除失败");}
        ReloadVoices();
    }
    void ExportFile(string path){
        var dlg=new Microsoft.Win32.SaveFileDialog{Filter="WAV 音频|*.wav",FileName=Path.GetFileName(path)};
        try{if(dlg.ShowDialog(panel)==true&&dlg.FileName!=path)File.Copy(path,dlg.FileName,true);}
        catch{VoiceNotice("另存失败");}
    }
    void StopPlayback(){
        if(playbackEnd!=null){playbackEnd.Stop();playbackEnd=null;}
        if(listening!=null){listening.Stop();listening.Dispose();listening=null;playingFile=null;ReloadVoices();}
    }
    void PlayFile(string path){
        if(recording!=null){VoiceNotice("请先停止录音");return;}
        bool stop=playingFile==path;StopPlayback();if(stop)return;
        try{
            listening=new SoundPlayer(path);listening.Play();playingFile=path;
            playbackEnd=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(new FileInfo(path).Length/32000.0+.3)};
            playbackEnd.Tick+=delegate{StopPlayback();};playbackEnd.Start();ReloadVoices();
        }catch{StopPlayback();VoiceNotice("无法播放录音");}
    }
    async void BeginVoice(){
        if(recording!=null||quitting)return;
        badgeOpen=false;StopPlayback();var capture=new VoiceCapture();recording=capture;finishing=discardRecording=false;
        string part=null;
        try{
            Directory.CreateDirectory(RecordingDir);
            DateTime started=DateTime.Now;elapsedVoice.Restart();DrawBadge();ReloadVoices();
            var path=Path.Combine(RecordingDir,started.ToString("yyyy-MM-dd_HH-mm-ss-fff",System.Globalization.CultureInfo.InvariantCulture)+".wav");
            part=path+".part";
            capture.Start(part);
            try{if(VoiceTextAvailable())VoiceText.Warm();}catch{}

            long size=await capture.Done;
            if(discardRecording||quitting){try{if(File.Exists(part))File.Delete(part);}catch{}return;}
            if(size<6200){try{if(File.Exists(part))File.Delete(part);}catch{}VoiceNotice("录音太短或没有声音");return;}
            if(File.Exists(path))File.Replace(part,path,null);else File.Move(part,path);
            part=null;
            if(VoiceTextAvailable())EnqueueVoice(path);

        }catch(Exception ex){
            if(part!=null)try{if(File.Exists(part))File.Delete(part);}catch{}
            RunLog.Error("录音失败",ex);VoiceNotice(ex is IOException?"无法保存录音":"无法录音，请检查默认播放设备");
        }
        finally{
            elapsedVoice.Stop();recording=null;finishing=false;capture.Dispose();
            if(!quitting){DrawBadge();ReloadVoices();if(exitAfterRecording){exitAfterRecording=false;ExitApp();}}
        }
    }
    bool exitAfterRecording;
    void EndVoice(bool discard){
        if(recording==null)return;
        if(finishing)return;
        if(discard)discardRecording=true;
        finishing=true;UpdateRecordControl();recording.Stop();
    }
    void CancelVoiceJob(string path){
        if(runningFile==path&&speechCancel!=null)speechCancel.Cancel();
        int n=voiceJobs.Count;
        for(int i=0;i<n;i++){
            string f=voiceJobs.Dequeue();
            if(f!=path)voiceJobs.Enqueue(f);
        }
        ReloadVoices();
    }
    async void EnqueueVoice(string path,bool replace=false){
        if(voiceJobs.Contains(path)||runningFile==path||!File.Exists(path)||(!replace&&File.Exists(Path.ChangeExtension(path,".txt"))))return;
        voiceJobs.Enqueue(path);
        if(speechCancel!=null){ReloadVoices();return;}
        while(!quitting&&voiceJobs.Count>0){
            var f=voiceJobs.Dequeue();if(!File.Exists(f))continue;
            runningFile=f;
            using(var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(15))){
                speechCancel=cancel;DrawBadge();ReloadVoices();
                try{
                    var data=await Task.Run(()=>File.ReadAllBytes(f));
                    var value=await VoiceText.ConvertSpeech(data,cancel.Token);
                    if(!quitting&&!cancel.IsCancellationRequested&&File.Exists(f)){
                        if(!String.IsNullOrWhiteSpace(value)){
                            string output=Path.ChangeExtension(f,".txt");
                            cancel.Token.ThrowIfCancellationRequested();
                            AtomicFile.WriteText(output,value);
                            expandedVoices.Add(f);
                            if(attached.Contains(Path.GetFileName(f)))DrawChips();
                        }
                        else VoiceNotice("录音已保存，未识别到语音");
                    }
                }catch(Exception ex){if(!cancel.IsCancellationRequested&&!quitting){RunLog.Error("转写失败",ex);VoiceNotice("音频已保存，转写失败，可重试");}}
                finally{speechCancel=null;runningFile=null;if(!quitting){DrawBadge();ReloadVoices();}}
            }
        }
    }
    void CloseVoice(){
        EndVoice(true);if(speechCancel!=null)speechCancel.Cancel();VoiceText.Release();
        if(voiceBadge!=null)voiceBadge.Close();StopPlayback();
    }
}

