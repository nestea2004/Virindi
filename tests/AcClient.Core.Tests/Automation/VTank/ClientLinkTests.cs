using System.IO.Pipes;
using System.Text;
using AcClient.Core.Automation;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.World;

namespace AcClient.Core.Tests.Automation.VTank;

public class ClientLinkTests
{
    private static readonly DateTime Start = new(2026, 1, 1);

    private sealed class FakeLink : IClientLink
    {
        public readonly List<(string, TimeSpan)> Sent = new();
        public readonly Queue<(string, TimeSpan)> Incoming = new();
        public int Send(string command, TimeSpan delay) { Sent.Add((command, delay)); return 2; }
        public bool TryReceive(out string command, out TimeSpan wait)
        {
            bool any = Incoming.TryDequeue(out var next);
            (command, wait) = any ? next : ("", default);
            return any;
        }
        public string? TakeProblem() => null;
    }

    private readonly FakeBotHost _host = new();
    private readonly MetaModule _meta = new();
    private readonly FakeLink _link = new();
    private readonly BotEngine _engine;

    public ClientLinkTests()
    {
        _engine = new BotEngine(_host, [_meta]);
        _meta.Link = _link;
        _host.Add(new WorldObject(0xA) { Name = "Gem", ContainerId = FakeBotHost.Me, Type = ItemType.Misc });
        _engine.Tick(Start);
    }

    [Fact]
    public void Bc_runs_here_and_is_passed_on_with_its_delay()
    {
        _meta.Ub(_engine.Context, "bc 500 /ub usei Gem");
        Assert.Equal("Use A", Assert.Single(_host.Sent));
        Assert.Equal(("/ub usei Gem", TimeSpan.FromMilliseconds(500)), Assert.Single(_link.Sent));
        _meta.Ub(_engine.Context, "bc hello");
        _meta.Ub(_engine.Context, "bc /ub bc /ub usei Gem");
        Assert.Single(_link.Sent);
    }

    [Fact]
    public void A_command_from_another_client_waits_its_turn_and_is_never_passed_on_again()
    {
        _link.Incoming.Enqueue(("/ub usei Gem", TimeSpan.FromSeconds(1)));
        _link.Incoming.Enqueue(("/ub bc /ub usei Gem", TimeSpan.Zero));
        _engine.Tick(Start.AddSeconds(1)); // the macro is stopped: it works all the same
        Assert.Empty(_host.Sent);
        _engine.Tick(Start.AddSeconds(2));
        Assert.Equal("Use A", Assert.Single(_host.Sent));
        _engine.Tick(Start.AddSeconds(3));
        Assert.Single(_host.Sent);
        Assert.Empty(_link.Sent);
    }

    [Fact]
    public void Switched_off_or_not_in_the_game_ignores_other_clients()
    {
        _meta.Settings.TakeBroadcasts = false;
        _link.Incoming.Enqueue(("/ub usei Gem", TimeSpan.Zero));
        _engine.Tick(Start.AddSeconds(1));
        _meta.Settings.TakeBroadcasts = true;
        _host.PlayerGuid = null;
        _link.Incoming.Enqueue(("/ub usei Gem", TimeSpan.Zero));
        _engine.Tick(Start.AddSeconds(2));
        _host.PlayerGuid = FakeBotHost.Me;
        _engine.Tick(Start.AddSeconds(3));
        Assert.Empty(_host.Sent);
    }

    [Fact]
    public void A_give_with_the_macro_stopped_hands_over_everything()
    {
        _host.Add(new WorldObject(0xB) { Name = "Gem", ContainerId = FakeBotHost.Me, Type = ItemType.Misc });
        _host.Add(new WorldObject(0xC) { Name = "Curator", Type = ItemType.Creature, Position = _host.Player!.Position });
        _link.Incoming.Enqueue(("/ub give Gem to Curator", TimeSpan.Zero));
        _engine.Tick(Start.AddSeconds(1));
        _host.Remove(0xA);
        _engine.Tick(Start.AddSeconds(2));
        Assert.Equal(new[] { "Give A x1 to C", "Give B x1 to C" }, _host.Sent);
    }

    // ------------------------------------------------------------------ the pipes themselves

    private static async Task<List<(string, TimeSpan)>> Received(ClientLink link, int count)
    {
        var got = new List<(string, TimeSpan)>();
        for (int i = 0; i < 100 && got.Count < count; i++)
        {
            while (link.TryReceive(out string c, out var w)) got.Add((c, w));
            if (got.Count < count) await Task.Delay(50);
        }
        return got;
    }

    private static async Task<bool> Until(Func<bool> done)
    {
        for (int i = 0; i < 100 && !done(); i++) await Task.Delay(50);
        return done();
    }

    [Fact]
    public async Task Clients_find_each_other_and_a_closed_one_is_gone()
    {
        if (!OperatingSystem.IsWindows()) return;
        string prefix = "virindi-test-" + Guid.NewGuid().ToString("N") + "-"; // never the real clients'
        using var a = new ClientLink(prefix);
        using var b = new ClientLink(prefix);
        using var c = new ClientLink(prefix);
        Assert.True(await Until(() => a.Others().Count == 2));

        Assert.Equal(2, a.Send("/ub usei Gem", TimeSpan.FromMilliseconds(250)));
        var all = (await Received(b, 1)).Concat(await Received(c, 1)).ToList();
        Assert.All(all, r => Assert.Equal("/ub usei Gem", r.Item1));
        Assert.Equal(new[] { 250.0, 500.0 }, all.Select(r => r.Item2.TotalMilliseconds).Order());
        Assert.False(a.TryReceive(out _, out _));

        for (int i = 0; i < 12; i++) a.Send($"/ub test {i}", TimeSpan.Zero);
        Assert.Equal(12, (await Received(b, 12)).Count);

        c.Dispose();
        Assert.True(await Until(() => a.Others().Count == 1));
        Assert.Equal(0, a.Send("said aloud", TimeSpan.Zero));
        Assert.Null(a.TakeProblem());
    }

    [Fact]
    public async Task Rubbish_on_the_pipe_is_dropped_and_listening_goes_on()
    {
        if (!OperatingSystem.IsWindows()) return;
        string prefix = "virindi-test-" + Guid.NewGuid().ToString("N") + "-";
        using var a = new ClientLink(prefix);
        using var b = new ClientLink(prefix);
        Assert.True(await Until(() => b.Others().Count == 1));
        foreach (string text in new[] { "", "hello", "virindi-link 1\n0\nsaid aloud\n", "virindi-link 1\n-5\n/ub x\n", "virindi-link 1\n0\n/ub x\n/ub y\n", new string('x', 20000) })
        {
            try
            {
                await using var pipe = new NamedPipeClientStream(".", a.PipeName, PipeDirection.Out, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.ConnectAsync(3000);
                await pipe.WriteAsync(Encoding.UTF8.GetBytes(text));
            }
            catch (IOException) { } // hung up on for saying too much
        }
        b.Send("/ub usei Gem", TimeSpan.Zero);
        Assert.Equal("/ub usei Gem", Assert.Single(await Received(a, 1)).Item1);
    }
}
