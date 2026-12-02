using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CoursePilot
{
    internal static class CompletionEditorTests
    {
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, int message, IntPtr wparam, IntPtr lparam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wparam, IntPtr lparam);

        private static void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }

        private static void Press(Control target, Keys key)
        {
            PostMessage(target.Handle, 0x0100, (IntPtr)(int)key, (IntPtr)1);
            PostMessage(target.Handle, 0x0101, (IntPtr)(int)key, (IntPtr)1);
            Application.DoEvents();
        }

        private static Color TokenColor(RichTextBox box, string token)
        {
            box.Select(box.Text.IndexOf(token, StringComparison.Ordinal), token.Length);
            return box.SelectionColor;
        }

        [STAThread]
        public static int Main()
        {
            try
            {
                Application.EnableVisualStyles();
                using (var form = new Form())
                {
                    form.ShowInTaskbar = false;
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-4000, -4000);
                    form.ClientSize = new Size(500, 260);
                    var editor = new CodeEditor { Dock = DockStyle.Fill };
                    form.Controls.Add(editor);
                    form.Show();
                    RichTextBox box = editor.Box;
                    box.Focus();
                    Application.DoEvents();
                    int accepted = 0, dismissed = 0;
                    editor.CompletionAccepted += delegate { accepted++; };
                    editor.CompletionDismissed += delegate { dismissed++; };

                    foreach (string ending in new[] { "", "\n", "\n\n", "\n\n\n" })
                    {
                        string code = "from flask import Flask\nname = '课堂测试'\n# 备注" + ending;
                        editor.LoadText("app.py", code);
                        Check(box.Text == code, "Syntax highlighting changed trailing line breaks.");
                        Check(TokenColor(box, "from") == Color.FromArgb(84, 54, 150)
                            && TokenColor(box, "flask") == Color.FromArgb(27, 42, 55)
                            && TokenColor(box, "'课堂测试'") == Color.FromArgb(139, 66, 26)
                            && TokenColor(box, "# 备注") == Color.FromArgb(40, 112, 66),
                            "Native Rich Edit lost keyword, identifier, string or comment formatting.");
                    }

                    editor.LoadText("app.py", "print");
                    box.SelectionStart = 5;
                    SendMessage(box.Handle, 0x0102, (IntPtr)'(', IntPtr.Zero);
                    Check(editor.ShowCompletion("'你好')") && editor.HasCompletion &&
                          box.Text == "print(" && box.SelectionStart == 6, "Preview changed the document or caret.");
                    Press(box, Keys.Tab);
                    Check(box.Text == "print('你好')" && accepted == 1 && !editor.HasCompletion &&
                          box.SelectionStart == box.TextLength, "Tab failed to accept exactly one completion.");
                    box.Undo();
                    Check(box.Text == "print(", "Undo must remove only the completion.");
                    box.Undo();
                    Check(box.Text == "print", "Earlier student typing must retain an independent undo record.");

                    editor.LoadText("app.py", "call()\nnext()");
                    box.SelectionStart = 5;
                    Check(editor.ShowCompletion("one,\r\n    two"), "Mid-line completion was not visible.");
                    Press(box, Keys.Tab);
                    Check(box.Text == "call(one,\n    two)\nnext()" && accepted == 2,
                          "Multiline acceptance did not preserve the original suffix.");
                    box.Undo();
                    Check(box.Text == "call()\nnext()", "Multiline completion was not undone in one operation.");

                    editor.LoadText("app.py", "x");
                    box.SelectionStart = 1;
                    Check(editor.ShowCompletion("y"), "Missing suggestion before Escape.");
                    Press(box, Keys.Escape);
                    Check(!editor.HasCompletion && box.Text == "x", "Escape must dismiss without editing.");
                    int oldDismissed = dismissed;
                    Press(box, Keys.Escape);
                    Check(dismissed > oldDismissed, "Escape must notify the scheduler about pending suggestions.");
                    Press(box, Keys.Tab);
                    Check(box.Text == "x\t" && accepted == 2, "Tab with no suggestion must insert one tab.");
                    Check(editor.ShowCompletion("pass"), "Missing suggestion before caret change.");
                    box.Select(0, 1);
                    Check(!editor.HasCompletion && !editor.ShowCompletion("abc"), "Selected text must not accept a stale suggestion.");
                    box.Select(1, 0);
                    box.ReadOnly = true;
                    Check(!editor.ShowCompletion("abc"), "Read-only documents must not show insertions.");
                    box.ReadOnly = false;
                    SendMessage(box.Handle, 0x010d, IntPtr.Zero, IntPtr.Zero);
                    Check(editor.IsComposing && !editor.ShowCompletion("abc"), "IME composition must suppress ghost text.");
                    SendMessage(box.Handle, 0x010e, IntPtr.Zero, IntPtr.Zero);
                    Check(!editor.IsComposing, "IME completion was not observed.");

                    editor.LoadText("templates/index.HTM", "<main>\n<h");
                    box.SelectionStart = box.TextLength;
                    SendMessage(box.Handle, 0x0102, (IntPtr)'1', IntPtr.Zero);
                    int beforePair = dismissed;
                    SendMessage(box.Handle, 0x0102, (IntPtr)'>', IntPtr.Zero);
                    Check(box.Text == "<main>\n<h1></h1>" && box.SelectionStart == "<main>\n<h1>".Length &&
                          dismissed > beforePair && !editor.HasCompletion, "HTML pair did not complete locally at the caret.");
                    box.Undo();
                    Check(box.Text == "<main>\n<h1", "Undo must remove the generated pair and typed delimiter together.");
                    box.Undo();
                    Check(box.Text == "<main>\n<h", "Pairing must preserve earlier typing history.");
                    editor.LoadText("index.html", "<span></span>");
                    box.Select(5, 0);
                    SendMessage(box.Handle, 0x0102, (IntPtr)'>', IntPtr.Zero);
                    Check(box.Text == "<span></span>" && box.SelectionStart == 6, "Existing delimiter and closer were duplicated.");
                    editor.LoadText("index.html", "<p");
                    box.Select(2, 0);
                    SendMessage(box.Handle, 0x010d, IntPtr.Zero, IntPtr.Zero);
                    SendMessage(box.Handle, 0x0102, (IntPtr)'>', IntPtr.Zero);
                    SendMessage(box.Handle, 0x010e, IntPtr.Zero, IntPtr.Zero);
                    Check(!box.Text.Contains("</p>"), "Paired inside active IME composition.");
                    editor.LoadText("lesson.py", "<p");
                    box.Select(2, 0);
                    SendMessage(box.Handle, 0x0102, (IntPtr)'>', IntPtr.Zero);
                    Check(box.Text == "<p>", "Pairing leaked across file types.");
                }
                Console.WriteLine("PASS  Native editor ghost text, Tab, Escape, single-step undo, selection and IME");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
    }
}
