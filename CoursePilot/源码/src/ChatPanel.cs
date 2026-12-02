using System;
using System.Drawing;
using System.Windows.Forms;

namespace CoursePilot
{
    internal partial class MainWindow
    {
        private readonly ChatTranscript conversation = new ChatTranscript();
        private Button copyLatest;

        private Control BuildAssistant()
        {
            var panel = Design.Table(1, 6);
            panel.BackColor = Color.White; panel.Padding = new Padding(12, 3, 12, 10);
            panel.Margin = new Padding(0, 1, 0, 0);
            Design.Col(panel, -1);
            foreach (int height in new[] { 47, 31, 25, -1, 0, 126 }) Design.Row(panel, height);

            var tools = Design.Table(3, 1); Design.Col(tools, 27); Design.Col(tools, -1); Design.Col(tools, 32);
            Design.Row(tools, -1);
            var mark = new PictureBox { Dock = DockStyle.Fill, Margin = Padding.Empty, SizeMode = PictureBoxSizeMode.CenterImage,
                Image = StudioStyle.Glyph("spark", Design.Ink, 18), TabStop = false };
            tools.Controls.Add(mark, 0, 0); tools.Controls.Add(Design.Label("问 AI", 12, Design.Ink, true), 1, 0);
            copyLatest = StudioStyle.IconButton("", "copy", false);
            copyLatest.Size = new Size(28, 27); copyLatest.Anchor = AnchorStyles.Right;
            copyLatest.AccessibleName = "复制最近回复"; copyLatest.Enabled = false;
            tips.SetToolTip(copyLatest, copyLatest.AccessibleName);
            copyLatest.Click += delegate { if (answer != null && !answer.IsDisposed && answer.TextLength > 0)
                Attempt(delegate { Clipboard.SetText(answer.Text); SetStatus("已复制最近回复"); }); };
            tools.Controls.Add(copyLatest, 2, 0); panel.Controls.Add(tools, 0, 0);

            var options = Design.Table(2, 1); Design.Col(options, -1); Design.Col(options, 103); Design.Row(options, -1);
            SetupCombo(mode, new[] { Assistant.Modes[0], Assistant.Modes[1], Assistant.Modes[2], "整个项目" }); mode.SelectedIndex = 2; mode.AccessibleName = "任务类型";
            mode.Anchor = AnchorStyles.Left | AnchorStyles.Right; mode.Margin = new Padding(0, 0, 5, 0);
            bool wasProject = false;
            mode.SelectedIndexChanged += delegate {
                if (wasProject != ProjectMode && question.IsHandleCreated) ResetDiscussion();
                wasProject = ProjectMode;
                UpdateScope();
                if (projectActions != null) UpdateControls();
            };
            references = StudioStyle.IconButton("参考文件 (0)", "file", false);
            references.Dock = DockStyle.Fill; references.Margin = new Padding(0, 2, 0, 2);
            references.Click += delegate { Attempt(delegate { if (ProjectMode) PreviewProjectContext(); else ChooseReferences(); }); };
            options.Controls.Add(mode, 0, 0); options.Controls.Add(references, 1, 0); panel.Controls.Add(options, 0, 1);
            pairMaterial.Text = "结合配套材料"; pairMaterial.Checked = true; pairMaterial.AutoEllipsis = true;
            pairMaterial.Font = Design.Font(8.5f, false); pairMaterial.ForeColor = Design.Muted;
            pairMaterial.Dock = DockStyle.Fill; pairMaterial.Margin = new Padding(1, 0, 0, 0);
            pairMaterial.CheckedChanged += delegate { UpdateScope(); };
            panel.Controls.Add(pairMaterial, 0, 2);

            var messages = new TranscriptViewport(conversation) { Dock = DockStyle.Fill, Margin = new Padding(0, 5, 0, 6) };
            panel.Controls.Add(messages, 0, 3);
            review = StudioStyle.IconButton("审阅 AI 修改", "file", false);
            review.Dock = DockStyle.Fill; review.Margin = new Padding(0, 0, 0, 4); review.Enabled = false; review.Visible = false;
            review.Click += delegate { Attempt(ReviewProposal); };
            BuildProjectActions(panel);
            review.EnabledChanged += delegate { UpdateProjectActions(); };

            var compose = StudioStyle.Card(Color.White, Design.Line, 10);
            compose.Dock = DockStyle.Fill; compose.Margin = Padding.Empty; compose.Padding = new Padding(9, 6, 8, 6);
            var entry = Design.Table(1, 3); Design.Col(entry, -1); Design.Row(entry, 19); Design.Row(entry, -1); Design.Row(entry, 30);
            scope = Design.Label("选中代码或笔记后提问", 8, Design.Muted, false);
            entry.Controls.Add(scope, 0, 0);
            question.Multiline = true; question.MaxLength = 6000; question.ScrollBars = ScrollBars.Vertical;
            question.ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : Design.Ink;
            question.BackColor = SystemInformation.HighContrast ? SystemColors.Window : Color.White;
            question.Font = Design.Font(10, false); question.BorderStyle = BorderStyle.None;
            question.AccessibleName = "你的问题或优化要求"; question.Margin = Padding.Empty;
            var input = new PromptViewport(question) { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 2) };
            var placeholder = Design.Label("输入你的问题…", 10, Design.Muted, false);
            if (SystemInformation.HighContrast) { placeholder.BackColor = SystemColors.Window; placeholder.ForeColor = SystemColors.WindowText; }
            placeholder.Dock = DockStyle.None; placeholder.AutoSize = true; placeholder.Location = Point.Empty;
            placeholder.Click += delegate { question.Focus(); };
            question.TextChanged += delegate { placeholder.Visible = !question.Focused && question.TextLength == 0; };
            question.Enter += delegate { placeholder.Visible = false; };
            question.Leave += delegate { placeholder.Visible = question.TextLength == 0; };
            input.Controls.Add(placeholder); placeholder.BringToFront(); entry.Controls.Add(input, 0, 1);
            var actions = Design.Table(2, 1); Design.Col(actions, -1); Design.Col(actions, 71); Design.Row(actions, -1);
            actions.Controls.Add(BuildPermissionPicker(), 0, 0);
            submit = StudioStyle.IconButton("发送", "arrow-up", true); submit.Dock = DockStyle.Fill;
            submit.Margin = Padding.Empty; submit.AccessibleName = "发送或取消请求";
            tips.SetToolTip(submit, "发送问题（Ctrl+Enter），请求期间点击可取消。");
            submit.Click += delegate { Attempt(StartOrCancel); };
            actions.Controls.Add(submit, 1, 0); entry.Controls.Add(actions, 0, 2);
            compose.Controls.Add(entry); panel.Controls.Add(compose, 0, 5);
            return panel;
        }
    }

    // A standard multiline EDIT always reserves its vertical scrollbar. Clip only the
    // empty track, so typing across the threshold never recreates the input or its undo buffer.
    internal sealed class PromptViewport : Panel
    {
        readonly TextBox box;
        bool fitting;

        internal PromptViewport(TextBox box)
        {
            this.box = box; BackColor = box.BackColor; TabStop = false;
            box.Dock = DockStyle.None; Controls.Add(box);
            box.TextChanged += delegate { Fit(); };
            box.FontChanged += delegate { Fit(); };
            box.HandleCreated += delegate { Fit(); };
            ClientSizeChanged += delegate { Fit(); };
        }

        void Fit()
        {
            if (fitting || !box.IsHandleCreated || ClientSize.Width < 1 || ClientSize.Height < 1) return;
            fitting = true;
            try
            {
                int width = ClientSize.Width, height = ClientSize.Height;
                int gutter = SystemInformation.VerticalScrollBarWidth;
                bool wasClipped = box.Width > width;
                box.SetBounds(0, 0, width + (wasClipped ? gutter : 0), height);
                int last = Math.Max(0, box.TextLength - 1);
                int lines = box.GetLineFromCharIndex(last) + 1;
                if (box.TextLength > 0 && (box.Text[last] == '\n' || box.Text[last] == '\r')) lines++;
                // Use the native line spacing when available; font fallback and DPI may differ.
                int lineHeight = box.Font.Height;
                int next = box.GetFirstCharIndexFromLine(1);
                if (next >= 0)
                {
                    int spacing = box.GetPositionFromCharIndex(next).Y - box.GetPositionFromCharIndex(0).Y;
                    if (spacing > 0) lineHeight = spacing;
                }
                bool fits = box.TextLength == 0 || lines * lineHeight <= height;
                box.Width = width + (fits ? gutter : 0);
            }
            finally { fitting = false; }
        }
    }

    // FlowLayoutPanel owns the thread's scroll position and accessibility. The same
    // track used for the editor occupies the system scrollbar strip only while needed.
    internal sealed class TranscriptViewport : Panel, IStudioScrollTarget
    {
        readonly ChatTranscript transcript;
        readonly EditorScrollRail rail;
        bool queued;

        internal TranscriptViewport(ChatTranscript transcript)
        {
            this.transcript = transcript; BackColor = transcript.BackColor; TabStop = false;
            transcript.Dock = DockStyle.Fill; transcript.Margin = Padding.Empty;
            rail = new EditorScrollRail(this, true) { AccessibleName = "对话记录垂直滚动条" };
            Controls.Add(transcript); Controls.Add(rail); rail.BringToFront();
            transcript.Scroll += delegate { QueueRefresh(); };
            transcript.Layout += delegate { QueueRefresh(); };
            transcript.MouseWheel += delegate { QueueRefresh(); };
            transcript.VisibleChanged += delegate { QueueRefresh(); };
            transcript.ViewChanged += delegate { QueueRefresh(); };
            SizeChanged += delegate { QueueRefresh(); };
        }

        protected override void OnSystemColorsChanged(EventArgs e) { base.OnSystemColorsChanged(e); QueueRefresh(); }

        void QueueRefresh()
        {
            if (!IsHandleCreated || IsDisposed || Disposing || queued) return;
            queued = true;
            BeginInvoke((MethodInvoker)delegate { queued = false; if (!IsDisposed && !Disposing) RefreshTrack(); });
        }

        void RefreshTrack()
        {
            var bar = transcript.VerticalScroll;
            int page = Math.Max(1, bar.LargeChange);
            int max = bar.Maximum - bar.Minimum - page + 1;
            if (SystemInformation.HighContrast || !bar.Visible || max <= 0 || !transcript.Visible)
            { rail.Hide(); return; }
            int track = Math.Min(transcript.Width, SystemInformation.VerticalScrollBarWidth);
            int height = transcript.Height - (transcript.HorizontalScroll.Visible ? SystemInformation.HorizontalScrollBarHeight : 0);
            rail.SetBounds(transcript.Right - track, transcript.Top, track, Math.Max(0, height));
            rail.Sync(Math.Max(0, -transcript.AutoScrollPosition.Y), max, page, Math.Max(1, transcript.Font.Height));
            rail.Show();
        }

        void IStudioScrollTarget.MoveTo(EditorScrollRail sender, int target)
        {
            transcript.AutoScrollPosition = new Point(-transcript.AutoScrollPosition.X, target);
            RefreshTrack();
        }
    }

    // Each message owns a native selectable text surface, with its height fitted to the current sidebar width.
    internal sealed class ChatTranscript : FlowLayoutPanel
    {
        bool fitting;
        internal event EventHandler ViewChanged;
        internal ChatTranscript()
        {
            AutoScroll = true; BackColor = Color.White; WrapContents = false;
            FlowDirection = FlowDirection.TopDown; Padding = Padding.Empty; AccessibleName = "助手对话";
            ClientSizeChanged += delegate { FitMessages(); };
        }
        private int MessageWidth
        {
            get
            {
                int viewport = Width - (VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0);
                return Math.Max(96, Math.Min(viewport, ClientSize.Width) - 2);
            }
        }
        internal void ScrollFromMessage(int delta)
        {
            OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, 0, 0, delta));
        }
        private void FitMessages()
        {
            if (fitting) return;
            fitting = true;
            SuspendLayout();
            try { foreach (Control child in Controls) ((ChatTurn)child).Fit(MessageWidth); }
            finally { ResumeLayout(); fitting = false; }
        }
        internal void Reset()
        {
            SuspendLayout();
            try { while (Controls.Count != 0) Controls[Controls.Count - 1].Dispose(); }
            finally { ResumeLayout(); }
        }
        internal RichTextBox Append(string author, string text, bool student)
        {
            var turn = new ChatTurn(author, text, student);
            int width = MessageWidth;
            turn.Fit(width); Controls.Add(turn);
            if (MessageWidth != width) FitMessages();
            if (IsHandleCreated && Visible) ScrollControlIntoView(turn);
            if (ViewChanged != null) ViewChanged(this, EventArgs.Empty);
            return turn.Body;
        }
    }

    internal sealed class ChatMessageText : RichTextBox
    {
        protected override void WndProc(ref Message m)
        {
            const int MouseWheel = 0x020A;
            if (m.Msg == MouseWheel && ((long)m.WParam & 12) == 0)
            {
                int delta = (short)((long)m.WParam >> 16);
                var transcript = FindTranscript();
                if (transcript != null && transcript.VerticalScroll.Visible && delta != 0)
                {
                    var host = Parent as EditorScrollHost;
                    if (ScrollBars != RichTextBoxScrollBars.None && host != null && host.CanScrollVertically(delta))
                        host.ScrollVerticallyByWheel(delta);
                    else transcript.ScrollFromMessage(delta);
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            base.WndProc(ref m);
        }

        ChatTranscript FindTranscript()
        {
            for (Control next = Parent; next != null; next = next.Parent)
                if (next is ChatTranscript) return (ChatTranscript)next;
            return null;
        }
    }

    internal sealed class ChatTurn : Panel
    {
        internal readonly RichTextBox Body;
        private readonly EditorScrollHost bodyHost;
        private readonly Panel surface;
        private readonly Label caption;
        private readonly bool student;
        private int fittedWidth;
        internal ChatTurn(string author, string text, bool student)
        {
            this.student = student; Margin = new Padding(0, 5, 0, 5); BackColor = Color.White;
            Color tint = student ? Color.FromArgb(237, 242, 255) : Color.White;
            surface = student ? StudioStyle.Card(tint, tint, 10) : new Panel { BackColor = Color.White };
            caption = Design.Label(author.Replace("你  /  ", "你 · "), 8, Design.Muted, true);
            caption.Dock = DockStyle.None;
            Body = new ChatMessageText { Text = text, ReadOnly = true, DetectUrls = false, BorderStyle = BorderStyle.None,
                WordWrap = true, ScrollBars = RichTextBoxScrollBars.None, HideSelection = false, TabStop = true,
                BackColor = SystemInformation.HighContrast ? SystemColors.Window : tint,
                ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : Design.Ink,
                Font = Design.Font(9.75f, false), AccessibleName = author + "的消息" };
            bodyHost = new EditorScrollHost(Body) { Dock = DockStyle.None };
            surface.Controls.Add(caption); surface.Controls.Add(bodyHost); Controls.Add(surface);
        }
        internal void Fit(int width)
        {
            if (width == fittedWidth) return;
            fittedWidth = width;
            int indent = student ? Math.Min(31, width / 8) : 0, cardWidth = width - indent;
            int pad = student ? 9 : 1;
            int inner = Math.Max(40, cardWidth - 2 * pad);
            const int maxHeight = 540;
            int measured = Body.TextLength > 18000 ? maxHeight + 1 :
                TextRenderer.MeasureText(Body.Text + " ", Body.Font, new Size(inner - 3, Int32.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Height + 5;
            int top = student ? 7 : 1;
            caption.SetBounds(pad, top, inner, 18);
            // Rich Edit uses fallback CJK fonts and slightly different wrapping than DrawText.
            // Measure its final character after setting the actual wrap width.
            bodyHost.Width = inner;
            if (measured <= maxHeight && Body.TextLength > 0)
            {
                int native = Body.GetPositionFromCharIndex(Body.TextLength - 1).Y - Body.GetPositionFromCharIndex(0).Y;
                measured = Math.Max(measured, native + Body.Font.Height + 8);
            }
            int height = Math.Max(Body.Font.Height + 5, Math.Min(measured, maxHeight));
            var bars = measured > maxHeight ? RichTextBoxScrollBars.Vertical : RichTextBoxScrollBars.None;
            if (bars != Body.ScrollBars)
            {
                int start = Body.SelectionStart, length = Body.SelectionLength;
                Body.ScrollBars = bars;
                if (Body.SelectionStart != start || Body.SelectionLength != length) Body.Select(start, length);
            }
            bodyHost.SetBounds(pad, top + 20, inner, height);
            Size = new Size(width, top + 20 + height + (student ? 7 : 3));
            surface.SetBounds(indent, 0, cardWidth, Height);
        }
    }
}
