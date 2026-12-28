using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BerAdmin.Core;

/// <summary>Encrypts for the signed-in Windows user. The app uses Windows' own data protection.</summary>
public interface IProtector
{
    byte[] Protect(byte[] data);
    /// <exception cref="CryptographicException">The data belongs to another user or computer, or was changed.</exception>
    byte[] Unprotect(byte[] data);
}

/// <summary>An administrator account under a name of the user's choice. The password is only ever held encrypted.</summary>
/// <param name="Domain">Empty for a local account of the target, and for a user written as name@domain.</param>
public sealed record AdminAccount(string Name, string Domain, string User, byte[] Secret)
{
    public string Display => Domain.Length > 0 ? Domain + @"\" + User : User;

    /// <summary>What Windows is given to sign in on a target. A local account belongs to the target itself.</summary>
    public (string? Domain, string User) SignIn(InventoryEndpoint target) =>
        Domain.Length > 0 ? (Domain, User) : User.Contains('@') ? (null, User)
        : (Target.Parse(target.Fqdn) is { IsIp: false } named ? named.Host.Split('.')[0][..Math.Min(15, named.Host.Split('.')[0].Length)] : target.Fqdn, User);

    /// <summary>Accepts what administrators type into one box: DOMAIN\user, or .\user for a local account.</summary>
    public static (string Domain, string User) Normalize(string domain, string user)
    {
        (domain, user) = (domain.Trim(), user.Trim());
        if (user.Split('\\') is [var before, var after]) (domain, user) = (before.Trim(), after.Trim());
        if (domain == "." || user.Contains('@')) domain = "";
        return (domain, user);
    }
}

/// <summary>The accounts of this Windows user, in one file that is encrypted as a whole.</summary>
public sealed class AccountBook(string path, IProtector protector)
{
    private sealed record Page(int Version, string Last, AdminAccount[] Accounts);
    private readonly List<AdminAccount> accounts = [];

    public IReadOnlyList<AdminAccount> Accounts => accounts;
    /// <summary>The account of the last connection, offered first the next time. Empty for the Windows session.</summary>
    public string Last { get; private set; } = "";
    /// <summary>There is a file that this Windows user cannot open. It is set aside, not overwritten.</summary>
    public bool Unreadable { get; private set; }
    public event Action? Changed;

    public void Load()
    {
        accounts.Clear();
        (Last, Unreadable) = ("", false);
        if (File.Exists(path))
            try
            {
                var page = JsonSerializer.Deserialize<Page>(protector.Unprotect(File.ReadAllBytes(path)), JsonSerializerOptions.Strict);
                if (page is not { Version: 1, Last: not null, Accounts: not null } || page.Accounts.Any(a => a is null || Problem(a.Name, a.User) is not null))
                    throw new JsonException();
                accounts.AddRange(page.Accounts);
                Last = page.Last;
            }
            catch (Exception e) when (e is CryptographicException or JsonException) { Unreadable = true; }
        Changed?.Invoke();
    }

    private static string? Problem(string name, string user) =>
        string.IsNullOrWhiteSpace(name) ? "AccountNeedsName"
        : string.IsNullOrWhiteSpace(user) || user.IndexOfAny(['\\', '/', '"', ':', '|', '<', '>', '*', '?', ';', ',', '=', '+', '[', ']']) >= 0 ? "AccountNeedsUser"
        : null;

    public AdminAccount? Find(string name) => accounts.Find(a => a.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));

    /// <param name="replaced">The account being edited; null for a new one.</param>
    /// <param name="password">Empty keeps the password of the account being edited.</param>
    /// <returns>Null when saved, otherwise the key of the message that says what is missing.</returns>
    public string? Save(AdminAccount? replaced, string name, string domain, string user, string password)
    {
        name = name.Trim();
        (domain, user) = AdminAccount.Normalize(domain, user);
        if (Problem(name, user) is { } problem) return problem;
        if (Find(name) is { } same && same != replaced) return "AccountNameTaken";
        if (password.Length == 0 && replaced is null) return "AccountNeedsPassword";
        var account = new AdminAccount(name, domain, user, password.Length == 0 ? replaced!.Secret : protector.Protect(Encoding.UTF8.GetBytes(password)));
        var at = replaced is null ? -1 : accounts.IndexOf(replaced);
        Write(at < 0 ? [.. accounts, account] : accounts.Select((a, i) => i == at ? account : a).ToArray(),
            replaced is not null && Last == replaced.Name ? name : Last);
        return null;
    }

    public void Remove(AdminAccount account) => Write(accounts.Where(a => a != account).ToArray(), Last == account.Name ? "" : Last);

    public void Remember(string name)
    {
        if (name != Last) Write([.. accounts], name);
    }

    /// <summary>The password, for the moment in which Windows needs it.</summary>
    public string Password(AdminAccount account) => Encoding.UTF8.GetString(protector.Unprotect(account.Secret));

    private void Write(AdminAccount[] next, string last)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (Unreadable) File.Move(path, path + ".unreadable", overwrite: true);
        var fresh = path + ".new";
        File.WriteAllBytes(fresh, protector.Protect(JsonSerializer.SerializeToUtf8Bytes(new Page(1, last, next))));
        File.Move(fresh, path, overwrite: true);
        accounts.Clear();
        accounts.AddRange(next);
        (Last, Unreadable) = (last, false);
        Changed?.Invoke();
    }
}
