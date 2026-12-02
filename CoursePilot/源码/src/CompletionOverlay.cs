using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CoursePilot
{
    // Keep proposed characters outside the native Rich Edit document and its undo history.
    internal sealed class CompletionRichTextBox : RichTextBox
    {
        private readonly CompletionOverlay overlay;
        private string insertion;
        private int anchor, revision, offeredRevision;
        private bool composing;
        private int eatCharacter;
        private const int StopGroupTyping = 0x0458; // EM_STOPGROUPTYPING

        [DllImport("user32.dll")]
        private static extern bool GetCaretPos(out Point point);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wparam, IntPtr lparam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wparam, string lparam);

        internal event EventHandler CompletionAccepted, CompletionDismissed, CompositionChanged;
        internal bool HasCompletion { get { return insertion != null; } }
        internal bool IsComposing { get { return composing; } }
        internal bool PairHtmlTags { get; set; }

        public CompletionRichTextBox()
        {
            overlay = new CompletionOverlay { Visible = false, TabStop = false };
            Controls.Add(overlay);
        }

        internal bool ShowCompletion(string value)
        {
            ClearCompletion();
            if (!Focused || !Enabled || ReadOnly || composing || SelectionLength != 0 ||
                String.IsNullOrWhiteSpace(value) || value.Length > 16384 || value.IndexOf('\0') >= 0)
                return false;
            value = value.Replace("\r\n", "\n").Replace('\r', '\n');
            int at = SelectionStart;
            Point caret;
            if (!GetCaretPos(out caret)) caret = GetPositionFromCharIndex(at);
            if (!ClientRectangle.Contains(caret)) return false;
            string document = Text;
            if (at > document.Length) return false;
            bool endOfLine = at == document.Length || document[at] == '\n' || document[at] == '\r';
            int lineStart = GetFirstCharIndexFromLine(GetLineFromCharIndex(at));
            int leftMargin = lineStart >= 0 ? GetPositionFromCharIndex(lineStart).X : 0;
            if (!overlay.Present(value, this, caret, leftMargin, endOfLine, at == document.Length)) return false;
            anchor = at;
            offeredRevision = revision;
            insertion = value;
            return true;
        }

        internal void ClearCompletion()
        {
            insertion = null;
            if (overlay != null) overlay.Hide();
        }

        internal void Dismiss()
        {
            ClearCompletion();
            if (CompletionDismissed != null) CompletionDismissed(this, EventArgs.Empty);
        }

        private void SetComposing(bool active)
        {
            if (active == composing) return;
            composing = active;
            ClearCompletion();
            if (CompositionChanged != null) CompositionChanged(this, EventArgs.Empty);
        }

        private void InsertUndoable(string text)
        {
            SendMessage(Handle, StopGroupTyping, IntPtr.Zero, IntPtr.Zero);
            SendMessage(Handle, 0x00C2, (IntPtr)1, text); // EM_REPLACESEL, can undo
            SendMessage(Handle, StopGroupTyping, IntPtr.Zero, IntPtr.Zero);
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (e.Handled || e.KeyChar != '>' || !PairHtmlTags || composing || ReadOnly || !Enabled ||
                !Focused || SelectionLength != 0) return;
            int caret = SelectionStart;
            string document = Text;
            string closer = HtmlTagPairing.ClosingTag(document, caret);
            if (closer == null) return;

            e.Handled = true;
            if (caret < document.Length && document[caret] == '>')
            {
                Select(caret + 1, 0);
                if (closer.Length != 0) InsertUndoable(closer);
            }
            else InsertUndoable(">" + closer);
            Select(caret + 1, 0);
            // TextChanged may have queued a prediction. This keystroke is complete locally.
            Dismiss();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Rich Edit can still receive the translated WM_CHAR for a handled dialog key.
            // A new keystroke ends the previous acceptance even if no translated char arrived.
            eatCharacter = 0;
            if (keyData == Keys.Tab && AcceptsTab && !composing && Focused && Enabled && !ReadOnly)
            {
                bool accept = HasCompletion && SelectionLength == 0 && SelectionStart == anchor && revision == offeredRevision;
                string value = accept ? insertion.Replace("\n", "\r") : "\t"; // CR is Rich Edit's paragraph separator.
                ClearCompletion();
                InsertUndoable(value);
                eatCharacter = 9;
                if (accept && CompletionAccepted != null) CompletionAccepted(this, EventArgs.Empty);
                return true;
            }
            if (keyData == Keys.Escape && !composing)
            {
                bool shown = HasCompletion;
                Dismiss();
                if (shown) { eatCharacter = 27; return true; }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            unchecked { revision++; }
            ClearCompletion();
            base.OnTextChanged(e);
        }
        protected override void OnSelectionChanged(EventArgs e)
        {
            if (HasCompletion && (SelectionStart != anchor || SelectionLength != 0)) ClearCompletion();
            base.OnSelectionChanged(e);
        }
        protected override void OnReadOnlyChanged(EventArgs e)
        {
            ClearCompletion();
            base.OnReadOnlyChanged(e);
        }
        protected override void OnLostFocus(EventArgs e)
        {
            SetComposing(false);
            Dismiss();
            base.OnLostFocus(e);
        }
        protected override void OnResize(EventArgs e)
        {
            ClearCompletion();
            base.OnResize(e);
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible) ClearCompletion();
            base.OnVisibleChanged(e);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case 0x0102: // WM_CHAR
                    if (eatCharacter != 0)
                    {
                        int handled = eatCharacter;
                        eatCharacter = 0;
                        if (m.WParam.ToInt64() == handled) { m.Result = IntPtr.Zero; return; }
                    }
                    break;
                case 0x010d: // WM_IME_STARTCOMPOSITION
                    SetComposing(true); break;
                case 0x010f: // WM_IME_COMPOSITION with GCS_COMPSTR
                    if ((m.LParam.ToInt64() & 8) != 0) SetComposing(true);
                    break;
                case 0x010e: // Commit through Rich Edit before notifying listeners.
                    base.WndProc(ref m); SetComposing(false); return;
                case 0x0114: case 0x0115: // WM_HSCROLL / WM_VSCROLL
                case 0x020a: case 0x020e: // mouse wheel
                case 0x0201: case 0x0204: // mouse button down
                    Dismiss(); break;
            }
            base.WndProc(ref m);
        }
    }

    internal sealed class CompletionOverlay : Control
    {
        private const int MaxLines = 4;
        private const TextFormatFlags TextFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
        private static readonly Color GrayText = Color.FromArgb(104, 122, 129);
        private string[] lines = new string[0];
        private string hint;
        private int lineHeight, firstOffset, otherOffset;
        private bool inline;

        public CompletionOverlay()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.ToolTip;
            AccessibleName = "代码补全预览";
        }

        internal bool Present(string text, RichTextBox box, Point caret, int margin, bool endOfLine, bool endOfFile)
        {
            string[] all = text.Split('\n');
            Size space = box.ClientSize;
            Font = box.Font;
            lineHeight = Math.Max(1, Font.Height);
            if (space.Width < 36 || space.Height < lineHeight) return false;
            int count = Math.Min(all.Length, MaxLines);
            // Inline text can safely use blank space after the line (or below the end of the file).
            // A bordered preview beside the line preserves an existing suffix or later code.
            int firstX = Math.Max(0, caret.X + 1), nextX = Math.Max(0, margin);
            int originX = count > 1 ? Math.Min(firstX, nextX) : firstX;
            inline = endOfLine && (all.Length == 1 || endOfFile) && all.Length <= MaxLines &&
                     caret.Y + count * lineHeight <= space.Height;
            lines = new string[count];
            int max = 0;
            for (int i = 0; i < count; i++)
            {
                string line = all[i].Length > 512 ? all[i].Substring(0, 512) + "…" : all[i];
                lines[i] = line.Replace("\t", "    ");
                int width = TextRenderer.MeasureText(lines[i], Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
                max = Math.Max(max, width);
                if ((i == 0 ? firstX : nextX) + width + 3 > space.Width) inline = false;
            }
            if (inline)
            {
                BackColor = box.BackColor;
                firstOffset = firstX - originX; otherOffset = nextX - originX;
                // The panel must not mask existing text to the left of the first-line caret.
                // For multiple lines use a region comprised of separate line rectangles.
                int width = Math.Min(space.Width - originX, max + Math.Max(firstOffset, otherOffset) + 3);
                Bounds = new Rectangle(originX, caret.Y, Math.Max(1, width), lineHeight * count);
                var region = new Region(); region.MakeEmpty();
                region.Union(new Rectangle(firstOffset, 0, Width - firstOffset, lineHeight));
                if (count > 1) region.Union(new Rectangle(otherOffset, lineHeight, Width - otherOffset, Height - lineHeight));
                SetRegion(region);
            }
            else
            {
                SetRegion(null);
                BackColor = Color.FromArgb(246, 249, 248);
                int below = space.Height - caret.Y - lineHeight, above = caret.Y;
                int available = Math.Max(below, above);
                int roomForLines = (available - 7) / lineHeight - 1;
                if (roomForLines < 1) return false;
                if (count > roomForLines) { count = roomForLines; Array.Resize(ref lines, count); }
                hint = all.Length <= count ? "Tab 采纳" : "Tab 采纳全部 " + all.Length + " 行";
                int footerWidth = TextRenderer.MeasureText(hint, Font).Width;
                int height = (count + 1) * lineHeight + 7;
                int width = Math.Min(space.Width, Math.Max(footerWidth, max) + 18);
                int x = Math.Max(0, Math.Min(caret.X, space.Width - width));
                int y = below >= height ? caret.Y + lineHeight : caret.Y - height;
                Bounds = new Rectangle(x, y, width, height);
            }
            AccessibleDescription = "按 Tab 采纳，按 Esc 忽略。" + text;
            Show(); BringToFront(); Invalidate();
            return true;
        }

        private void SetRegion(Region value)
        {
            Region previous = Region; Region = value;
            if (previous != null && previous != value) previous.Dispose();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!inline) ControlPaint.DrawBorder(e.Graphics, ClientRectangle, Design.Line, ButtonBorderStyle.Solid);
            for (int i = 0; i < lines.Length; i++)
            {
                int x = inline ? (i == 0 ? firstOffset : otherOffset) : 7;
                int y = (inline ? 0 : 3) + i * lineHeight;
                TextRenderer.DrawText(e.Graphics, lines[i], Font, new Rectangle(x, y, Math.Max(0, Width - x - 1), lineHeight), GrayText, TextFlags);
            }
            if (!inline)
                TextRenderer.DrawText(e.Graphics, hint, Font, new Rectangle(7, 3 + lines.Length * lineHeight, Width - 10, lineHeight),
                    Design.Teal, TextFlags | TextFormatFlags.Right);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084) { m.Result = (IntPtr)(-1); return; } // HTTRANSPARENT: clicks reach the editor.
            base.WndProc(ref m);
        }
    }
}
