using System.Globalization;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Nav;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// The Nav page (LifeTank's Nav tab and route editor, clsUIMacro + clsNavEditor): the saved
/// routes, the route's waypoints with add / record / remove, how it is travelled, start and stop,
/// and sticky and follow. The right side switches to VirindiTank's routes: the .nav files in its
/// folder (only read, never written), to import into the route.
/// </summary>
public partial class NavPage : LifeTankPage
{
    public override string Title => "Nav";
    public override int Order => 50;

    private NavModule _nav = null!;
    private StickNavModule _stick = null!;
    private FollowNavModule _follow = null!;
    private MenuChoice _routes = null!;
    private LineEdit _routeName = null!, _wpName = null!, _spell = null!, _followName = null!;
    private CheckBox _enableNav = null!, _enableSticky = null!, _enableFollow = null!;
    private Button _record = null!;
    private Label _status = null!, _routeTitle = null!;
    private MenuTable _table = null!;
    private bool _routeDirty = true;
    private int _shownIndex = -2;
    private List<string> _routeFiles = new();
    private MenuChoice _type = null!;
    private VBoxContainer _waypointsPanel = null!, _vtankPanel = null!;
    private LineEdit _vtFolder = null!, _vtFilter = null!;
    private MenuTable _vtTable = null!;
    private Label _vtStatus = null!, _vtCount = null!;
    private List<NavRouteFiles.VTankRouteFile>? _vtFiles;

    private void MarkRouteDirty() => _routeDirty = true;

    protected override void Build(Control content)
    {
        if (_nav is not null) _nav.RouteChanged -= MarkRouteDirty;
        _nav = Engine.Module<NavModule>();
        _stick = Engine.Module<StickNavModule>();
        _follow = Engine.Module<FollowNavModule>();
        _nav.RouteChanged += MarkRouteDirty;
        Hud.Minimap.RouteSource = RouteOnRadar;
        if (_nav.Route.Count == 0 && OS.GetCmdlineUserArgs().Contains("--lifetank-preview")) _nav.Settings.Route = SampleRoute();

        var columns = new HBoxContainer();
        columns.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        columns.AddThemeConstantOverride("separation", 24);
        content.AddChild(columns);

        // ---------------------------------------------------------------- left: route and travel
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(350, 0), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
        columns.AddChild(scroll);
        var left = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        left.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(left);

        left.AddChild(MenuKit.Heading("Route"));
        _routes = new MenuChoice("Saved routes", [], 0, 190);
        _routes.Drop.ItemSelected += i => LoadRoute((int)i);
        left.AddChild(_routes);
        var nameRow = Row(left);
        nameRow.AddChild(_routeName = MenuKit.Field("Route name", 150, 40));
        _routeName.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        nameRow.AddChild(MenuKit.Button("New", NewRoute, min: 70));
        nameRow.AddChild(MenuKit.Button("Save", SaveRoute, min: 70));

        _type = new MenuChoice("Nav type", ["Normal (once)", "Loop", "Reverse (back and forth)"], (int)_nav.Settings.NavType, 190);
        _type.Drop.ItemSelected += i => { _nav.Settings.NavType = (NavType)(int)i; Changed(); };
        left.AddChild(_type);
        left.AddChild(_enableNav = MenuKit.Check("Enable navigation", _nav.Settings.EnableNav, on => { _nav.SetEnableNav(on); Changed(); Refresh(); }));
        var go = Row(left);
        go.AddChild(MenuKit.Button("Go", StartRoute, min: 90));
        go.AddChild(MenuKit.Button("Stop", StopRoute, min: 90));
        go.AddChild(MenuKit.Button("Restart", () => { _nav.Restart(); Refresh(); }, min: 90));
        left.AddChild(_status = MenuKit.Text("", MenuKit.Gold));
        _status.ClipText = true;

        left.AddChild(Slider("Waypoint radius", 0.5, 10, 0.5, _nav.Settings.WaypointHitRadius, v => $"{v:0.0} m", v => _nav.Settings.WaypointHitRadius = (float)v));
        left.AddChild(Slider("Wait at each waypoint", 0, 30, 1, _nav.Settings.WaypointDelay, v => v == 0 ? "No" : $"{v:0} s", v => _nav.Settings.WaypointDelay = v));
        left.AddChild(Slider("Record a waypoint every", 2, 50, 1, _nav.Settings.RecordDistance, v => $"{v:0} m", v => _nav.Settings.RecordDistance = (float)v));
        var round = MenuKit.Check("Walk round walls", _nav.Settings.UseNavMesh, on => { _nav.Settings.UseNavMesh = on; Changed(); });
        round.TooltipText = "When the straight way to a waypoint is blocked, or the walk gets stuck, find a way round: indoors (dungeons, buildings) "
            + "through the game's own rooms and doorways; outdoors on RynthNav's walking maps (its NavData tiles in Virindi's rynth/navdata folder). "
            + "Off: straight at each waypoint.";
        left.AddChild(round);
        left.AddChild(MenuKit.Check("Route before combat and loot", _nav.Settings.NavPriorityBoost,
            on => { _nav.Settings.NavPriorityBoost = on; Changed(); }));
        var doors = MenuKit.Check("Open doors on route", _nav.Settings.OpenDoors, on => { _nav.Settings.OpenDoors = on; Changed(); });
        doors.TooltipText = "Use closed, unlocked doors directly ahead on walking segments. Scripted waypoint actions keep control.";
        left.AddChild(doors);
        left.AddChild(Slider("Door range", 0.5, 10, 0.5, _nav.Settings.DoorOpenRange, v => $"{v:0.0} m", v => _nav.Settings.DoorOpenRange = v));

        left.AddChild(MenuKit.Heading("Sticky and follow"));
        var sticky = Row(left);
        sticky.AddChild(_enableSticky = MenuKit.Check("Sticky", _nav.Settings.EnableSticky, on =>
        {
            if (on && _stick.Anchor is null) _stick.SetSticky(Engine.Context); else if (on) _nav.SetEnableSticky(true); else _stick.SetStickyOff(Engine.Context);
            Changed(); Refresh();
        }));
        _enableSticky.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        sticky.AddChild(MenuKit.Button("Set sticky here", () => { _stick.SetSticky(Engine.Context); Changed(); Refresh(); }, min: 150));
        var follow = Row(left);
        follow.AddChild(_enableFollow = MenuKit.Check("Follow", _nav.Settings.EnableFollow, on =>
        {
            if (on) _follow.SetFollow(Engine.Context, _followName.Text.Length > 0 ? _followName.Text : _nav.Settings.FollowName); else _follow.SetFollowOff(Engine.Context);
            Changed(); Refresh();
        }));
        follow.AddChild(_followName = MenuKit.Field("Player name", 0, 40));
        _followName.Text = _nav.Settings.FollowName;
        _followName.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _followName.TextSubmitted += t => { _follow.SetFollow(Engine.Context, t); Changed(); Refresh(); };
        left.AddChild(MenuKit.Check("Follow even when there are monsters to fight", _nav.Settings.NoCombatFollow, on => { _nav.Settings.NoCombatFollow = on; Changed(); }));

        // ---------------------------------------------------------------- right: waypoints (or VirindiTank's routes)
        _waypointsPanel = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _waypointsPanel.AddThemeConstantOverride("separation", 8);
        columns.AddChild(_waypointsPanel);
        _vtankPanel = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _vtankPanel.AddThemeConstantOverride("separation", 8);
        columns.AddChild(_vtankPanel);
        var right = _waypointsPanel;
        var head = Row(right);
        var heading = MenuKit.Heading("Waypoints");
        heading.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(heading);
        head.AddChild(MenuKit.Button("VTank routes", () => ShowVTank(true), min: 130, low: true));
        right.AddChild(_routeTitle = MenuKit.Text("", MenuKit.Muted));
        _table = new MenuTable(("#", 36), ("Name", 150), ("Coordinates", 150), ("Action", 0)) { SizeFlagsVertical = SizeFlags.ExpandFill };
        right.AddChild(_table);

        var add = Row(right);
        add.AddChild(_wpName = MenuKit.Field("Waypoint name", 0, 40));
        _wpName.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        add.AddChild(MenuKit.Button("Add here", () => { _nav.AddCurrentPosition(Driver.Host, _wpName.Text); _wpName.Text = ""; Changed(); }, min: 100));
        add.AddChild(_record = MenuKit.Button("Record", ToggleRecording, min: 100));

        var edit = Row(right);
        edit.AddChild(MenuKit.Button("Remove", () => { if (_table.SelectedTag is int i) { _nav.RemoveAt(i); Changed(); } }, min: 90));
        edit.AddChild(MenuKit.Button("Go to", () => { if (_table.SelectedTag is int i) { _nav.GoTo(i); Refresh(); } }, min: 80));
        edit.AddChild(MenuKit.Button("Reverse", () => { _nav.Route.Reverse(); _nav.Restart(); _routeDirty = true; Changed(); }, min: 90));
        edit.AddChild(MenuKit.Button("Clear", () => { _nav.ClearRoute(); Changed(); }, min: 80));

        var special = Row(right);
        special.AddChild(MenuKit.Button("Add portal", () =>
        {
            if (_nav.AddPortal(Driver.Host) is null) Driver.Host.Notify("No portal within 10 m.");
            else Changed();
        }, min: 110));
        special.AddChild(_spell = MenuKit.Field("Recall spell id", 0, 6));
        _spell.Text = "2645";
        _spell.TooltipText = "2645 Portal Recall, 1635 Lifestone Recall";
        _spell.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        special.AddChild(MenuKit.Button("Add recall", () =>
        {
            if (uint.TryParse(_spell.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id) && _nav.AddRecall(Driver.Host, id) is not null) Changed();
        }, min: 110));

        BuildVTank(_vtankPanel);
        RefreshRouteFiles();
        Refresh();
        if (OS.GetCmdlineUserArgs().Contains("--nav-vtank")) ShowVTank(true);
    }

    // ------------------------------------------------------------------ VirindiTank routes

    private void BuildVTank(VBoxContainer panel)
    {
        var head = Row(panel);
        var heading = MenuKit.Heading("VTank routes");
        heading.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(heading);
        head.AddChild(MenuKit.Button("Waypoints", () => ShowVTank(false), min: 130, low: true));
        panel.AddChild(MenuKit.Text("VirindiTank's .nav files, read from its folder (never changed there).", MenuKit.Muted));

        var folder = Row(panel);
        folder.AddChild(_vtFolder = MenuKit.Field("VirindiTank folder"));
        _vtFolder.Text = _nav.Settings.VTankFolder;
        _vtFolder.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _vtFolder.TextSubmitted += _ => SetVTankFolder(_vtFolder.Text);
        folder.AddChild(MenuKit.Button("Set", () => SetVTankFolder(_vtFolder.Text), min: 64));
        folder.AddChild(MenuKit.Button("Default", () => SetVTankFolder(NavSettings.DefaultVTankFolder), min: 90));

        var filter = Row(panel);
        filter.AddChild(_vtFilter = MenuKit.Field("Filter by name", 0, 60));
        _vtFilter.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _vtFilter.TextChanged += _ => RefreshVTankTable();
        filter.AddChild(_vtCount = MenuKit.Text("", MenuKit.Muted));

        _vtTable = new MenuTable(("Type", 84), ("Points", 70), ("Route", 0)) { SizeFlagsVertical = SizeFlags.ExpandFill };
        _vtTable.Selected += _ => ShowSelectedVTank();
        panel.AddChild(_vtTable);

        var actions = Row(panel);
        actions.AddChild(MenuKit.Button("Import", () => ImportVTank(false), min: 100));
        actions.AddChild(MenuKit.Button("Import and go", () => ImportVTank(true), min: 140));
        actions.AddChild(MenuKit.Button("Rescan", ScanVTank, min: 90));
        panel.AddChild(_vtStatus = MenuKit.Text("", MenuKit.Muted));
        _vtStatus.ClipText = true;
    }

    private void ShowVTank(bool on)
    {
        _vtankPanel.Visible = on;
        _waypointsPanel.Visible = !on;
        if (on && _vtFiles is null) ScanVTank();
    }

    private void SetVTankFolder(string folder)
    {
        folder = folder.Trim().Trim('"');
        _nav.Settings.VTankFolder = folder.Length > 0 ? folder : NavSettings.DefaultVTankFolder;
        _vtFolder.Text = _nav.Settings.VTankFolder;
        Changed();
        ScanVTank();
    }

    private void ScanVTank()
    {
        _vtFiles = NavRouteFiles.ScanVTank(_nav.Settings.VTankFolder);
        if (_vtFiles is null) Status($"No folder {_nav.Settings.VTankFolder}", MenuKit.Warning);
        else
        {
            int bad = _vtFiles.Count(f => f.Nav is null);
            Status(bad == 0 ? $"{_vtFiles.Count} routes found." : $"{_vtFiles.Count} routes found; {bad} couldn't be read.", bad == 0 ? MenuKit.Muted : MenuKit.Warning);
        }
        RefreshVTankTable();
    }

    private void RefreshVTankTable()
    {
        var selected = _vtTable.SelectedTag;
        _vtTable.Clear();
        string filter = _vtFilter.Text.Trim();
        int shown = 0;
        foreach (var f in _vtFiles ?? [])
        {
            if (filter.Length > 0 && !f.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            shown++;
            if (f.Nav is not { } nav)
            {
                _vtTable.Add(f, ("Error", MenuKit.Warning), ("", null), (f.Name, MenuKit.Disabled));
                continue;
            }
            string points = nav.Type == AcClient.Core.Automation.VTank.VTankNavType.Follow ? "-" : nav.Points.Count.ToString(CultureInfo.InvariantCulture);
            _vtTable.Add(f, (nav.Type.ToString(), MenuKit.Muted), (points, MenuKit.Muted), (f.Name, null));
        }
        _vtCount.Text = _vtFiles is null ? "" : filter.Length > 0 ? $"{shown} of {_vtFiles.Count}" : $"{_vtFiles.Count}";
        if (selected is not null) _vtTable.Select(selected);
    }

    private void ShowSelectedVTank()
    {
        if (_vtTable.SelectedTag is not NavRouteFiles.VTankRouteFile f) return;
        if (f.Nav is null) { Status($"{f.Name}: {f.Error}", MenuKit.Warning); return; }
        var kinds = f.Nav.Points.GroupBy(p => p.Type).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} {g.Key}");
        Status(f.Nav.Type == AcClient.Core.Automation.VTank.VTankNavType.Follow ? $"{f.Name}: follows {f.Nav.FollowName}" : $"{f.Name}: " + string.Join(", ", kinds), MenuKit.Muted);
    }

    private void ImportVTank(bool go)
    {
        if (_vtTable.SelectedTag is not NavRouteFiles.VTankRouteFile f) { Status("Pick a route first.", MenuKit.Warning); return; }
        if (f.Nav is null) { Status($"{f.Name}: {f.Error}", MenuKit.Warning); return; }
        string line = _nav.Import(f.Nav, f.Name, enable: false);
        Engine.Log("Nav", line);
        Status(line, MenuKit.Value);
        _followName.Text = _nav.Settings.FollowName;
        if (go)
        {
            if (f.Nav.Type == AcClient.Core.Automation.VTank.VTankNavType.Follow) _follow.SetFollow(Engine.Context, f.Nav.FollowName);
            else StartRoute();
        }
        _routeDirty = true;
        RefreshRouteFiles();
        Changed();
        Refresh();
    }

    private void Status(string text, Color colour)
    {
        _vtStatus.Text = text;
        _vtStatus.AddThemeColorOverride("font_color", colour);
    }

    // ------------------------------------------------------------------ actions

    private void LoadRoute(int index)
    {
        if (index < 0 || index >= _routeFiles.Count) return;
        var route = NavRouteFiles.Load(_routeFiles[index]);
        if (route is null) { Driver.Host.Notify("Couldn't read route " + _routeFiles[index]); RefreshRouteFiles(); return; }
        _nav.SetRoute(route);
        Engine.Log("Nav", $"Loaded route {route.Name} ({route.Count} waypoints)");
        Changed();
    }

    private void NewRoute()
    {
        string name = _routeName.Text.Trim();
        if (name.Length == 0) { Driver.Host.Notify("Enter a route name first."); return; }
        _nav.StopRecording();
        _nav.SetRoute(new NavRoute { Name = name });
        NavRouteFiles.Save(_nav.Route);
        _routeName.Text = "";
        RefreshRouteFiles();
        Changed();
    }

    /// <summary>Saves the route under its name, or as the name typed (LifeTank's Save / Save As).</summary>
    private void SaveRoute()
    {
        string name = _routeName.Text.Trim();
        if (name.Length > 0) _nav.Route.Name = name;
        if (NavRouteFiles.Save(_nav.Route)) Engine.Log("Nav", $"Route {_nav.Route.Name} saved");
        _routeName.Text = "";
        RefreshRouteFiles();
        _routeDirty = true;
        Changed();
    }

    private void StartRoute()
    {
        _nav.StopRecording();
        _nav.SetEnableNav(true);
        if (!Engine.Running) Engine.Start(); else if (Engine.Paused) Engine.Resume();
        Changed();
        Refresh();
    }

    private void StopRoute()
    {
        _nav.SetEnableNav(false);
        Driver.Host.Steering.Stop();
        Changed();
        Refresh();
    }

    private void ToggleRecording()
    {
        if (_nav.Recording) _nav.StopRecording(); else _nav.StartRecording(Driver.Host);
        Changed();
        Refresh();
    }

    // ------------------------------------------------------------------ refresh

    private void RefreshRouteFiles()
    {
        _routeFiles = NavRouteFiles.List();
        var drop = _routes.Drop;
        drop.Clear();
        foreach (var name in _routeFiles) drop.AddItem(name);
        int current = _routeFiles.FindIndex(n => n.Equals(NavRoute.FileName(_nav.Route.Name), StringComparison.OrdinalIgnoreCase));
        drop.Selected = current;
        drop.Disabled = _routeFiles.Count == 0;
        if (_routeFiles.Count == 0) drop.Text = "No saved routes";
    }

    public override void Refresh()
    {
        var s = _nav.Settings;
        _enableNav.SetPressedNoSignal(s.EnableNav);
        _enableSticky.SetPressedNoSignal(s.EnableSticky);
        _enableFollow.SetPressedNoSignal(s.EnableFollow);
        if (_type.Drop.Selected != (int)s.NavType) _type.Drop.Select((int)s.NavType);
        _record.Text = _nav.Recording ? "Stop rec." : "Record";
        _status.Text = Status();

        if (_routeDirty || _shownIndex != _nav.CurrentIndex) RefreshTable();
    }

    private string Status()
    {
        var s = _nav.Settings;
        var here = Driver.Host.NavPosition;
        if (_nav.Recording) return $"Recording: {_nav.Route.Count} waypoints";
        if (s.EnableSticky)
            return _stick.Anchor is { } a ? $"Sticky at {NavGeometry.Coords(a)}" + (here is { } h ? $", {NavGeometry.Distance2D(h, a):0.0} m away" : "") : "Sticky: no point set";
        if (s.EnableFollow) return $"Following {s.FollowName}" + (Engine.State == MacroState.FollowNav ? " (moving)" : "");
        if (!s.EnableNav) return "Navigation off";
        if (!Engine.Running) return "Navigation on: start the macro to walk";
        if (_nav.Current is { } wp)
            return $"{(Engine.State == MacroState.Nav ? "Heading for" : "Next")}: {wp.Name}" + (here is { } p ? $", {NavGeometry.Distance2D(p, wp.Position):0} m" : "");
        return "Navigation on";
    }

    private void RefreshTable()
    {
        _routeDirty = false;
        _shownIndex = _nav.CurrentIndex;
        var selected = _table.SelectedTag;
        _table.Clear();
        var route = _nav.Route;
        _routeTitle.Text = $"{route.Name}: {route.Count} waypoint{(route.Count == 1 ? "" : "s")}";
        for (int i = 0; i < route.Count; i++)
        {
            var wp = route.Waypoints[i];
            Color? colour = i == _nav.CurrentIndex ? MenuKit.Value : null;
            _table.Add(i, ((i + 1).ToString(), MenuKit.Muted), (wp.Name, colour), (wp.Coords, colour), (wp.KindText, MenuKit.Muted));
        }
        if (selected is int sel && sel < route.Count) _table.Select(sel);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The route for the radar, while it is being walked or recorded.</summary>
    private (IReadOnlyList<Vector2> Points, int Next)? RouteOnRadar()
    {
        if (!IsInstanceValid(this) || !(_nav.Settings.EnableNav || _nav.Recording) || _nav.Route.Count == 0) return null;
        var points = new List<Vector2>(_nav.Route.Count);
        foreach (var wp in _nav.Route.Waypoints)
        {
            var g = wp.Position.Global;
            points.Add(new Vector2(g.X, g.Y));
        }
        return (points, _nav.CurrentIndex);
    }

    private static HBoxContainer Row(Control parent)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        parent.AddChild(row);
        return row;
    }

    private MenuSlider Slider(string label, double min, double max, double step, double value, Func<double, string> format, Action<double> set)
    {
        var slider = new MenuSlider(label, min, max, step, value, format);
        slider.Slider.ValueChanged += v => { set(v); Changed(); };
        return slider;
    }

    /// <summary>A route to look at in the preview (offline there is no position to record).</summary>
    private static NavRoute SampleRoute()
    {
        var route = new NavRoute { Name = "Holtburg hills" };
        var start = new AcClient.Core.World.Position(0xA9B40019, new System.Numerics.Vector3(84, 108, 42), System.Numerics.Quaternion.Identity);
        for (int i = 0; i < 7; i++) route.Add(NavGeometry.Move(start, i * 0.7f, 30 + i * 12));
        route.Waypoints[3].Pause = 5;
        var portal = route.Add(NavGeometry.Move(start, 2, 120), "Portal: Town Network");
        portal.Kind = NavWaypointKind.Portal;
        portal.Target = "Town Network";
        var recall = route.Add(NavGeometry.Move(start, 3, 130), "Recall home");
        recall.Kind = NavWaypointKind.Recall;
        recall.SpellId = 1635;
        return route;
    }
}
