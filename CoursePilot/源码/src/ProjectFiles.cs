using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace CoursePilot
{
    internal sealed class SourceFile
    {
        public readonly string Root, Relative, Text;
        internal readonly byte[] Bytes, Preamble;
        internal readonly Encoding Encoding;

        internal SourceFile(string root, string relative, string text, byte[] bytes, byte[] preamble, Encoding encoding)
        {
            Root = root;
            Relative = relative;
            Text = text;
            Bytes = bytes;
            Preamble = preamble;
            Encoding = encoding;
        }
    }

    internal static partial class ProjectFiles
    {
        internal const int MaxFileBytes = 256 * 1024;
        private const string BackupDirectory = ".coursepilot-backups";
        private static readonly HashSet<string> IgnoredDirectories = Words(
            "bin obj build dist out target Debug Release x64 x86 packages node_modules vendor bower_components " +
            "coverage venv env __pycache__ site-packages TestResults App_Data private credentials secrets");
        private static readonly HashSet<string> Extensions = Words(
            ".c .cc .cpp .cxx .h .hpp .hxx .cs .csx .vb .bas .frm .vbs .fs .fsx .java .kt .kts .py .pyw .pyi .ipynb " +
            ".js .jsx .mjs .cjs .ts .tsx .vue .svelte .html .htm .css .scss .less .xml .xaml .axaml .resx .ui " +
            ".cshtml .vbhtml .razor .aspx .ascx .master .asmx .ashx .jsp .php .go .rs .rb .lua .pas .sql .ps1 .sh " +
            ".bat .cmd .sln .slnx .csproj .vbproj .fsproj .vcproj .vcxproj .props .targets .gradle .cmake .mk " +
            ".json .yaml .yml .toml .ini .cfg .config .properties .md .txt");
        // These common project resources can be organized in the tree, but are never editable AI inputs.
        private static readonly HashSet<string> AssetExtensions = Words(
            ".png .jpg .jpeg .gif .webp .bmp .ico .svg .pdf .csv .tsv .woff .woff2 .ttf .otf .mp3 .wav .ogg .mp4 .webm");
        private static readonly HashSet<string> NamedFiles = Words("Makefile Dockerfile Rakefile Gemfile Procfile");
        private static readonly HashSet<string> IgnoredFiles = Words(
            "package-lock.json yarn.lock pnpm-lock.yaml composer.lock poetry.lock Pipfile.lock " +
            "web.config app.config local.settings.json launchsettings.json settings.local.json service-account.json " +
            "auth.json oauth.json token.json tokens.json key.json keys.json key.txt keys.txt token.txt tokens.txt");

        private static HashSet<string> Words(string words)
        {
            return new HashSet<string>(words.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries),
                                       StringComparer.OrdinalIgnoreCase);
        }

        private static bool PrivateName(string name)
        {
            string lower = name.ToLowerInvariant();
            if (lower.StartsWith(".", StringComparison.Ordinal) || lower.StartsWith("id_rsa", StringComparison.Ordinal) ||
                lower.StartsWith("id_ed25519", StringComparison.Ordinal) || lower.StartsWith("appsettings", StringComparison.Ordinal))
                return true;
            foreach (string marker in PrivateMarkers)
                if (lower.Contains(marker)) return true;
            return false;
        }

        private static readonly string[] PrivateMarkers = {
            "credential", "secret", "password", "passwd", "privatekey", "private-key", "private_key",
            "apikey", "api_key", "api-key", "api key", "private key", "access_token", "access-token",
            "密钥", "秘钥", "密码", "令牌", "校园大模型配置说明"
        };

        internal static bool SafeDirectory(string name)
        {
            return !PrivateName(name) && !IgnoredDirectories.Contains(name);
        }

        internal static bool SafeFile(string name)
        {
            return !PrivateName(name) && !IgnoredFiles.Contains(name) &&
                   !name.EndsWith(".min.js", StringComparison.OrdinalIgnoreCase) &&
                   !name.EndsWith(".min.css", StringComparison.OrdinalIgnoreCase) &&
                   (Extensions.Contains(Path.GetExtension(name)) || NamedFiles.Contains(name));
        }

        internal static bool AssetFile(string name)
        {
            return !PrivateName(name) && !IgnoredFiles.Contains(name) && AssetExtensions.Contains(Path.GetExtension(name));
        }

        private static bool IsLink(FileAttributes attributes)
        {
            return (attributes & FileAttributes.ReparsePoint) != 0;
        }

        private static void RequireOrdinary(string path)
        {
            if (IsLink(File.GetAttributes(path))) throw new IOException("无法访问链接或重解析点。");
        }

        internal static string RootPath(string root)
        {
            if (String.IsNullOrWhiteSpace(root)) throw new ArgumentException("请选择项目目录。");
            var directory = new DirectoryInfo(Path.GetFullPath(root));
            if (!directory.Exists) throw new DirectoryNotFoundException("项目目录不存在。");
            for (var current = directory; current != null; current = current.Parent)
                RequireOrdinary(current.FullName);
            string trimmed = directory.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return trimmed.Length < directory.Root.FullName.Length ? directory.Root.FullName : trimmed;
        }

        private static string Resolve(string root, string relative)
        {
            if (String.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.IndexOf(':') >= 0)
                throw new IOException("需要项目目录内的相对文件路径。");
            string[] parts = relative.Replace('/', '\\').Split('\\');
            string path = root;
            for (int i = 0; i < parts.Length; i++)
            {
                string name = parts[i];
                if (String.IsNullOrWhiteSpace(name) || name.EndsWith(".", StringComparison.Ordinal) ||
                    name.EndsWith(" ", StringComparison.Ordinal) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    !(i == parts.Length - 1 ? SafeFile(name) : SafeDirectory(name)))
                    throw new IOException("该文件或目录不在可读取的项目源码范围内。");
                path = Path.Combine(path, name);
                RequireOrdinary(path);
            }
            return path;
        }

        public static List<string> List(string root) { return List(root, null, null); }

        public static List<string> List(string root, List<string> folderPaths) { return List(root, folderPaths, null); }

        public static List<string> List(string root, List<string> folderPaths, List<string> assetPaths)
        {
            string basePath = RootPath(root);
            var result = new List<string>();
            var directories = new Stack<string>();
            directories.Push("");
            while (directories.Count > 0)
            {
                string folder = directories.Pop();
                FileSystemInfo[] entries;
                try
                {
                    string path = Path.Combine(basePath, folder);
                    RequireOrdinary(path);
                    entries = new DirectoryInfo(path).GetFileSystemInfos();
                }
                catch (UnauthorizedAccessException) { if (folder.Length == 0) throw; else continue; }
                catch (IOException) { if (folder.Length == 0) throw; else continue; }
                foreach (FileSystemInfo entry in entries)
                {
                    try
                    {
                        if ((entry.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0) continue;
                        string relative = Path.Combine(folder, entry.Name);
                        if (entry is DirectoryInfo)
                        {
                            if (SafeDirectory(entry.Name))
                            {
                                directories.Push(relative);
                                if (folderPaths != null) folderPaths.Add(relative);
                            }
                        }
                        else if (SafeFile(entry.Name) && ((FileInfo)entry).Length <= MaxFileBytes)
                            result.Add(relative);
                        else if (assetPaths != null && AssetFile(entry.Name)) assetPaths.Add(relative);
                    }
                    catch (UnauthorizedAccessException) { }
                    catch (IOException) { }
                }
            }
            if (folderPaths != null) folderPaths.Sort(StringComparer.OrdinalIgnoreCase);
            if (assetPaths != null) assetPaths.Sort(StringComparer.OrdinalIgnoreCase);
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        private static byte[] ReadBytes(Stream input)
        {
            if (input.Length > MaxFileBytes) throw new IOException("单个代码文件上限为 256 KiB。");
            byte[] bytes = new byte[(int)input.Length];
            for (int offset = 0; offset < bytes.Length;)
            {
                int count = input.Read(bytes, offset, bytes.Length - offset);
                if (count == 0) throw new IOException("文件在读取期间发生变化。");
                offset += count;
            }
            if (input.ReadByte() != -1) throw new IOException("文件在读取期间发生变化。");
            return bytes;
        }

        internal static bool Same(byte[] first, byte[] second)
        {
            if (first.Length != second.Length) return false;
            for (int i = 0; i < first.Length; i++) if (first[i] != second[i]) return false;
            return true;
        }

        private static void ValidateText(string text)
        {
            foreach (char c in text)
                if (c < ' ' && c != '\r' && c != '\n' && c != '\t' && c != '\f')
                    throw new InvalidDataException("该文件含有二进制控制字符。");
        }

        public static SourceFile Read(string root, string relative)
        {
            string basePath = RootPath(root);
            string path = Resolve(basePath, relative);
            byte[] bytes;
            using (var stream = File.OpenRead(path)) bytes = ReadBytes(stream);
            int skip = 0;
            Encoding encoding = new UTF8Encoding(false, true);
            if (bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf)
                skip = 3;
            else if (bytes.Length >= 2 && ((bytes[0] == 0xff && bytes[1] == 0xfe) ||
                                            (bytes[0] == 0xfe && bytes[1] == 0xff)))
            {
                encoding = new UnicodeEncoding(bytes[0] == 0xfe, false, true);
                skip = 2;
            }
            else if (bytes.Length >= 4 && bytes.Length % 2 == 0)
            {
                int evenZero = 0, oddZero = 0, pairs = Math.Min(bytes.Length / 2, 4096);
                for (int i = 0; i < pairs; i++)
                {
                    if (bytes[2 * i] == 0) evenZero++;
                    if (bytes[2 * i + 1] == 0) oddZero++;
                }
                if (evenZero == 0 && oddZero * 4 >= pairs) encoding = new UnicodeEncoding(false, false, true);
                if (oddZero == 0 && evenZero * 4 >= pairs) encoding = new UnicodeEncoding(true, false, true);
            }
            string text;
            try { text = encoding.GetString(bytes, skip, bytes.Length - skip); }
            catch (DecoderFallbackException)
            {
                if (skip != 0 || encoding.CodePage != 65001) throw new InvalidDataException("文件编码内容不完整。");
                encoding = Encoding.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                try { text = encoding.GetString(bytes); }
                catch (DecoderFallbackException) { throw new InvalidDataException("无法按 UTF-8、UTF-16 或 GBK 读取文件。"); }
            }
            ValidateText(text);
            byte[] preamble = new byte[skip];
            Buffer.BlockCopy(bytes, 0, preamble, 0, skip);
            var source = new SourceFile(basePath, relative.Replace('/', '\\'), text, bytes, preamble, encoding);
            if (!Same(bytes, Encode(source, text))) throw new InvalidDataException("无法无损保留此文件的编码。");
            return source;
        }

        internal static byte[] Encode(SourceFile source, string text)
        {
            try
            {
                int byteCount = source.Encoding.GetByteCount(text);
                if (byteCount + source.Preamble.Length > MaxFileBytes) throw new IOException("修改结果超过 256 KiB。");
                var bytes = new byte[byteCount + source.Preamble.Length];
                Buffer.BlockCopy(source.Preamble, 0, bytes, 0, source.Preamble.Length);
                source.Encoding.GetBytes(text, 0, text.Length, bytes, source.Preamble.Length);
                return bytes;
            }
            catch (EncoderFallbackException) { throw new InvalidDataException("原文件编码无法表示建议中的部分字符。"); }
        }

        private static List<string> Endings(string text)
        {
            var endings = new List<string>();
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') endings.Add("\n");
                else if (text[i] == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n') { endings.Add("\r\n"); i++; }
                    else endings.Add("\r");
                }
            }
            return endings;
        }

        public static string Prepare(SourceFile original, string proposed)
        {
            return Prepare(original, proposed, true);
        }

        public static string PrepareManual(SourceFile original, string proposed)
        {
            return Prepare(original, proposed, false);
        }

        private static string Prepare(SourceFile original, string proposed, bool preserveFinalBreak)
        {
            if (proposed == null) throw new ArgumentNullException("proposed");
            if (proposed.Length > MaxFileBytes) throw new IOException("修改结果超过 256 KiB。");
            ValidateText(proposed);
            if (original.Text == proposed || proposed.Length == 0) return proposed;
            var endings = Endings(original.Text);
            string[] oldLines = Diff.Lines(original.Text), newLines = Diff.Lines(proposed);
            var counts = new Dictionary<string, int>();
            string primary = Environment.NewLine;
            int most = 0;
            foreach (string ending in endings)
            {
                int n;
                counts.TryGetValue(ending, out n);
                counts[ending] = n + 1;
                if (n + 1 > most) { primary = ending; most = n + 1; }
            }
            bool finalBreak = preserveFinalBreak && oldLines.Length > 0 ? endings.Count == oldLines.Length :
                              proposed.EndsWith("\n", StringComparison.Ordinal) || proposed.EndsWith("\r", StringComparison.Ordinal);
            int outputLines = newLines.Length;
            if (!finalBreak)
                while (outputLines > 0 && newLines[outputLines - 1].Length == 0) outputLines--;
            var selected = new string[newLines.Length];
            if (counts.Count > 1)
            {
                var replaced = new Queue<int>();
                foreach (var edit in Diff.Compare(oldLines, newLines))
                {
                    if (edit.Kind == '-') { replaced.Enqueue(edit.OldIndex); continue; }
                    int oldIndex;
                    if (edit.Kind == ' ') { oldIndex = edit.OldIndex; replaced.Clear(); }
                    else oldIndex = replaced.Count == 0 ? -1 : replaced.Dequeue();
                    if (oldIndex >= 0 && oldIndex < endings.Count) selected[edit.NewIndex] = endings[oldIndex];
                }
            }
            var result = new StringBuilder(proposed.Length);
            for (int i = 0; i < outputLines; i++)
            {
                result.Append(newLines[i]);
                if (i < outputLines - 1 || finalBreak) result.Append(selected[i] ?? primary);
            }
            return result.ToString();
        }

        private static string Digest(byte[] data)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(data), 0, 12).Replace("-", "").ToLowerInvariant();
        }

        private static string TargetId(string relative)
        {
            return Digest(Encoding.UTF8.GetBytes(relative.ToUpperInvariant()));
        }

        private static string BackupStamp(string nonce, string relative, byte[] before, byte[] after)
        {
            string value = nonce + "." + TargetId(relative) + "." + Digest(before) + "." + Digest(after);
            return Digest(Encoding.UTF8.GetBytes(value));
        }

        private static string BackupPath(string folder, string name)
        {
            string path = Path.Combine(folder, name);
            if (path.Length > 259) throw ShorterPathRequired();
            return path;
        }

        private static PathTooLongException ShorterPathRequired()
        {
            return new PathTooLongException("备份路径超过旧版 Windows 的长度限制。请将项目移到较短的位置（例如 D:\\课设），重新打开后再操作。");
        }

        internal static string Backups(string root)
        {
            string folder = Path.Combine(root, BackupDirectory);
            if (folder.Length > 247) throw ShorterPathRequired();
            Directory.CreateDirectory(folder);
            RequireOrdinary(folder);
            return folder;
        }

        private static void WriteNew(string path, byte[] bytes, ref bool owned)
        {
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                owned = true;
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
        }

        private static void RemoveTemporary(string path)
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private static void Replace(SourceFile expected, byte[] contents, string backup)
        {
            string path = Resolve(RootPath(expected.Root), expected.Relative);
            string folder = Path.GetDirectoryName(backup);
            string temporary = BackupPath(folder, Path.GetRandomFileName());
            using (var mutex = new Mutex(false, "Local\\CoursePilot_" + Digest(Encoding.UTF8.GetBytes(path.ToUpperInvariant()))))
            {
                bool acquired;
                try { acquired = mutex.WaitOne(10000); } catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) throw new IOException("其他操作正在修改此文件，请稍后重试。");
                bool ownTemporary = false;
                try
                {
                    if (File.Exists(backup)) throw new IOException("备份名称已被占用，请重试。");
                    WriteNew(temporary, contents, ref ownTemporary);
                    using (var current = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    {
                        if (!Same(expected.Bytes, ReadBytes(current)))
                            throw new IOException("磁盘上的文件已变化。请重新读取后再操作。");
                        // ReplaceFile keeps the displaced file as a backup in the same operation.
                        File.Replace(temporary, path, backup);
                        ownTemporary = false;
                    }
                    if (!Same(expected.Bytes, File.ReadAllBytes(backup)))
                    {
                        // A different process can rename over a shared-delete handle. Keep its displaced bytes
                        // and put them back only while the target still has the bytes we just supplied.
                        using (var current = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                        {
                            if (Same(contents, ReadBytes(current)))
                            {
                                File.Copy(backup, temporary);
                                ownTemporary = true;
                                string racedCopy = BackupPath(folder, Path.GetRandomFileName());
                                File.Replace(temporary, path, racedCopy);
                                ownTemporary = false;
                            }
                        }
                        throw new IOException("文件被其他程序同时替换，冲突备份位于 " + backup);
                    }
                }
                finally
                {
                    if (ownTemporary) RemoveTemporary(temporary);
                    mutex.ReleaseMutex();
                }
            }
        }

        public static string Apply(SourceFile original, string proposed)
        {
            return ApplyPrepared(original, Prepare(original, proposed));
        }

        public static string ApplyPrepared(SourceFile original, string ready)
        {
            ValidateText(ready);
            byte[] contents = Encode(original, ready);
            if (Same(contents, original.Bytes)) throw new InvalidOperationException("文件内容没有变化。");
            string folder = Backups(RootPath(original.Root));
            string nonce = Guid.NewGuid().ToString("N").Substring(0, 12);
            string name = nonce + "." + BackupStamp(nonce, original.Relative, original.Bytes, contents) + ".bak";
            string backup = BackupPath(folder, name);
            Replace(original, contents, backup);
            return backup;
        }

        public static void Restore(SourceFile applied, string backupPath)
        {
            string folder = Backups(RootPath(applied.Root));
            string path = Path.GetFullPath(backupPath);
            if (!String.Equals(Path.GetDirectoryName(path), folder, StringComparison.OrdinalIgnoreCase))
                throw new IOException("备份路径不属于当前项目。");
            string[] parts = Path.GetFileName(path).Split('.');
            RequireOrdinary(path);
            byte[] bytes;
            using (var stream = File.OpenRead(path)) bytes = ReadBytes(stream);
            bool verified = parts.Length == 3 && parts[2] == "bak" &&
                            parts[1] == BackupStamp(parts[0], applied.Relative, bytes, applied.Bytes);
            if (parts.Length == 5 && parts[4] == "bak")
                verified = parts[1] == TargetId(applied.Relative) && parts[2] == Digest(bytes) && parts[3] == Digest(applied.Bytes);
            if (!verified) throw new IOException("文件或备份版本不匹配，无法撤销。");
            string displaced = BackupPath(folder, Path.GetRandomFileName());
            Replace(applied, bytes, displaced);
            RemoveTemporary(displaced);
        }
    }
}
