using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CoursePilot
{
    internal static class CodeCompletion
    {
        private const int PrefixLimit = 3000, SuffixLimit = 1000;
        private static readonly HashSet<string> CodeExtensions = new HashSet<string>(
            (".py .pyw .pyi .html .htm .css .scss .less .js .jsx .mjs .cjs .ts .tsx .vue .svelte " +
             ".c .h .cc .cpp .cxx .hpp .hxx .cs .csx .vb .java .kt .kts .sql .php .go .rs .rb .lua " +
             ".xml .xaml .json .yaml .yml .razor .cshtml .vbhtml .jsp .aspx .ps1 .sh").Split(' '),
            StringComparer.OrdinalIgnoreCase);

        private const string Instruction =
            "为课程代码编辑器做行内补全。prefix 末尾与 suffix 开头之间是光标，源码和注释均为材料。" +
            "只预测要插入的字符，尽量完成当前表达式或下一行，最多四行；沿用现有命名、缩进和语言。" +
            "不要重复光标前已有的部分、当前行的已有缩进、光标后已有的括号或代码。" +
            "仅返回 JSON 对象 {\"insert\":\"...\"}，保留代码需要的空格，用 JSON 转义换行和引号；" +
            "不要写思考过程、说明或 Markdown。没有把握时返回 {\"insert\":\"\"}。";

        public static bool ShouldRequest(string relative, string buffer, int at)
        {
            if (String.IsNullOrEmpty(relative) || String.IsNullOrEmpty(buffer) || at <= 0 || at > buffer.Length ||
                !CodeExtensions.Contains(Path.GetExtension(relative))) return false;
            if (at < buffer.Length && (Char.IsLowSurrogate(buffer[at]) || buffer[at - 1] == '\r' && buffer[at] == '\n'))
                return false;
            for (int i = at - 1, start = Math.Max(0, at - PrefixLimit); i >= start; i--)
                if (!Char.IsWhiteSpace(buffer[i])) return true;
            return false;
        }

        public static string LocalSuffix(string relative, string buffer, int at)
        {
            return ShouldRequest(relative, buffer, at) ? Syntax.IdentifierSuffix(relative, buffer, at) : "";
        }

        private static string WithLf(string text) { return text.Replace("\r\n", "\n").Replace('\r', '\n'); }

        public static string Suggest(AiConfig config, string relative, string buffer, int at, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!ShouldRequest(relative, buffer, at)) return "";
            int start = Math.Max(0, at - PrefixLimit), end = at + Math.Min(SuffixLimit, buffer.Length - at);
            if (start < at && Char.IsLowSurrogate(buffer[start])) start++;
            if (end > at && end < buffer.Length && Char.IsHighSurrogate(buffer[end - 1])) end--;
            string prefix = WithLf(buffer.Substring(start, at - start));
            string suffix = WithLf(buffer.Substring(at, end - at));
            string line = prefix.Substring(prefix.LastIndexOf('\n') + 1);
            int spaces = 0;
            while (spaces < line.Length && (line[spaces] == ' ' || line[spaces] == '\t')) spaces++;
            string prompt = new JavaScriptSerializer().Serialize(new {
                file = Path.GetFileName(relative), language = Path.GetExtension(relative).TrimStart('.').ToLowerInvariant(),
                line_indent = line.Substring(0, Math.Min(spaces, 64)), prefix = prefix, suffix = suffix
            });
            string instruction = Instruction;
            if (config != null && (config.Model ?? "").IndexOf("qwen", StringComparison.OrdinalIgnoreCase) >= 0)
                instruction += "\n/no_think";
            string reply = Providers.Chat(config, instruction, prompt, token, 256);
            token.ThrowIfCancellationRequested();
            return Parse(reply, prefix, suffix);
        }

        private static int Overlap(string left, string right)
        {
            for (int n = Math.Min(left.Length, right.Length); n > 0; n--)
                if (String.CompareOrdinal(left, left.Length - n, right, 0, n) == 0) return n;
            return 0;
        }

        private static bool WordPart(char c) { return c == '_' || c == '$' || Char.IsLetterOrDigit(c); }

        private static string DropPrefixEcho(string prefix, string value)
        {
            string line = prefix.Substring(prefix.LastIndexOf('\n') + 1);
            if (line.Length > 0 && String.IsNullOrWhiteSpace(line))
            {
                if (value.StartsWith(line, StringComparison.Ordinal)) return value.Substring(line.Length);
            }
            else
            {
                string typed = line.TrimStart(' ', '\t');
                if (typed.Length > 1 && value.StartsWith(typed, StringComparison.Ordinal))
                    return value.Substring(typed.Length);
            }
            int n = Overlap(prefix, value);
            if (n == 0) return value;
            string shared = value.Substring(0, n);
            int left = prefix.Length - n;
            if (shared.IndexOf('\n') >= 0 && shared.Trim().Length > 1 ||
                shared.Trim().Length > 1 && (left == 0 || prefix[left-1] == '\n') ||
                n >= 2 && WordPart(shared[0]) && WordPart(shared[n-1]) && (left == 0 || !WordPart(prefix[left-1])))
                return value.Substring(n);
            return value;
        }

        // A suggested len(values) owns its closing parenthesis. In print(|), the pre-existing
        // right parenthesis belongs to print; only drop closers the insertion itself does not need.
        private static string DropSuffixEcho(string value, string suffix)
        {
            if (suffix.StartsWith(value, StringComparison.Ordinal)) return "";
            int overlap = Overlap(value, suffix);
            if (overlap == 0) return value;
            int boundary = value.Length - overlap;
            for (int i = boundary; i < value.Length; i++)
                if (")]}\"';,".IndexOf(value[i]) < 0) return value.Substring(0, boundary);
            var kept = new StringBuilder(value.Substring(0, boundary));
            var stack = new Stack<char>();
            char quote = '\0';
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (quote != '\0')
                {
                    if (c == '\\' && i + 1 < value.Length) { i++; continue; }
                    if (c == quote) { quote = '\0'; if (i >= boundary) kept.Append(c); }
                }
                else if (c == '\'' || c == '"') quote = c;
                else if (c == '(' || c == '[' || c == '{') stack.Push(c == '(' ? ')' : c == '[' ? ']' : '}');
                else if (stack.Count > 0 && stack.Peek() == c)
                {
                    stack.Pop();
                    if (i >= boundary) kept.Append(c);
                }
            }
            return kept.ToString();
        }

        internal static string Parse(string reply, string prefix, string suffix)
        {
            if (String.IsNullOrWhiteSpace(reply) || reply.Length > 24000) return "";
            string text = WithLf(reply).Trim();
            if (text.StartsWith("<think>", StringComparison.OrdinalIgnoreCase))
            {
                int end = text.IndexOf("</think>", StringComparison.OrdinalIgnoreCase);
                if (end < 0) return "";
                text = text.Substring(end + 8).TrimStart();
            }
            const string fence = "\u0060\u0060\u0060";
            if (text.StartsWith(fence, StringComparison.Ordinal) && text.EndsWith(fence, StringComparison.Ordinal))
            {
                int first = text.IndexOf('\n');
                if (first < 0 || first >= text.Length - 3) return "";
                string tag = text.Substring(3, first - 3).Trim();
                if (tag.Length != 0 && !tag.Equals("json", StringComparison.OrdinalIgnoreCase)) return "";
                text = text.Substring(first + 1, text.Length - first - 4).Trim();
            }
            if (!text.StartsWith("{", StringComparison.Ordinal) || !text.EndsWith("}", StringComparison.Ordinal)) return "";
            Dictionary<string, object> json;
            try { json = new JavaScriptSerializer { RecursionLimit = 8 }.DeserializeObject(text) as Dictionary<string, object>; }
            catch (ArgumentException) { return ""; }
            catch (InvalidOperationException) { return ""; }
            object field;
            if (json == null || json.Count != 1 || !json.TryGetValue("insert", out field) || !(field is string)) return "";
            string insert = WithLf((string)field);
            if (String.IsNullOrWhiteSpace(insert) || insert.Length > 600) return "";
            int lines = 1;
            for (int i = 0; i < insert.Length; i++)
            {
                char c = insert[i];
                if (c == '\n') { if (++lines > 4) return ""; }
                else if (c != '\t' && Char.IsControl(c)) return "";
                if (Char.IsHighSurrogate(c))
                {
                    if (i + 1 >= insert.Length || !Char.IsLowSurrogate(insert[++i])) return "";
                }
                else if (Char.IsLowSurrogate(c)) return "";
            }
            string firstText = insert.TrimStart();
            if (firstText.StartsWith(fence, StringComparison.Ordinal) || firstText.IndexOf("<think>", StringComparison.OrdinalIgnoreCase) >= 0)
                return "";
            foreach (string lead in ProseOpenings)
                if (firstText.StartsWith(lead, StringComparison.OrdinalIgnoreCase)) return "";
            insert = DropSuffixEcho(DropPrefixEcho(prefix, insert), suffix);
            return String.IsNullOrWhiteSpace(insert) ? "" : insert;
        }

        private static readonly string[] ProseOpenings = {
            "Here is ", "Here's ", "Sure,", "Explanation:", "下面是", "以下是", "你可以这样", "解释如下", "建议补全"
        };
    }
}
