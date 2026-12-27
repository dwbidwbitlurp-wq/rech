// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace Rech {
// No Desktop, hooks, microphone, decoder, clipboard or history storage.
internal static class Localization {
    static void Check(bool ok,string label){
        if(!ok)throw new Exception("FAIL: "+label);
        Console.WriteLine("OK: "+label);
    }
    static void Run(string root){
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
            form.SetBusy(true);form.SetBusy(false);form.Sync();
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
