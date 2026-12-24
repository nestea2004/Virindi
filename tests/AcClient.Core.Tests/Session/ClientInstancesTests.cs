using AcClient.Core.Session;
using Xunit;

namespace AcClient.Core.Tests.Session;

public class ClientInstancesTests
{
    /// <summary>Whether another client (another thread stands in for it) could take the account's lock now.</summary>
    private static bool OtherCanTake(string account, string host, int port)
    {
        bool got = false;
        var t = new Thread(() =>
        {
            using var m = new Mutex(false, ClientInstances.KeyFor(account, host, port));
            try { got = m.WaitOne(0); } catch (AbandonedMutexException) { got = true; }
            if (got) m.ReleaseMutex();
        });
        t.Start();
        t.Join();
        return got;
    }

    [Fact]
    public void The_same_account_on_the_same_server_is_locked_while_logged_in()
    {
        if (!OperatingSystem.IsWindows()) return;
        string account = "locktest" + Guid.NewGuid().ToString("N")[..8];
        var t = new Thread(() =>
        {
            Assert.True(ClientInstances.TryTake(account, "Play.Example", 9000));
            Assert.True(ClientInstances.TryTake(account, "play.example", 9000));     // this client again: fine
            Assert.False(OtherCanTake(account.ToUpperInvariant(), "play.example", 9000));
            Assert.True(OtherCanTake(account, "play.example", 9050));               // another server: fine
            Assert.True(OtherCanTake(account + "x", "play.example", 9000));         // another account: fine
            ClientInstances.Release();
            Assert.True(OtherCanTake(account, "play.example", 9000));               // logged out: free
        });
        t.Start();
        t.Join();
    }

    [Fact]
    public void The_lock_name_hides_the_account()
    {
        string key = ClientInstances.KeyFor("secretname", "host", 9000);
        Assert.DoesNotContain("secretname", key, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(@"Local\Virindi.Account.", key);
        Assert.Equal(key, ClientInstances.KeyFor("SecretName", "HOST", 9000));
        Assert.True(ClientInstances.OthersRunning() >= 0);
    }
}
