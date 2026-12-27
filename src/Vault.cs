using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Rech
{
    public sealed class Entry
    {
        public string Id;
        public DateTime Time; // Local time
        public string Text;
        public string Status;
        public bool HasAudio;
        public double Seconds;
    }

    // Share one Vault per directory. Opening a directory is a recovery operation.
    public sealed class Vault
    {
        private const int BytesPerSecond = 16000 * 2;
        private const long AudioLimit = 256L * 1024 * 1024;
        private const int TextLimit = 50;
        private const string Snapshot = ".rv1";
        private const string Sound = ".ra1";
        private const string Temp = ".rt1";
        private const string Previous = ".rb1";
        public bool HadErrors { get; private set; }
        private const DataProtectionScope Scope = DataProtectionScope.CurrentUser;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        private sealed class Record
        {
            public string Id, Text, Status;
            public DateTime Utc;
            // End of the last complete frame, and the corresponding PCM byte count.
            public long End, Pcm;
            // The snapshot points just before the final frame, so recovery checks
            // even a damaged last sector that did not change the file length.
            public long PreviousEnd, PreviousPcm;
            public long LastFlush, Pending;

            public void Advance(long end, int samplesInBytes)
            {
                PreviousEnd = End;
                PreviousPcm = Pcm;
                End = end;
                Pcm += samplesInBytes;
            }
        }

        private readonly object gate = new object();
        private readonly Dictionary<string, Record> records = new Dictionary<string, Record>();
        private readonly string root;
        private long lastTicks;

        public Vault(string root)
        {
            if (String.IsNullOrWhiteSpace(root)) throw new ArgumentException("Missing vault directory.", "root");
            this.root = Path.GetFullPath(root);
            Directory.CreateDirectory(this.root);
            if((File.GetAttributes(this.root)&FileAttributes.ReparsePoint)!=0)throw new IOException("Unexpected vault location.");
            // A damaged or temporarily inaccessible record must not disable new dictation.
            var ids = Directory.GetFiles(this.root).Where(path => OwnFile(path, Snapshot) || OwnFile(path, Previous) || OwnFile(path, Temp) || OwnFile(path, Sound))
                .Select(path => Path.GetFileNameWithoutExtension(path)).Distinct().ToList();
            foreach (string id in ids)
            {
                try
                {
                    if (new[]{Snapshot,Temp,Previous,Sound}.Any(ext=>{string x=FileName(id,ext);return File.Exists(x)&&(File.GetAttributes(x)&FileAttributes.ReparsePoint)!=0;})){HadErrors=true;continue;}
                    Record r = LoadAvailable(id);
                    if (r == null) {
                        HadErrors = true;
                        string audio = FileName(id, Sound);
                        if (!File.Exists(audio)) continue;
                        // Never overwrite unreadable metadata. Recover orphaned audio in memory.
                        r = new Record {Id=id, Text=String.Empty, Status="interrupted", Utc=File.GetCreationTimeUtc(audio)};
                        if(r.Utc > DateTime.UtcNow)r.Utc=DateTime.UtcNow;
                    }
                    string temp = FileName(id, Temp);
                    if (File.Exists(temp) && File.Exists(FileName(id, Snapshot)))
                        try { File.Delete(temp); } catch(Exception e) {if(!Recoverable(e))throw;HadErrors=true;}
                    if (r.Status == "recording") r.Status = "interrupted";
                    try { Recover(r); }
                    catch (Exception e)
                    {
                        if (!Recoverable(e)) throw;
                        HadErrors = true;
                        // The verified prefix remains usable. Do not truncate a DPAPI failure.
                        r.Status = "interrupted";
                    }
                    records.Add(id, r);
                    lastTicks = Math.Max(lastTicks, r.Utc.Ticks);
                }
                catch (Exception e) { if (!Recoverable(e)) throw; HadErrors = true; }
            }
            Prune();
        }

        private static bool Recoverable(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException || e is CryptographicException ||
                   e is InvalidDataException || e is ArgumentException || e is FormatException;
        }

        private Record LoadAvailable(string id)
        {
            foreach (string ext in new[]{ Snapshot, Temp, Previous })
            {
                string source = FileName(id, ext);
                if (!File.Exists(source)) continue;
                Record r;
                try { r = Load(id, ext); }
                catch (Exception e) { if (!Recoverable(e)) throw; HadErrors = true; continue; }
                if (ext != Snapshot)
                {
                    HadErrors = true;
                    // Validate first, then restore the last readable snapshot atomically.
                    string target = FileName(id, Snapshot);
                    if (File.Exists(target)) File.Replace(source, target, null); else File.Move(source, target);
                    r.Status = "interrupted";
                }
                return r;
            }
            return null;
        }

        private static bool OwnFile(string path, string extension)
        {
            Guid guid;
            return Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out guid)
                && Path.GetFileName(path) == guid.ToString("N") + extension;
        }

        private string FileName(string id, string extension)
        {
            return Path.Combine(root, id + extension);
        }

        private Record Find(string id)
        {
            Record r;
            if (!records.TryGetValue(id, out r)) throw new KeyNotFoundException("Unknown vault entry.");
            return r;
        }

        private static void CheckStatus(string status)
        {
            switch (status)
            {
                case "recording": case "done": case "cancelled":
                case "failed": case "interrupted": case "saved": return;
                default: throw new ArgumentException("Invalid vault status.", "status");
            }
        }

        public string Begin()
        {
            lock (gate)
            {
                if(records.Values.Count(x=>x.Status=="recording")>=TextLimit) throw new IOException("Active recording limit reached.");
                lastTicks = Math.Max(DateTime.UtcNow.Ticks, lastTicks + 1);
                Record r = new Record { Id = Guid.NewGuid().ToString("N"),
                                        Utc = new DateTime(lastTicks, DateTimeKind.Utc) };
                Commit(r, String.Empty, "recording");
                records.Add(r.Id, r);
                try { Prune(); }
                catch (Exception error)
                {
                    // Do not leave an active entry whose ID the caller never received.
                    try { Delete(r.Id); }
                    catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
                    throw;
                }
                return r.Id;
            }
        }

        public void Save(string id, string text, string status)
        {
            CheckStatus(status);
            lock (gate)
            {
                Record r = Find(id);
                Commit(r, text ?? String.Empty, status);
                Prune();
            }
        }

        public void Finish(string id, string text, string status)
        {
            if (status == "recording") throw new ArgumentException("Expected a final status.", "status");
            // A re-transcription updates the same snapshot, not the recording date or audio.
            Save(id, text, status);
        }

        public List<Entry> List()
        {
            lock (gate)
            {
                return records.Values.OrderByDescending(r => r.Utc).Select(r => new Entry {
                    Id = r.Id, Time = r.Utc.ToLocalTime(), Text = r.Text, Status = r.Status,
                    HasAudio = r.End != 0, Seconds = r.Pcm / (double)BytesPerSecond
                }).ToList();
            }
        }

        private static byte[] Context(string id, string part)
        {
            return Utf8.GetBytes("Rech/1/" + id + "/" + part);
        }

        private Record Load(string id, string ext)
        {
            byte[] data = ProtectedData.Unprotect(File.ReadAllBytes(FileName(id, ext)),
                                                  Context(id, "text"), Scope);
            using (BinaryReader b = new BinaryReader(new MemoryStream(data), Utf8))
            {
                Record r = new Record { Id = id, Utc = new DateTime(b.ReadInt64(), DateTimeKind.Utc),
                    End = b.ReadInt64(), Pcm = b.ReadInt64(), Status = b.ReadString(), Text = b.ReadString() };
                CheckStatus(r.Status);
                if (b.BaseStream.Position != data.Length || r.End < 0 || r.Pcm < 0 ||
                    r.Pcm > r.End || (r.Pcm & 1) != 0 || (r.End == 0) != (r.Pcm == 0))
                    throw new InvalidDataException("Invalid vault snapshot.");
                return r;
            }
        }

        private void Commit(Record r, string text, string status)
        {
            // Never publish a checkpoint ahead of durable audio.
            if (r.Pending != 0)
            {
                using (FileStream f = new FileStream(FileName(r.Id, Sound), FileMode.Open,
                                                     FileAccess.Write, FileShare.Read))
                    Sync(f, r);
            }
            byte[] encrypted;
            using (MemoryStream data = new MemoryStream())
            using (BinaryWriter b = new BinaryWriter(data, Utf8))
            {
                b.Write(r.Utc.Ticks);
                b.Write(r.PreviousEnd);
                b.Write(r.PreviousPcm);
                b.Write(status);
                b.Write(text);
                b.Flush();
                encrypted = ProtectedData.Protect(data.ToArray(), Context(r.Id, "text"), Scope);
            }

            string temp = FileName(r.Id, Temp), target = FileName(r.Id, Snapshot);
            FileStream output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (output)
                {
                    output.Write(encrypted, 0, encrypted.Length);
                    output.Flush(true);
                }
                if (r.Status == null || !File.Exists(target)) File.Move(temp, target);
                else File.Replace(temp, target, FileName(r.Id, Previous));
            }
            catch (Exception error)
            {
                try { File.Delete(temp); }
                catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
                throw;
            }
            r.Text = text;
            r.Status = status;
        }

        private static void Sync(FileStream f, Record r)
        {
            f.Flush(true);
            r.Pending = 0;
            r.LastFlush = Stopwatch.GetTimestamp();
        }

        // [Int32 ciphertext length][DPAPI blob][SHA256 of blob]. The checksum detects
        // torn writes before calling DPAPI. DPAPI authenticates the data and context.
        private static byte[] AudioContext(string id, long offset)
        {
            return Context(id, "pcm/" + offset.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        public void Append(string id, byte[] pcm)
        {
            if (pcm == null) throw new ArgumentNullException("pcm");
            if ((pcm.Length & 1) != 0) throw new ArgumentException("Expected PCM16 samples.", "pcm");
            lock (gate)
            {
                Record r = Find(id);
                if (r.Status != "recording") throw new InvalidOperationException("Recording has ended.");
                if (pcm.Length == 0) return;
                using (FileStream f = new FileStream(FileName(id, Sound), FileMode.OpenOrCreate,
                                                     FileAccess.Write, FileShare.Read))
                using (SHA256 hash = SHA256.Create())
                {
                    if (f.Length != r.End) throw new IOException("Vault audio length changed.");
                    f.Position = r.End;
                    long original=r.End, samples=r.Pcm, prev=r.PreviousEnd, prevSamples=r.PreviousPcm, pending=r.Pending;
                    try {for (int i = 0; i < pcm.Length; )
                    {
                        int n = Math.Min(BytesPerSecond, pcm.Length - i);
                        byte[] block = new byte[n];
                        Buffer.BlockCopy(pcm, i, block, 0, n);
                        byte[] blob = ProtectedData.Protect(block, AudioContext(id, r.End), Scope);
                        byte[] digest = hash.ComputeHash(blob);
                        try
                        {
                            f.Write(BitConverter.GetBytes(blob.Length), 0, 4);
                            f.Write(blob, 0, blob.Length);
                            f.Write(digest, 0, digest.Length);
                            if (r.End == 0 || r.Pending + n >= BytesPerSecond ||
                                Stopwatch.GetTimestamp() - r.LastFlush >= Stopwatch.Frequency)
                                Sync(f, r);
                            else
                            {
                                f.Flush(); // No PCM is left in a managed buffer between calls.
                                r.Pending += n;
                            }
                        }
                        catch (Exception writeError)
                        {
                            try { f.SetLength(r.End); f.Flush(true); }
                            catch (Exception rollbackError) { throw new AggregateException(writeError, rollbackError); }
                            throw;
                        }
                        r.Advance(f.Position, n);
                        i += n;
                    }} catch {
                        if (r.End!=original){
                            f.SetLength(original);f.Flush(true);
                            r.End=original;r.Pcm=samples;r.PreviousEnd=prev;r.PreviousPcm=prevSamples;r.Pending=pending;
                        }
                        throw;
                    }
                }
                TrimAudio();
            }
        }

        // Null denotes an incomplete tail. Do not treat key/DPAPI failures as EOF.
        private static byte[] ReadFrame(BinaryReader b, SHA256 hash, string id, long end)
        {
            long offset = b.BaseStream.Position;
            long remaining = end - offset;
            if (remaining < 36) return null;
            int size = b.ReadInt32();
            const int maxSize = BytesPerSecond + 16384;
            if (size <= 0 || size > maxSize || size > remaining - 36)
            {
                if (size<=0 || size>maxSize || remaining > maxSize + 36) throw new InvalidDataException("Invalid interior frame length.");
                return null;
            }
            byte[] blob = b.ReadBytes(size);
            byte[] digest = b.ReadBytes(32);
            if (blob.Length != size || digest.Length != 32) throw new EndOfStreamException();
            if (!hash.ComputeHash(blob).SequenceEqual(digest))
            {
                if (b.BaseStream.Position == end) return null;
                throw new InvalidDataException("Damaged interior audio frame.");
            }
            byte[] pcm = ProtectedData.Unprotect(blob, AudioContext(id, offset), Scope);
            if (pcm.Length == 0 || pcm.Length > BytesPerSecond || (pcm.Length & 1) != 0)
                throw new InvalidDataException("Invalid PCM16 frame.");
            return pcm;
        }

        private void Recover(Record r)
        {
            FileStream f;
            // Validate from zero. Do not trust a snapshot offset if a previous block was damaged.
            r.End=r.Pcm=r.PreviousEnd=r.PreviousPcm=0;
            try { f = new FileStream(FileName(r.Id, Sound), FileMode.Open, FileAccess.ReadWrite, FileShare.Read); }
            catch (FileNotFoundException) { r.End = r.Pcm = 0; return; } // Audio expired separately.
            using (f)
            using (BinaryReader b = new BinaryReader(f))
            using (SHA256 hash = SHA256.Create())
            {
                long end = f.Length;

                while (r.End < end)
                {
                    byte[] pcm = ReadFrame(b, hash, r.Id, end);
                    if (pcm == null)
                    {
                        HadErrors=true;
                        r.Status="interrupted";
                        // Only trim an incomplete tail. Do not shorten a file on a checksum failure.
                        if(f.Position!=end || end-r.End<36) f.SetLength(r.End);
                        break;
                    }
                    r.Advance(f.Position, pcm.Length);
                }
                if (end != r.End || r.Status == "recording") f.Flush(true);
            }
        }

        public IEnumerable<byte[]> Audio(string id)
        {
            FileStream f;
            long end;
            lock (gate)
            {
                Record r;
                if (!records.TryGetValue(id, out r) || r.End == 0) yield break;
                end = r.End;
                f = new FileStream(FileName(id, Sound), FileMode.Open, FileAccess.Read,
                                   FileShare.ReadWrite | FileShare.Delete);
            }
            // The open handle pins this prefix even if the entry is deleted during playback.
            // Never hold the writer lock across a yield or while decrypting.
            using (f)
            using (BinaryReader b = new BinaryReader(f))
            using (SHA256 hash = SHA256.Create())
            {
                while (f.Position < end)
                {
                    byte[] pcm = ReadFrame(b, hash, id, end);
                    if (pcm == null) throw new InvalidDataException("Incomplete audio frame.");
                    yield return pcm;
                }
            }
        }

        private void DropAudio(Record r)
        {
            File.Delete(FileName(r.Id, Sound));
            r.End = r.Pcm = r.Pending = r.PreviousEnd = r.PreviousPcm = 0;
        }

        public void Delete(string id)
        {
            lock (gate)
            {
                Record r;
                if (!records.TryGetValue(id, out r)) return;
                File.Delete(FileName(id, Temp));
                File.Delete(FileName(id, Previous));
                DropAudio(r);
                File.Delete(FileName(id, Snapshot));
                records.Remove(id);
            }
        }

        private void TrimAudio()
        {
            long bytes = records.Values.Sum(r => r.End);
            if (bytes <= AudioLimit) return;
            foreach (Record r in records.Values.Where(x => x.End != 0 && x.Status != "recording")
                     .OrderBy(x => x.Status == "done" || x.Status == "saved" ? 0 : 1).ThenBy(x => x.Utc))
            {
                long size = r.End;
                try {DropAudio(r);}catch(Exception e){if(!Recoverable(e))throw;HadErrors=true;break;}
                bytes -= size;
                if (bytes <= AudioLimit) break;
            }
        }

        public void Prune()
        {
            lock (gate)
            {
                DateTime now = DateTime.UtcNow;
                foreach (Record r in records.Values.OrderBy(x => x.Utc).ToArray())
                {
                    if (r.Status == "recording") continue;
                    try {
                        if (records.Count > TextLimit || now - r.Utc >= TimeSpan.FromDays(30)) Delete(r.Id);
                        else if (r.End != 0 && now - r.Utc >= TimeSpan.FromHours(72)) DropAudio(r);
                    }catch(Exception e){
                        if(!Recoverable(e))throw;
                        HadErrors=true;
                        // Do not discard a newer entry because an older one is temporarily locked.
                        if(records.Count>TextLimit)break;
                    }
                }
                TrimAudio();
            }
        }
    }
}
