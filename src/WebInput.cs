// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Automation;
namespace Rech {
// Many editors share a single Chrome_WidgetWin HWND. Query only the focused
// element's role, protection flags and runtime ID. Never ask for its text, name,
// selection, URL or the rest of the accessibility tree. No polling at idle.
internal sealed class WebInput : IDisposable {
    enum Outcome {Pending, Found, Protected, Missing}
    sealed class Sample {
        public int[] Id;
        public volatile Outcome Result;
        public readonly Stopwatch Clock=Stopwatch.StartNew();
    }
    readonly Sample first=new Sample();
    Sample last;
    readonly uint pid;
    volatile bool disposed;
    static int jobs;
    public WebInput(uint process){pid=process; Start(first);}
    void Start(Sample s){
        if(Interlocked.Increment(ref jobs)>2){Interlocked.Decrement(ref jobs);s.Result=Outcome.Missing;return;}
        ThreadPool.QueueUserWorkItem(delegate(object unused){
            try {
                // Chromium may initially report the enclosing pane while accessibility initializes.
                for(int n=0;n<6 && !disposed && s.Clock.ElapsedMilliseconds<580;n++){
                    if(n!=0)Thread.Sleep(42);
                    try {
                        var e=AutomationElement.FocusedElement;
                        if(e==null || (uint)e.Current.ProcessId!=pid)continue;
                        if(e.Current.IsPassword){s.Result=Outcome.Protected;return;}
                        var type=e.Current.ControlType;
                        if(type!=ControlType.Edit && type!=ControlType.Document && type!=ControlType.ComboBox)continue;
                        object readOnly=e.GetCurrentPropertyValue(ValuePattern.IsReadOnlyProperty,true);
                        if(readOnly is bool && (bool)readOnly){s.Result=Outcome.Protected;return;}
                        if(type==ControlType.Document && !(readOnly is bool))continue;
                        if(!e.Current.IsEnabled || !e.Current.HasKeyboardFocus)continue;
                        var id=e.GetRuntimeId();if(id==null||id.Length==0)continue;
                        s.Id=id;s.Result=Outcome.Found;return;
                    }catch(ElementNotAvailableException){}catch(System.Runtime.InteropServices.COMException){}
                }
            }catch(Exception){}finally{if(s.Result==Outcome.Pending)s.Result=Outcome.Missing;Interlocked.Decrement(ref jobs);}
        });
    }
    internal static bool Equal(int[] a,int[] b){if(a==null||b==null||a.Length==0||a.Length!=b.Length)return false;for(int j=0;j<a.Length;j++)if(a[j]!=b[j])return false;return true;}
    public string Problem{get;private set;}
    public bool Verified{get;private set;}
    public bool Ready(){
        if(last==null){last=new Sample();Start(last);}
        if((first.Result==Outcome.Pending||last.Result==Outcome.Pending)&&last.Clock.ElapsedMilliseconds<620)return false;
        if(first.Result==Outcome.Protected||last.Result==Outcome.Protected)Problem="Защищённое поле";
        else if(first.Result!=Outcome.Found||last.Result!=Outcome.Found)Problem="Не удалось проверить поле";
        else if(!Equal(first.Id,last.Id))Problem="Другое поле ввода";
        else Verified=true;
        return true;
    }
    public void Dispose(){disposed=true;}
}
}
