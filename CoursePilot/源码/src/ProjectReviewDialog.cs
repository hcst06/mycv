using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace CoursePilot
{
    internal static partial class Dialogs
    {
        internal static void ShowProjectInventory(IWin32Window owner, string inventory)
        {
            using (var dialog = NewDialog(owner, "项目上下文", new Size(760, 515), true))
            {
                var layout = PageLayout(); layout.Padding = new Padding(12);
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var heading = Caption("项目文件与发送范围"); heading.AutoSize = true;
                heading.MaximumSize = new Size(Math.Max(320, dialog.ClientSize.Width - 45), 0);
                layout.Controls.Add(heading, 0, 0);
                var list = CodeView("本次上下文文件清单"); list.Text = inventory; layout.Controls.Add(new EditorScrollHost(list), 0, 1);
                var close = Command("关闭", false); close.DialogResult = DialogResult.Cancel;
                var footer = Actions(); footer.Controls.Add(close); layout.Controls.Add(footer, 0, 2);
                dialog.Controls.Add(layout); dialog.CancelButton = close; dialog.ShowDialog(owner);
            }
        }

        private sealed class ReviewSplitter : SplitContainer
        {
            private bool hover;

            internal ReviewSplitter()
            {
                Dock = DockStyle.Fill;
                BorderStyle = BorderStyle.FixedSingle;
                SplitterWidth = 12;
                FixedPanel = FixedPanel.Panel1;
                AccessibleName = "文件清单和差异之间的分隔条";
                AccessibleDescription = "拖动分隔条，或按 Alt 加左右方向键调整文件清单宽度。";
            }

            internal void SetStartingWidths()
            {
                int usable = Math.Max(0, ClientSize.Width - SplitterWidth);
                Panel1MinSize = Math.Min(150, usable / 3);
                Panel2MinSize = Math.Min(228, usable / 2);
                SplitterDistance = Math.Max(Panel1MinSize, Math.Min(340, usable / 3));
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                Rectangle bar = SplitterRectangle;
                if (bar.Width <= 0 || bar.Height < 26) return;
                bool active = hover || Focused;
                Color surface = active ? Design.Pale : Design.Paper;
                Color edge = active ? StudioStyle.Accent : Design.Line;
                Color grip = active ? StudioStyle.Accent : Design.Muted;
                int x = bar.Left + bar.Width / 2, y = bar.Top + bar.Height / 2;
                using (var back = new SolidBrush(surface)) e.Graphics.FillRectangle(back, bar);
                using (var rule = new Pen(edge))
                {
                    e.Graphics.DrawLine(rule, x, bar.Top, x, y - 13);
                    e.Graphics.DrawLine(rule, x, y + 13, x, bar.Bottom - 1);
                }
                using (var dots = new SolidBrush(grip))
                    for (int dy = -6; dy <= 6; dy += 4)
                    {
                        e.Graphics.FillRectangle(dots, x - 3, y + dy, 2, 2);
                        e.Graphics.FillRectangle(dots, x + 1, y + dy, 2, 2);
                    }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                bool overBar = SplitterRectangle.Contains(e.Location);
                if (overBar != hover) { hover = overBar; Invalidate(SplitterRectangle); }
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                if (hover) { hover = false; Invalidate(SplitterRectangle); }
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keys)
            {
                bool left = keys == (Keys.Alt | Keys.Left), right = keys == (Keys.Alt | Keys.Right);
                if (!left && !right) return base.ProcessCmdKey(ref msg, keys);
                int max = ClientSize.Width - SplitterWidth - Panel2MinSize;
                SplitterDistance = Math.Max(Panel1MinSize, Math.Min(max, SplitterDistance + (left ? -16 : 16)));
                return true;
            }
        }

        internal static List<ProjectChange> ReviewProject(IWin32Window owner, IList<ProjectChange> changes, string request)
        {
            using (var dialog = NewDialog(owner, "审阅项目修改", new Size(920, 600), true))
            using (var tips = new ToolTip { ShowAlways = true })
            {
                var layout = PageLayout(); layout.Padding = new Padding(12);
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var heading = Caption(request); heading.AutoEllipsis = true; heading.Dock = DockStyle.Fill;
                layout.Controls.Add(heading, 0, 0);
                var split = new ReviewSplitter();
                tips.SetToolTip(split, split.AccessibleDescription);
                var files = new CheckedListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false,
                    CheckOnClick = false, HorizontalScrollbar = true, AccessibleName = "选择要写入的文件",
                    AccessibleDescription = "上下方向键切换文件并查看差异，空格键勾选。Alt 加左右方向键调整清单宽度。" };
                var preview = CodeView("所选文件逐行差异");
                split.Panel1.Controls.Add(files); split.Panel2.Controls.Add(new EditorScrollHost(preview));
                layout.Controls.Add(split, 0, 1);
                var footer = Actions(); var apply = Command("应用所选修改", true); var cancel = Command("取消", false);
                apply.DialogResult = DialogResult.OK; cancel.DialogResult = DialogResult.Cancel;
                footer.Controls.Add(apply); footer.Controls.Add(cancel); layout.Controls.Add(footer, 0, 2);
                dialog.Controls.Add(layout); dialog.CancelButton = cancel;
                files.SelectedIndexChanged += delegate {
                    if (files.SelectedIndex < 0) return;
                    var change = changes[files.SelectedIndex];
                    preview.AccessibleDescription = change.Relative + " 的逐行差异";
                    preview.Rtf = DiffMarkup(Diff.Preview(change.IsNew ? "" : change.Original.Text, change.Text));
                    preview.Select(0, 0); preview.ScrollToCaret();
                };
                files.ItemCheck += delegate(object sender, ItemCheckEventArgs e) {
                    int count = files.CheckedItems.Count + (e.NewValue == CheckState.Checked ? 1 : -1);
                    apply.Enabled = count > 0;
                };
                foreach (var change in changes)
                {
                    string label = (change.IsNew ? "新建  " : "修改  ") + change.Relative;
                    files.Items.Add(label, true);
                    int width = TextRenderer.MeasureText(label, files.Font).Width + SystemInformation.MenuCheckSize.Width + 6;
                    files.HorizontalExtent = Math.Max(files.HorizontalExtent, width);
                }
                int lastTip = -1;
                files.MouseMove += delegate(object sender, MouseEventArgs e) {
                    int row = files.IndexFromPoint(e.Location);
                    if (row == lastTip) return;
                    lastTip = row;
                    tips.SetToolTip(files, row < 0 ? "" : changes[row].Relative);
                };
                if (changes.Count != 0) files.SelectedIndex = 0;
                dialog.Shown += delegate { split.SetStartingWidths(); files.Focus(); };
                if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
                var selected = new List<ProjectChange>();
                foreach (int index in files.CheckedIndices) selected.Add(changes[index]);
                return selected;
            }
        }
    }
}
