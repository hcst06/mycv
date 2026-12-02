using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CoursePilot
{
    internal partial class MainWindow
    {
        private Button permissionButton;
        private ContextMenuStrip permissionMenu;
        private ToolStripLabel permissionHeading;

        private Button BuildPermissionPicker()
        {
            permissionButton = new PermissionButton { BackColor = Color.White, ForeColor = Design.Ink, Cursor = Cursors.Hand };
            permissionButton.Name = "aiPermissionButton";
            permissionButton.AccessibleRole = AccessibleRole.ButtonDropDown;
            permissionButton.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Bottom;
            permissionButton.Margin = new Padding(0, 0, 6, 0);
            permissionButton.Font = Design.Font(9, false);
            permissionButton.BackColor = Color.White;
            permissionButton.FlatAppearance.BorderSize = 0;

            permissionMenu = new PermissionMenu {
                Name = "aiPermissionMenu", AccessibleName = "AI 对当前项目的权限",
                AutoSize = false, BackColor = Color.White, Padding = new Padding(2, 4, 2, 4),
                ShowImageMargin = false, ShowCheckMargin = false
            };
            permissionHeading = new ToolStripLabel("AI 对当前项目的权限") {
                AutoSize = false, Font = Design.Font(8.5f, false), ForeColor = Design.Muted,
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0)
            };
            permissionMenu.Items.Add(permissionHeading);
            AddPermissionOption(AiPermissionMode.Default, "默认权限", "先查看修改差异，确认后写入项目");
            AddPermissionOption(AiPermissionMode.AutoReview, "自动审核", "已有 Markdown 文档的小幅修改自动应用，其余先审阅");
            AddPermissionOption(AiPermissionMode.ReadOnly, "只读", "每次写入前都需要你单独授权");
            AddPermissionOption(AiPermissionMode.FullAccess, "完整访问权限", "AI 可直接应用当前项目内的修改");
            permissionButton.Click += delegate { OpenPermissionMenu(); };
            permissionButton.PreviewKeyDown += delegate(object sender, PreviewKeyDownEventArgs e) {
                if (e.KeyCode == Keys.Down) e.IsInputKey = true;
            };
            permissionButton.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode != Keys.Down && e.KeyCode != Keys.F4) return;
                e.Handled = e.SuppressKeyPress = true;
                OpenPermissionMenu();
            };
            permissionButton.Disposed += delegate { permissionMenu.Dispose(); };
            RefreshPermissionPicker();
            return permissionButton;
        }

        private void AddPermissionOption(AiPermissionMode mode, string title, string description)
        {
            var item = new PermissionOption(mode, title, description);
            item.Click += delegate {
                Attempt(delegate { SetAiPermission(item.Mode); });
                RefreshPermissionPicker();
            };
            permissionMenu.Items.Add(item);
        }

        private void RefreshPermissionPicker()
        {
            if (permissionMenu == null || permissionButton.IsDisposed) return;
            var mode = ActivePermission;
            foreach (ToolStripItem entry in permissionMenu.Items)
            {
                var option = entry as PermissionOption;
                if (option == null) continue;
                option.Checked = option.Mode == mode;
                if (!option.Checked) continue;
                permissionButton.Text = option.Text;
                ((PermissionButton)permissionButton).Mode = mode;
                permissionButton.Width = TextRenderer.MeasureText(option.Text, permissionButton.Font,
                    Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width + 43;
                permissionButton.Invalidate();
                permissionButton.AccessibleName = "AI 权限，当前为" + option.Text;
                permissionButton.AccessibleDescription = "当前项目。" + option.Description + "。按 Enter 打开权限菜单。";
                tips.SetToolTip(permissionButton, permissionButton.AccessibleName + "。 " + option.Description);
            }
        }

        private void OpenPermissionMenu()
        {
            if (permissionMenu.Visible) { permissionMenu.Close(); return; }
            RefreshPermissionPicker();
            Rectangle screen = Screen.FromControl(permissionButton).WorkingArea;
            int width = 0;
            foreach (ToolStripItem entry in permissionMenu.Items)
            {
                var option = entry as PermissionOption;
                if (option != null) width = Math.Max(width, option.DesiredWidth());
            }
            width = Math.Min(width, screen.Width - 12);
            permissionHeading.Size = new Size(width, permissionHeading.Font.Height + 12);
            int height = permissionHeading.Height + permissionMenu.Padding.Vertical + 2;
            PermissionOption selected = null;
            foreach (ToolStripItem entry in permissionMenu.Items)
            {
                var option = entry as PermissionOption;
                if (option == null) continue;
                option.Size = new Size(width, option.HeightFor(width));
                height += option.Height;
                if (option.Checked) selected = option;
            }
            var menuSize = new Size(width + permissionMenu.Padding.Horizontal + 2, Math.Min(screen.Height, height));
            permissionMenu.MinimumSize = Size.Empty;
            permissionMenu.MaximumSize = menuSize;
            permissionMenu.MinimumSize = menuSize;
            permissionMenu.Size = menuSize;
            Point anchor = permissionButton.PointToScreen(Point.Empty);
            int right = Math.Min(screen.Right - 2, RectangleToScreen(ClientRectangle).Right - 10);
            int y = anchor.Y - menuSize.Height - 3;
            if (y < screen.Top) y = Math.Max(screen.Top, Math.Min(screen.Bottom - menuSize.Height, anchor.Y + permissionButton.Height + 3));
            permissionMenu.Show(permissionButton, Point.Empty, ToolStripDropDownDirection.AboveRight);
            // Some WinForms versions flip a popup horizontally again even after its anchor was clamped.
            Size rendered = permissionMenu.Size;
            int x = Math.Max(screen.Left, Math.Min(right - rendered.Width, anchor.X));
            permissionMenu.Location = new Point(x, y);
            permissionMenu.Invalidate(true);
            permissionMenu.Focus();
            if (selected != null) selected.Select();
        }

        // Popup focus routing differs between the .NET 4 Windows Forms implementations.
        // Handle menu navigation only while this popup is open, before the editor sees the keys.
        private sealed class PermissionMenu : ContextMenuStrip, IMessageFilter
        {
            protected override void OnOpened(EventArgs e)
            {
                base.OnOpened(e);
                Application.AddMessageFilter(this);
            }
            protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
            {
                Application.RemoveMessageFilter(this);
                base.OnClosed(e);
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing) Application.RemoveMessageFilter(this);
                base.Dispose(disposing);
            }
            public bool PreFilterMessage(ref Message message)
            {
                if (!Visible || message.Msg != 0x100 && message.Msg != 0x104) return false;
                Keys key = (Keys)message.WParam.ToInt32() & Keys.KeyCode;
                int last = Items.Count - 1, index = 1;
                for (int i = 1; i <= last; i++)
                    if (Items[i].Selected) { index = i; break; }
                switch (key)
                {
                    case Keys.Up: Items[index == 1 ? last : index - 1].Select(); break;
                    case Keys.Down: Items[index == last ? 1 : index + 1].Select(); break;
                    case Keys.Home: Items[1].Select(); break;
                    case Keys.End: Items[last].Select(); break;
                    case Keys.Enter: case Keys.Space:
                        var choice = Items[index];
                        Close(ToolStripDropDownCloseReason.Keyboard);
                        choice.PerformClick(); break;
                    case Keys.Escape: Close(ToolStripDropDownCloseReason.Keyboard); break;
                    default: return false;
                }
                return true;
            }
        }

        private static readonly Color FullAccessInk = Color.FromArgb(154, 83, 9);

        private static void DrawPermissionIcon(Graphics graphics, AiPermissionMode mode, Color color, Rectangle bounds)
        {
            var state = graphics.Save();
            try
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.TranslateTransform(bounds.Left, bounds.Top);
                graphics.ScaleTransform(bounds.Width / 24f, bounds.Height / 24f);
                using (var pen = new Pen(mode == AiPermissionMode.FullAccess ? FullAccessInk : color, 1.7f))
                {
                    pen.LineJoin = LineJoin.Round; pen.StartCap = pen.EndCap = LineCap.Round;
                    if (mode == AiPermissionMode.FullAccess)
                    {
                        graphics.DrawPolygon(pen, new[] { new Point(12, 3), new Point(22, 20), new Point(2, 20) });
                        graphics.DrawLine(pen, 12, 9, 12, 13);
                        graphics.DrawLine(pen, 12, 16, 12, 16.3f);
                    }
                    else if (mode == AiPermissionMode.ReadOnly)
                    {
                        graphics.DrawArc(pen, 7, 3, 10, 11, 180, 180);
                        graphics.DrawLine(pen, 7, 8, 7, 11); graphics.DrawLine(pen, 17, 8, 17, 11);
                        using (var body = StudioStyle.Round(new RectangleF(4.5f,11,15,10),2))
                            graphics.DrawPath(pen, body);
                        graphics.DrawLine(pen, 12, 14.5f, 12, 17.5f);
                    }
                    else
                    {
                        using (var shield = new GraphicsPath())
                        {
                            shield.AddLines(new[] { new Point(12,2), new Point(20,5), new Point(20,10) });
                            shield.AddBezier(20,10,20,16,17,19,12,22);
                            shield.AddBezier(12,22,7,19,4,16,4,10);
                            shield.AddLine(4,10,4,5); shield.CloseFigure();
                            graphics.DrawPath(pen, shield);
                        }
                        if (mode == AiPermissionMode.AutoReview)
                            graphics.DrawLines(pen, new[] { new Point(8,12), new Point(11,15), new Point(16,9) });
                    }
                }
            }
            finally { graphics.Restore(state); }
        }

        private sealed class PermissionButton : StudioButton
        {
            internal AiPermissionMode Mode;
            protected override void DrawContent(Graphics g, Color ink)
            {
                Color text = Mode == AiPermissionMode.FullAccess ? FullAccessInk : ink;
                int h = Math.Min(15, Height - 4);
                DrawPermissionIcon(g, Mode, text, new Rectangle(3, (Height-h)/2, h, h));
                TextRenderer.DrawText(g, Text, Font, new Rectangle(h + 7, 0, Math.Max(1, Width - h - 23), Height), text,
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
                StudioStyle.DrawGlyph(g, "chevron-down", text, new Rectangle(Width - 15, (Height - 12)/2, 12, 12));
            }
        }

        private sealed class PermissionOption : ToolStripMenuItem
        {
            internal readonly AiPermissionMode Mode;
            internal readonly string Description;
            private readonly Font titleFont;

            internal PermissionOption(AiPermissionMode mode, string title, string description)
            {
                Mode = mode; Text = title; Description = description;
                Name = "aiPermission" + mode.ToString();
                AccessibleName = title; AccessibleDescription = description;
                AutoSize = false; Margin = Padding.Empty; Padding = Padding.Empty;
                Font = Design.Font(8.75f, false); titleFont = Design.Font(10, true);
            }

            private int LeftInset { get { return Font.Height + 24; } }
            private int RightInset { get { return Font.Height + 17; } }
            internal int DesiredWidth()
            {
                return Math.Max(252, LeftInset + RightInset + TextRenderer.MeasureText(Description, Font,
                    Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width + 4);
            }
            internal int HeightFor(int width)
            {
                int textWidth = Math.Max(1, width - LeftInset - RightInset);
                int descriptionHeight = TextRenderer.MeasureText(Description, Font, new Size(textWidth, Int32.MaxValue),
                    TextFormatFlags.NoPadding | TextFormatFlags.WordBreak).Height;
                return titleFont.Height + Math.Max(Font.Height, descriptionHeight) + 15;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Color background = Selected ? Design.Pale : Color.White;
                Color foreground = Selected || Checked ? Design.Teal : Design.Ink;
                using (var fill = new SolidBrush(background)) e.Graphics.FillRectangle(fill, 0, 0, Width, Height);
                int iconSize = Font.Height + 2;
                DrawPermissionIcon(e.Graphics, Mode, foreground, new Rectangle(10, (Height - iconSize) / 2, iconSize, iconSize));
                int space = Math.Max(1, Width - LeftInset - RightInset);
                var heading = new Rectangle(LeftInset, 5, space, titleFont.Height + 2);
                var body = new Rectangle(LeftInset, heading.Bottom + 1, space, Math.Max(1, Height - heading.Bottom - 3));
                TextRenderer.DrawText(e.Graphics, Text, titleFont, heading, foreground,
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(e.Graphics, Description, Font, body, Design.Muted,
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
                if (Checked) StudioStyle.DrawGlyph(e.Graphics, "check", Design.Teal,
                    new Rectangle(Width - iconSize - 8, (Height - iconSize) / 2, iconSize, iconSize));
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) titleFont.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
