using System.Net;
using System.Security.Cryptography;
using System.Text;
using BerAdmin.Core;

internal static class AccountChecks
{
    private static readonly IPAddress Ip = IPAddress.Parse("10.5.2.8");

    internal static void Run(Action<string, bool> check)
    {
        foreach (var (domain, user, expected) in new[] {
            ("CORP", "admin", ("CORP", "admin")), (" CORP ", " admin ", ("CORP", "admin")), ("", @"CORP\admin", ("CORP", "admin")),
            (".", "admin", ("", "admin")), ("", @".\admin", ("", "admin")), ("CORP", "admin@corp.example", ("", "admin@corp.example")) })
            check($"account typed as [{domain}] [{user}]", AdminAccount.Normalize(domain, user) == expected);
        static (string?, string) SignIn(string domain, string user, string target) => new AdminAccount("a", domain, user, []).SignIn(new(target, Ip));
        check("a domain account signs in with its domain", SignIn("CORP", "admin", "pc-07.corp.example") == ("CORP", "admin"));
        check("name@domain needs no domain", SignIn("", "admin@corp.example", "pc-07") == (null, "admin@corp.example"));
        check("a local account belongs to the target", SignIn("", "admin", "pc-07.corp.example") == ("pc-07", "admin") &&
            SignIn("", "admin", "a-very-long-computer-name.corp.example") == ("a-very-long-com", "admin") && SignIn("", "admin", "10.5.2.8") == ("10.5.2.8", "admin"));

        var folder = Path.Combine(Path.GetTempPath(), "BerAdmin-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(folder, "accounts.dat");
        try
        {
            var protector = new Rot(7);
            var book = new AccountBook(file, protector);
            var changes = 0;
            book.Changed += () => changes++;
            book.Load();
            check("no accounts at first", book.Accounts.Count == 0 && !book.Unreadable && !File.Exists(file));
            foreach (var (name, user, password, problem) in new[] { ("", "admin", "p", "AccountNeedsName"), ("Ofis", " ", "p", "AccountNeedsUser"),
                ("Ofis", "a\"b", "p", "AccountNeedsUser"), ("Ofis", "admin", "", "AccountNeedsPassword") })
                check("account refused: " + problem, book.Save(null, name, "CORP", user, password) == problem && book.Accounts.Count == 0);
            check("two accounts", book.Save(null, "İstanbul yönetici", "CORP", "adm.berkay", "Gizli şifre 1") is null &&
                book.Save(null, "Yerel", "", "Administrator", "Second-2") is null && book.Accounts.Count == 2);
            check("one name, one account", book.Save(null, "yerel", "CORP", "x", "p") == "AccountNameTaken");
            check("password comes back", book.Password(book.Find("İstanbul yönetici")!) == "Gizli şifre 1");

            var raw = Encoding.UTF8.GetString(File.ReadAllBytes(file));
            check("nothing of an account is readable in the file", new[] { "Gizli", "Second", "adm.berkay", "CORP", "Administrator", "Yerel" }.All(t => !raw.Contains(t, StringComparison.OrdinalIgnoreCase)));
            var opened = Encoding.UTF8.GetString(protector.Unprotect(File.ReadAllBytes(file)));
            check("a password is encrypted once more inside", opened.Contains("adm.berkay") && !opened.Contains("Second-2"));

            book.Remember("Yerel");
            var again = new AccountBook(file, protector);
            again.Load();
            check("accounts are there the next time", again.Accounts.Select(a => a.Name).SequenceEqual(["İstanbul yönetici", "Yerel"]) && again.Last == "Yerel" &&
                again.Password(again.Accounts[0]) == "Gizli şifre 1");
            var local = again.Find("YEREL")!;
            check("a new name keeps the password and the preselection", again.Save(local, "Yerel yönetici", "", "Administrator", "") is null &&
                again.Last == "Yerel yönetici" && again.Password(again.Find("Yerel yönetici")!) == "Second-2" && again.Accounts.Count == 2);
            check("a new password", again.Save(again.Find("Yerel yönetici"), "Yerel yönetici", "", "Administrator", "Third-3") is null &&
                again.Password(again.Find("Yerel yönetici")!) == "Third-3");
            again.Remove(again.Find("Yerel yönetici")!);
            check("a deleted account is gone from the file", again.Accounts.Count == 1 && again.Last == "" && Reload(file, protector).Accounts.Count == 1);
            check("pages hear of every change", changes == 4);

            var before = File.ReadAllBytes(file);
            var foreign = Reload(file, new Rot(9));
            check("another Windows user opens nothing", foreign.Unreadable && foreign.Accounts.Count == 0);
            check("and does not lose the old file by saving", foreign.Save(null, "Yeni", "CORP", "y", "p") is null && !foreign.Unreadable &&
                File.ReadAllBytes(file + ".unreadable").SequenceEqual(before) && Reload(file, new Rot(9)).Accounts.Count == 1);
            File.WriteAllBytes(file, before[..^3]);
            check("a damaged file is noticed", Reload(file, protector).Unreadable);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
    }

    private static AccountBook Reload(string file, IProtector protector)
    {
        var book = new AccountBook(file, protector);
        book.Load();
        return book;
    }

    /// <summary>Stands in for Windows data protection, which these checks cannot use on every system.</summary>
    private sealed class Rot(byte key) : IProtector
    {
        public byte[] Protect(byte[] data) => [key, .. data.Select(b => (byte)(b ^ 0xA5 ^ key)), (byte)data.Length];
        public byte[] Unprotect(byte[] data) => data.Length < 2 || data[0] != key || data[^1] != (byte)(data.Length - 2)
            ? throw new CryptographicException("fixture") : data[1..^1].Select(b => (byte)(b ^ 0xA5 ^ key)).ToArray();
    }
}
