// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer=System.Windows.Forms.Timer;
[assembly:System.Reflection.AssemblyProduct("Речь")]
[assembly:System.Reflection.AssemblyDescription("Локальная диктовка")]
[assembly:System.Reflection.AssemblyVersion("2.2.0.0")]
namespace Rech {
internal static class Program {
    [STAThread] static int Main(string[] args) {
        bool silent=Array.IndexOf(args,"--tray")!=-1;
        bool first;
        using(var mutex=new Mutex(true,@"Local\Rech-0AC97F7D",out first))
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Rech-0AC97F7D-Show")) {
            if(!first){if(!silent)show.Set();return 0;}
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            try {
                using(var app=new Desktop(show,!silent)) Application.Run(app);
            } catch(Exception e) {
                try {File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"last-error.txt"),DateTime.Now.ToString("s")+" "+e.GetType().Name+"\r\n"+e.StackTrace);}catch{}
                if(!silent)MessageBox.Show("Не удалось запустить диктовку. Проверьте доступ к локальному хранилищу и повторите запуск.","Речь",MessageBoxButtons.OK,MessageBoxIcon.Error);
                return 1;
            } finally {mutex.ReleaseMutex();}
        }
        return 0;
    }
}
internal sealed class Desktop : ApplicationContext {
    readonly Control pump=new Control();
    readonly Timer tick=new Timer{Interval=85}, prune=new Timer{Interval=15*60*1000};
    readonly NotifyIcon tray=new NotifyIcon();
    readonly ContextMenuStrip menu=new ContextMenuStrip();
    readonly Icon normal,active;
    readonly Strip strip;
    readonly Vault vault;
    readonly string root=AppDomain.CurrentDomain.BaseDirectory;
    readonly RegisteredWaitHandle showTask;
    readonly ToolStripMenuItem automatic,paused;
    History history;
    Hotkeys hooks;
    Retry retry;
    Take take;
    Target target;
    string lang="ru",recent;
    bool quitting,locked,hidden,noInsert;
    DateTime hideAt;
    long modifiersAt;
    bool Busy(){return take!=null || retry!=null;}
    public Desktop(EventWaitHandle show,bool visible) {
        var handle=pump.Handle;
        vault=new Vault(Path.Combine(root,"vault"));
        int size=SystemInformation.SmallIconSize.Width;normal=new Icon(Path.Combine(root,"rech.ico"),size,size);active=new Icon(Path.Combine(root,"live.ico"),size,size);
        strip=new Strip{Open=ShowHistory};
        string pref=Path.Combine(root,"language.txt");
        if(File.Exists(pref)){string s=File.ReadAllText(pref).Trim();if(s=="en"||s=="uk"||s=="auto")lang=s;}
        noInsert=File.Exists(Path.Combine(root,"no-insert"));
        hooks=BindKeys();
        tray.Text="Речь";tray.Icon=normal;
        tray.MouseClick+=delegate(object o,MouseEventArgs e){if(e.Button==MouseButtons.Left)ShowHistory();};
        var open=new ToolStripMenuItem("История",null,delegate{ShowHistory();});open.Font=new Font(menu.Font,FontStyle.Bold);menu.Items.Add(open);
        var voice=new ToolStripMenuItem("Язык распознавания");
        foreach(string value in new[]{"ru","en","uk","auto"}) {
            string code=value; var choice=new ToolStripMenuItem(Language(code));choice.Checked=lang==code;
            choice.Click+=delegate{
                try {File.WriteAllText(pref,code);lang=code;foreach(ToolStripMenuItem m in voice.DropDownItems)m.Checked=m==choice;}
                catch{Alert("Язык не сохранён",true);}
            };voice.DropDownItems.Add(choice);
        }
        menu.Items.Add(voice);
        automatic=new ToolStripMenuItem("Вставлять в исходное окно");automatic.Checked=!noInsert;
        automatic.Click+=delegate {
            try{var file=Path.Combine(root,"no-insert");if(noInsert)File.Delete(file);else File.WriteAllText(file,"1");noInsert=!noInsert;automatic.Checked=!noInsert;}
            catch{Alert("Не удалось сохранить настройку",true);}
        };menu.Items.Add(automatic);
        var captions=new ToolStripMenuItem("Показывать текст при диктовке");
        string hideText=Path.Combine(root,"no-captions");captions.Checked=strip.Captions=!File.Exists(hideText);
        captions.Click+=delegate{
            try{if(strip.Captions)File.WriteAllText(hideText,"1");else File.Delete(hideText);captions.Checked=strip.Captions=!strip.Captions;}
            catch{Alert("Настройка не сохранена",true);}
        };menu.Items.Add(captions);
        paused=new ToolStripMenuItem("Пауза");
        paused.Click+=delegate{paused.Checked=!paused.Checked;hooks.Paused=paused.Checked;tray.Text=hooks.Paused?"Речь  ·  на паузе":"Речь";};menu.Items.Add(paused);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Как пользоваться",null,delegate{try{Process.Start("notepad.exe","\""+Path.Combine(root,"Речь.txt")+"\"");}catch{}});
        menu.Items.Add("Выход",null,delegate{Shutdown();});
        menu.Opening+=delegate{automatic.Enabled=voice.Enabled=paused.Enabled=!Busy();};
        tray.ContextMenuStrip=menu;tray.Visible=true;
        tick.Tick+=delegate{Update();};prune.Tick+=delegate{Maintain();};prune.Start();
        showTask=ThreadPool.RegisterWaitForSingleObject(show,delegate{Post(ShowHistory);},null,-1,false);
        SystemEvents.SessionSwitch+=Session;SystemEvents.PowerModeChanged+=Power;SystemEvents.SessionEnding+=Ending;
        if(visible)Post(ShowHistory);
        else if(vault.HadErrors)Post(delegate{Alert("Часть истории повреждена  ·  проверьте записи",true);});
        else if(vault.List().Exists(x=>x.Status=="interrupted" && x.Time>DateTime.Now.AddDays(-1)))Post(delegate{Alert("В истории есть прерванная запись",true);});
    }
    void Post(Action a){try {pump.BeginInvoke(a);}catch(InvalidOperationException){}}
    Hotkeys BindKeys(){return new Hotkeys(delegate(int k){Post(delegate{Key(k);});});}
    static string Language(string code) {return code=="en"?"English":code=="uk"?"Українська":code=="auto"?"Авто · RU / EN / UK":"Русский";}
    void Maintain(){if(Busy())return;try{vault.Prune();if(history!=null)history.Reload(history.Id);}catch{Alert("Проверьте доступ к истории",true);}}
    void Session(object s,SessionSwitchEventArgs e) {
        if(e.Reason==SessionSwitchReason.SessionLock||e.Reason==SessionSwitchReason.ConsoleDisconnect||e.Reason==SessionSwitchReason.RemoteDisconnect)Post(delegate{Suspend(true);});
        if(e.Reason==SessionSwitchReason.SessionUnlock||e.Reason==SessionSwitchReason.ConsoleConnect||e.Reason==SessionSwitchReason.RemoteConnect)Post(delegate{Suspend(false);});
    }
    void Power(object s,PowerModeChangedEventArgs e){if(e.Mode!=PowerModes.StatusChange) Post(delegate{Suspend(e.Mode==PowerModes.Suspend);});}
    void Ending(object s,SessionEndingEventArgs e){Post(Shutdown);}
    void Suspend(bool value) {
        locked=value;
        if(value){if(history!=null)history.Close();strip.Hide();if(take!=null)Stop(true);}
        else{hooks.Dispose();hooks=BindKeys();hooks.Paused=paused.Checked;hooks.Active=Busy();Maintain();}
    }
    void ShowHistory(){
        if(locked||quitting)return;
        if(take!=null){Stop(true);hidden=true;return;}
        strip.Hide();
        if(history==null) {
            history=new History(vault,normal){OnRetry=RetryNow,Busy=Busy};
            history.FormClosed+=delegate{history=null;};
            history.Reload(recent);history.Show();
        }else if(history.WindowState==FormWindowState.Minimized)history.WindowState=FormWindowState.Normal;
        if(retry!=null)history.SetBusy(true,"Повторное распознавание…");
        else if(recent!=null)history.FocusId(recent);
        history.Activate();
    }
    void RetryNow(Entry r) {
        if(Busy())return;
        retry=new Retry(vault,r,lang);history.SetBusy(true,"Повторное распознавание…");
        hooks.Active=true;tick.Start();
    }
    void Key(int key) {
        if(quitting||locked)return;
        if(key==Hotkeys.TapFailed){Alert("Windows не разрешила переключить регистр",true);return;}
        if(key==Hotkeys.History){ShowHistory();return;}
        if(retry!=null){if(key==Hotkeys.Cancel)retry.Cancel();else if(key==Hotkeys.Press)Alert("Идёт расшифровка",false);return;}
        if(key==Hotkeys.Cancel){if(take!=null)Stop(true);return;}
        if(key==Hotkeys.Release){Stop(false);return;}
        if(key!=Hotkeys.Press || !hooks.Down || take!=null)return;
        hidden=false;modifiersAt=0;
        try {
            target=new Target(!noInsert);
            take=new Take(vault,lang);hooks.ChangedTarget=false;hooks.Active=true;
            tray.Icon=active;tray.Text="Речь  ·  запись";
            strip.AnchorHere();tick.Start();if(hooks.Down){
                var original=hooks;int stroke=original.Stroke;
                take.Start(delegate{return original.Down && original.Stroke==stroke;});
            }else Stop(true);
            if(history!=null)history.SetBusy(true,"Идёт запись…");
            Update();
        }catch {if(take!=null) {take.MicError=true;Stop(true);}else{if(target!=null)target.Dispose();target=null;Alert("Не удалось создать защищённый черновик",true);}}
    }
    void Stop(bool cancel) {if(take!=null)take.Stop(cancel);}
    void Alert(string msg,bool warning) {
        if(locked||quitting||take!=null)return;
        strip.Note(msg,warning);hideAt=DateTime.UtcNow.AddMilliseconds(warning?4800:2400);tick.Start();
    }
    void Update() {
        if(retry!=null && retry.Done) {
            var r=retry;retry=null;hooks.Active=false;
            recent=r.ResultId;
            string info=r.Cancelled?"Остановлено  ·  оригинал сохранён":r.Failed?"Не удалось распознать  ·  оригинал сохранён":"Готово  ·  текст сохранён";
            if(history!=null){history.SetBusy(false,"");history.FocusId(recent);history.Tell(info,r.Failed);}else Alert(info,r.Failed);
        }
        if(take==null){if(DateTime.UtcNow>=hideAt){strip.Hide();if(retry==null)tick.Stop();}return;}
        if(!take.Stopping&&!hooks.Down)Stop(false);
        if(!take.Stopping && (take.MicError||take.DiskError||take.Clock.Elapsed.TotalMinutes>=30)) Stop(true);
        target.Check(strip.OverButton());
        if(!take.Done){if(!locked)strip.Animate(take);return;}
        // Wait briefly for a modifier that is still physically held on release; never wait across a focus loss.
        if(target.Safe && !hooks.ChangedTarget && !take.Cancelled && take.FinalStatus=="done" && !locked && !quitting && Hotkeys.Modified()){
            if(modifiersAt==0)modifiersAt=Stopwatch.GetTimestamp();
            if(Stopwatch.GetTimestamp()-modifiersAt<Stopwatch.Frequency*6/10)return;
        }
        if(!hooks.ChangedTarget && !take.Cancelled && take.FinalStatus=="done" && !locked && !quitting && !take.DiskError && !target.Ready())return;
        strip.EndAnimation();Take t=take;take=null;hooks.Active=false;recent=t.Id;
        tray.Icon=normal;tray.Text="Речь";
        bool inserted=false;
        if(!hooks.ChangedTarget && !t.Cancelled && t.FinalStatus=="done" && !locked && !quitting && !t.DiskError) inserted=target.Type(t.Text);
        string why=hooks.ChangedTarget?"Клавиша навигации":target.Problem??"Не удалось вставить";target.Dispose();target=null;
        if(history!=null){history.SetBusy(false,"");history.FocusId(recent);}
        if(quitting){ExitThread();return;}
        if(locked){strip.Hide();return;}
        if(hidden){hidden=false;ShowHistory();return;}
        if(t.DiskError||!t.Saved)Alert("Сбой сохранения  ·  проверьте историю",true);
        else if(t.MicError)Alert(t.AudioSaved?"Микрофон отключён  ·  черновик сохранён":"Проверьте микрофон и доступ Windows",true);
        else if(t.SpeechError)Alert(!t.AudioSaved?"Нет звука":t.Short?"Короткая запись  ·  открыть":t.Quiet?"Очень тихо  ·  открыть":t.Text.Length!=0?"Остался черновик  ·  открыть":"Нет текста  ·  открыть запись",true);
        else if(t.Cancelled)Alert("Черновик сохранён без вставки",false);
        else if(!inserted)Alert(noInsert?"Сохранено в истории":why+"  ·  открыть текст",false);
        else{strip.Hide();tick.Stop();}
    }
    void Shutdown() {
        quitting=true;if(history!=null)history.Close();if(retry!=null)retry.Cancel();
        if(take!=null)Stop(true);else ExitThread();
    }
    protected override void Dispose(bool disposing) {
        if(disposing){
            SystemEvents.SessionSwitch-=Session;SystemEvents.PowerModeChanged-=Power;SystemEvents.SessionEnding-=Ending;
            showTask.Unregister(null);prune.Dispose();tick.Dispose();hooks.Dispose();tray.Visible=false;tray.Dispose();menu.Dispose();
            if(take!=null){Stop(true);SpinWait.SpinUntil(delegate{return take.Done;},1200);}
            if(retry!=null)retry.Cancel();if(history!=null)history.Dispose();if(target!=null)target.Dispose();strip.Dispose();pump.Dispose();active.Dispose();normal.Dispose();
        }base.Dispose(disposing);
    }
}
}
