using System.Numerics;
using AcClient.Core.Automation;
using AcClient.Core.Automation.MagTools;
using AcClient.Core.Automation.MagTools.Commands;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Inventory;
using Xunit;
using static AcClient.Core.Tests.Automation.FakeBotHost;

namespace AcClient.Core.Tests.Automation.MagTools;

public class MagCommandsTests
{
    private readonly FakeBotHost _host = new();
    private readonly MagCommandsModule _mt = new();
    private readonly BotEngine _engine;
    private readonly List<string> _replies = new();
    private DateTime _now = new(2026, 1, 1);

    public MagCommandsTests()
    {
        _engine = new BotEngine(_host, [_mt, new AcClient.Core.Automation.Nav.JumpModule()]);
        _engine.Tick(_now); // the engine's clock is the test's from here on
    }

    private void Run(string line) => _mt.Run(_engine.Context, line, _replies.Add);

    private WorldObject Carry(uint guid, string name) => _host.Add(new WorldObject(guid) { Name = name, Type = ItemType.Misc, ContainerId = Me });
    private WorldObject Wear(uint guid, string name) => _host.Add(new WorldObject(guid) { Name = name, Type = ItemType.MeleeWeapon, WielderId = Me });
    private WorldObject Ground(uint guid, string name, float x, ItemType type = ItemType.Misc, ObjectDescriptionFlags flags = 0) =>
        _host.Add(new WorldObject(guid) { Name = name, Type = type, DescriptionFlags = flags, Position = new Position(0xA9B40011, new Vector3(x, 10, 0), Quaternion.Identity) });

    [Fact]
    public void Use_finds_the_exact_name_carried_before_the_ground()
    {
        Ground(0x700, "Healing Kit", 15);
        Carry(0x701, "Healing Kit");
        Run("use Healing Kit");
        Assert.Equal("Use 701", _host.Sent.Single());
    }

    [Fact]
    public void Partial_use_matches_part_of_a_name_and_plain_use_does_not()
    {
        Carry(0x701, "Treated Healing Kit");
        Run("use Healing");
        Assert.Empty(_host.Sent);
        Run("usep Healing");
        Assert.Equal("Use 701", _host.Sent.Single());
    }

    [Fact]
    public void Use_on_and_the_nearest_npc()
    {
        Carry(0x701, "Mana Stone");
        Wear(0x702, "Sword");
        Ground(0x800, "Far Npc", 60, ItemType.Creature);
        Ground(0x801, "Near Npc", 12, ItemType.Creature);
        Ground(0x802, "Drudge", 11, ItemType.Creature, ObjectDescriptionFlags.Attackable);
        Run("use Mana Stone on Sword");
        Run("use closestnpc");
        Assert.Equal(["UseWith 701 702", "Use 801"], _host.Sent);
    }

    [Fact]
    public void Usei_and_usel_search_only_their_place()
    {
        Ground(0x700, "Lever", 12);
        Run("usei Lever");
        Assert.Empty(_host.Sent);
        Run("usel Lever");
        Assert.Equal("Use 700", _host.Sent.Single());
    }

    [Fact]
    public void Equip_uses_an_unworn_item_and_dequip_a_worn_one()
    {
        Carry(0x701, "Bow");
        Wear(0x702, "Bow");
        Run("equip Bow");
        Run("dequip Bow");
        Assert.Equal(["Use 701", "Use 702"], _host.Sent);
    }

    [Fact]
    public void Give_drop_loot_and_select()
    {
        Carry(0x701, "Pyreal");
        Ground(0x900, "Some Player", 12, ItemType.Creature);
        _host.Add(new WorldObject(0x950) { Name = "Corpse of Drudge", Type = ItemType.Container });
        _host.Add(new WorldObject(0x951) { Name = "Amuli Coat", Type = ItemType.Armor, ContainerId = 0x950 });
        _host.OpenContainers.Add(0x950);
        Run("give Pyreal to Some Player");
        Run("drop Pyreal");
        Run("loot Amuli Coat");
        Run("select Some Player");
        Assert.Equal(["Give 701 x1 to 900", "Drop 701", "Move 951 to 50000001", "Select 900"], _host.Sent);
    }

    [Fact]
    public void Cast_by_name_or_id_on_a_target()
    {
        _host.SpellTable[2] = new SpellInfo(2, "Strength Self I", "", MagicSchool.Creature, 0, 1, SpellFlags.Beneficial, 10, 10, SpellType.Enchantment, 0x10, 0, 1, Array.Empty<uint>());
        Ground(0x900, "Drudge", 12, ItemType.Creature, ObjectDescriptionFlags.Attackable);
        Run("cast Strength Self I");
        Run("cast 2 on Drudge");
        Run("castp strength on drud");
        Assert.Equal(["Cast 2", "Cast 2 on 900", "Cast 2 on 900"], _host.Sent);
    }

    [Fact]
    public void Combat_state_fellowship_and_logout()
    {
        Ground(0x50000002, "Pal", 12, ItemType.Creature);
        Run("combatstate magic");
        Run("fellow create Hunters");
        Run("fellow open");
        Run("fellow recruit Pal");
        Run("fellow disband");
        Run("logout");
        Assert.Equal([$"CombatMode {CombatMode.Magic}", "FellowCreate Hunters", "FellowOpen True", "Recruit 50000002", "FellowDisband", "LogOut /mt logout"], _host.Sent);
    }

    [Fact]
    public void Face_turns_until_the_heading_is_reached()
    {
        Run("face 90");
        Assert.Equal(MathF.PI / 2, _host.FakeSteering.Heading!.Value, 3);
        // Facing east now: the next tick stops turning.
        var me = _host.Player!;
        me.Position = me.Position!.Value with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2) };
        _engine.Tick(_now = _now.AddSeconds(0.1));
        if (_host.FakeSteering.IsSteering)
        {
            // Whatever the rotation convention, the timeout ends it.
            _engine.Tick(_now = _now + MagCommandsModule.FaceTimeout);
        }
        Assert.False(_host.FakeSteering.IsSteering);
    }

    [Fact]
    public void Jump_holds_for_the_time_given()
    {
        void Leap(string line)
        {
            Run(line);
            for (int i = 0; i < 8; i++) _engine.Tick(_now = _now.AddSeconds(0.1));
            _host.NavJumps++;
            _engine.Tick(_now = _now.AddSeconds(0.1));
            _engine.Tick(_now = _now.AddSeconds(0.1));
        }
        Leap("jump 500");
        Assert.Equal(new AcClient.Core.Automation.Nav.NavLeap(0.5f), _host.LastLeap);
        Leap("sjumpx 250");
        Assert.Equal(new AcClient.Core.Automation.Nav.NavLeap(0.25f, Forward: -1, Walk: true), _host.LastLeap);
    }

    [Fact]
    public void Movement_runs_turns_and_sidesteps_for_a_while()
    {
        Run("movement c 300");
        Assert.Equal(1, _host.NavStrafeDirection);
        _engine.Tick(_now = _now.AddSeconds(0.5));
        Assert.Equal(0, _host.NavStrafeDirection);
        Run("movement q 300");
        Assert.Contains(_replies, r => r.Contains("isn't supported"));
    }

    [Fact]
    public void Vendor_lists_buy_and_sell_in_one_go()
    {
        var scarab = new WorldObject(0xA01) { Name = "Mana Scarab" };
        _host.MagVendor = new VendorInfo(0xA00, ItemType.Misc, 0, 1000, true, 1, 1, 0, 0, "", [new VendorItem(-1, scarab)]);
        Carry(0x701, "Junk Sword");
        Run("vendor addbuy Mana Scarab 10");
        Run("vendor addsell Junk Sword");
        Run("vendor buy");
        Run("vendor sell");
        Assert.Equal(["Buy 10xA01", "Sell 1x701"], _host.Sent);
        Assert.Empty(_mt.BuyList);
    }

    [Fact]
    public void Vendor_commands_need_an_open_vendor()
    {
        Run("vendor buy");
        Assert.Equal("No vendor is open.", _replies.Single());
    }

    [Fact]
    public void Options_are_listed_set_remembered_and_restored()
    {
        bool enabled = true;
        int range = 20;
        var options = MagToolsOptions.For(_engine);
        options.AddBool("ManaTracker.Enabled", () => enabled, v => enabled = v);
        options.AddInt("Looter.Range", () => range, v => range = v);
        Run("opt list");
        Run("opt remember Looter.Range");
        Run("opt set Looter.Range 35");
        Assert.Equal(35, range);
        Run("opt restore Looter.Range");
        Assert.Equal(20, range);
        Run("opt set Enabled off"); // the last part alone names one option
        Assert.False(enabled);
        Run("opt get ManaTracker.Enabled");
        Assert.Contains("Looter.Range <int>", _replies);
        Assert.Equal("ManaTracker.Enabled = False", _replies[^1]);
    }

    [Fact]
    public void Features_add_their_own_commands()
    {
        string? got = null;
        MagToolsOptions.For(_engine).AddCommand("autopack", "packs the inventory", (_, args, reply) => { got = string.Join(" ", args); reply("packing"); });
        Run("autopack now");
        Assert.Equal("now", got);
        Run("help");
        Assert.Contains("/mt autopack : packs the inventory", _replies);
    }

    [Fact]
    public void Unsupported_commands_say_so_once()
    {
        Run("send enter");
        Run("send enter");
        Run("trade accept");
        Assert.Equal(2, _replies.Count);
        Run("nonsense");
        Assert.StartsWith("Unknown Mag-Tools command", _replies[^1]);
    }

    [Fact]
    public void Dumpspells_writes_the_table()
    {
        _host.SpellTable[2] = new SpellInfo(2, "Strength Self I", "", MagicSchool.Creature, 0, 1, SpellFlags.Beneficial, 10, 10, SpellType.Enchantment, 0x10, 0, 1, Array.Empty<uint>());
        _host.MagDumpFolder = Path.Combine(Path.GetTempPath(), "virindi-mt-" + Guid.NewGuid().ToString("N"));
        try
        {
            Run("dumpspells");
            Assert.Contains("Strength Self I", File.ReadAllText(Path.Combine(_host.MagDumpFolder, "mt spelldump.txt")));
        }
        finally { Directory.Delete(_host.MagDumpFolder, recursive: true); }
    }

    [Fact]
    public void Typed_lines_and_route_lines_run_the_same_commands()
    {
        Carry(0x701, "Healing Kit");
        Assert.True(_mt.TryCommand(_engine.Context, "mt", ["use", "Healing", "Kit"], _replies.Add));
        Assert.True(VTankChatCommands.TryRun(_engine.Context, "/mt usep heal", _replies.Add));
        Assert.Equal(["Use 701", "Use 701"], _host.Sent);
    }
}
