using System;
using System.IO;
using System.Text;

namespace CoursePilot
{
    internal static class DraftStoreTests
    {
        private static SourceFile Source(string folder, string text)
        {
            return new SourceFile(folder, "main.py", text, Encoding.UTF8.GetBytes(text), new byte[0], Encoding.UTF8);
        }

        private static void Expect(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void Main()
        {
            string stage = Path.Combine(Path.GetTempPath(), "CoursePilot-draft-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                var source = Source(Path.Combine(stage, "甲"), "初稿");
                bool changed;
                using (var first = new DraftStore(stage))
                using (var second = new DraftStore(stage))
                {
                    first.Open(source);
                    Expect(first.Read(out changed) == null, "new file should have no draft");
                    first.Write("首次写入");
                    first.Write("学生甲\n");
                    second.Open(source);
                    Expect(second.Read(out changed) == null, "another active editor owns this draft");
                    second.Write("学生乙");
                    first.Open(null);
                    using (var reopened = new DraftStore(stage))
                    {
                        reopened.Open(Source(Path.Combine(stage, "乙"), "初稿"));
                        Expect(reopened.Read(out changed) == null, "equal relative paths in different projects must be independent");
                        reopened.Open(Source(source.Root, "外部修改"));
                        Expect(reopened.Read(out changed) == "学生甲\n" && changed, "recover exact contents and flag external changes");
                        reopened.Clear();
                        Expect(reopened.Read(out changed) == null, "discard should clear this version");
                    }
                    Expect(second.Read(out changed) == "学生乙" && !changed, "discard must preserve the second editor's draft");
                }
                using (var last = new DraftStore(stage))
                {
                    last.Open(source, false);
                    Expect(last.Read(out changed) == null, "save must not claim old versions belonging to another session");
                    last.Open(source);
                    Expect(last.Read(out changed) == "学生乙" && !changed, "unclaimed second version should remain recoverable");
                    last.Write("");
                    Expect(last.Read(out changed) == "", "an intentionally empty draft must survive");
                    bool rejected = false;
                    try { last.Write(new string('x', 4 * 1024 * 1024 + 1)); }
                    catch (IOException) { rejected = true; }
                    Expect(rejected && last.Read(out changed) == "", "oversized edits must leave earlier recovery data intact");
                    last.Clear();
                }
                Expect(Directory.GetFiles(Path.Combine(stage, "drafts")).Length == 0, "cleanly closed drafts should leave no files");
                Console.WriteLine("Draft recovery tests passed.");
            }
            finally { Directory.Delete(stage, true); }
        }
    }
}
