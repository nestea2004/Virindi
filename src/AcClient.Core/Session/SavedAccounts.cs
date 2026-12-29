using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

namespace AcClient.Core.Session;

/// <summary>One saved login: the account on a server, and its password when the player chose to keep it (sealed, never plain).</summary>
public sealed class SavedAccount
{
    public string Account { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 9000;
    /// <summary>The server list's name for the address, for showing ("" for a typed address).</summary>
    public string ServerName { get; set; } = "";
    /// <summary>The password as <see cref="IPasswordSeal.Seal"/> made it, base 64; "" when not kept.</summary>
    public string SealedPassword { get; set; } = "";
    public DateTime LastUsed { get; set; }

    public bool HasPassword => SealedPassword.Length > 0;
    /// <summary>The server's name, or its address when it has none.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Server => ServerName.Length > 0 ? ServerName : $"{Host}:{Port}";
    /// <summary>"name on Server" (or the address).</summary>
    public string Label => $"{Account} on {Server}";
    public bool Is(string account, string host, int port) =>
        Account.Equals(account, StringComparison.OrdinalIgnoreCase) && Host.Equals(host, StringComparison.OrdinalIgnoreCase) && Port == port;
}

/// <summary>Seals passwords so only this Windows user on this computer can open them again.</summary>
public interface IPasswordSeal
{
    byte[] Seal(byte[] plain);
    /// <summary>The plain bytes, or null when they can't be opened (another user or computer, a damaged file).</summary>
    byte[]? Open(byte[] sealedBytes);
}

/// <summary>
/// Windows' own data protection (DPAPI, CryptProtectData for the current user): the key comes from
/// the Windows sign-in, so the file is no use on another computer or to another user.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPasswordSeal : IPasswordSeal
{
    // Ties the sealed bytes to Virindi: another program that uses DPAPI can't open them by accident.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Virindi saved account password v1");
    private const int UiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Blob input, string? description, ref Blob entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, ref Blob entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);

    public byte[] Seal(byte[] plain) => Run(plain, protect: true) ?? throw new InvalidOperationException("Windows couldn't protect the password.");

    public byte[]? Open(byte[] sealedBytes) => Run(sealedBytes, protect: false);

    private static byte[]? Run(byte[] data, bool protect)
    {
        var input = Pin(data, out var inHandle);
        var entropy = Pin(Entropy, out var entHandle);
        try
        {
            bool ok = protect
                ? CryptProtectData(ref input, "Virindi", ref entropy, IntPtr.Zero, IntPtr.Zero, UiForbidden, out var output)
                : CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
            if (!ok) return null;
            try
            {
                var bytes = new byte[output.Size];
                Marshal.Copy(output.Data, bytes, 0, output.Size);
                return bytes;
            }
            finally { LocalFree(output.Data); }
        }
        finally { inHandle.Free(); entHandle.Free(); }
    }

    private static Blob Pin(byte[] data, out GCHandle handle)
    {
        handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        return new Blob { Size = data.Length, Data = handle.AddrOfPinnedObject() };
    }
}

/// <summary>
/// The saved logins, newest first, as JSON text the UI keeps in its own file. Passwords are kept
/// only when asked, and only sealed (<see cref="IPasswordSeal"/>); nothing here ever writes one in plain.
/// </summary>
public sealed class SavedAccounts
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly IPasswordSeal? _seal;
    private readonly List<SavedAccount> _list = new();

    /// <param name="seal">How passwords are sealed; null where there is none (passwords are then never kept).</param>
    public SavedAccounts(IPasswordSeal? seal) => _seal = seal;

    /// <summary>Passwords can be kept here (Windows).</summary>
    public bool CanKeepPasswords => _seal is not null;

    public IReadOnlyList<SavedAccount> All => _list.OrderByDescending(a => a.LastUsed).ToList();

    /// <summary>
    /// The servers each account name is saved for. Both in alphabetical order, so that everything
    /// keeps its place from one login to the next.
    /// </summary>
    public IReadOnlyList<(string Account, IReadOnlyList<SavedAccount> Servers)> ByAccount() =>
        _list.GroupBy(a => a.Account, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.OrderByDescending(a => a.LastUsed).First().Account,
                (IReadOnlyList<SavedAccount>)g.OrderBy(a => a.Server, StringComparer.OrdinalIgnoreCase).ToList()))
            .OrderBy(g => g.Item1, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Where <paramref name="account"/> can log in: the servers it is saved for, then the other
    /// favourites, each in alphabetical order. For a favourite it isn't saved for, the entry is a new one that isn't in the
    /// list (<see cref="IsSaved"/>) until a login there works.
    /// </summary>
    /// <param name="also">Another server to show, picked from the full list ("" name for a typed address).</param>
    public IReadOnlyList<SavedAccount> ServersFor(string account, IEnumerable<(string Name, string Host, int Port)> favourites, SavedAccount? also = null)
    {
        var rows = _list.Where(a => a.Account.Equals(account, StringComparison.OrdinalIgnoreCase)).ToList();
        if (also is not null) favourites = favourites.Append((also.ServerName, also.Host, also.Port));
        foreach (var (name, host, port) in favourites)
            if (!rows.Any(r => r.Is(account, host, port)))
                rows.Add(new SavedAccount { Account = account, Host = host, Port = port, ServerName = name });
        return rows.OrderBy(a => !IsSaved(a)).ThenBy(a => a.Server, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public bool IsSaved(SavedAccount entry) => _list.Contains(entry);

    public SavedAccount? Find(string account, string host, int port) => _list.FirstOrDefault(a => a.Is(account, host, port));

    /// <summary>The saved account for "name" or "name@server" (server name or address), newest first.</summary>
    public SavedAccount? Find(string spec)
    {
        int at = spec.LastIndexOf('@');
        string name = at < 0 ? spec : spec[..at];
        string server = at < 0 ? "" : spec[(at + 1)..];
        return All.FirstOrDefault(a => a.Account.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)
            && (server.Length == 0 || a.ServerName.Equals(server.Trim(), StringComparison.OrdinalIgnoreCase)
                || a.Host.Equals(server.Trim(), StringComparison.OrdinalIgnoreCase) || $"{a.Host}:{a.Port}".Equals(server.Trim(), StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Records a login that worked. <paramref name="password"/> is kept (sealed) when
    /// <paramref name="keepPassword"/>; otherwise any kept password for it is dropped.
    /// </summary>
    public SavedAccount Remember(string account, string host, int port, string serverName, string password, bool keepPassword, DateTime now)
    {
        var entry = Find(account, host, port);
        if (entry is null) { entry = new SavedAccount { Account = account, Host = host, Port = port }; _list.Add(entry); }
        entry.ServerName = serverName;
        entry.LastUsed = now;
        entry.SealedPassword = keepPassword && _seal is not null && password.Length > 0
            ? Convert.ToBase64String(_seal.Seal(Encoding.UTF8.GetBytes(password))) : "";
        return entry;
    }

    /// <summary>The kept password, or null when none was kept or it can't be opened here.</summary>
    public string? Password(SavedAccount entry)
    {
        if (!entry.HasPassword || _seal is null) return null;
        try { return _seal.Open(Convert.FromBase64String(entry.SealedPassword)) is { } plain ? Encoding.UTF8.GetString(plain) : null; }
        catch (FormatException) { return null; }
    }

    public void ForgetPassword(SavedAccount entry) => entry.SealedPassword = "";

    public bool Forget(SavedAccount entry) => _list.Remove(entry);

    public string ToJson() => JsonSerializer.Serialize(_list, Json);

    public static SavedAccounts FromJson(string? json, IPasswordSeal? seal)
    {
        var accounts = new SavedAccounts(seal);
        if (string.IsNullOrWhiteSpace(json)) return accounts;
        try
        {
            if (JsonSerializer.Deserialize<List<SavedAccount>>(json) is { } list)
                accounts._list.AddRange(list.Where(a => a.Account.Length > 0 && a.Host.Length > 0));
        }
        catch (JsonException) { }
        return accounts;
    }
}
