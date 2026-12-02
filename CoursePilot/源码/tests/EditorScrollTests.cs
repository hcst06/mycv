using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CoursePilot
{
    internal static class EditorScrollTests
    {
        private static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }

        private static void Pump()
        {
            var time = Stopwatch.StartNew();
            do { Application.DoEvents(); Thread.Sleep(5); } while (time.ElapsedMilliseconds < 100);
        }

        private static void Input(Control control, string method, EventArgs args)
        {
            control.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(control, new object[] { args });
            Pump();
        }

        private static int Position(EditorScrollMetrics metrics, bool vertical)
        {
            int at, max, page;
            Check(metrics.Read(vertical, out at, out max, out page), "Missing native scroll metrics.");
            return at;
        }

        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr ReadScrollPoint(IntPtr handle, int message, IntPtr wparam, ref Point position);

        private static int HorizontalOffset(RichTextBox box)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return -box.GetPositionFromCharIndex(0).X;
            Point position = Point.Empty;
            ReadScrollPoint(box.Handle, 0x04dd, IntPtr.Zero, ref position); // EM_GETSCROLLPOS
            return position.X;
        }

        [STAThread]
        public static int Main()
        {
            try
            {
                Application.EnableVisualStyles();
                using (var form = new Form { ClientSize = new Size(480, 270), ShowInTaskbar = false })
                {
                    var editor = new CodeEditor { Dock = DockStyle.Fill };
                    form.Controls.Add(editor); form.Show();
                    var box = editor.Box;
                    var host = (EditorScrollHost)box.Parent;
                    EditorScrollRail vertical = null, horizontal = null;
                    foreach (Control child in host.Controls)
                    {
                        var rail = child as EditorScrollRail;
                        if (rail == null) continue;
                        if (rail.Vertical) vertical = rail; else horizontal = rail;
                    }
                    Check(horizontal != null && vertical != null, "Missing editor scrollbar controls.");
                    editor.LoadText("hello.cs", "class Course {}"); Pump(); host.RefreshTracks();
                    Check(!vertical.Visible && !horizontal.Visible, "Bars shown for text that fits.");
                    var text = new StringBuilder();
                    text.Append(new string('w', 300)).Append('\n');
                    for (int line = 0; line < 250; ++line) text.Append("line ").Append(line).Append('\n');
                    editor.LoadText("hello.txt", text.ToString()); Pump();
                    host.RefreshTracks();
                    if (SystemInformation.HighContrast)
                    {
                        Check(!vertical.Visible && !horizontal.Visible, "High contrast must keep native bars.");
                        Console.WriteLine("PASS  High contrast uses native editor scrollbars."); return 0;
                    }
                    Check(vertical.Visible && horizontal.Visible, "Expected real overflow tracks in both directions.");
                    Check(ReferenceEquals(host.GetChildAtPoint(new Point(vertical.Left + 2, vertical.Top + 4)), vertical),
                        "The native control covers the custom scrollbar.");
                    var metrics = new EditorScrollMetrics(box);
                    box.Focus(); box.Select(1, 4);
                    string selection = box.SelectedText, document = box.Text;
                    int firstBefore = EditorScrollMetrics.FirstVisibleLine(box);
                    int pointerY = vertical.Height - 4;
                    Input(vertical, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, vertical.Width / 2, pointerY, 0));
                    Check(Position(metrics, true) > 0, "Clicking the track did not scroll the real editor.");
                    Input(vertical, "OnKeyDown", new KeyEventArgs(Keys.Home));
                    Check(Position(metrics, true) == 0, "Home did not return to the top.");
                    Input(vertical, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, vertical.Width / 2, 7, 0));
                    Input(vertical, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, vertical.Width / 2, vertical.Height - 3, 0));
                    Input(vertical, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, vertical.Width / 2, vertical.Height - 3, 0));
                    int firstLine = EditorScrollMetrics.FirstVisibleLine(box);
                    Check(Position(metrics, true) > 0 && firstLine > firstBefore, "Vertical drag did not move the document.");
                    int y = EditorScrollMetrics.LineTop(box, firstLine);
                    Check(Math.Abs(y) <= box.Font.Height * 2 && EditorScrollMetrics.LineTop(box, firstLine + 1) > y,
                        "Line-number gutter no longer follows the visible document.");
                    Input(vertical, "OnKeyDown", new KeyEventArgs(Keys.Home));
                    Input(vertical, "OnMouseWheel", new MouseEventArgs(MouseButtons.None, 0, 2, 2, -120));
                    if (SystemInformation.MouseWheelScrollLines != 0)
                        Check(Position(metrics, true) > 0, "Wheel above the rail did not scroll the document.");
                    Input(vertical, "OnKeyDown", new KeyEventArgs(Keys.Home));
                    int firstX = HorizontalOffset(box);
                    Input(horizontal, "OnKeyDown", new KeyEventArgs(Keys.End));
                    Check(Position(metrics, false) > 0 && HorizontalOffset(box) > firstX,
                        "Horizontal scrollbar did not move the text.");
                    Check(box.SelectedText == selection && box.Text == document && box.SelectionStart == 1,
                        "Scrolling altered the text or selection.");
                    Check(!box.CanUndo, "Scrolling polluted undo history.");
                    editor.LoadText("tiny.txt", "one line"); Pump(); host.RefreshTracks();
                    Check(!vertical.Visible && !horizontal.Visible, "Unused tracks stayed visible.");
                }
                Console.WriteLine("PASS  Real two-axis scroll, drag, page click, wheel, keyboard, selection and overflow");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
