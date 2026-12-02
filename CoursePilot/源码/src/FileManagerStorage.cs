using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CoursePilot
{
    internal sealed class RemovedProjectItem
    {
        public string Relative, Payload;
        public bool Directory;
    }

    internal static partial class ProjectFiles
    {
        private const string TrashName = ".coursepilot-trash";

        private static void CheckItemName(string name, bool directory)
        {
            if (String.IsNullOrWhiteSpace(name) || name.Length > 255 || name.TrimEnd(' ', '.') != name ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.IndexOfAny("\\/:*?\"<>|".ToCharArray()) >= 0)
                throw new IOException("请填写有效的 Windows 名称，不含斜杠、冒号、结尾空格或句点。");
            foreach (char c in name) if (c < 32) throw new IOException("名称含有控制字符。");
            string device = name.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            if (device == "CON" || device == "PRN" || device == "AUX" || device == "NUL" ||
                device == "CONIN$" || device == "CONOUT$" || device.Length == 4 &&
                (device.StartsWith("COM") || device.StartsWith("LPT")) && "0123456789¹²³".IndexOf(device[3]) >= 0)
                throw new IOException("此名称是 Windows 保留设备名。");
            if (!(directory ? SafeDirectory(name) : SafeFile(name) || AssetFile(name)))
                throw new IOException(directory ? "此目录名属于项目树的排除范围。" : "请选择项目树支持的源码、文本或资源文件名。");
        }

        private static void CheckVisible(string path, bool directory)
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) != 0)
                throw new IOException("项目树无法操作隐藏、系统或链接项目。");
            if (((attributes & FileAttributes.Directory) != 0) != directory)
                throw new IOException("此项目已变更类型，请刷新文件树后重试。");
            if (!directory && !AssetFile(Path.GetFileName(path)) && new FileInfo(path).Length > MaxFileBytes)
                throw new IOException("此文件超出项目树的大小限制。");
        }

        internal static string ManagedPath(string root, string relative, bool directory)
        {
            string path = RootPath(root);
            if (directory && relative == "") return path;
            if (String.IsNullOrEmpty(relative) || Path.IsPathRooted(relative)) throw new IOException("需要项目内的相对路径。");
            string[] parts = relative.Split(new[] { '/', '\\' });
            for (int i = 0; i < parts.Length; i++)
            {
                bool partDirectory = directory || i < parts.Length - 1;
                CheckItemName(parts[i], partDirectory);
                path = Path.Combine(path, parts[i]);
                CheckVisible(path, partDirectory);
            }
            return path;
        }

        internal static string ItemDestination(string root, string parentRelative, string name, bool directory)
        {
            CheckItemName(name, directory);
            return Path.Combine(ManagedPath(root, parentRelative, true), name);
        }

        private static bool NameOccupied(string path)
        {
            try { File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { return false; }
        }

        internal static string CreateItem(string root, string parentRelative, string name, bool directory)
        {
            string destination = ItemDestination(root, parentRelative, name, directory);
            string extension = Path.GetExtension(name);
            if (!directory && AssetFile(name) && !String.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase) &&
                !String.Equals(extension, ".tsv", StringComparison.OrdinalIgnoreCase))
                throw new IOException("请从资源管理器复制已有的媒体或资源文件。新建文件支持源码、文本、CSV 和 TSV。");
            if (NameOccupied(destination)) throw new IOException("同名文件或文件夹已经存在。");
            if (directory)
            {
                // Directory.Move uses exclusive destination semantics, even if another instance creates it meanwhile.
                string temporary = Path.Combine(Path.GetDirectoryName(destination), ".coursepilot-new-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temporary);
                try { Directory.Move(temporary, destination); }
                finally { if (Directory.Exists(temporary)) Directory.Delete(temporary, false); }
            }
            else using (new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            return Path.Combine(parentRelative, name);
        }

        private static void InspectManagedTree(string folder)
        {
            var pending = new Stack<string>();
            pending.Push(folder);
            while (pending.Count > 0)
            {
                string directory = pending.Pop();
                foreach (var entry in new DirectoryInfo(directory).GetFileSystemInfos())
                {
                    bool isDirectory = (entry.Attributes & FileAttributes.Directory) != 0;
                    try { CheckItemName(entry.Name, isDirectory); CheckVisible(entry.FullName, isDirectory); }
                    catch (IOException)
                    {
                        throw new IOException("目录内含项目树未显示的项目（" + entry.Name + "）。请在资源管理器中检查后处理。");
                    }
                    if (isDirectory) pending.Push(entry.FullName);
                }
            }
        }

        private static void MoveDiskItem(string source, string destination, bool directory)
        {
            if (directory) Directory.Move(source, destination);
            else File.Move(source, destination);
        }

        internal static string MoveItem(string root, string relative, string destinationParent, string name, bool directory)
        {
            if (String.IsNullOrEmpty(relative)) throw new IOException("无法移动项目根目录。");
            string source = ManagedPath(root, relative, directory);
            string destination = ItemDestination(root, destinationParent, name, directory);
            if (!directory && AssetFile(Path.GetFileName(source)) != AssetFile(name))
                throw new IOException("资源文件与源码文件请分别保留对应的扩展名。");
            if (String.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
                throw new IOException("目标名称和位置相同。如需仅修改大小写，请先改成另一名称。");
            if (directory && destination.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("文件夹不能移入自身或其子目录。");
            if (NameOccupied(destination)) throw new IOException("目标位置已存在同名项目。");
            if (directory) InspectManagedTree(source);
            MoveDiskItem(source, destination, directory);
            return Path.Combine(destinationParent, name);
        }

        private static string TrashRoot(string root, bool create)
        {
            string path = Path.Combine(RootPath(root), TrashName);
            if (create) Directory.CreateDirectory(path);
            if (Directory.Exists(path)) RequireOrdinary(path);
            return path;
        }

        internal static RemovedProjectItem TrashItem(string root, string relative, bool directory)
        {
            if (String.IsNullOrEmpty(relative)) throw new IOException("无法移除项目根目录。");
            string source = ManagedPath(root, relative, directory);
            if (directory) InspectManagedTree(source);
            string trash = TrashRoot(root, true);
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture);
            string record = Path.Combine(trash, stamp + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(record);
            RequireOrdinary(record);
            string payload = Path.Combine(record, Path.GetFileName(source));
            string info = Path.Combine(record, ".original-path");
            using (var writer = new StreamWriter(new FileStream(info, FileMode.CreateNew, FileAccess.Write, FileShare.None), new UTF8Encoding(false)))
            {
                writer.WriteLine(directory ? "directory" : "file");
                writer.WriteLine(relative);
            }
            MoveDiskItem(source, payload, directory);
            return new RemovedProjectItem { Relative = relative, Payload = payload, Directory = directory };
        }

        private static RemovedProjectItem ReadRemoval(DirectoryInfo record)
        {
            if ((record.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            string info = Path.Combine(record.FullName, ".original-path");
            if (!File.Exists(info)) return null;
            RequireOrdinary(info);
            if (new FileInfo(info).Length > 32768) return null;
            string[] lines = File.ReadAllLines(info);
            if (lines.Length != 2 || lines[0] != "file" && lines[0] != "directory") return null;
            if (String.IsNullOrEmpty(lines[1]) || Path.IsPathRooted(lines[1])) return null;
            string[] components = lines[1].Split(new[] { '/', '\\' });
            bool directory = lines[0] == "directory";
            for (int i = 0; i < components.Length; i++) CheckItemName(components[i], directory || i < components.Length - 1);
            string payload = Path.Combine(record.FullName, components[components.Length - 1]);
            if (!(directory ? Directory.Exists(payload) : File.Exists(payload))) return null;
            CheckVisible(payload, directory);
            return new RemovedProjectItem { Relative = Path.Combine(components), Payload = payload, Directory = directory };
        }

        internal static RemovedProjectItem LastRemoval(string root)
        {
            string trash = TrashRoot(root, false);
            if (!Directory.Exists(trash)) return null;
            var records = new DirectoryInfo(trash).GetDirectories();
            Array.Sort(records, delegate(DirectoryInfo a, DirectoryInfo b) { return StringComparer.Ordinal.Compare(b.Name, a.Name); });
            foreach (var record in records)
            {
                RemovedProjectItem item;
                try { item = ReadRemoval(record); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                if (item != null) return item;
            }
            return null;
        }

        internal static void RestoreItem(string root, RemovedProjectItem item)
        {
            string trash = TrashRoot(root, false);
            var record = new DirectoryInfo(Path.GetDirectoryName(item.Payload));
            if (record.Parent == null || !String.Equals(record.Parent.FullName, trash, StringComparison.OrdinalIgnoreCase))
                throw new IOException("回收记录不属于当前项目。");
            RemovedProjectItem saved = ReadRemoval(record);
            if (saved == null || saved.Directory != item.Directory ||
                !String.Equals(saved.Relative, item.Relative, StringComparison.Ordinal) ||
                !String.Equals(saved.Payload, item.Payload, StringComparison.Ordinal)) throw new IOException("回收记录已经更改。");
            string destination = ItemDestination(root, Path.GetDirectoryName(saved.Relative) ?? "", Path.GetFileName(saved.Relative), saved.Directory);
            if (NameOccupied(destination)) throw new IOException("原位置已有同名项目，请先移开后再还原。");
            if (saved.Directory) InspectManagedTree(saved.Payload);
            MoveDiskItem(saved.Payload, destination, saved.Directory);
        }
    }
}
