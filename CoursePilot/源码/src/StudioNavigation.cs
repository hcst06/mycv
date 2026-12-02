using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace CoursePilot
{
    // The visible document tabs are ordinary keyboard-accessible buttons. The native pages
    // retain their selection and focus behavior underneath the tab strip.
    internal sealed class StudioPages : TabControl
    {
        public override Rectangle DisplayRectangle { get { return ClientRectangle; } }
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x1328) { message.Result = IntPtr.Zero; return; } // TCM_ADJUSTRECT
            base.WndProc(ref message);
        }
    }

    internal partial class MainWindow
    {
        private Button homeNav, filesNav, noteNav, chatNav, terminalNav, codeTab, noteTab;
        private Control projectRail, chatRail;
        private ImageList projectImages;
        private bool chatOpen = true;
        private bool? preferredTree;
        private int? preferredChatWidth;

        private Control BuildNavigation()
        {
            var rail = Design.Table(1, 7);
            rail.BackColor = Color.White; rail.Margin = new Padding(0, 0, 1, 0); rail.Padding = new Padding(5, 0, 5, 0);
            Design.Col(rail, -1); Design.Row(rail, 58);
            for (int i = 0; i < 5; i++) Design.Row(rail, 43);
            Design.Row(rail, -1);
            var brand = new BrandMark { Anchor = AnchorStyles.None, Size = new Size(31, 31), Cursor = Cursors.Hand };
            brand.Click += delegate { GoHome(); }; tips.SetToolTip(brand, "研码首页"); rail.Controls.Add(brand, 0, 0);
            homeNav = NavTool("home", "首页"); filesNav = NavTool("folder", "项目文件");
            noteNav = NavTool("book", "课堂笔记"); chatNav = NavTool("spark", "问 AI"); terminalNav = NavTool("terminal", "运行终端");
            var all = new[] { homeNav, filesNav, noteNav, chatNav, terminalNav };
            for (int i = 0; i < all.Length; i++) { all[i].Margin = new Padding(2, 3, 2, 3); rail.Controls.Add(all[i], 0, i + 1); }
            homeNav.Click += delegate { GoHome(); };
            filesNav.Click += delegate {
                if (root == null) { Browse(); return; }
                bool returning = work.Parent != stage || ReadingNote;
                ShowWorkbench(); studyTabs.SelectedIndex = 0;
                preferredTree = returning || !projectRail.Visible; SizeWorkspace(); PaintNavigation();
            };
            noteNav.Click += delegate {
                if (note == null) { BrowseNote(); return; }
                ShowWorkbench(); studyTabs.SelectedIndex = 1; PaintNavigation();
            };
            chatNav.Click += delegate {
                bool returning = work.Parent != stage;
                ShowWorkbench(); chatOpen = returning || !chatOpen; SizeWorkspace();
                if (chatOpen && question.Enabled) question.Focus();
            };
            terminalNav.Click += delegate {
                if (root == null) { BrowseScript(); if (root == null) return; expanded = false; }
                bool returning = work.Parent != stage; ShowWorkbench(); expanded = returning || !expanded; SizeTerminal();
            };
            return rail;
        }

        private Button NavTool(string glyph, string name)
        {
            var b = StudioStyle.IconButton("", glyph, false);
            b.Dock = DockStyle.Fill; b.Margin = new Padding(0, 2, 0, 2); b.FlatAppearance.BorderSize = 0;
            b.BackColor = Color.White; b.ForeColor = Design.Muted; b.AccessibleName = name; tips.SetToolTip(b, name);
            return b;
        }
        private static Button RailLink(string text, string glyph)
        {
            var b = StudioStyle.IconButton(text, glyph, false);
            b.Dock = DockStyle.Fill; b.Margin = new Padding(0, 3, 1, 1); b.FlatAppearance.BorderSize = 0;
            b.BackColor = Design.Paper; b.ForeColor = Design.Ink; return b;
        }

        private void GoHome()
        {
            if (work != null && work.Parent == stage) stage.Controls.Remove(work);
            if (stage.Controls.Count == 0)
                stage.Controls.Add(new StartPage(Browse, BrowseScript, BrowseNote, OpenExample,
                    delegate(string path) { Attempt(delegate { OpenItem(path); }); }, Workspace.Last()));
            PaintNavigation();
        }
        private void PaintNavigation()
        {
            if (homeNav == null || work == null || codeTab == null) return;
            bool inside = work.Parent == stage;
            SetNavState(homeNav, !inside); SetNavState(filesNav, inside && !ReadingNote);
            SetNavState(noteNav, inside && ReadingNote); SetNavState(codeTab, !ReadingNote); SetNavState(noteTab, ReadingNote);
            chatNav.Enabled = root != null || source != null || note != null;
        }
        private static void SetNavState(Button button, bool selected)
        {
            button.BackColor = selected ? Design.Pale : Color.White;
            button.ForeColor = selected ? Design.Teal : Design.Muted;
        }

        private Control BuildTabArea()
        {
            var center = Design.Table(1, 2); center.BackColor = Color.White; center.Margin = new Padding(0, 0, 1, 0);
            Design.Col(center, -1); Design.Row(center, 43); Design.Row(center, -1);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(9, 5, 0, 4),
                Margin = Padding.Empty, BackColor = Color.White };
            codeTab = StudioStyle.IconButton("项目代码", "code", false); noteTab = StudioStyle.IconButton("课堂笔记", "book", false);
            foreach (Button tab in new[] { codeTab, noteTab })
            { tab.Width = 92; tab.Height = 30; tab.Margin = new Padding(0, 1, 4, 0); tab.FlatAppearance.BorderSize = 0; bar.Controls.Add(tab); }
            codeTab.Click += delegate { studyTabs.SelectedIndex = 0; };
            noteTab.Click += delegate { studyTabs.SelectedIndex = 1; };
            center.Controls.Add(bar, 0, 0); center.Controls.Add(studyTabs, 0, 1);
            return center;
        }
        private void SizeWorkspace()
        {
            if (projectRail == null || chatRail == null || work.Width < 10) return;
            int width = work.ClientSize.Width;
            bool treeOpen = preferredTree ?? width >= 925;
            int treeWidth = treeOpen ? (width < 930 ? 150 : width < 1100 ? 175 : 200) : 0;
            int minimumChat = width < 885 && treeOpen ? 245 : 268;
            int defaultChat = Math.Max(minimumChat, Math.Min(356, width * 30 / 100));
            int maximumChat = Math.Max(minimumChat, Math.Min(width * 6 / 10, width - treeWidth - 265));
            int chatWidth = chatOpen ? Math.Max(minimumChat, Math.Min(maximumChat, preferredChatWidth ?? defaultChat)) : 0;
            work.SuspendLayout();
            projectRail.Visible = treeOpen; chatRail.Visible = chatOpen;
            if (work.ColumnStyles[0].Width != treeWidth) work.ColumnStyles[0].Width = treeWidth;
            if (work.ColumnStyles[2].Width != chatWidth) work.ColumnStyles[2].Width = chatWidth;
            work.ResumeLayout();
        }
        private void StyleTree()
        {
            SetupFileManager();
            projectImages = new ImageList { ImageSize = new Size(16, 16), ColorDepth = ColorDepth.Depth32Bit };
            foreach (string glyph in new[] { "folder", "file", "python", "code", "book" })
            {
                projectImages.Images.Add(glyph, StudioStyle.Glyph(glyph, glyph == "python" ? Design.Teal : Design.Muted, 16));
            }
            tree.ImageList = projectImages; tree.DrawMode = TreeViewDrawMode.OwnerDrawText;
            tree.DrawNode += delegate(object sender, DrawTreeNodeEventArgs e) {
                if (e.Bounds.Width <= 0) return;
                bool selected = (e.State & TreeNodeStates.Selected) != 0;
                var bounds = new Rectangle(e.Bounds.X, e.Bounds.Y, Math.Max(1, tree.ClientSize.Width - e.Bounds.X), e.Bounds.Height);
                if (selected) using (var b = new SolidBrush(Design.Pale)) e.Graphics.FillRectangle(b, bounds);
                TextRenderer.DrawText(e.Graphics, e.Node.Text, tree.Font, bounds, selected ? Design.Teal : Design.Ink,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            };
            tree.Disposed += delegate { projectImages.Dispose(); };
        }
        private static string FileGlyph(string path)
        {
            if (IsPython(path)) return "python";
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".html" || ext == ".htm" || ext == ".css" || ext == ".js" ? "code" : "file";
        }
    }
}
