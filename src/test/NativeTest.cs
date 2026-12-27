using System;using System.Windows.Forms;using System.Text;using System.Runtime.InteropServices;
namespace Rech {
class NativeTest {
 [DllImport("user32",CharSet=CharSet.Unicode)]static extern IntPtr CreateWindowEx(int ex,string c,string t,uint s,int x,int y,int w,int h,IntPtr parent,IntPtr menu,IntPtr inst,IntPtr param);
 [DllImport("user32")]static extern bool DestroyWindow(IntPtr h);
 [DllImport("user32",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
 [DllImport("user32",CharSet=CharSet.Unicode)]static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
 [STAThread]static int Main(){
  foreach(uint style in new uint[]{0,32,2048}){
    var z=IntPtr.Zero;var h=CreateWindowEx(0,"Edit","АБ",0x80000000u|style,0,0,200,30,z,z,z,z);
    if(h==z)throw new Exception("test control");
    SendMessage(h,0xb1,(IntPtr)1,(IntPtr)1);
    bool ok=Target.NativeWrite(h," вставка ");var s=new StringBuilder(32);GetWindowText(h,s,32);DestroyWindow(h);
    if((style==0)!=ok || s.ToString()!=(style==0?"А вставка Б":"АБ"))throw new Exception("unexpected result "+style);
    Console.WriteLine("OK: "+(style==0?"insert at caret":style==32?"password skipped":"read-only skipped"));
  }return 0;
 }
}}
