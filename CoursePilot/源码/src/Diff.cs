using System;
using System.Collections.Generic;
using System.Text;

namespace CoursePilot
{
    internal struct LineEdit
    {
        internal readonly char Kind;
        internal readonly int OldIndex, NewIndex;

        internal LineEdit(char kind, int oldIndex, int newIndex)
        {
            Kind = kind;
            OldIndex = oldIndex;
            NewIndex = newIndex;
        }
    }

    internal static class Diff
    {
        internal static string[] Lines(string text)
        {
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            if (normalized.Length == 0) return new string[0];
            if (normalized.EndsWith("\n", StringComparison.Ordinal))
                normalized = normalized.Substring(0, normalized.Length - 1);
            return normalized.Split('\n');
        }

        private static bool EndsWithBreak(string text)
        {
            return text.EndsWith("\n", StringComparison.Ordinal) || text.EndsWith("\r", StringComparison.Ordinal);
        }

        internal static List<LineEdit> Compare(string[] before, string[] after)
        {
            var edits = new List<LineEdit>();
            int cellBudget = 1000000;
            CompareRange(before, 0, before.Length, after, 0, after.Length, edits, ref cellBudget, 0);
            return edits;
        }

        private static void CompareRange(string[] a, int firstA, int endA, string[] b, int firstB, int endB,
                                         List<LineEdit> edits, ref int cellBudget, int depth)
        {
            while (firstA < endA && firstB < endB && a[firstA] == b[firstB])
                edits.Add(new LineEdit(' ', firstA++, firstB++));
            int suffix = 0;
            while (endA > firstA && endB > firstB && a[endA - 1] == b[endB - 1])
            {
                endA--;
                endB--;
                suffix++;
            }

            int n = endA - firstA, m = endB - firstB;
            long cells = ((long)n + 1) * (m + 1);
            if (n > 0 && m > 0 && cells <= cellBudget)
            {
                cellBudget -= (int)cells;
                var length = new int[n + 1, m + 1];
                for (int i = n - 1; i >= 0; i--)
                    for (int j = m - 1; j >= 0; j--)
                        length[i, j] = a[firstA + i] == b[firstB + j]
                            ? length[i + 1, j + 1] + 1 : Math.Max(length[i + 1, j], length[i, j + 1]);
                int x = 0, y = 0;
                while (x < n || y < m)
                {
                    if (x < n && y < m && a[firstA + x] == b[firstB + y])
                        edits.Add(new LineEdit(' ', firstA + x++, firstB + y++));
                    else if (x < n && (y == m || length[x + 1, y] >= length[x, y + 1]))
                        edits.Add(new LineEdit('-', firstA + x++, firstB + y));
                    else
                        edits.Add(new LineEdit('+', firstA + x, firstB + y++));
                }
            }
            else
            {
                // Split a large comparison around unchanged lines unique to both ranges.
                // Bounds on recursion and the DP budget keep memory predictable on generated code.
                var anchors = n > 0 && m > 0 && depth < 5
                    ? FindAnchors(a, firstA, endA, b, firstB, endB) : new List<LineEdit>();
                if (anchors.Count == 0)
                {
                    for (int i = firstA; i < endA; i++) edits.Add(new LineEdit('-', i, firstB));
                    for (int j = firstB; j < endB; j++) edits.Add(new LineEdit('+', endA, j));
                }
                else
                {
                    foreach (LineEdit anchor in anchors)
                    {
                        CompareRange(a, firstA, anchor.OldIndex, b, firstB, anchor.NewIndex, edits, ref cellBudget, depth + 1);
                        edits.Add(anchor);
                        firstA = anchor.OldIndex + 1;
                        firstB = anchor.NewIndex + 1;
                    }
                    CompareRange(a, firstA, endA, b, firstB, endB, edits, ref cellBudget, depth + 1);
                }
            }
            for (int i = 0; i < suffix; i++) edits.Add(new LineEdit(' ', endA + i, endB + i));
        }

        private static Dictionary<string, int> UniquePositions(string[] lines, int start, int end)
        {
            var positions = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = start; i < end; i++)
                positions[lines[i]] = positions.ContainsKey(lines[i]) ? -1 : i;
            return positions;
        }

        private static List<LineEdit> FindAnchors(string[] a, int firstA, int endA, string[] b, int firstB, int endB)
        {
            var left = UniquePositions(a, firstA, endA);
            var right = UniquePositions(b, firstB, endB);
            var candidates = new List<LineEdit>();
            var tails = new List<int>();
            var previous = new List<int>();
            for (int i = firstA; i < endA; i++)
            {
                int j;
                if (left[a[i]] != i || !right.TryGetValue(a[i], out j) || j < 0) continue;
                int lo = 0, hi = tails.Count;
                while (lo < hi)
                {
                    int mid = lo + (hi - lo) / 2;
                    if (candidates[tails[mid]].NewIndex < j) lo = mid + 1;
                    else hi = mid;
                }
                previous.Add(lo == 0 ? -1 : tails[lo - 1]);
                if (lo == tails.Count) tails.Add(candidates.Count);
                else tails[lo] = candidates.Count;
                candidates.Add(new LineEdit(' ', i, j));
            }
            var result = new List<LineEdit>(tails.Count);
            if (tails.Count != 0)
                for (int at = tails[tails.Count - 1]; at >= 0; at = previous[at]) result.Add(candidates[at]);
            result.Reverse();
            return result;
        }

        public static string Preview(string before, string after)
        {
            string[] a = Lines(before), b = Lines(after);
            var edits = Compare(a, b);
            var output = new StringBuilder();
            int scan = 0;
            while (scan < edits.Count)
            {
                while (scan < edits.Count && edits[scan].Kind == ' ') scan++;
                if (scan == edits.Count) break;
                int start = Math.Max(0, scan - 3);
                int lastChange = scan;
                while (++scan < edits.Count && scan - lastChange <= 7)
                    if (edits[scan].Kind != ' ') lastChange = scan;
                int end = Math.Min(edits.Count, lastChange + 4);
                int removed = 0, added = 0;
                for (int k = start; k < end; k++)
                {
                    if (edits[k].Kind != '+') removed++;
                    if (edits[k].Kind != '-') added++;
                }
                var entry = edits[start];
                output.AppendFormat("@@ -{0},{1} +{2},{3} @@", entry.OldIndex + (removed == 0 ? 0 : 1),
                                    removed, entry.NewIndex + (added == 0 ? 0 : 1), added).AppendLine();
                for (int k = start; k < end; k++)
                {
                    var edit = edits[k];
                    string line = edit.Kind == '-' ? a[edit.OldIndex] : b[edit.NewIndex];
                    output.Append(edit.Kind).Append(' ').AppendLine(line);
                }
            }
            if (EndsWithBreak(before) != EndsWithBreak(after))
                output.AppendLine(EndsWithBreak(after) ? "+ [文件末尾增加换行]" : "- [文件末尾移除换行]");
            return output.Length == 0 ? "没有代码行变化。" : output.ToString();
        }
    }
}
