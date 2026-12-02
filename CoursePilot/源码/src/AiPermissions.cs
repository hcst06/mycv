using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CoursePilot
{
    internal enum AiPermissionMode { Default, AutoReview, ReadOnly, FullAccess }
    internal enum AiWriteDecision { Review, ApproveOnce, Apply }

    internal static class AiPermissions
    {
        const string SettingsFile = "ai-permission.txt";
        const int LineLimit = 20, CharacterLimit = 1200;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        public static AiPermissionMode Load(string userDir)
        {
            string path = Path.Combine(userDir, SettingsFile);
            try
            {
                using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (input.Length > 64) return AiPermissionMode.Default;
                    using (var reader = new StreamReader(input, Utf8, false))
                    {
                        switch (reader.ReadToEnd().Trim())
                        {
                            case "ReadOnly": return AiPermissionMode.ReadOnly;
                            case "AutoReview": return AiPermissionMode.AutoReview;
                            case "FullAccess": return AiPermissionMode.FullAccess;
                            default: return AiPermissionMode.Default;
                        }
                    }
                }
            }
            catch (IOException) { return AiPermissionMode.Default; }
            catch (UnauthorizedAccessException) { return AiPermissionMode.Default; }
            catch (DecoderFallbackException) { return AiPermissionMode.Default; }
        }

        public static void Save(string userDir, AiPermissionMode mode)
        {
            if (!Enum.IsDefined(typeof(AiPermissionMode), mode)) throw new ArgumentOutOfRangeException("mode");
            Directory.CreateDirectory(userDir);
            string path = Path.Combine(userDir, SettingsFile);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] bytes = Utf8.GetBytes(mode.ToString());
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(bytes, 0, bytes.Length);
                    output.Flush(true);
                }
                try { File.Move(temporary, path); }
                catch (IOException)
                {
                    if (!File.Exists(path)) throw;
                    File.Replace(temporary, path, null);
                }
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        public static AiWriteDecision ForChanges(AiPermissionMode atRequest, AiPermissionMode current, IList<ProjectChange> changes)
        {
            if (atRequest == AiPermissionMode.ReadOnly || current == AiPermissionMode.ReadOnly)
                return AiWriteDecision.ApproveOnce;
            if (changes == null || changes.Count == 0) return AiWriteDecision.Review;
            foreach (var change in changes)
                if (change == null) return AiWriteDecision.Review;
            if (atRequest == AiPermissionMode.FullAccess && current == AiPermissionMode.FullAccess)
                return AiWriteDecision.Apply;
            // Only these two modes authorize an automatic write. Unknown modes act like Default.
            if ((atRequest != AiPermissionMode.AutoReview && atRequest != AiPermissionMode.FullAccess) ||
                (current != AiPermissionMode.AutoReview && current != AiPermissionMode.FullAccess))
                return AiWriteDecision.Review;

            int changedLines = 0, changedCharacters = 0;
            foreach (var change in changes)
            {
                if (change.IsNew || !String.Equals(Path.GetExtension(change.Relative), ".md", StringComparison.OrdinalIgnoreCase) ||
                    String.IsNullOrWhiteSpace(change.Text)) return AiWriteDecision.Review;
                string[] before = Diff.Lines(change.Original.Text);
                string[] after = Diff.Lines(change.Text);
                bool keptOriginalText = false;
                foreach (var line in Diff.Compare(before, after))
                {
                    if (line.Kind == ' ')
                    {
                        if (!String.IsNullOrWhiteSpace(before[line.OldIndex])) keptOriginalText = true;
                        continue;
                    }
                    changedLines++;
                    changedCharacters += line.Kind == '+' ? after[line.NewIndex].Length : before[line.OldIndex].Length;
                    if (changedLines > LineLimit || changedCharacters > CharacterLimit) return AiWriteDecision.Review;
                }
                if (!keptOriginalText) return AiWriteDecision.Review;
            }
            return AiWriteDecision.Apply;
        }
    }
}
