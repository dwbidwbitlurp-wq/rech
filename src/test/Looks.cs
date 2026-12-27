using System;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
namespace Rech {
static class Looks {
    static string test=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"src","test");
    static void Shot(Form h,string name){Application.DoEvents();using(var b=new Bitmap(h.Width,h.Height)){h.DrawToBitmap(b,new Rectangle(0,0,b.Width,b.Height));b.Save(Path.Combine(test,name+".png"));}}
    [STAThread] public static int Main(){
        string dir=Path.Combine(Path.GetTempPath(),"Test-"+Guid.NewGuid().ToString("N"));
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{
            Directory.CreateDirectory(dir);
            foreach(string code in new[]{"ru","en"}){
            Ui.Save(dir,code);
            string langDir=Path.Combine(dir,code);Directory.CreateDirectory(langDir);
            var vault=new Vault(langDir);
            Theme.Light=false;
            string[] phrases={"Отправь, пожалуйста, ссылку на встречу.","Проверить, как работает диктовка без интернета, и добавить поиск по черновикам.","Запиши идею: короткая прогулка после обеда.","Давай встретимся завтра в пять у входа в парк. Я захвачу кофе."};
            if(!Ui.Russian)phrases=new[]{"Please send me the meeting link.","Test offline dictation and add a search bar for drafts.","A quick walk after lunch sounds good.","Let's meet by the park entrance at five tomorrow. I'll bring the coffee."};
            string id=null;
            for(int i=0;i<4;i++){id=vault.Begin();for(int k=0;k<6+i;k++)vault.Append(id,new byte[16000]);vault.Finish(id,phrases[i],i==2?"cancelled":"done");}
            using(var h=new History(vault,new Icon("rech.ico"))){h.Reload(null);h.StartPosition=FormStartPosition.Manual;h.Location=new Point(-20000,-20000);h.ShowInTaskbar=false;
                h.Show();Shot(h,"history-"+code);h.OpenResult(id);Shot(h,"detail-"+code);h.Close();}
            using(var icon=new Icon("rech.ico")){
                var prefs=new Preferences(langDir);
                prefs.Save(Option.Speech,3);
                prefs.RefreshLogin(delegate{return true;});
                using(var form=new Settings(icon,prefs,delegate{})){
                    form.ShowInTaskbar=false;form.Location=new Point(-20000,-20000);form.Show();
                    Shot(form,"settings-dark-"+code);
                    prefs.Save(Option.Appearance,1);Theme.Light=true;form.Sync();
                    Shot(form,"settings-light-"+code);form.Close();
                }
                Theme.Light=false;
            }
            using(var s=new Strip()){
                using(var wave=s.Render("","","",false,false,4300))
                using(var check=s.Render("",Ui.Checking,"",true,false,0))
                using(var caption=s.Render(new string('щ',96)+" ✨ שלום ✓","","",false,false,3600))
                using(var notice=s.RenderNote(Ui.Retrying,false)){
                    if(check.Height!=wave.Height||caption.Height!=wave.Height||notice.Height!=wave.Height)
                        throw new Exception("HUD height changed");
                    check.Save(Path.Combine(test,"checking-"+code+".png"));
                    Console.WriteLine("OK: "+code+" HUD height with margins = "+wave.Height+" across 4 states");
                }
                int[] peaks={300,400,1300,400,6500,1860,500,1300,6000,1900,10500,1150,400,4500,1600,1300,9000,500,700,400};
                foreach(var p in peaks){s.Render("","","00:00",false,false,p).Dispose();System.Threading.Thread.Sleep(15);}
                using(var b=s.Render("","","00:05",false,false,4400))b.Save(Path.Combine(test,"compact.png"));
                using(var b=s.Render(Ui.Russian?"Давай встретимся завтра в пять.":"Let’s meet tomorrow at five.","","00:05",false,false,5200))b.Save(Path.Combine(test,"strip-"+code+".png"));
                using(var b=s.Render(string.Join(" ",phrases),"","00:05",false,false,5200))b.Save(Path.Combine(test,"long.png"));
                var f=typeof(Strip).GetField("working",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);s.AnchorHere();f.SetValue(s,new Rectangle(-8000,-8000,1600,1000));
                s.Note("Очень тихо  ·  открыть",true);s.Hide();
            }
            }
        }finally{Directory.Delete(dir,true);}return 0;
    }
}
}
