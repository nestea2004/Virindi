using AcClient.Core.Automation.Nav;
using AcClient.Core.Dat;
using AcClient.Core.World.Map;
using Godot;
using Virindi.Ui.Options;
using AcVector3 = System.Numerics.Vector3;

namespace Virindi.Ui.Map;

/// <summary>
/// The map of Dereth, in three dimensions and drawn from the game's own files: the land with its
/// trees and buildings seen at a slant, from above, or freely (<see cref="AtlasWorld"/>), with towns,
/// dungeons, portals, lifestones, vendors and people named on it. At the left a search (a name,
/// coordinates or a map link), the lists and what is shown; over the picture its gems, and the card
/// of the place picked. Toggle with M (the HUD does this).
/// </summary>
public partial class WorldMapWindow : Control
{
    private const int TitleHeight = 46, SideWidth = 300, StatusHeight = 28, Edge = 12;

    private readonly AtlasCanvas _canvas = new();
    private readonly PlaceList _list = new();
    private readonly LineEdit _search;
    private readonly Label _status, _count, _you;
    private readonly PanelContainer _card;
    private readonly VBoxContainer _cardRows = new();
    private readonly List<(Button Button, AtlasView View)> _views = new();
    private readonly List<(Button Button, PlaceKind[] Kinds)> _tabs = new();
    private readonly OptionButton _levels;
    private readonly Control _side = new(), _frame, _gems;
    private readonly List<Action> _layout = new();
    private PlaceKind[] _tab = [PlaceKind.Town];
    private bool _dragging, _compact, _opened, _asked;
    private uint _dungeon;
    private (float Span, float X, float Y)? _pendingView;
    private Task<List<MapPlace>>? _loading;
    private StyleBox? _shadowBox, _frameBox;
    private StyleBoxTexture? _stone, _grain;

    private readonly RoutePlotPanel _plotter = new() { Visible = false };
    private readonly Button _plotHere, _back;

    public DatCollection? Dats { get; set; }

    /// <summary>LifeTank, for the routes the plotter opens and hands over.</summary>
    public Automation.BotDriver? LifeTank { set => _plotter.Driver = value; }
    public RoutePlotPanel Plotter => _plotter;

    /// <summary>Runs one of RynthNav's commands ("go 42.1N, 33.6E"); null or false when no such plugin is running.</summary>
    public Func<string, bool>? Navigate { get => _plotter.Navigate; set => _plotter.Navigate = value; }

    public WorldMapWindow()
    {
        Name = "WorldMap";
        Theme = MenuKit.Theme;
        MouseFilter = MouseFilterEnum.Stop;
        CustomMinimumSize = Size = new Vector2(1180, 760);

        var close = new AcuiButton("winbtn_close") { TooltipText = "Close (M)" };
        close.Pressed += () => Visible = false;
        AddChild(close);
        var expand = new AcuiButton("winbtn_expand") { TooltipText = "Smaller or larger" };
        expand.Pressed += () => { _compact = !_compact; Fill(); };
        AddChild(expand);
        _layout.Add(() => { close.Position = new Vector2(Size.X - 38, 12); expand.Position = new Vector2(Size.X - 66, 12); });

        // The three ways to look, in the title row.
        float x = 130;
        foreach (var (text, view, tip) in new[]
        {
            ("Isometric", AtlasView.Isometric, "Seen at a slant, like a model of the land"), ("Top-Down", AtlasView.TopDown, "Straight down, north up"),
            ("Orbit 3D", AtlasView.Orbit, "Low over the land; turn with the right mouse button"),
        })
        {
            var button = MenuKit.Button(text, () => { if (_canvas.World is { } w) { w.View = view; w.Redraw(); } MarkView(view); }, 92, low: true);
            button.ToggleMode = true;
            button.TooltipText = tip;
            button.Position = new Vector2(x, 8);
            button.Size = button.CustomMinimumSize;
            x += button.CustomMinimumSize.X + 4;
            AddChild(button);
            _views.Add((button, view));
        }
        MarkView(AtlasView.Isometric);
        // In a dungeon the map can't show you: its plan can, and a route can be drawn on it.
        AddChild(_plotHere = MenuKit.Button("Plot a Route Here", () => Plot(_dungeon), 150, low: true));
        _plotHere.TooltipText = "This dungeon's floor plan, to draw a route on";
        _plotHere.Position = new Vector2(x + 14, 8);
        _plotHere.Visible = false;
        AddChild(_back = MenuKit.Button("Back to Dereth", () => ShowPlotter(false), 130, low: true));
        _back.Position = new Vector2(220, 8);
        _back.Visible = false;

        // The left column: search, lists, layers.
        AddChild(_side);
        _search = MenuKit.Field("Search a place or coordinates", SideWidth);
        _search.ClearButtonEnabled = true;
        _search.TextChanged += _ => FillList();
        _search.TextSubmitted += _ => { Submit(); _search.ReleaseFocus(); };
        _side.AddChild(_search);
        var tabs = new HBoxContainer { Position = new Vector2(0, 38), Size = new Vector2(SideWidth, 30) };
        tabs.AddThemeConstantOverride("separation", 2);
        foreach (var (text, kinds) in new[]
        {
            ("Towns", new[] { PlaceKind.Town }), ("Dungeons", [PlaceKind.Dungeon]), ("Portals", [PlaceKind.Portal, PlaceKind.Lifestone]), ("People", [PlaceKind.Vendor, PlaceKind.Npc]),
        })
        {
            var button = MenuKit.Button(text, () => { _tab = kinds; FillList(); }, 40, low: true);
            button.ToggleMode = true;
            button.CustomMinimumSize = new Vector2(0, 30);
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            button.AddThemeFontSizeOverride("font_size", 13);
            tabs.AddChild(button);
            _tabs.Add((button, kinds));
        }
        _side.AddChild(tabs);
        _levels = new OptionButton { Position = new Vector2(0, 72), Size = new Vector2(SideWidth, 30), FocusMode = FocusModeEnum.None };
        foreach (string s in new[] { "All levels", "Up to level 50", "Level 50 to 150", "Level 150 and up", "Any level may enter" }) _levels.AddItem(s);
        _levels.ItemSelected += _ => FillList();
        _side.AddChild(_levels);
        var box = MenuKit.ListBox(2);
        box.AddThemeStyleboxOverride("panel", MenuKit.DarkListBox());
        _side.AddChild(box);
        _side.AddChild(_list);
        _count = MenuKit.Text("", MenuKit.Muted, size: 12);
        _side.AddChild(_count);
        var layers = new Control { Size = new Vector2(SideWidth, 150) };
        _side.AddChild(layers);
        var heading = MenuKit.Heading("Show");
        heading.Size = new Vector2(SideWidth, 20);
        layers.AddChild(heading);
        var checks = new (string Label, bool On, Action<bool> Set)[]
        {
            ("Towns", true, v => _canvas.SetLayer(PlaceKind.Town, v)), ("Vendors", true, v => _canvas.SetLayer(PlaceKind.Vendor, v)),
            ("Dungeons", true, v => _canvas.SetLayer(PlaceKind.Dungeon, v)), ("People", false, v => _canvas.SetLayer(PlaceKind.Npc, v)),
            ("Portals", true, v => _canvas.SetLayer(PlaceKind.Portal, v)), ("Landblock Grid", false, v => { if (_canvas.World is { } w) w.ShowGrid = v; }),
            ("Lifestones", true, v => _canvas.SetLayer(PlaceKind.Lifestone, v)), ("Height Lines", false, v => { if (_canvas.World is { } w) w.ShowContours = v; }),
            ("Trees", true, v => { if (_canvas.World is { } w) w.ShowTrees = v; }), ("Shadows", true, v => { if (_canvas.World is { } w) w.Shadows = v; }),
        };
        for (int i = 0; i < checks.Length; i++)
        {
            var check = MenuKit.Check(checks[i].Label, checks[i].On, checks[i].Set);
            check.Position = new Vector2(8 + i % 2 * 148, 28 + i / 2 * 24);
            layers.AddChild(check);
        }
        _layout.Add(() =>
        {
            _side.Position = new Vector2(Edge, TitleHeight + 6);
            float high = Size.Y - TitleHeight - 6 - StatusHeight - 8;
            float top = _levels.Visible ? 106 : 72;
            layers.Position = new Vector2(0, high - 150);
            _count.Position = new Vector2(4, high - 174);
            _count.Size = new Vector2(SideWidth - 8, 18);
            box.Position = new Vector2(0, top);
            box.Size = new Vector2(SideWidth, high - 178 - top);
            _list.Position = box.Position + new Vector2(4, 4);
            _list.Size = box.Size - new Vector2(8, 8);
        });

        // The picture, its gems and the card of the place picked.
        _frame = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        var border = new StyleBoxFlat { BgColor = Color.FromHtml("#0B1B2C"), BorderColor = Color.FromHtml("#6A4A24") };
        border.SetBorderWidthAll(2);
        _frame.AddThemeStyleboxOverride("panel", border);
        AddChild(_frame);
        AddChild(_canvas);
        _gems = new Control { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_gems);
        var gems = new (string Symbol, string Tip, Action Act)[]
        {
            ("sym_zoom_in_sm", "Zoom in", () => _canvas.World?.Zoom(0.6f)),
            ("sym_zoom_out_sm", "Zoom out", () => _canvas.World?.Zoom(1.67f)),
            ("sym_back_sm", "Turn left", () => _canvas.World?.Turn(-MathF.PI / 4, 0)),
            ("sym_forward_sm", "Turn right", () => _canvas.World?.Turn(MathF.PI / 4, 0)),
            ("sym_compass_sm", "North up", () => _canvas.World?.FaceNorth()),
            ("sym_center_on_character_sm", "Centre on your character", () => CentreOnPlayer()),
            ("sym_home_sm", "All of Dereth", () => _canvas.World?.GoTo(AtlasWorld.Half, AtlasWorld.Half, 52000)),
        };
        for (int i = 0; i < gems.Length; i++)
        {
            var gem = new GemButton(gems[i].Symbol) { TooltipText = gems[i].Tip, Position = new Vector2(0, i * 34), Size = new Vector2(28, 28) };
            gem.Pressed += gems[i].Act;
            _gems.AddChild(gem);
        }
        _card = new PanelContainer { Visible = false, CustomMinimumSize = new Vector2(280, 0) };
        _card.AddThemeStyleboxOverride("panel", Palette.ThinBox(new Color(0.05f, 0.045f, 0.04f, 0.93f), 12));
        _cardRows.AddThemeConstantOverride("separation", 5);
        _card.AddChild(_cardRows);
        // Wrapped text knows its height only once it has its width: shrink to fit after that.
        _cardRows.MinimumSizeChanged += () => _card.SetDeferred(Control.PropertyName.Size, new Vector2(280, 0));
        AddChild(_card);
        _status = MenuKit.Text("", MenuKit.Ink, size: 14);
        AddChild(_status);
        _you = MenuKit.Text("", MenuKit.Value, size: 14);
        _you.HorizontalAlignment = HorizontalAlignment.Right;
        AddChild(_you);
        _layout.Add(() =>
        {
            var at = new Vector2(Edge + SideWidth + 10, TitleHeight + 6);
            var size = Size - at - new Vector2(Edge, StatusHeight + 6);
            (_frame.Position, _frame.Size) = (at, size);
            (_canvas.Position, _canvas.Size) = (at + new Vector2(2, 2), size - new Vector2(4, 4));
            _gems.Position = new Vector2(Size.X - Edge - 42, at.Y + 14);
            _card.Position = new Vector2(Size.X - Edge - 56 - 280, at.Y + 12);
            (_status.Position, _status.Size) = (new Vector2(at.X, Size.Y - StatusHeight - 1), new Vector2(size.X * 0.68f, 20));
            (_you.Position, _you.Size) = (new Vector2(at.X + size.X * 0.68f, Size.Y - StatusHeight - 1), new Vector2(size.X * 0.32f, 20));
        });

        AddChild(_plotter);
        _layout.Add(() => (_plotter.Position, _plotter.Size) = (new Vector2(Edge, TitleHeight + 6), Size - new Vector2(2 * Edge, TitleHeight + 6 + 6)));

        _list.Picked += p => Choose(p, new AcVector3(p.Global, 0), go: true);
        _canvas.Picked += (p, at) => { if (p?.Kind == PlaceKind.Portal) Follow(p); else Choose(p, at, go: false); };
        _plotter.Canvas.Followed += FollowOut;
        _list.Opened += p => { if (p.Kind == PlaceKind.Portal) Follow(p); else OpenDungeon(p); };
        _canvas.Opened += OpenDungeon;
        _canvas.Hovered += Tell;
        Resized += Arrange;
        FillList();
        Arrange();
        WindowPlaces.Keep(this, when: () => !_compact); // compact: it opens beside another window
    }

    private void Arrange() { foreach (var place in _layout) place(); QueueRedraw(); }

    /// <summary>Fills most of the screen, or (compact) leaves room for a window beside it.</summary>
    private void Fill()
    {
        if (!IsInsideTree()) return;
        var screen = GetViewportRect().Size;
        var size = _compact ? new Vector2(Math.Min(940, screen.X), Math.Min(700, screen.Y)) : new Vector2(MathF.Round(screen.X * 0.92f), MathF.Round(screen.Y * 0.9f));
        SetAnchorsPreset(LayoutPreset.TopLeft);
        CustomMinimumSize = Vector2.Zero;
        Size = size;
        Position = ((screen - size) / 2).Round();
    }

    public override void _Ready()
    {
        VisibilityChanged += OnVisibility;
        RoutePlotPanel.Requested += PlotRoute;
        if (Visible) CallDeferred(MethodName.OnVisibility);
    }

    public override void _ExitTree() => RoutePlotPanel.Requested -= PlotRoute;

    // ------------------------------------------------------------------ the route plotter

    /// <summary>A dungeon double-clicked or shift-clicked: its floor plan, from wherever you stand.</summary>
    private void OpenDungeon(MapPlace p)
    {
        Choose(p, new AcVector3(p.Global, 0), go: false);
        if (p.Landblock != 0) Plot(p.Landblock);
        else _status.Text = $"The place list doesn't say which rooms are {p.Name}'s, so there is no map of it.";
    }

    /// <summary>A portal clicked: the map moves to where it leads, or opens the dungeon it leads into. Your character stays put.</summary>
    private void Follow(MapPlace portal)
    {
        var at = new AcVector3(portal.Global, 0);
        Choose(portal, at, go: false);
        if (portal.Exit is not { } exit) { _status.Text = $"The place list doesn't say where {portal.Name} leads."; return; }
        if (exit.Surface is not { } end) { Plot(exit.Dungeon); return; }
        _canvas.Mark(portal, end);
        Card(portal, at, away: true);
        if (_canvas.World is { } world) world.GoTo(end.Global.X, end.Global.Y, Math.Min(world.Span, 900));
    }

    /// <summary>A portal shift-clicked on a dungeon's plan.</summary>
    private void FollowOut(RoomMark portal)
    {
        if (portal.Exit is not { } exit) return;
        if (exit.Surface is not { } end) { Plot(exit.Dungeon); return; }
        string from = DungeonNames.For(portal.Cell >> 16);
        ShowPlotter(false);
        Choose(new MapPlace(PlaceKind.Town, end.ToString(), end, $"Where {portal.Name}{(from == "" ? "" : $" in {from}")} sends you.", Major: false), new AcVector3(end.Global, 0), go: true);
    }

    /// <summary>Opens a dungeon's floor plan to draw a route on.</summary>
    public void Plot(uint landblock)
    {
        ShowPlotter(true);
        _plotter.Open(landblock);
    }

    private void PlotRoute(NavRoute route, NavType type)
    {
        ShowPlotter(true);
        MoveToFront();
        if (route.Count > 0) _plotter.OpenRoute(route, type);
        else if (_dungeon != 0) _plotter.Open(_dungeon);
    }

    public void ShowPlotter(bool on)
    {
        if (on && !Visible) Toggle();
        _plotter.Dats ??= Dats;
        _plotter.EntranceOf = landblock => MapPlaces.EntranceOf(_canvas.Places, landblock, _canvas.Marked);
        _plotter.Visible = _back.Visible = on;
        foreach (var part in new Control[] { _side, _frame, _canvas, _gems, _status, _you }) part.Visible = !on;
        foreach (var (button, _) in _views) button.Visible = !on;
        _card.Visible = false;
        _plotHere.Visible = !on && _dungeon != 0;
        if (on) _canvas.World?.Rest();
        else _canvas.World?.Redraw();
        QueueRedraw();
    }

    private void OnVisibility()
    {
        if (!IsVisibleInTree())
        {
            if (Visible) return; // the whole HUD is hidden for a moment
            _canvas.World?.Rest();
            _search.ReleaseFocus();
            return;
        }
        OpenWorld();
        if (_loading is null) _canvas.World?.SetLandmarks(World.Landmarks.All(_canvas.Places)); // with those seen since
        if (!_opened) Fill();
        _opened = true;
        if (_pendingView is null && _canvas.Marked is null) CentreOnPlayer(atOnce: true);
    }

    private void OpenWorld()
    {
        if (_canvas.World is not null) return;
        Main? main = null;
        for (Node? n = this; n is not null && main is null; n = n.GetParent()) main = n as Main;
        Dats ??= main?.Dats;
        if (Dats is null) { _status.Text = "The game files are not open."; return; }
        _canvas.Open(Dats, main?.Models ?? new World.ModelCache(Dats), main?.GroundTextures, main?.Cells);
        _loading = World.Landmarks.Places();
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        TakePlaces();
        if (_pendingView is { } v && _canvas.World is { } world)
        {
            _pendingView = null;
            world.GoTo(v.X, v.Y, v.Span, atOnce: true);
        }
    }

    private void TakePlaces()
    {
        if (_loading is not { IsCompleted: true } done) return;
        _loading = null;
        if (done.IsCompletedSuccessfully) { _canvas.Places = done.Result; _canvas.World?.SetLandmarks(World.Landmarks.All(done.Result)); FillList(); NoteDungeon(); }
        else GD.PushWarning($"The map's places could not be read: {done.Exception?.GetBaseException().Message}");
    }

    /// <summary>For previews: the land and the places are there now, not in a moment.</summary>
    public void WaitForWorld()
    {
        OpenWorld();
        _canvas.World?.WaitForGround();
        try { _loading?.Wait(); } catch (AggregateException) { }
        TakePlaces();
    }

    /// <summary>For previews: types a search and presses Enter; the 3D world, to move it about.</summary>
    public void SearchFor(string text) { _search.Text = text; FillList(); Submit(); }
    public AtlasWorld? World3D => _canvas.World;
    public AtlasCanvas Canvas => _canvas;
    public PlaceList List => _list;

    /// <summary>Landblocks in view still without their trees and buildings.</summary>
    public int Waiting => _canvas.World?.Waiting ?? 0;

    public void Toggle()
    {
        if (!Visible && _asked) // last opened small, beside another window: full size again
        {
            _asked = _compact = _opened = false;
            _canvas.Mark(null);
        }
        Visible = !Visible;
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || e is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        Visible = false;
        GetViewport().SetInputAsHandled();
    }

    // ------------------------------------------------------------------ your character

    /// <summary>Moves the player marker. In a dungeon there is no spot on the map: its entrance is shown instead, when known.</summary>
    public void SetPlayerPosition(AcClient.Core.World.Position position)
    {
        _plotter.Canvas.Player = position;
        if (_plotter.IsVisibleInTree()) _plotter.Canvas.QueueRedraw();
        var g = position.Global;
        bool inside = (position.Cell & 0xFFFF) >= 0x100;
        uint block = position.Cell >> 16;
        bool dungeon = inside && (_canvas.World is { Ready3D: true } w ? w.HeightAt(g.X, g.Y) <= 0.01f : _dungeon == block);
        if (dungeon != (_dungeon != 0) || (dungeon && block != _dungeon))
        {
            _dungeon = dungeon ? block : 0;
            _plotHere.Visible = dungeon && !_plotter.Visible;
            NoteDungeon();
        }
        if (!dungeon)
        {
            bool same = _canvas.HasPlayer && (g - _canvas.Player).LengthSquared() < 0.01f && MathF.Abs(_canvas.Heading - position.Heading) < 0.01f;
            if (same) return;
            (_canvas.Player, _canvas.Heading, _canvas.HasPlayer) = (g, position.Heading, true);
            _you.Text = Visible ? $"You: {MapCoordinates.FromGlobal(g.X, g.Y)}" : _you.Text;
            if (Visible) _canvas.Repaint();
        }
    }

    private void NoteDungeon()
    {
        if (_dungeon == 0) return;
        _canvas.HasPlayer = false;
        string name = DungeonNames.For(_dungeon);
        _you.Text = name == "" ? "You: in a dungeon" : $"You: in {name}";
        if (_canvas.Places.FirstOrDefault(p => p.Kind == PlaceKind.Dungeon && p.Landblock == _dungeon) is { } entrance)
            (_canvas.Player, _canvas.Heading, _canvas.HasPlayer) = (new AcVector3(entrance.Global, 0), 0, true);
        _canvas.Repaint();
    }

    private void CentreOnPlayer(bool atOnce = false)
    {
        if (_canvas.World is not { } world) return;
        if (_canvas.HasPlayer) world.GoTo(_canvas.Player.X, _canvas.Player.Y, atOnce ? 1400 : Math.Min(world.Span, 1400), atOnce);
        else if (atOnce) world.GoTo(AtlasWorld.Half, AtlasWorld.Half, 52000, true);
    }

    // ------------------------------------------------------------------ going to places

    /// <summary>Metres of ground up the picture, and the point at its middle.</summary>
    public void SetView(float span, float globalX, float globalY) => _pendingView = (span, globalX, globalY);

    public void SetView(AtlasView view)
    {
        if (_canvas.World is { } world) world.View = view;
        MarkView(view);
    }

    /// <summary>Opens the map on a place (global metres), marked, leaving room for the window that asked.</summary>
    public void ShowPlace(float x, float y, string label)
    {
        _compact = _opened = _asked = true;
        var place = new MapPlace(PlaceKind.Town, label, MapCoordinates.FromGlobal(x, y));
        _canvas.Mark(place);
        Visible = true;
        Fill();
        MoveToFront();
        _card.Visible = false; // the window that asked tells about it
        SetView(900, x, y);
    }

    private void Choose(MapPlace? place, AcVector3 at, bool go)
    {
        place ??= new MapPlace(PlaceKind.Town, MapCoordinates.FromGlobal(at.X, at.Y).ToString(), MapCoordinates.FromGlobal(at.X, at.Y), "A spot you picked.");
        _canvas.Mark(place);
        _list.Select(place);
        Card(place, at);
        if (go && _canvas.World is { } world)
        {
            float span = place.Kind switch { PlaceKind.Town => 1400, PlaceKind.Dungeon or PlaceKind.Portal => 700, _ => 400 };
            world.GoTo(at.X, at.Y, span);
        }
    }

    /// <summary>Enter in the search: coordinates go there; a name goes to the first found.</summary>
    private void Submit()
    {
        if (MapPlaces.TryFindCoordinates(_search.Text, out var at))
            Choose(null, new AcVector3(at.Global, 0), go: true);
        else if (_search.Text.Trim().Length > 0 && Found().FirstOrDefault() is { } first)
            Choose(first, new AcVector3(first.Global, 0), go: true);
    }

    private IEnumerable<MapPlace> Found()
    {
        string text = _search.Text.Trim();
        // A search looks through everything; the tabs are for browsing.
        if (text.Length > 0) return MapPlaces.TryFindCoordinates(text, out var at)
            ? _canvas.Places.OrderBy(p => System.Numerics.Vector2.DistanceSquared(p.Global, at.Global)).Take(60)
            : MapPlaces.Search(_canvas.Places, text);
        var some = _canvas.Places.Where(p => _tab.Contains(p.Kind));
        if (_tab[0] == PlaceKind.Dungeon)
            some = _levels.Selected switch
            {
                1 => some.Where(p => p.MinLevel is > 0 and <= 50),
                2 => some.Where(p => p.MinLevel is >= 50 and < 150),
                3 => some.Where(p => p.MinLevel >= 150),
                4 => some.Where(p => p.MinLevel <= 0),
                _ => some,
            };
        return some.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase);
    }

    private void FillList()
    {
        bool searching = _search.Text.Trim().Length > 0, coordinates = searching && MapPlaces.TryFindCoordinates(_search.Text, out _);
        foreach (var (button, kinds) in _tabs) button.SetPressedNoSignal(!searching && kinds[0] == _tab[0]);
        bool levels = !searching && _tab[0] == PlaceKind.Dungeon;
        if (_levels.Visible != levels) { _levels.Visible = levels; Arrange(); }
        var found = Found().ToList();
        _list.Nothing = _canvas.Places.Count <= Towns.All.Count
            ? "Only towns are known. The rest come from RynthNav's place list (user://rynth/navdata/locations.json)." : "Nothing found.";
        _list.Show(found);
        _count.Text = coordinates ? "Nearest places. Enter goes to the coordinates." : $"{found.Count:N0} {(found.Count == 1 ? "place" : "places")}";
    }

    private void MarkView(AtlasView view) { foreach (var (button, v) in _views) button.SetPressedNoSignal(v == view); }

    // ------------------------------------------------------------------ telling

    /// <param name="away">The map shows where this portal leads, not the portal.</param>
    private void Card(MapPlace p, AcVector3 at, bool away = false)
    {
        foreach (var child in _cardRows.GetChildren()) { _cardRows.RemoveChild(child); child.QueueFree(); }
        var top = new HBoxContainer();
        var name = MenuKit.Shadow(MenuKit.Text(p.Name, MenuKit.Gold, bold: true, size: 17));
        name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        top.AddChild(name);
        var close = new AcuiButton("winbtn_close") { TooltipText = "Close", SizeFlagsVertical = SizeFlags.ShrinkBegin };
        close.Pressed += () => { _card.Visible = false; _canvas.Mark(null); _list.Select(null); };
        top.AddChild(close);
        _cardRows.AddChild(top);
        void Row(string label, string value)
        {
            if (value.Length == 0) return;
            var row = new HBoxContainer();
            var l = MenuKit.Text(label, MenuKit.Muted, size: 14);
            l.CustomMinimumSize = new Vector2(92, 0);
            l.VerticalAlignment = VerticalAlignment.Top;
            row.AddChild(l);
            var v = MenuKit.Text(value, MenuKit.Ink, size: 14);
            v.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(v);
            _cardRows.AddChild(row);
        }
        bool spot = p.Description == "A spot you picked.";
        string where = p.Coordinates.ToString();
        Row("What", spot ? "A spot on the map" : p.Kind switch { PlaceKind.Npc => "Person", PlaceKind.Town when !p.Major => "Landmark or camp", _ => p.Kind.ToString() });
        if (!spot) Row("Where", where);
        Row("Landblock", $"{(int)(at.X / 192):X2}{(int)(at.Y / 192):X2}");
        string leads = p.Destination;
        if (p.Exit?.Surface is { } end && Towns.Near(end.Global.X, end.Global.Y, 1000)?.Name is { } town && !leads.Contains(town)) leads += $", near {town}";
        else if (p.Exit is { Surface: null } inside && leads == "") leads = DungeonNames.For(inside.Dungeon) is { Length: > 0 } dungeon ? dungeon : "A dungeon";
        Row("Leads to", leads);
        Row("Level", PlaceList.Level(p) is { Length: > 0 } level ? level.Replace("Level ", "") : "");
        if (p.Quest) Row("Needs", "A quest");
        if (p.Landblock != 0) Row("Inside", $"Landblock {p.Landblock:X4}");
        if (!spot) Row("About", p.Description.StartsWith("Dungeon, landblock") ? "" : p.Description);
        if (_canvas.HasPlayer && _dungeon == 0)
        {
            var d = p.Global - new System.Numerics.Vector2(_canvas.Player.X, _canvas.Player.Y);
            string[] points = ["north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west"];
            Row("From you", $"{d.Length() / 240:0.0} units {points[((int)MathF.Round(MathF.Atan2(d.X, d.Y) / (MathF.PI / 4)) + 8) % 8]}");
        }
        var buttons = new HFlowContainer();
        buttons.AddThemeConstantOverride("h_separation", 6);
        buttons.AddThemeConstantOverride("v_separation", 6);
        buttons.AddChild(MenuKit.Button("Copy", () => DisplayServer.ClipboardSet(where), 60, low: true));
        if (p.Kind == PlaceKind.Dungeon && p.Landblock != 0)
        {
            var plot = MenuKit.Button("Dungeon Map", () => Plot(p.Landblock), 60, low: true);
            plot.TooltipText = "The dungeon's floor plan, to look at or draw a route on without going there.\nDouble-click or shift-click the dungeon does the same.";
            buttons.AddChild(plot);
        }
        if (p.Exit is not null)
        {
            var other = away ? MenuKit.Button("Back to Portal", () => Choose(p, at, go: true), 60, low: true) : MenuKit.Button("Where It Leads", () => Follow(p), 60, low: true);
            other.TooltipText = away ? "Moves the map back to the portal" : "Moves the map to where the portal sends you. Your character stays put.\nClicking the portal on the map does the same.";
            buttons.AddChild(other);
        }
        if (Navigate is { } navigate)
        {
            void Ask(string command) => _status.Text = navigate(command) ? $"RynthNav: {command}" : "RynthNav is not running.";
            string target = spot ? p.Coordinates.Exact : p.TravelTarget;
            var arrow = MenuKit.Button("Arrow", () => Ask($"arrow {target}"), 60, low: true);
            arrow.TooltipText = "RynthNav's arrow points the way";
            buttons.AddChild(arrow);
            var walk = MenuKit.Button("Walk There", () => Ask($"go {target}"), 60, low: true);
            walk.TooltipText = "RynthNav walks your character there, portals and recalls included";
            buttons.AddChild(walk);
        }
        _cardRows.AddChild(buttons);
        _card.Visible = true;
        _card.Size = new Vector2(280, 0);
    }

    private void Tell(AcVector3? at)
    {
        if (at is not { } g || _canvas.World is not { } world) { _status.Text = ""; return; }
        string near = Towns.Near(g.X, g.Y, 400f)?.Name is { } town ? $"   near {town}" : "";
        _status.Text = $"{MapCoordinates.FromGlobal(g.X, g.Y)}   {Ground(world.TypeAt(g.X, g.Y))}   height {g.Z:0} m   landblock {(int)(g.X / 192):X2}{(int)(g.Y / 192):X2}{near}";
    }

    private static string Ground(TerrainType type) => type switch
    {
        TerrainType.BarrenRock => "Barren rock", TerrainType.Grassland => "Grassland", TerrainType.Ice => "Ice", TerrainType.LushGrass => "Lush grass",
        TerrainType.MarshSparseSwamp => "Marsh", TerrainType.MudRichDirt => "Mud", TerrainType.ObsidianPlain => "Obsidian plain", TerrainType.PackedDirt => "Packed dirt",
        TerrainType.PatchyDirt => "Patchy dirt", TerrainType.PatchyGrassland => "Patchy grass", TerrainType.SandYellow or TerrainType.SandGrey => "Sand",
        TerrainType.SandRockStrewn => "Rocky sand", TerrainType.SedimentaryRock or TerrainType.SemiBarrenRock => "Rock", TerrainType.Snow => "Snow",
        TerrainType.WaterRunning => "River", TerrainType.WaterStandingFresh => "Lake", TerrainType.WaterShallowSea or TerrainType.WaterShallowStillSea => "Shallow sea",
        TerrainType.WaterDeepSea => "Deep sea", _ => "Land",
    };

    // ------------------------------------------------------------------ the window

    public override void _GuiInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } button:
                _dragging = button.Pressed && button.Position.Y < TitleHeight;
                if (button.Pressed) _search.ReleaseFocus();
                AcceptEvent();
                break;
            case InputEventMouseButton: // the wheel over the window's edges must not zoom the game
                AcceptEvent();
                break;
            case InputEventMouseMotion motion when _dragging && !GameSettings.Current.LockWindows:
                var view = GetViewportRect().Size;
                var at = Position + motion.Relative;
                Position = new Vector2(Mathf.Clamp(at.X, 80 - Size.X, view.X - 80), Mathf.Clamp(at.Y, 0, view.Y - 40));
                WindowPlaces.Dragged(this);
                break;
        }
    }

    public override void _Draw()
    {
        _shadowBox ??= AcuiArt.Nine("shadow_panel", 0);
        _frameBox ??= AcuiArt.Nine("frame_thin", 0);
        _stone ??= AcuiArt.Tile("tile_stone");
        _grain ??= AcuiArt.Tile("tile_grain");
        var rid = GetCanvasItem();
        var all = new Rect2(4, 4, Size - new Vector2(8, 8));
        _shadowBox.Draw(rid, new Rect2(Vector2.Zero, Size));
        DrawRect(all, Palette.Ground);
        _stone.Draw(rid, all);
        _grain.Draw(rid, all);
        DrawRect(all, new Color(0, 0, 0, 0.5f));
        DrawRect(new Rect2(4, 4, Size.X - 8, TitleHeight - 4), new Color(0, 0, 0, 0.55f));
        DrawRect(new Rect2(4, TitleHeight, Size.X - 8, 1), MenuKit.Line);
        _frameBox.Draw(rid, new Rect2(-8, -8, Size + new Vector2(16, 16)));
        string title = _plotter.Visible ? "Route Plotter" : "Dereth";
        DrawString(Palette.TitleFont, new Vector2(18, 32), title, HorizontalAlignment.Left, -1, 22, Colors.Black);
        DrawString(Palette.TitleFont, new Vector2(18, 31), title, HorizontalAlignment.Left, -1, 22, MenuKit.Gold);
    }

    /// <summary>A small gem button (gem_sm with its symbol, 28 square) in its ready, hover and held looks.</summary>
    internal sealed partial class GemButton : BaseButton
    {
        private readonly string _symbol;

        public GemButton(string symbol)
        {
            _symbol = symbol;
            CustomMinimumSize = new Vector2(28, 28);
            FocusMode = FocusModeEnum.None;
        }

        public override void _Draw()
        {
            string gem = GetDrawMode() switch
            {
                DrawMode.Pressed or DrawMode.HoverPressed => "gem_sm_held",
                DrawMode.Hover => "gem_sm_off_hover",
                _ => "gem_sm_off",
            };
            if (AcuiArt.Get(gem) is { } g) DrawTexture(g, new Vector2(-14, -14));
            if (AcuiArt.Get(_symbol + (GetDrawMode() == DrawMode.Hover ? "_on" : "_off")) is { } s) DrawTexture(s, new Vector2(-4, -4));
        }
    }
}
