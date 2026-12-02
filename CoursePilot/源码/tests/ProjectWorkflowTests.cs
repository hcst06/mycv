using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace CoursePilot
{
    internal static class ProjectWorkflowTests
    {
        const string Request = "Add an /about route and link to it from the homepage.";
        const string App = "from flask import Flask, render_template\napp = Flask(__name__)\n\n@app.route('/')\ndef home():\n    return render_template('home.html')\n";
        const string UpdatedApp = App + "\n@app.route('/about')\ndef about():\n    return render_template('home.html', about=True)\n";
        const string Page = "<h1>Course home</h1>\n";
        const string UpdatedPage = Page + "<a href='/about'>About this course</a>\n";
        static readonly Encoding Utf8 = new UTF8Encoding(false);
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        static void Check(bool pass, string message) { if (!pass) throw new Exception(message); }

        internal static T Field<T>(MainWindow window, string name)
        {
            return (T)typeof(MainWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(window);
        }

        internal static T Find<T>(Control parent, Predicate<T> matches) where T : Control
        {
            foreach (Control child in parent.Controls)
            {
                var typed = child as T;
                if (typed != null && matches(typed)) return typed;
                typed = Find<T>(child, matches);
                if (typed != null) return typed;
            }
            return null;
        }

        internal static void WaitFor(Func<bool> done, string reason)
        {
            var watch = Stopwatch.StartNew();
            while (!done())
            {
                Check(watch.ElapsedMilliseconds < 15000, "Timeout: " + reason);
                Application.DoEvents(); Thread.Sleep(10);
            }
        }

        static IDictionary<string, object> Map(object value) { return (IDictionary<string, object>)value; }

        static void Serve(TcpListener listener)
        {
            Reply(listener, delegate(IDictionary<string, object> request) {
                var messages = (IList)request["messages"];
                var prompt = Map(Json.DeserializeObject((string)Map(messages[1])["content"]));
                Check((string)prompt["request"] == Request, "Missing feature request.");
                var sent = new Dictionary<string, string>();
                foreach (object file in (IList)prompt["files"])
                {
                    var info = Map(file);
                    if ((string)info["scope"] == "full") sent.Add((string)info["path"], (string)info["content"]);
                }
                Check(sent["app.py"] == App && sent["templates/home.html"] == Page, "Missing source/template content on the wire.");
                var answer = new { summary = "Added an about route and a homepage link.", changes = new[] {
                    new { action = "edit", path = "app.py", content = UpdatedApp },
                    new { action = "edit", path = "templates/home.html", content = UpdatedPage }
                }};
                return Json.Serialize(answer);
            });
        }

        internal static void Reply(TcpListener listener, Func<IDictionary<string, object>, string> respond)
        {
            using (TcpClient client = listener.AcceptTcpClient())
            using (NetworkStream stream = client.GetStream())
            {
                stream.ReadTimeout = stream.WriteTimeout = 10000;
                var head = new StringBuilder();
                const string separator = "\r\n\r\n";
                int matched = 0;
                while (matched < separator.Length)
                {
                    int b = stream.ReadByte();
                    Check(b >= 0 && head.Length < 16384, "Incomplete request headers.");
                    head.Append((char)b);
                    matched = b == separator[matched] ? matched + 1 : (b == '\r' ? 1 : 0);
                }
                string header = head.ToString();
                Check(header.StartsWith("POST /v1/chat/completions ") &&
                      header.IndexOf("\nAuthorization:", StringComparison.OrdinalIgnoreCase) < 0, "Unexpected endpoint or API key.");
                int length = 0;
                foreach (string line in header.Split('\n'))
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = Int32.Parse(line.Substring(15).Trim());
                Check(length > 0 && length < 100000, "Missing request body.");
                if (header.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    byte[] ready = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                    stream.Write(ready, 0, ready.Length);
                }
                byte[] body = new byte[length];
                for (int at = 0; at < length;)
                {
                    int count = stream.Read(body, at, length - at);
                    Check(count > 0, "Truncated request.");
                    at += count;
                }
                var request = Map(Json.DeserializeObject(Utf8.GetString(body)));
                byte[] reply = Utf8.GetBytes(Json.Serialize(new { choices = new[] { new { message = new { content = respond(request) } } } }));
                byte[] replyHead = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: " + reply.Length + "\r\n\r\n");
                stream.Write(replyHead, 0, replyHead.Length); stream.Write(reply, 0, reply.Length);
            }
        }

        [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr owner);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder title, int size);
        [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr dialog, int item);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wparam, IntPtr lparam);

        // Native Windows message boxes are outside Application.OpenForms. Restrict clicks to the tested owner and title.
        static bool ConfirmNative(Form owner, string title, DialogResult result)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return false;
            IntPtr popup = GetLastActivePopup(owner.Handle);
            if (popup == owner.Handle || popup == IntPtr.Zero) return false;
            var text = new StringBuilder(160);
            GetWindowText(popup, text, text.Capacity);
            IntPtr ok = text.ToString() == title ? GetDlgItem(popup, (int)result) : IntPtr.Zero;
            return ok != IntPtr.Zero && PostMessage(ok, 0x00F5, IntPtr.Zero, IntPtr.Zero); // BM_CLICK
        }

        internal static void WithDialog(MainWindow owner, string title, Action<Form> act, Action trigger, DialogResult result = DialogResult.OK)
        {
            bool handled = false;
            Exception failure = null;
            using (var timer = new System.Windows.Forms.Timer { Interval = 40 })
            {
                timer.Tick += delegate {
                    if (handled) return;
                    foreach (Form dialog in Application.OpenForms)
                    {
                        if (dialog == owner || dialog.Text != title) continue;
                        handled = true;
                        try
                        {
                            if (act != null) act(dialog);
                            else
                            {
                                var ok = Find<Button>(dialog, delegate(Button b) { return b.DialogResult == result; });
                                if (ok == null) dialog.DialogResult = result; else ok.PerformClick();
                            }
                        }
                        catch (Exception ex) { failure = ex; dialog.DialogResult = DialogResult.Cancel; dialog.Close(); }
                        return;
                    }
                    if (act == null) handled = ConfirmNative(owner, title, result);
                };
                timer.Start();
                trigger();
                WaitFor(delegate { return handled; }, title);
                if (failure != null) throw failure;
            }
        }

        static void Review(MainWindow window, bool apply)
        {
            WithDialog(window, "审阅项目修改", delegate(Form dialog) {
                var files = Find<CheckedListBox>(dialog, delegate(CheckedListBox c) { return true; });
                var diff = Find<RichTextBox>(dialog, delegate(RichTextBox c) { return c.AccessibleName == "所选文件逐行差异"; });
                Check(files != null && files.CheckedItems.Count == 2 && diff != null, "Expected two checked files and a diff.");
                for (int i = 0; i < files.Items.Count; i++)
                {
                    files.SelectedIndex = i;
                    string item = files.Items[i].ToString().Replace('\\', '/');
                    Check(item.EndsWith("app.py") ? diff.Text.Contains("def about") :
                        item.EndsWith("templates/home.html") && diff.Text.Contains("About this course"), "Wrong path or diff for " + item);
                }
                Find<Button>(dialog, delegate(Button b) { return b.DialogResult == (apply ? DialogResult.OK : DialogResult.Cancel); }).PerformClick();
            }, Field<Button>(window, "projectReview").PerformClick);
        }

        static void Workflow(string stage)
        {
            string project = Directory.CreateDirectory(Path.Combine(stage, "project")).FullName;
            string templates = Directory.CreateDirectory(Path.Combine(project, "templates")).FullName;
            string app = Path.Combine(project, "app.py"), page = Path.Combine(templates, "home.html");
            File.WriteAllText(app, App, Utf8); File.WriteAllText(page, Page, Utf8);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                Providers.Save(false, new AiConfig { Model = "project-fixture", BaseUrl = "http://127.0.0.1:" + port + "/v1", ApiKey = "" });
                Task worker = Task.Factory.StartNew(delegate { Serve(listener); });
                using (var window = new MainWindow(app))
                {
                    window.Show(); Application.DoEvents();
                    Field<ComboBox>(window, "profile").SelectedIndex = 1;
                    Field<ComboBox>(window, "mode").SelectedItem = "整个项目";
                    var question = Field<TextBox>(window, "question");
                    var editor = Field<CodeEditor>(window, "editor").Box;
                    var status = Field<Label>(window, "status");
                    var review = Field<Button>(window, "projectReview");
                    Field<CheckBox>(window, "completionToggle").Checked = false;
                    WithDialog(window, "项目上下文", delegate(Form dialog) {
                        var list = Find<RichTextBox>(dialog, delegate(RichTextBox b) { return true; });
                        Check(list.Text.Contains("app.py") && list.Text.Contains("templates/home.html"), "Context inventory omitted a file.");
                        dialog.DialogResult = DialogResult.Cancel;
                    }, Field<Button>(window, "references").PerformClick);
                    question.Text = Request;
                    Field<Button>(window, "submit").PerformClick();
                    WaitFor(delegate { return worker.IsFaulted || Field<CancellationTokenSource>(window, "running") == null; }, "AI reply");
                    if (worker.IsFaulted) throw worker.Exception.GetBaseException();
                    Check(review.Enabled && review.Visible && worker.Wait(5000), "No review button: " + status.Text);
                    Review(window, false);
                    Check(File.ReadAllText(app) == App && File.ReadAllText(page) == Page, "Preview changed disk files.");

                    editor.AppendText("# student draft");
                    WithDialog(window, "研码课程助手", null, delegate { Review(window, true); });
                    Check(status.Text.Contains("未保存") && editor.Text.EndsWith("# student draft") &&
                        File.ReadAllText(app) == App && File.ReadAllText(page) == Page, "Dirty edit was lost or applied.");
                    editor.Text = App;
                    File.WriteAllText(page, "external edit", Utf8);
                    WithDialog(window, "研码课程助手", null, delegate { Review(window, true); });
                    Check(status.Text.Contains("已被修改") && File.ReadAllText(app) == App && File.ReadAllText(page) == "external edit",
                        "Stale template caused a partial write.");
                    File.WriteAllText(page, Page, Utf8);
                    Review(window, true);
                    Check(File.ReadAllText(app) == UpdatedApp && File.ReadAllText(page) == UpdatedPage &&
                        editor.Text == UpdatedApp && !review.Enabled, "Apply did not update both files and editor: " + status.Text);
                    WithDialog(window, "撤销项目修改", null, Field<Button>(window, "projectUndo").PerformClick);
                    Check(File.ReadAllText(app) == App && File.ReadAllText(page) == Page && editor.Text == App,
                        "Undo did not restore both files and editor: " + status.Text);
                }
            }
            finally { listener.Stop(); }
        }

        internal static void IsolateProfile(string stage)
        {
            // Redirect application preferences before constructing the editor or configuring the mock.
            string profile = Directory.CreateDirectory(Path.Combine(stage, "profile")).FullName;
            typeof(Providers).GetField("ConfigRoot", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, profile);
            typeof(Workspace).GetField("Local", BindingFlags.Static | BindingFlags.Public).SetValue(null, profile);
            var configPath = typeof(Providers).GetMethod("ConfigPath", BindingFlags.Static | BindingFlags.NonPublic);
            Check(Path.GetDirectoryName((string)configPath.Invoke(null, new object[] { false })) == profile &&
                  Workspace.Local == profile, "Test preferences did not resolve to the temporary profile.");
        }

        [STAThread]
        public static int Main()
        {
            string stage = Path.Combine(Path.GetTempPath(), "CoursePilot-Workflow-" + Guid.NewGuid().ToString("N"));
            try
            {
                IsolateProfile(stage);
                Application.EnableVisualStyles();
                Workflow(stage);
                Console.WriteLine("PASS  Project AI UI, HTTP context, preview, dirty/stale conflicts, two-file apply and undo");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
        }
    }
}
