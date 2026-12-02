using System;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

namespace CoursePilot
{
    internal class ProjectContextTests
    {
        static void Check(bool result, string message)
        {
            if (!result) throw new Exception(message);
        }

        static void Rejected(Action work, string message)
        {
            try { work(); }
            catch (FormatException) { return; }
            catch (IOException) { return; }
            throw new Exception(message);
        }

        static object Change(string action, string path, string content)
        {
            return new { action = action, path = path, content = content };
        }

        static string Reply(params object[] changes)
        {
            return new JavaScriptSerializer().Serialize(new { summary = "添加实际功能", changes = changes });
        }

        static void Write(string root, string path, string content)
        {
            var target = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.WriteAllText(target, content);
        }

        public static int Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "coursepilot-context-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                Write(root, "app.py", "from flask import Flask\n");
                Write(root, "templates/index.html", "<main>Hello</main>\n");
                Write(root, "large.py", new String('x', 55000));
                Write(root, "massive.txt", new String('y', 300000));
                Write(root, "runtime/deep/helper.py", "NEVER_SEND_A");
                Write(root, "campus.config.json", "NEVER_SEND_B");
                Write(root, ".env", "NEVER_SEND_C");
                Write(root, "sample.py", "API_KEY = 'synthetic_test_fixture'\n");
                Write(root, "static/js/main.a1b2c3d4.js", "NEVER_SEND_D");
                var context = ProjectContext.Build(root, "templates/index.html", "给主页加按钮", "", true, CancellationToken.None);
                Check(context.Prompt.Contains("from flask") && context.Prompt.Contains("Hello"), "missing project contents");
                Check(!context.Prompt.Contains("NEVER_SEND") && !context.Prompt.Contains("synthetic_test_fixture"), "private contents exposed");
                Check(context.DisplayInventory.Contains("全文  templates/index.html") && context.DisplayInventory.Contains("节选  large.py")
                    && context.DisplayInventory.Contains("仅路径  massive.txt") && !context.DisplayInventory.Contains("sample.py"), "incorrect inventory");
                var answer = context.Parse(Reply(Change("edit", "templates/index.html", "<button>Hello</button>\n"),
                                                Change("create", "static/new.js", "alert('Hello');")));
                Check(answer.Changes.Count == 2 && answer.Changes[0].Original.Text.Contains("<main>") && answer.Changes[1].IsNew, "missing baseline or creation");
                Check(!File.Exists(Path.Combine(root, "static/new.js")), "parse wrote a file");
                var applied = ProjectChanges.Apply(root, answer.Changes);
                Check(File.ReadAllText(Path.Combine(root, "templates/index.html")).Contains("<button>") &&
                    File.Exists(Path.Combine(root, "static/new.js")), "proposal failed to apply");
                applied.Undo();
                Check(File.ReadAllText(Path.Combine(root, "templates/index.html")).Contains("<main>") &&
                    !File.Exists(Path.Combine(root, "static/new.js")), "group undo failed");
                Check(context.Parse(Reply()).Changes.Count == 0 && context.Parse("自然语言答复").Changes.Count == 0, "question produced an edit");
                Rejected(delegate { context.Parse(Reply(Change("edit", "large.py", "fragment"))); }, "excerpt edit accepted");
                Rejected(delegate { context.Parse(Reply(Change("edit", "massive.txt", "fragment"))); }, "path-only edit accepted");
                Rejected(delegate { context.Parse(Reply(Change("edit", "sample.py", "secret"))); }, "unseen private edit accepted");
                Rejected(delegate { context.Parse(Reply(Change("create", "../outside.py", "no"))); }, "escaped project");
                Rejected(delegate { context.Parse(Reply(Change("create", "runtime/foo.py", "no"))); }, "created runtime file");
                Rejected(delegate { context.Parse(Reply(Change("edit", "app.py", "first"), Change("edit", "APP.PY", "second"))); }, "duplicate edits");
                Rejected(delegate { context.Parse(Reply(Change("create", "new.py", "a"), Change("create", "new.py/nested.py", "b"))); }, "path collision");
                File.Delete(Path.Combine(root, "large.py"));
                Rejected(delegate { context.Parse(Reply(Change("create", "large.py", "new"))); }, "overrode snapshot");
                File.WriteAllText(Path.Combine(root, "arrived.py"), "later");
                Rejected(delegate { context.Parse(Reply(Change("create", "arrived.py", "other"))); }, "overrode existing file");
                var canceled = new CancellationTokenSource();
                canceled.Cancel();
                bool cancellationObserved = false;
                try { ProjectContext.Build(root, "", "阅读项目", "", true, canceled.Token); }
                catch (OperationCanceledException) { cancellationObserved = true; }
                Check(cancellationObserved, "cancellation was ignored");
                for (int i = 0; i < 410; i++) Write(root, "crowded/file" + i + ".py", "x");
                Write(root, "z/selected.py", "ACTIVE_CONTEXT");
                var crowded = ProjectContext.Build(root, "z/selected.py", "看项目", "", true, CancellationToken.None);
                Check(crowded.Coverage.Contains("部分目录未列全") && crowded.Prompt.Contains("ACTIVE_CONTEXT"), "truncated directory lost active file");
                Console.WriteLine("Project context tests passed.");
                return 0;
            }
            finally { Directory.Delete(root, true); }
        }
    }
}
