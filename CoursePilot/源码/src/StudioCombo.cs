using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CoursePilot
{
    // The native ComboBox still owns its list, selection, keyboard handling and accessibility.
    // Only the closed face and the rows use the workbench's drawing style.
    internal sealed class StudioCombo : ComboBox, IMessageFilter
    {
        private static readonly Color Ink = Color.FromArgb(43, 47, 56);
        private static readonly Color Outline = Color.FromArgb(205, 210, 218);
        private static readonly Color HoverOutline = Color.FromArgb(151, 164, 187);
        private static readonly Color Accent = Color.FromArgb(67, 96, 191);
        private static readonly Color Tint = Color.FromArgb(237, 242, 255);
        private bool hovered, sizingFace, listOpen, navigating, explicitSelection, pendingSelection;
        private int openingIndex;
        private object openingItem;

        internal StudioCombo()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            DrawMode = DrawMode.OwnerDrawFixed;
            FlatStyle = FlatStyle.Flat;
            BackColor = Color.White;
            ForeColor = Ink;
            Cursor = Cursors.Hand;
            IntegralHeight = true;
            MaxDropDownItems = 10;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FitRow();
        }

        private int FaceHeight { get { return Math.Max(27, Font.Height + 10); } }
        private void FitRow()
        {
            ItemHeight = Math.Max(26, Font.Height + 9);
            Height = FaceHeight;
        }

        public override Size GetPreferredSize(Size proposed)
        {
            var preferred = base.GetPreferredSize(proposed);
            preferred.Height = FaceHeight;
            return preferred;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            FitNativeFace(FaceHeight);
        }

        private void FitNativeFace(int face)
        {
            if (sizingFace || !IsHandleCreated || Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            // Win32 owner-drawn lists need a separate height for the closed selection field (-1).
            const int getItemHeight = 0x154, setItemHeight = 0x153;
            var current = Message.Create(Handle, getItemHeight, new IntPtr(-1), IntPtr.Zero);
            base.WndProc(ref current);
            int height = Math.Max(Font.Height, face - 6);
            if (current.Result.ToInt32() == height) return;
            var update = Message.Create(Handle, setItemHeight, new IntPtr(-1), new IntPtr(height));
            sizingFace = true;
            try { base.WndProc(ref update); }
            finally { sizingFace = false; }
        }

        protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
        {
            // The face has its own height; the native list keeps the independently sized rows.
            int face = Dock == DockStyle.Fill && height > 0 ? Math.Min(FaceHeight, height) : FaceHeight;
            if (Dock == DockStyle.None && (Anchor & (AnchorStyles.Top | AnchorStyles.Bottom)) == 0 &&
                (specified & BoundsSpecified.Height) == 0) y += (height - face) / 2;
            base.SetBoundsCore(x, y, width, face, (specified & ~BoundsSpecified.Height) | BoundsSpecified.Width);
            FitNativeFace(face);
        }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); FitRow(); }
        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); FitList(); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && !DroppedDown) FitList();
            base.OnMouseDown(e);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!DroppedDown && (e.KeyCode == Keys.F4 || e.Alt && e.KeyCode == Keys.Down)) FitList();
            navigating = listOpen;
            try { base.OnKeyDown(e); }
            finally { navigating = false; }
        }
        public override int SelectedIndex
        {
            get { return base.SelectedIndex; }
            set
            {
                bool wasExplicit = explicitSelection;
                explicitSelection = !navigating;
                try { base.SelectedIndex = value; }
                finally { explicitSelection = wasExplicit; }
            }
        }

        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            Invalidate();
            if (listOpen && !explicitSelection) { pendingSelection = true; return; }
            if (listOpen) SnapshotSelection();
            base.OnSelectedIndexChanged(e);
        }

        private void SnapshotSelection()
        {
            openingIndex = SelectedIndex;
            openingItem = SelectedItem;
            pendingSelection = false;
        }

        protected override void OnDropDownClosed(EventArgs e)
        {
            Application.RemoveMessageFilter(this);
            listOpen = false;
            bool changed = pendingSelection && SelectedIndex != openingIndex;
            pendingSelection = false; openingItem = null;
            if (changed) base.OnSelectedIndexChanged(EventArgs.Empty);
            base.OnDropDownClosed(e);
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && listOpen) Application.RemoveMessageFilter(this);
            base.Dispose(disposing);
        }

        public bool PreFilterMessage(ref Message message)
        {
            const int keyDown = 0x100, systemKeyDown = 0x104;
            if (!listOpen || !DroppedDown || (message.Msg != keyDown && message.Msg != systemKeyDown) ||
                ((Keys)message.WParam.ToInt32() & Keys.KeyCode) != Keys.Escape) return false;
            // Cancel without switching the model, changing the Python environment or loading a new image.
            int original = openingItem == null ? -1 : Items.IndexOf(openingItem);
            if (openingItem == null || original >= 0) base.SelectedIndex = original;
            pendingSelection = false;
            DroppedDown = false;
            return true;
        }

        protected override void OnDropDown(EventArgs e)
        {
            FitList();
            SnapshotSelection();
            if (!listOpen) Application.AddMessageFilter(this);
            listOpen = true;
            base.OnDropDown(e);
            Invalidate();
        }

        private void FitList()
        {
            if (!IsHandleCreated || Width < 1) return;
            // Some WinForms versions position the list before raising DropDown. Focus and opening input
            // both prepare the width, including the first time a long project path is displayed.
            int available = Math.Max(1, Screen.FromControl(this).WorkingArea.Width - 12);
            int limit = Math.Min(available, Math.Max(Width, Font.Height * 40));
            int target = Math.Min(Width, limit);
            int margins = 27 + Font.Height + (Items.Count > MaxDropDownItems ? SystemInformation.VerticalScrollBarWidth : 0);
            using (var g = CreateGraphics())
            {
                string longest = "";
                int longestUnits = -1;
                for (int i = 0; i < Items.Count && target < limit; i++)
                {
                    string label = GetItemText(Items[i]);
                    if (i < 64 || i == SelectedIndex) target = Math.Max(target, Math.Min(LabelWidth(g, label) + margins, limit));
                    else
                    {
                        // Large classes can contain thousands of files. Measure a representative longest
                        // path instead of making a native text-layout call for every entry on each click.
                        int units = label.Length;
                        foreach (char ch in label) if (ch > 255) units++;
                        if (units > longestUnits) { longestUnits = units; longest = label; }
                    }
                }
                if (longest.Length > 0) target = Math.Max(target, Math.Min(LabelWidth(g, longest) + margins, limit));
            }
            if (DropDownWidth != target) DropDownWidth = Math.Max(1, target);
        }

        private int LabelWidth(Graphics g, string label)
        {
            return TextRenderer.MeasureText(g, label, Font, Size.Empty,
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
        }

        private static TextFormatFlags LabelFlags(string text, bool rtl)
        {
            TextFormatFlags trim = text.IndexOfAny(new[] { '/', '\\' }) >= 0 ? TextFormatFlags.PathEllipsis : TextFormatFlags.EndEllipsis;
            return trim | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                (rtl ? TextFormatFlags.RightToLeft | TextFormatFlags.Right : TextFormatFlags.Left);
        }

        private Color SurroundingColor()
        {
            for (Control control = Parent; control != null; control = control.Parent)
                if (control.BackColor.A == 255) return control.BackColor;
            return SystemColors.Control;
        }

        private static GraphicsPath FaceShape(Rectangle r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d < 2) { p.AddRectangle(r); return p; }
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var box = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            if (box.Width < 2 || box.Height < 2) return;
            bool contrast = SystemInformation.HighContrast, active = Focused || DroppedDown;
            Color fill = contrast ? SystemColors.Window : Enabled ? BackColor : SystemColors.Control;
            Color text = !Enabled ? SystemColors.GrayText : contrast ? SystemColors.WindowText : ForeColor;
            Color edge = !Enabled ? SystemColors.ControlDark : active ? (contrast ? SystemColors.Highlight : Accent) :
                contrast ? SystemColors.WindowText : hovered ? HoverOutline : Outline;
            var g = e.Graphics;
            using (var outside = new SolidBrush(SurroundingColor())) g.FillRectangle(outside, ClientRectangle);
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = FaceShape(box, contrast ? 0 : 5))
            using (var brush = new SolidBrush(fill))
            using (var pen = new Pen(edge))
            { g.FillPath(brush, shape); g.DrawPath(pen, shape); }
            bool rtl = RightToLeft == RightToLeft.Yes;
            float arrowX = rtl ? 12 : ClientSize.Width - 12, arrowY = ClientSize.Height / 2f;
            float dy = DroppedDown ? -2 : 2;
            using (var arrow = new Pen(!Enabled || contrast ? text : active ? Accent : Color.FromArgb(98, 108, 124), 1.6f))
            {
                arrow.LineJoin = LineJoin.Round; arrow.StartCap = arrow.EndCap = LineCap.Round;
                g.DrawLines(arrow, new[] { new PointF(arrowX-3.5f, arrowY-dy/2), new PointF(arrowX, arrowY+dy), new PointF(arrowX+3.5f, arrowY-dy/2) });
            }
            g.Restore(state);
            string label = SelectedIndex < 0 ? "" : GetItemText(SelectedItem);
            var content = new Rectangle(rtl ? 23 : 8, 0, Math.Max(0, Width - 31), Height);
            if (content.Width > 0) TextRenderer.DrawText(g, label, Font, content, text, LabelFlags(label, rtl));
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if ((e.State & DrawItemState.ComboBoxEdit) != 0 || e.Index < 0 || e.Index >= Items.Count) return;
            bool selected = (e.State & DrawItemState.Selected) != 0, rtl = RightToLeft == RightToLeft.Yes;
            bool contrast = SystemInformation.HighContrast;
            Color fill = selected ? (contrast ? SystemColors.Highlight : Tint) : (contrast ? SystemColors.Window : Color.White);
            Color ink = !Enabled ? SystemColors.GrayText : selected ? (contrast ? SystemColors.HighlightText : Accent) :
                contrast ? SystemColors.WindowText : ForeColor;
            using (var brush = new SolidBrush(fill)) e.Graphics.FillRectangle(brush, e.Bounds);
            string label = GetItemText(Items[e.Index]);
            int mark = Font.Height + 11;
            var content = new Rectangle(e.Bounds.X + (rtl ? mark : 9), e.Bounds.Y,
                Math.Max(0, e.Bounds.Width - mark - 9), e.Bounds.Height);
            if (content.Width > 0) TextRenderer.DrawText(e.Graphics, label, Font, content, ink, LabelFlags(label, rtl));
            if (SelectedIndex == e.Index)
            {
                float x = rtl ? e.Bounds.Left + 8 : e.Bounds.Right - 17, y = e.Bounds.Top + e.Bounds.Height / 2f;
                var state = e.Graphics.Save();
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var check = new Pen(contrast ? ink : Accent, 1.6f))
                {
                    check.LineJoin = LineJoin.Round;
                    e.Graphics.DrawLines(check, new[] { new PointF(x, y), new PointF(x+3, y+3), new PointF(x+9, y-3) });
                }
                e.Graphics.Restore(state);
            }
            base.OnDrawItem(e);
        }
    }
}
