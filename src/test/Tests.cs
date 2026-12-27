using System;
using System.IO;
using System.Diagnostics;
using System.Windows.Forms;
using System.Drawing;
using System.Threading;
using System.Linq;
using System.Text;
namespace Rech {
internal static class Tests {
    static void Check(bool condition,string s){if(!condition)throw new Exception("FAIL: "+s);Console.WriteLine("OK: "+s);}
    static void Feed(Take t,byte[] pcm){for(int i=0;i<pcm.Length;i+=3200){var b=new byte[Math.Min(3200,pcm.Length-i)];Buffer.BlockCopy(pcm,i,b,0,b.Length);t.Feed(b);}}
    static string root=AppDomain.CurrentDomain.BaseDirectory;
    static string test=Path.Combine(root,"src","test");
    [STAThread] public static int Main(string[] args){
        string dir=Path.Combine(Path.GetTempPath(),"RechCheck-"+Guid.NewGuid().ToString("N"));
        try {
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Console.OutputEncoding=Encoding.UTF8;
            if(args.Length>0) {
                var child=new Vault(args[0]);var interrupted=new Take(child,"ru");Feed(interrupted,File.ReadAllBytes(Path.Combine(test,"sample.pcm")));
                SpinWait.SpinUntil(delegate {var rec=child.List()[0];return rec.Text.Length>10 && rec.Seconds>=11.5;},8000);
                Process.GetCurrentProcess().Kill();return 5;
            }
            var pcm=File.ReadAllBytes(Path.Combine(test,"sample.pcm"));
            Console.WriteLine("Default mic PCM16 format available (query only): "+Mic.Available());
            using(var child=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"\""+dir+"\""){UseShellExecute=false})) {Check(child.WaitForExit(15000),"abrupt shutdown");}
            var vault=new Vault(dir);var entry=vault.List()[0];
            Console.WriteLine("Recovered after kill: "+entry.Status+" "+entry.Text+" "+entry.Seconds);
            Check(entry.Status=="interrupted" && entry.Seconds>=11.5 && entry.Text.Length>5,"encrypted checkpoints survive abrupt shutdown");
            vault.Finish(entry.Id,"Тест старого черновика","interrupted"); entry=vault.List()[0];var retry=new Retry(vault,entry,"ru");Check(SpinWait.SpinUntil(delegate{return retry.Done;},35000)&&!retry.Failed,"recover audio via batch decoder");
            string full=vault.List()[0].Text;Console.WriteLine(full);
            Check(full.Contains("диктовки") && full.Contains("интернета") && vault.List()[1].Text==entry.Text,"new transcript + unchanged original");
            Take cancel=new Take(vault,"ru");Feed(cancel,pcm);cancel.Stop(true);
            Check(SpinWait.SpinUntil(delegate{return cancel.Done;},25000)&&cancel.Saved&&cancel.FinalStatus=="cancelled" && cancel.Text.Contains("Привет"),"cancelled voice + live text");
            Check(vault.Audio(cancel.Id).SelectMany(x=>x).SequenceEqual(pcm),"sample-perfect voice journal after cancel");
            Take bad=new Take(vault,"ru");Feed(bad,pcm);bad.SpeechError=true;bad.Stop(false);
            Check(SpinWait.SpinUntil(delegate{return bad.Done;},12000)&&bad.Saved&&bad.FinalStatus=="done"&&bad.Text.Contains("проверка")&&vault.Audio(bad.Id).SelectMany(x=>x).SequenceEqual(pcm),"decoder failure: second pass recovers text and keeps audio");
            foreach(var file in Directory.GetFiles(dir)) if(Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("Привет"))throw new Exception("plaintext");
            foreach(int ms in new[]{260}){
                int len=530;var word=pcm.Skip(32*ms).Take(32*len).ToArray();var shortTake=new Take(vault,"ru");Feed(shortTake,word);shortTake.Stop(false);
                Check(SpinWait.SpinUntil(delegate{return shortTake.Done;},12000)&&shortTake.FinalStatus=="done"&&shortTake.Text.Contains("Привет"),"short word without leading silence: "+shortTake.Text);
                Check(vault.Audio(shortTake.Id).SelectMany(x=>x).SequenceEqual(word),"decoder padding absent from archive");
            }
            var quiet=new Take(vault,"ru");Feed(quiet,new byte[64000]);quiet.Stop(false);Check(SpinWait.SpinUntil(delegate{return quiet.Done;},12000)&&quiet.FinalStatus=="failed"&&quiet.Text=="","silence produces no text");
            using(var s=new Strip())using(var bmp=s.Render(full,"","00:12",false,false,7400)) {bmp.Save(Path.Combine(test,"test-strip.png"));}
            using(var icon=new Icon(Path.Combine(root,"rech.ico")))using(var h=new History(vault,icon)) {
                h.Reload(cancel.Id);h.StartPosition=FormStartPosition.Manual;h.Location=new Point(-20000,-20000);h.ShowInTaskbar=false;
                h.Show();Application.DoEvents();using(var b=new Bitmap(h.Width,h.Height)){h.DrawToBitmap(b,new Rectangle(0,0,b.Width,b.Height));b.Save(Path.Combine(test,"test-history.png"));}
                h.Close();
            }
            Console.WriteLine("OK: UI render");
            string extra=vault.Begin();vault.Save(extra,"Проверка","recording");vault.Finish(extra,"Последняя версия","done");
            File.WriteAllBytes(Path.Combine(dir,extra+".rv1"),new byte[]{0});
            var recovered=new Vault(dir);
            Check(recovered.HadErrors && recovered.List().Find(x=>x.Id==extra).Text=="Проверка","fallback to last good snapshot");
            recovered.Delete(extra);Check(SpinWait.SpinUntil(()=>!Directory.EnumerateFiles(dir,extra+".*").Any(),1800),"delete encrypted backups");
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
        finally {if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }
}
}
