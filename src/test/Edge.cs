// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Reflection;
namespace Rech {
class Edge {
 static readonly string Root=Path.Combine(Path.GetTempPath(),"RechEdge-"+Guid.NewGuid().ToString("N"));
 static string dir,id; static Vault v; static int ok,bad,err;
 static string F(string ext){return Path.Combine(dir,id+"."+ext+"1");}
 static string A {get{return F("ra");}} static string S {get{return F("rv");}} static string B {get{return F("rb");}}
 static long Len(){return new FileInfo(A).Length;}
 static Entry E {get{return v.List().Single(x=>x.Id==id);}}
 static void Open(){v=new Vault(dir);}
 static byte[] P(int k){return Enumerable.Repeat((byte)k,3200).ToArray();}
 static void Add(int k){v.Append(id,P(k));}
 static void Start(int n,bool finish){Open(); id=v.Begin();for(int i=1;i<=n;i++)Add(i); if(finish)v.Finish(id,"final","done");}
 static bool Audio(int n){var a=v.Audio(id).ToList();return a.Count==n && a.Select((x,i)=>x.SequenceEqual(P(i+1))).All(x=>x) && E.Seconds==n/10.0;}
 static void Age(double hours){var r=((IDictionary)typeof(Vault).GetField("records",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(v))[id];r.GetType().GetField("Utc").SetValue(r,DateTime.UtcNow.AddHours(-hours));}
 static void Cut(long n){using(var f=File.OpenWrite(A))f.SetLength(n);}
 static void Flip(string path,long pos){using(var f=File.Open(path,FileMode.Open,FileAccess.ReadWrite)){f.Position=pos; int x=f.ReadByte();f.Position=pos;f.WriteByte((byte)(x^1));}}
 static FileStream Hold(string path){return File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None);}
 static string Try(Action a){try{a();return "none";}catch(Exception ex){return ex.GetType().Name;}}
 static void Check(bool good,string detail){if(good)ok++;else bad++; Console.WriteLine((good?"OK   ":"FIND ")+Path.GetFileName(dir)+" | "+detail);}
 static void Test(string name, Action t){dir=Path.Combine(Root,name);try{t();}catch(Exception ex){err++;Console.WriteLine("ERROR "+name+" "+ex);}}
 static int Main(){Console.WriteLine("Windows .NET CLR "+Environment.Version+" | "+Path.GetFileName(Root));
 Test("cut-live",()=>{Start(3,false);Cut(Len()-40);Open();Check(Audio(2)&&E.Status=="interrupted",E.Status+" seconds="+E.Seconds);});
 Test("cuts-final",()=>{Start(3,true);var orig=File.ReadAllBytes(A);int frame=orig.Length/3;int count=0;foreach(int loss in new[]{1,31,32,33,frame-3,frame-1,frame,frame+1,2*frame,orig.Length}){File.WriteAllBytes(A,orig);Cut(orig.Length-loss);Open();int n=(orig.Length-loss)/frame;if(Audio(n)&&Len()==frame*n&&E.Text=="final")count++;}Check(count==10,"preserved complete frames: "+count+"/10");});
 Test("bad-last",()=>{Start(3,true);Flip(A,Len()-1);Open();bool flag=v.HadErrors;var state=E.Status;double sec=E.Seconds;Open();Check(flag||state!="done","0.3 -> "+sec+" s, status="+state+", HadErrors="+flag+", prefix intact="+Audio(2));});
 Test("bad-first-checkpoint",()=>{Start(3,true);Flip(A,50);Open();string x=Try(()=>v.Audio(id).ToList());Check(v.HadErrors||x=="none","status="+E.Status+", HadErrors="+v.HadErrors+", Audio="+x);});
 Test("bad-middle-digest",()=>{Start(3,false);long n=Len();Flip(A,n/3+50);Open();Check(v.HadErrors&&Audio(1)&&Len()==n,"HadErrors="+v.HadErrors+", bytes before/after="+n+"/"+Len());});
 Test("bad-middle-size",()=>{Start(3,false);long n=Len();Flip(A,n/3+3);Open();Check(Len()==n&&v.HadErrors,"bytes before/after="+n+"/"+Len()+", HadErrors="+v.HadErrors+", seconds="+E.Seconds);});
 Test("no-primary",()=>{Start(2,false);v.Save(id,"draft","recording");v.Finish(id,"final","done");File.Delete(S);Open();Check(v.HadErrors&&E.Text=="draft"&&Audio(2),"text="+E.Text+", status="+E.Status);});
 Test("no-backup",()=>{Start(2,true);File.Delete(B);Open();Check(E.Text=="final"&&Audio(2),"text="+E.Text);});
 Test("no-both",()=>{Start(2,true);File.Delete(S);File.Delete(B);Open();Check(v.HadErrors||v.List().Count>0,"entries="+v.List().Count+", audio bytes="+Len()+", HadErrors="+v.HadErrors);});
 Test("temp-only",()=>{Start(2,true);File.Move(S,F("rt"));File.Delete(B);Open();Check(E.Text=="final"&&Audio(2)&&File.Exists(S),"status="+E.Status);});
 Test("broken-primary",()=>{Start(2,true);Flip(S,File.ReadAllBytes(S).Length-1);Open();Check(v.HadErrors&&Audio(2)&&E.Status=="interrupted","HadErrors="+v.HadErrors+", text length="+E.Text.Length);});
 Test("broken-both",()=>{Start(2,true);File.WriteAllBytes(S,new byte[1]);File.WriteAllBytes(B,new byte[1]);Open();bool flagged=v.HadErrors&&v.List().Count==1&&Audio(2);v.Begin();Check(flagged&&v.List().Count==2,"flagged and available="+flagged+", new entry accepted");});
 Test("busy-temp",()=>{Start(1,false);File.WriteAllBytes(F("rt"),new byte[1]);string x=Try(()=>v.Finish(id,"lost","done"));bool clean=E.Status=="recording"&&E.Text=="";File.Delete(F("rt"));v.Finish(id,"retry","done");Open();Check(x!="none"&&clean&&E.Text=="retry"&&Audio(1),"Finish="+x+", retry="+E.Text);});
 Test("busy-primary",()=>{Start(1,false);string x;using(Hold(S))x=Try(()=>v.Finish(id,"final","done"));Open();Check(x!="none"&&E.Text==""&&Audio(1)&&!File.Exists(F("rt")),"Finish="+x+", reopened="+E.Status);});
 Test("busy-audio-write",()=>{Start(1,false);string x;using(Hold(A))x=Try(()=>Add(2));Add(2);Open();Check(x!="none"&&Audio(2),"Append="+x+", retry seconds="+E.Seconds);});
 Test("range-write",()=>{Start(1,false);long n=Len();string x;using(var f=File.Open(A,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){f.Lock(n+5000,1);try{x=Try(()=>v.Append(id,new byte[32000]));}finally{f.Unlock(n+5000,1);}}long after=Len();string retry=Try(()=>Add(2));Open();Check(x!="none"&&after==n&&Audio(2),"Append="+x+", bytes="+n+"/"+after+", retry="+retry);});
 Test("busy-audio-open",()=>{Start(3,true);bool flag;double sec;using(Hold(A)){Open();flag=v.HadErrors;sec=E.Seconds;}Open();Check(flag&&Audio(3),"while locked seconds="+sec+", after="+E.Seconds);});
 Test("busy-expired-open",()=>{Start(2,false);Age(73);v.Save(id,"old","recording");string x;using(Hold(A))x=Try(Open);Open();Check(x=="none"&&!E.HasAudio,"constructor while locked="+x+", audio after unlock="+E.HasAudio);});
 Test("busy-old-text-open",()=>{Start(1,false);Age(721);v.Save(id,"old","recording");string x;using(Hold(B))x=Try(Open);Check(x=="none","constructor with locked backup="+x+", audio still exists="+File.Exists(A));});
 Test("time",()=>{Start(1,true);Age(71.99);v.Prune();bool a=E.HasAudio;Age(72);v.Prune();bool b=!E.HasAudio&&!File.Exists(A);Age(719.99);v.Prune();bool c=v.List().Count==1;Age(720);v.Prune();Check(a&&b&&c&&v.List().Count==0,"audio before/expired="+a+"/"+b+", text before/expired="+c+"/"+(v.List().Count==0));});
 Test("count",()=>{Start(1,true);for(int i=0;i<50;i++){string j=v.Begin();v.Finish(j,"t","done");}Open();Check(v.List().Count==50&&!File.Exists(A)&&!File.Exists(S),"51 finalized -> "+v.List().Count+", oldest removed="+!File.Exists(S));});
 Test("range-second-frame",()=>{Start(0,false);var chunk=Enumerable.Repeat((byte)7,64000).ToArray();string x;File.WriteAllBytes(A,new byte[0]);using(var f=File.Open(A,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){f.Lock(44000,1);try{x=Try(()=>v.Append(id,chunk));}finally{f.Unlock(44000,1);}}double partial=E.Seconds;v.Append(id,chunk);Open();Check(x!="none"&&E.Seconds==2,"Append(2s)="+x+", committed="+partial+"s, full retry -> "+E.Seconds+"s, frames="+v.Audio(id).Count());});
 Test("count-busy",()=>{Start(1,true);for(int i=1;i<50;i++){string j=v.Begin();v.Finish(j,"t","done");}string x;using(Hold(B))x=Try(()=>v.Begin());bool exists=File.Exists(A);bool kept=E.Text=="final";Open();Check(x=="none"&&exists&&kept&&v.List().Count==50&&!File.Exists(A),"deferred removal under lock, then count="+v.List().Count);});
 Test("count-active",()=>{Start(1,false);for(int i=1;i<50;i++)v.Begin();bool refused=Try(()=>v.Begin())!="none";int n=v.List().Count;v.Finish(id,"final","done");bool kept=File.Exists(S);Open();Check(refused&&kept,"concurrent recording count="+n+", first finished retained="+kept+", count after restart="+v.List().Count);});
 Test("busy-temp-on-open",()=>{Start(2,true);File.WriteAllBytes(F("rt"),new byte[1]);int n;bool flag;using(Hold(F("rt"))){Open();n=v.List().Count;flag=v.HadErrors;}Open();Check(n==1,"valid primary but locked stale temp: visible="+n+", HadErrors="+flag+", after unlock="+v.List().Count);});
 Test("no-primary-at-finish",()=>{Start(1,false);File.Delete(S);string x=Try(()=>v.Finish(id,"final","done"));Open();Check(v.List().Count>0||v.HadErrors,"Finish="+x+", reopened entries="+v.List().Count+", HadErrors="+v.HadErrors+", audio left="+File.Exists(A));});
 Test("locked-first-frame-expiry",()=>{Start(1,false);Age(73);v.Save(id,"old","recording");string x;using(Hold(A))x=Try(Open);bool left=File.Exists(A);Open();Check(x=="none"&&!E.HasAudio,"constructor="+x+", locked audio kept="+left+", after unlock="+E.HasAudio);});
 Console.WriteLine("OK="+ok+" FIND="+bad+" ERROR="+err);Directory.Delete(Root,true);return ok==27 && bad==0 && err==0?0:1;}
}
}
