using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace CoursePilot
{
    internal static class AiPermissionsTests
    {
        static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        static void Check(bool condition, string label)
        {
            if (!condition) throw new Exception(label);
        }

        static ProjectChange Edit(string path, string before, string after)
        {
            var original = new SourceFile("", path, before, Utf8.GetBytes(before), new byte[0], Utf8);
            return new ProjectChange(path, original, after);
        }

        static void Decision(AiWriteDecision expected, AiPermissionMode atRequest, AiPermissionMode current, params ProjectChange[] changes)
        {
            Check(AiPermissions.ForChanges(atRequest, current, changes) == expected, "permission mismatch: " + atRequest + " -> " + current + " expected " + expected);
        }

        static ProjectChange AddLines(string path, int lines)
        {
            var text = new StringBuilder("保持原文\n");
            for (int i = 0; i < lines; i++) text.Append("line ").Append(i).Append('\n');
            return Edit(path, "保持原文\n", text.ToString());
        }

        static void Permissions()
        {
            var safe = Edit("README.MD", "# 课程\n旧说明", "# 课程\n新说明");
            var code = Edit("app.py", "# 课程\nx=1", "# 课程\nx=2");
            var auto = AiPermissionMode.AutoReview;
            var full = AiPermissionMode.FullAccess;
            var read = AiPermissionMode.ReadOnly;
            var normal = AiPermissionMode.Default;
            foreach (AiPermissionMode first in Enum.GetValues(typeof(AiPermissionMode)))
            {
                foreach (AiPermissionMode last in Enum.GetValues(typeof(AiPermissionMode)))
                {
                    var expectedSafe = first == read || last == read ? AiWriteDecision.ApproveOnce :
                        first == normal || last == normal ? AiWriteDecision.Review : AiWriteDecision.Apply;
                    var expectedCode = first == read || last == read ? AiWriteDecision.ApproveOnce :
                        first == full && last == full ? AiWriteDecision.Apply : AiWriteDecision.Review;
                    Decision(expectedSafe, first, last, safe);
                    Decision(expectedCode, first, last, safe, code);
                }
            }
            Decision(AiWriteDecision.Review, full, (AiPermissionMode)99, safe);
            Decision(AiWriteDecision.Review, (AiPermissionMode)99, auto, safe);
            Decision(AiWriteDecision.Review, full, full);
            Decision(AiWriteDecision.Review, full, full, new ProjectChange[] { null });
            Decision(AiWriteDecision.Review, auto, auto, safe, new ProjectChange("guide.md", null, "新文档"));
            Decision(AiWriteDecision.Apply, auto, auto, AddLines("a.md", 10), AddLines("b.md", 10));
            Decision(AiWriteDecision.Review, auto, auto, AddLines("a.md", 10), AddLines("b.md", 11));
            Decision(AiWriteDecision.Apply, auto, auto, Edit("a.md", "x\n", "x\n" + new String('中', 1200)));
            Decision(AiWriteDecision.Review, auto, auto, Edit("a.md", "x\n", "x\n" + new String('中', 1201)));
            Decision(AiWriteDecision.Review, auto, auto, Edit("a.md", "header\n" + new String('a', 605), "header\n" + new String('b', 605)));
            Decision(AiWriteDecision.Review, auto, auto, Edit("a.md", "旧文\n\n", "新文\n\n"));
            Decision(AiWriteDecision.Review, auto, auto, Edit("a.md", "旧文", " "));
            Decision(AiWriteDecision.Review, auto, auto, Edit("a.md", "", "新文"));
        }

        static void Settings(string dir)
        {
            string path = Path.Combine(dir, "ai-permission.txt");
            Check(AiPermissions.Load(dir) == AiPermissionMode.Default, "missing preference");
            foreach (AiPermissionMode mode in Enum.GetValues(typeof(AiPermissionMode)))
            {
                AiPermissions.Save(dir, mode);
                Check(AiPermissions.Load(dir) == mode, "save/load mismatch: " + mode);
            }
            File.WriteAllText(path, "3");
            Check(AiPermissions.Load(dir) == AiPermissionMode.Default, "numeric input may grant FullAccess");
            File.WriteAllText(path, "Unknown");
            Check(AiPermissions.Load(dir) == AiPermissionMode.Default, "unknown mode");
            File.WriteAllBytes(path, new byte[] { 0xff, 0xff, 0xfa });
            Check(AiPermissions.Load(dir) == AiPermissionMode.Default, "invalid encoding");
            File.WriteAllText(path, "FullAccess" + new String(' ', 120));
            Check(AiPermissions.Load(dir) == AiPermissionMode.Default, "oversized file");
            bool invalidRejected = false;
            try { AiPermissions.Save(dir, (AiPermissionMode)(-1)); }
            catch (ArgumentOutOfRangeException) { invalidRejected = true; }
            Check(invalidRejected, "saved undefined mode");
            // An atomically replaced setting is always one complete value for concurrent readers.
            AiPermissions.Save(dir, AiPermissionMode.AutoReview);
            Parallel.For(0, 32, delegate(int i) {
                AiPermissions.Save(dir, i % 2 == 0 ? AiPermissionMode.ReadOnly : AiPermissionMode.AutoReview);
                var mode = AiPermissions.Load(dir);
                Check(mode == AiPermissionMode.ReadOnly || mode == AiPermissionMode.AutoReview, "torn setting");
            });
            Check(Directory.GetFiles(dir).Length == 1, "left temporary files");
        }

        public static int Main()
        {
            string dir = Path.Combine(Path.GetTempPath(), "CoursePilot-permissions-" + Guid.NewGuid().ToString("N"));
            try
            {
                Permissions();
                Settings(dir);
                Console.WriteLine("AI permission tests passed.");
                return 0;
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
