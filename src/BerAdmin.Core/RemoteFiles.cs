namespace BerAdmin.Core;

/// <param name="Size">Null for a folder.</param>
public sealed record FileEntry(string Name, long? Size, DateTime Modified, DateTime Created, FileAttributes Attributes)
{
    public bool IsFolder => Size is null;
    /// <summary>What Windows itself keeps out of sight: the paging file, the recycle bin, links to old folder names.</summary>
    public bool IsProtected => (Attributes & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System);
}

/// <param name="Name">The file that is being copied.</param>
public sealed record CopyProgress(string Name, int Files, int AllFiles, long Bytes, long AllBytes)
{
    public double Percent => AllBytes > 0 ? 100d * Bytes / AllBytes : AllFiles > 0 ? 100d * Files / AllFiles : 0;
}

/// <summary>A place on the drives of a computer, written the way it reads there: C:\Windows\Temp.</summary>
public static class RemotePath
{
    private static readonly char[] Forbidden = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];
    private static readonly string[] Windows = ["Windows", "Program Files", "Program Files (x86)", "ProgramData", "Users", "Boot", "EFI", "Recovery", "System Volume Information", "$Recycle.Bin"];

    /// <summary>Accepts C:\Folder, C$\Folder and \\computer\C$\Folder; the computer is always the connected one.</summary>
    /// <returns>Null when the text names no place on a drive.</returns>
    public static string? Parse(string typed)
    {
        var text = typed.Trim().Trim('"').Replace('/', '\\');
        if (text.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var host = text.IndexOf('\\', 2);
            if (host < 0) return null;
            text = text[(host + 1)..];
        }
        if (text.Length < 2 || !char.IsAsciiLetter(text[0]) || text[1] is not (':' or '$') || text.Length > 2 && text[2] != '\\') return null;
        var parts = text[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return parts.All(IsName) ? char.ToUpperInvariant(text[0]) + @":\" + string.Join('\\', parts) : null;
    }

    /// <summary>One name, without a way out of its folder.</summary>
    public static bool IsName(string name) => name.Length is > 0 and <= 255 && name.Trim().Length > 0 && !name.EndsWith('.') && !name.EndsWith(' ') &&
        name.IndexOfAny(Forbidden) < 0 && !name.Any(char.IsControl);

    public static bool IsRoot(string path) => path.Length == 3;
    public static string Join(string folder, string name) => folder.TrimEnd('\\') + '\\' + name;

    /// <summary>The folder above; a drive has none.</summary>
    public static string? Parent(string path) => IsRoot(path) ? null : path.LastIndexOf('\\') is var at && at <= 2 ? path[..3] : path[..at];

    /// <summary>The administrative share behind the place.</summary>
    public static string Share(string computer, string path) => $@"\\{computer}\{path[0]}$\{path[3..]}";

    /// <summary>Windows does not start without these, so they are neither deleted nor renamed from here.</summary>
    public static bool BelongsToWindows(string path) => IsRoot(path) || Parent(path) is { } folder && IsRoot(folder) &&
        Windows.Contains(path[3..], StringComparer.OrdinalIgnoreCase) || path.Equals(@"C:\Windows\System32", StringComparison.OrdinalIgnoreCase);
}

/// <summary>What the Files page does, on folders as this program reaches them.</summary>
public static class FileWork
{
    /// <summary>The name of a file while it is copied over another one: nobody else has it, so nothing that is there can be lost.</summary>
    private static string Unfinished(string path) => Path.Combine(Path.GetDirectoryName(path)!, Guid.NewGuid().ToString("N") + ".beradmin-part");

    /// <summary>Folders first, each by name.</summary>
    public static FileEntry[] List(string folder) => new DirectoryInfo(folder)
        .EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, ReturnSpecialDirectories = false })
        .Select(Read).OrderBy(e => !e.IsFolder).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private static FileEntry Read(FileSystemInfo item) =>
        new(item.Name, item is FileInfo file ? file.Length : null, item.LastWriteTime, item.CreationTime, item.Attributes);

    /// <summary>The names that are already taken in the folder.</summary>
    public static string[] Taken(IEnumerable<string> sources, string folder) =>
        sources.Select(Path.GetFileName).OfType<string>().Where(name => Path.Exists(Path.Combine(folder, name))).ToArray();

    /// <summary>
    /// Copies files and whole folders. A new file is written under its own name, the way File Explorer does it: scanners and
    /// rules of a company watch for files that come under an odd name and are renamed. Where a file is replaced, the copy
    /// takes its place only when it is complete, so one that was stopped or failed leaves the old file as it is.
    /// </summary>
    /// <param name="here">Opens what is copied, <paramref name="there"/> what it becomes: the two sides can belong to different accounts.</param>
    /// <returns>The number of files.</returns>
    public static int Copy(IReadOnlyList<string> sources, string folder, IProgress<CopyProgress>? progress, CancellationToken cancellation,
        Action<Action>? here = null, Action<Action>? there = null)
    {
        here ??= work => work();
        there ??= work => work();
        var files = new List<(string From, string To, long Size)>();
        var folders = new List<string>();
        here(() => { foreach (var source in sources) Collect(source, Path.Combine(folder, Path.GetFileName(source)), files, folders, cancellation); });
        var all = files.Sum(f => f.Size);
        long bytes = 0;
        there(() => { foreach (var next in folders) Directory.CreateDirectory(next); });
        var buffer = new byte[1 << 20];
        for (var i = 0; i < files.Count; i++)
        {
            var (from, to, _) = files[i];
            var name = Path.GetFileName(from);
            progress?.Report(new(name, i, files.Count, bytes, all));
            var part = to;
            FileStream? read = null, write = null;
            try
            {
                var changed = default(DateTime);
                here(() => Patiently(() => { read = new(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1); changed = File.GetLastWriteTimeUtc(from); }, cancellation));
                there(() => Patiently(() =>
                {
                    part = File.Exists(to) ? Unfinished(to) : to;
                    write = new(part, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1);
                }, cancellation));
                for (int count; (count = read!.Read(buffer)) > 0;)
                {
                    cancellation.ThrowIfCancellationRequested();
                    write!.Write(buffer, 0, count);
                    bytes += count;
                    progress?.Report(new(name, i, files.Count, bytes, all));
                }
                // Through the open file: once it is closed, a scanner may be the next to have it open.
                try { File.SetLastWriteTimeUtc(write!.SafeFileHandle, changed); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* The date is not worth the copy. */ }
                write!.Dispose();
                if (part != to) there(() => Patiently(() =>
                {
                    if (File.Exists(to)) File.SetAttributes(to, FileAttributes.Normal);
                    File.Move(part, to, overwrite: true);
                }, cancellation));
            }
            catch
            {
                write?.Dispose();
                if (write is not null) try { there(() => Patiently(() => File.Delete(part), CancellationToken.None)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* No longer in reach. */ }
                throw;
            }
            finally { read?.Dispose(); }
        }
        progress?.Report(new("", files.Count, files.Count, all, all));
        return files.Count;
    }

    /// <summary>
    /// A virus scanner opens a file the moment it appears and keeps others out until it is done. Windows then says that the
    /// file is in use or that access is denied; both pass within seconds.
    /// </summary>
    private static void Patiently(Action work, CancellationToken cancellation)
    {
        for (var wait = 100; ; wait *= 2)
            try { work(); return; }
            catch (Exception e) when (wait <= 1600 && (e is UnauthorizedAccessException || e is IOException && (e.HResult & 0xffff) is 32 or 33))
            {
                if (cancellation.WaitHandle.WaitOne(wait)) cancellation.ThrowIfCancellationRequested();
            }
    }

    /// <summary>Links to other folders are left out: following them could go round in circles or leave the folder.</summary>
    private static void Collect(string source, string to, List<(string, string, long)> files, List<string> folders, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var item = new DirectoryInfo(source);
        if (!item.Exists) { files.Add((source, to, new FileInfo(source).Length)); return; }
        folders.Add(to);
        foreach (var child in item.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
            if (child is FileInfo file) files.Add((file.FullName, Path.Combine(to, file.Name), file.Length));
            else if ((child.Attributes & FileAttributes.ReparsePoint) == 0) Collect(child.FullName, Path.Combine(to, child.Name), files, folders, cancellation);
    }

    public static void Create(string path)
    {
        if (Path.Exists(path)) throw new IOException("It exists already.", unchecked((int)0x800700B7));
        Directory.CreateDirectory(path);
    }

    public static void Rename(string path, string next)
    {
        // A change of capital letters only is the same name to Windows.
        if (Path.Exists(next) && !path.Equals(next, StringComparison.OrdinalIgnoreCase)) throw new IOException("It exists already.", unchecked((int)0x800700B7));
        Patiently(() =>
        {
            if (Directory.Exists(path)) Directory.Move(path, next);
            else File.Move(path, next);
        }, CancellationToken.None);
    }

    /// <summary>For good: a network share has no recycle bin. A link goes, what it leads to stays.</summary>
    public static void Delete(string path, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var item = new DirectoryInfo(path);
        if (!item.Exists)
        {
            var file = new FileInfo(path);
            if ((file.Attributes & FileAttributes.ReadOnly) != 0) file.Attributes &= ~FileAttributes.ReadOnly;
            file.Delete();
            return;
        }
        if ((item.Attributes & FileAttributes.ReparsePoint) == 0)
            foreach (var child in item.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }).ToArray())
                Delete(child.FullName, cancellation);
        if ((item.Attributes & FileAttributes.ReadOnly) != 0) item.Attributes &= ~FileAttributes.ReadOnly;
        item.Delete();
    }
}
