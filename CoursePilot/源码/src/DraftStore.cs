using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace CoursePilot
{
    internal sealed class DraftStore : IDisposable
    {
        private readonly string folder;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private const int Format = 0x31445043; // CPD1
        private const int MaxDraftBytes = 4 * 1024 * 1024;
        private string key, path;
        private byte[] baseline;
        private FileStream lease;

        public DraftStore(string localFolder)
        {
            folder = Path.Combine(localFolder, "drafts");
        }

        public void Open(SourceFile source, bool recover = true)
        {
            Dispose();
            if (source == null) return;
            string absolute = Path.GetFullPath(Path.Combine(source.Root, source.Relative)).ToUpperInvariant();
            using (var sha = SHA256.Create())
            {
                key = BitConverter.ToString(sha.ComputeHash(Utf8.GetBytes(absolute)), 0, 16).Replace("-", "");
                baseline = sha.ComputeHash(source.Bytes);
            }
            if (!recover || !Directory.Exists(folder)) return;
            var candidates = new DirectoryInfo(folder).GetFiles(key + "-*.draft");
            Array.Sort(candidates, delegate(FileInfo a, FileInfo b) { return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc); });
            foreach (FileInfo candidate in candidates)
            {
                // Two editors can have different unsaved versions of the same file.
                // The OS releases this exclusive sidecar handle even after a process crash.
                FileStream acquired;
                try { acquired = Lock(candidate.FullName); }
                catch (IOException ex)
                {
                    int code = System.Runtime.InteropServices.Marshal.GetHRForException(ex) & 0xffff;
                    if (code == 32 || code == 33) continue;
                    throw;
                }
                if (!File.Exists(candidate.FullName)) { acquired.Dispose(); continue; }
                path = candidate.FullName;
                lease = acquired;
                break;
            }
        }

        private static FileStream Lock(string draft)
        {
            return new FileStream(Path.ChangeExtension(draft, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        public string Read(out bool diskChanged)
        {
            diskChanged = false;
            if (path == null || !File.Exists(path)) return null;
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream, Utf8))
            {
                if (reader.ReadInt32() != Format) throw new InvalidDataException("无法识别课程草稿的格式。");
                byte[] hash = reader.ReadBytes(baseline.Length);
                if (hash.Length != baseline.Length) throw new InvalidDataException("课程草稿内容不完整。");
                for (int i = 0; i < hash.Length; i++) if (hash[i] != baseline[i]) diskChanged = true;
                int count = reader.ReadInt32();
                if (count < 0 || count != stream.Length - stream.Position)
                    throw new InvalidDataException("课程草稿内容不完整。");
                if (count > MaxDraftBytes) throw new InvalidDataException("课程草稿超过 4 MiB。");
                return Utf8.GetString(reader.ReadBytes(count));
            }
        }

        public void Write(string text)
        {
            if (key == null) throw new InvalidOperationException("没有已打开的草稿文件。");
            if (Utf8.GetByteCount(text) > MaxDraftBytes) throw new IOException("草稿超过 4 MiB，当前编辑仍保留在工作台。");
            if (lease == null)
            {
                Directory.CreateDirectory(folder);
                string next = Path.Combine(folder, key + "-" + Guid.NewGuid().ToString("N") + ".draft");
                lease = Lock(next);
                path = next;
            }
            byte[] bytes = Utf8.GetBytes(text);
            string temporary = Path.ChangeExtension(path, ".tmp");
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(Format);
                writer.Write(baseline);
                writer.Write(bytes.Length);
                writer.Write(bytes);
                writer.Flush();
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }

        public void Clear()
        {
            if (lease != null)
            {
                File.Delete(path);
                File.Delete(Path.ChangeExtension(path, ".tmp"));
            }
        }

        public void Dispose()
        {
            if (lease != null)
            {
                bool removeLock = !File.Exists(path);
                lease.Dispose();
                lease = null;
                if (removeLock)
                {
                    try { File.Delete(Path.ChangeExtension(path, ".lock")); }
                    catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
            key = path = null;
            baseline = null;
        }
    }
}
