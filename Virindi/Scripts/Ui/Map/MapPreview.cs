using AcClient.Core.Automation.Nav;
using AcClient.Core.Session;
using AcClient.Core.World;
using AcClient.Core.World.Map;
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

        _window = new WorldMapWindow { Dats = (_dats ?? _main.Dats), Visible = true };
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
        foreach (var m in _minimaps) m.SetObjects(Blips(player), 0x50000001,
            new AcClient.Core.World.Social.Fellowship("Us", 0x50000004, true, true, true, false,
                [.. new uint[] { 0x50000004, 0x50000005 }.Select(g => new AcClient.Core.World.Social.Fellow(g, "Fellow", 50, default, default, default, false))]), 0x50000006);

        var args = OS.GetCmdlineUserArgs();
        string? Arg(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        float Number(string text) => float.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        if (args.Contains("--radars")) _window.Visible = false; // the round maps alone
        _window.WaitForWorld();
        // "--map-at "42.1N, 33.6E"" and "--map-span 900": where to look, and the metres of ground up the picture.
        var at = Arg("--map-at") is { } where && AcClient.Core.World.Map.MapPlaces.TryFindCoordinates(where, out var c) ? c.Global : new(player.Global.X, player.Global.Y);
        if (Arg("--map-view") is { } look) _window.SetView(Enum.Parse<AtlasView>(look, true));
        if (Arg("--map-turn") is { } turn) _window.World3D?.Turn(Mathf.DegToRad(Number(turn)), Mathf.DegToRad(Number(Arg("--map-tilt") ?? "0"))); // degrees
        if (Arg("--map-search") is { } search)
        {
            _window.SearchFor(search);
            if (Arg("--map-span") is { } close && _window.World3D is { } w) w.GoTo(w.Target.X, w.Target.Y, Number(close), atOnce: true);
        }
        else _window.SetView(Number(Arg("--map-span") ?? "1400"), at.X, at.Y);
        if (Arg("--map-plot") is { } plotted) PlotCheck(Convert.ToUInt32(plotted, 16));
        if (args.Contains("--map-lines") && _window.World3D is { } lines) lines.ShowGrid = lines.ShowContours = true;
        // "--shot file.png": save a frame once the land in view is all there, and quit.
        if (Arg("--shot") is { } file)
        {
            double waited = 0;
            var timer = new Godot.Timer { WaitTime = 0.5, Autostart = true };
            timer.Timeout += () =>
            {
                waited += 0.5;
                if (waited < 3 || (_window.Waiting > 0 && waited < 40)) return;
                if (args.Contains("--map-mouse") && _mouse is null) _mouse = MouseCheck();
                if (_mouse is { IsCompleted: false }) return;
                if (args.Contains("--map-fly") && _fly is null) { _fly = new(); return; }
                if (_fly is { Count: < 360 }) return;
                if (_fly is { } f)
                {
                    var sorted = f.Skip(2).OrderBy(x => x).ToList();
                    GD.Print($"flight: median {sorted[sorted.Count / 2]:0.0} ms, 95% {sorted[(int)(sorted.Count * 0.95)]:0.0}, 99% {sorted[(int)(sorted.Count * 0.99)]:0.0}, worst {sorted[^1]:0.0}, managed memory {GC.GetTotalMemory(false) >> 20} MB");
                }
                GD.Print($"map ready after {waited} s, {Engine.GetFramesPerSecond()} fps, draws {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)}");
                GetViewport().GetTexture().GetImage().SavePng(file);
                GetTree().Quit();
            };
            AddChild(timer);
        }
        if (args.Contains("--map-place")) // a house for sale pointed out, as the housing window's Map button does
            _window.ShowPlace(player.Global.X + 900, player.Global.Y - 500, "Villa, 40.0N, 37.4E");
    }

    /// <summary>"--map-plot 0002": the route plotter on that dungeon, a route drawn by real clicks on its plan.</summary>
    private void PlotCheck(uint landblock)
    {
        Automation.BotDriver? driver = null;
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--map-save") is >= 0 and var keep)
        {
            AcClient.Core.Automation.VTank.ProfileLibrary.Root = OS.GetCmdlineUserArgs()[keep + 1]; // not the player's Documents
            AddChild(driver = new Automation.BotDriver(new GameClient(), _main, null, _ => { }));
            _window.LifeTank = driver;
        }
        _window.Navigate = command => { GD.Print($"plot: RynthNav would be told \"{command}\""); return true; };
        _window.Plot(landblock);
        var timer = GetTree().CreateTimer(1.5);
        timer.Timeout += () =>
        {
            var panel = _window.Plotter;
            panel.Wait();
            var canvas = panel.Canvas;
            var plot = panel.Plot!;
            void Press(MouseButton button, Vector2 p, bool down) => GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = button, Position = p, GlobalPosition = p, Pressed = down }, true);
            void Move(Vector2 p, Vector2 by) => GetViewport().PushInput(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = by }, true);
            void Click(MouseButton button, Vector2 p) { Press(button, p, true); Press(button, p, false); }
            var spots = plot.Plan.Floors.Where(f => MathF.Abs(f.Middle.Z - canvas.FloorHeight) < 1).Select(f => new AcPosition(f.Cell, f.Middle, System.Numerics.Quaternion.Identity)).ToList();
            for (int i = 0; i < 4; i++)
            {
                var spot = spots[(int)(spots.Count * (0.1f + i * 0.27f))];
                canvas.FloorHeight = spot.Local.Z;
                Click(MouseButton.Left, canvas.GlobalPosition + canvas.Screen(spot));
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (canvas.Finding && clock.ElapsedMilliseconds < 5000) canvas._Process(0);
                GD.Print($"plot: clicked {spot.Local:0.0} in {spot.Cell:X8}, last waypoint {plot.Route.Waypoints.LastOrDefault()?.Position.Local:0.0}, {plot.Note} ({clock.ElapsedMilliseconds} ms)");
            }
            GD.Print($"plot: {spots.Count} floor pieces here, 4 clicks made {plot.Route.Count} waypoints; {plot.Note}");
            int before = plot.Route.Count;
            var last = canvas.GlobalPosition + canvas.Screen(plot.Route.Waypoints[^1]);
            Click(MouseButton.Right, last);
            GD.Print($"plot: right-click left {plot.Route.Count} of {before}");
            var first = canvas.GlobalPosition + canvas.Screen(plot.Route.Waypoints[0]);
            var was = plot.Route.Waypoints[0].Position.Local;
            Press(MouseButton.Left, first, true);
            for (int i = 1; i <= 6; i++) Move(first + new Vector2(i, 0), new Vector2(1, 0));
            Press(MouseButton.Left, first + new Vector2(6, 0), false);
            GD.Print($"plot: a drag moved the first waypoint {System.Numerics.Vector3.Distance(was, plot.Route.Waypoints[0].Position.Local):0.0} m");
            // "--map-save C:/some/empty/folder": writes there and in user://, so redirect APPDATA first.
            if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--map-save") is >= 0 and var s)
            {
                string folder = OS.GetCmdlineUserArgs()[s + 1];
                driver!.Engine.Module<NavModule>().Settings.VTankFolder = folder;
                foreach (string said in panel.Keep("Plot check", System.IO.Path.Combine(folder, "plot check.nav"))) GD.Print("plot: " + said);
            }
            plot.Select(plot.Route.Count / 2);
            Click(MouseButton.Left, canvas.GlobalPosition + canvas.Screen(plot.Route.Waypoints[plot.Route.Count / 2]));
            foreach (string name in new[] { "Go There", "Stop" })
                if (panel.FindChildren("*", nameof(Button), true, false).OfType<Button>().FirstOrDefault(b => b.Text == name) is { } button)
                    Click(MouseButton.Left, button.GetGlobalRect().GetCenter());
            if (OS.GetCmdlineUserArgs().Contains("--map-close")) { canvas.LookAt(plot.Route.Waypoints[plot.Route.Count / 2].Position); canvas.Zoom(2.2f); }
        };
    }

    private Task? _mouse;

    /// <summary>"--map-mouse": the ground under the pointer must stay there through a drag and the wheel, and a click must pick.</summary>
    private async Task MouseCheck()
    {
        var canvas = _window.Canvas;
        var world = canvas.World!;
        var at = canvas.GlobalPosition + canvas.Size * new Vector2(0.3f, 0.35f);
        async Task Settle() { for (int i = 0; i < 90; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        void Button(MouseButton button, Vector2 p, bool down) => GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = button, Position = p, GlobalPosition = p, Pressed = down });
        void Move(Vector2 p, Vector2 by) => GetViewport().PushInput(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = by });
        System.Numerics.Vector3 Under(Vector2 p) => world.Pick(p - canvas.GlobalPosition) ?? default;
        void Say(string what, System.Numerics.Vector3 a, System.Numerics.Vector3 b) => GD.Print($"mouse: {what} moved the ground under the pointer {System.Numerics.Vector3.Distance(a, b):0.0} m (picture {world.Span:0} m high)");

        var was = Under(at);
        for (int i = 0; i < 4; i++) { Button(MouseButton.WheelUp, at, true); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        await Settle();
        Say("the wheel", was, Under(at));
        was = Under(at);
        Button(MouseButton.Left, at, true);
        for (int i = 1; i <= 20; i++) { Move(at + new Vector2(10, 6) * i, new Vector2(10, 6)); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        Button(MouseButton.Left, at + new Vector2(200, 120), false);
        await Settle();
        Say("a drag", was, Under(at + new Vector2(200, 120)));
        GD.Print($"mouse: picked after the drag: {canvas.Marked?.Name ?? "nothing"}");
        if (canvas.PlateOf("Holtburg Dungeon") is { } plate)
        {
            plate += canvas.GlobalPosition;
            Button(MouseButton.Left, plate, true);
            Button(MouseButton.Left, plate, false);
            await Settle();
        }
        GD.Print($"mouse: picked by a click: {canvas.Marked?.Name ?? "nothing"}");

        // A double or shift click on a dungeon opens its plan, by its name on the map and by its row in the list.
        const string dungeon = "Holtburg Dungeon";
        void Twice(Vector2 p)
        {
            Button(MouseButton.Left, p, true);
            Button(MouseButton.Left, p, false);
            GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = p, GlobalPosition = p, Pressed = true, DoubleClick = true });
            Button(MouseButton.Left, p, false);
        }
        void Shifted(Vector2 p)
        {
            foreach (bool down in new[] { true, false })
                GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = p, GlobalPosition = p, Pressed = down, ShiftPressed = true });
        }
        async Task Opens(string what, Vector2? on, Action<Vector2> click)
        {
            if (on is not { } p) { GD.Print($"mouse: {what}: {dungeon} is not in view"); return; }
            click(p);
            bool opened = _window.Plotter.Visible;
            _window.Plotter.Wait();
            await Settle();
            GD.Print($"mouse: {what} {(opened ? $"opened the plan of {_window.Plotter.Plot?.Landblock:X4}" : "opened nothing")}");
            _window.ShowPlotter(false);
            await Settle();
        }
        _window.SearchFor(dungeon);
        await Settle();
        Vector2? Name() => canvas.PlateOf(dungeon) + canvas.GlobalPosition;
        Vector2? Row() => _window.List.RowOf(dungeon) + _window.List.GlobalPosition;
        await Opens("a double-click on the name", Name(), Twice);
        await Opens("a shift-click on the name", Name(), Shifted);
        await Opens("a double-click on the row", Row(), Twice);
        await Opens("a shift-click on the row", Row(), Shifted);
        await Opens("one click on the name", Name(), p => { Button(MouseButton.Left, p, true); Button(MouseButton.Left, p, false); });

        // A click on a portal moves the map to where it leads; the button goes back.
        var portals = canvas.Places.Where(p => p.Kind == PlaceKind.Portal).ToList();
        GD.Print($"portals: {portals.Count} on the map, {portals.Count(p => p.Exit?.Surface is not null)} lead to the surface, {portals.Count(p => p.Exit is { Surface: null })} into a dungeon, {portals.Count(p => p.Exit is null)} unknown");
        // With "--shot map.png", the picture after each is saved as map-1.png, map-2.png...
        int pictures = 0;
        async Task Picture()
        {
            if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot") is not (>= 0 and var shot)) return;
            for (int i = 0; i < 600 && _window.Waiting > 0; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.ChangeExtension(OS.GetCmdlineUserArgs()[shot + 1], null) + $"-{++pictures}.png");
        }
        async Task Follows(string what, MapPlace? portal, Action<Vector2> click, bool swirl = false)
        {
            if (portal is null) { GD.Print($"portals: {what}: none to try"); return; }
            world.GoTo(portal.Global.X, portal.Global.Y, swirl ? 40 : 250, atOnce: true);
            canvas.Mark(portal);
            await Settle();
            if (swirl) await Picture();
            if ((swirl ? canvas.SwirlOf(portal.Name) : canvas.PlateOf(portal.Name)) is not { } on) { GD.Print($"portals: {what}: {portal.Name} is not in view"); return; }
            click(on + canvas.GlobalPosition);
            bool plan = _window.Plotter.Visible;
            await Settle();
            await Picture();
            if (portal.Exit!.Surface is { } end)
                GD.Print($"portals: {what} on {portal.Name} at {portal.Coordinates} shows {MapCoordinates.FromGlobal(world.Target.X, world.Target.Y)}, {(!plan && System.Numerics.Vector2.Distance(end.Global, world.Target) < 1 ? "right" : "WRONG")}: it leads to {end}");
            else
            {
                _window.Plotter.Wait();
                GD.Print($"portals: {what} on {portal.Name} opened the plan of {_window.Plotter.Plot?.Landblock:X4}, {(plan && _window.Plotter.Plot?.Landblock == portal.Exit.Dungeon ? "right" : "WRONG")}: it leads into {portal.Exit.Dungeon:X4}");
                _window.ShowPlotter(false);
            }
        }
        void Once(Vector2 p) { Button(MouseButton.Left, p, true); Button(MouseButton.Left, p, false); }
        var far = portals.FirstOrDefault(p => p.Exit?.Surface is { } s && System.Numerics.Vector2.Distance(s.Global, p.Global) > 3000);
        await Follows("a click", far, Once);
        if (_window.FindChildren("*", nameof(Godot.Button), true, false).OfType<Button>().FirstOrDefault(b => b.Text == "Back to Portal") is { } back && far is not null)
        {
            Once(back.GetGlobalRect().GetCenter());
            await Settle();
            GD.Print($"portals: Back to Portal shows {MapCoordinates.FromGlobal(world.Target.X, world.Target.Y)}, {(System.Numerics.Vector2.Distance(far.Global, world.Target) < 1 ? "right" : "WRONG")}");
        }
        await Follows("a double-click", far, Twice);
        await Follows("a click on the swirl", far, Once, swirl: true);
        await Follows("a click", portals.FirstOrDefault(p => p.Exit is { Surface: null }), Once);
        // On a dungeon's plan a shift-click follows a portal.
        _window.Plot(0x0007);
        _window.Plotter.Wait();
        await Settle();
        var plotted = _window.Plotter.Canvas;
        if (plotted.Portals.Select(p => ((RoomMark Mark, Vector2 At)?)p).FirstOrDefault() is { } leave)
        {
            Shifted(plotted.GlobalPosition + leave.At);
            await Settle();
            GD.Print($"portals: a shift-click on {leave.Mark.Name} in 0007 shows {(_window.Plotter.Visible ? $"the plan of {_window.Plotter.Plot?.Landblock:X4}" : MapCoordinates.FromGlobal(world.Target.X, world.Target.Y).ToString())}; it leads to {leave.Mark.Exit}");
        }
        else GD.Print("portals: none with a known end in 0007");
        _window.ShowPlotter(false);
        await Settle();

        var bare = canvas.Size * new Vector2(0.3f, 0.7f);
        while (canvas.At(bare) is not null) bare.Y -= 10;
        float high = world.Span;
        Twice(canvas.GlobalPosition + bare);
        await Settle();
        GD.Print($"mouse: a double-click on bare ground went from {high:0} to {world.Span:0} m, plan {(_window.Plotter.Visible ? "open" : "closed")}");
    }

    private List<double>? _fly; // frame times, ms, of "--map-fly": a flight over the land, in and out
    private readonly System.Diagnostics.Stopwatch _clock = new();

    public override void _Process(double delta)
    {
        if (_fly is not null && _fly.Count < 360 && _window.World3D is { } world)
        {
            if (_clock.IsRunning) _fly.Add(_clock.Elapsed.TotalMilliseconds);
            _clock.Restart();
            int n = _fly.Count;
            world.GoTo(world.Target.X + 12, world.Target.Y - 9, n is > 120 and < 240 ? world.Span * 1.02f : n >= 240 ? world.Span / 1.02f : world.Span);
            world.Turn(0.004f, 0);
        }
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
        Add(45, 5, ItemType.Creature, ObjectDescriptionFlags.Player, 0x50000004); // the fellowship's leader
        Add(-20, 35, ItemType.Creature, ObjectDescriptionFlags.Player, 0x50000005); // a fellow
        Add(-50, -15, ItemType.Creature, ObjectDescriptionFlags.Player, 0x50000006); // the monarch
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
