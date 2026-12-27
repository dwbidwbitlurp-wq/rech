// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer=System.Windows.Forms.Timer;
[assembly:System.Reflection.AssemblyProduct("Речь / Rech")]
[assembly:System.Reflection.AssemblyDescription("Локальная диктовка / Local dictation")]
[assembly:System.Reflection.AssemblyVersion("2.3.1.0")]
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
                Ui.Load(AppDomain.CurrentDomain.BaseDirectory);
                using(var app=new Desktop(show,!silent)) Application.Run(app);
            } catch(Exception e) {
                try {File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"last-error.txt"),DateTime.Now.ToString("s")+" "+e.GetType().Name+"\r\n"+e.StackTrace);}catch{}
                if(!silent)MessageBox.Show(Ui.StartupError,Ui.App,MessageBoxButtons.OK,MessageBoxIcon.Error);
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
    readonly Preferences prefs;
    readonly ToolStripMenuItem paused;
    readonly Action translate;
    Settings settings;
    History history;
    Hotkeys hooks;
    Retry retry;
    Take take;
    Target target;
    string recent;
    bool quitting,locked,hidden;
    DateTime hideAt;
    long modifiersAt;
    bool Busy(){return take!=null || retry!=null;}
    public Desktop(EventWaitHandle show,bool visible) {
        var handle=pump.Handle;
        vault=new Vault(Path.Combine(root,"vault"));
        int size=SystemInformation.SmallIconSize.Width;normal=new Icon(Path.Combine(root,"rech.ico"),size,size);active=new Icon(Path.Combine(root,"live.ico"),size,size);
        prefs=new Preferences(root);Theme.Light=prefs.Light;
        strip=new Strip{Open=ShowHistory,Captions=prefs.Captions};
        hooks=BindKeys();
        tray.Icon=normal;
        tray.MouseClick+=delegate(object o,MouseEventArgs e){if(e.Button==MouseButtons.Left)ShowHistory();};
        menu.Renderer=new MenuRenderer();
        var open=new ToolStripMenuItem("",null,delegate{ShowHistory();});open.Font=new Font(menu.Font,FontStyle.Bold);menu.Items.Add(open);
        var configure=menu.Items.Add("",null,delegate{ShowSettings();});
        menu.Items.Add(new ToolStripSeparator());
        var quick=new[]{Quick(Option.Speech),Quick(Option.Display),Quick(Option.Insert),Quick(Option.Captions)};
        paused=new ToolStripMenuItem();
        paused.Click+=delegate{
            if(!CanConfigure())return;
            paused.Checked=!paused.Checked;hooks.Paused=paused.Checked;tray.Text=hooks.Paused?Ui.Paused:Ui.App;
        };menu.Items.Add(paused);
        menu.Items.Add(new ToolStripSeparator());
        var help=menu.Items.Add("",null,delegate{OpenHelp();});
        var exit=menu.Items.Add("",null,delegate{Shutdown();});
        translate=delegate{
            tray.Text=paused.Checked?Ui.Paused:Ui.App;strip.Text=Ui.App;
            open.Text=Ui.HistoryTitle;configure.Text=Ui.SettingsTitle;paused.Text=Ui.Pause;
            help.Text=Ui.Help;exit.Text=Ui.Exit;
            foreach(var item in quick){
                var option=(Option)item.Tag;item.Text=Preferences.Label(option);
                var choices=Preferences.Choices(option);int selected=prefs.Selected(option);
                if(choices==null)item.Checked=selected==1;
                else for(int i=0;i<choices.Length;i++){
                    var choice=(ToolStripMenuItem)item.DropDownItems[i];
                    choice.Text=choices[i];choice.Checked=i==selected;
                }
            }
        };
        translate();
        menu.Opening+=delegate{
            bool enabled=CanConfigure();configure.Enabled=paused.Enabled=enabled;
            foreach(var item in quick)item.Enabled=enabled;
        };
        tray.ContextMenuStrip=menu;tray.Visible=true;
        tick.Tick+=delegate{Update();};prune.Tick+=delegate{Maintain();};prune.Start();
        showTask=ThreadPool.RegisterWaitForSingleObject(show,delegate{Post(ShowHistory);},null,-1,false);
        SystemEvents.SessionSwitch+=Session;SystemEvents.PowerModeChanged+=Power;SystemEvents.SessionEnding+=Ending;
        if(visible)Post(ShowHistory);
        else if(vault.HadErrors)Post(delegate{Alert(Ui.Damaged,true);});
        else if(vault.List().Exists(x=>x.Status=="interrupted" && x.Time>DateTime.Now.AddDays(-1)))Post(delegate{Alert(Ui.InterruptedEntry,true);});
    }
    ToolStripMenuItem Quick(Option option){
        var item=new ToolStripMenuItem{Tag=option};menu.Items.Add(item);
        var choices=Preferences.Choices(option);
        if(choices==null)item.Click+=delegate{Change(option,1-prefs.Selected(option));};
        else {
            item.DropDown.Renderer=menu.Renderer;
            for(int i=0;i<choices.Length;i++){
                int index=i;
                item.DropDownItems.Add("",null,delegate{Change(option,index);});
            }
        }
        return item;
    }
    bool CanConfigure(){return !locked && !quitting && !Busy() && !hooks.Down && (history==null || !history.Confirming);}
    void ShowSettings(){
        // Unlike opening history, never cancel a take or move its insertion target.
        if(!CanConfigure())return;
        prefs.RefreshLogin(Login.Read);
        if(settings==null){
            settings=new Settings(normal,prefs,Change);
            settings.FormClosed+=delegate{settings=null;};
            settings.Show();
        }else settings.Sync();
        if(settings.WindowState==FormWindowState.Minimized)settings.WindowState=FormWindowState.Normal;
        settings.Activate();
    }
    void Change(Option option,int index){
        if(!CanConfigure() || index==prefs.Selected(option))return;
        try{prefs.Save(option,index);}
        catch{
            string error=option==Option.Display || option==Option.Speech?Ui.LanguageError:Ui.SettingError;
            if(option==Option.Startup){error=Ui.LoginError;if(settings!=null)settings.Sync();}
            if(settings!=null)settings.Warn(error);
            if(settings==null || !settings.ContainsFocus)Alert(error,true);
            return;
        }
        switch(option){
            case Option.Shortcut:hooks.Shortcut=prefs.Shortcut;break;
            case Option.Captions:strip.Captions=prefs.Captions;break;
            case Option.Display:
                strip.Hide();if(history!=null)history.Translate();break;
            case Option.Appearance:
                Theme.Light=prefs.Light;strip.ApplyTheme();if(history!=null)history.ApplyTheme();break;
        }
        translate();
        if(settings!=null)settings.Sync();
    }
    void SettingsBusy(bool value){if(settings!=null)settings.SetBusy(value);}
    void OpenHelp(){
        try{
            string path=Path.Combine(root,Ui.Russian?"Речь.txt":"Rech.txt");
            if(!File.Exists(path))path=Path.Combine(root,"Речь.txt");
            if(!File.Exists(path))throw new FileNotFoundException();
            Process.Start(Path.Combine(Environment.SystemDirectory,"notepad.exe"),"\""+path+"\"");
        }catch{Alert(Ui.HelpError,true);}
    }
    void Post(Action a){try {pump.BeginInvoke(a);}catch(InvalidOperationException){}}
    Hotkeys BindKeys(){return new Hotkeys(delegate(int k){Post(delegate{Key(k);});}){Shortcut=prefs.Shortcut};}
    void Maintain(){if(Busy())return;try{vault.Prune();if(history!=null)history.Reload(history.Id);}catch{Alert(Ui.HistoryError,true);}}
    void Session(object s,SessionSwitchEventArgs e) {
        if(e.Reason==SessionSwitchReason.SessionLock||e.Reason==SessionSwitchReason.ConsoleDisconnect||e.Reason==SessionSwitchReason.RemoteDisconnect)Post(delegate{Suspend(true);});
        if(e.Reason==SessionSwitchReason.SessionUnlock||e.Reason==SessionSwitchReason.ConsoleConnect||e.Reason==SessionSwitchReason.RemoteConnect)Post(delegate{Suspend(false);});
    }
    void Power(object s,PowerModeChangedEventArgs e){if(e.Mode!=PowerModes.StatusChange) Post(delegate{Suspend(e.Mode==PowerModes.Suspend);});}
    void Ending(object s,SessionEndingEventArgs e){Post(Shutdown);}
    void Suspend(bool value) {
        locked=value;
        if(value){if(settings!=null)settings.Close();if(history!=null)history.Close();strip.Hide();if(take!=null)Stop(true);}
        else{hooks.Dispose();hooks=BindKeys();hooks.Paused=paused.Checked;hooks.Active=Busy();Maintain();}
    }
    void ShowHistory(){
        if(locked||quitting)return;
        if(take!=null){Stop(true);hidden=true;return;}
        strip.Hide();
        if(history==null) {
            history=new History(vault,normal){OnRetry=RetryNow,Busy=Busy,OnSettings=ShowSettings};
            history.FormClosed+=delegate{history=null;};
            history.Reload(recent);history.Show();
        }else if(history.WindowState==FormWindowState.Minimized)history.WindowState=FormWindowState.Normal;
        if(retry!=null)history.SetBusy(true,Ui.Retrying);
        else if(recent!=null)history.FocusId(recent);
        history.Activate();
    }
    void RetryNow(Entry r) {
        if(Busy())return;
        retry=new Retry(vault,r,prefs.Language);SettingsBusy(true);history.SetBusy(true,Ui.Retrying);
        hooks.Active=true;tick.Start();
    }
    void Key(int key) {
        if(quitting||locked)return;
        if(key==Hotkeys.TapFailed){Alert(Ui.CapsError,true);return;}
        if(key==Hotkeys.History){ShowHistory();return;}
        if(retry!=null){if(key==Hotkeys.Cancel)retry.Cancel();else if(key==Hotkeys.Press)Alert(Ui.Transcribing,false);return;}
        if(key==Hotkeys.Cancel){if(take!=null)Stop(true);return;}
        if(key==Hotkeys.Release){Stop(false);return;}
        if(key!=Hotkeys.Press || !hooks.Down || take!=null)return;
        hidden=false;modifiersAt=0;
        try {
            target=new Target(prefs.Insert);
            take=new Take(vault,prefs.Language);hooks.ChangedTarget=false;hooks.Active=true;
            tray.Icon=active;tray.Text=Ui.TrayRecording;
            strip.AnchorHere();tick.Start();if(hooks.Down){
                var original=hooks;int stroke=original.Stroke;
                take.Start(delegate{return original.Down && original.Stroke==stroke;});
            }else Stop(true);
            SettingsBusy(true);
            if(history!=null)history.SetBusy(true,Ui.RecordingNow);
            Update();
        }catch {if(take!=null) {take.MicError=true;Stop(true);}else{if(target!=null)target.Dispose();target=null;Alert(Ui.DraftError,true);}}
    }
    void Stop(bool cancel) {if(take!=null)take.Stop(cancel);}
    void Alert(string msg,bool warning) {
        if(locked||quitting||take!=null)return;
        strip.Note(msg,warning);hideAt=DateTime.UtcNow.AddMilliseconds(warning?4800:2400);tick.Start();
    }
    void Update() {
        if(retry!=null && retry.Done) {
            var r=retry;retry=null;hooks.Active=false;SettingsBusy(false);
            recent=r.ResultId;
            string info=r.Cancelled?Ui.Stopped:r.Failed?Ui.RetryFailed:Ui.Done;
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
        tray.Icon=normal;tray.Text=Ui.App;
        bool inserted=false;
        if(!hooks.ChangedTarget && !t.Cancelled && t.FinalStatus=="done" && !locked && !quitting && !t.DiskError) inserted=target.Type(t.Text);
        string why=hooks.ChangedTarget?Ui.Navigation:target.Problem??Ui.InsertError;target.Dispose();target=null;
        SettingsBusy(false);
        if(history!=null){history.SetBusy(false,"");history.FocusId(recent);}
        if(quitting){ExitThread();return;}
        if(locked){strip.Hide();return;}
        if(hidden){hidden=false;ShowHistory();return;}
        if(t.DiskError||!t.Saved)Alert(Ui.SaveError,true);
        else if(t.MicError)Alert(t.AudioSaved?Ui.MicOff:Ui.CheckMic,true);
        else if(t.SpeechError)Alert(!t.AudioSaved?Ui.Silent:t.Short?Ui.Short:t.Quiet?Ui.Quiet:t.Text.Length!=0?Ui.OpenDraft:Ui.NoText,true);
        else if(t.Cancelled)Alert(Ui.DraftSaved,false);
        else if(!inserted)Alert(!prefs.Insert?Ui.Saved:why+Ui.OpenText,false);
        else{strip.Hide();tick.Stop();}
    }
    void Shutdown() {
        quitting=true;if(settings!=null)settings.Close();if(history!=null)history.Close();if(retry!=null)retry.Cancel();
        if(take!=null)Stop(true);else ExitThread();
    }
    protected override void Dispose(bool disposing) {
        if(disposing){
            SystemEvents.SessionSwitch-=Session;SystemEvents.PowerModeChanged-=Power;SystemEvents.SessionEnding-=Ending;
            showTask.Unregister(null);prune.Dispose();tick.Dispose();hooks.Dispose();tray.Visible=false;tray.Dispose();menu.Dispose();
            if(take!=null){Stop(true);SpinWait.SpinUntil(delegate{return take.Done;},1200);}
            if(retry!=null)retry.Cancel();if(settings!=null)settings.Dispose();if(history!=null)history.Dispose();if(target!=null)target.Dispose();strip.Dispose();pump.Dispose();active.Dispose();normal.Dispose();
        }base.Dispose(disposing);
    }
}
}
