using System;
using System.Collections.Generic;
using System.IO;
using CoursePilot;

internal static class FileManagerTests
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new Exception(reason);
    }

    private static void Refuse(Action action, string reason)
    {
        try { action(); }
        catch (IOException) { return; }
        throw new Exception(reason);
    }

    public static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "CoursePilot-FileTree-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string lesson = ProjectFiles.CreateItem(root, "", "课堂", true);
            string draft = ProjectFiles.CreateItem(root, lesson, "草稿.py", false);
            File.WriteAllText(Path.Combine(root, draft), "print(42)");
            string outputDir = ProjectFiles.CreateItem(root, "", "归档", true);
            var folders = new List<string>();
            Check(ProjectFiles.List(root, folders).Contains(draft) && folders.Contains(outputDir), "Empty folder missing");
            Refuse(delegate { ProjectFiles.CreateItem(root, lesson, "草稿.py", false); }, "Overwrote a file");
            Refuse(delegate { ProjectFiles.CreateItem(root, "..", "other.py", false); }, "Traversed parent");
            Refuse(delegate { ProjectFiles.CreateItem(root, "", "CON.py", false); }, "Accepted a reserved Windows name");
            Refuse(delegate { ProjectFiles.CreateItem(root, "", "a/b.py", false); }, "Accepted a slash in name");
            Refuse(delegate { ProjectFiles.MoveItem(root, lesson, lesson, "内层", true); }, "Moved folder into itself");
            Refuse(delegate { ProjectFiles.TrashItem(root, "", true); }, "Trashed the project root");
            string privateFile = Path.Combine(root, lesson, ".env");
            File.WriteAllText(privateFile, "fixture");
            Refuse(delegate { ProjectFiles.TrashItem(root, lesson, true); }, "Moved hidden content into trash");
            Refuse(delegate { ProjectFiles.MoveItem(root, lesson, outputDir, "课", true); }, "Moved unlisted content");
            Check(File.Exists(privateFile), "Lost hidden content");
            File.Delete(privateFile);
            string dest = ProjectFiles.MoveItem(root, lesson, outputDir, "课程", true);
            string moved = Path.Combine(dest, "草稿.py");
            Check(File.ReadAllText(Path.Combine(root, moved)) == "print(42)", "Moved file lost contents");
            RemovedProjectItem item = ProjectFiles.TrashItem(root, dest, true);
            Check(!Directory.Exists(Path.Combine(root, dest)) && Directory.Exists(item.Payload), "Delete did not retain folder");
            RemovedProjectItem restored = ProjectFiles.LastRemoval(root);
            Check(restored != null && restored.Relative == dest && restored.Directory, "Lost recovery path");
            Directory.CreateDirectory(Path.Combine(root, dest));
            Refuse(delegate { ProjectFiles.RestoreItem(root, restored); }, "Restore merged into occupied folder");
            Directory.Delete(Path.Combine(root, dest));
            ProjectFiles.RestoreItem(root, restored);
            Check(File.ReadAllText(Path.Combine(root, moved)) == "print(42)" && ProjectFiles.LastRemoval(root) == null, "Restore failed");
            string renamed = ProjectFiles.MoveItem(root, moved, dest, "提交.py", false);
            ProjectFiles.TrashItem(root, renamed, false);
            Check(ProjectFiles.LastRemoval(root).Relative == renamed, "File recovery path was lost");
            ProjectFiles.RestoreItem(root, ProjectFiles.LastRemoval(root));
            Check(File.ReadAllText(Path.Combine(root, renamed)) == "print(42)", "File recovery failed");
            string assets = ProjectFiles.CreateItem(root, "", "static", true);
            string image = Path.Combine(assets, "logo.png"), data = Path.Combine(assets, "data.csv");
            byte[] bytes = new byte[ProjectFiles.MaxFileBytes + 1];
            bytes[0] = 137; bytes[bytes.Length - 1] = 255;
            File.WriteAllBytes(Path.Combine(root, image), bytes);
            ProjectFiles.CreateItem(root, assets, "data.csv", false);
            string privateImage = Path.Combine(assets, "secret.png");
            File.WriteAllBytes(Path.Combine(root, privateImage), bytes);
            var media = new List<string>();
            var visible = ProjectFiles.List(root, null, media);
            Check(media.Contains(image) && media.Contains(data) && !media.Contains(privateImage), "Incorrect asset inventory");
            Check(!visible.Contains(image) && !visible.Contains(data) && !ProjectFiles.SafeFile("data.csv"), "Asset became an AI or editor source");
            Refuse(delegate { ProjectFiles.Read(root, image); }, "Binary entered text reader");
            Refuse(delegate { ProjectFiles.CreateItem(root, assets, "blank.png", false); }, "Created a broken media file");
            Refuse(delegate { ProjectFiles.MoveItem(root, image, assets, "logo.py", false); }, "Renamed media into editable source");
            Refuse(delegate { ProjectFiles.TrashItem(root, privateImage, false); }, "Trashed a private asset");
            File.Delete(Path.Combine(root, privateImage));
            string mediaMoved = ProjectFiles.MoveItem(root, assets, outputDir, "images", true);
            string renamedMedia = ProjectFiles.MoveItem(root, Path.Combine(mediaMoved, "logo.png"), mediaMoved, "header.png", false);
            ProjectFiles.TrashItem(root, renamedMedia, false);
            ProjectFiles.RestoreItem(root, ProjectFiles.LastRemoval(root));
            byte[] restoredImage = File.ReadAllBytes(Path.Combine(root, renamedMedia));
            Check(restoredImage.Length == bytes.Length && restoredImage[0] == 137 && restoredImage[bytes.Length-1] == 255,
                "Large binary was damaged by file management");
            Console.WriteLine("PASS  file tree create, move, rename, delete, restore and safe boundaries");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { Directory.Delete(root, true); }
    }
}
