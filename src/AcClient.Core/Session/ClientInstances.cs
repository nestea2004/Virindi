using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace AcClient.Core.Session;

/// <summary>
/// Dual logging: how many copies of this client are running, and a lock per account so the same
/// account isn't logged in twice from this computer (the server would boot the first). The lock is
/// a named Windows mutex, so it goes when its client exits, even after a crash. Its name is a hash
/// of the account and server: no account name shows in the system's object list. Use from one
/// thread (the game thread): a mutex belongs to the thread that took it.
/// </summary>
public static class ClientInstances
{
    private static Mutex? _held;
    private static string _heldKey = "";

    /// <summary>Other running copies of this program (same process name, not this one).</summary>
    public static int OthersRunning()
    {
        using var me = Process.GetCurrentProcess();
        var all = Process.GetProcessesByName(me.ProcessName);
        int others = all.Count(p => p.Id != me.Id);
        foreach (var p in all) p.Dispose();
        return others;
    }

    /// <summary>The lock's name for an account on a server.</summary>
    public static string KeyFor(string account, string host, int port)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{account.ToLowerInvariant()}@{host.ToLowerInvariant()}:{port}"));
        return @"Local\Virindi.Account." + Convert.ToHexString(hash, 0, 12);
    }

    /// <summary>
    /// Takes the account's lock (letting go of any other this client holds). False when another
    /// running client holds it: that account is logged in there.
    /// </summary>
    public static bool TryTake(string account, string host, int port)
    {
        string key = KeyFor(account, host, port);
        if (_held is not null && _heldKey == key) return true;
        Release();
        var mutex = new Mutex(false, key);
        bool taken;
        try { taken = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { taken = true; } // its client ended without letting go: ours now
        if (!taken) { mutex.Dispose(); return false; }
        _held = mutex;
        _heldKey = key;
        return true;
    }

    /// <summary>Another running client is logged in with this account (looks only; takes nothing).</summary>
    public static bool InUse(string account, string host, int port)
    {
        string key = KeyFor(account, host, port);
        if (_held is not null && _heldKey == key) return false;
        // The name exists only while a client holds it.
        try { if (!Mutex.TryOpenExisting(key, out var other)) return false; other.Dispose(); return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    /// <summary>Lets go of the account's lock (logged out, or back at the login screen).</summary>
    public static void Release()
    {
        if (_held is null) return;
        try { _held.ReleaseMutex(); }
        catch (ApplicationException) { } // taken on another thread: the handle's closing frees it anyway
        _held.Dispose();
        _held = null;
        _heldKey = "";
    }
}
