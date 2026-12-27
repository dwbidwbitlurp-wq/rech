// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Threading;

namespace Rech {
// No Desktop, hooks, microphone, decoder, clipboard or history storage.
internal static class Localization {
    static void Check(bool ok,string label){
        if(!ok)throw new Exception("FAIL: "+label);
        Console.WriteLine("OK: "+label);
    }
    internal sealed class TestTask { public bool Enabled {get;set;} }
    static void TestLogin(string root){
        // Only ordinary files in our temporary directory, never the real login folder.
        var path=Path.Combine(root,"Речь.lnk");
        var exe=Path.Combine(root,"Rech.exe");
        File.WriteAllText(exe,"");
        var t=new TestTask();
        var state=new Login.State{Exe=exe,Free=path};
        state.Tasks.Add(t);
        Login.Apply(state,true);
        Check(t.Enabled && !File.Exists(path),"existing task preferred over a new link");
        state.Enabled=true;
        Login.Apply(state,false);
        Check(!t.Enabled,"turn off existing task");
        state=new Login.State{Exe=exe,Free=path,Blocked=true};
        try{Login.Apply(state,true);throw new Exception("blocked startup changed");}
        catch(UnauthorizedAccessException){}
        state.Blocked=false;
        Login.Apply(state,true);
        Check(File.Exists(path),"create test shortcut outside startup");
        state.Links.Add(path);state.Enabled=true;
        state.Exe=Path.Combine(root,"Other.exe");
        try{Login.Apply(state,false);throw new Exception("foreign link removed");}
        catch(IOException){}
        Check(File.Exists(path),"other target untouched");
        state.Exe=exe;
        Login.Apply(state,false);
        Check(!File.Exists(path),"remove own test shortcut");
        File.Delete(exe);
    }
    static void Run(string root){
        TestLogin(root);
        foreach(string tag in new[]{"ru","uk-UA","be-BY","kk-KZ","ky-KG","uz-Latn-UZ","hy-AM","az-Cyrl-AZ","tg-Cyrl-TJ","tk-TM"})
            Check(Ui.UsesRussian(tag),tag+" -> ru");
        foreach(string tag in new[]{"en-RU","en","de-DE","ka-GE","zh-Hant",""})
            Check(!Ui.UsesRussian(tag),tag+" -> en");

        string speech=Path.Combine(root,"language.txt"),ui=Path.Combine(root,"ui-language.txt");
        File.WriteAllText(speech,"uk");
        Thread.CurrentThread.CurrentUICulture=CultureInfo.GetCultureInfo("en-US");
        Ui.Load(root);
        Check(!Ui.Russian && Ui.Preference==null && !File.Exists(ui),"system default ignores recognition");
        Ui.Save(root,"ru");Ui.Load(root);
        Check(Ui.Russian && Ui.Preference=="ru" && Ui.When(DateTime.Today)=="Сегодня, 00:00","persist Russian and localize dates");
        var labels=new Dictionary<string,string>();
        foreach(var p in typeof(Ui).GetProperties())if(p.PropertyType==typeof(string) && p.Name!="Preference")
            labels.Add(p.Name,(string)p.GetValue(null,null));
        Thread.CurrentThread.CurrentUICulture=CultureInfo.GetCultureInfo("uk-UA");
        Ui.Save(root,"en");Ui.Load(root);
        Check(!Ui.Russian && Ui.Preference=="en" && Ui.When(DateTime.Today.AddDays(-1))=="Yesterday, 00:00","persist English and localize dates");
        Check(Ui.AudioUntil(new DateTime(2020,1,6,14,30,0))=="Audio available until Jan 6, 14:30","English audio expiration");
        foreach(var pair in labels){
            string en=(string)typeof(Ui).GetProperty(pair.Key).GetValue(null,null);
            if(String.IsNullOrWhiteSpace(pair.Value)||String.IsNullOrWhiteSpace(en)||pair.Value==en)
                throw new Exception("Missing translation: "+pair.Key);
        }
        Check(labels.Count>0,labels.Count+" translated labels");
        bool failed=false;
        using(File.Open(ui,FileMode.Open,FileAccess.Read,FileShare.None)){
            try{Ui.Save(root,"ru");}catch(IOException){failed=true;}catch(UnauthorizedAccessException){failed=true;}
        }
        Check(failed && !Ui.Russian && File.ReadAllText(ui)=="en" && Directory.GetFiles(root).Length==2,"failed write preserves selection");
        // The form stays hidden; Translate must not reload history or create a vault.
        using(var form=new History(null,null)){
            var copy=form.Controls.OfType<Flat>().Single(b=>b.Text=="Copy");
            Check(copy.AccessibleName=="Copy text" && Ui.SpeechLanguage("uk")=="Ukrainian","English history and language names");
            Ui.Save(root,null);
            form.Translate();
            Check(copy.Text=="Копировать" && copy.AccessibleName=="Скопировать текст" && form.Text==Ui.HistoryWindow && Ui.SpeechLanguage("uk")=="Украинский","refresh existing history controls");
        }
        Check(!File.Exists(ui) && Ui.Russian && Ui.Preference==null,"return to Windows display language");
        foreach(string invalid in new[]{"auto","uk","",new string('x',100)}){
            File.WriteAllText(ui,invalid);Ui.Load(root);
            Check(Ui.Preference==null && Ui.Russian,"malformed preference falls back to Windows");
        }
        foreach(string code in new[]{"ru","en"}){
            Ui.Save(root,code);
            using(var strip=new Strip())
            using(var idle=strip.Render("","","",false,false,0))
            using(var alert=strip.Render("",Ui.SavingAudio,"",true,false,0))
                Check(strip.Text==Ui.App && alert.Width>idle.Width,code+" overlay rendered in memory");
        }
        Check(File.ReadAllText(speech)=="uk","recognition unchanged");
        var prefs=new Preferences(root);
        Check(!prefs.Light && prefs.Shortcut==0,"dark and hold Caps Lock by default");
        foreach(int key in new[]{1,2,3,4,0}){
            prefs.Save(Option.Shortcut,key);prefs.Save(Option.Appearance,key%2);
            var next=new Preferences(root);
            Check(next.Shortcut==key && next.Light==(key%2==1) && next.Language=="uk","saved shortcut/theme "+key);
        }
        using(var form=new Settings(null,prefs,delegate{})){
            prefs.RefreshLogin(delegate{return true;});form.Sync();
            var startup=form.Controls.OfType<CheckBox>().Single(c=>c.Text==Ui.LoginLabel);
            Check(startup.Checked && startup.Enabled,"start at login registered");
            prefs.RefreshLogin(delegate{return false;});form.Sync();
            Check(!startup.Checked && startup.Enabled,"start at login disabled");
            prefs.RefreshLogin(delegate{throw new UnauthorizedAccessException();});form.Sync();
            form.SetBusy(true);form.SetBusy(false);
            Check(!startup.Enabled && startup.Text==Ui.LoginUnknown,"no false registration on denial");
            using(var image=new System.Drawing.Bitmap(form.Width,form.Height))
                form.DrawToBitmap(image,new System.Drawing.Rectangle(0,0,form.Width,form.Height));
        }
    }
    [STAThread] static int Main(){
        string dir=Path.Combine(Path.GetTempPath(),"RechUi-"+Guid.NewGuid().ToString("N"));
        try{Directory.CreateDirectory(dir);Run(dir);return 0;}
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
        finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }
}
}
