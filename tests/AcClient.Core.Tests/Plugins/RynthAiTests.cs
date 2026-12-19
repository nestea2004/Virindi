using System.Runtime.InteropServices;
using AcClient.Core.Messages;
using AcClient.Core.Plugins.Rynth;
using AcClient.Core.Tests.Automation;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Tests.Plugins;

/// <summary>The real RynthAi (with Virindi's patch), when RYNTH_AI names the folder of a 64-bit build.</summary>
[Collection("Rynth")]
public unsafe class RynthAiTests
{
    [Fact]
    public void RynthAi_fights_until_LifeTank_starts()
    {
        if (Environment.GetEnvironmentVariable("RYNTH_AI") is not { Length: > 0 } folder) return;
        string files = Directory.CreateTempSubdirectory("rynthai").FullName;
        foreach (string name in new[] { "RYNTHSUITE_DIR", "RYNTHCORE_DIR", "RYNTHCORE_DATA_DIR" }) Environment.SetEnvironmentVariable(name, Path.Combine(files, name));
        Environment.SetEnvironmentVariable("RYNTHCORE_AC_DIR", files);
        var host = new FakeBotHost();
        host.Sheet.Endurance = host.Sheet.Self = 100;
        for (int i = 0; i < 3; i++) host.Sheet.VitalCurrent[i] = 100;
        var sword = new WorldObject(0x80000020) { Name = "Long Sword", Type = ItemType.MeleeWeapon };
        host.Equip(sword, AcClient.Core.World.Inventory.EquipMask.MeleeWeapon);
        var drudge = new WorldObject(0x80000010)
        {
            Name = "Drudge Prowler", Type = ItemType.Creature, DescriptionFlags = ObjectDescriptionFlags.Attackable,
            Position = new Position(0xA9B40011, new(12, 10, 0), System.Numerics.Quaternion.Identity),
        };
        host.Add(drudge);
        var log = new List<string>();
        bool lifeTank = false;
        using var plugins = new RynthPlugins(new RynthGame(host) { Log = log.Add, Write = (t, _) => log.Add("chat: " + t), LifeTank = () => lifeTank });
        plugins.LoadFolder(folder);
        var ai = Assert.Single(plugins.All, p => p.Name == "RynthAi");
        Assert.Null(ai.Problem);
        plugins.Tick();
        plugins.ChatTyped("/vt opt set enablecombat true");
        plugins.ChatTyped("/ra start");
        void Run(double seconds, Func<bool> until)
        {
            var end = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < end && !until()) {
                plugins.Tick();
                if (host.Sent.LastOrDefault(m => m.StartsWith("CombatMode ")) is { } mode) host.Stance = Enum.Parse<CombatMode>(mode[11..]);
                Thread.Sleep(15);
            }
        }
        Run(12, () => host.Sent.Any(s => s.StartsWith("Attack")));
        File.WriteAllLines(Path.Combine(Path.GetTempPath(), "rynthai-test.log"), log.Concat(host.Sent.Select(s => "sent: " + s)));
        Assert.Contains(host.Sent, s => s.StartsWith("Attack 80000010"));

        lifeTank = true;
        Run(1, () => false);
        host.Sent.Clear();
        int said = log.Count;
        Run(4, () => false);
        File.AppendAllLines(Path.Combine(Path.GetTempPath(), "rynthai-test.log"), log.Skip(said).Concat(host.Sent.Select(s => "LifeTank on, sent: " + s)));
        Assert.DoesNotContain(host.Sent, s => s.StartsWith("Attack") || s.StartsWith("Cast") || s.StartsWith("CombatMode"));
        Assert.False(host.Steering.IsSteering);
        Assert.Contains(log, l => l.Contains("VTank", StringComparison.OrdinalIgnoreCase) && l.StartsWith("chat:"));
    }
}
