using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CoursePilot
{
    internal interface IStudioScrollTarget
    {
        void MoveTo(EditorScrollRail rail, int target);
    }

    // The original Rich Edit keeps its native scroll range, text layout, caret and IME.
    // Sibling controls cover only the native scrollbar rectangles when those tracks are usable.
    internal sealed class EditorScrollHost : Panel, IStudioScrollTarget
    {
        private readonly RichTextBox box;
        private readonly EditorScrollMetrics metrics;
        private readonly EditorScrollRail vertical, horizontal;
        private bool refreshQueued;
        internal event EventHandler ScrolledByBar;

        internal EditorScrollHost(RichTextBox box)
        {
            this.box = box;
            Dock = DockStyle.Fill; Margin = Padding.Empty; TabStop = false;
            BackColor = box.BackColor;
            metrics = new EditorScrollMetrics(box);
            box.Dock = DockStyle.Fill;
            vertical = new EditorScrollRail(this, true);
            horizontal = new EditorScrollRail(this, false);
            box.TabIndex = 0; vertical.TabIndex = 1; horizontal.TabIndex = 2;
            Controls.Add(box); Controls.Add(vertical); Controls.Add(horizontal);
            vertical.BringToFront(); horizontal.BringToFront();
            box.HandleCreated += delegate { vertical.Unavailable = horizontal.Unavailable = false; QueueRefresh(); };
            box.HandleDestroyed += delegate { refreshQueued = false; vertical.Hide(); horizontal.Hide(); };
            box.VScroll += QueueRefresh; box.HScroll += QueueRefresh; box.MouseWheel += delegate { QueueRefresh(); };
            box.TextChanged += QueueRefresh; box.SelectionChanged += QueueRefresh;
            box.ContentsResized += delegate { QueueRefresh(); };
            box.FontChanged += QueueRefresh; box.Resize += QueueRefresh; box.VisibleChanged += QueueRefresh;
            SizeChanged += QueueRefresh; VisibleChanged += QueueRefresh;
        }

        protected override void OnSystemColorsChanged(EventArgs e)
        {
            base.OnSystemColorsChanged(e);
            QueueRefresh();
        }

        private void QueueRefresh(object sender, EventArgs e) { QueueRefresh(); }

        private void QueueRefresh()
        {
            if (refreshQueued || !IsHandleCreated || IsDisposed || Disposing) return;
            refreshQueued = true;
            BeginInvoke((MethodInvoker)delegate {
                refreshQueued = false;
                if (!IsDisposed && !Disposing) RefreshTracks();
            });
        }

        internal void RefreshTracks()
        {
            if (!Visible || !box.IsHandleCreated) return;
            RefreshTrack(vertical); RefreshTrack(horizontal);
        }

        internal bool CanScrollVertically(int wheelDelta)
        {
            int position, maximum, page;
            return wheelDelta != 0 && metrics.Read(true, out position, out maximum, out page) &&
                   (wheelDelta > 0 ? position > 0 : position < maximum);
        }

        internal void ScrollVerticallyByWheel(int delta)
        {
            int position, maximum, page;
            if (!metrics.Read(true, out position, out maximum, out page) || maximum <= 0) return;
            SyncTrack(vertical, position, maximum, page);
            vertical.Wheel(delta);
        }

        private void RefreshTrack(EditorScrollRail rail)
        {
            int position, maximum, page;
            Rectangle area;
            if (SystemInformation.HighContrast || rail.Unavailable ||
                !metrics.Read(rail.Vertical, out position, out maximum, out page) || maximum <= 0 ||
                !metrics.Bounds(rail.Vertical, out area))
            {
                rail.Hide(); return;
            }
            area.Offset(box.Location);
            area.Intersect(ClientRectangle);
            if (area.Width < 2 || area.Height < 2) { rail.Hide(); return; }
            if (rail.Bounds != area) rail.Bounds = area;
            SyncTrack(rail, position, maximum, page);
            if (!rail.Visible) { rail.Show(); rail.BringToFront(); }
        }

        private void SyncTrack(EditorScrollRail rail, int position, int maximum, int page)
        {
            int visiblePixels = rail.Vertical ? box.ClientSize.Height : box.ClientSize.Width;
            int unitPixels = rail.Vertical ? box.Font.Height : Math.Max(2, box.Font.Height / 2);
            int step = Math.Max(1, (int)Math.Round(page * (double)unitPixels / Math.Max(1, visiblePixels)));
            rail.Sync(position, maximum, page, step);
        }

        void IStudioScrollTarget.MoveTo(EditorScrollRail rail, int target)
        {
            if (!metrics.Move(rail.Vertical, target))
            {
                // If an older control cannot scroll programmatically, expose its native bar.
                rail.Unavailable = true; rail.Hide(); return;
            }
            if (ScrolledByBar != null) ScrolledByBar(this, EventArgs.Empty);
            RefreshTrack(rail); QueueRefresh();
        }
    }

    internal sealed class EditorScrollRail : Control
    {
        private readonly IStudioScrollTarget host;
        internal readonly bool Vertical;
        internal bool Unavailable;
        private int position, maximum, page, step, grabOffset, wheelDelta;
        private bool dragging, overThumb;

        internal EditorScrollRail(IStudioScrollTarget host, bool vertical)
        {
            this.host = host; Vertical = vertical;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true; Visible = false; Margin = Padding.Empty;
            BackColor = Color.FromArgb(249, 250, 252);
            AccessibleName = vertical ? "垂直滚动条" : "水平滚动条";
            AccessibleRole = AccessibleRole.ScrollBar;
        }

        internal void Sync(int value, int max, int visible, int increment)
        {
            if (value == position && max == maximum && visible == page && increment == step) return;
            position = value; maximum = max; page = visible; step = increment;
            AccessibleDescription = (int)Math.Round(100.0 * value / Math.Max(1, max)) +
                "%。方向键逐步滚动，Page Up 和 Page Down 翻页，Home 和 End 到两端。";
            Invalidate();
        }

        private int Length { get { return Vertical ? Height : Width; } }
        private int Thickness { get { return Vertical ? Width : Height; } }
        private int EndMargin { get { return Math.Min(3, Length / 8); } }
        private int TrackLength { get { return Math.Max(1, Length - 2 * EndMargin); } }
        private int ThumbLength
        {
            get
            {
                int proportional = (int)Math.Round(TrackLength * (double)page / Math.Max(1.0, (double)maximum + page));
                return Math.Min(TrackLength, Math.Max(Math.Min(20, Math.Max(5, TrackLength / 2)), proportional));
            }
        }
        private int Travel { get { return TrackLength - ThumbLength; } }
        private int ThumbStart { get { return EndMargin + (int)Math.Round(Travel * (double)position / Math.Max(1, maximum)); } }
        private int Axis(Point p) { return Vertical ? p.Y : p.X; }
        private bool HitsThumb(int point) { return point >= ThumbStart && point < ThumbStart + ThumbLength; }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int inset = Math.Max(1, Thickness / (overThumb || dragging ? 5 : 4));
            int breadth = Math.Max(2, Thickness - 2 * inset);
            RectangleF thumb = Vertical ? new RectangleF(inset, ThumbStart, breadth, ThumbLength) :
                new RectangleF(ThumbStart, inset, ThumbLength, breadth);
            Color color = dragging ? Color.FromArgb(113, 124, 144) :
                overThumb ? Color.FromArgb(147, 158, 176) : Color.FromArgb(180, 189, 202);
            using (var brush = new SolidBrush(color))
            using (var shape = StudioStyle.Round(thumb, Math.Min(thumb.Width, thumb.Height) / 2f))
                e.Graphics.FillPath(brush, shape);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
        }

        private void MoveBy(long delta)
        {
            host.MoveTo(this, (int)Math.Max(0L, Math.Min(maximum, position + delta)));
        }

        private int PageStep { get { return Math.Max(step, page - step); } }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int at = Axis(e.Location);
            if (HitsThumb(at))
            {
                dragging = true; grabOffset = at - ThumbStart; Capture = true; Invalidate();
            }
            else MoveBy(at < ThumbStart ? -PageStep : PageStep);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int at = Axis(e.Location);
            if (dragging && Travel > 0)
            {
                int offset = Math.Max(0, Math.Min(Travel, at - grabOffset - EndMargin));
                host.MoveTo(this, (int)Math.Round(maximum * (double)offset / Travel));
            }
            bool hovering = HitsThumb(at);
            if (hovering != overThumb) { overThumb = hovering; Invalidate(); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && dragging) Capture = false;
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) { dragging = false; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e); overThumb = false; Invalidate();
        }
        internal void Wheel(int delta)
        {
            int lines = SystemInformation.MouseWheelScrollLines;
            wheelDelta += delta;
            int notches = wheelDelta / 120; wheelDelta %= 120;
            if (notches != 0) MoveBy(-(long)notches * (lines < 0 ? PageStep : (long)lines * step));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            Wheel(e.Delta);
            var handled = e as HandledMouseEventArgs;
            if (handled != null) handled.Handled = true;
            base.OnMouseWheel(e);
        }
        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Up || keyData == Keys.Down ||
                keyData == Keys.Home || keyData == Keys.End || keyData == Keys.PageUp || keyData == Keys.PageDown ||
                base.IsInputKey(keyData);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyData)
            {
                case Keys.Left: case Keys.Up: MoveBy(-step); break;
                case Keys.Right: case Keys.Down: MoveBy(step); break;
                case Keys.PageUp: MoveBy(-PageStep); break;
                case Keys.PageDown: MoveBy(PageStep); break;
                case Keys.Home: host.MoveTo(this, 0); break;
                case Keys.End: host.MoveTo(this, maximum); break;
                default: return;
            }
            e.Handled = e.SuppressKeyPress = true;
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void WndProc(ref Message m)
        {
            // Keep the editor's focus/IME on pointer scrolling. Keyboard users can still tab to the rail.
            if (m.Msg == 0x0201)
            {
                SetStyle(ControlStyles.Selectable, false);
                try { base.WndProc(ref m); }
                finally { SetStyle(ControlStyles.Selectable, true); }
                return;
            }
            base.WndProc(ref m);
        }
    }
}
