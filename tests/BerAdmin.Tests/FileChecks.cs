using BerAdmin.Core;

/// <summary>Places on the target's drives and what the Files page does with files, on real folders of this computer.</summary>
internal static class FileChecks
{
    internal static void Run(Action<string, bool> check)
    {
        foreach (var (typed, place) in new (string, string?)[] {
            (@"C:\Windows\Temp", @"C:\Windows\Temp"), ("c:", @"C:\"), (@"c$\Users\", @"C:\Users"), (@"\\pc-07\D$\Data", @"D:\Data"), ("\"C:\\Program Files\"", @"C:\Program Files"),
            ("C:/Users//ayse", @"C:\Users\ayse"), (@"C:\Şirket\ölçü", @"C:\Şirket\ölçü"),
            ("", null), ("Windows", null), (@"\\pc-07", null), (@"\\pc-07\Users\x", null), (@"C:Windows", null), (@"C:\a\..\b", null), (@"C:\a\.", null), (@"C:\a*b", null), (@"C:\a:stream", null), (@"1:\x", null) })
            check($"place [{typed}]", RemotePath.Parse(typed) == place);
        foreach (var name in new[] { "", " ", ".", "..", "a/b", @"a\b", "a:b", "a?", "a ", "a.", "a\tb", new string('x', 256) })
            check($"refused name [{name}]", !RemotePath.IsName(name));
        check("names with spaces, dots and letters of any language", RemotePath.IsName("Yeni klasör (2).v1") && RemotePath.IsName(".config"));
        check("the share behind a place", RemotePath.Share("pc-07", @"C:\") == @"\\pc-07\C$\" && RemotePath.Share("pc-07", @"D:\Data\x.txt") == @"\\pc-07\D$\Data\x.txt");
        check("the way up ends at the drive", RemotePath.Parent(@"C:\a\b") == @"C:\a" && RemotePath.Parent(@"C:\a") == @"C:\" && RemotePath.Parent(@"C:\") is null &&
            RemotePath.Join(@"C:\", "a") == @"C:\a" && RemotePath.Join(@"C:\a", "b") == @"C:\a\b");
        check("what Windows needs stays", new[] { @"C:\", @"C:\Windows", @"C:\program files", @"C:\Users", @"C:\Windows\System32" }.All(RemotePath.BelongsToWindows) &&
            !new[] { @"C:\Windows\Temp\x", @"C:\Users\ayse", @"C:\Data", @"D:\Data\Windows" }.Any(RemotePath.BelongsToWindows));

        var root = Directory.CreateTempSubdirectory("beradmin-files-").FullName;
        try
        {
            string At(params string[] parts) => Path.Combine([root, .. parts]);
            Directory.CreateDirectory(At("from", "folder", "empty"));
            Directory.CreateDirectory(At("to"));
            File.WriteAllText(At("from", "folder", "b.txt"), "second");
            File.WriteAllText(At("from", "a.txt"), "first");
            File.SetLastWriteTimeUtc(At("from", "a.txt"), new DateTime(2020, 1, 2, 3, 4, 0, DateTimeKind.Utc));
            File.WriteAllBytes(At("from", "large.bin"), new byte[(5 << 20) + 3]);
            Directory.CreateSymbolicLink(At("from", "folder", "round"), At("from"));

            var list = FileWork.List(At("from"));
            check("folders first, then files by name", list.Select(e => e.Name).SequenceEqual(["folder", "a.txt", "large.bin"]) && list[0].IsFolder && list[1] is { Size: 5, IsFolder: false });

            var seen = new List<CopyProgress>();
            string[] sources = [At("from", "folder"), At("from", "a.txt"), At("from", "large.bin")];
            var count = FileWork.Copy(sources, At("to"), new Steps(seen.Add), default);
            check("files and folders are copied", count == 3 && File.ReadAllText(At("to", "a.txt")) == "first" && File.ReadAllText(At("to", "folder", "b.txt")) == "second" &&
                Directory.Exists(At("to", "folder", "empty")) && new FileInfo(At("to", "large.bin")).Length == (5 << 20) + 3);
            check("a copy keeps its date and leaves no half file", File.GetLastWriteTimeUtc(At("to", "a.txt")).Year == 2020 && !Directory.EnumerateFiles(At("to"), "*.beradmin-part", SearchOption.AllDirectories).Any());
            check("a link is not followed", !Path.Exists(At("to", "folder", "round")));
            check("progress grows to the end", seen[^1] is { Percent: 100, Files: 3 } && seen.Zip(seen.Skip(1)).All(p => p.First.Bytes <= p.Second.Bytes) && seen.Count > 6);

            check("names that are taken are found first", FileWork.Taken(sources, At("to")).Length == 3 && FileWork.Taken(sources, At("from", "folder")).Length == 0);
            File.WriteAllText(At("to", "a.txt"), "old");
            File.WriteAllText(At("to", "large.bin.beradmin-part"), "mine");
            string[] Halves() => Directory.GetFiles(At("to"), "*.beradmin-part").Select(p => Path.GetFileName(p)).ToArray();
            using (var stop = new CancellationTokenSource())
            {
                var stopped = false;
                try { FileWork.Copy([At("from", "large.bin")], At("to"), new Steps(p => { if (p.Bytes > 0) stop.Cancel(); }), stop.Token); }
                catch (OperationCanceledException) { stopped = true; }
                check("a stopped copy leaves the file that was there", stopped && new FileInfo(At("to", "large.bin")).Length == (5 << 20) + 3 && Halves() is ["large.bin.beradmin-part"]);
            }
            using (var stop = new CancellationTokenSource())
            {
                var fresh = Directory.CreateDirectory(At("fresh")).FullName;
                string[] during = [];
                try { FileWork.Copy([At("from", "large.bin")], fresh, new Steps(p => { if (p.Bytes > 0) { during = Directory.GetFiles(fresh); stop.Cancel(); } }), stop.Token); } catch (OperationCanceledException) { }
                check("a new file has its own name from the start", during.Select(p => Path.GetFileName(p)).SequenceEqual(["large.bin"]));
                check("a stopped new copy leaves nothing", !Directory.EnumerateFileSystemEntries(fresh).Any());
            }
            FileWork.Copy([At("from", "a.txt")], At("to"), null, default);
            check("a file is replaced", File.ReadAllText(At("to", "a.txt")) == "first");
            FileWork.Copy([At("from", "large.bin")], At("to"), null, default);
            check("a file named like a half one is not touched", Halves() is ["large.bin.beradmin-part"] && File.ReadAllText(At("to", "large.bin.beradmin-part")) == "mine");
            File.Delete(At("to", "large.bin.beradmin-part"));

            FileWork.Create(At("to", "New folder"));
            FileWork.Rename(At("to", "New folder"), At("to", "Yeni klasör"));
            FileWork.Rename(At("to", "a.txt"), At("to", "c.txt"));
            check("created and renamed", Directory.Exists(At("to", "Yeni klasör")) && File.Exists(At("to", "c.txt")) && !File.Exists(At("to", "a.txt")));
            foreach (var (name, work) in new (string, Action)[] { ("create", () => FileWork.Create(At("to", "Yeni klasör"))), ("rename", () => FileWork.Rename(At("to", "c.txt"), At("to", "large.bin"))) })
            {
                var refused = false;
                try { work(); } catch (IOException e) when ((e.HResult & 0xffff) == 183) { refused = true; }
                check("nothing is overwritten by " + name, refused && File.ReadAllText(At("to", "c.txt")) == "first");
            }
            File.SetAttributes(At("from", "folder", "b.txt"), FileAttributes.ReadOnly);
            FileWork.Delete(At("from", "folder"), default);
            check("a folder goes with its content, a link's target stays", !Path.Exists(At("from", "folder")) && File.Exists(At("from", "a.txt")));
            FileWork.Delete(At("from", "a.txt"), default);
            check("a file goes", !File.Exists(At("from", "a.txt")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    /// <summary>Unlike Progress, reports at once and in order.</summary>
    private sealed class Steps(Action<CopyProgress> report) : IProgress<CopyProgress>
    {
        public void Report(CopyProgress value) => report(value);
    }
}
