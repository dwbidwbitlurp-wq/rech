// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace Rech {
// No intermediate plaintext files. Length-prefixed binary pipe, single request in flight.
internal sealed class Decoder : IDisposable {
    readonly Process process;
    readonly BinaryReader reader;
    readonly BinaryWriter writer;
    readonly Timer limit;
    readonly int timeout;
    public Decoder(string lang, bool file) {
        string root=AppDomain.CurrentDomain.BaseDirectory;
        if(lang!="en" && lang!="uk" && lang!="auto") lang="ru";
        timeout=file ? 120000 : 15000;
        process=new Process();
        process.StartInfo=new ProcessStartInfo(Path.Combine(root,"rech-asr.exe"),(file ? "retry " : "live ")+lang) {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true, RedirectStandardOutput=true, WorkingDirectory=root
        };
        process.Start();
        try {
            reader=new BinaryReader(process.StandardOutput.BaseStream);
            writer=new BinaryWriter(process.StandardInput.BaseStream);
            limit=new Timer(delegate { Abort(); },null,Timeout.Infinite,Timeout.Infinite);
        } catch { Abort(); process.Dispose(); throw; }
    }
    public string Send(byte[] pcm) {
        limit.Change(timeout,Timeout.Infinite);
        try {
            writer.Write(pcm==null?0:pcm.Length);
            if(pcm!=null) writer.Write(pcm);
            writer.Flush();
            int n=reader.ReadInt32();
            if(n==-1 && pcm!=null) return null;
            if(n<0 || n>4*1024*1024) throw new InvalidDataException();
            byte[] data=reader.ReadBytes(n);
            if(data.Length!=n) throw new EndOfStreamException();
            return Encoding.UTF8.GetString(data).Trim();
        } finally {limit.Change(Timeout.Infinite,Timeout.Infinite);}
    }
    public void Abort(){try {if(!process.HasExited) process.Kill();} catch {}}
    public void Dispose() {
        limit.Dispose();
        try { writer.Dispose(); } catch {}
        try { if(!process.WaitForExit(600)) Abort(); } catch {}
        reader.Dispose();process.Dispose();
    }
}

// The journal and the recognizer never block microphone callbacks or each other.
internal sealed class Take {
    readonly Vault vault;
    readonly string lang;
    readonly BlockingCollection<byte[]> write=new BlockingCollection<byte[]>(300),
                                        decode=new BlockingCollection<byte[]>(180);
    Thread journal, speech;
    Mic mic;
    public readonly string Id;
    public readonly Stopwatch Clock=Stopwatch.StartNew();
    public volatile string Text="";
    public volatile bool Rechecking, DiskError, SpeechError, MicError, Saved, AudioSaved, Done, Cancelled, Stopping;
    public volatile int Peak, Meter;
    int bytes,maxPeak;
    volatile bool emptyFinal;
    public bool Quiet {get{return maxPeak<150;}}
    public bool Short {get{return bytes<7200;}}
    public string FinalStatus="";
    public Take(Vault v, string language) {
        vault=v;lang=language;Id=v.Begin();
        journal=Run(Archive);speech=Run(Recognize);
    }
    internal static Thread Run(ThreadStart action) {var t=new Thread(action);t.IsBackground=true;t.Start();return t;}
    public void Start(Func<bool> held) {
        mic=new Mic(Feed,delegate(Exception e){MicError=true;});
        mic.StillHeld=held;
        try {mic.Start();} catch {MicError=true;}
    }
    public void Feed(byte[] b) {
        int p=0;long energy=0;
        for(int i=1;i<b.Length;i+=4) {int s=Math.Abs((int)(short)((b[i]<<8)|b[i-1])); if(s>p)p=s;energy+=(long)s*s;}
        // Per-buffer RMS for the meter only. The recognizer and vault receive the unmodified PCM.
        Meter=(int)Math.Sqrt((double)energy/Math.Max(1,(b.Length+2)/4));
        Peak=p;bytes+=b.Length;maxPeak=Math.Max(maxPeak,p);
        if(!DiskError && !write.TryAdd(b)) DiskError=true;
        if(!SpeechError && !decode.TryAdd(b)) SpeechError=true;
    }
    void Archive() {
        try {
            using(var buf=new MemoryStream(24000)) {
                foreach(var block in write.GetConsumingEnumerable()) {
                    buf.Write(block,0,block.Length);
                    if(buf.Length>=16000) {vault.Append(Id,buf.ToArray());AudioSaved=true;buf.SetLength(0);}
                }
                if(buf.Length>0) {vault.Append(Id,buf.ToArray()); AudioSaved=true;}
            }
        } catch {DiskError=true;}
    }
    void Recognize() {
        try {
            using(var asr=new Decoder(lang,false)) {
                // Silence is fed to the decoder only, never added to the microphone or the journal.
                asr.Send(new byte[3200]);
                var check=Stopwatch.StartNew();string previous="";
                foreach(var block in decode.GetConsumingEnumerable()) {
                    if(SpeechError) break;
                    string live=asr.Send(block);
                    if(!String.IsNullOrEmpty(live)) Text=live;
                    if(Text!=previous && (previous.Length==0 || check.ElapsedMilliseconds>=750)) {
                        try {vault.Save(Id,Text,"recording");previous=Text;check.Restart();} catch {DiskError=true;}
                    }
                }
                if(!SpeechError) {
                    string result=asr.Send(null);
                    if(!String.IsNullOrEmpty(result)) Text=result;
                    else {emptyFinal=true; SpeechError=true;}
                }
            }
        } catch {SpeechError=true;}
    }
    public void Stop(bool cancel) {
        if(cancel) Cancelled=true;
        if(Stopping)return;
        Stopping=true;Clock.Stop();
        Run(delegate {
            try {
                try {if(mic!=null)mic.Dispose();}catch {MicError=true;}
                write.CompleteAdding();decode.CompleteAdding();journal.Join();speech.Join();
                write.Dispose();decode.Dispose();
                if((emptyFinal || SpeechError) && !Cancelled && !DiskError && !MicError && AudioSaved && maxPeak>=60 && bytes>=4800 && bytes<=32000*60){
                    // Only a second, complete decode can replace a missing final. Never type a partial.
                    // Leave the encrypted original untouched. Bound the gain to avoid amplifying silence.
                    Rechecking=true;
                    try{using(var second=new Decoder(lang,true)){
                        second.Send(new byte[9600]);
                        float gain=Math.Min(6f,7200f/maxPeak);
                        foreach(var frame in vault.Audio(Id)){
                            if(Cancelled)break;
                            if(gain>1)for(int j=0;j+1<frame.Length;j+=2){
                                int raw=(short)(frame[j]|(frame[j+1]<<8));
                                int scaled=(int)Math.Max(-32768,Math.Min(32767,raw*gain));
                                frame[j]=(byte)scaled;frame[j+1]=(byte)(scaled>>8);
                            }
                            second.Send(frame);
                        }
                        if(!Cancelled){
                            second.Send(new byte[11200]);
                            var text=second.Send(null);
                            if(!String.IsNullOrWhiteSpace(text)){Text=text;SpeechError=false;}
                        }
                    }}catch{SpeechError=true;}finally{Rechecking=false;}
                }
                FinalStatus=DiskError||MicError?"interrupted":Cancelled?"cancelled":SpeechError||String.IsNullOrWhiteSpace(Text)?"failed":"done";
                vault.Finish(Id,Text,FinalStatus);Saved=true;
                vault.Prune();
            } catch {DiskError=true;} finally {Done=true;}
        });
    }
}

internal sealed class Retry {
    public volatile bool Cancelled, Done, Failed;
    public volatile string ResultId;
    public volatile int Progress;
    volatile Decoder current;
    public void Cancel() {Cancelled=true; var d=current;if(d!=null)d.Abort();}
    public Retry(Vault vault,Entry original,string language) {
        ResultId=original.Id;
        Take.Run(delegate {
            try {
                string text="";long total=0;
                using(var engine=new Decoder(language,original.Seconds>0 && original.Seconds<=600)) {
                    current=engine;if(original.Seconds<3)engine.Send(new byte[9600]);
                    foreach(byte[] pcm in vault.Audio(original.Id)) {
                        if(Cancelled)return;
                        engine.Send(pcm);total+=pcm.Length;
                        Progress=(int)Math.Min(95,total*95.0/Math.Max(1,original.Seconds*32000));
                    }
                    if(total==0) throw new InvalidDataException();
                    if(Cancelled)return;
                    if(original.Seconds<3)engine.Send(new byte[9600]);
                    text=engine.Send(null);
                    if(String.IsNullOrWhiteSpace(text)) throw new InvalidDataException();
                }
                if(Cancelled)return;
                if(String.IsNullOrWhiteSpace(original.Text) || text==original.Text) vault.Finish(original.Id,text,"saved");
                else {
                    string id=vault.Begin();vault.Finish(id,text,"saved");ResultId=id;
                }
                Progress=100;
            } catch {Failed=!Cancelled;} finally {current=null; Done=true;}
        });
    }
}
}
