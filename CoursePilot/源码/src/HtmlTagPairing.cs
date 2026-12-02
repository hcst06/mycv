using System;
using System.Collections.Generic;

namespace CoursePilot
{
    internal static class HtmlTagPairing
    {
        private static readonly HashSet<string> VoidElements = new HashSet<string>(
            "area base br col embed hr img input link meta param source track wbr".Split(' '),
            StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> TextElements = new HashSet<string>(
            "script style textarea title xmp iframe noembed noframes".Split(' '), StringComparer.OrdinalIgnoreCase);

        // Null is ordinary input. An empty string means an opening tag already has a closer.
        internal static string ClosingTag(string document, int caret)
        {
            if (caret <= 0 || caret > document.Length) return null;
            string text = caret < document.Length && document[caret] == '>' ? document : document.Insert(caret, ">");
            var open = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string candidate = null, raw = null;
            int needed = 0, at = 0;
            while (at < text.Length)
            {
                at = raw == null ? text.IndexOf('<', at) : FindRawEnd(text, at, raw);
                if (at < 0 || (candidate == null && at > caret)) break;
                raw = null;
                if (At(text, at, "<!--")) { at = After(text, at + 4, "-->"); continue; }
                if (At(text, at, "<![CDATA[")) { at = After(text, at + 9, "]]>"); continue; }
                at++;
                if (at >= text.Length) break;
                if (text[at] == '!' || text[at] == '?')
                {
                    at = TagEnd(text, at + 1, true) + 1;
                    continue;
                }
                bool closing = text[at] == '/';
                if (closing) at++;
                if (at >= text.Length || !AsciiLetter(text[at])) continue;
                int start = at++;
                while (at < text.Length && (Char.IsLetterOrDigit(text[at]) || "-_:.".IndexOf(text[at]) >= 0)) at++;
                if (at >= text.Length || !Boundary(text[at])) continue;
                string name = text.Substring(start, at - start);
                int end = TagEnd(text, at, false);
                at = end;
                if (at == text.Length || text[at] == '<') continue;
                at++;
                if (text[end - 1] == '/' || VoidElements.Contains(name)) continue;
                if (!closing && TextElements.Contains(name)) raw = name;

                if (end < caret)
                {
                    int depth;
                    open.TryGetValue(name, out depth);
                    if (closing && depth <= 1) open.Remove(name);
                    else open[name] = closing ? depth - 1 : depth + 1;
                }
                else if (end == caret && !closing)
                {
                    candidate = name;
                    // A following </div> may already belong to an outer <div>.
                    open.TryGetValue(name, out needed);
                    needed++;
                }
                else if (candidate != null && String.Equals(name, candidate, StringComparison.OrdinalIgnoreCase))
                {
                    needed += closing ? -1 : 1;
                    if (needed == 0) return "";
                }
            }
            return candidate == null ? null : "</" + candidate + ">";
        }

        private static int FindRawEnd(string text, int start, string name)
        {
            string marker = "</" + name;
            while (start < text.Length)
            {
                int at = text.IndexOf(marker, start, StringComparison.OrdinalIgnoreCase);
                if (at < 0) break;
                start = at + marker.Length;
                if (start < text.Length && Boundary(text[start])) return at;
            }
            return -1;
        }

        private static int TagEnd(string text, int at, bool declaration)
        {
            char quote = '\0';
            for (; at < text.Length; at++)
            {
                char c = text[at];
                if (quote != '\0') { if (c == quote) quote = '\0'; }
                else if (c == '\'' || c == '"') quote = c;
                else if (c == '>' || (!declaration && c == '<')) break;
            }
            return at;
        }

        private static bool Boundary(char c) { return Char.IsWhiteSpace(c) || c == '/' || c == '>'; }
        private static bool AsciiLetter(char c) { return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'); }
        private static bool At(string text, int at, string value)
        {
            return text.Length - at >= value.Length && String.CompareOrdinal(text, at, value, 0, value.Length) == 0;
        }
        private static int After(string text, int at, string delimiter)
        {
            int end = text.IndexOf(delimiter, at, StringComparison.Ordinal);
            return end < 0 ? text.Length : end + delimiter.Length;
        }
    }
}
