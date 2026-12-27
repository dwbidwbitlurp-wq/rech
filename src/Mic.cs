using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Rech
{
    // One session. Each callback receives WAV payload (raw PCM), not a RIFF header.
    internal sealed class Mic : IDisposable
    {
        private const int Rate = 16000, BlockBytes = Rate * 2 / 10, Slots = 8;
        private const uint Mapper = 0xffffffff, FormatQuery = 1, CallbackEvent = 0x50000;
        private const uint Done = 1, InvalidHandle = 5, StillPlaying = 33;
        private static readonly int HeaderSize = Marshal.SizeOf(typeof(WaveHeader));

        private readonly object gate = new object();
        private readonly Action<Exception> error;
        private Action<byte[]> data;
        public Func<bool> StillHeld;
        private Thread worker;
        private volatile bool stopping;
        private bool startComplete;
        private Exception startError;
        private ManualResetEvent wake;

        // Only the worker touches the device and the FIFO. Both arrays stay at
        // fixed addresses from before PrepareHeader until after Close.
        private IntPtr device;
        private readonly WaveHeader[] headers = new WaveHeader[Slots];
        private readonly bool[] prepared = new bool[Slots];
        private GCHandle headerPin, samplePin;
        private int head, pending;

        public Mic(Action<byte[]> data, Action<Exception> error)
        {
            if (data == null) throw new ArgumentNullException("data");
            if (error == null) throw new ArgumentNullException("error");
            this.data = data;
            this.error = error;
        }

        public static bool Available()
        {
            // WAVE_FORMAT_QUERY neither opens the device nor starts capture.
            if (waveInGetNumDevs() == 0) return false;
            WaveFormat format = Pcm();
            IntPtr unused;
            return waveInOpen(out unused, Mapper, ref format, IntPtr.Zero,
                              IntPtr.Zero, FormatQuery) == 0;
        }

        // Startup errors are synchronous. Runtime errors go to error on the worker.
        public void Start()
        {
            lock (gate)
            {
                if (stopping) throw new ObjectDisposedException("Mic");
                if (worker != null) throw new InvalidOperationException("Mic already started.");
                Thread t = new Thread(Run) { IsBackground = true, Name = "Rech.Mic" };
                t.Start();
                worker = t;
                while (!startComplete) Monitor.Wait(gate);
                if (startError != null)
                    throw new InvalidOperationException(startError.Message, startError);
            }
        }

        public void Dispose()
        {
            Thread t;
            lock (gate)
            {
                t = worker;
                if (t == Thread.CurrentThread)
                    throw new InvalidOperationException("Cannot dispose Mic from its callbacks.");
                stopping = true;
                if (wake != null) wake.Set();
            }
            // No lock across Join, callbacks, or any WinMM call.
            if (t != null) t.Join();
        }

        private void CompleteStart(Exception failure)
        {
            lock (gate)
            {
                startError = failure;
                startComplete = true;
                Monitor.PulseAll(gate);
            }
        }

        private void Run()
        {
            bool started = false;
            Exception failure = null;
            try
            {
                lock (gate) wake = new ManualResetEvent(false);
                Open();
                started = true;
                CompleteStart(null);
                Capture();
            }
            catch (Exception ex) { failure = ex; }
            finally
            {
                try { Shutdown(started, ref failure); }
                catch (Exception ex) { if (failure == null) failure = ex; }
                finally
                {
                    Release();
                    if (!started) CompleteStart(failure);
                }
            }
            if (started && failure != null)
            {
                try { error(failure); }
                catch (Exception) { /* Do not crash the process on a reporting failure. */ }
            }
        }

        private void Release()
        {
            lock (gate)
            {
                if (wake != null)
                {
                    // A driver refusing even Close can still signal the raw handle.
                    if (device != IntPtr.Zero) wake.SafeWaitHandle.SetHandleAsInvalid();
                    wake.Dispose();
                    wake = null;
                }
            }
            // Never unpin memory still owned by an unclosed driver.
            if (device != IntPtr.Zero && Array.IndexOf(prepared, true) >= 0) return;
            if (samplePin.IsAllocated) samplePin.Free();
            if (headerPin.IsAllocated) headerPin.Free();
        }

        private void Open()
        {
            WaveFormat format = Pcm();
            IntPtr handle;
            Check(waveInOpen(out handle, Mapper, ref format, wake.SafeWaitHandle.DangerousGetHandle(),
                             IntPtr.Zero, CallbackEvent), "waveInOpen");
            device = handle;
            headerPin = GCHandle.Alloc(headers, GCHandleType.Pinned);
            samplePin = GCHandle.Alloc(new byte[Slots * BlockBytes], GCHandleType.Pinned);
            for (int i = 0; i < Slots; i++)
            {
                headers[i].Data = IntPtr.Add(samplePin.AddrOfPinnedObject(), i * BlockBytes);
                headers[i].Length = BlockBytes;
                Check(waveInPrepareHeader(device, Header(i), HeaderSize), "waveInPrepareHeader");
                prepared[i] = true;
                Enqueue(i);
            }
            if(StillHeld != null && !StillHeld())return;
            Check(waveInStart(device), "waveInStart");
        }

        private IntPtr Header(int index)
        {
            return IntPtr.Add(headerPin.AddrOfPinnedObject(), index * HeaderSize);
        }

        private void Enqueue(int index)
        {
            headers[index].Recorded = 0;
            headers[index].Flags &= ~Done;
            Check(waveInAddBuffer(device, Header(index), HeaderSize), "waveInAddBuffer");
            pending++;
        }

        private bool Ready()
        {
            return pending > 0 && (Volatile.Read(ref headers[head].Flags) & Done) != 0;
        }

        // Advance before calling user code: even on exception, never replay a block.
        private bool Deliver()
        {
            WaveHeader h = headers[head];
            head = (head + 1) % Slots;
            pending--;
            if (h.Recorded == 0) return false;
            if (h.Recorded > BlockBytes || (h.Recorded & 1) != 0)
                throw new InvalidOperationException("Invalid PCM byte count: " + h.Recorded);
            byte[] copy = new byte[h.Recorded];
            Marshal.Copy(h.Data, copy, 0, copy.Length);
            try { data(copy); }
            catch { data = null; throw; }
            return true;
        }

        private void Capture()
        {
            Stopwatch clock = Stopwatch.StartNew();
            long lastData = 0, lastProbe = 0;
            while (true)
            {
                // Events coalesce. Reset BEFORE checking both predicates, and
                // never wait while the FIFO head is already complete.
                wake.Reset();
                if (stopping || (StillHeld!=null && !StillHeld())) return;
                bool ready = Ready();
                if (ready)
                {
                    int index = head;
                    bool received = Deliver();
                    if (stopping) return;
                    Enqueue(index);
                    if (received) lastData = clock.ElapsedMilliseconds;
                    else Thread.Sleep(10); // Throttle drivers returning empty buffers in a loop.
                }

                if (stopping) return;
                long now = clock.ElapsedMilliseconds;
                if (now - lastProbe >= 1000)
                {
                    uint id;
                    Check(waveInGetID(device, out id), "waveInGetID");
                    if (waveInGetNumDevs() == 0)
                        throw new InvalidOperationException("Microphone disconnected.");
                    lastProbe = now;
                }
                if (now - lastData >= 4000)
                    throw new TimeoutException("No microphone data for 4 seconds.");
                if (!ready) wake.WaitOne(55);
            }
        }

        private void Shutdown(bool started, ref Exception failure)
        {
            if (device == IntPtr.Zero) return;
            // Stop returns the partially filled block. Reset also returns all
            // queued blocks, including empty ones, without restarting capture.
            if (started) Remember(waveInStop(device), "waveInStop", ref failure);
            for (int attempt = 0; ; attempt++)
            {
                bool retry = attempt < 2;
                Remember(waveInReset(device), "waveInReset", ref failure);
                if (started && data != null)
                {
                    try { while (Ready()) Deliver(); }
                    catch (Exception ex) { if (failure == null) failure = ex; }
                }
                if (started && pending != 0 && data != null)
                {
                    if (retry) { Thread.Sleep(20); continue; }
                    if (failure == null) failure = new InvalidOperationException("Incomplete waveInReset.");
                }

                bool busy = false;
                for (int i = 0; i < Slots; i++)
                {
                    if (!prepared[i]) continue;
                    uint result = waveInUnprepareHeader(device, Header(i), HeaderSize);
                    if (result == 0) prepared[i] = false;
                    else if (result == StillPlaying && retry) busy = true;
                    else Remember(result, "waveInUnprepareHeader", ref failure);
                }
                if (!busy)
                {
                    uint result = waveInClose(device);
                    if (result == 0 || result == InvalidHandle) device = IntPtr.Zero;
                    if (device == IntPtr.Zero || !retry)
                    {
                        Remember(result, "waveInClose", ref failure);
                        return;
                    }
                }
                Thread.Sleep(20);
            }
        }

        private static void Remember(uint code, string api, ref Exception failure)
        {
            if (code != 0 && failure == null) failure = WinMmError(code, api);
        }

        private static void Check(uint code, string api)
        {
            if (code != 0) throw WinMmError(code, api);
        }

        private static Exception WinMmError(uint code, string api)
        {
            StringBuilder text = new StringBuilder(256);
            waveInGetErrorTextW(code, text, text.Capacity);
            return new InvalidOperationException(api + " (" + code + "): " + text);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct WaveFormat
        {
            public ushort Tag, Channels;
            public uint SamplesPerSec, BytesPerSec;
            public ushort BlockAlign, BitsPerSample, Extra;
        }

        private static WaveFormat Pcm()
        {
            return new WaveFormat { Tag = 1, Channels = 1, SamplesPerSec = Rate,
                BytesPerSec = Rate * 2, BlockAlign = 2, BitsPerSample = 16 };
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveHeader
        {
            public IntPtr Data;
            public uint Length, Recorded;
            public IntPtr User;
            public uint Flags, Loops;
            public IntPtr Next, Reserved;
        }

        private const string Winmm = "winmm.dll";
        [DllImport(Winmm)] private static extern uint waveInGetNumDevs();
        [DllImport(Winmm)] private static extern uint waveInGetID(IntPtr device, out uint id);
        [DllImport(Winmm)] private static extern uint waveInOpen(out IntPtr device, uint id,
            ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
        [DllImport(Winmm)] private static extern uint waveInPrepareHeader(IntPtr device, IntPtr header, int size);
        [DllImport(Winmm)] private static extern uint waveInAddBuffer(IntPtr device, IntPtr header, int size);
        [DllImport(Winmm)] private static extern uint waveInStart(IntPtr device);
        [DllImport(Winmm)] private static extern uint waveInStop(IntPtr device);
        [DllImport(Winmm)] private static extern uint waveInReset(IntPtr device);
        [DllImport(Winmm)] private static extern uint waveInUnprepareHeader(IntPtr device, IntPtr header, int size);
        [DllImport(Winmm)] private static extern uint waveInClose(IntPtr device);
        [DllImport(Winmm, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint waveInGetErrorTextW(uint code, StringBuilder text, int length);
    }
}
