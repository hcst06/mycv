using System;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace CoursePilot
{
    internal static class SingleFilePermissionTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static string Suggest(string text)
        {
            return new JavaScriptSerializer().Serialize(new { summary = "Updated the selected file.", code = text });
        }

        private static void Review(MainWindow window, bool apply)
        {
            var button = PermissionWorkflowTests.Field<Button>(window, "review");
            Check(button.Visible && button.Enabled, "Expected a pending single-file diff.");
            ProjectWorkflowTests.WithDialog(window, "审阅修改", delegate(Form dialog) {
                var diff = ProjectWorkflowTests.Find<RichTextBox>(dialog, delegate(RichTextBox box) {
                    return box.AccessibleName == "逐行差异";
                });
                Check(diff != null && diff.Text.Length > 0, "The preview has no diff.");
                DialogResult choice = apply ? DialogResult.OK : DialogResult.Cancel;
                ProjectWorkflowTests.Find<Button>(dialog, delegate(Button b) { return b.DialogResult == choice; }).PerformClick();
            }, button.PerformClick);
        }

        private static void SelectFile(MainWindow window, string relative)
        {
            var tree = PermissionWorkflowTests.Field<TreeView>(window, "tree");
            foreach (TreeNode node in tree.Nodes[0].Nodes)
            {
                if ((node.Tag as string) != relative) continue;
                tree.SelectedNode = node;
                Application.DoEvents();
                return;
            }
            throw new Exception("Fixture file is missing: " + relative);
        }

        public static void Run(MainWindow window, string project, Action<string, string, Action> ask)
        {
            string path = Path.Combine(project, "app.py");
            string original = File.ReadAllText(path);
            const string changed = "print(2)\n";
            const string debugged = "print(3)\n";
            var mode = PermissionWorkflowTests.Field<ComboBox>(window, "mode");
            var undo = PermissionWorkflowTests.Field<Button>(window, "undo");
            var editor = PermissionWorkflowTests.Field<CodeEditor>(window, "editor").Box;
            var pending = PermissionWorkflowTests.Field<Button>(window, "review");
            Action<string> permission = delegate(string name) { PermissionWorkflowTests.SelectPermission(window, name); };
            Action<string> request = delegate(string replacement) { ask("Update the selected file.", Suggest(replacement), null); };
            Action undoWrite = delegate { ProjectWorkflowTests.WithDialog(window, "撤销写入", null, undo.PerformClick); };
            Action<string> verify = delegate(string expected) {
                string actual = File.ReadAllText(path);
                Check(actual == expected && editor.Text == expected, "Unexpected contents under " + mode.Text +
                    ": expected " + expected + ", disk " + actual + ", editor " + editor.Text + ", status " +
                    PermissionWorkflowTests.Field<Label>(window, "status").Text);
            };

            mode.SelectedItem = "优化代码";
            permission("默认权限");
            request(changed);
            Review(window, false);
            verify(original);
            Review(window, true);
            verify(changed);
            undoWrite();
            verify(original);

            permission("完整访问权限");
            request(changed);
            verify(changed);
            Check(!pending.Enabled && undo.Enabled && Directory.GetFiles(Path.Combine(project, ".coursepilot-backups"), "*.bak").Length > 0,
                "Automatic optimize did not produce an undoable write.");
            mode.SelectedItem = "排查错误";
            request(debugged);
            verify(debugged);
            undoWrite();
            verify(changed);

            permission("自动审核");
            request(debugged);
            verify(changed);
            Review(window, false);
            string readme = Path.Combine(project, "lesson.md");
            const string heading = "# Course notes\n";
            string updatedNote = heading + "One more example.\n";
            File.WriteAllText(readme, heading);
            PermissionWorkflowTests.Field<Button>(window, "refresh").PerformClick();
            SelectFile(window, "lesson.md");
            request(updatedNote);
            Check(File.ReadAllText(readme) == updatedNote && editor.Text == updatedNote && undo.Enabled && !pending.Enabled,
                "Automatic review did not apply the small Markdown addition.");
            SelectFile(window, "app.py");

            permission("只读");
            request(debugged);
            verify(changed);
            PermissionWorkflowTests.Confirm(window, "只读权限 · 单次写入", DialogResult.Cancel, delegate { Review(window, true); });
            verify(changed);
            PermissionWorkflowTests.Confirm(window, "只读权限 · 单次写入", DialogResult.OK, delegate { Review(window, true); });
            verify(debugged);
            request(original);
            verify(debugged);
            PermissionWorkflowTests.Confirm(window, "只读权限 · 单次写入", DialogResult.Cancel, delegate { Review(window, true); });
            verify(debugged);

            permission("完整访问权限");
            ask("Change permissions before the reply.", Suggest(original), delegate { permission("默认权限"); });
            verify(debugged);
            Review(window, false);
            permission("只读");
            ask("Increase permissions while the request is pending.", Suggest(original), delegate { permission("完整访问权限"); });
            verify(debugged);
            PermissionWorkflowTests.Confirm(window, "只读权限 · 单次写入", DialogResult.Cancel, delegate { Review(window, true); });
            verify(debugged);

            permission("只读");
            PermissionWorkflowTests.Confirm(window, "只读权限 · 单次撤销", DialogResult.Cancel, undo.PerformClick);
            verify(debugged);
            PermissionWorkflowTests.Confirm(window, "只读权限 · 单次撤销", DialogResult.OK, undo.PerformClick);
            verify(changed);

            permission("完整访问权限");
            const string scratch = "# still working";
            ask("Preserve my draft.", Suggest(original), delegate {
                Check(!editor.ReadOnly && PermissionWorkflowTests.Field<Button>(window, "run").Enabled,
                    "Waiting for single-file AI disabled the editor or F5.");
                editor.AppendText(scratch);
            });
            Check(File.ReadAllText(path) == changed && editor.Text == changed + scratch && pending.Enabled,
                "An automatic response overwrote the draft or lost its preview.");
            ProjectWorkflowTests.WithDialog(window, "查看建议差异", delegate(Form dialog) {
                Check(ProjectWorkflowTests.Find<Button>(dialog, delegate(Button b) { return b.Text == "应用修改"; }) == null,
                    "A conflicting draft preview offered to overwrite the file.");
                ProjectWorkflowTests.Find<Button>(dialog, delegate(Button b) { return b.Text == "关闭"; }).PerformClick();
            }, pending.PerformClick);
            editor.Text = changed;
            const string external = "# External editor\n";
            ask("Preserve an external edit.", Suggest(original), delegate { File.WriteAllText(path, external); });
            Check(File.ReadAllText(path) == external && pending.Enabled, "Automatic approval overwrote or hid a disk conflict.");
            Console.WriteLine("PASS  Single-file optimize/debug, permissions, previews, single-use approval and undo, in-flight revocation, draft and disk conflicts");
        }
    }
}
