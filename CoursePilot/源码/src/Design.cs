using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CoursePilot
{
    internal static class Design
    {
        internal static readonly Color Ink = Color.FromArgb(32, 41, 55);
        internal static readonly Color Muted = Color.FromArgb(94, 105, 121);
        internal static readonly Color Teal = StudioStyle.Accent;
        internal static readonly Color Pale = Color.FromArgb(234, 239, 252);
        internal static readonly Color Line = Color.FromArgb(220, 226, 234);
        internal static readonly Color Paper = Color.FromArgb(246, 248, 251);
        internal static readonly Color Navy = Color.FromArgb(40, 42, 46);
        internal static readonly Color RailText = Color.FromArgb(98, 100, 97);

        internal static Font Font(float size, bool bold)
        {
            return new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
        }
        internal static Label Label(string text, float size, Color color, bool bold)
        {
            return new Label { Text = text, Font = Font(size, bold), ForeColor = color, Dock = DockStyle.Fill,
                BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Margin = Padding.Empty };
        }
        internal static Button Button(string text, bool primary)
        {
            Button b = new StudioButton { Text = text, AutoSize = false, Height = 32, Width = 88,
                FlatStyle = FlatStyle.Flat, BackColor = primary ? Teal : Color.White, ForeColor = primary ? Color.White : Ink,
                Font = Font(9, false), Cursor = Cursors.Hand, UseVisualStyleBackColor = false, Margin = new Padding(3) };
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            b.FlatAppearance.BorderColor = Line;
            return b;
        }
        internal static TableLayoutPanel Table(int columns, int rows)
        {
            return new TableLayoutPanel { ColumnCount = columns, RowCount = rows, Dock = DockStyle.Fill,
                Margin = Padding.Empty, Padding = Padding.Empty, BackColor = Color.Transparent };
        }
        internal static void Row(TableLayoutPanel t, int height)
        {
            t.RowStyles.Add(height < 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
        }
        internal static void Col(TableLayoutPanel t, int width)
        {
            t.ColumnStyles.Add(width < 0 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.Absolute, width));
        }
        internal static void Bind(Button b, EventHandler action)
        {
            b.Click += action;
        }
    }

    internal class BrandMark : Control
    {
        public BrandMark()
        {
            DoubleBuffered = true;
            Size = new Size(42, 42);
            TabStop = false;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int size = Math.Min(Width, Height) - 2;
            if (size < 4) return;
            e.Graphics.TranslateTransform((Width - size) / 2f, (Height - size) / 2f);
            e.Graphics.ScaleTransform(size / 40f, size / 40f);
            using (var outline = StudioStyle.Round(new RectangleF(0, 0, 40, 40), 11))
            using (var bg = new SolidBrush(Design.Navy))
            using (var bracket = new Pen(Color.White, 2.7f))
            using (var slash = new Pen(Color.FromArgb(183, 195, 253), 2.9f))
            {
                e.Graphics.FillPath(bg, outline);
                bracket.StartCap = bracket.EndCap = slash.StartCap = slash.EndCap = LineCap.Round;
                bracket.LineJoin = LineJoin.Round;
                e.Graphics.DrawLines(bracket, new[] { new Point(13, 14), new Point(7, 20), new Point(13, 26) });
                e.Graphics.DrawLines(bracket, new[] { new Point(27, 14), new Point(33, 20), new Point(27, 26) });
                e.Graphics.DrawLine(slash, 17, 29, 23, 11);
            }
        }
    }

    internal class CodeEditor : UserControl
    {
        public readonly RichTextBox Box;
        private readonly CompletionRichTextBox input;
        private readonly Panel gutter;
        public bool HasCompletion { get { return input.HasCompletion; } }
        public bool IsComposing { get { return input.IsComposing; } }
        public event EventHandler CompletionAccepted { add { input.CompletionAccepted += value; } remove { input.CompletionAccepted -= value; } }
        public event EventHandler CompletionDismissed { add { input.CompletionDismissed += value; } remove { input.CompletionDismissed -= value; } }
        public event EventHandler CompositionChanged { add { input.CompositionChanged += value; } remove { input.CompositionChanged -= value; } }
        public bool ShowCompletion(string text) { return input.ShowCompletion(text); }
        public void ClearCompletion() { input.ClearCompletion(); }
        public CodeEditor()
        {
            BackColor = Color.White;
            input = new CompletionRichTextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, WordWrap = false,
                Font = new Font("Consolas", 11), BackColor = Color.White, ForeColor = Design.Ink, DetectUrls = false,
                AcceptsTab = true, HideSelection = false, ScrollBars = RichTextBoxScrollBars.Both, EnableAutoDragDrop = false };
            Box = input;
            Box.ContextMenuStrip = new ContextMenuStrip();
            Box.ContextMenuStrip.Items.Add("撤销输入", null, delegate { if (Box.CanUndo) Box.Undo(); });
            Box.ContextMenuStrip.Items.Add("复制", null, delegate { Box.Copy(); });
            Box.ContextMenuStrip.Items.Add("剪切", null, delegate { if (!Box.ReadOnly) Box.Cut(); });
            Box.ContextMenuStrip.Items.Add("粘贴", null, delegate { if (!Box.ReadOnly && Clipboard.ContainsText()) Box.SelectedText = Clipboard.GetText(); });
            gutter = new Panel { Dock = DockStyle.Left, Width = 48, BackColor = Color.White };
            gutter.Paint += PaintLines;
            Box.VScroll += delegate { gutter.Invalidate(); };
            Box.TextChanged += delegate { gutter.Invalidate(); };
            Box.Resize += delegate { gutter.Invalidate(); };
            Box.SelectionChanged += delegate { gutter.Invalidate(); };
            var viewport = new EditorScrollHost(Box);
            viewport.ScrolledByBar += delegate { input.Dismiss(); gutter.Invalidate(); };
            Controls.Add(viewport);
            Controls.Add(gutter);
            Padding = new Padding(0, 13, 4, 5);
        }

        public void LoadText(string relative, string text)
        {
            ClearCompletion();
            // Start the next document with a fresh viewport, including on older Rich Edit implementations.
            Box.Select(0, 0);
            if (Box.IsHandleCreated) Box.ScrollToCaret();
            string extension = System.IO.Path.GetExtension(relative ?? "");
            input.PairHtmlTags = extension.Equals(".html", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".htm", StringComparison.OrdinalIgnoreCase);
            text = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            string rtf = Syntax.Format(relative, text, Box.Font.SizeInPoints);
            if (rtf != null)
            {
                Box.Rtf = rtf;
                string rendered = Box.Text;
                // Some Rich Edit versions may keep the extra document paragraph.
                if (rendered.Length == text.Length + 1 && rendered.EndsWith("\n", StringComparison.Ordinal)
                    && rendered.StartsWith(text, StringComparison.Ordinal))
                {
                    Box.Select(text.Length, 1);
                    Box.SelectedText = "";
                }
            }
            if (rtf == null || !String.Equals(Box.Text, text, StringComparison.Ordinal))
            {
                Box.Text = text;
                Box.SelectAll();
                Box.SelectionColor = Design.Ink;
            }
            Box.Select(0, 0);
            Box.ClearUndo();
            Box.Modified = false;
            gutter.Invalidate();
        }

        private void PaintLines(object sender, PaintEventArgs e)
        {
            int first = EditorScrollMetrics.FirstVisibleLine(Box);
            for (int i = first; Box.IsHandleCreated; i++)
            {
                int y = EditorScrollMetrics.LineTop(Box, i);
                if (y >= Box.ClientSize.Height) break;
                TextRenderer.DrawText(e.Graphics, (i + 1).ToString(), Box.Font, new Rectangle(0, y, gutter.Width - 7, Box.Font.Height + 4),
                    Color.FromArgb(132, 151, 157), TextFormatFlags.Right | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
        }
    }
}
