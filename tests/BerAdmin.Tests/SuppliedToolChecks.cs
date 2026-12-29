using System.IO.Compression;
using BerAdmin.Core;

/// <summary>PsExec as people really bring it: renamed by the browser, unpacked into a folder, or still in the ZIP.</summary>
internal static class SuppliedToolChecks
{
    public static void Run(Action<string, bool> check)
    {
        var root = Directory.CreateTempSubdirectory("beradmin-tool").FullName;
        try
        {
            string Put(string name)
            {
                var path = Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, name);
                return path;
            }
            string[] Found() => [.. SuppliedTool.Candidates(root).Select(p => Path.GetRelativePath(root, p).Replace(Path.DirectorySeparatorChar, '/'))];

            check("a missing folder holds no tool", !SuppliedTool.Candidates(Path.Combine(root, "none")).Any());
            foreach (var other in new[] { "accounts.dat", "incoming-1.exe", "BerAdmin-portable-x64.zip", "notes.txt", "a/b/c/PsExec64.exe" }) Put(other);
            check("other files are no tool", Found().Length == 0);
            foreach (var way in new[] { "PsExec64.exe", "PsExec.exe", "PsExec64 (1).exe", "psexec64.EXE", "PSTools/PsExec64.exe", "PSTools.zip", "PSTools (2).zip", "SysinternalsSuite.zip" })
            {
                var path = Put(way);
                check("found as " + way, Found().SequenceEqual([way]));
                File.Delete(path);
            }
            foreach (var name in new[] { "PSTools.zip", "PSTools/PsExec64.exe", "PsExec.exe", "PsExec64 (1).exe", "PsExec64.exe" }) Put(name);
            check("the plain 64 bit program comes first and the archive last",
                Found().SequenceEqual(["PsExec64.exe", "PsExec64 (1).exe", "PSTools/PsExec64.exe", "PsExec.exe", "PSTools.zip"]));

            string Zip(string name, params string[] entries)
            {
                var path = Path.Combine(root, name);
                using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
                foreach (var entry in entries)
                    using (var writer = new StreamWriter(zip.CreateEntry(entry).Open())) writer.Write(entry);
                return path;
            }
            string? Taken(string archive)
            {
                var place = Path.Combine(root, "taken.exe");
                File.Delete(place);
                using var stream = File.OpenRead(archive);
                var any = SuppliedTool.Extract(stream, place);
                if (any != File.Exists(place)) throw new InvalidOperationException("Extract does not say what it did.");
                return any ? File.ReadAllText(place) : null;
            }
            check("the 64 bit program is taken from the archive", Taken(Zip("1.zip", "Eula.txt", "PsExec.exe", "PsExec64.exe")) == "PsExec64.exe");
            check("it is found in a folder of the archive", Taken(Zip("2.zip", "PSTools/psexec64.exe")) == "PSTools/psexec64.exe");
            check("the 32 bit program will do", Taken(Zip("3.zip", "PsExec.exe")) == "PsExec.exe");
            check("an archive without it gives nothing", Taken(Zip("4.zip", "Eula.txt", "PsKill64.exe")) is null);
        }
        finally { Directory.Delete(root, recursive: true); }

        foreach (var version in new[] { "1.98", "2.0", "2.11" }) check("too old: " + version, SuppliedTool.TooOld(version));
        // Sysinternals counts 2.11, 2.2, 2.21. What cannot be read as such a number is left to the signature.
        foreach (var version in new[] { "2.2", "2.21", "2.43", "2.44", "3.0", "10.1", "2.50.0.0", "", null }) check($"new enough: [{version}]", !SuppliedTool.TooOld(version));
    }
}
