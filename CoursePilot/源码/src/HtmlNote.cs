using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace CoursePilot
{
    internal sealed class HtmlNote
    {
        private const int MaxBytes = 16 * 1024 * 1024, MaxText = 1000000;
        public string FullPath { get; private set; }
        public string Name { get { return System.IO.Path.GetFileName(FullPath); } }
        public string Text { get; private set; }
        public int ImageCount { get { return images.Count; } }
        private readonly List<Figure> images = new List<Figure>();
        private readonly List<Run> runs = new List<Run>();

        public static HtmlNote Load(string path)
        {
            string ext = System.IO.Path.GetExtension(path);
            if (!String.Equals(ext, ".html", StringComparison.OrdinalIgnoreCase) &&
                !String.Equals(ext, ".htm", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择 HTML 或 HTM 格式的课堂笔记。");
            var note = new HtmlNote { FullPath = System.IO.Path.GetFullPath(path) };
            byte[] data = ReadFile(note.FullPath, MaxBytes, "单份 HTML 笔记上限为 16 MiB。");
            note.Text = new Reader(note).Read(Decode(data));
            if (String.IsNullOrWhiteSpace(note.Text)) throw new InvalidDataException("笔记中没有可阅读的正文。");
            return note;
        }

        private static byte[] ReadFile(string path, int limit, string message)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                if (stream.Length > limit) throw new InvalidDataException(message);
                byte[] bytes = new byte[(int)stream.Length];
                int at = 0;
                while (at < bytes.Length)
                {
                    int n = stream.Read(bytes, at, bytes.Length - at);
                    if (n == 0) throw new EndOfStreamException("文件在读取过程中发生了变化。");
                    at += n;
                }
                return bytes;
            }
        }

        private static string Decode(byte[] b)
        {
            int skip = 0;
            Encoding enc = new UTF8Encoding(false, true);
            if (b.Length >= 3 && b[0] == 0xef && b[1] == 0xbb && b[2] == 0xbf) skip = 3;
            else if (b.Length >= 2 && ((b[0] == 0xfe && b[1] == 0xff) || (b[0] == 0xff && b[1] == 0xfe)))
            {
                skip = 2; enc = new UnicodeEncoding(b[0] == 0xfe, false, true);
            }
            else if (b.Length >= 4 && b[1] == 0 && b[3] == 0) enc = new UnicodeEncoding(false, false, true);
            else if (b.Length >= 4 && b[0] == 0 && b[2] == 0) enc = new UnicodeEncoding(true, false, true);
            try { return enc.GetString(b, skip, b.Length - skip); }
            catch (DecoderFallbackException)
            {
                if (skip != 0 || enc.CodePage != 65001) throw new InvalidDataException("HTML 笔记的字符编码无效。");
                try { return Encoding.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(b); }
                catch (DecoderFallbackException) { throw new InvalidDataException("笔记需要使用 UTF-8、UTF-16 或 GBK 编码。"); }
            }
        }

        [Flags] private enum Style { Normal = 0, Bold = 1, Code = 2, Heading = 4, Title = 8 }
        private struct Run { public int Start; public Style Style; }
        private sealed class Frame
        {
            public string Tag;
            public Style Style;
            public bool Hidden, Pre;
            public int Number, Cells;
        }
        private sealed class Figure
        {
            public string Source, Label;
            public override string ToString() { return Label; }
        }

        private sealed class Reader
        {
            private readonly HtmlNote note;
            private readonly StringBuilder text = new StringBuilder();
            private readonly List<Frame> stack = new List<Frame> { new Frame { Tag = "" } };
            private Frame Top { get { return stack[stack.Count - 1]; } }
            private int breaks;
            private bool space;
            private static readonly HashSet<string> voidTags = new HashSet<string>(
                "area base br col embed hr img input link meta param source track wbr".Split(' '));
            private static readonly HashSet<string> blocks = new HashSet<string>(
                "p div section article header footer main aside nav figure figcaption blockquote ul ol li dl dt dd table tr pre address details summary".Split(' '));
            private static readonly HashSet<string> invisible = new HashSet<string>(
                "head script style template iframe object svg canvas noscript audio video".Split(' '));
            private static readonly Regex hiddenStyle = new Regex(@"(?:^|;)\s*(?:display\s*:\s*none|visibility\s*:\s*hidden)\s*(?:!important\s*)?(?:;|$)", RegexOptions.IgnoreCase);
            public Reader(HtmlNote note) { this.note = note; }

            public string Read(string html)
            {
                int pos = 0;
                while (pos < html.Length)
                {
                    int start = html.IndexOf('<', pos);
                    if (start < 0) start = html.Length;
                    if (!Top.Hidden && start > pos) AddText(html.Substring(pos, start - pos));
                    if (start == html.Length) break;
                    pos = start + 1;
                    if (Match(html, pos, "!--"))
                    {
                        int stop = html.IndexOf("-->", pos + 3, StringComparison.Ordinal);
                        pos = stop < 0 ? html.Length : stop + 3;
                        continue;
                    }
                    if (pos < html.Length && (html[pos] == '!' || html[pos] == '?'))
                    { pos = EndTag(html, pos); continue; }
                    bool closing = pos < html.Length && html[pos] == '/';
                    int nameStart = pos + (closing ? 1 : 0), k = nameStart;
                    if (k == html.Length || !IsLetter(html[k]))
                    { if (!Top.Hidden) AddText("<"); continue; }
                    while (k < html.Length && (IsLetter(html[k]) || Char.IsDigit(html[k]) || html[k] == '-' || html[k] == ':')) k++;
                    string name = html.Substring(nameStart, k - nameStart).ToLowerInvariant();
                    int next = EndTag(html, k);
                    if (closing) Close(name);
                    else
                    {
                        bool empty = voidTags.Contains(name) || (next > k + 1 && html[next - 2] == '/');
                        var attrs = Attributes(html, k, next - 1);
                        Open(name, attrs, empty);
                        if (!empty && (name == "style" || name == "script" || name == "iframe"))
                        {
                            string end = "</" + name;
                            int marker = next;
                            do
                            {
                                marker = html.IndexOf(end, marker, StringComparison.OrdinalIgnoreCase);
                                if (marker < 0) break;
                                int tail = marker + end.Length;
                                if (tail == html.Length || html[tail] == '>' || Char.IsWhiteSpace(html[tail])) break;
                                marker = tail;
                            } while (marker < html.Length);
                            next = marker < 0 ? html.Length : marker;
                        }
                    }
                    pos = next;
                }
                return text.ToString();
            }
            private static bool Match(string s, int at, string value)
            { return at + value.Length <= s.Length && String.CompareOrdinal(s, at, value, 0, value.Length) == 0; }
            private static bool IsLetter(char c) { return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'); }
            private static int EndTag(string html, int from)
            {
                char quote = '\0';
                for (int i = from; i < html.Length; i++)
                {
                    char c = html[i];
                    if (quote != '\0') { if (c == quote) quote = '\0'; }
                    else if (c == '"' || c == '\'') quote = c;
                    else if (c == '>') return i + 1;
                }
                return html.Length;
            }
            private static Dictionary<string, string> Attributes(string html, int p, int end)
            {
                var result = new Dictionary<string, string>();
                while (p < end)
                {
                    if (Char.IsWhiteSpace(html[p]) || html[p] == '/') { p++; continue; }
                    int start = p;
                    while (p < end && !Char.IsWhiteSpace(html[p]) && html[p] != '=' && html[p] != '/') p++;
                    if (p == start) { p++; continue; }
                    string key = html.Substring(start, p - start).ToLowerInvariant();
                    while (p < end && Char.IsWhiteSpace(html[p])) p++;
                    int a = p, b = p;
                    if (p < end && html[p] == '=')
                    {
                        p++; while (p < end && Char.IsWhiteSpace(html[p])) p++;
                        char quote = p < end && (html[p] == '"' || html[p] == '\'') ? html[p++] : '\0';
                        a = p;
                        while (p < end && (quote != '\0' ? html[p] != quote : !Char.IsWhiteSpace(html[p]))) p++;
                        b = p; if (quote != '\0' && p < end) p++;
                    }
                    if (key == "hidden" || key == "aria-hidden" || key == "style" || key == "src" || key == "alt" || key == "start")
                        result[key] = html.Substring(a, b - a);
                }
                return result;
            }

            private static bool Heading(string name)
            { return name.Length == 2 && name[0] == 'h' && name[1] >= '1' && name[1] <= '6'; }
            private void Close(string name)
            {
                for (int i = stack.Count - 1; i > 0; i--)
                {
                    if (stack[i].Tag != name) continue;
                    bool visible = !stack[i].Hidden;
                    stack.RemoveRange(i, stack.Count - i);
                    if (visible && (Heading(name) || blocks.Contains(name))) Boundary(1);
                    break;
                }
            }
            private void Open(string name, Dictionary<string, string> attrs, bool empty)
            {
                if (name == "body") Close("head");
                if ((name == "p" && Top.Tag == "p") || (name == "li" && Top.Tag == "li") ||
                    (name == "tr" && Top.Tag == "tr") || ((name == "td" || name == "th") && (Top.Tag == "td" || Top.Tag == "th"))) Close(Top.Tag);
                string value;
                var frame = new Frame { Tag = name, Style = Top.Style, Pre = Top.Pre || name == "pre",
                    Hidden = Top.Hidden || invisible.Contains(name) || attrs.ContainsKey("hidden") ||
                        (attrs.TryGetValue("aria-hidden", out value) && value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)) ||
                        (attrs.TryGetValue("style", out value) && hiddenStyle.IsMatch(value)) };
                if (!frame.Hidden)
                {
                    if (Heading(name)) { Boundary(2); frame.Style |= name == "h1" ? Style.Title : Style.Heading; }
                    else if (name == "br") Boundary(breaks + 1);
                    else if (name == "hr") Boundary(2);
                    else if (blocks.Contains(name)) Boundary(1);
                    if (name == "code" || name == "pre" || name == "kbd" || name == "samp") frame.Style |= Style.Code;
                    if (name == "strong" || name == "b" || name == "th") frame.Style |= Style.Bold;
                    if (name == "ol" && (!attrs.TryGetValue("start", out value) || !Int32.TryParse(value, out frame.Number))) frame.Number = 1;
                    if (name == "li")
                    {
                        string bullet = "• ";
                        for (int i = stack.Count - 1; i > 0; i--)
                        {
                            if (stack[i].Tag == "ul") break;
                            if (stack[i].Tag == "ol") { bullet = (stack[i].Number++).ToString() + ". "; break; }
                        }
                        Append(bullet, frame.Style);
                    }
                    if (name == "td" || name == "th")
                    {
                        for (int i = stack.Count - 1; i > 0; i--)
                        {
                            if (stack[i].Tag != "tr") continue;
                            if (stack[i].Cells++ > 0) { space = false; Append("\t", Style.Normal); }
                            break;
                        }
                    }
                    if (name == "img")
                    {
                        string src, alt;
                        attrs.TryGetValue("src", out src); attrs.TryGetValue("alt", out alt);
                        alt = DecodeText(alt ?? "").Trim();
                        if (alt.Equals("alt text", StringComparison.OrdinalIgnoreCase)) alt = "";
                        if (alt.Length > 120) alt = alt.Substring(0, 120);
                        string label = "图 " + (note.images.Count + 1) + (alt == "" ? "" : " · " + alt);
                        if (note.images.Count >= 4096) throw new InvalidDataException("笔记中的插图数量过多，请分章打开。");
                        note.images.Add(new Figure { Source = src ?? "", Label = label });
                        Append("〔" + label + "〕", frame.Style);
                    }
                }
                if (!empty)
                {
                    if (stack.Count >= 1024) throw new InvalidDataException("笔记的 HTML 嵌套层数过多。");
                    stack.Add(frame);
                }
            }
            private void Boundary(int n) { breaks = Math.Min(2, Math.Max(n, breaks)); space = false; }
            private static bool HtmlSpace(char c)
            { return c == ' ' || c == '\n' || c == '\r' || c == '\t' || c == '\f'; }
            private static string DecodeText(string s)
            {
                if (s.IndexOf('&') < 0) return s;
                return WebUtility.HtmlDecode(s.Replace("&apos;", "&#39;").Replace("&Tab;", "&#9;")
                    .Replace("&NewLine;", "&#10;").Replace("&colon;", "&#58;").Replace("&sol;", "&#47;"));
            }
            private void AddText(string s)
            {
                s = DecodeText(s);
                if (Top.Pre) { Append(s.Replace("\r\n", "\n").Replace('\r', '\n'), Top.Style); return; }
                for (int i = 0; i < s.Length;)
                {
                    if (HtmlSpace(s[i])) { space = true; i++; continue; }
                    int start = i;
                    while (i < s.Length && !HtmlSpace(s[i])) i++;
                    Append(s.Substring(start, i - start), Top.Style);
                }
            }
            private void Append(string s, Style style)
            {
                if (s.Length == 0) return;
                int separatorLength = Math.Max(breaks, space && text.Length > 0 ? 1 : 0);
                if (text.Length + s.Length + separatorLength > MaxText) throw new InvalidDataException("笔记正文超过 100 万个字符，请分章打开。");
                if (text.Length > 0)
                {
                    if (breaks > 0)
                    {
                        int n = text.Length, present = 0;
                        while (present < breaks && present < n && text[n - present - 1] == '\n') present++;
                        text.Append('\n', breaks - present);
                    }
                    else if (space && !HtmlSpace(text[text.Length - 1])) text.Append(' ');
                }
                breaks = 0; space = false;
                if (note.runs.Count == 0 || note.runs[note.runs.Count - 1].Style != style)
                    note.runs.Add(new Run { Start = text.Length, Style = style });
                foreach (char c in s)
                    if (c == '\t' || c == '\n' || c >= ' ') text.Append(c);
            }
        }

        public void Display(RichTextBox box)
        {
            box.ReadOnly = true; box.DetectUrls = false; box.WordWrap = true;
            var rtf = new StringBuilder(@"{\rtf1\ansi\deff0\uc1{\fonttbl{\f0\fswiss Microsoft YaHei;}{\f1\fmodern Consolas;}}{\colortbl;\red27\green42\blue55;\red0\green100\blue90;}\viewkind4\pard ");
            for (int i = 0; i < runs.Count; i++)
            {
                Style style = runs[i].Style;
                bool heading = (style & (Style.Title | Style.Heading)) != 0;
                rtf.Append((style & Style.Code) != 0 ? @"\f1" : @"\f0");
                rtf.Append(heading ? @"\cf2" : @"\cf1");
                rtf.Append((style & Style.Bold) != 0 || heading ? @"\b" : @"\b0");
                rtf.Append((style & Style.Title) != 0 ? @"\fs32 " : heading ? @"\fs26 " : @"\fs21 ");
                int end = i + 1 < runs.Count ? runs[i + 1].Start : Text.Length;
                for (int j = runs[i].Start; j < end; j++)
                {
                    char c = Text[j];
                    if (c == '\n') rtf.Append(@"\par ");
                    else if (c == '\t') rtf.Append(@"\tab ");
                    else if (c == '\\' || c == '{' || c == '}') rtf.Append('\\').Append(c);
                    else if (c > 126) rtf.Append(@"\u").Append((int)(short)c).Append('?');
                    else rtf.Append(c);
                }
            }
            box.Rtf = rtf.Append('}').ToString();
            if (box.Text != Text) box.Text = Text;
            box.Select(0, 0); box.ScrollToCaret();
        }

        public void ShowImages(IWin32Window owner)
        {
            if (ImageCount == 0) return;
            using (var dialog = new Form { Text = "笔记插图 · " + Name, StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false, ShowInTaskbar = false, Size = new Size(800, 580), MinimumSize = new Size(400, 280) })
            using (var picture = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White })
            {
                Rectangle bounds = Screen.FromHandle(owner == null ? IntPtr.Zero : owner.Handle).WorkingArea;
                dialog.Size = new Size(Math.Min(dialog.Width, bounds.Width), Math.Min(dialog.Height, bounds.Height));
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(8) };
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var tools = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, AutoSize = true };
                tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); tools.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                var select = new StudioCombo { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "选择笔记插图" };
                tools.MinimumSize = new Size(0, select.GetPreferredSize(Size.Empty).Height + select.Margin.Vertical);
                var actual = new CheckBox { Text = "原始大小", AutoSize = true, Anchor = AnchorStyles.Left };
                var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.White };
                var status = new Label { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(2, 5, 2, 2) };
                actual.CheckedChanged += delegate
                {
                    picture.Dock = actual.Checked ? DockStyle.None : DockStyle.Fill;
                    picture.SizeMode = actual.Checked ? PictureBoxSizeMode.AutoSize : PictureBoxSizeMode.Zoom;
                    viewport.AutoScrollPosition = Point.Empty;
                };
                select.SelectedIndexChanged += delegate
                {
                    Image old = picture.Image;
                    picture.Image = null; if (old != null) old.Dispose();
                    viewport.AutoScrollPosition = Point.Empty;
                    try
                    {
                        picture.Image = ReadImage(select.SelectedIndex);
                        status.Text = String.Format("{0} / {1}   ·   {2} × {3}", select.SelectedIndex + 1, images.Count, picture.Image.Width, picture.Image.Height);
                        actual.Enabled = true;
                    }
                    catch (Exception ex)
                    {
                        status.Text = ex is InvalidDataException ? ex.Message : "插图无法读取，请检查原笔记及同目录图片。";
                        actual.Enabled = false;
                    }
                };
                select.Items.AddRange(images.ToArray());
                tools.Controls.Add(select, 0, 0); tools.Controls.Add(actual, 1, 0);
                viewport.Controls.Add(picture); layout.Controls.Add(tools, 0, 0); layout.Controls.Add(viewport, 0, 1);
                layout.Controls.Add(status, 0, 2); dialog.Controls.Add(layout);
                try { select.SelectedIndex = 0; dialog.ShowDialog(owner); }
                finally { if (picture.Image != null) { picture.Image.Dispose(); picture.Image = null; } }
            }
        }

        private const int ImageBytes = 8 * 1024 * 1024;
        internal Bitmap ReadImage(int index)
        {
            string src = images[index].Source.Trim();
            byte[] bytes;
            if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = src.IndexOf(',');
                if (comma < 0 || comma > 200 || !Regex.IsMatch(src.Substring(0, comma),
                        @"^data:image/(?:png|jpe?g|gif)(?:;[^;,]+)*;base64$", RegexOptions.IgnoreCase))
                    throw new InvalidDataException("此插图格式无法显示。支持 PNG、JPEG 和静态 GIF。");
                if ((long)(src.Length - comma - 1) > (ImageBytes + 2L) / 3 * 4 + 8192)
                    throw new InvalidDataException("单张插图的文件上限为 8 MiB。");
                bytes = Convert.FromBase64String(src.Substring(comma + 1));
            }
            else
            {
                src = Uri.UnescapeDataString(WebUtility.HtmlDecode(src)).Trim();
                string directory = System.IO.Path.GetDirectoryName(FullPath);
                if (directory.StartsWith(@"\\", StringComparison.Ordinal) || src.Length == 0 || src.IndexOf(':') >= 0 ||
                    System.IO.Path.IsPathRooted(src) || src.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0)
                    throw new InvalidDataException("此插图引用了外部地址。阅读器可显示笔记内嵌或同目录下的图片。");
                string basePath = directory.TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
                string file = System.IO.Path.GetFullPath(System.IO.Path.Combine(directory, src));
                if (!file.StartsWith(basePath, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("此图片位于笔记目录之外。");
                string extension = System.IO.Path.GetExtension(file).ToLowerInvariant();
                if (extension != ".png" && extension != ".jpg" && extension != ".jpeg" && extension != ".gif")
                    throw new InvalidDataException("此插图格式无法显示。支持 PNG、JPEG 和静态 GIF。");
                // Prevent an ordinary looking relative path from going through a directory junction to another location.
                string root = System.IO.Path.GetPathRoot(file);
                string component = root;
                foreach (var name in file.Substring(root.Length).Split(System.IO.Path.DirectorySeparatorChar))
                {
                    component = System.IO.Path.Combine(component, name);
                    if ((File.GetAttributes(component) & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("图片路径包含文件系统链接。");
                }
                bytes = ReadFile(file, ImageBytes, "单张插图的文件上限为 8 MiB。");
            }
            if (bytes.Length > ImageBytes) throw new InvalidDataException("单张插图的文件上限为 8 MiB。");
            Size size = ImageSize(bytes);
            if (size.Width < 1 || size.Height < 1 || size.Width > 16000 || size.Height > 16000 || (long)size.Width * size.Height > 12000000)
                throw new InvalidDataException("插图的格式或尺寸不受支持，单张上限为 1200 万像素。");
            using (var stream = new MemoryStream(bytes, false))
            using (var image = Image.FromStream(stream, false, true))
            {
                if (image.Width != size.Width || image.Height != size.Height) throw new InvalidDataException("插图尺寸无效。");
                return new Bitmap(image);
            }
        }

        private static int Big32(byte[] b, int i)
        { return (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3]; }
        private static int Big16(byte[] b, int i) { return (b[i] << 8) | b[i + 1]; }
        private static int Little16(byte[] b, int i) { return b[i] | (b[i + 1] << 8); }
        private static Size ImageSize(byte[] b)
        {
            if (b.Length >= 33 && Big32(b, 0) == unchecked((int)0x89504e47) && Big32(b, 4) == 0x0d0a1a0a &&
                Big32(b, 8) == 13 && Big32(b, 12) == 0x49484452) return new Size(Big32(b, 16), Big32(b, 20));
            if (b.Length >= 14 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F')
            {
                var canvas = new Size(Little16(b, 6), Little16(b, 8));
                int p = 13, count = 0;
                if ((b[10] & 128) != 0) p += 3 * (2 << (b[10] & 7));
                while (p < b.Length)
                {
                    int marker = b[p++];
                    if (marker == 0x3b) return count == 1 ? canvas : Size.Empty;
                    if (marker == 0x21) p++;
                    else if (marker == 0x2c)
                    {
                        if (++count > 1 || p + 9 >= b.Length ||
                            Little16(b, p) + Little16(b, p + 4) > canvas.Width ||
                            Little16(b, p + 2) + Little16(b, p + 6) > canvas.Height) break;
                        int packed = b[p + 8]; p += 9;
                        if ((packed & 128) != 0) p += 3 * (2 << (packed & 7));
                        p++; // LZW code size, followed by image data sub-blocks.
                    }
                    else break;
                    while (p < b.Length && b[p] > 0) p += 1 + b[p];
                    p++;
                }
                return Size.Empty;
            }
            if (b.Length >= 4 && b[0] == 0xff && b[1] == 0xd8)
            {
                int p = 2;
                while (p + 4 < b.Length && b[p++] == 0xff)
                {
                    while (p < b.Length && b[p] == 0xff) p++;
                    if (p + 3 > b.Length) break;
                    int marker = b[p++], n = Big16(b, p);
                    if (n < 2 || p + n > b.Length || marker == 0xda || marker == 0xd9) break;
                    if (marker >= 0xc0 && marker <= 0xcf && marker != 0xc4 && marker != 0xc8 && marker != 0xcc && n >= 8)
                        return new Size(Big16(b, p + 5), Big16(b, p + 3));
                    p += n;
                }
            }
            return Size.Empty;
        }
    }
}
