using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace CoursePilot
{
    internal static class StudioStyle
    {
        internal static readonly Color Accent = Color.FromArgb(73, 102, 205);

        internal static GraphicsPath Round(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(Math.Max(1, 2 * radius), Math.Min(r.Width, r.Height));
            if (d <= 1) { path.AddRectangle(r); return path; }
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure(); return path;
        }

        internal static Color Mix(Color a, Color b, int percent)
        {
            return Color.FromArgb((a.R * (100 - percent) + b.R * percent) / 100,
                (a.G * (100 - percent) + b.G * percent) / 100, (a.B * (100 - percent) + b.B * percent) / 100);
        }

        internal static Color SurfaceBehind(Control control)
        {
            for (Control p = control.Parent; p != null; p = p.Parent)
                if (p.BackColor.A == 255) return p.BackColor;
            return Design.Paper;
        }

        internal static Bitmap Glyph(string name, Color color, int size)
        {
            size = Math.Max(1, size);
            Bitmap image = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(image)) DrawGlyph(g, name, color, new Rectangle(0, 0, size, size));
            return image;
        }

        private static void Lines(Graphics g, Pen p, params int[] coords)
        {
            Point[] points = new Point[coords.Length / 2];
            for (int i = 0; i < points.Length; i++) points[i] = new Point(coords[2 * i], coords[2 * i + 1]);
            g.DrawLines(p, points);
        }
        internal static void DrawGlyph(Graphics g, string name, Color color, Rectangle bounds)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            GraphicsState save = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(bounds.X, bounds.Y); g.ScaleTransform(bounds.Width / 24f, bounds.Height / 24f);
                using (Pen pen = new Pen(color, 1.6f))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                    switch (name)
                    {
                        case "home": Lines(g,pen,3,11,12,3,21,11); Lines(g,pen,5,10,5,20,10,20,10,14,14,14,14,20,19,20,19,10); break;
                        case "folder": Lines(g,pen,3,7,3,5,9,5,12,8,20,8,20,19,3,19,3,7,9,7); break;
                        case "file": Lines(g,pen,6,3,14,3,19,8,19,21,6,21,6,3); Lines(g,pen,14,3,14,8,19,8); Lines(g,pen,9,13,16,13); Lines(g,pen,9,16,14,16); break;
                        case "python": case "code": Lines(g,pen,8,7,3,12,8,17); Lines(g,pen,16,7,21,12,16,17); Lines(g,pen,14,4,10,20); break;
                        case "book": g.DrawBezier(pen,3,5,6,4,9,4,12,7); g.DrawBezier(pen,12,7,15,4,18,4,21,5);
                            Lines(g,pen,3,5,3,18); g.DrawBezier(pen,3,18,7,17,10,18,12,20);
                            g.DrawBezier(pen,12,20,15,18,18,17,21,18); Lines(g,pen,21,18,21,5); Lines(g,pen,12,7,12,20); break;
                        case "spark": Lines(g,pen,10,3,12,9,18,11,12,13,10,19,8,13,2,11,8,9,10,3); Lines(g,pen,19,3,19,7); Lines(g,pen,17,5,21,5); break;
                        case "terminal": using (var path = Round(new RectangleF(2.8f,4.2f,18.4f,15.5f),2.7f))g.DrawPath(pen,path);
                            Lines(g,pen,6,9,9,12,6,15); Lines(g,pen,12,15,16,15); break;
                        case "settings": g.DrawEllipse(pen,9,9,6,6);
                            Lines(g,pen,10,3,14,3,15,6,17,7,20,7,22,10,20,12,20,14,21,16,19,19,16,18,14,19,13,21,10,21,9,19,7,18,4,19,2,16,4,14,4,11,2,9,4,6,7,7,9,6,10,3); break;
                        case "send": Lines(g,pen,3,10,21,3,15,21,11,14,3,10); Lines(g,pen,11,14,21,3); break;
                        case "play": Lines(g,pen,7,4,20,12,7,20,7,4); break;
                        case "stop": using (var path = Round(new RectangleF(5,5,14,14),2)) g.DrawPath(pen,path); break;
                        case "chevron-down": Lines(g,pen,6,9,12,15,18,9); break;
                        case "chevron-up": Lines(g,pen,6,15,12,9,18,15); break;
                        case "chevron-left": Lines(g,pen,15,6,9,12,15,18); break;
                        case "chevron-right": Lines(g,pen,9,6,15,12,9,18); break;
                        case "arrow-up": Lines(g,pen,5,12,12,5,19,12); Lines(g,pen,12,5,12,20); break;
                        case "arrow-up-right": case "external": Lines(g,pen,6,18,18,6,8,6); Lines(g,pen,18,6,18,16); break;
                        case "refresh": g.DrawArc(pen,4,4,16,16,20,265); Lines(g,pen,16,3,19,7,14,8); break;
                        case "plus": Lines(g,pen,5,12,19,12); Lines(g,pen,12,5,12,19); break;
                        case "search": g.DrawEllipse(pen,4,4,12,12); Lines(g,pen,15,15,21,21); break;
                        case "panel": case "monitor": using(var path=Round(new RectangleF(3,4,18,14),2))g.DrawPath(pen,path);
                            if(name=="panel") Lines(g,pen,9,5,9,17); else {Lines(g,pen,12,18,12,21); Lines(g,pen,8,21,16,21);} break;
                        case "copy": using(var path=Round(new RectangleF(8,8,12,13),2))g.DrawPath(pen,path);
                            Lines(g,pen,16,6,16,3,4,3,4,16,6,16); break;
                        case "link": g.DrawArc(pen,3,11,11,10,30,255); g.DrawArc(pen,10,3,11,10,210,255); Lines(g,pen,8,16,16,8); break;
                        case "check": Lines(g,pen,4,12,9,17,20,6); break;
                        case "undo": Lines(g,pen,9,4,4,9,9,14); g.DrawBezier(pen,5,9,21,5,23,17,12,20); break;
                        case "save": Lines(g,pen,4,3,16,3,21,8,21,21,4,21,4,3); Lines(g,pen,8,3,8,9,16,9,16,3); Lines(g,pen,8,21,8,14,17,14,17,21); break;
                        case "close": case "clear": Lines(g,pen,6,6,18,18); Lines(g,pen,18,6,6,18); break;
                        case "clock": g.DrawEllipse(pen,3,3,18,18); Lines(g,pen,12,7,12,12,16,14); break;
                        case "more": using (var brush=new SolidBrush(color)) for (int i=0;i<3;i++)g.FillEllipse(brush,3+7*i,10,3,3); break;
                        default: g.DrawEllipse(pen,5,5,14,14); break;
                    }
                }
            }
            finally { g.Restore(save); }
        }

        internal static Button IconButton(string text, string glyph, bool primary)
        {
            var button = (StudioButton)Design.Button(text, primary); button.GlyphName = glyph; return button;
        }

        internal static Panel Card(Color fill, Color border, int radius)
        {
            return new SurfacePanel(fill, border, radius);
        }

        private sealed class SurfacePanel : Panel
        {
            private readonly Color border;
            private readonly int radius;
            public SurfacePanel(Color fill, Color border, int radius)
            {
                BackColor = fill; this.border = border; this.radius = radius; DoubleBuffered = true; ResizeRedraw = true;
            }
            protected override void OnPaintBackground(PaintEventArgs e)
            {
                e.Graphics.Clear(SurfaceBehind(this));
                if (Width < 2 || Height < 2) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var shape = Round(new RectangleF(.5f,.5f,Width-1,Height-1),radius))
                using (var fill = new SolidBrush(BackColor))
                using (var outline = new Pen(border))
                { e.Graphics.FillPath(fill,shape); e.Graphics.DrawPath(outline,shape); }
            }
        }
    }

    internal class StudioButton : Button
    {
        internal string GlyphName;
        protected bool Hovered, Pressed;
        internal StudioButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat; UseVisualStyleBackColor = false;
        }
        protected override void OnMouseEnter(EventArgs e) { Hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hovered = Pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Pressed = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { Pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 2 || Height < 2) return;
            Graphics g = e.Graphics;
            bool dark = BackColor.GetBrightness() < .55f;
            Color fill = BackColor;
            if (!Enabled) fill = StudioStyle.Mix(StudioStyle.SurfaceBehind(this), BackColor, 34);
            else if (Hovered || Pressed) fill = StudioStyle.Mix(fill, dark ? Color.White : Design.Ink, Pressed ? 13 : 6);
            Color ink = Enabled ? ForeColor : Color.FromArgb(153, 154, 151);
            Color border = FlatAppearance.BorderColor.IsEmpty ? Design.Line : FlatAppearance.BorderColor;
            if (Enabled && Hovered && FlatAppearance.BorderSize > 0) border = StudioStyle.Mix(border, Design.Ink, 16);
            g.Clear(StudioStyle.SurfaceBehind(this)); g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var outline = StudioStyle.Round(new RectangleF(.5f,.5f,Width-1,Height-1),CornerRadius))
            using (var brush = new SolidBrush(fill))
            {
                g.FillPath(brush, outline);
                if (FlatAppearance.BorderSize > 0 || (Focused && ShowFocusCues))
                    using (var edge = new Pen(Focused && ShowFocusCues ? StudioStyle.Accent : border)) g.DrawPath(edge,outline);
            }
            DrawContent(g, ink);
        }
        protected virtual int CornerRadius { get { return 6; } }
        protected virtual void DrawContent(Graphics g, Color ink)
        {
            Rectangle box = ClientRectangle;
            box.Inflate(-3,-1);
            string label = Text ?? "";
            int natural = TextRenderer.MeasureText(g, label, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            int icon = Math.Min(17, Math.Max(0, box.Height-3));
            bool symbol = (GlyphName != null || Image != null) && (label.Length == 0 || box.Width >= natural + icon + 4);
            const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
            if (!symbol) { TextRenderer.DrawText(g, label, Font, box, ink, flags | TextFormatFlags.HorizontalCenter); return; }
            int width = label.Length == 0 ? icon : natural + 5 + icon;
            int x = box.X + (box.Width - width) / 2;
            var target = new Rectangle(x, (Height-icon)/2, icon, icon);
            if (GlyphName != null) StudioStyle.DrawGlyph(g, GlyphName, ink, target);
            else g.DrawImage(Image,target);
            if (label.Length != 0)
                TextRenderer.DrawText(g, label, Font, new Rectangle(x+icon+5,box.Y,natural+1,box.Height), ink, flags);
        }
    }
}
