using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace CoursePilot
{
    internal partial class MainWindow
    {
        private sealed class ProjectFolder
        {
            public readonly string Relative;
            public ProjectFolder(string relative) { Relative = relative; }
        }

        private sealed class ProjectAsset
        {
            public readonly string Relative;
            public ProjectAsset(string relative) { Relative = relative; }
        }

        private readonly Dictionary<string, TreeNode> projectAssets =
            new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TreeNode> projectFolders =
            new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase);

        private TreeNode PopulateProjectTree(List<string> visibleFiles, List<string> folders, List<string> assets, string preferred)
        {
            var expandedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in projectFolders)
                if (pair.Value.IsExpanded) expandedFolders.Add(pair.Key);
            projectFolders.Clear(); projectAssets.Clear(); tree.Nodes.Clear();
            var rootNode = tree.Nodes.Add(new DirectoryInfo(root).Name);
            rootNode.Tag = new ProjectFolder(""); rootNode.ToolTipText = root;
            rootNode.ImageKey = rootNode.SelectedImageKey = "folder";
            projectFolders.Add("", rootNode);
            foreach (string folder in folders)
            {
                TreeNode parent = projectFolders[Path.GetDirectoryName(folder) ?? ""];
                TreeNode node = parent.Nodes.Add(Path.GetFileName(folder));
                node.Tag = new ProjectFolder(folder); node.ToolTipText = folder;
                node.ImageKey = node.SelectedImageKey = "folder";
                projectFolders.Add(folder, node);
            }
            TreeNode first = null, chosen = null;
            foreach (string file in visibleFiles)
            {
                TreeNode parent = projectFolders[Path.GetDirectoryName(file) ?? ""];
                TreeNode leaf = parent.Nodes.Add(Path.GetFileName(file));
                leaf.Tag = file; leaf.ToolTipText = file; leaf.ImageKey = leaf.SelectedImageKey = FileGlyph(file);
                if (first == null) first = leaf;
                if (String.Equals(file, preferred, StringComparison.OrdinalIgnoreCase) || chosen == null && IsSource(file))
                    chosen = leaf;
            }
            foreach (string file in assets)
            {
                TreeNode parent = projectFolders[Path.GetDirectoryName(file) ?? ""];
                TreeNode leaf = parent.Nodes.Add(Path.GetFileName(file));
                leaf.Tag = new ProjectAsset(file); leaf.ToolTipText = file + "  ·  项目资源，右键管理";
                leaf.ImageKey = leaf.SelectedImageKey = "file";
                projectAssets.Add(file, leaf);
            }
            foreach (string folder in expandedFolders)
            {
                TreeNode node;
                if (projectFolders.TryGetValue(folder, out node)) node.Expand();
            }
            rootNode.Expand();
            return chosen ?? first;
        }

        // Refresh the explorer after another component writes files without reloading the editor or its unsaved text.
        private void RefreshProjectTreeOnly(string preferred)
        {
            if (root == null) return;
            var folderPaths = new List<string>();
            var assets = new List<string>();
            var next = ProjectFiles.List(root, folderPaths, assets);
            string selected = preferred ?? (source == null ? null : source.Relative);
            changingTree = true;
            tree.BeginUpdate();
            try
            {
                files = next;
                related.RemoveAll(delegate(string path) { return !files.Contains(path); });
                TreeNode chosen = PopulateProjectTree(files, folderPaths, assets, selected);
                if (chosen != null) { tree.SelectedNode = chosen; chosen.EnsureVisible(); }
                LoadRunEntries(true);
            }
            finally { tree.EndUpdate(); changingTree = false; UpdateControls(); }
        }

        private static string NodePath(TreeNode node)
        {
            if (node == null) return "";
            var folder = node.Tag as ProjectFolder;
            if (folder != null) return folder.Relative;
            var asset = node.Tag as ProjectAsset;
            return asset == null ? (node.Tag as string ?? "") : asset.Relative;
        }

        private void SetupFileManager()
        {
            tree.AfterSelect += delegate(object sender, TreeViewEventArgs e) {
                var asset = e.Node.Tag as ProjectAsset;
                if (!changingTree && asset != null) SetStatus("项目资源  ·  " + asset.Relative + "  ·  右键可管理或在资源管理器中显示");
            };
            var menu = new ContextMenuStrip();
            TreeNode context = null, clicked = null;
            bool fromMouse = false;
            tree.MouseDown += delegate(object sender, MouseEventArgs e) {
                fromMouse = e.Button == MouseButtons.Right;
                if (fromMouse) clicked = tree.GetNodeAt(e.Location);
            };
            tree.KeyDown += delegate(object sender, KeyEventArgs e) {
                fromMouse = false;
                if (root == null) return;
                if (e.KeyData == Keys.F2) Attempt(delegate { ChangeProjectItem(tree.SelectedNode, false); });
                else if (e.KeyData == Keys.Delete) Attempt(delegate { RemoveProjectItem(tree.SelectedNode); });
                else if (e.KeyData == Keys.Insert) Attempt(delegate { NewProjectItem(tree.SelectedNode, false); });
                else if (e.KeyData == (Keys.Shift | Keys.Insert)) Attempt(delegate { NewProjectItem(tree.SelectedNode, true); });
                else return;
                e.Handled = e.SuppressKeyPress = true;
            };
            var newFile = menu.Items.Add("新建文件"); ((ToolStripMenuItem)newFile).ShortcutKeyDisplayString = "Ins";
            var newFolder = menu.Items.Add("新建文件夹"); ((ToolStripMenuItem)newFolder).ShortcutKeyDisplayString = "Shift+Ins";
            menu.Items.Add(new ToolStripSeparator());
            var rename = menu.Items.Add("重命名…"); ((ToolStripMenuItem)rename).ShortcutKeyDisplayString = "F2";
            var move = menu.Items.Add("移动到文件夹…");
            var remove = menu.Items.Add("移至项目回收站…"); ((ToolStripMenuItem)remove).ShortcutKeyDisplayString = "Del";
            var restore = menu.Items.Add("还原最近移除的项目");
            menu.Items.Add(new ToolStripSeparator());
            var reveal = menu.Items.Add("在资源管理器中显示");
            newFile.Click += delegate { Attempt(delegate { NewProjectItem(context, false); }); };
            newFolder.Click += delegate { Attempt(delegate { NewProjectItem(context, true); }); };
            rename.Click += delegate { Attempt(delegate { ChangeProjectItem(context, false); }); };
            move.Click += delegate { Attempt(delegate { ChangeProjectItem(context, true); }); };
            remove.Click += delegate { Attempt(delegate { RemoveProjectItem(context); }); };
            restore.Click += delegate { Attempt(RestoreProjectItem); };
            reveal.Click += delegate { Attempt(delegate {
                bool folder = context == null || context.Tag is ProjectFolder;
                string path = ProjectFiles.ManagedPath(root, NodePath(context), folder);
                if (folder) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                else Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + path + "\"");
            }); };
            menu.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                context = fromMouse ? clicked : tree.SelectedNode;
                fromMouse = false;
                if (root == null) { e.Cancel = true; return; }
                bool available = CanManageFiles;
                newFile.Enabled = newFolder.Enabled = restore.Enabled = available;
                rename.Enabled = move.Enabled = remove.Enabled = available && NodePath(context).Length != 0;
            };
            tree.ContextMenuStrip = menu;
            tree.Disposed += delegate { menu.Dispose(); };
            tips.SetToolTip(tree, "右键管理项目文件；Insert 新建，F2 重命名，Delete 移至项目回收站。");
        }

        private bool CanManageFiles { get { return root != null && running == null && session == null && !checkingPython; } }
        private bool ReadyForFileChange()
        {
            if (CanManageFiles) return true;
            SetStatus("请先结束正在进行的运行、检测或 AI 请求，再管理项目文件。"); return false;
        }

        private static string ParentForNewItem(TreeNode node)
        {
            if (node == null || node.Tag is ProjectFolder) return NodePath(node);
            return Path.GetDirectoryName(NodePath(node)) ?? "";
        }

        private string AskItemName(string title, string parent, string initial, bool selectStem)
        {
            using (var dialog = new Form { Text = title, Font = Font, StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
                ClientSize = new Size(420, 125), AutoScaleMode = AutoScaleMode.Font })
            {
                var location = new Label { Text = "位置  " + (String.IsNullOrEmpty(parent) ? root : parent), AutoEllipsis = true };
                location.SetBounds(12, 12, 396, 24);
                var input = new TextBox { Text = initial, AccessibleName = "文件或文件夹名称" };
                input.SetBounds(12, 39, 396, 25);
                var ok = new Button { Text = "确定", DialogResult = DialogResult.OK }; ok.SetBounds(244, 82, 78, 28);
                var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel }; cancel.SetBounds(330, 82, 78, 28);
                dialog.Controls.AddRange(new Control[] { location, input, ok, cancel });
                dialog.AcceptButton = ok; dialog.CancelButton = cancel;
                dialog.Shown += delegate { input.Focus(); input.Select(0, selectStem ? Path.GetFileNameWithoutExtension(initial).Length : initial.Length); };
                return dialog.ShowDialog(this) == DialogResult.OK ? input.Text : null;
            }
        }

        private void NewProjectItem(TreeNode node, bool folder)
        {
            if (!ReadyForFileChange()) return;
            string parent = ParentForNewItem(node);
            string name = AskItemName(folder ? "新建文件夹" : "新建文件", parent, folder ? "新文件夹" : "untitled.py", !folder);
            if (name == null || !folder && !ProjectFiles.AssetFile(name) && !ResolveDraft()) return;
            string created = ProjectFiles.CreateItem(root, parent, name, folder);
            RefreshAfterCreateOrRestore(created, folder);
            SetStatus("已创建 " + created);
        }

        private string ChooseMoveParent(string current)
        {
            using (var pick = new FolderBrowserDialog { Description = "选择当前项目内的目标文件夹",
                SelectedPath = Path.Combine(root, current), ShowNewFolderButton = false })
            {
                if (pick.ShowDialog(this) != DialogResult.OK) return null;
                string destination = Path.GetFullPath(pick.SelectedPath);
                var baseDir = new DirectoryInfo(root);
                if (String.Equals(destination, baseDir.FullName, StringComparison.OrdinalIgnoreCase)) return "";
                string prefix = baseDir.FullName.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!destination.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new IOException("请选择当前项目内的文件夹。");
                return destination.Substring(prefix.Length);
            }
        }

        private static bool AtOrBelow(string relative, string parent)
        {
            return relative != null && (String.Equals(relative, parent, StringComparison.OrdinalIgnoreCase) ||
                relative.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        }

        private void ChangeProjectItem(TreeNode node, bool move)
        {
            if (!ReadyForFileChange()) return;
            string oldPath = NodePath(node);
            if (oldPath.Length == 0) return;
            bool folder = node.Tag is ProjectFolder;
            string parent = Path.GetDirectoryName(oldPath) ?? "", name = Path.GetFileName(oldPath);
            if (move) parent = ChooseMoveParent(parent);
            else name = AskItemName("重命名", parent, name, !folder);
            bool asset = node.Tag is ProjectAsset;
            if (parent == null || name == null || !asset && !ResolveDraft()) return;
            string changed = ProjectFiles.MoveItem(root, oldPath, parent, name, folder);
            if (asset) { RefreshProjectTreeOnly(null); SelectManagedAsset(changed); }
            else FinishFileChange(oldPath, changed, folder);
            SetStatus("已将 " + oldPath + " 移至 " + changed);
        }

        private void RemoveProjectItem(TreeNode node)
        {
            if (!ReadyForFileChange()) return;
            string relative = NodePath(node);
            if (relative.Length == 0) return;
            bool folder = node.Tag is ProjectFolder, asset = node.Tag is ProjectAsset;
            if (MessageBox.Show(this, "将“" + relative + "”" + (folder ? "及其内容" : "") +
                "移至项目回收站？可通过项目树右键菜单还原。", "移至项目回收站",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK || !asset && !ResolveDraft()) return;
            ProjectFiles.TrashItem(root, relative, folder);
            if (asset) RefreshProjectTreeOnly(null);
            else FinishFileChange(relative, null, folder);
            SetStatus("已移至项目回收站，可在项目树右键菜单还原。");
        }

        private void SelectManagedAsset(string path)
        {
            TreeNode node;
            if (projectAssets.TryGetValue(path, out node)) { tree.SelectedNode = node; node.EnsureVisible(); }
        }

        private void RefreshAfterCreateOrRestore(string relative, bool folder)
        {
            if (!folder && !ProjectFiles.AssetFile(Path.GetFileName(relative)))
            {
                OpenProject(root, true, relative); return;
            }
            RefreshProjectTreeOnly(source == null ? null : source.Relative);
            if (folder) SelectManagedFolder(relative);
            else SelectManagedAsset(relative);
        }

        private void SelectManagedFolder(string path)
        {
            TreeNode node;
            if (!projectFolders.TryGetValue(path, out node)) return;
            tree.SelectedNode = node; node.EnsureVisible(); node.Expand();
        }

        private void FinishFileChange(string oldPath, string changed, bool folder)
        {
            string active = source == null ? null : source.Relative;
            if (AtOrBelow(active, oldPath))
                active = changed == null ? null : changed + active.Substring(oldPath.Length);
            for (int i = related.Count - 1; i >= 0; i--)
                if (AtOrBelow(related[i], oldPath))
                {
                    if (changed == null) related.RemoveAt(i);
                    else related[i] = changed + related[i].Substring(oldPath.Length);
                }
            foreach (string key in new List<string>(backups.Keys))
                if (AtOrBelow(key, oldPath)) backups.Remove(key);
            string oldFull = Path.Combine(root, oldPath);
            string notePath = note == null ? null : note.FullPath;
            bool noteChanged = AtOrBelow(notePath, oldFull);
            bool showNote = ReadingNote;
            if (noteChanged)
            {
                note = null; noteTitle.Text = "课堂笔记"; tips.SetToolTip(noteTitle, "");
                noteView.Clear();
            }
            OpenProject(root, true, active);
            if (changed != null && folder) SelectManagedFolder(changed);
            if (noteChanged && changed != null) LoadNote(Path.Combine(root, changed) + notePath.Substring(oldFull.Length), showNote);
            else if (showNote && note != null) studyTabs.SelectedIndex = 1;
        }

        private void RestoreProjectItem()
        {
            if (!ReadyForFileChange()) return;
            RemovedProjectItem last = ProjectFiles.LastRemoval(root);
            if (last == null) { SetStatus("项目回收站中没有可还原的项目。"); return; }
            if (!last.Directory && !ProjectFiles.AssetFile(Path.GetFileName(last.Relative)) && !ResolveDraft()) return;
            ProjectFiles.RestoreItem(root, last);
            RefreshAfterCreateOrRestore(last.Relative, last.Directory);
            SetStatus("已还原 " + last.Relative);
        }
    }
}
