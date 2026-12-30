using System.Globalization;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Physics;
using AcClient.Core.World.Map;
using Godot;
using Virindi.Automation;
using Virindi.Ui.LifeTank;
using Virindi.Ui.Options;
using AcPosition = AcClient.Core.World.Position;

namespace Virindi.Ui.Map;

/// <summary>
/// The map window's route plotter: a dungeon's plan at the right (<see cref="PlotCanvas"/>), the route
/// at the left. A route is drawn, or a saved one or a .nav file opened and changed, from anywhere, and
/// then saved, written as a .nav file, or handed to LifeTank. The character only moves when asked to
/// with the travel buttons: RynthNav takes it to the dungeon, and LifeTank can walk the route from there.
/// </summary>
public partial class RoutePlotPanel : Control
{
    private const int Side = 322;

    /// <summary>LifeTank's Nav page asks for its route to be shown here.</summary>
    public static event Action<NavRoute, NavType>? Requested;
    public static void Ask(NavRoute route, NavType type) => Requested?.Invoke(route, type);

    private readonly PlotCanvas _canvas = new();
    private readonly VBoxContainer _left = new();
    private readonly Label _name, _floor, _status;
    private readonly MenuChoice _open, _type, _kind;
    private readonly MenuTable _table = new(("#", 40), ("There", 0), ("", 58)) { SizeFlagsVertical = SizeFlags.ExpandFill, RowHeight = 24 };
    private readonly LineEdit _what, _fileName;
    private readonly Button _undo, _remove, _use, _go, _goWalk, _stop, _floorUp, _floorDown;
    private readonly Control _gems = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Panel _frame = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly List<Func<(NavRoute Route, NavType Type)?>> _choices = new();
    private readonly Dictionary<uint, RoutePlotter> _plotted = new(); // kept while the game runs: closing the map loses nothing
    private Task<(RoutePlotter? Plot, List<RoomMark> Marks)>? _loading;
    private (NavRoute Route, NavType Type)? _then;
    private RoutePlotter? _plot;
    private int _shownPick = -2, _sureOf = -1;

    private static readonly (string Text, NavWaypointKind Kind, string Field)[] Kinds =
    [
        ("Walk here", NavWaypointKind.Point, ""), ("Checkpoint", NavWaypointKind.Checkpoint, ""), ("Wait", NavWaypointKind.Pause, "Seconds"),
        ("Say or do in chat", NavWaypointKind.Chat, "/command or words"), ("Use portal", NavWaypointKind.Portal, "Portal's exact name"),
        ("Talk to", NavWaypointKind.NpcTalk, "NPC's exact name"), ("Cast recall", NavWaypointKind.Recall, "Spell id (2645 Portal Recall)"),
    ];

    public DatCollection? Dats { get; set; }
    /// <summary>LifeTank, for its route and its folders; null in a preview.</summary>
    public BotDriver? Driver { get; set; }
    /// <summary>Runs one of RynthNav's commands; null or false when it is not running.</summary>
    public Func<string, bool>? Navigate { get; set; }
    /// <summary>The place on the surface that leads into a dungeon, by its landblock.</summary>
    public Func<uint, MapPlace?>? EntranceOf { get; set; }
    public PlotCanvas Canvas => _canvas;
    public RoutePlotter? Plot => _plot;

    public RoutePlotPanel()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_left);
        _left.AddThemeConstantOverride("separation", 6);
        _left.AddChild(_name = MenuKit.Shadow(MenuKit.Text("", MenuKit.Gold, bold: true, size: 17)));
        _name.ClipText = true;
        _name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _open = new MenuChoice("Open", [], 0, 220);
        _open.Drop.ItemSelected += i => OpenChoice((int)i);
        _open.Drop.TooltipText = "LifeTank's route, saved routes and .nav files that run through this dungeon";
        _left.AddChild(_open);
        _type = new MenuChoice("Walk it", ["Once, from the first", "Round and round", "There and back"], 0, 190);
        _type.Drop.ItemSelected += i => { if (_plot is { } p) p.Type = (NavType)(int)i; Refresh(); };
        _left.AddChild(_type);
        var follow = MenuKit.Check("Fill in turns round corners", true, on => { foreach (var p in _plotted.Values) p.FollowRooms = on; _follow = on; });
        follow.TooltipText = "Click a far room and the way there is worked out through the doorways";
        _left.AddChild(follow);
        _left.AddChild(_table);
        _table.Selected += tag =>
        {
            if (tag is not int i || _plot is not { } p) return;
            p.Select(i);
            if (p.Current is { } w && p.IsHere(w)) _canvas.LookAt(w.Position);
            Refresh();
        };

        _kind = new MenuChoice("At this point", [], 0, 170);
        _kind.Drop.ItemSelected += i => SetKind(_kind.Drop.GetItemId((int)i));
        _left.AddChild(_kind);
        _left.AddChild(_what = MenuKit.Field("", Side, 120));
        _what.TextSubmitted += _ => { TakeWhat(); _what.ReleaseFocus(); };
        _what.FocusExited += TakeWhat;

        var edit = Row();
        edit.AddChild(_undo = MenuKit.Button("Undo", () => { _plot?.Undo(); Refresh(); }, 66, low: true));
        edit.AddChild(_remove = MenuKit.Button("Remove", () => { if (_plot is { Selected: >= 0 } p) p.Remove(p.Selected); Refresh(); }, 70, low: true));
        edit.AddChild(MenuKit.Button("Flip", () => { _plot?.Reverse(); Refresh(); }, 50, low: true));
        edit.AddChild(MenuKit.Button("Clear", () => { _plot?.Clear(); Refresh(); }, 60, low: true));
        _left.AddChild(_fileName = MenuKit.Field("Route name", Side, 60));
        var keep = Row();
        keep.AddChild(MenuKit.Button("Save", Save, 70, low: true));
        keep.AddChild(MenuKit.Button("Save .nav...", SaveNav, 100, low: true));
        keep.AddChild(_use = MenuKit.Button("Use", Use, 60, low: true));
        _use.TooltipText = "Make it LifeTank's route. The macro walks it once it runs with navigation on.";

        var travel = Row();
        travel.AddChild(_go = MenuKit.Button("Go There", GoThere, 86, low: true));
        _go.TooltipText = "RynthNav takes your character to this dungeon, portals and recalls included";
        travel.AddChild(_goWalk = MenuKit.Button("Go, Then Walk It", GoThenWalk, 140, low: true));
        _goWalk.TooltipText = "Saves the route, travels to the dungeon, then LifeTank walks the route.\nThis starts the macro, so it fights once there.";
        travel.AddChild(_stop = MenuKit.Button("Stop", StopTrip, 56, low: true));
        _stop.TooltipText = "Stops the trip";

        var border = new StyleBoxFlat { BgColor = Colors.Black, BorderColor = Color.FromHtml("#6A4A24") };
        border.SetBorderWidthAll(2);
        _frame.AddThemeStyleboxOverride("panel", border);
        AddChild(_frame);
        AddChild(_canvas);
        AddChild(_gems);
        var gems = new (string Symbol, string Tip, Action Act)[]
        {
            ("sym_zoom_in_sm", "Zoom in", () => _canvas.Zoom(1.4f)), ("sym_zoom_out_sm", "Zoom out", () => _canvas.Zoom(1 / 1.4f)),
            ("sym_home_sm", "All of the dungeon", _canvas.Fit),
            ("sym_center_on_character_sm", "Your character, when it is in here", () => { if (_canvas.Player is { } p && p.Cell >> 16 == _plot?.Landblock) _canvas.LookAt(p); }),
        };
        for (int i = 0; i < gems.Length; i++)
        {
            var gem = new WorldMapWindow.GemButton(gems[i].Symbol) { TooltipText = gems[i].Tip, Position = new Vector2(0, i * 34), Size = new Vector2(28, 28) };
            gem.Pressed += gems[i].Act;
            _gems.AddChild(gem);
        }
        AddChild(_floorUp = MenuKit.Button("Floor Up", () => _canvas.StepFloor(1), 90, low: true));
        AddChild(_floorDown = MenuKit.Button("Floor Down", () => _canvas.StepFloor(-1), 104, low: true));
        AddChild(_floor = MenuKit.Shadow(MenuKit.Text("", MenuKit.Ink, size: 14)));
        AddChild(_status = MenuKit.Text("", MenuKit.Ink, size: 14));
        _status.ClipText = true;
        _canvas.Edited += Refresh;
        _canvas.FloorChanged += ShowFloor;
        _canvas.Told += Say;
        Resized += Arrange;
    }

    private bool _follow = true;

    private HBoxContainer Row()
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 5);
        _left.AddChild(row);
        return row;
    }

    private void Arrange()
    {
        (_left.Position, _left.Size) = (Vector2.Zero, new Vector2(Side, Size.Y - 28));
        var at = new Vector2(Side + 10, 0);
        var size = new Vector2(Size.X - at.X, Size.Y - 28);
        (_frame.Position, _frame.Size) = (at, size);
        (_canvas.Position, _canvas.Size) = (at + new Vector2(2, 2), size - new Vector2(4, 4));
        _gems.Position = new Vector2(Size.X - 42, 14);
        _floorUp.Position = at + new Vector2(12, 12);
        _floorDown.Position = _floorUp.Position + new Vector2(_floorUp.CustomMinimumSize.X + 6, 0);
        _floor.Position = _floorDown.Position + new Vector2(_floorDown.CustomMinimumSize.X + 12, 6);
        (_status.Position, _status.Size) = (new Vector2(at.X, Size.Y - 22), new Vector2(size.X, 20));
    }

    private void Say(string text) => _status.Text = text.Length > 0 ? text
        : _plot is { Note.Length: > 0 } p ? p.Note
        : "Click a floor to add a waypoint. Drag one to move it, right-click to take it out. Drag the ground to look round.";

    // ------------------------------------------------------------------ opening a dungeon

    /// <summary>Shows a dungeon, with <paramref name="route"/> on it if given, else what was last drawn there.</summary>
    public void Open(uint landblock, (NavRoute, NavType)? route = null)
    {
        _then = route;
        if (_plotted.TryGetValue(landblock, out var known)) Begin(known, cells => known);
        else Begin(null, cells => RoutePlotter.Load(cells, new CollisionLibrary(Dats!.Portal), landblock));
    }

    /// <summary>Finds the dungeon a route runs through, and shows it there.</summary>
    public void OpenRoute(NavRoute route, NavType type)
    {
        _then = (route.Clone(), type);
        Begin(null, cells => RoutePlotter.FindDungeon(cells, new CollisionLibrary(Dats!.Portal), route));
    }

    /// <summary>For previews: names the drawing, saves it both ways, hands it to LifeTank and opens the .nav again. Returns what was said.</summary>
    public IEnumerable<string> Keep(string name, string navPath)
    {
        _fileName.Text = name;
        Save();
        yield return _status.Text;
        if (Finished() is { } route) Write(navPath, VTankNav.FromRoute(route, _plot!.Type).Write(), _plot!);
        yield return _status.Text;
        Use();
        yield return _status.Text;
        int points = _plot!.Route.Count;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        FillChoices();
        long took = clock.ElapsedMilliseconds;
        OpenChoice(_choices.Count);
        yield return $"{_choices.Count} routes in this dungeon, listed in {took} ms; the last opened with {_plot.Route.Count} of {points} waypoints, {_plot.Legs.Count(l => l == PlotLeg.Blocked)} blocked";
    }

    private void Begin(RoutePlotter? known, Func<CellLibrary, RoutePlotter?> load)
    {
        if (Dats is not { } dats) { _status.Text = "The game files are not open."; return; }
        _name.Text = "Reading the rooms...";
        string places = System.Environment.GetEnvironmentVariable("RYNTHNAV_NAVDATA") is { Length: > 0 } nav ? nav : ProjectSettings.GlobalizePath("user://rynth/navdata");
        places = System.IO.Path.Combine(places, "locations.json");
        _loading = Task.Run(() =>
        {
            var plot = load(new CellLibrary(dats));
            var marks = new List<RoomMark>();
            try { if (plot is not null && System.IO.File.Exists(places)) marks = MapPlaces.Rooms(System.IO.File.ReadAllText(places), plot.Landblock); }
            catch (Exception e) when (e is System.IO.IOException or System.Text.Json.JsonException) { }
            return (plot, marks);
        });
    }

    /// <summary>For previews: the dungeon is there now, not in a moment.</summary>
    public void Wait()
    {
        try { _loading?.Wait(); } catch (AggregateException) { }
        _Process(0);
    }

    public override void _Process(double delta)
    {
        // The dungeons' names are read in the background the first time.
        if (_loading is null && _plot is { } shown && _name.Text != Title(shown.Landblock)) _name.Text = Title(shown.Landblock);
        if (_loading is not { IsCompleted: true } done) return;
        _loading = null;
        var then = _then;
        _then = null;
        if (!done.IsCompletedSuccessfully || done.Result.Plot is not { Plan.Floors.Count: > 0 } plot)
        {
            if (done.Exception is { } e) GD.PushWarning($"Route plotter: {e.GetBaseException().Message}");
            _name.Text = _plot is null ? "No dungeon" : Title(_plot.Landblock);
            _status.Text = then is null ? "This place has no rooms to draw." : "That route isn't in a dungeon. The plotter draws dungeons only.";
            return;
        }
        // One found by its route may be a dungeon already drawn on: that drawing stays, and is asked about.
        if (_plotted.TryGetValue(plot.Landblock, out var known)) plot = known;
        _plotted[plot.Landblock] = _plot = plot;
        plot.FollowRooms = _follow;
        _name.Text = Title(plot.Landblock);
        _canvas.Show(plot, done.Result.Marks);
        if (then is { } t)
        {
            if (plot is { Dirty: true, Route.Count: > 0 }) _status.Text = "What you drew here isn't saved. Save or clear it, then open the route again.";
            else Take(t.Item1, t.Item2);
        }
        if (_canvas.Player is { } you && you.Cell >> 16 == plot.Landblock && plot.Route.Count == 0) _canvas.FloorHeight = you.Local.Z;
        FillChoices();
        _shownPick = -2;
        Refresh();
        ShowFloor();
    }

    private static string Title(uint landblock) => DungeonNames.For(landblock) is { Length: > 0 } name ? name : $"Dungeon {landblock:X4}";

    private void Take(NavRoute route, NavType type)
    {
        _plot!.Open(route, type);
        _fileName.Text = route.Name;
        _type.Drop.Select((int)type);
        _shownPick = -2;
        if (_plot.Route.Waypoints.FirstOrDefault(_plot.IsHere) is { } first) _canvas.FloorHeight = first.Z;
    }

    /// <summary>LifeTank's own route, the saved ones and the .nav files that run through this dungeon.</summary>
    private void FillChoices()
    {
        _choices.Clear();
        _open.Drop.Clear();
        _open.Drop.AddItem("A route...");
        if (_plot is not { } plot) return;
        void Offer(string label, NavRoute route, NavType type)
        {
            if (!plot.Holds(route)) return;
            _open.Drop.AddItem(label);
            _choices.Add(() => (route, type));
        }
        if (Driver?.Engine.TryModule<NavModule>() is { } nav)
        {
            Offer("LifeTank's now: " + nav.Route.Name, nav.Route.Clone(), nav.Settings.NavType);
            foreach (string name in NavRouteFiles.List())
                if (NavRouteFiles.Load(name) is { } saved) Offer(name, saved, saved.StartAtFirst ? NavType.Normal : nav.Settings.NavType);
            foreach (var file in NavRouteFiles.ScanVTank(nav.Settings.VTankFolder) ?? [])
                if (file.Nav is { Type: not VTankNavType.Follow } read)
                {
                    var route = read.ToNavRoute(System.IO.Path.GetFileName(file.Name), out var type);
                    Offer(file.Label + ".nav", route, type);
                }
        }
        _open.Drop.Disabled = _choices.Count == 0;
        if (_choices.Count == 0) _open.Drop.SetItemText(0, "No routes in here yet");
        _open.Drop.Select(0);
    }

    private void OpenChoice(int index)
    {
        if (index < 1 || index > _choices.Count || _plot is not { } plot || _choices[index - 1]() is not { } picked) return;
        if (plot is { Dirty: true, Route.Count: > 0 } && _sureOf != index)
        {
            _sureOf = index; // picking it again drops the drawing
            _open.Drop.Select(0);
            _status.Text = "What you drew isn't saved. Pick the route again to drop it.";
            return;
        }
        _sureOf = -1;
        Take(picked.Route, picked.Type);
        Refresh();
    }

    // ------------------------------------------------------------------ the route

    private void Refresh()
    {
        if (_plot is not { } plot) return;
        _canvas.QueueRedraw();
        _table.Clear();
        for (int i = 0; i < plot.Route.Count; i++)
        {
            var w = plot.Route.Waypoints[i];
            var (leg, colour) = plot.Legs[i] switch
            {
                PlotLeg.Blocked => ("blocked", MenuKit.Warning), PlotLeg.Drop => ("drop", MenuKit.Warning), _ => ("", MenuKit.Muted),
            };
            string there = w.KindText.Length > 0 ? w.KindText : plot.IsHere(w) ? $"Walk, {w.Z:0} m" : "Elsewhere";
            _table.Add(i, ((i + 1).ToString(CultureInfo.InvariantCulture), MenuKit.Muted), (there, null), (leg, colour));
        }
        _table.Select(plot.Selected);
        if (plot.Selected >= 0) Callable.From(() => { if (_plot is { Selected: >= 0 } p) _table.Scroll.ScrollVertical = Math.Max(0, p.Selected * _table.RowHeight - (int)_table.Scroll.Size.Y / 2); }).CallDeferred();
        if (_type.Drop.Selected != (int)plot.Type) _type.Drop.Select((int)plot.Type);
        _undo.Disabled = !plot.CanUndo;
        _remove.Disabled = plot.Selected < 0;
        _use.Disabled = Driver is null || plot.Route.Count == 0;
        _go.Disabled = _stop.Disabled = Navigate is null;
        _goWalk.Disabled = Navigate is null || Driver is null || plot.Route.Count == 0;
        ShowPicked(plot);
        Say("");
    }

    private void ShowPicked(RoutePlotter plot)
    {
        _kind.Visible = _what.Visible = plot.Current is not null;
        if (plot.Current is not { } w) { _shownPick = -1; return; }
        int kind = Array.FindIndex(Kinds, k => k.Kind == w.Kind);
        _kind.Drop.Clear();
        for (int i = 0; i < Kinds.Length; i++) _kind.Drop.AddItem(Kinds[i].Text, i);
        if (kind < 0) { _kind.Drop.AddItem(w.KindText, Kinds.Length); _kind.Drop.Select(Kinds.Length); } // a jump or vendor from a file: kept
        else _kind.Drop.Select(kind);
        _what.Visible = kind >= 0 && Kinds[kind].Field.Length > 0;
        if (kind < 0) return;
        _what.PlaceholderText = Kinds[kind].Field;
        _what.TooltipText = w.Kind is NavWaypointKind.Portal or NavWaypointKind.NpcTalk ? "Put the waypoint right beside it: VirindiTank looks within 2.5 m" : "";
        if (_what.HasFocus() && _shownPick == plot.Selected) return;
        _shownPick = plot.Selected;
        _what.Text = w.Kind switch
        {
            NavWaypointKind.Pause => w.Pause.ToString("0.##", CultureInfo.InvariantCulture),
            NavWaypointKind.Chat => w.Text,
            NavWaypointKind.Recall => w.SpellId == 0 ? "" : w.SpellId.ToString(CultureInfo.InvariantCulture),
            _ => w.Target,
        };
    }

    private void SetKind(int index)
    {
        if (index >= Kinds.Length || _plot is not { Current: { } now } plot || now.Kind == Kinds[index].Kind) return;
        plot.Edit(w =>
        {
            var plain = NavWaypoint.At(w.Position, "");
            (w.Kind, w.Name, w.Target, w.Text, w.SpellId, w.VTankTarget, w.ObjectClass, w.Pause) =
                (Kinds[index].Kind, plain.Name, "", "", 0, null, 0, Kinds[index].Kind == NavWaypointKind.Pause ? 5 : 0);
        });
        _shownPick = -2;
        Refresh();
        if (_what.Visible) _what.GrabFocus();
    }

    /// <summary>Takes what was typed for the waypoint it was typed for.</summary>
    private void TakeWhat()
    {
        if (_plot is not { Current: { } now } plot || _shownPick != plot.Selected || !_what.Visible) return;
        string text = _what.Text.Trim();
        switch (now.Kind)
        {
            case NavWaypointKind.Pause when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double s) && s is >= 0 and <= 3600:
                if (s != now.Pause) plot.Edit(w => w.Pause = s);
                break;
            case NavWaypointKind.Recall when uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id):
                if (id != now.SpellId) plot.Edit(w => w.SpellId = id);
                break;
            case NavWaypointKind.Chat when text != now.Text: plot.Edit(w => w.Text = text); break;
            case NavWaypointKind.Portal or NavWaypointKind.NpcTalk when text != now.Target:
                plot.Edit(w => (w.Target, w.VTankTarget) = (text, null));
                break;
            default: return;
        }
        Refresh();
    }

    private void ShowFloor()
    {
        int i = _canvas.FloorIndex, n = _canvas.Floors.Count;
        _floor.Text = i < 0 ? "" : $"Floor {i + 1} of {n}, height {_canvas.FloorHeight:0} m";
        _floorUp.Disabled = i < 0 || i >= n - 1;
        _floorDown.Disabled = i <= 0;
    }

    // ------------------------------------------------------------------ keeping it

    /// <summary>The route ready to keep, or null with the reason said.</summary>
    private NavRoute? Finished()
    {
        TakeWhat();
        if (_plot is not { Route.Count: > 0 } plot) { _status.Text = "There is nothing drawn yet."; return null; }
        for (int i = 0; i < plot.Route.Count; i++)
            if (plot.Route.Waypoints[i] is var w && (w.Kind is NavWaypointKind.Portal or NavWaypointKind.NpcTalk && w.Target.Length == 0
                || w.Kind == NavWaypointKind.Chat && w.Text.Length == 0 || w.Kind == NavWaypointKind.Recall && w.SpellId == 0))
            {
                plot.Select(i);
                Refresh();
                _status.Text = $"Waypoint {i + 1} needs {(w.Kind == NavWaypointKind.Chat ? "something to say" : w.Kind == NavWaypointKind.Recall ? "a spell id" : "a name")} first.";
                return null;
            }
        var route = plot.Route.Clone();
        route.Name = _fileName.Text.Trim() is { Length: > 0 } name ? name : _name.Text;
        route.StartAtFirst = plot.Type == NavType.Normal;
        _fileName.Text = route.Name;
        return route;
    }

    private string Warned(string text) => _plot!.Legs.Contains(PlotLeg.Blocked) ? text + " It has a blocked leg, marked red." : text;

    private int _overwrite; // Save pressed twice for the same name

    private void Save()
    {
        if (Finished() is not { } route) return;
        int key = route.Name.ToLowerInvariant().GetHashCode();
        if (NavRouteFiles.Exists(route.Name) && _plot!.Route.Name != route.Name && _overwrite != key)
        {
            _overwrite = key;
            _status.Text = $"There is a route named {route.Name} already. Press Save again to replace it.";
            return;
        }
        _overwrite = 0;
        if (!NavRouteFiles.Save(route)) { _status.Text = "The route could not be saved."; return; }
        _plot!.Route.Name = route.Name;
        _plot.Saved();
        FillChoices();
        _status.Text = Warned($"Saved. {route.Name} is on LifeTank's Nav page, under Saved routes.");
    }

    private void SaveNav()
    {
        if (Finished() is not { } route) return;
        string folder = Driver?.Engine.TryModule<NavModule>()?.Settings.VTankFolder is { Length: > 0 } vt && System.IO.Directory.Exists(vt)
            ? vt : System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);
        string text = VTankNav.FromRoute(route, _plot!.Type).Write();
        var plot = _plot;
        // Windows' own dialog: the player says where it goes, and is asked before a file is replaced.
        var error = DisplayServer.FileDialogShow("Save the route for VirindiTank", folder, NavRoute.FileName(route.Name) + ".nav", false,
            DisplayServer.FileDialogMode.SaveFile, ["*.nav;VirindiTank route"], Callable.From((bool ok, string[] paths, int _) =>
            {
                if (ok && paths.Length > 0) Write(paths[0], text, plot);
            }));
        if (error != Error.Ok) _status.Text = "The save window could not be opened.";
    }

    public void Write(string path, string text, RoutePlotter plot)
    {
        if (!path.EndsWith(".nav", StringComparison.OrdinalIgnoreCase)) path += ".nav";
        try
        {
            System.IO.File.WriteAllText(path, text, new System.Text.UTF8Encoding(false));
            plot.Saved();
            FillChoices();
            _status.Text = Warned($"Saved {System.IO.Path.GetFileName(path)}.");
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { _status.Text = $"Not saved: {e.Message}"; }
    }

    // ------------------------------------------------------------------ going there

    /// <summary>What to tell RynthNav for the dungeon shown: its entrance, else its name; null (said) when neither is known.</summary>
    private string? Destination()
    {
        if (_plot is not { } plot) return null;
        if (EntranceOf?.Invoke(plot.Landblock) is { } entrance) return entrance.TravelTarget;
        if (DungeonNames.For(plot.Landblock) is { Length: > 0 } name) return name;
        _status.Text = "No way into this dungeon is known, so RynthNav can't be sent there.";
        return null;
    }

    private void GoThere()
    {
        if (Destination() is not { } place) return;
        _status.Text = Navigate?.Invoke("go " + place) == true ? $"RynthNav: go {place}" : "RynthNav is not running.";
    }

    /// <summary>LifeTank's own "travel, then hunt" with this route, which it loads by name on arrival: so it is saved first.</summary>
    private void GoThenWalk()
    {
        if (Driver is not { } driver || driver.Engine.TryModule<TravelModule>() is not { } travel || Destination() is not { } place) return;
        if (driver.Host.Travel is not { Available: true }) { _status.Text = "RynthNav is not running."; return; }
        if (Finished() is not { } route) return;
        bool Kept() => _plot is { Dirty: false } p && p.Route.Name == route.Name && NavRouteFiles.Exists(route.Name);
        if (!Kept()) Save();
        if (!Kept()) return; // Save said why
        if (travel.Start(driver.Engine.Context, place, route.Name) is { } why) { _status.Text = why; return; }
        if (driver.Engine.TryModule<NavModule>() is { } nav) nav.Settings.NavType = _plot!.Type;
        driver.Save();
        _status.Text = Warned($"Going to {place}, then walking {route.Name}.");
    }

    private void StopTrip()
    {
        if (Driver is { } driver && driver.Engine.TryModule<TravelModule>() is { Trip: not TravelModule.Phase.None } travel)
        {
            travel.Cancel(driver.Engine.Context, "asked to");
            driver.Engine.Stop(); // it was started for the trip: don't hunt halfway there
        }
        else if (Navigate?.Invoke("stop") != true) { _status.Text = "RynthNav is not running."; return; }
        _status.Text = "Trip stopped.";
    }

    private void Use()
    {
        if (Driver is not { } driver || driver.Engine.TryModule<NavModule>() is not { } nav || Finished() is not { } route) return;
        nav.StopRecording();
        nav.Settings.NavType = _plot!.Type;
        nav.SetRoute(route);
        driver.Save();
        _status.Text = Warned($"{route.Name} is LifeTank's route now" + (nav.Settings.EnableNav ? ", and it walks it while the macro runs." : ". Navigation is off: turn it on on the Nav page to walk it."));
    }
}
