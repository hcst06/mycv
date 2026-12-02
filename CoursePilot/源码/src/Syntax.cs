using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CoursePilot
{
    internal static class Syntax
    {
        private enum Language { CStyle, Python, JavaScript, VisualBasic, Sql, Markup, Json }
        private static HashSet<string> Words(string words, bool insensitive)
        {
            return new HashSet<string>(words.Split(' '), insensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        }
        private static readonly HashSet<string> CWords = Words(
            "abstract alignas alignof as asm async await base bool boolean break byte case catch char checked class const constexpr continue " +
            "decimal default delegate delete do double else enum event explicit export extends extern false final finally fixed float for foreach friend " +
            "get goto if implements implicit import in int interface internal is long namespace native new null nullptr object operator out override " +
            "package params partial private protected public readonly record ref register return sbyte sealed set short signed sizeof stackalloc static " +
            "string struct super switch synchronized template this throw throws true try typedef typename uint ulong unchecked union unsafe unsigned " +
            "ushort using var virtual void volatile when where while yield include define endif ifdef ifndef pragma", false);
        private static readonly HashSet<string> PyWords = Words(
            "and as assert async await break case class continue def del elif else except False finally for from global if import in is lambda " +
            "match None nonlocal not or pass raise return True try while with yield", false);
        private static readonly HashSet<string> JsWords = Words(
            "as async await break case catch class const continue debugger declare default delete do else enum export extends false finally for " +
            "from function get if implements import in instanceof interface keyof let new null of private protected public readonly return set " +
            "static super switch this throw true try type typeof undefined var void while yield", false);
        private static readonly HashSet<string> VbWords = Words(
            "AddHandler And AndAlso As Boolean ByRef Byte ByVal Call Case Catch Char Class Const Continue Date Decimal Default Dim Do Double Each " +
            "Else ElseIf End Enum Erase Event Exit False Finally For Friend Function Get Handles If Implements Imports In Inherits Integer " +
            "Interface Is IsNot Long Loop Me Module MustOverride Namespace New Next Not Nothing Object Of On Option Optional Or OrElse " +
            "Overrides Private Property Protected Public ReadOnly ReDim RemoveHandler Resume Return Select Set Shared Short Single Static " +
            "Step String Structure Sub Then Throw To True Try Using While With Xor", true);
        private static readonly HashSet<string> SqlWords = Words(
            "add all alter and any as asc begin between bigint bit by case cast check column commit constraint count create cross database " +
            "date datetime decimal declare default delete desc distinct drop else end except exec exists fetch float foreign from full function " +
            "grant group having if in index inner insert int integer intersect into is join key left like limit not null numeric nvarchar on " +
            "or order outer over primary procedure references return right rollback row select set table then top transaction trigger union " +
            "unique update use values varchar view when where while with", true);
        private static readonly HashSet<string> JsonWords = Words("true false null", false);

        private static bool Recognize(string relative, out Language language, out HashSet<string> words)
        {
            switch (Path.GetExtension(relative ?? "").ToLowerInvariant())
            {
                case ".c": case ".cc": case ".cpp": case ".cxx": case ".h": case ".hpp": case ".hxx":
                case ".cs": case ".csx": case ".java": case ".kt": case ".kts":
                    language = Language.CStyle; words = CWords; return true;
                case ".py": case ".pyi": case ".pyw":
                    language = Language.Python; words = PyWords; return true;
                case ".js": case ".jsx": case ".cjs": case ".mjs": case ".ts": case ".tsx":
                    language = Language.JavaScript; words = JsWords; return true;
                case ".bas": case ".frm": case ".vb": case ".vbs":
                    language = Language.VisualBasic; words = VbWords; return true;
                case ".sql":
                    language = Language.Sql; words = SqlWords; return true;
                case ".xml": case ".xaml": case ".axaml": case ".html": case ".htm": case ".aspx": case ".csproj": case ".vbproj": case ".resx":
                    language = Language.Markup; words = null; return true;
                case ".json":
                    language = Language.Json; words = JsonWords; return true;
                default:
                    language = Language.CStyle; words = null; return false;
            }
        }

        private static bool At(string s, int at, string value)
        {
            return at + value.Length <= s.Length && String.CompareOrdinal(s, at, value, 0, value.Length) == 0;
        }

        private static int Through(string s, int start, string delimiter)
        {
            int found = s.IndexOf(delimiter, start, StringComparison.Ordinal);
            return found < 0 ? s.Length : found + delimiter.Length;
        }

        private static int Quoted(string s, int start, Language language)
        {
            char quote = s[start];
            bool verbatim = language == Language.CStyle && start > 0 && s[start - 1] == '@';
            bool triple = language == Language.Python && start + 2 < s.Length &&
                          s[start + 1] == quote && s[start + 2] == quote;
            bool doubled = verbatim || language == Language.VisualBasic || language == Language.Sql;
            bool escapes = !doubled && language != Language.Markup;
            bool multiline = triple || verbatim || language == Language.Sql || language == Language.Markup || quote == (char)96;
            int i = start + (triple ? 3 : 1);
            while (i < s.Length)
            {
                char c = s[i++];
                if (!multiline && c == '\n') return i - 1;
                if (escapes && c == '\\' && i < s.Length) { i++; continue; }
                if (c != quote) continue;
                if (triple)
                {
                    if (i + 1 < s.Length && s[i] == quote && s[i + 1] == quote) return i + 2;
                }
                else if (doubled && i < s.Length && s[i] == quote) i++;
                else return i;
            }
            return i;
        }

        private static void Escape(StringBuilder result, string text, int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                char c = text[i];
                switch (c)
                {
                    case '\\': case '{': case '}': result.Append('\\').Append(c); break;
                    case '\n': result.Append(@"\par "); break;
                    case '\t': result.Append(@"\tab "); break;
                    default:
                        if (c < 32 || c >= 127) result.Append(@"\u").Append(((short)c).ToString(CultureInfo.InvariantCulture)).Append('?');
                        else result.Append(c);
                        break;
                }
            }
        }

        private static int Token(string text, int start, Language language, HashSet<string> words, out int color)
        {
            bool cFamily = language == Language.CStyle || language == Language.JavaScript;
            char c = text[start];
            color = 1;
            int end = start + 1;
            if (language == Language.Markup && At(text, start, "<!--"))
            {
                color = 3;
                end = Through(text, start + 4, "-->");
            }
            else if ((cFamily || language == Language.Sql) && At(text, start, "/*"))
            {
                color = 3;
                end = Through(text, start + 2, "*/");
            }
            else if ((cFamily && At(text, start, "//")) || (language == Language.Sql && At(text, start, "--")) ||
                     (language == Language.VisualBasic && c == '\'') || (language == Language.Python && c == '#'))
            {
                color = 3;
                int newline = text.IndexOf('\n', start);
                end = newline < 0 ? text.Length : newline;
            }
            else if (c == '"' || (c == '\'' && language != Language.Json) || (c == (char)96 && language == Language.JavaScript))
            {
                color = 4;
                end = Quoted(text, start, language);
            }
            else if (language == Language.Markup && c == '<')
            {
                color = 2;
                if (end < text.Length && text[end] == '/') end++;
                while (end < text.Length && (Char.IsLetterOrDigit(text[end]) || "-:.".IndexOf(text[end]) >= 0)) end++;
            }
            else if (c == '_' || c == '$' || Char.IsLetter(c))
            {
                while (end < text.Length && (text[end] == '_' || text[end] == '$' || Char.IsLetterOrDigit(text[end]))) end++;
                if (words != null && words.Contains(text.Substring(start, end - start))) color = 2;
            }
            else if (Char.IsDigit(c))
            {
                color = 5;
                while (end < text.Length && (Char.IsLetterOrDigit(text[end]) || text[end] == '.' || text[end] == '_')) end++;
            }
            return end;
        }

        internal static string IdentifierSuffix(string file, string text, int caret)
        {
            Language language;
            HashSet<string> words;
            if (caret <= 0 || caret > text.Length || text.Length > 262144 ||
                !Recognize(file, out language, out words) || language == Language.Markup || language == Language.Json ||
                file.EndsWith(".jsx", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase))
                return "";
            if (caret < text.Length && IdentifierPart(text[caret])) return "";
            int begin = caret;
            while (begin > 0 && IdentifierPart(text[begin - 1])) begin--;
            int length = caret - begin;
            if (length < 3 || length > 100 || Char.IsDigit(text[begin])) return "";

            bool typedToken = false;
            string candidate = null;
            for (int start = 0; start < text.Length;)
            {
                int color;
                int end = Token(text, start, language, words, out color);
                if (color <= 2 && IdentifierPart(text[start]) && end - start >= length &&
                    String.CompareOrdinal(text, start, text, begin, length) == 0)
                {
                    if (start == begin && end == caret) typedToken = true;
                    else if (end - start == length) return ""; // The shorter symbol also exists.
                    else if (end - start > 100) return "";
                    else if (candidate == null) candidate = text.Substring(start, end - start);
                    else if (candidate.Length != end - start || String.CompareOrdinal(text, start, candidate, 0, candidate.Length) != 0)
                        return "";
                }
                start = end;
            }
            return typedToken && candidate != null ? candidate.Substring(length) : "";
        }

        private static bool IdentifierPart(char value)
        {
            return value == '_' || value == '$' || Char.IsLetterOrDigit(value);
        }

        internal static string Format(string relative, string text, float points)
        {
            Language language;
            HashSet<string> words;
            if (text.Length == 0 || text.Length > 64000 || !Recognize(relative, out language, out words)) return null;
            var result = new StringBuilder(text.Length * 2);
            result.Append(@"{\rtf1\ansi\deff0\uc1{\fonttbl{\f0\fmodern Consolas;}}{\colortbl;");
            result.Append(@"\red27\green42\blue55;\red84\green54\blue150;\red40\green112\blue66;\red139\green66\blue26;\red30\green88\blue145;}");
            result.Append(@"\viewkind4\pard\plain\f0\fs").Append(((int)Math.Round(points * 2)).ToString(CultureInfo.InvariantCulture)).Append(' ');
            int previousColor = 0;
            for (int start = 0; start < text.Length;)
            {
                int color;
                int end = Token(text, start, language, words, out color);
                if (color != previousColor)
                {
                    result.Append(@"\cf").Append(color).Append(' ');
                    previousColor = color;
                }
                Escape(result, text, start, end);
                start = end;
            }
            // Rich Edit consumes the RTF document's final paragraph mark. Keep a real
            // trailing line break in the source by supplying a separate final paragraph.
            if (text[text.Length - 1] == '\n') result.Append(@"\par ");
            return result.Append('}').ToString();
        }
    }
}
