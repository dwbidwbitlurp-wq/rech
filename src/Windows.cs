// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Text;

namespace Rech {
// Tiny dedicated message loop: never run disk/ASR/UI work inside the keyboard callback.
internal sealed class Hotkeys : IDisposable {
    delegate IntPtr Proc(int code,IntPtr w,IntPtr l);
    [DllImport("user32",SetLastError=true)] static extern IntPtr SetWindowsHookEx(int type,Proc cb,IntPtr mod,uint tid);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("user32")] static extern bool PostThreadMessage(uint tid,uint msg,IntPtr w,IntPtr l);
    [DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr handle);
    [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr h,int code,IntPtr w,IntPtr l);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    public static bool Held(int k){return (GetAsyncKeyState(k)&0x8000)!=0;}
    public static bool Modified(){return Held(16)||Held(17)||Held(18)||Held(91)||Held(92);}
    public const int Press=1,Release=2,Cancel=3,History=4;
    readonly Action<int> post;
    readonly Proc callback;
    readonly Thread thread;
    readonly ManualResetEvent ready=new ManualResetEvent(false);
    IntPtr hook;
    uint threadId;
    const int Delay=185;
    public const int TapFailed=5;
    [StructLayout(LayoutKind.Explicit,Size=40)]
    struct CapEvent {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public ushort vk;
        [FieldOffset(10)] public ushort scan;
        [FieldOffset(12)] public uint flags;
    }
    [DllImport("user32",SetLastError=true)] static extern uint SendInput(uint count,CapEvent[] inputs,int size);
    // Win64 KEYBDINPUT. Only a physical short press generates one pair; injected events bypass our hook.
    internal static bool ToggleCaps() {
        var pair=new[]{new CapEvent{type=1,vk=20,scan=58},new CapEvent{type=1,vk=20,scan=58,flags=2}};
        uint n=SendInput(2,pair,40);
        if(n==1)SendInput(1,new[]{pair[1]},40);
        return n==2;
    }
    void Tap(){if(!ToggleCaps())post(TapFailed);}

    System.Windows.Forms.Timer arm;
    public volatile bool Down;
    bool started;
    void Arm(){
        arm.Stop();
        if(!captured || history || !Down || Paused || started)return;
        started=true;post(Press);
    }
    bool captured,escape,history,pass;
    public volatile bool Active, Paused;
    public volatile bool ChangedTarget;
    public volatile int Stroke;
    public Hotkeys(Action<int> postEvent) {
        post=postEvent;callback=OnKey;
        thread=new Thread(Loop);thread.IsBackground=true;thread.SetApartmentState(ApartmentState.STA);thread.Start();ready.WaitOne();
        if(hook==IntPtr.Zero) throw new InvalidOperationException("Не удалось назначить Caps Lock.");
    }
    void Loop() {
        threadId=GetCurrentThreadId();
        arm=new System.Windows.Forms.Timer{Interval=Delay};arm.Tick+=delegate{Arm();};
        hook=SetWindowsHookEx(13,callback,GetModuleHandle(null),0);
        ready.Set();
        if(hook==IntPtr.Zero)return;
        try {Application.Run();} finally {Down=false;arm.Dispose();UnhookWindowsHookEx(hook);}
    }
    IntPtr OnKey(int code,IntPtr w,IntPtr l) {
        if(code>=0 && (Marshal.ReadInt32(l,8)&16)==0) {
            int k=Marshal.ReadInt32(l);
            bool up=(w.ToInt32()==0x101||w.ToInt32()==0x105);
            if(k==20) {
                if(up) {
                    pass=false;
                    if(captured) {
                        arm.Stop();
                        bool tap=Down && !started && !history && !Paused && !Modified();
                        Down=false;captured=false;
                        if(started)post(Release);else if(tap)Tap();
                        started=false;
                        return (IntPtr)1;
                    }
                } else if(captured) return (IntPtr)1;
                else if(!pass) {
                    // Shift+Caps Lock and OS shortcuts remain native.
                    if(Held(16)||Held(18)||Held(91)||Held(92)||Paused)pass=true;
                    else {
                        captured=true;history=Held(17);started=false;
                        if(history)post(History);else{unchecked{Stroke++;} Down=true;arm.Start();}
                        return (IntPtr)1;
                    }
                }
            } else if(k==27 && (escape || ((Active||Down) && !up))) {
                if(!escape && !up){Down=false;arm.Stop();post(Cancel);}
                escape=!up;return (IntPtr)1;
            } else if(Active && !up && (k==9 || k==13 || k==18 || k==91 || k==92 || k==164 || k==165)){
                ChangedTarget=true;
            }
        }
        return CallNextHookEx(hook,code,w,l);
    }
    public void Dispose(){if(thread.IsAlive){PostThreadMessage(threadId,0x12,IntPtr.Zero,IntPtr.Zero);thread.Join(800);}ready.Dispose();}
}

// Only inject Unicode characters into the same foreground window / focused native control.
// Never synthesize Enter, Ctrl+V or any other shortcut, or modify the clipboard.
internal sealed class Target : IDisposable {
    delegate void Changed(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint tid,uint time);
    [DllImport("user32")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,Changed cb,uint pid,uint tid,uint flags);
    [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr hook);
    readonly Changed changed;
    IntPtr foreHook,focusHook;
    readonly WebInput web;
    bool unsure;
    long since;
    public string Problem{get;private set;}
    void Block(string why){if(Safe)Problem=why;Safe=false;}
    public void Dispose(){if(web!=null)web.Dispose();if(foreHook!=IntPtr.Zero)UnhookWinEvent(foreHook);if(focusHook!=IntPtr.Zero)UnhookWinEvent(focusHook);foreHook=focusHook=IntPtr.Zero;}
    void ChangedFocus(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time){
        if(!Safe)return;
        if(evt==3){if(hwnd!=window)Block("Другое окно");return;}
        // Browser accessibility events come from different proxy HWNDs even when
        // the logical edit field is unchanged. Check its runtime ID at both ends.
        if(web!=null){Check();return;}
        if(hwnd!=control && (hwnd!=window || control==window || Focus(tid)!=control))Block("Другое поле ввода");
    }
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32")] static extern bool GetGUIThreadInfo(uint tid,ref Info data);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder name,int n);
    [DllImport("user32")] static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32",SetLastError=true)] static extern uint SendInput(uint count,Input[] inputs,int size);
    [StructLayout(LayoutKind.Sequential)] struct Info {
        public int size,flags;
        public IntPtr active,focus,capture,menu,move,caret;
        public int left,top,right,bottom;
    }
    [StructLayout(LayoutKind.Explicit,Size=40)] struct Input {
        [FieldOffset(0)] public uint type;
        [FieldOffset(10)] public ushort scan;
        [FieldOffset(12)] public uint flags;
    }
    [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true,EntryPoint="SendMessageTimeoutW")]
    static extern IntPtr ReplaceSelection(IntPtr h,int message,IntPtr undo,string value,uint flags,uint timeout,out IntPtr result);
    internal static bool NativeWrite(IntPtr hwnd,string value){
        int style=GetWindowLong(hwnd,-16);if(style==0 || (style&0x820)!=0 || Class(hwnd)!="Edit")return false;
        IntPtr result;
        return ReplaceSelection(hwnd,0xC2,(IntPtr)1,value,0x23,320,out result)!=IntPtr.Zero;
    }
    bool native,edit;
    readonly IntPtr window,control;
    readonly uint pid,tid;
    public bool Safe=true;
    static string Class(IntPtr h){StringBuilder s=new StringBuilder(160);GetClassName(h,s,s.Capacity);return s.ToString();}
    static IntPtr Focus(uint tid){Info i=new Info();i.size=Marshal.SizeOf(i);return GetGUIThreadInfo(tid,ref i)&&(i.flags&30)==0?i.focus:IntPtr.Zero;}
    public Target(bool automatic=true) {
        window=GetForegroundWindow();tid=GetWindowThreadProcessId(window,out pid);control=Focus(tid);
        string name=Class(window), field=Class(control);changed=ChangedFocus;
        native=field=="Edit";edit=field.IndexOf("edit",StringComparison.OrdinalIgnoreCase)>=0;
        Safe=name.Length>0 && field.Length>0 && window!=IntPtr.Zero && control!=IntPtr.Zero && tid!=0 && pid!=(uint)Process.GetCurrentProcess().Id &&
             name!="ConsoleWindowClass" && name!="CASCADIA_HOSTING_WINDOW_CLASS" && name!="Progman" && name!="WorkerW" && name!="Shell_TrayWnd";
        if(!Safe)Problem="Нет доступного поля";
        if(!automatic)Block("Автовставка выключена");
        if(Safe && name.StartsWith("Chrome_WidgetWin_",StringComparison.Ordinal) && (control==window||field.StartsWith("Chrome_",StringComparison.Ordinal)))web=new WebInput(pid);
        if(Safe){foreHook=SetWinEventHook(3,3,IntPtr.Zero,changed,0,0,0);focusHook=SetWinEventHook(0x8005,0x8005,IntPtr.Zero,changed,pid,0,0);if(foreHook==IntPtr.Zero||focusHook==IntPtr.Zero)Block("Не удалось проверить окно");}
        Check();
    }
    public void Check(bool insideStrip=false) {
        if(!Safe)return;
        uint p;
        if(window!=GetForegroundWindow()||tid!=GetWindowThreadProcessId(window,out p)||pid!=p){Block("Другое окно");return;}
        var f=Focus(tid);
        if(f!=control && (web==null || (f!=IntPtr.Zero && f!=window && (!Class(f).StartsWith("Chrome_",StringComparison.Ordinal)||!IsChild(window,f))))){Block("Другое поле ввода");return;}
        // A missing focus sample cannot authorize an insert. Give the same web
        // editor a short chance to restore its native focus before giving up.
        unsure=(f==IntPtr.Zero || (!insideStrip && Hotkeys.Held(1))||Hotkeys.Held(2)||Hotkeys.Held(4));
        if(unsure && web==null){Block("Проверьте поле ввода");return;}
        if(edit){int style=GetWindowLong(control,-16);if(style==0 || (style&0x820)!=0)Block("Поле защищено от ввода");}
    }
    [DllImport("user32")]static extern bool IsChild(IntPtr parent,IntPtr child);
    public bool Ready(){
        if(!Safe||web==null)return true;
        if(unsure){if(since==0)since=Stopwatch.GetTimestamp();if(Stopwatch.GetTimestamp()-since<Stopwatch.Frequency/3)return false;Block("Проверьте поле ввода");return true;}
        if(!web.Ready())return false;
        if(!web.Verified)Block(web.Problem);
        return true;
    }
    public bool Type(string text) {
        if(!Safe || unsure || (web!=null&&!web.Verified) || String.IsNullOrEmpty(text) || text.Length>8000 || Hotkeys.Modified())return false;
        string line=System.Text.RegularExpressions.Regex.Replace(text,@"[\p{Cc}\p{Zl}\p{Zp}]+"," ").Trim();
        if(line.Length==0)return false;
        if(native){Check();return Safe && !Hotkeys.Modified() && NativeWrite(control,line);}
        var inputs=new Input[2*line.Length];
        for(int i=0;i<line.Length;i++) {
            inputs[2*i]=new Input{type=1,scan=line[i],flags=4};
            inputs[2*i+1]=new Input{type=1,scan=line[i],flags=6};
        }
        Check();
        return Safe && !unsure && !Hotkeys.Modified() && SendInput((uint)inputs.Length,inputs,40)==inputs.Length;
    }
}
}
