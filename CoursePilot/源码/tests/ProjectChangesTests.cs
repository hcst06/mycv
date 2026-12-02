using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Threading;

namespace CoursePilot
{
    internal static class ProjectChangesTests
    {
        static void Check(bool ok, string label) { if (!ok) throw new Exception(label); }
        static void Reject(Action attempt)
        {
            try { attempt(); }
            catch (IOException) { return; }
            catch (InvalidDataException) { return; }
            throw new Exception("应拒绝修改。");
        }

        // Hold the existing single-file writer's mutex until the other member has changed.
        // This makes an ordinary save from a second editor land between preflight and ReplaceFile.
        static void RaceSave(string app, Action operation, Func<bool> began, string foreignText)
        {
            string mutexName;
            using (var sha = SHA256.Create())
                mutexName = "Local\\CoursePilot_" + BitConverter.ToString(
                    sha.ComputeHash(Encoding.UTF8.GetBytes(app.ToUpperInvariant())), 0, 12).Replace("-", "").ToLowerInvariant();
            Exception failure = null;
            using (var gate = new Mutex(false, mutexName))
            {
                gate.WaitOne();
                var writer = new Thread(delegate() { try { operation(); } catch (Exception ex) { failure = ex; } });
                writer.Start();
                bool ready;
                try
                {
                    ready = SpinWait.SpinUntil(began, 5000);
                    if (ready) File.WriteAllText(app, foreignText);
                }
                finally { gate.ReleaseMutex(); }
                Check(writer.Join(10000), "后台写入结束");
                Check(ready && failure is IOException, "捕获外部编辑引起的冲突");
            }
        }

        static void Test(string root)
        {
            string app = Path.Combine(root, "app.py");
            string template = Path.Combine(root, "templates", "pages", "课程.html");
            File.WriteAllText(app, "old\r\n", new UTF8Encoding(true));
            byte[] before = File.ReadAllBytes(app);
            var original = ProjectFiles.Read(root, "app.py");
            var update = new ProjectChange("app.py", original, "new\n");
            var create = new ProjectChange("templates/pages/课程.html", null, "<h1>你好</h1>");
            var batch = new List<ProjectChange> { update, create };
            var group = ProjectChanges.Apply(root, batch);
            Check(group.Count == 2 && group.Paths.Count == 2, "文件数量");
            Check(File.ReadAllText(app) == "new\r\n" && File.ReadAllText(template) == create.Text, "跨文件写入");
            Check(File.ReadAllBytes(app)[0] == 0xef, "原始编码");
            File.AppendAllText(template, "外部编辑");
            Reject(group.Undo);
            Check(File.ReadAllText(app) == "new\r\n" && File.ReadAllText(template).EndsWith("外部编辑"), "撤销冲突保持原状");
            File.WriteAllBytes(template, create.Written.Bytes);
            string unrelated = Path.Combine(root, "templates", "other.html");
            File.WriteAllText(unrelated, "同学新增的文件");
            group.Undo();
            Check(ProjectFiles.Same(before, File.ReadAllBytes(app)) && !File.Exists(template), "完整撤销");
            Check(File.Exists(unrelated) && !Directory.Exists(Path.GetDirectoryName(template)), "撤销只清理此次创建的空目录");
            File.WriteAllText(app, "other");
            Reject(delegate { ProjectChanges.Apply(root, new[] { create, update }); });
            Check(!File.Exists(template) && File.ReadAllText(app) == "other", "先验证所有快照");
            File.WriteAllBytes(app, before);
            Reject(delegate { ProjectChanges.Apply(root, new[] { update, new ProjectChange("app.py", null, "a") }); });
            Reject(delegate { ProjectChanges.Apply(root, new[] { new ProjectChange("app.py", null, "a") }); });
            Reject(delegate { ProjectChanges.Apply(root, new[] { create, new ProjectChange("templates/pages/课程.html/a.py", null, "a") }); });
            foreach (var path in new[] { "../bad.py", "/bad.py", "C:bad.py", ".git/x.py", "CON.py", "a../NUL.txt", "runtime/foo.py", "folder//file.py" })
                Reject(delegate { new ProjectChange(path, null, "text"); });
            RaceSave(app, delegate { ProjectChanges.Apply(root, new[] { create, update }); },
                delegate { return File.Exists(template); }, "另外保存");
            Check(!File.Exists(template) && File.ReadAllText(app) == "另外保存", "写入途中发生冲突后撤销之前的新文件");
            File.WriteAllBytes(app, before);
            var second = ProjectChanges.Apply(root, batch);
            RaceSave(app, second.Undo, delegate { return !File.Exists(template); }, "撤销时另外保存");
            Check(File.ReadAllText(app) == "撤销时另外保存" && File.ReadAllText(template) == create.Text, "撤销失败后恢复之前移除的文件");
            File.WriteAllBytes(app, update.Written.Bytes);
            second.Undo();
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                // Readers can allow preflight reads while denying replacement during the second write.
                using (File.Open(app, FileMode.Open, FileAccess.Read, FileShare.Read))
                    Reject(delegate { ProjectChanges.Apply(root, new[] { create, update }); });
                Check(!File.Exists(template) && ProjectFiles.Same(before, File.ReadAllBytes(app)), "回滚部分写入");
            }
        }

        public static int Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "CoursePilot-changes-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try { Test(root); Console.WriteLine("Project changes tests passed."); return 0; }
            finally { Directory.Delete(root, true); }
        }
    }
}
