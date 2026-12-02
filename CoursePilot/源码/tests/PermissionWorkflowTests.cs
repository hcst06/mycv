using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace CoursePilot
{
    internal static class PermissionWorkflowTests
    {
        const string Original = "print(1)\n", Code = "print(2)\n", Notes = "# Course notes\n";
        const string ExtraNotes = Notes + "Run the example.\n";
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        static readonly string[] Modes = { "默认权限", "自动审核", "只读", "完整访问权限" };

        static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
        internal static T Field<T>(MainWindow w, string name) { return ProjectWorkflowTests.Field<T>(w, name); }

        internal static void Confirm(MainWindow window, string title, DialogResult response, Action trigger)
        {
            ProjectWorkflowTests.WithDialog(window, title, null, trigger, response);
        }

        static void Pick(MainWindow w, string label, DialogResult confirmation)
        {
            var button = Field<Button>(w, "permissionButton");
            var menu = Field<ContextMenuStrip>(w, "permissionMenu");
            string before = button.Text;
            Check(button.Name == "aiPermissionButton" && button.TabStop && button.Enabled && button.Visible &&
                button.AccessibleRole == AccessibleRole.ButtonDropDown && button.AccessibleName.Contains(before),
                "Permission button is hidden, disabled, or missing an accessible mode label.");
            button.PerformClick();
            var options = menu.Items.OfType<ToolStripMenuItem>().ToArray();
            Check(menu.Visible && menu.Name == "aiPermissionMenu" &&
                options.Select(o => o.Text).SequenceEqual(Modes) && options.Count(o => o.Checked) == 1 &&
                options.Any(o => o.Checked && o.Text == before) &&
                options.All(o => o.AccessibleName == o.Text && !String.IsNullOrWhiteSpace(o.AccessibleDescription)),
                "The permission menu did not expose four accessible options and the current selection.");
            var choice = options.Single(o => o.Text == label);
            if (label == "完整访问权限" && before != label) Confirm(w, "启用完整访问权限", confirmation, choice.PerformClick);
            else choice.PerformClick();
            menu.Close();
            Check(button.Text == (confirmation == DialogResult.Cancel ? before : label), "Incorrect active mode after selection.");
        }

        internal static void SelectPermission(MainWindow w, string label) { Pick(w, label, DialogResult.OK); }

        // Hold the server reply until the test finishes any in-flight user actions on the UI thread.
        static void Ask(MainWindow w, TcpListener listener, string question, string reply, Action whileWaiting)
        {
            using (var received = new ManualResetEvent(false))
            using (var release = new ManualResetEvent(false))
            {
                var worker = Task.Factory.StartNew(delegate {
                    ProjectWorkflowTests.Reply(listener, delegate {
                        received.Set();
                        if (!release.WaitOne(15000)) throw new TimeoutException("Mock response was never released.");
                        return reply;
                    });
                });
                try
                {
                    Field<TextBox>(w, "question").Text = question;
                    Field<Button>(w, "submit").PerformClick();
                    ProjectWorkflowTests.WaitFor(delegate { return worker.IsFaulted || received.WaitOne(0); }, "permission test request");
                    if (worker.IsFaulted) throw worker.Exception.GetBaseException();
                    if (whileWaiting != null) whileWaiting();
                }
                finally { release.Set(); }
                ProjectWorkflowTests.WaitFor(delegate { return worker.IsCompleted && Field<CancellationTokenSource>(w, "running") == null; }, "permission test reply");
                worker.Wait();
            }
        }

        static object Edit(string path, string text) { return new { action = "edit", path = path, content = text }; }
        static string Answer(params object[] changes)
        {
            return new JavaScriptSerializer().Serialize(new { summary = "Updated the requested course files.", changes = changes });
        }

        static void Review(MainWindow w, DialogResult response, params string[] filesToApply)
        {
            var button = Field<Button>(w, "projectReview");
            Check(button.Enabled && button.Visible, "No review available: " + Field<Label>(w, "status").Text);
            ProjectWorkflowTests.WithDialog(w, "审阅项目修改", delegate(Form dialog) {
                var list = ProjectWorkflowTests.Find<CheckedListBox>(dialog, delegate(CheckedListBox c) { return true; });
                var diff = ProjectWorkflowTests.Find<RichTextBox>(dialog, delegate(RichTextBox c) { return c.AccessibleName == "所选文件逐行差异"; });
                Check(list != null && diff != null && diff.TextLength > 0, "Review did not show a file and its diff.");
                for (int i = 0; filesToApply.Length > 0 && i < list.Items.Count; i++)
                    list.SetItemChecked(i, filesToApply.Any(path => list.Items[i].ToString().EndsWith("  " + path, StringComparison.Ordinal)));
                Check(filesToApply.Length == 0 || list.CheckedItems.Count == filesToApply.Length, "Selected the wrong files.");
                var action = ProjectWorkflowTests.Find<Button>(dialog, delegate(Button b) { return b.DialogResult == response; });
                Check(action.Enabled, "Review action unavailable.");
                action.PerformClick();
            }, button.PerformClick);
        }

        static void Key(MainWindow w, Keys key)
        {
            object[] args = { Message.Create(w.Handle, 0x0100, IntPtr.Zero, IntPtr.Zero), key };
            bool handled = (bool)typeof(MainWindow).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(w, args);
            Check(handled, "Window ignored shortcut " + key);
        }

        static void Project(MainWindow w, string project, Action<string, string, Action> ask)
        {
            string app = Path.Combine(project, "app.py"), notes = Path.Combine(project, "lesson.md");
            var review = Field<Button>(w, "projectReview");
            var undo = Field<Button>(w, "projectUndo");
            var editor = Field<CodeEditor>(w, "editor").Box;
            Field<ComboBox>(w, "mode").SelectedItem = "整个项目";
            Check(Field<Button>(w, "permissionButton").Text == Modes[0], "Fresh profile did not default to review.");
            Pick(w, "完整访问权限", DialogResult.Cancel);
            ask("Revise course script", Answer(Edit("app.py", Code)), null);
            Review(w, DialogResult.Cancel);
            Check(File.ReadAllText(app) == Original && review.Enabled, "Default or canceled preview wrote to disk.");
            Review(w, DialogResult.OK);
            Check(File.ReadAllText(app) == Code, "Default review failed to apply.");
            Confirm(w, "撤销项目修改", DialogResult.OK, undo.PerformClick);

            SelectPermission(w, "只读");
            Check(!editor.ReadOnly, "Read-only AI permission blocked student editing.");
            editor.AppendText("# student\n");
            Check(Field<Button>(w, "run").Enabled && Field<Button>(w, "save").Enabled, "AI permissions disabled manual F5 or save.");
            Confirm(w, "选择运行版本", DialogResult.Cancel, delegate { Key(w, Keys.F5); });
            Confirm(w, "审阅修改", DialogResult.OK, delegate { Key(w, Keys.Control | Keys.S); });
            string manual = File.ReadAllText(app);
            Check(manual.Contains("# student"), "Student could not save their own edit in read-only mode.");
            ask("Revise script and notes", Answer(Edit("app.py", Code), Edit("lesson.md", ExtraNotes)), null);
            Check(File.ReadAllText(app) == manual && File.ReadAllText(notes) == Notes && review.Enabled, "Read-only request changed disk.");
            Confirm(w, "只读权限 · 单次写入", DialogResult.Cancel, delegate { Review(w, DialogResult.OK, "app.py"); });
            Check(File.ReadAllText(app) == manual && review.Enabled, "Declined approval was applied or discarded.");
            Confirm(w, "只读权限 · 单次写入", DialogResult.OK, delegate { Review(w, DialogResult.OK, "app.py"); });
            Check(File.ReadAllText(app) == Code && File.ReadAllText(notes) == Notes && review.Enabled, "Approval wrote an unchecked file.");
            Confirm(w, "只读权限 · 单次写入", DialogResult.Cancel, delegate { Review(w, DialogResult.OK); });
            Check(File.ReadAllText(notes) == Notes, "Approval carried over to the other file.");
            Confirm(w, "只读权限 · 单次写入", DialogResult.OK, delegate { Review(w, DialogResult.OK); });
            Confirm(w, "只读权限 · 单次撤销", DialogResult.Cancel, undo.PerformClick);
            Check(File.ReadAllText(notes) == ExtraNotes, "Declined undo changed disk.");
            Confirm(w, "只读权限 · 单次撤销", DialogResult.OK, undo.PerformClick);
            Check(File.ReadAllText(notes) == Notes, "Approved undo did not restore notes.");

            SelectPermission(w, "完整访问权限");
            ask("Update both files", Answer(Edit("app.py", manual), Edit("lesson.md", ExtraNotes)), null);
            Check(File.ReadAllText(app) == manual && File.ReadAllText(notes) == ExtraNotes &&
                !review.Enabled && undo.Enabled, "Full access failed to auto-apply the complete batch.");
            Confirm(w, "撤销项目修改", DialogResult.OK, undo.PerformClick);
            Check(File.ReadAllText(app) == Code && File.ReadAllText(notes) == Notes, "Could not undo full-access batch.");

            ask("Update two files during a student edit", Answer(Edit("app.py", Original), Edit("lesson.md", ExtraNotes)), delegate {
                editor.AppendText("# in progress");
            });
            Check(editor.Text.EndsWith("# in progress") && File.ReadAllText(app) == Code && File.ReadAllText(notes) == Notes &&
                review.Enabled, "Automatic write discarded a student draft or applied only half a batch.");
            editor.Text = Code;
            Review(w, DialogResult.OK);
            Confirm(w, "撤销项目修改", DialogResult.OK, undo.PerformClick);

            SelectPermission(w, "自动审核");
            ask("Extend course notes", Answer(Edit("lesson.md", ExtraNotes)), null);
            Check(File.ReadAllText(notes) == ExtraNotes && !review.Enabled, "Small change to existing Markdown was held.");
            ask("Change script and notes", Answer(Edit("app.py", Original), Edit("lesson.md", Notes)), null);
            Check(File.ReadAllText(app) == Code && File.ReadAllText(notes) == ExtraNotes && review.Enabled,
                "Automatic review wrote part of a batch containing code.");
            Review(w, DialogResult.OK);

            SelectPermission(w, "完整访问权限");
            ask("Delayed script change", Answer(Edit("app.py", Code)), delegate {
                SelectPermission(w, "只读");
                SelectPermission(w, "完整访问权限");
            });
            Check(File.ReadAllText(app) == Original && review.Enabled, "Re-upgrade restored the pending automatic grant.");
            Confirm(w, "只读权限 · 单次写入", DialogResult.Cancel, delegate { Review(w, DialogResult.OK); });
            Check(File.ReadAllText(app) == Original && review.Enabled, "Old request bypassed one-time approval.");
            SelectPermission(w, "默认权限");
            Console.WriteLine("PASS  Project AI permissions, accessible picker, manual save/F5, one-time authorization, automatic review, full access, batch undo and in-flight revocation");
        }

        static void TestWindow(string stage, string name, TcpListener listener, Action<MainWindow, string, Action<string, string, Action>> run)
        {
            string project = Directory.CreateDirectory(Path.Combine(stage, name)).FullName;
            string app = Path.Combine(project, "app.py");
            File.WriteAllText(app, Original, Utf8);
            File.WriteAllText(Path.Combine(project, "lesson.md"), Notes, Utf8);
            using (var window = new MainWindow(app))
            {
                window.Show(); Application.DoEvents();
                Field<ComboBox>(window, "profile").SelectedIndex = 1;
                Field<CheckBox>(window, "completionToggle").Checked = false;
                run(window, project, delegate(string question, string reply, Action afterRequest) {
                    Ask(window, listener, question, reply, afterRequest);
                });
            }
        }

        [STAThread]
        public static int Main()
        {
            string stage = Path.Combine(Path.GetTempPath(), "CoursePilot-Permissions-" + Guid.NewGuid().ToString("N"));
            var listener = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                ProjectWorkflowTests.IsolateProfile(stage);
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                Providers.Save(false, new AiConfig { Model = "permission-fixture", BaseUrl = "http://127.0.0.1:" + port + "/v1", ApiKey = "" });
                Application.EnableVisualStyles();
                TestWindow(stage, "project", listener, Project);
                TestWindow(stage, "single", listener, SingleFilePermissionTests.Run);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { listener.Stop(); if (Directory.Exists(stage)) Directory.Delete(stage, true); }
        }
    }
}
