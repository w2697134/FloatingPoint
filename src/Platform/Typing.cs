using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

// Global keyboard and mouse hooks for typing into the pet while another app keeps the focus.
// They run on their own thread, so a busy UI thread never holds up other programs' input.
sealed class KeyHook
{
    [StructLayout(LayoutKind.Sequential)] struct KeyInfo { public int vk, scan, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MouseInfo { public int x, y, data, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr hwnd; public int message; public IntPtr w, l; public int time, x, y; }
    delegate IntPtr KeyProc(int code, IntPtr w, ref KeyInfo k);
    delegate IntPtr MouseProc(int code, IntPtr w, ref MouseInfo m);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, KeyProc p, IntPtr mod, int thread);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, MouseProc p, IntPtr mod, int thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, ref KeyInfo k);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, ref MouseInfo m);
    [DllImport("user32.dll")] static extern int GetMessage(out Msg m, IntPtr h, int min, int max);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(int thread, int msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
    const int Check = 0x0401;

    public Action<int, int, bool> Key;   // virtual key, scan code, pressed
    public Action<int, int> Click;       // screen pixels
    public Func<int,bool> GlobalChord;
    public Action Leave;                 // Alt or Win: hand the keyboard back
    volatile bool active;
    public volatile bool ClipEscapeNeeded,Composing;
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    internal static bool EditorShortcut(int vk){
        return vk==32||vk=='A'||vk=='C'||vk=='V'||vk=='X'||vk=='Z'||vk==13||vk==8||vk==0x2E||
            (vk>=0x23&&vk<=0x28)||vk==0x2D;
    }
    readonly object gate = new object();
    readonly HashSet<int> held = new HashSet<int>();   // swallowed keys still down; hook thread only
    int thread;
    IntPtr keyHook, mouseHook;
    readonly KeyProc keyProc;
    readonly MouseProc mouseProc;

    public KeyHook() { keyProc = OnKey; mouseProc = OnMouse; }

    public bool Start()
    {
        lock (gate) {
            active = true;
            if (thread != 0) return true;
            bool ok = false;
            var ready = new ManualResetEvent(false);
            var t = new Thread(() => Run(ready, ref ok)) { IsBackground = true, Name = "WinHelperKeys" };
            t.Start();
            ready.WaitOne(3000);
            if (!ok) active = false;
            return ok;
        }
    }

    // Keys pressed while typing stay swallowed until released, so other apps never see a lone key-up.
    public void Stop()
    {
        active = false;
        lock (gate) { if (thread != 0) PostThreadMessage(thread, Check, IntPtr.Zero, IntPtr.Zero); }
    }

    void Run(ManualResetEvent ready, ref bool ok)
    {
        var module = GetModuleHandle(null);
        keyHook = SetWindowsHookEx(13, keyProc, module, 0);
        mouseHook = SetWindowsHookEx(14, mouseProc, module, 0);
        ok = keyHook != IntPtr.Zero && mouseHook != IntPtr.Zero;
        if (ok) thread = GetCurrentThreadId();
        ready.Set();
        if (ok) {
            Msg m;
            while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) {
                if (m.message != Check) continue;
                bool quit = false;
                lock (gate) { if (!active && held.Count == 0) { thread = 0; quit = true; } }
                if (quit) break;
            }
        }
        if (keyHook != IntPtr.Zero) UnhookWindowsHookEx(keyHook);
        if (mouseHook != IntPtr.Zero) UnhookWindowsHookEx(mouseHook);
        keyHook = mouseHook = IntPtr.Zero;
        held.Clear();
    }

    static bool Modifier(int vk) { return vk == 0x10 || vk == 0x11 || (vk >= 0xA0 && vk <= 0xA3); }
    // Keys that keep working in the other app: function keys, media and volume keys, lock keys, Print Screen, Pause.
    static bool PassThrough(int vk)
    {
        return (vk >= 0x70 && vk <= 0x87) || (vk >= 0xA6 && vk <= 0xB7) || vk == 0x14 || vk == 0x90 || vk == 0x91 || vk == 0x2C || vk == 0x13;
    }

    IntPtr OnKey(int code, IntPtr w, ref KeyInfo k)
    {
        if (code < 0) return CallNextHookEx(keyHook, code, w, ref k);
        int vk = k.vk;
        bool up = (k.flags & 0x80) != 0;
        var report = Key;
        if (!active) {
            if (up && held.Remove(vk)) {
                if (Modifier(vk) && report != null) report(vk, k.scan, false);
                if (held.Count == 0) PostThreadMessage(thread, Check, IntPtr.Zero, IntPtr.Zero);
                return new IntPtr(1);
            }
            return CallNextHookEx(keyHook, code, w, ref k);
        }
        if (vk == 0x5B || vk == 0x5C || vk == 0x12 || vk == 0xA4 || vk == 0xA5) {
            if (!up) { active = false; var leave = Leave; if (leave != null) leave(); }
            return CallNextHookEx(keyHook, code, w, ref k);
        }
        // Own both halves of Shift while composing so a tap cannot also toggle
        // the foreground application's IME. Never claim a pre-existing key-up.
        if(vk==0x10||vk==0xA0||vk==0xA1){
            bool owned=up?held.Remove(vk):held.Contains(vk);
            if(!up&&!owned&&GetAsyncKeyState(0x11)>=0&&GetAsyncKeyState(vk)>=0)
                owned=held.Add(vk);
            if(report!=null)report(vk,k.scan,!up);
            if(owned)return new IntPtr(1);
            return CallNextHookEx(keyHook,code,w,ref k);
        }
        if(vk==0x11||vk==0xA2||vk==0xA3){
            if(report!=null)report(vk,k.scan,!up);
            return CallNextHookEx(keyHook,code,w,ref k);
        }
        if(!held.Contains(vk)){
            if(GetAsyncKeyState(0x11)<0&&GlobalChord!=null&&GlobalChord(vk))
                return CallNextHookEx(keyHook,code,w,ref k);
            if(vk==0x1B&&!ClipEscapeNeeded&&!Composing){
                if(!up){active=false;var end=Leave;if(end!=null)end();}
                return CallNextHookEx(keyHook,code,w,ref k);
            }
            if(vk==9&&!up&&report!=null)report(vk,k.scan,true);
            if(vk==9||((GetAsyncKeyState(0x11)<0)&&(!EditorShortcut(vk)||(GetAsyncKeyState(0x10)<0&&vk>='A'&&vk<='Z'))))
                return CallNextHookEx(keyHook,code,w,ref k);
        }
        if (PassThrough(vk)) {
            if (report != null) report(vk, k.scan, !up);
            return CallNextHookEx(keyHook, code, w, ref k);
        }
        if (up && !held.Remove(vk)) {
            // Went down before typing started: the other app owns it.
            if (Modifier(vk) && report != null) report(vk, k.scan, false);
            return CallNextHookEx(keyHook, code, w, ref k);
        }
        if (!up) held.Add(vk);
        if (report != null) report(vk, k.scan, !up);
        return new IntPtr(1);
    }

    IntPtr OnMouse(int code, IntPtr w, ref MouseInfo m)
    {
        int msg = w.ToInt32();
        if (code >= 0 && active && (msg == 0x201 || msg == 0x204 || msg == 0x207)) {
            var click = Click;
            if (click != null) click(m.x, m.y);
        }
        return CallNextHookEx(mouseHook, code, w, ref m);
    }
}

partial class WinHelper
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, int flags);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, IntPtr pid);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(int thread);
    [DllImport("user32.dll")] static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size, uint flags, IntPtr layout);

    readonly KeyHook keys = new KeyHook();
    readonly Grid inputHost = new Grid();
    readonly TextBlock measure = Label("", 14);
    readonly DispatcherTimer blink = new DispatcherTimer();
    Rectangle cursor;
    bool typing, shiftDown, ctrlDown, capsOn;
    int anchor, caret;
    IntPtr typingForeground;

    void BuildInput()
    {
        box.FontWeight = measure.FontWeight = FontWeights.Medium; box.FontSize = 14; box.Foreground = ColorOf(Ink); box.Background = Brushes.Transparent;
        box.AcceptsReturn = true; box.TextWrapping = TextWrapping.Wrap; box.MaxLength = 65536;
        box.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden; box.BorderThickness = new Thickness(0);
        box.VerticalContentAlignment = VerticalAlignment.Center; box.FocusVisualStyle = null;
        // The pet never takes the keyboard focus: the hook feeds this box instead.
        box.Focusable = false; box.IsTabStop = false; box.ContextMenu = null;
        box.IsInactiveSelectionHighlightEnabled = true; box.SelectionBrush = ColorOf("#A8A8A8");
        box.TextChanged += delegate {
            anchor = Math.Min(anchor, box.Text.Length); caret = Math.Min(caret, box.Text.Length);
            Refresh();
        };
        measure.FontFamily = new FontFamily("Microsoft YaHei UI");
        cursor = new Rectangle { Width = 1.6, Fill = ColorOf(Ink), IsHitTestVisible = false, Visibility = Visibility.Hidden };
        var layer = new Canvas { IsHitTestVisible = false };
        layer.Children.Add(cursor);
        inputHost.Children.Add(box); inputHost.Children.Add(layer);
        blink.Interval = TimeSpan.FromMilliseconds(530);
        blink.Tick += delegate { if (typing) cursor.Visibility = cursor.Visibility == Visibility.Visible ? Visibility.Hidden : Visibility.Visible; };
        keys.GlobalChord=vk=>{
            int index=Array.IndexOf(chords,((GetAsyncKeyState(0x10)<0?6:2)<<8)|vk);
            return index>=0&&Bound(ShortcutIds[index]);
        };
        keys.Key = (vk, scan, down) => Dispatcher.BeginInvoke(new Action(() => OnKey(vk, scan, down)));
        keys.Click = (x, y) => Dispatcher.BeginInvoke(new Action(() => ClickedAt(x, y)));
        keys.Leave = () => Dispatcher.BeginInvoke(new Action(StopTyping));
    }

    Border InputField()
    {
        var old = inputHost.Parent as Border;
        if (old != null) old.Child = null;
        var f = new Border {
            Background = ColorOf("#1FFFFFFF"), CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, 8, 0),
            BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent, Padding = new Thickness(10.5, 3.5, 10.5, 3.5),
            Child = inputHost, Cursor = Cursors.IBeam };
        f.PreviewMouseLeftButtonDown += (o, e) => {
            e.Handled = true;
            StartTyping();
            if (!typing) return;
            CancelPinyin();
            int at = CharAt(box, e.GetPosition(box));
            if (e.ClickCount == 2) { anchor = WordLeft(at); caret = WordRight(at); }
            else if (e.ClickCount >= 3) { anchor = 0; caret = box.Text.Length; }
            else { anchor = caret = at; f.CaptureMouse(); }
            Sync();
        };
        f.PreviewMouseMove += (o, e) => {
            if (!f.IsMouseCaptured || !typing) return;
            caret = CharAt(box, e.GetPosition(box)); Sync();
        };
        f.PreviewMouseLeftButtonUp += (o, e) => { e.Handled = true; if (f.IsMouseCaptured) f.ReleaseMouseCapture(); };
        f.PreviewMouseRightButtonUp += (o, e) => { e.Handled = true; StartTyping(); if (typing) PasteHere(); };
        return f;
    }

    void StartTyping()
    {
        if (PrivateChat || menu || field == null || !panel.IsVisible) return;
        if(typeJob!=null)typeJob.Cancel();
        if (!typing) {
            shiftDown = GetAsyncKeyState(0x10) < 0; ctrlDown = GetAsyncKeyState(0x11) < 0;
            capsOn = (GetKeyState(0x14) & 1) != 0;
#if !FLOAT_TEST
            if (!keys.Start()) { Notice("没能接管键盘，请重启浮点再试。"); return; }
#endif
            shiftKeys.Clear();shiftTap=false;
            languageHeld=false;typingLimit.Reset();typing = true;if(placeholder!=null)placeholder.Visibility=Visibility.Collapsed; typingForeground = GetForegroundWindow();
            anchor = caret = box.Text.Length;
            if(composer!=null)composer.BorderBrush=activeRim;
        }
        Sync();
    }

    void StopTyping()
    {
        if (!typing) return;
        shiftKeys.Clear();shiftTap=false;
        CancelPinyin();
        typing = false;if(placeholder!=null&&box.Text.Length==0)placeholder.Visibility=Visibility.Visible; keys.Stop(); blink.Stop();
        cursor.Visibility = Visibility.Hidden;
        if(composer!=null)composer.BorderBrush=rim;
        box.Select(caret, 0);
    }

    // Leaving the pet: another window came to the front, or the user clicked outside it.
    void WatchFocus() { if (typing && GetForegroundWindow() != typingForeground) StopTyping(); }
    void ClickedAt(int x, int y)
    {
        shiftTap=false;
        if (!typing) return;
        var hit = GetAncestor(WindowFromPoint(new System.Drawing.Point(x, y)), 2);
        if (hit != new WindowInteropHelper(panel).Handle && hit != new WindowInteropHelper(pet).Handle) StopTyping();
    }

    sealed class PressLimit {
        readonly Dictionary<int,int> counts=new Dictionary<int,int>();
        public bool Accept(int key,bool down){
            if(!down){counts.Remove(key);return true;}
            int n;counts.TryGetValue(key,out n);
            if(n>=2)return false;
            counts[key]=n+1;return true;
        }
        public void Reset(){counts.Clear();}
    }
    bool languageHeld,shiftTap;
    int shiftStart;
    readonly HashSet<int> shiftKeys=new HashSet<int>();
    void ShiftKey(int vk,bool down){
        if(!typing)return;
        if(down){
            if(!shiftKeys.Add(vk))return;
            shiftTap=!shiftDown&&!ctrlDown&&shiftKeys.Count==1;
            shiftStart=Environment.TickCount;
            shiftDown=true;
        }else{
            bool matched=shiftKeys.Remove(vk);
            shiftDown=shiftKeys.Count!=0;
            bool toggle=matched&&shiftTap&&!shiftDown&&!ctrlDown&&
                unchecked((uint)(Environment.TickCount-shiftStart))<=550;
            shiftTap=false;
            if(toggle)ToggleLanguage();
        }
    }
    readonly PressLimit typingLimit=new PressLimit();
    void OnKey(int vk, int scan, bool down)
    {
        if(vk==0x10||vk==0xA0||vk==0xA1){ShiftKey(vk,down);return;}
        if(down)shiftTap=false;
        if(vk==9)return;
        if(vk==32){
            if(!down)languageHeld=false;
            else if(languageHeld)return;
            else if(ctrlDown)languageHeld=true;
        }
        if(!typingLimit.Accept(vk,down))return;
        if (vk == 0x11 || vk == 0xA2 || vk == 0xA3) { ctrlDown = down; return; }
        if (vk == 0x14) { if (down) {CancelPinyin();capsOn = !capsOn;} return; }
        if (!down || !typing) return;
        bool shift = shiftDown, ctrl = ctrlDown;
        if(PinyinKey(vk,scan,shift,ctrl))return;
        int length = box.Text.Length;
        switch (vk) {
            case 0x1B: if(!clipArea.IsEmpty)ClearClip();else StopTyping(); return;
            case 0x0D: if (shift || ctrl) Put("\r\n"); else Submit(); return;
            case 0x08: Erase(false, ctrl); return;
            case 0x2E: Erase(true, ctrl); return;
            case 0x25: Move(anchor != caret && !shift ? Math.Min(anchor, caret) : ctrl ? WordLeft(caret) : Prev(caret), shift); return;
            case 0x27: Move(anchor != caret && !shift ? Math.Max(anchor, caret) : ctrl ? WordRight(caret) : Next(caret), shift); return;
            case 0x24: Move(ctrl ? 0 : LineStart(caret), shift); return;
            case 0x23: Move(ctrl ? length : LineEnd(caret), shift); return;
            case 0x26: Move(Vertical(caret, -1), shift); return;
            case 0x28: Move(Vertical(caret, 1), shift); return;
            case 0x2D: if (shift) PasteHere(); return;
            case 0xE7: Put(((char)scan).ToString()); return;   // VK_PACKET: text sent by input tools
        }
        if (ctrl) {
            switch (vk) {
                case 'A': anchor = 0; caret = length; Sync(); break;
                case 'C': CopyTyped(); break;
                case 'X': if (CopyTyped()) Put(""); break;
                case 'V': PasteHere(); break;
                case 'Z': if (box.CanUndo) { box.Undo(); TakeSelection(); } break;

            }
            return;
        }
        string text = Translate(vk, scan, shift);
        if (text.Length > 0) Put(text);
    }

    string Translate(int vk, int scan, bool shift)
    {
        var state = new byte[256];
        if (shift) state[0x10] = 0x80;
        if (capsOn) state[0x14] = 1;
        var text = new StringBuilder(8);
        var layout = GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero));
        int n = ToUnicodeEx((uint)vk, (uint)scan, state, text, text.Capacity, 4, layout);
        if (n <= 0) return "";
        var result = new StringBuilder();
        for (int i = 0; i < n && i < text.Length; i++) if (text[i] >= 0x20 && text[i] != 0x7F) result.Append(text[i]);
        return result.ToString();
    }

    // Replace the selection with text and put the caret after it.
    void Put(string text)
    {
        int start = Math.Min(anchor, caret), length = Math.Abs(caret - anchor);
        int room = box.MaxLength - (box.Text.Length - length);
        if (text.Length > room) { Notice("内容超过 65,536 字符，请分段粘贴。");return; }
        if (text.Length == 0 && length == 0) return;
        box.Select(start, length);
        box.SelectedText = text;
        anchor = caret = start + text.Length;
        Sync();
    }

    void Erase(bool forward, bool word)
    {
        if (anchor == caret) {
            if (forward) { if (caret >= box.Text.Length) return; anchor = word ? WordRight(caret) : Next(caret); }
            else { if (caret == 0) return; anchor = word ? WordLeft(caret) : Prev(caret); }
        }
        Put("");
    }

    void Move(int to, bool extend) { caret = to; if (!extend) anchor = to; Sync(); }

    bool CopyTyped()
    {
        if (anchor == caret) return false;
        try { Clipboard.SetText(box.Text.Substring(Math.Min(anchor, caret), Math.Abs(caret - anchor))); return true; }
        catch (ExternalException) { Notice("复制失败，请再试一次。"); return false; }
    }

    void TakeSelection() { anchor = box.SelectionStart; caret = box.SelectionStart + box.SelectionLength; Sync(); }

    int Prev(int i)
    {
        var t = box.Text;
        if (i <= 0) return 0;
        if (i >= 2 && ((t[i - 1] == '\n' && t[i - 2] == '\r') || Char.IsSurrogatePair(t[i - 2], t[i - 1]))) return i - 2;
        return i - 1;
    }
    int Next(int i)
    {
        var t = box.Text;
        if (i >= t.Length) return t.Length;
        if (i + 1 < t.Length && ((t[i] == '\r' && t[i + 1] == '\n') || Char.IsSurrogatePair(t[i], t[i + 1]))) return i + 2;
        return i + 1;
    }
    int WordLeft(int i)
    {
        var t = box.Text;
        while (i > 0 && Char.IsWhiteSpace(t[i - 1])) i--;
        if (i > 0 && Char.IsLetterOrDigit(t[i - 1])) { while (i > 0 && Char.IsLetterOrDigit(t[i - 1])) i--; }
        else if (i > 0) i = Prev(i);
        return i;
    }
    int WordRight(int i)
    {
        var t = box.Text;
        if (i < t.Length && Char.IsLetterOrDigit(t[i])) { while (i < t.Length && Char.IsLetterOrDigit(t[i])) i++; }
        else if (i < t.Length && !Char.IsWhiteSpace(t[i])) i = Next(i);
        while (i < t.Length && Char.IsWhiteSpace(t[i]) && t[i] != '\r' && t[i] != '\n') i++;
        return i;
    }
    int LineStart(int i)
    {
        box.UpdateLayout();
        int line = box.GetLineIndexFromCharacterIndex(Math.Min(i, Math.Max(0, box.Text.Length)));
        return line < 0 ? 0 : box.GetCharacterIndexFromLineIndex(line);
    }
    int LineEnd(int i)
    {
        box.UpdateLayout();
        var t = box.Text;
        int line = box.GetLineIndexFromCharacterIndex(i);
        if (line < 0) return t.Length;
        int end = box.GetCharacterIndexFromLineIndex(line) + box.GetLineLength(line);
        while (end > 0 && end > i && (t[end - 1] == '\n' || t[end - 1] == '\r')) end--;
        return Math.Min(end, t.Length);
    }
    int Vertical(int i, int direction)
    {
        box.UpdateLayout();
        var r = box.GetRectFromCharacterIndex(i);
        if (r.IsEmpty) return i;
        return CharAt(box, new Point(r.Left + .5, direction < 0 ? r.Top - r.Height / 2 : r.Bottom + r.Height / 2));
    }

    void Sync()
    {
        int length = box.Text.Length;
        anchor = Math.Max(0, Math.Min(anchor, length)); caret = Math.Max(0, Math.Min(caret, length));
        box.Select(Math.Min(anchor, caret), Math.Abs(caret - anchor));
        PlaceCaret();
    }

    void PlaceCaret()
    {
        if (!typing) return;
        box.UpdateLayout();
        var r = box.GetRectFromCharacterIndex(caret);
        if (r.IsEmpty) { cursor.Visibility = Visibility.Hidden; return; }
        double view = box.ViewportHeight;
        if (view > 0 && (r.Top < 0 || r.Bottom > view)) {
            box.ScrollToVerticalOffset(Math.Max(0, box.VerticalOffset + (r.Top < 0 ? r.Top : r.Bottom - view)));
            box.UpdateLayout();
            r = box.GetRectFromCharacterIndex(caret);
            if (r.IsEmpty) return;
        }
        var at = box.TranslatePoint(r.TopLeft, inputHost);
        Canvas.SetLeft(cursor, Math.Round(at.X)); Canvas.SetTop(cursor, at.Y); cursor.Height = Math.Max(12, r.Height);
        cursor.Visibility = Visibility.Visible;
        blink.Stop(); blink.Start();
    }
}
