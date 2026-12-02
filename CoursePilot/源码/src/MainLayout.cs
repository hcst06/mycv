using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace CoursePilot
{
    internal partial class MainWindow : Form
    {
        private readonly Panel stage = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        private TableLayoutPanel work;
        private readonly TreeView tree = new TreeView();
        private readonly CodeEditor editor = new CodeEditor();
        private readonly ComboBox profile = new StudioCombo(), mode = new StudioCombo();
        private RichTextBox answer;
        private readonly TextBox question = new TextBox();
        private readonly TabControl studyTabs = new StudioPages();
        private readonly RichTextBox noteView = new RichTextBox();
        private readonly CheckBox pairMaterial = new CheckBox();
        private readonly ToolTip tips = new ToolTip();
        private Label caption, fileTitle, fileInfo, projectTitle, status, position, noteTitle, scope;
        private Button settings, references, submit, review, save, undo, open, refresh, openScript, openNote, switchNote, figures;

        private void LayoutWindow()
        {
            Font = Design.Font(9, false);
            Text = "研码课程助手";
            BackColor = Color.White;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            MinimumSize = new Size(800, 550); Size = new Size(1220, 766);
            StartPosition = FormStartPosition.CenterScreen;
            Rectangle screen = Screen.FromPoint(Cursor.Position).WorkingArea;
            Size = new Size(Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (ArgumentException) { }
            var frame = Design.Table(2, 3); frame.BackColor = Design.Line;
            Design.Col(frame, 55); Design.Col(frame, -1); Design.Row(frame, 58); Design.Row(frame, -1); Design.Row(frame, 29);
            var rail = BuildNavigation(); frame.Controls.Add(rail, 0, 0); frame.SetRowSpan(rail, 3);
            var top = Design.Table(6, 1);
            top.Padding = new Padding(19, 0, 13, 0); top.Margin = new Padding(0, 0, 0, 1); top.BackColor = Color.White;
            Design.Col(top, 64); Design.Col(top, -1); Design.Col(top, 87);
            Design.Col(top, 38); Design.Col(top, 130); Design.Col(top, 86); Design.Row(top, -1);
            top.Controls.Add(Design.Label("研码", 16, Design.Ink, true), 0, 0);
            caption = Design.Label("计算机网络应用程序开发", 10, Design.Muted, false);
            top.Controls.Add(caption, 1, 0);
            var signature = Design.Table(1, 2);
            Design.Col(signature, -1); Design.Row(signature, -1); Design.Row(signature, -1);
            var author = Design.Label("老穆 · hcst", 9, Design.Muted, false);
            author.TextAlign = ContentAlignment.BottomLeft;
            var website = Design.Label("hcmu.top", 8.5f, Design.Teal, false);
            website.TextAlign = ContentAlignment.TopLeft;
            signature.Controls.Add(author, 0, 0); signature.Controls.Add(website, 0, 1);
            top.Controls.Add(signature, 2, 0);
            top.Controls.Add(Design.Label("模型", 8.5f, Design.Muted, false), 3, 0);
            SetupCombo(profile, new[] { "校园大模型", "备用接口" });
            profile.AccessibleName = "模型接口"; profile.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            top.Controls.Add(profile, 4, 0);
            settings = StudioStyle.IconButton("设置", "settings", false); settings.Anchor = AnchorStyles.Right;
            settings.AccessibleName = "接口设置"; tips.SetToolTip(settings, "接口设置");
            settings.Width = 76; top.Controls.Add(settings, 5, 0);
            settings.Click += delegate {
                ResetCompletionProvider();
                Attempt(delegate { Dialogs.Settings(this, profile.SelectedIndex == 0); });
            };
            profile.SelectedIndexChanged += delegate { ResetCompletionProvider(); if (question.IsHandleCreated) { ClearProjectConversation(); ResetDiscussion(); } SetStatus("已选择" + profile.Text); };
            var foot = Design.Table(4, 1); foot.BackColor = Color.White; foot.Margin = new Padding(0, 1, 0, 0); foot.Padding = new Padding(13, 0, 12, 0);
            Design.Col(foot, -1); Design.Col(foot, 177); Design.Col(foot, 108); Design.Col(foot, 102); Design.Row(foot, -1);
            status = Design.Label("就绪", 8.5f, Design.Muted, false);
            position = Design.Label("", 8.5f, Design.Muted, false); position.TextAlign = ContentAlignment.MiddleRight;
            completionHint = Design.Label("", 8.5f, Design.Muted, false);
            completionHint.TextAlign = ContentAlignment.MiddleRight;
            completionToggle.Text = "Tab 补全"; completionToggle.AccessibleName = "Tab 补全";
            completionToggle.Dock = DockStyle.Fill; completionToggle.ForeColor = Design.Teal;
            completionToggle.Margin = new Padding(9, 0, 0, 0);
            tips.SetToolTip(completionToggle, "输入停顿后补全代码；AI 使用当前接口和光标附近的代码。Alt+/ 立即请求。");
            foot.Controls.Add(status, 0, 0); foot.Controls.Add(completionHint, 1, 0);
            foot.Controls.Add(completionToggle, 2, 0); foot.Controls.Add(position, 3, 0);
            frame.Controls.Add(top, 1, 0); frame.Controls.Add(stage, 1, 1); frame.Controls.Add(foot, 1, 2);
            Controls.Add(frame);
            BuildWorkArea();
        }

        private static void SetupCombo(ComboBox combo, string[] values)
        {
            combo.DropDownStyle = ComboBoxStyle.DropDownList; combo.Font = Design.Font(9, false);
            combo.BackColor = Color.White; combo.ForeColor = Design.Ink;
            combo.Items.AddRange(values); combo.SelectedIndex = 0; combo.IntegralHeight = true;
        }

        private void BuildWorkArea()
        {
            work = Design.Table(3, 2); work.BackColor = Design.Line;
            Design.Col(work, 212); Design.Col(work, -1); Design.Col(work, 336); Design.Row(work, -1); Design.Row(work, 43);
            projectRail = BuildRail(); work.Controls.Add(projectRail, 0, 0);
            studyTabs.Dock = DockStyle.Fill; studyTabs.Margin = Padding.Empty;
            var codePage = new TabPage("项目代码"); codePage.BackColor = Color.White; codePage.Controls.Add(BuildEditor());
            var notePage = new TabPage("课堂笔记"); notePage.BackColor = Color.White; notePage.Controls.Add(BuildNote());
            studyTabs.TabPages.Add(codePage); studyTabs.TabPages.Add(notePage);
            work.Controls.Add(BuildTabArea(), 1, 0);
            var assistantColumn = Design.Table(2, 1); assistantColumn.BackColor = Color.White;
            Design.Col(assistantColumn, 8); Design.Col(assistantColumn, -1); Design.Row(assistantColumn, -1);
            var divider = new AssistantDivider(delegate { return (int)work.ColumnStyles[2].Width; },
                delegate(int width) { preferredChatWidth = width; SizeWorkspace(); },
                delegate { preferredChatWidth = null; SizeWorkspace(); });
            tips.SetToolTip(divider, "拖动调整问 AI 面板宽度 · 双击恢复");
            assistantColumn.Controls.Add(divider, 0, 0); assistantColumn.Controls.Add(BuildAssistant(), 1, 0);
            chatRail = assistantColumn; work.Controls.Add(chatRail, 2, 0); work.SetRowSpan(chatRail, 2);
            var terminal = BuildTerminal(); work.Controls.Add(terminal, 0, 1); work.SetColumnSpan(terminal, 2);
            studyTabs.Selecting += delegate(object sender, TabControlCancelEventArgs e) { if (running != null) e.Cancel = true; };
            studyTabs.SelectedIndexChanged += delegate { if (ReadingNote) mode.SelectedIndex = 2; UpdateControls(); UpdatePosition(); PaintNavigation(); };
            work.SizeChanged += delegate {
                SizeWorkspace(); SizeTerminal();
            };
        }

        private Control BuildRail()
        {
            var rail = Design.Table(1, 5);
            rail.BackColor = Design.Paper; rail.Padding = new Padding(10, 8, 8, 10); rail.Margin = new Padding(0, 0, 1, 0);
            Design.Col(rail, -1); foreach (int h in new int[] { 34, 31, -1, 35, 35 }) Design.Row(rail, h);
            var actions = Design.Table(3, 1); Design.Col(actions, -1); Design.Col(actions, 30); Design.Col(actions, 30); Design.Row(actions, -1);
            actions.Controls.Add(Design.Label("项目文件", 10, Design.Ink, true), 0, 0);
            open = NavTool("folder", "打开项目文件夹"); refresh = NavTool("refresh", "刷新文件列表");
            open.BackColor = refresh.BackColor = Design.Paper;
            actions.Controls.Add(open, 1, 0); actions.Controls.Add(refresh, 2, 0); rail.Controls.Add(actions, 0, 0);
            projectTitle = Design.Label("", 9, Design.Muted, false);
            rail.Controls.Add(projectTitle, 0, 1);
            tree.Dock = DockStyle.Fill; tree.BackColor = Design.Paper; tree.ForeColor = Design.Ink; tree.Font = Design.Font(9.25f, false);
            tree.BorderStyle = BorderStyle.None; tree.FullRowSelect = true; tree.HideSelection = false; tree.ShowLines = false;
            tree.Indent = 13; tree.ItemHeight = 29; tree.ShowNodeToolTips = true; tree.AccessibleName = "项目文件";
            StyleTree();
            tree.BeforeSelect += SelectNode;
            tree.AfterSelect += delegate(object s, TreeViewEventArgs e) {
                if (!changingTree && e.Node.Tag is string) Attempt(delegate { SelectFile((string)e.Node.Tag); });
            };
            rail.Controls.Add(tree, 0, 2);
            openNote = RailLink("打开 HTML 笔记", "book");
            refresh.Click += delegate { Attempt(delegate { OpenProject(root, true); }); };
            open.Click += delegate { Browse(); };
            openNote.Click += delegate { BrowseNote(); };
            rail.Controls.Add(openNote, 0, 4);
            openScript = RailLink("打开 Python 文件", "code"); openScript.Click += delegate { BrowseScript(); };
            rail.Controls.Add(openScript, 0, 3);
            return rail;
        }

        private Control BuildEditor()
        {
            var panel = Design.Table(1, 3);
            panel.Margin = Padding.Empty; panel.BackColor = Color.White;
            Design.Col(panel, -1); Design.Row(panel, 44); Design.Row(panel, 21); Design.Row(panel, -1);
            var bar = Design.Table(3, 1); bar.Padding = new Padding(13, 0, 7, 0);
            Design.Col(bar, -1); Design.Col(bar, 53); Design.Col(bar, 80); Design.Row(bar, -1);
            fileTitle = Design.Label("代码编辑器", 12, Design.Ink, true);
            save = Design.Button("保存", false); save.Width = 48; save.Height = 27; save.Anchor = AnchorStyles.Right;
            undo = Design.Button("撤销写入", false); undo.Width = 73; undo.Height = 27; undo.Anchor = AnchorStyles.Right;
            tips.SetToolTip(save, "保存当前编辑  Ctrl+S"); tips.SetToolTip(undo, "从备份恢复本次打开项目后对该文件的最近一次写入");
            save.Click += delegate { Attempt(delegate { SaveManual(); }); }; undo.Click += delegate { Attempt(RestoreFile); };
            bar.Controls.Add(fileTitle, 0, 0); bar.Controls.Add(save, 1, 0); bar.Controls.Add(undo, 2, 0);
            fileInfo = Design.Label("", 8.5f, Design.Muted, false);
            fileInfo.BackColor = Color.White; fileInfo.Padding = new Padding(13, 0, 0, 0);
            editor.Dock = DockStyle.Fill; editor.Box.AccessibleName = "源码编辑器"; editor.Box.TextChanged += EditorChanged;
            editor.Box.SelectionChanged += delegate { UpdatePosition(); UpdateScope(); };
            editor.Box.ContextMenuStrip.Items.Insert(0, new ToolStripMenuItem("问 AI · 解释所选代码", null, delegate { FocusQuestion(); }));
            panel.Controls.Add(bar, 0, 0); panel.Controls.Add(fileInfo, 0, 1); panel.Controls.Add(editor, 0, 2);
            return panel;
        }

        private Control BuildNote()
        {
            var panel = Design.Table(1, 2); panel.BackColor = Color.White;
            Design.Col(panel, -1); Design.Row(panel, 43); Design.Row(panel, -1);
            var header = Design.Table(3, 1); header.Padding = new Padding(9, 0, 6, 0);
            Design.Col(header, -1); Design.Col(header, 65); Design.Col(header, 71); Design.Row(header, -1);
            noteTitle = Design.Label("课堂笔记", 10, Design.Ink, true);
            figures = Design.Button("配图", false); figures.Dock = DockStyle.Fill; figures.Margin = new Padding(2, 7, 2, 7);
            figures.Click += delegate { if (note != null) Attempt(delegate { note.ShowImages(this); }); };
            switchNote = Design.Button("打开笔记", false); switchNote.Dock = DockStyle.Fill; switchNote.Margin = new Padding(2, 7, 2, 7);
            switchNote.Click += delegate { BrowseNote(); };
            header.Controls.Add(noteTitle, 0, 0); header.Controls.Add(figures, 1, 0); header.Controls.Add(switchNote, 2, 0);
            noteView.Dock = DockStyle.Fill; noteView.BorderStyle = BorderStyle.None; noteView.ReadOnly = true; noteView.DetectUrls = false;
            noteView.HideSelection = false; noteView.BackColor = Color.White; noteView.Font = Design.Font(10, false);
            noteView.ForeColor = Design.Ink; noteView.AccessibleName = "课堂笔记正文";
            noteView.Text = "点击「打开笔记」，选择老师发的 HTML 文件。";
            noteView.SelectionChanged += delegate { UpdateScope(); UpdatePosition(); };
            noteView.ContextMenuStrip = new ContextMenuStrip();
            noteView.ContextMenuStrip.Items.Add("问 AI · 解释所选笔记", null, delegate { FocusQuestion(); });
            noteView.ContextMenuStrip.Items.Add("复制", null, delegate { noteView.Copy(); });
            var paper = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(11, 8, 8, 8) };
            paper.Controls.Add(new EditorScrollHost(noteView)); panel.Controls.Add(header, 0, 0); panel.Controls.Add(paper, 0, 1);
            return panel;
        }

    }
}
