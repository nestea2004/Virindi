using System.Numerics;
using AcClient.Core.Plugins.Rynth;
using AcClient.Core.Tests.Automation;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using RynthCore.Engine;

namespace AcClient.Core.Tests.Plugins;

/// <summary>RynthCore's bar and panels, run with no window: their frames are built and their files stay where they are told.</summary>
[Collection("Rynth")]
public class RynthUiTests
{
    // One set of panels per process, so the tests here share it.
    private static readonly string Files = Path.Combine(Path.GetTempPath(), "virindi-rynthui-" + Guid.NewGuid().ToString("N"));

    private sealed unsafe class Windows : IRynthWindows
    {
        public int Submit(string plugin, byte* data, int length) => RynthUi.Submit(plugin, data, length);
        public int Events(string plugin, byte* buffer, int capacity, int* remaining) => RynthUi.Events(plugin, buffer, capacity, remaining);
        public int Info(void* info) => RynthUi.Info(info);
    }

    /// <summary>The real RynthInventory, when RYNTH_INVENTORY names its 64-bit build: it scans, saves in the folder given and draws its window.</summary>
    [Fact]
    public void RynthInventory_keeps_the_items_and_shows_its_window()
    {
        if (Environment.GetEnvironmentVariable("RYNTH_INVENTORY") is not { Length: > 0 } folder) return;
        string data = Environment.GetEnvironmentVariable("RYNTH_INVENTORY_FILES") is { Length: > 0 } kept ? kept : Path.Combine(Files, "plugins");
        Environment.SetEnvironmentVariable("RYNTHCORE_DATA_DIR", data);
        Exception? failed = null;
        RynthUi.Failed = e => failed = e;
        RynthUi.Start(Files, 1f);
        Assert.True(SpinWait.SpinUntil(() => RynthUi.Frame(new Vector2(1280, 720), 0.016f), 30_000), "no fonts");
        var asked = new HashSet<(UiIcon, uint)>();
        RynthUi.Icon = (kind, id) => { asked.Add((kind, id)); return 2; };

        var host = new FakeBotHost();
        WorldObject Give(uint id, string name, ItemType type, uint icon, int value, int burden)
        {
            var o = new WorldObject(id) { Name = name, Type = type, ContainerId = FakeBotHost.Me };
            o.Details.IconId = icon; o.Details.Value = value; o.Details.Burden = burden;
            return host.AddToContainer(FakeBotHost.Me, o);
        }
        host.Open(FakeBotHost.Me);
        Give(0x80000010, "Iron Sword", ItemType.MeleeWeapon, 0x060010AE, 250, 400);
        Give(0x80000011, "Healing Kit", ItemType.Misc, 0x060032F3, 100, 50);
        var lines = new List<string>();
        var log = new List<string>();
        var game = new RynthGame(host) { Write = (t, _) => lines.Add(t), Log = log.Add, Windows = new Windows(), Account = () => "tester" };
        using (var plugins = new RynthPlugins(game))
        {
            plugins.LoadFolder(folder);
            Assert.Null(Assert.Single(plugins.All).Problem);
            RynthUi.Character = "Tester";
            bool Run(Func<bool> until) => SpinWait.SpinUntil(() => { plugins.Tick(); RynthUi.Frame(new Vector2(1280, 720), 0.016f); Thread.Sleep(5); return until(); }, 30_000);
            string inventory = Path.Combine(data, "inventory");
            Assert.True(Run(() => Directory.Exists(inventory) && Directory.GetFiles(inventory, "*.json", SearchOption.AllDirectories).Any(f => File.ReadAllText(f).Contains("Healing Kit"))),
                string.Join("\n", log));
            Assert.True(plugins.ChatTyped("/ginv"));
            Assert.True(Run(() => RynthUi.IsOpen("script:RynthInventory/Main")), string.Join("\n", log.Concat(lines)));
            Assert.True(Run(() => asked.Any(a => a.Item2 == 0x060010AE || a.Item2 == 0x80000010)), "no icon asked for");
        }
        RynthUi.PluginsGone();
        Assert.False(RynthUi.IsOpen("script:RynthInventory/Main"));
        Assert.Null(failed);
    }

    [Fact]
    public unsafe void The_bar_and_panels_build_frames_and_keep_their_files_in_the_given_folder()
    {
        string folder = Files;
        Exception? failed = null;
        RynthUi.Failed = e => failed = e;
        RynthUi.Plugins = () => [new UiPlugin("RynthChat 1", "OK", false)];
        RynthUi.Start(folder, 1f);
        Assert.True(SpinWait.SpinUntil(() => RynthUi.Frame(new Vector2(1280, 720), 0.016f), 30_000), "no fonts");
        var (pixels, w, h) = RynthUi.FontPicture();
        Assert.Equal(w * h * 4, pixels.Length);

        foreach (string panel in new[] { "Chat", "Status", "Log", "ChatFilters", "Damage", "Monster Detail", "Items" })
        {
            RynthUi.Toggle(panel);
            RynthUi.Frame(new Vector2(1280, 720), 0.016f);
            RynthUi.Step();
            Assert.True(RynthUi.IsOpen(panel), panel);
        }
        // "/rc settings": a tab by name, words to look for, and the window on its own.
        Assert.Null(RynthUi.Settings("recharge"));
        Assert.True(RynthUi.IsOpen("Settings"));
        Assert.Matches(@"^\d+ settings match ""mana""\.$", RynthUi.Settings("mana"));
        Assert.StartsWith("No setting matches", RynthUi.Settings("xyzzy"));
        for (int i = 0; i < 3; i++) Assert.True(RynthUi.Frame(new Vector2(1280, 720), 0.016f));
        Assert.Null(RynthUi.Settings(""));
        Assert.False(RynthUi.IsOpen("Settings"));
        RynthUi.Rescale(1.5f);
        for (int i = 0; i < 5; i++) Assert.True(RynthUi.Frame(new Vector2(1280, 720), 0.016f));

        int batches = 0;
        RynthUi.Draw((clip, corners, count, indices, indexCount, _) =>
        {
            batches++;
            for (int i = 0; i < indexCount; i++) Assert.True(indices[i] < count);
        });
        Assert.True(batches > 4);
        Assert.Null(failed);

        // Typing a chat line: the keys are the panel's until Enter or Escape.
        RynthUi.BeginChat();
        Assert.True(RynthUi.Typing);
        RynthUi.ChatCharacter('a');
        RynthUi.ChatKey(UiChatKey.Escape, false, false);
        Assert.False(RynthUi.Typing);

        string state = Path.Combine(folder, "RynthCore", "panel_state.txt");
        Assert.True(SpinWait.SpinUntil(() => File.Exists(state), 10_000), "the panels' places weren't saved in the folder given");
    }
}
