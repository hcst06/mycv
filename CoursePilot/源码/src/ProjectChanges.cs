using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace CoursePilot
{
    internal sealed class ProjectChange
    {
        public readonly string Relative;
        public readonly SourceFile Original;
        public readonly string Text;
        internal readonly SourceFile Written;

        public bool IsNew { get { return Original == null; } }

        public ProjectChange(string relative, SourceFile original, string proposed)
        {
            Relative = ProjectChanges.NormalizeRelative(relative);
            if (original != null && !String.Equals(Relative, original.Relative, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("修改路径与原始快照不一致。");
            Original = original;
            var format = original ?? new SourceFile("", Relative, "", new byte[0], new byte[0], new UTF8Encoding(false, true));
            Text = original == null ? ProjectFiles.PrepareManual(format, proposed) : ProjectFiles.Prepare(original, proposed);
            Written = new SourceFile(format.Root, Relative, Text, ProjectFiles.Encode(format, Text), format.Preamble, format.Encoding);
        }

        internal SourceFile ExpectedAfter(string root)
        {
            return IsNew ? new SourceFile(root, Relative, Text, Written.Bytes, Written.Preamble, Written.Encoding) : Written;
        }
    }

    internal sealed class AppliedProjectChanges
    {
        internal readonly string Root;
        internal readonly List<ProjectChange> Changes;
        internal readonly Dictionary<string, string> Backups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> NewFolders = new List<string>();
        internal bool Undone;

        internal AppliedProjectChanges(string root, List<ProjectChange> changes) { Root = root; Changes = changes; }
        public int Count { get { return Changes.Count; } }
        public List<string> Paths { get { return Changes.ConvertAll(delegate(ProjectChange item) { return item.Relative; }); } }
        public void Undo() { ProjectChanges.Undo(this); }
    }

    internal static class ProjectChanges
    {
        private static readonly char[] BadCharacters = { '<', '>', ':', '"', '|', '?', '*' };
        private static readonly HashSet<string> Devices = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$" };

        internal static string NormalizeRelative(string relative)
        {
            if (String.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Length > 255)
                throw new IOException("请为项目修改指定有效的项目内相对路径。");
            string[] parts = relative.Replace('/', '\\').Split('\\');
            for (int i = 0; i < parts.Length; ++i)
            {
                string part = parts[i], device = part.Split('.')[0].TrimEnd(' ');
                bool numberedDevice = device.Length == 4 && "123456789¹²³".IndexOf(device[3]) >= 0 &&
                    (device.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || device.StartsWith("LPT", StringComparison.OrdinalIgnoreCase));
                bool file = i == parts.Length - 1;
                if (String.IsNullOrWhiteSpace(part) || part.EndsWith(".", StringComparison.Ordinal) ||
                    part.EndsWith(" ", StringComparison.Ordinal) || part.IndexOfAny(BadCharacters) >= 0 ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Devices.Contains(device) || numberedDevice ||
                    Array.Exists(part.ToCharArray(), Char.IsControl) ||
                    !(file ? ProjectFiles.SafeFile(part) : ProjectFiles.SafeDirectory(part)) ||
                    (!file && part.Equals("runtime", StringComparison.OrdinalIgnoreCase)) ||
                    (file && (part.Equals("project_context.md", StringComparison.OrdinalIgnoreCase) ||
                              part.Equals("campus.config.json", StringComparison.OrdinalIgnoreCase) ||
                              part.Equals("pack_context.py", StringComparison.OrdinalIgnoreCase))))
                    throw new IOException("路径超出可编辑的项目源码范围：" + relative);
            }
            return String.Join("\\", parts);
        }

        private static bool TryAttributes(string path, out FileAttributes attributes)
        {
            try { attributes = File.GetAttributes(path); }
            catch (FileNotFoundException) { attributes = 0; return false; }
            catch (DirectoryNotFoundException) { attributes = 0; return false; }
            if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("不支持修改链接：" + path);
            return true;
        }

        internal static string ValidateNew(string root, string relative)
        {
            string path = ProjectFiles.RootPath(root);
            string[] parts = NormalizeRelative(relative).Split('\\');
            for (int i = 0; i < parts.Length; i++)
            {
                path = Path.Combine(path, parts[i]);
                FileAttributes attr;
                if (TryAttributes(path, out attr) && (i == parts.Length - 1 || (attr & FileAttributes.Directory) == 0))
                    throw new IOException("新文件路径已被占用：" + relative);
            }
            return path;
        }

        private static void CheckSnapshot(string root, SourceFile expected)
        {
            var current = ProjectFiles.Read(root, expected.Relative);
            if (!ProjectFiles.Same(current.Bytes, expected.Bytes))
                throw new IOException("文件已被修改，请重新生成建议：" + expected.Relative);
        }

        private static void WithLock(string root, Action work)
        {
            byte[] name;
            using (var sha = SHA256.Create()) name = sha.ComputeHash(Encoding.UTF8.GetBytes(root.ToUpperInvariant()));
            using (var mutex = new Mutex(false, "Local\\CoursePilot_Project_" + BitConverter.ToString(name, 0, 16)))
            {
                bool held;
                try { held = mutex.WaitOne(10000); } catch (AbandonedMutexException) { held = true; }
                if (!held) throw new IOException("其他项目修改正在写入，请稍后重试。");
                try { work(); } finally { mutex.ReleaseMutex(); }
            }
        }

        public static AppliedProjectChanges Apply(string root, IList<ProjectChange> changes)
        {
            root = ProjectFiles.RootPath(root);
            if (changes == null || changes.Count == 0) throw new InvalidOperationException("没有需要写入的项目修改。");
            var prepared = new List<ProjectChange>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ProjectChange item in changes)
            {
                if (item == null || !names.Add(item.Relative)) throw new InvalidDataException("项目修改包含重复或空路径。");
                if (!item.IsNew && !String.Equals(root, item.Original.Root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("修改快照来自其他项目：" + item.Relative);
                if (item.IsNew || !ProjectFiles.Same(item.Original.Bytes, item.Written.Bytes)) prepared.Add(item);
            }
            if (prepared.Count == 0) throw new InvalidOperationException("文件内容没有变化。");
            foreach (var item in prepared)
            {
                int separator = item.Relative.IndexOf('\\');
                while (separator >= 0)
                {
                    if (names.Contains(item.Relative.Substring(0, separator)))
                        throw new InvalidDataException("同一修改不能同时将路径用作文件和文件夹：" + item.Relative);
                    separator = item.Relative.IndexOf('\\', separator + 1);
                }
            }
            var group = new AppliedProjectChanges(root, prepared);
            WithLock(root, delegate {
                foreach (ProjectChange change in prepared)
                {
                    if (change.IsNew) ValidateNew(root, change.Relative);
                    else CheckSnapshot(root, change.Original);
                }
                int applied = 0;
                try { for (; applied < prepared.Count; applied++) Write(group, prepared[applied]); }
                catch (Exception error)
                {
                    var failures = new List<string>();
                    for (int i = applied - 1; i >= 0; --i)
                        try { Revert(group, prepared[i]); } catch (Exception ex) { failures.Add(prepared[i].Relative + "：" + ex.Message); }
                    CleanFolders(group);
                    if (failures.Count > 0) throw RecoveryError(error, failures);
                    throw;
                }
            });
            return group;
        }

        private static void Write(AppliedProjectChanges group, ProjectChange item)
        {
            if (item.IsNew) Create(group, item);
            else group.Backups[item.Relative] = ProjectFiles.ApplyPrepared(item.Original, item.Text);
        }

        private static void Create(AppliedProjectChanges group, ProjectChange item)
        {
            string target = ValidateNew(group.Root, item.Relative);
            string staging = ProjectFiles.Backups(group.Root), folder = group.Root;
            string[] parts = item.Relative.Split('\\');
            for (int i = 0; i < parts.Length - 1; i++)
            {
                folder = Path.Combine(folder, parts[i]);
                FileAttributes attr;
                if (!TryAttributes(folder, out attr))
                {
                    // Moving a fresh directory records ownership only when we created this exact path.
                    string pending = Path.Combine(staging, Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(pending);
                    try
                    {
                        try { Directory.Move(pending, folder); group.NewFolders.Add(folder); }
                        catch (IOException) { if (!TryAttributes(folder, out attr) || (attr & FileAttributes.Directory) == 0) throw; }
                    }
                    finally { if (Directory.Exists(pending)) Directory.Delete(pending, false); }
                }
            }
            string temporary = Path.Combine(staging, Guid.NewGuid().ToString("N") + ".tmp");
            bool ownsTemp = false;
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownsTemp = true;
                    output.Write(item.Written.Bytes, 0, item.Written.Bytes.Length);
                    output.Flush(true);
                }
                ValidateNew(group.Root, item.Relative);
                File.Move(temporary, target);
                ownsTemp = false;
            }
            finally { if (ownsTemp) File.Delete(temporary); }
        }

        private static void Revert(AppliedProjectChanges group, ProjectChange item)
        {
            SourceFile after = item.ExpectedAfter(group.Root);
            if (!item.IsNew) { ProjectFiles.Restore(after, group.Backups[item.Relative]); return; }
            CheckSnapshot(group.Root, after);
            string path = group.Root;
            foreach (string part in item.Relative.Split('\\')) path = Path.Combine(path, part);
            string displaced = Path.Combine(ProjectFiles.Backups(group.Root), Guid.NewGuid().ToString("N") + ".tmp");
            // Deny writes while checking and moving. A competing rename can still replace a shared-delete handle.
            using (var guard = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                CheckSnapshot(group.Root, after);
                File.Move(path, displaced);
            }
            try
            {
                FileAttributes attr;
                if (!TryAttributes(displaced, out attr) || !Matches(displaced, after.Bytes))
                    throw new IOException("撤销时文件被其他程序修改：" + item.Relative);
            }
            catch (Exception conflict)
            {
                try { ValidateNew(group.Root, item.Relative); File.Move(displaced, path); }
                catch (Exception restore) { throw new IOException("撤销发生冲突；请核对 " + displaced + "：" + restore.Message, conflict); }
                throw;
            }
            try { File.Delete(displaced); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private static bool Matches(string path, byte[] expected)
        {
            using (var input = File.OpenRead(path))
            {
                if (input.Length != expected.Length) return false;
                byte[] buffer = new byte[8192];
                int offset = 0, length;
                while ((length = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (length > expected.Length - offset) return false;
                    for (int i = 0; i < length; i++) if (buffer[i] != expected[offset++]) return false;
                }
                return offset == expected.Length;
            }
        }

        private static IOException RecoveryError(Exception cause, List<string> failures)
        {
            return new IOException(cause.Message + "\n有文件无法自动复原。请保留项目的 .coursepilot-backups 文件夹并核对：\n" +
                String.Join("\n", failures.ToArray()), cause);
        }

        internal static void Undo(AppliedProjectChanges group)
        {
            WithLock(group.Root, delegate {
                if (group.Undone) throw new InvalidOperationException("这组项目修改已撤销。");
                foreach (ProjectChange item in group.Changes)
                {
                    CheckSnapshot(group.Root, item.ExpectedAfter(group.Root));
                    if (!item.IsNew)
                    {
                        string backup = group.Backups[item.Relative];
                        FileAttributes attr;
                        ProjectFiles.Backups(group.Root);
                        if (!TryAttributes(backup, out attr) || !Matches(backup, item.Original.Bytes))
                            throw new IOException("原始备份已变化，无法撤销：" + item.Relative);
                    }
                }
                int i = group.Changes.Count - 1;
                try { for (; i >= 0; --i) Revert(group, group.Changes[i]); }
                catch (Exception error)
                {
                    var failures = new List<string>();
                    for (int j = i + 1; j < group.Changes.Count; ++j)
                        try { Write(group, group.Changes[j]); } catch (Exception ex) { failures.Add(group.Changes[j].Relative + "：" + ex.Message); }
                    if (failures.Count > 0) throw RecoveryError(error, failures);
                    throw;
                }
                group.Undone = true;
                CleanFolders(group);
            });
        }

        private static void CleanFolders(AppliedProjectChanges group)
        {
            for (int i = group.NewFolders.Count - 1; i >= 0; --i)
            {
                string folder = group.NewFolders[i];
                try
                {
                    // Recheck the ancestry and let the filesystem refuse non-empty directories.
                    ProjectFiles.RootPath(folder);
                    Directory.Delete(folder, false);
                }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
