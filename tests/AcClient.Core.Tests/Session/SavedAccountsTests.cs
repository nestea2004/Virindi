using System.Text;
using AcClient.Core.Session;
using Xunit;

namespace AcClient.Core.Tests.Session;

public class SavedAccountsTests
{
    private static readonly DateTime T0 = new(2026, 1, 1);

    /// <summary>A pretend seal: reverses the bytes, so a test can see nothing is kept in plain.</summary>
    private sealed class Flip : IPasswordSeal
    {
        public byte[] Seal(byte[] plain) => plain.Reverse().Append((byte)7).ToArray();
        public byte[]? Open(byte[] s) => s.Length > 0 && s[^1] == 7 ? s[..^1].Reverse().ToArray() : null;
    }

    [Fact]
    public void A_kept_password_is_sealed_and_comes_back()
    {
        var accounts = new SavedAccounts(new Flip());
        var a = accounts.Remember("tester", "play.example", 9000, "Example", "hunter2", keepPassword: true, T0);
        Assert.True(a.HasPassword);

        string json = accounts.ToJson();
        Assert.DoesNotContain("hunter2", json);
        Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("hunter2")), json);

        var again = SavedAccounts.FromJson(json, new Flip());
        var b = Assert.Single(again.All);
        Assert.Equal("hunter2", again.Password(b));
        Assert.Equal("tester on Example", b.Label);
    }

    [Fact]
    public void Not_ticking_remember_drops_a_kept_password()
    {
        var accounts = new SavedAccounts(new Flip());
        accounts.Remember("tester", "play.example", 9000, "", "hunter2", keepPassword: true, T0);
        var a = accounts.Remember("TESTER", "play.example", 9000, "", "hunter2", keepPassword: false, T0.AddDays(1));
        Assert.Single(accounts.All);
        Assert.False(a.HasPassword);
        Assert.Null(accounts.Password(a));
    }

    [Fact]
    public void Without_a_seal_no_password_is_ever_kept()
    {
        var accounts = new SavedAccounts(null);
        var a = accounts.Remember("tester", "play.example", 9000, "", "hunter2", keepPassword: true, T0);
        Assert.False(accounts.CanKeepPasswords);
        Assert.False(a.HasPassword);
        Assert.DoesNotContain("hunter2", accounts.ToJson());
    }

    [Fact]
    public void Accounts_are_found_by_name_or_name_at_server_newest_first()
    {
        var accounts = new SavedAccounts(new Flip());
        accounts.Remember("main", "one.example", 9000, "One", "a", true, T0);
        accounts.Remember("main", "two.example", 9050, "Two", "b", true, T0.AddDays(1));
        accounts.Remember("mule", "one.example", 9000, "One", "c", false, T0.AddDays(2));
        Assert.Equal(["mule", "main", "main"], accounts.All.Select(a => a.Account));
        Assert.Equal("two.example", accounts.Find("main")!.Host);
        Assert.Equal("one.example", accounts.Find("main@One")!.Host);
        Assert.Equal("two.example", accounts.Find("Main@two.example:9050")!.Host);
        Assert.Null(accounts.Find("nobody"));

        Assert.True(accounts.Forget(accounts.Find("mule")!));
        Assert.Equal(2, accounts.All.Count);
    }

    [Fact]
    public void Each_account_lists_its_servers_in_a_steady_order()
    {
        var accounts = new SavedAccounts(new Flip());
        accounts.Remember("mule", "two.example", 9000, "Two", "", false, T0);
        accounts.Remember("main", "typed.example", 9050, "", "", false, T0.AddDays(3));
        accounts.Remember("Main", "two.example", 9000, "Two", "", false, T0.AddDays(1));
        accounts.Remember("main", "one.example", 9000, "One", "", false, T0.AddDays(2));
        var groups = accounts.ByAccount();
        Assert.Equal(["main", "mule"], groups.Select(g => g.Account));
        Assert.Equal(["One", "Two", "typed.example:9050"], groups[0].Servers.Select(a => a.Server));
    }

    [Fact]
    public void An_accounts_servers_are_its_logins_and_the_favourites()
    {
        var accounts = new SavedAccounts(new Flip());
        accounts.Remember("main", "two.example", 9000, "Two", "", false, T0);
        accounts.Remember("mule", "three.example", 9000, "Three", "", false, T0);
        (string, string, int)[] favourites = [("Two", "TWO.example", 9000), ("One", "one.example", 9000)];
        var rows = accounts.ServersFor("Main", favourites);
        Assert.Equal(["Two", "One"], rows.Select(a => a.Server));
        Assert.Equal([true, false], rows.Select(accounts.IsSaved));

        var picked = new SavedAccount { Account = "main", Host = "far.example", Port = 9000, ServerName = "Far" };
        Assert.Equal(["Two", "Far", "One"], accounts.ServersFor("main", favourites, picked).Select(a => a.Server));
        Assert.Equal(2, accounts.All.Count); // showing them saves nothing
    }

    [Fact]
    public void An_account_this_client_holds_or_nobody_holds_is_not_in_use_elsewhere()
    {
        Assert.False(ClientInstances.InUse("in-use-test", "h", 1));
        using (new Mutex(false, ClientInstances.KeyFor("in-use-test", "h", 1)))
            Assert.True(ClientInstances.InUse("In-Use-Test", "H", 1));
        Assert.False(ClientInstances.InUse("in-use-test", "h", 1));
    }

    [Fact]
    public void A_damaged_file_or_password_is_left_out_quietly()
    {
        Assert.Empty(SavedAccounts.FromJson("not json", new Flip()).All);
        var accounts = SavedAccounts.FromJson("[{\"Account\":\"x\",\"Host\":\"h\",\"Port\":1,\"SealedPassword\":\"%%%\"}]", new Flip());
        Assert.Null(accounts.Password(Assert.Single(accounts.All)));
    }

    [Fact]
    public void Windows_seals_and_opens_a_password()
    {
        if (!OperatingSystem.IsWindows()) return;
        var seal = new WindowsPasswordSeal();
        var plain = Encoding.UTF8.GetBytes("pässword 123");
        var sealedBytes = seal.Seal(plain);
        Assert.NotEqual(plain, sealedBytes);
        Assert.Equal(plain, seal.Open(sealedBytes));
        sealedBytes[^5] ^= 0xFF;
        Assert.Null(seal.Open(sealedBytes));     // tampered with: it won't open
    }
}
