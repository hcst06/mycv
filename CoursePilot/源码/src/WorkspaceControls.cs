using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CoursePilot
{
    internal sealed class CompletionSwitch : CheckBox
    {
        private bool hovering;

        public CompletionSwitch()
        {
            AutoSize = false;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovering = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovering = false; Invalidate(); }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
            Graphics g = e.Graphics;
            float scale = g.DpiX / 96f;
            int trackHeight = Math.Max(10, (int)Math.Round(14 * scale));
            int trackWidth = Math.Max(trackHeight + 5, (int)Math.Round(26 * scale));
            int top = (ClientSize.Height - trackHeight) / 2;
            var track = new RectangleF(1, top, trackWidth, trackHeight);
            Color active = Enabled ? Design.Teal : Design.Muted;
            Color fill = Checked ? active : Color.FromArgb(115, 125, 141);
            if (hovering && Enabled) fill = StudioStyle.Mix(fill, Design.Ink, 14);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pill = StudioStyle.Round(track, trackHeight / 2f))
            using (var brush = new SolidBrush(fill)) g.FillPath(brush, pill);
            float gap = Math.Max(1.5f, 2 * scale);
            float thumb = track.Height - 2 * gap;
            float x = Checked ? track.Right - gap - thumb : track.X + gap;
            g.FillEllipse(Brushes.White, x, track.Y + gap, thumb, thumb);
            int labelX = (int)Math.Ceiling(track.Right + 5 * scale);
            var label = new Rectangle(labelX, 0, Math.Max(0, Width - labelX), Height);
            TextRenderer.DrawText(g, Text, Font, label, Enabled ? Design.Ink : SystemColors.GrayText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -1, -1));
        }
    }

    internal sealed class AssistantDivider : Control
    {
        private readonly Func<int> currentWidth;
        private readonly Action<int> resizePanel;
        private readonly Action resetPanel;
        private int startX, startWidth;
        private bool dragging, hovering;

        internal AssistantDivider(Func<int> currentWidth, Action<int> resizePanel, Action resetPanel)
        {
            this.currentWidth = currentWidth; this.resizePanel = resizePanel; this.resetPanel = resetPanel;
            Dock = DockStyle.Fill; Margin = Padding.Empty; Cursor = Cursors.VSplit;
            BackColor = Color.White; TabStop = true; AccessibleRole = AccessibleRole.Grip;
            AccessibleName = "调整问 AI 面板宽度"; AccessibleDescription = "左右方向键移动分隔线，双击或按 Home 恢复默认宽度。";
            SetStyle(ControlStyles.Selectable | ControlStyles.StandardDoubleClick | ControlStyles.StandardClick |
                ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); if (e.Button != MouseButtons.Left || e.Clicks != 1) return;
            Focus(); startX = PointToScreen(e.Location).X; startWidth = currentWidth();
            dragging = true; Capture = true; Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); if (dragging) resizePanel(startWidth + startX - PointToScreen(e.Location).X);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e); if (e.Button == MouseButtons.Left) { dragging = false; Capture = false; Invalidate(); }
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e); if (!Capture) { dragging = false; Invalidate(); }
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); if (e.Button == MouseButtons.Left) resetPanel(); }
        protected override bool IsInputKey(Keys key)
        {
            return key == Keys.Left || key == Keys.Right || key == Keys.Home || base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyData == Keys.Home) resetPanel();
            else if (e.KeyData == Keys.Left || e.KeyData == Keys.Right)
                resizePanel(currentWidth() + (e.KeyCode == Keys.Left ? 16 : -16));
            else { base.OnKeyDown(e); return; }
            e.Handled = e.SuppressKeyPress = true;
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovering = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovering = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            bool emphasis = dragging || hovering || (Focused && ShowFocusCues);
            bool highContrast = SystemInformation.HighContrast;
            Color accent = highContrast ? SystemColors.Highlight : Design.Teal;
            Color line = highContrast ? SystemColors.WindowText : Design.Line;
            Graphics g = e.Graphics;
            if (highContrast) g.Clear(SystemColors.Window);
            int center = Width / 2;
            using (var pen = new Pen(emphasis ? accent : line)) g.DrawLine(pen, center, 0, center, Height);
            float scale = g.DpiX / 96f;
            float gripWidth = Math.Min(Math.Max(2f, (emphasis ? 3f : 2f) * scale), Math.Max(1, Width - 2));
            float gripHeight = Math.Min(Height, 28 * scale);
            if (gripHeight < 2) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var grip = StudioStyle.Round(new RectangleF(center - gripWidth / 2, (Height - gripHeight) / 2, gripWidth, gripHeight), gripWidth / 2))
            using (var brush = new SolidBrush(emphasis ? accent : (highContrast ? line : Color.FromArgb(164, 175, 192)))) g.FillPath(brush, grip);
        }
    }
}
