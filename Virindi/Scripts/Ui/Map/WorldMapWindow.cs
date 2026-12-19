using AcClient.Core.Dat;
using AcClient.Core.World.Map;
using Godot;
using Virindi.Ui.Options;
using AcVector3 = System.Numerics.Vector3;

namespace Virindi.Ui.Map;

/// <summary>
/// The full map of Dereth, as AC++'s World section, Map page (ACUI layouts/windows/world/map):
/// the Dereth heading with its gems on the line (zoom in, zoom out, centre on me), the map 500 by
/// 538 in its 8-wide border, and a column 320 wide at the right: Position (the player's
/// coordinates, landblock and heading), Cursor (the coordinates and nearest town under the
/// pointer, where AC++ shows its Destination), Show (a name filter and what is drawn) and the
/// towns as Waypoints (a click centres the map on one). Drag to pan, wheel to zoom about the
/// cursor. Toggle with M (the HUD does this); the dats are found from <see cref="Main"/> unless
/// <see cref="Dats"/> is set.
/// </summary>
public partial class WorldMapWindow : MenuWindow
{
    private const float ColumnX = 520, ColumnWidth = 320, ValueRight = 312;

    private readonly MapCanvas _canvas;
    private readonly Label _coords, _block, _facing, _cursor, _nearest;
    private readonly MenuTable _waypoints;
    private string _filter = "";

    public WorldMapWindow() : base("World", "Close (M)")
    {
        Name = "WorldMap";
        var page = Content(AddPage("Map"));

        // Dereth: the heading over the map, its gems on the line ending 100 before its end.
        var heading = MenuKit.Heading("Dereth");
        heading.Tail = 100;
        Place(page, heading, 0, 0, 500);
        _canvas = new MapCanvas { ClipContents = true };
        var gems = new (string Symbol, string Tip, Action Act)[]
        {
            ("sym_zoom_in_sm", "Zoom in", () => _canvas.ZoomBy(1.25f)),
            ("sym_zoom_out_sm", "Zoom out", () => _canvas.ZoomBy(0.8f)),
            ("sym_center_on_character_sm", "Centre on your character", () => _canvas.CentreOnPlayer()),
        };
        for (int i = 0; i < gems.Length; i++)
        {
            var gem = new GemButton(gems[i].Symbol) { TooltipText = gems[i].Tip };
            gem.Pressed += gems[i].Act;
            Place(page, gem, 400 - (gems.Length - i) * 38, -4, 28);
            gem.Size = new Vector2(28, 28);
        }

        var frame = new MapFrame();
        Place(page, frame, 0, 44, 500);
        frame.Size = new Vector2(500, 538);
        _canvas.Position = new Vector2(8, 8);
        _canvas.Size = new Vector2(484, 522);
        frame.AddChild(_canvas);

        // The column: Position, Cursor, Show, Waypoints.
        Place(page, MenuKit.Heading("Position"), ColumnX, 0, ColumnWidth);
        _coords = Value(page, "Coordinates", 33, MenuKit.Value);
        _block = Value(page, "Landblock", 61, MenuKit.Ink);
        _facing = Value(page, "Heading", 89, MenuKit.Ink);
        Place(page, MenuKit.Heading("Cursor"), ColumnX, 122, ColumnWidth);
        _cursor = Value(page, "Coordinates", 155, MenuKit.Value);
        _nearest = Value(page, "Nearest Town", 183, MenuKit.Ink);
        _canvas.Hovered += (coords, block, town) =>
        {
            _cursor.Text = coords == "" ? "" : $"{coords}  [{block}]";
            _nearest.Text = town;
        };

        Place(page, MenuKit.Heading("Show"), ColumnX, 216, ColumnWidth);
        var filter = MenuKit.Field("Filter Map by Name", ColumnWidth);
        filter.TextChanged += t => { _filter = t.Trim(); _canvas.Filter = _filter; _canvas.QueueRedraw(); FillWaypoints(); };
        Place(page, filter, ColumnX, 246, ColumnWidth);
        var checks = new (string Label, bool On, Action<bool> Set)[]
        {
            ("Towns", true, v => _canvas.ShowTowns = v),
            ("Labels", true, v => _canvas.ShowLabels = v),
            ("Grid", true, v => _canvas.ShowGrid = v),
            ("Your Character", true, v => _canvas.ShowPlayer = v),
        };
        for (int i = 0; i < checks.Length; i++)
        {
            var c = checks[i];
            var box = MenuKit.Check(c.Label, c.On, v => { c.Set(v); _canvas.QueueRedraw(); });
            Place(page, box, ColumnX + 8 + (i % 2) * 152, 290 + (i / 2) * 28, 150);
        }

        Place(page, MenuKit.Heading("Waypoints"), ColumnX, 410, ColumnWidth);
        _waypoints = new MenuTable(head: false, ("", 0)) { RowHeight = 29 };
        Place(page, _waypoints, ColumnX, 437, ColumnWidth);
        _waypoints.Size = new Vector2(ColumnWidth, 582 - 437);
        _waypoints.Selected += tag => { if (tag is Town t) _canvas.CentreOn(t.Global.X, t.Global.Y); };
        FillWaypoints();
    }

    private void FillWaypoints()
    {
        _waypoints.Clear();
        foreach (var town in Towns.All.Where(t => _filter == "" || t.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase)).OrderBy(t => t.Name))
            _waypoints.Add(town, (town.Name, MenuKit.Ink));
    }

    private static void Place(Control parent, Control child, float x, float y, float width = 0)
    {
        parent.AddChild(child);
        child.Position = new Vector2(x, y);
        var min = child.GetCombinedMinimumSize();
        child.Size = new Vector2(width > 0 ? width : min.X, min.Y);
    }

    /// <summary>A value row 28 high: the label 8 in, the value bold at the right.</summary>
    private static Label Value(Control page, string label, float y, Color colour)
    {
        Place(page, MenuKit.Text(label), ColumnX + 8, y, 150);
        var value = MenuKit.Text("", colour, bold: true);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        Place(page, value, ColumnX + 8, y, ValueRight - 8);
        value.Size = new Vector2(ValueRight - 8, 17);
        return value;
    }

    /// <summary>
    /// The map's border, 8 wide: a #6A4A24 band between 1 px lines of #161412, with a 3 px mark
    /// every 12 along it.
    /// </summary>
    private sealed partial class MapFrame : Control
    {
        private static readonly Color Band = Color.FromHtml("#6A4A24"), Edge = Color.FromHtml("#161412");

        public MapFrame() => MouseFilter = MouseFilterEnum.Pass;

        public override void _Draw()
        {
            var r = new Rect2(Vector2.Zero, Size);
            DrawRect(r, Edge);
            DrawRect(r.Grow(-1), Band);
            DrawRect(r.Grow(-7), Edge);
            DrawRect(r.Grow(-8), Color.FromHtml("#0D1118"));
            for (float x = 12; x < Size.X - 8; x += 12)
            {
                DrawRect(new Rect2(x, 2, 1, 3), Edge);
                DrawRect(new Rect2(x, Size.Y - 5, 1, 3), Edge);
            }
            for (float y = 12; y < Size.Y - 8; y += 12)
            {
                DrawRect(new Rect2(2, y, 3, 1), Edge);
                DrawRect(new Rect2(Size.X - 5, y, 3, 1), Edge);
            }
        }
    }

    /// <summary>A small gem button (gem_sm with its symbol, 28 square) in its ready, hover and held looks.</summary>
    private sealed partial class GemButton : BaseButton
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

    public DatCollection? Dats { get; set; }

    public override void _Ready()
    {
        Dats ??= WorldMapService.FindDats(this);
        if (Dats is not null) WorldMapService.RequestWorld(Dats);
        WorldMapService.Changed += _canvas.QueueRedraw;
        VisibilityChanged += () => { if (Visible) _canvas.CentreOnPlayer(); else _canvas.Place = null; };
        if (Position == Vector2.Zero && AnchorLeft == 0 && AnchorTop == 0) CallDeferred(MethodName.CentreOnScreen);
    }

    public override void _ExitTree() => WorldMapService.Changed -= _canvas.QueueRedraw;

    private void CentreOnScreen() => Position = ((GetViewportRect().Size - Size) / 2).Round();

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (Visible) WorldMapService.Poll();
    }

    public void Toggle() => Visible = !Visible;

    /// <summary>Moves the player marker.</summary>
    public void SetPlayerPosition(AcClient.Core.World.Position position)
    {
        _canvas.Player = position.Global;
        _canvas.Heading = position.Heading;
        _canvas.HasPlayer = true;
        var g = position.Global;
        _coords.Text = MapCoordinates.FromGlobal(g.X, g.Y).ToString();
        _block.Text = $"{(int)(g.X / 192):X2}{(int)(g.Y / 192):X2}";
        float degrees = (position.Heading * 180f / MathF.PI % 360 + 360) % 360;
        string[] points = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
        _facing.Text = $"{points[(int)MathF.Round(degrees / 45) % 8]} ({degrees:0}°)";
        if (Visible) _canvas.QueueRedraw();
    }

    /// <summary>Zoom (screen pixels per map pixel) and the map point at the canvas centre, in global metres. For previews.</summary>
    public void SetView(float zoom, float globalX, float globalY) => _canvas.SetView(zoom, globalX, globalY);

    /// <summary>Opens the map on a place (global metres), marked and labelled until the map is closed.</summary>
    public void ShowPlace(float x, float y, string label)
    {
        Visible = true;
        MoveToFront();
        _canvas.Place = (x, y, label);
        _canvas.SetView(5f, x, y);
    }

    private partial class MapCanvas : Control
    {
        /// <summary>A place pointed out on the map, if any.</summary>
        public (float X, float Y, string Label)? Place;
        public AcVector3 Player;
        public float Heading;
        public bool HasPlayer;
        public bool ShowTowns = true, ShowLabels = true, ShowGrid = true, ShowPlayer = true;
        public string Filter = "";
        /// <summary>Under the pointer: coordinates, landblock and nearest town (all "" off the map).</summary>
        public event Action<string, string, string>? Hovered;

        public void ZoomBy(float factor)
        {
            if (WorldMapService.World is not { } map) return;
            if (_zoom < 0) Fit(map);
            float min = MathF.Min(Size.X / map.Image.Width, Size.Y / map.Image.Height) * 0.8f;
            _zoom = Math.Clamp(_zoom * factor, min, 24f);
            QueueRedraw();
        }

        /// <summary>Centres the map on a global point (metres), zoomed in to at least 2.</summary>
        public void CentreOn(float x, float y)
        {
            if (WorldMapService.World is not { } map) return;
            var p = map.ToPixel(x, y);
            _centre = new Vector2(p.X, p.Y);
            if (_zoom < 0) Fit(map);
            _zoom = MathF.Max(_zoom, 2f);
            QueueRedraw();
        }

        private float _zoom = -1f;        // screen pixels per map pixel; < 0 until first fitted
        private Vector2 _centre;          // map pixel at the middle of the canvas
        private bool _dragging;
        private (float Zoom, float X, float Y)? _pendingView;

        public void SetView(float zoom, float x, float y)
        {
            _pendingView = (zoom, x, y);
            QueueRedraw();
        }

        public void CentreOnPlayer()
        {
            if (WorldMapService.World is not { } map || !HasPlayer) return;
            var p = map.ToPixel(Player.X, Player.Y);
            _centre = new Vector2(p.X, p.Y);
            if (_zoom < 0) Fit(map);
            _zoom = MathF.Max(_zoom, 1.5f);
            QueueRedraw();
        }

        private void Fit(MapImage map) => _zoom = MathF.Min(Size.X / map.Image.Width, Size.Y / map.Image.Height);

        private Vector2 ToScreen(Vector2 mapPixel) => Size / 2f + (mapPixel - _centre) * _zoom;
        private Vector2 ToMap(Vector2 screen) => _centre + (screen - Size / 2f) / _zoom;

        public override void _GuiInput(InputEvent e)
        {
            if (WorldMapService.World is not { } map) return;
            switch (e)
            {
                case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown, Pressed: true } wheel:
                {
                    var before = ToMap(wheel.Position);
                    float min = MathF.Min(Size.X / map.Image.Width, Size.Y / map.Image.Height) * 0.8f;
                    _zoom = Math.Clamp(_zoom * (wheel.ButtonIndex == MouseButton.WheelUp ? 1.25f : 0.8f), min, 24f);
                    _centre += before - ToMap(wheel.Position); // keep the point under the cursor still
                    AcceptEvent();
                    QueueRedraw();
                    break;
                }
                case InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } button:
                    _dragging = button.Pressed;
                    AcceptEvent();
                    break;
                case InputEventMouseMotion motion:
                    if (_dragging)
                    {
                        _centre -= motion.Relative / _zoom;
                        _centre = _centre.Clamp(Vector2.Zero, new Vector2(map.Image.Width, map.Image.Height));
                        QueueRedraw();
                    }
                    var m = ToMap(motion.Position);
                    var g = map.ToGlobal(m.X, m.Y);
                    var town = Towns.Near(g.X, g.Y, 400f);
                    int bx = (int)(g.X / 192), by = (int)(g.Y / 192);
                    if (bx is >= 0 and < 256 && by is >= 0 and < 256)
                        Hovered?.Invoke(MapCoordinates.FromGlobal(g.X, g.Y).ToString(), $"{bx:X2}{by:X2}", town?.Name ?? "");
                    else Hovered?.Invoke("", "", "");
                    AcceptEvent();
                    break;
            }
        }

        public override void _Notification(int what)
        {
            if (what == NotificationMouseExit) Hovered?.Invoke("", "", "");
        }

        public override void _Draw()
        {
            DrawRect(new Rect2(Vector2.Zero, Size), Color.FromHtml("#0D1118"));
            var font = GetThemeDefaultFont();
            if (WorldMapService.World is not { } map || WorldMapService.WorldTexture is not { } texture)
            {
                DrawString(font, new Vector2(0, Size.Y / 2), "Drawing the map of Dereth...", HorizontalAlignment.Center, Size.X, 18, Palette.Text);
                return;
            }
            if (_pendingView is { } view)
            {
                _pendingView = null;
                _zoom = view.Zoom;
                var p = map.ToPixel(view.X, view.Y);
                _centre = new Vector2(p.X, p.Y);
            }
            if (_zoom < 0)
            {
                Fit(map);
                _centre = new Vector2(map.Image.Width, map.Image.Height) / 2f;
            }

            var topLeft = ToScreen(Vector2.Zero);
            DrawTextureRect(texture, new Rect2(topLeft, new Vector2(map.Image.Width, map.Image.Height) * _zoom), false);
            if (ShowGrid) DrawGrid(map, font);
            if (ShowTowns) DrawTowns(map, Palette.SerifBold);
            if (HasPlayer && ShowPlayer) DrawPlayer(map);
            if (Place is { } place) DrawPlace(map, place.X, place.Y, place.Label);
        }

        /// <summary>The place pointed out: a green ring and dot with its label under it.</summary>
        private void DrawPlace(MapImage map, float x, float y, string label)
        {
            var p = map.ToPixel(x, y);
            var at = ToScreen(new Vector2(p.X, p.Y));
            var green = Color.FromHtml("#79D279");
            DrawArc(at, 10f, 0, Mathf.Tau, 32, Colors.Black, 5f, antialiased: true);
            DrawArc(at, 10f, 0, Mathf.Tau, 32, green, 2.5f, antialiased: true);
            DrawCircle(at, 3f, green);
            var text = new Vector2(at.X - 120, at.Y + 27);
            DrawStringOutline(Palette.SerifBold, text, label, HorizontalAlignment.Center, 240, 13, 4, Colors.Black);
            DrawString(Palette.SerifBold, text, label, HorizontalAlignment.Center, 240, 13, green);
        }

        /// <summary>Faint lines every 10 map units, labelled along the top and left edges.</summary>
        private void DrawGrid(MapImage map, Font font)
        {
            var line = new Color(1, 1, 1, 0.10f);
            var label = new Color(Palette.Text, 0.7f);
            for (int v = -100; v <= 100; v += 10)
            {
                var g = new MapCoordinates(v, v).Global;
                var p = map.ToPixel(g.X, g.Y);
                float x = ToScreen(new Vector2(p.X, 0)).X, y = ToScreen(new Vector2(0, p.Y)).Y;
                if (x > 0 && x < Size.X)
                {
                    DrawLine(new Vector2(x, 0), new Vector2(x, Size.Y), line);
                    DrawString(font, new Vector2(x + 2, 12), $"{Math.Abs(v)}{(v >= 0 ? "E" : "W")}", HorizontalAlignment.Left, -1, 10, label);
                }
                if (y > 0 && y < Size.Y)
                {
                    DrawLine(new Vector2(0, y), new Vector2(Size.X, y), line);
                    DrawString(font, new Vector2(2, y - 2), $"{Math.Abs(v)}{(v >= 0 ? "N" : "S")}", HorizontalAlignment.Left, -1, 10, label);
                }
            }
        }

        private void DrawTowns(MapImage map, Font font)
        {
            // AC++'s map labels: bold 12 in #F4EEDC beside a gold diamond (#E8C45A).
            int size = _zoom >= 2f ? 13 : 12;
            var ink = Color.FromHtml("#F4EEDC");
            var gold = Color.FromHtml("#E8C45A");
            foreach (var town in Towns.All)
            {
                if (!town.Major && _zoom < 1.6f) continue;
                if (Filter != "" && !town.Name.Contains(Filter, StringComparison.OrdinalIgnoreCase)) continue;
                var p = map.ToPixel(town.Global.X, town.Global.Y);
                var at = ToScreen(new Vector2(p.X, p.Y));
                if (at.X < -60 || at.Y < -20 || at.X > Size.X + 60 || at.Y > Size.Y + 20) continue;
                DrawColoredPolygon([at + new Vector2(0, -5), at + new Vector2(5, 0), at + new Vector2(0, 5), at + new Vector2(-5, 0)], Colors.Black);
                DrawColoredPolygon([at + new Vector2(0, -4), at + new Vector2(4, 0), at + new Vector2(0, 4), at + new Vector2(-4, 0)], gold);
                if (!ShowLabels) continue;
                var text = new Vector2(at.X - 80, at.Y - 8);
                DrawStringOutline(font, text, town.Name, HorizontalAlignment.Center, 160, size, 4, Colors.Black);
                DrawString(font, text, town.Name, HorizontalAlignment.Center, 160, size, ink);
            }
        }

        private void DrawPlayer(MapImage map)
        {
            var p = map.ToPixel(Player.X, Player.Y);
            var at = ToScreen(new Vector2(p.X, p.Y));
            var forward = new Vector2(Mathf.Sin(Heading), -Mathf.Cos(Heading));
            var right = new Vector2(-forward.Y, forward.X);
            var points = new[] { at + forward * 11f, at - forward * 7f + right * 7f, at - forward * 3f, at - forward * 7f - right * 7f };
            DrawCircle(at, 14f, new Color(1f, 0.82f, 0.3f, 0.18f));
            DrawColoredPolygon(points, new Color(1f, 0.35f, 0.25f));
            DrawPolyline([.. points, points[0]], Colors.White, 1.5f, antialiased: true);
        }
    }
}
