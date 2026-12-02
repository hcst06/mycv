using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace CoursePilot
{
    internal sealed class StartPage : UserControl
    {
        private readonly Label title;
        private readonly LaunchCard[] actions;
        private readonly Label recentTitle;
        private readonly LaunchCard recent;
        private readonly ToolTip tips = new ToolTip();
        private float scale = 1f;

        public StartPage(Action open, Action openScript, Action openNote, Action sample, Action<string> resume, string lastPath)
        {
            Dock = DockStyle.Fill;
            BackColor = Color.White;
            AutoScroll = true;
            title = Design.Label("今天从哪里开始？", 22, Design.Ink, true);
            title.Dock = DockStyle.None;
            title.TextAlign = ContentAlignment.MiddleLeft;
            actions = new[] {
                new LaunchCard("打开项目文件夹", "选择空文件夹或已有课程项目", "folder", StudioStyle.Accent, open),
                new LaunchCard("打开 Python 文件", "编辑脚本，按 F5 运行", "python", Color.FromArgb(71, 113, 100), openScript),
                new LaunchCard("打开 HTML 笔记", "读课堂讲义，选中段落提问", "book", Color.FromArgb(137, 105, 72), openNote),
                new LaunchCard("体验示例", "运行 Flask 问候页和配套笔记", "play", Color.FromArgb(112, 93, 145), sample)
            };
            Controls.Add(title);
            for (int i = 0; i < actions.Length; i++)
            {
                actions[i].TabIndex = i; Controls.Add(actions[i]);
            }
            if (!String.IsNullOrEmpty(lastPath) && (Directory.Exists(lastPath) || File.Exists(lastPath)))
            {
                recentTitle = Design.Label("最近打开", 9, Design.Muted, false);
                recentTitle.Dock = DockStyle.None;
                string name = Path.GetFileName(lastPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                recent = new LaunchCard(name.Length == 0 ? lastPath : name, lastPath, "clock", Design.Muted, delegate { resume(lastPath); });
                recent.TabIndex = actions.Length;
                tips.SetToolTip(recent, lastPath);
                Controls.Add(recentTitle); Controls.Add(recent);
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (Graphics g = CreateGraphics()) scale = Math.Max(.8f, g.DpiX / 96f);
            PerformLayout();
        }
        private int Px(int logical) { return (int)Math.Round(logical * scale); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (actions == null) return;
            int margin = ClientSize.Width < Px(700) ? Px(21) : Px(35);
            int width = Math.Max(Px(160), Math.Min(Px(605), ClientSize.Width - 2 * margin));
            int columns = width < Px(412) ? 1 : 2;
            int gap = Px(10), cardHeight = Px(columns == 2 ? 78 : 65);
            int titleHeight = Px(53), recentHeight = recent == null ? 0 : Px(101);
            int cardWidth = (width - gap * (columns - 1)) / columns;
            int rows = actions.Length / columns;
            int height = titleHeight + Px(11) + rows * cardHeight + (rows - 1) * gap + recentHeight;
            Size minimum = new Size(0, height + Px(32));
            if (AutoScrollMinSize != minimum) AutoScrollMinSize = minimum;
            int x = Math.Max(margin, (ClientSize.Width - width) / 2) + AutoScrollPosition.X;
            int y = Math.Max(Px(16), (int)((ClientSize.Height - height) * .43f)) + AutoScrollPosition.Y;
            title.SetBounds(x, y, width, titleHeight);
            y += titleHeight + Px(11);
            for (int i = 0; i < actions.Length; i++)
                actions[i].SetBounds(x + (i % columns) * (cardWidth + gap), y + (i / columns) * (cardHeight + gap), cardWidth, cardHeight);
            if (recent != null)
            {
                y += rows * cardHeight + (rows - 1) * gap + Px(15);
                recentTitle.SetBounds(x + Px(1), y, width, Px(25));
                recent.SetBounds(x, y + Px(27), width, Px(56));
            }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) tips.Dispose();
            base.Dispose(disposing);
        }

        private sealed class LaunchCard : StudioButton
        {
            private readonly string detail, glyph;
            private readonly Color tone;
            private readonly Font detailFont;

            internal LaunchCard(string caption, string detail, string glyph, Color tone, Action action)
            {
                Text = caption; this.detail = detail; this.glyph = glyph; this.tone = tone;
                AccessibleName = caption; AccessibleDescription = detail;
                BackColor = Color.White; ForeColor = Design.Ink;
                FlatAppearance.BorderSize = 1; FlatAppearance.BorderColor = Design.Line;
                Font = Design.Font(10, true); detailFont = Design.Font(8.5f, false);
                Cursor = Cursors.Hand; Click += delegate { action(); };
            }
            protected override int CornerRadius { get { return 11; } }

            protected override void DrawContent(Graphics g, Color ink)
            {
                float factor = Math.Max(.8f,g.DpiX / 96f);
                int iconBox = (int)Math.Round(36 * factor), left = (int)Math.Round(13 * factor);
                int gap = (int)Math.Round(11 * factor);
                var tile = new Rectangle(left, (Height - iconBox) / 2, iconBox, iconBox);
                using (GraphicsPath p = StudioStyle.Round(tile, 9 * factor))
                using (Brush b = new SolidBrush(StudioStyle.Mix(Color.White, tone, 9)))
                    g.FillPath(b,p);
                int glyphSize = (int)Math.Round(19 * factor);
                StudioStyle.DrawGlyph(g, glyph, tone, new Rectangle(tile.X + (iconBox - glyphSize) / 2,
                    tile.Y + (iconBox - glyphSize) / 2, glyphSize, glyphSize));
                int x = tile.Right + gap, w = Math.Max(1, Width - x - gap);
                int h1 = Font.Height + 2, h2 = detailFont.Height + 2;
                int y = (Height - h1 - h2 - 3) / 2;
                const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
                TextRenderer.DrawText(g, Text, Font, new Rectangle(x,y,w,h1), ink, flags);
                TextRenderer.DrawText(g, detail, detailFont, new Rectangle(x,y+h1+3,w,h2), Design.Muted, flags);
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing) detailFont.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
