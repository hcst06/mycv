using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CoursePilot
{
    internal static class NoteReaderTests
    {
        private static void Check(bool result, string name)
        {
            if (!result) throw new Exception("Note reader test failed: " + name);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length != 1) return 1;
            try
            {
                string dir = Path.Combine(args[0], "note-reader-fixtures");
                if (Directory.Exists(dir)) throw new IOException("Fixture path already exists.");
                Directory.CreateDirectory(dir);
                string png = Path.Combine(dir, "课程图.png");
                using (var bitmap = new Bitmap(30, 20)) bitmap.Save(png, ImageFormat.Png);
                string embedded = "data:image/png;charset=utf-8;base64," + Convert.ToBase64String(File.ReadAllBytes(png));
                string path = Path.Combine(dir, "上课笔记.htm");
                string html = "<head><title>SECRET_HEAD</title></head><h1>网络应用</h1><p>模板 &lt;p&gt; {{ user }}</p>" +
                    "<pre><code>  if user:\r\n    render()</code></pre><ol start='3'><li>打开</li><li>提交</li></ol>" +
                    "<table><tr><th>请求</th><td>响应</td></tr></table><script>SECRET_JS</script><div hidden>SECRET_HIDDEN</div>" +
                    "<style>.secret{color:red}/*SECRET_CSS*/</style><span aria-hidden='true'>SECRET_ARIA</span>" +
                    "<div style='display:none !important'>SECRET_STYLE</div><img alt='流程' src='" + embedded +
                    "'><img src='课程图.png'><img src='https://example.invalid/pic.png'>";
                foreach (var enc in new Encoding[] { new UTF8Encoding(false), new UnicodeEncoding(true, true), Encoding.GetEncoding(936) })
                {
                    File.WriteAllText(path, html, enc);
                    var note = HtmlNote.Load(path);
                    Check(note.Text.Contains("模板 <p> {{ user }}"), "entities and Jinja");
                    Check(note.Text.Contains("  if user:\n    render()"), "pre whitespace");
                    Check(note.Text.Contains("3. 打开\n4. 提交") && note.Text.Contains("请求\t响应"), "lists and table");
                    Check(!note.Text.Contains("SECRET_") && !note.Text.Contains("base64") && !note.Text.Contains("https:"), "visible content");
                    Check(note.ImageCount == 3 && note.Text.Contains("〔图 1 · 流程〕"), "figure references");
                    using (var reader = new RichTextBox())
                    {
                        reader.CreateControl();
                        note.Display(reader);
                        Check(reader.ReadOnly && reader.Text == note.Text, "read-only selection offsets");
                        reader.Select(0, 2);
                        Check(reader.SelectionFont.Bold, "heading styling");
                        reader.Select(note.Text.IndexOf("render()", StringComparison.Ordinal), 8);
                        Check(reader.SelectedText == "render()", "selected code");
                    }
                    for (int i = 0; i < 2; i++)
                        using (Bitmap b = note.ReadImage(i)) Check(b.Size == new Size(30, 20), "embedded and adjacent raster");
                    bool blocked = false;
                    try { using (note.ReadImage(2)) { } } catch (InvalidDataException) { blocked = true; }
                    Check(blocked, "remote image blocked");
                }
                Console.WriteLine("PASS  HTML notes, rich selection, Chinese encodings and local figures");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        }
    }
}
