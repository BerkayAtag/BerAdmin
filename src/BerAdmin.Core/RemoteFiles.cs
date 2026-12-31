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

/// <param name="Size">In bytes.</param>
public sealed record CopyItem(string From, string To, long Size);
public sealed record CopyPlan(CopyItem[] Files, string[] Folders);

/// <summary>
/// The files of a computer as one account gets at them. One file at a time can be open for reading and one for writing.
/// </summary>
public interface IFiles : IDisposable
{
    FileEntry[] List(string folder);
    void Create(string path);
    void Rename(string path, string next);
    void Delete(string path, CancellationToken cancellation);

    /// <summary>Everything that belongs to a copy of files and whole folders.</summary>
    CopyPlan Collect(string[] sources, string folder, CancellationToken cancellation);
    void CreateFolders(string[] folders);
    /// <returns>When the file was last changed.</returns>
    DateTime Open(string path, CancellationToken cancellation);
    /// <returns>The next part, empty at the end. It is good until the next call.</returns>
    byte[] Read();
    void Shut();

    /// <summary>
    /// Begins a new file under its own name, the way File Explorer does it: scanners and rules of a company watch for files
    /// that come under an odd name and are renamed. Where a file is there already, the new one takes its place only when it
    /// is complete, so one that was stopped or failed leaves the old file as it is.
    /// </summary>
    void Begin(string path, CancellationToken cancellation);
    void Write(byte[] part);
    void Complete(DateTime changed, CancellationToken cancellation);
    /// <summary>Takes back what <see cref="Begin"/> has begun.</summary>
    void Abandon();
}

/// <summary>Files that this program reaches itself.</summary>
/// <param name="by">Does something as the account; null for the user who runs this program.</param>
public sealed class OwnFiles(Action<Action>? by = null) : IFiles
{
    private readonly byte[] buffer = new byte[1 << 20];
    private FileStream? read, write;
    private string place = "", part = "";

    private void As(Action work) { if (by is null) work(); else by(work); }

    public FileEntry[] List(string folder) { FileEntry[] list = []; As(() => list = FileWork.List(folder)); return list; }
    public void Create(string path) => As(() => FileWork.Create(path));
    public void Rename(string path, string next) => As(() => FileWork.Rename(path, next));
    public void Delete(string path, CancellationToken cancellation) => As(() => FileWork.Delete(path, cancellation));

    public CopyPlan Collect(string[] sources, string folder, CancellationToken cancellation)
    {
        var (files, folders) = (new List<CopyItem>(), new List<string>());
        As(() => { foreach (var source in sources) Collect(source, Path.Combine(folder, Path.GetFileName(source)), files, folders, cancellation); });
        return new([.. files], [.. folders]);
    }

    /// <summary>Links to other folders are left out: following them could go round in circles or leave the folder.</summary>
    private static void Collect(string source, string to, List<CopyItem> files, List<string> folders, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var item = new DirectoryInfo(source);
        if (!item.Exists) { files.Add(new(source, to, new FileInfo(source).Length)); return; }
        folders.Add(to);
        foreach (var child in item.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
            if (child is FileInfo file) files.Add(new(file.FullName, Path.Combine(to, file.Name), file.Length));
            else if ((child.Attributes & FileAttributes.ReparsePoint) == 0) Collect(child.FullName, Path.Combine(to, child.Name), files, folders, cancellation);
    }

    public void CreateFolders(string[] folders) => As(() => { foreach (var folder in folders) Directory.CreateDirectory(folder); });

    public DateTime Open(string path, CancellationToken cancellation)
    {
        Shut();
        var changed = default(DateTime);
        As(() => FileWork.Patiently(() =>
        {
            read = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            changed = File.GetLastWriteTimeUtc(path);
        }, cancellation));
        return changed;
    }

    public byte[] Read()
    {
        var count = read!.Read(buffer);
        return count == buffer.Length ? buffer : buffer[..count];
    }

    public void Shut()
    {
        read?.Dispose();
        read = null;
    }

    public void Begin(string path, CancellationToken cancellation)
    {
        Abandon();
        As(() => FileWork.Patiently(() =>
        {
            // Nobody else has this name, so nothing that is there can be lost.
            var next = File.Exists(path) ? Path.Combine(Path.GetDirectoryName(path)!, Guid.NewGuid().ToString("N") + ".beradmin-part") : path;
            write = new(next, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1);
            (place, part) = (path, next);
        }, cancellation));
    }

    public void Write(byte[] part) => write!.Write(part);

    public void Complete(DateTime changed, CancellationToken cancellation)
    {
        // Through the open file: once it is closed, a scanner may be the next to have it open.
        try { File.SetLastWriteTimeUtc(write!.SafeFileHandle, changed); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* The date is not worth the copy. */ }
        write!.Dispose();
        if (part != place) As(() => FileWork.Patiently(() =>
        {
            if (File.Exists(place)) File.SetAttributes(place, FileAttributes.Normal);
            File.Move(part, place, overwrite: true);
        }, cancellation));
        write = null;
    }

    public void Abandon()
    {
        if (write is null) return;
        write.Dispose();
        write = null;
        try { As(() => FileWork.Patiently(() => File.Delete(part), CancellationToken.None)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* No longer in reach. */ }
    }

    public void Dispose()
    {
        Shut();
        Abandon();
    }
}

/// <summary>What the Files page does, on folders as this program reaches them.</summary>
public static class FileWork
{
    /// <summary>Folders first, each by name.</summary>
    public static FileEntry[] List(string folder) => new DirectoryInfo(folder)
        .EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, ReturnSpecialDirectories = false })
        .Select(Read).OrderBy(e => !e.IsFolder).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private static FileEntry Read(FileSystemInfo item) =>
        new(item.Name, item is FileInfo file ? file.Length : null, item.LastWriteTime, item.CreationTime, item.Attributes);

    /// <summary>The names that are already taken in the folder.</summary>
    public static string[] Taken(IEnumerable<string> sources, string folder) =>
        sources.Select(Path.GetFileName).OfType<string>().Where(name => Path.Exists(Path.Combine(folder, name))).ToArray();

    /// <summary>Copies files and whole folders.</summary>
    /// <param name="here">Opens what is copied, <paramref name="there"/> what it becomes: the two sides can belong to different accounts.</param>
    /// <returns>The number of files.</returns>
    public static int Copy(IReadOnlyList<string> sources, string folder, IProgress<CopyProgress>? progress, CancellationToken cancellation,
        IFiles? here = null, IFiles? there = null)
    {
        using var own = new OwnFiles();
        here ??= own;
        there ??= own;
        var plan = here.Collect([.. sources], folder, cancellation);
        var all = plan.Files.Sum(f => f.Size);
        long bytes = 0;
        there.CreateFolders(plan.Folders);
        for (var i = 0; i < plan.Files.Length; i++)
        {
            var (from, to, _) = plan.Files[i];
            var name = Path.GetFileName(from);
            progress?.Report(new(name, i, plan.Files.Length, bytes, all));
            try
            {
                var changed = here.Open(from, cancellation);
                there.Begin(to, cancellation);
                while (here.Read() is { Length: > 0 } part)
                {
                    cancellation.ThrowIfCancellationRequested();
                    there.Write(part);
                    bytes += part.Length;
                    progress?.Report(new(name, i, plan.Files.Length, bytes, all));
                }
                // Before the new one takes its place: a file can be copied over itself.
                here.Shut();
                there.Complete(changed, cancellation);
            }
            catch
            {
                there.Abandon();
                throw;
            }
            finally { here.Shut(); }
        }
        progress?.Report(new("", plan.Files.Length, plan.Files.Length, all, all));
        return plan.Files.Length;
    }

    /// <summary>
    /// A virus scanner opens a file the moment it appears and keeps others out until it is done. Windows then says that the
    /// file is in use or that access is denied; both pass within seconds.
    /// </summary>
    internal static void Patiently(Action work, CancellationToken cancellation)
    {
        for (var wait = 100; ; wait *= 2)
            try { work(); return; }
            catch (Exception e) when (wait <= 1600 && (e is UnauthorizedAccessException || e is IOException && (e.HResult & 0xffff) is 32 or 33))
            {
                if (cancellation.WaitHandle.WaitOne(wait)) cancellation.ThrowIfCancellationRequested();
            }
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
