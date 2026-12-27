// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
namespace Rech {
// Coalesce paints on the UI thread, never queue a backlog. Only alive while visible.
internal sealed class FrameClock {
    [DllImport("dwmapi")]static extern int DwmFlush();
    readonly Control host;readonly Action draw;
    int posted;volatile bool stopped;
    public FrameClock(Control host,Action draw){this.host=host;this.draw=draw;}
    public void Start(){var t=new Thread(Loop);t.IsBackground=true;t.Name="Rech display sync";t.Start();}
    public void Stop(){stopped=true;}
    void Loop(){
        long last=0;
        Action frame=delegate{try{if(!stopped)draw();} finally{Interlocked.Exchange(ref posted,0);}};
        while(!stopped){
            long before=Stopwatch.GetTimestamp();int code=DwmFlush();long now=Stopwatch.GetTimestamp();
            if(code!=0||now-before<Stopwatch.Frequency/1500){Thread.Sleep(10);now=Stopwatch.GetTimestamp();}
            if(stopped||now-last<Stopwatch.Frequency/80)continue;
            if(Interlocked.Exchange(ref posted,1)==0){last=now;try{host.BeginInvoke(frame);}catch(InvalidOperationException){break;}}
        }
    }
}
}
