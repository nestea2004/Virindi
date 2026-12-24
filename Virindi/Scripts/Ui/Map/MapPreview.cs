using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using Godot;
using Virindi.Ui.Hud;
using AcPosition = AcClient.Core.World.Position;

namespace Virindi.Ui.Map;

/// <summary>
/// Development view ("-- --map-preview", no login): the world map window over a dark backdrop with
/// three minimaps at Holtburg (turning close-up, north-up close-up, zoomed out) and made-up blips
/// of every kind. Waits for the map images so a movie render shows them.
/// </summary>
public partial class MapPreview : Control
{
    private readonly Main _main;
    private readonly AcClient.Core.Dat.DatCollection? _dats;
    private readonly List<Minimap> _minimaps = new();
    private WorldMapWindow _window = null!;
    private int _frame;
    private AcPosition? _at;

    /// <summary><paramref name="dats"/>: the game files when <paramref name="main"/> has not opened them (the options preview's "map" page).</summary>
    public MapPreview(Main main, AcClient.Core.Dat.DatCollection? dats = null)
    {
        _main = main;
        _dats = dats;
        Name = "MapPreview";
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Theme = Palette.CreateTheme();
        AddChild(new ColorRect { Color = new Color(0.12f, 0.12f, 0.14f), AnchorRight = 1, AnchorBottom = 1 });

        var minimaps = new VBoxContainer { Position = new Vector2(1380, 12), Visible = !OS.GetCmdlineUserArgs().Contains("--map-only") };
        minimaps.AddThemeConstantOverride("separation", 10);
        AddChild(minimaps);
        foreach (var (range, northUp) in new[] { (120f, false), (120f, true), (1500f, true) })
        {
            var m = new Minimap { Dats = (_dats ?? _main.Dats), RangeMetres = range, NorthUp = northUp };
            minimaps.AddChild(m);
            _minimaps.Add(m);
        }

        _window = new WorldMapWindow { Dats = (_dats ?? _main.Dats), Position = new Vector2(20, 12), Visible = true };
        if (!minimaps.Visible) _window.Position = new Vector2(360, 100);
        AddChild(_window);

        var args0 = OS.GetCmdlineUserArgs();
        int dungeon = Array.IndexOf(args0, "--map-dungeon"); // e.g. "--map-dungeon 00070110": stand in that cell
        if (dungeon >= 0 && (_dats ?? _main.Dats) is { } dats)
        {
            uint cell = Convert.ToUInt32(args0[dungeon + 1], 16);
            var frame = AcClient.Core.Dat.Cells.EnvCell.Parse(dats.Cell.Read(cell)!).Frame;
            _at = new AcPosition(cell, frame.Origin, System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitZ, -MathF.PI / 4));
            foreach (var m in _minimaps) m.SetPlayerPosition(_at.Value);
            _minimaps[0].RangeMetres = 45;
            _minimaps[1].RangeMetres = 25;
            _minimaps[2].RangeMetres = 120;
        }
        var player = Holtburg();
        foreach (var m in _minimaps) m.SetPlayerPosition(player);
        _window.SetPlayerPosition(player);
        foreach (var m in _minimaps) m.SetObjects(Blips(player), 0x50000001);

        var args = OS.GetCmdlineUserArgs();
        int zoom = Array.IndexOf(args, "--map-zoom"); // e.g. "--map-zoom 3" to look at Holtburg close up
        if (zoom >= 0 && zoom + 1 < args.Length)
            _window.SetView(float.Parse(args[zoom + 1], System.Globalization.CultureInfo.InvariantCulture), player.Global.X, player.Global.Y);
        // "--shot file.png": save a frame once the maps have had a moment, and quit.
        if (Array.IndexOf(args, "--shot") is >= 0 and var shot && shot + 1 < args.Length)
        {
            string file = args[shot + 1];
            GetTree().CreateTimer(3.0).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(file); GetTree().Quit(); };
        }
        if (args.Contains("--map-place")) // a house for sale pointed out, as the housing window's Map button does
            _window.ShowPlace(player.Global.X + 900, player.Global.Y - 500, "Villa, 40.0N, 37.4E");
    }

    public override void _Process(double delta)
    {
        // A movie render runs faster than real time; hold the first frames until the maps exist.
        if (_frame++ < 3)
        {
            WorldMapService.WaitForPending();
            foreach (var m in _minimaps) m.SetPlayerPosition(Holtburg());
            WorldMapService.WaitForPending();
        }
    }

    /// <summary>Holtburg's crossroads, facing north-east.</summary>
    private AcPosition Holtburg()
    {
        if (_at is { } inside) return inside;
        var g = AcClient.Core.World.Map.MapCoordinates.Parse("42.1N, 33.6E").Global;
        int bx = (int)(g.X / 192), by = (int)(g.Y / 192);
        var rotation = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitZ, -MathF.PI / 4);
        return new AcPosition((uint)(bx << 24 | by << 16 | 0x0001), new System.Numerics.Vector3(g.X - bx * 192, g.Y - by * 192, 60), rotation);
    }

    private static List<WorldObject> Blips(AcPosition player)
    {
        var list = new List<WorldObject>();
        uint guid = 0x80000000;
        void Add(float east, float north, ItemType type, ObjectDescriptionFlags flags, uint? id = null)
        {
            var local = player.Local + new System.Numerics.Vector3(east, north, 0);
            list.Add(new WorldObject(id ?? guid++)
            {
                Type = type, DescriptionFlags = flags,
                Position = new AcPosition(player.Cell, local, System.Numerics.Quaternion.Identity),
            });
        }
        Add(20, 30, ItemType.Creature, ObjectDescriptionFlags.Player, 0x50000002);
        Add(-35, 10, ItemType.Creature, ObjectDescriptionFlags.Player | ObjectDescriptionFlags.PlayerKiller, 0x50000003);
        Add(10, -25, ItemType.Creature, ObjectDescriptionFlags.Stuck);
        Add(-15, -40, ItemType.Creature, ObjectDescriptionFlags.Vendor);
        for (int i = 0; i < 5; i++) Add(60 + i * 8, -50 + i * 6, ItemType.Creature, ObjectDescriptionFlags.Attackable);
        Add(-60, 55, ItemType.Portal, ObjectDescriptionFlags.Portal);
        Add(40, 70, ItemType.LifeStone, ObjectDescriptionFlags.LifeStone);
        Add(-5, 15, ItemType.Misc, ObjectDescriptionFlags.Door);
        Add(25, -5, ItemType.MeleeWeapon, ObjectDescriptionFlags.None);
        return list;
    }
}
