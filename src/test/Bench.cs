// SPDX-License-Identifier: GPL-3.0-or-later
// Measures real ASR + encrypted journal + off-screen WinForms. Does NOT install hotkeys or access a microphone.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Windows.Forms;
namespace Rech {
internal static class Bench {
    const double MB=1000000;
    static readonly Process ui=Process.GetCurrentProcess();
    static readonly string decoder=Path.GetFullPath("rech-asr.exe");
    sealed class Phase : IDisposable {
        List<long> ws=new List<long>(),commit=new List<long>(),worker=new List<long>();
        string name; long next; Stopwatch clock=Stopwatch.StartNew();
        public Phase(string state){name=state;}
        public void Sample(){
            if(clock.ElapsedMilliseconds<next)return;
            next=clock.ElapsedMilliseconds+50;
            long a=0,c=0;
            foreach(var p in Process.GetProcessesByName("rech-asr"))using(p){
                try{
                    // A concurrent decoder can exit before the CLR finishes enumerating its modules.
                    string file;
                    try {var module=p.MainModule;if(module==null)continue;file=module.FileName;}
                    catch(NullReferenceException){continue;}
                    if(!string.Equals(file,decoder,StringComparison.OrdinalIgnoreCase))continue;
                a+=p.WorkingSet64;c+=p.PrivateMemorySize64;}catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
            }
            ui.Refresh();ws.Add(ui.WorkingSet64+a);commit.Add(ui.PrivateMemorySize64+c);worker.Add(a);
        }
        public void Dispose(){
            if(ws.Count==0)return;ws.Sort();commit.Sort();worker.Sort();
            Console.WriteLine("{0}: n={1} medianWS={2:F1} maxWS={3:F1} medianPrivate={4:F1} maxWorkerWS={5:F1}",name,ws.Count,ws[ws.Count/2]/MB,ws.Last()/MB,commit[commit.Count/2]/MB,worker.Last()/MB);
        }
    }
    static void Pause(string name,int milliseconds){var sw=Stopwatch.StartNew();using(var phase=new Phase(name))while(sw.ElapsedMilliseconds<milliseconds){Application.DoEvents();phase.Sample();Thread.Sleep(6);}}
    [STAThread] static int Main(){
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        var root=Path.Combine(Path.GetTempPath(),"RechBench-"+Guid.NewGuid());
        try{
            var v=new Vault(root);var pcm=File.ReadAllBytes("src/test/sample.pcm");
            using(var s=new Strip()){
                s.AnchorHere();typeof(Strip).GetField("working",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).SetValue(s,new Rectangle(-8000,-8000,1600,1000));
                var t=new Take(v,"ru");s.Animate(t);int sent=0;long first=-1;var sw=Stopwatch.StartNew();
                using(var phase=new Phase("dictation"))while(sw.ElapsedMilliseconds<pcm.Length/32){
                    if(sw.ElapsedMilliseconds*32>=sent && sent<pcm.Length){var x=new byte[Math.Min(3200,pcm.Length-sent)];Array.Copy(pcm,sent,x,0,x.Length);sent+=x.Length;t.Feed(x);}
                    Application.DoEvents();phase.Sample();if(first<0&&t.Text.Length>0)first=sw.ElapsedMilliseconds;Thread.Sleep(1);
                }
                double fps=s.Frames/sw.Elapsed.TotalSeconds;sw.Restart();t.Stop(false);
                using(var phase=new Phase("flush"))while(!t.Done&&sw.ElapsedMilliseconds<30000){Application.DoEvents();phase.Sample();Thread.Sleep(4);}
                if(!t.Done||!t.Saved||t.FinalStatus!="done"||sent!=pcm.Length)throw new Exception("dictation");
                long end=sw.ElapsedMilliseconds;s.EndAnimation();s.Hide();
                Console.WriteLine("clip={0:F2}s firstPartial={1}ms flush={2}ms offscreenFPS={3:F1} vault={4} bytes",pcm.Length/32000.0,first,end,fps,Directory.GetFiles(root).Sum(f=>new FileInfo(f).Length));
                Pause("post",1500);
                sw.Restart();var r=new Retry(v,v.List()[0],"ru");using(var phase=new Phase("retry"))while(!r.Done&&sw.ElapsedMilliseconds<60000){Application.DoEvents();phase.Sample();Thread.Sleep(4);}
                if(r.Failed||!r.Done)throw new Exception("retry");Console.WriteLine("retry={0}ms",sw.ElapsedMilliseconds);
                using(var icon=new Icon("rech.ico"))using(var h=new History(v,icon)){
                    h.Reload(null);h.StartPosition=FormStartPosition.Manual;h.Location=new Point(-10000,-10000);h.ShowInTaskbar=false;h.Show();Pause("history",1500);h.Close();
                }
            }
            Pause("after",1500);return 0;
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}}
