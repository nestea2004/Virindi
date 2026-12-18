using AcClient.Core.Dat;
using AcClient.Core.World.Map;
using Godot;
using AcVector3 = System.Numerics.Vector3;

namespace Virindi.Ui.Map;

/// <summary>
/// The full map of Dereth in a window: drag to pan, wheel to zoom about the cursor, the player's
/// marker and heading, town labels and the map coordinates under the cursor. Toggle with M (the
/// HUD does this); the dats are found from <see cref="Main"/> unless <see cref="Dats"/> is set.
/// </summary>
public partial class WorldMapWindow : PanelContainer
{
    private readonly Label _hover;
    private readonly MapCanvas _canvas;

    public WorldMapWindow()
    {
        AddThemeStyleboxOverride("panel", AcuiArt.Window(side: 10, bottom: 10));
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        AddChild(column);

        var header = Palette.TitleRow("Dereth", out _, 18);
        header.MouseFilter = MouseFilterEnum.Ignore;
        header.AddThemeConstantOverride("separation", 8);
        column.AddChild(header);
        _hover = new Label { Text = "", SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _hover.AddThemeColorOverride("font_color", Palette.Text);
        header.AddChild(_hover);
        var centre = new Button { Text = "Centre on me", FocusMode = FocusModeEnum.None, SizeFlagsVertical = SizeFlags.ShrinkCenter, CustomMinimumSize = new Vector2(0, 28) };
        centre.AddThemeStyleboxOverride("normal", AcuiArt.Nine("button_red_low", 10, 3, 10, 3));
        centre.AddThemeStyleboxOverride("hover", AcuiArt.Nine("button_red_low_hover", 10, 3, 10, 3));
        centre.AddThemeStyleboxOverride("pressed", AcuiArt.Nine("button_red_low_pressed", 10, 4, 10, 2));
        centre.AddThemeFontSizeOverride("font_size", 13);
        centre.Pressed += () => _canvas!.CentreOnPlayer();
        header.AddChild(centre);
        var close = AcuiArt.CloseButton("Close (M)");
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.Pressed += () => Visible = false;
        header.AddChild(close);

        _canvas = new MapCanvas { CustomMinimumSize = new Vector2(820, 720), ClipContents = true, SizeFlagsVertical = SizeFlags.ExpandFill };
        _canvas.Hovered += text => _hover.Text = text;
        column.AddChild(_canvas);

        var legend = new Label { Text = "Drag to pan, wheel to zoom, M to close", HorizontalAlignment = HorizontalAlignment.Center };
        legend.AddThemeColorOverride("font_color", Palette.TextDim);
        legend.AddThemeFontSizeOverride("font_size", 12);
        column.AddChild(legend);
    }

    public DatCollection? Dats { get; set; }

    public override void _Ready()
    {
        Dats ??= WorldMapService.FindDats(this);
        if (Dats is not null) WorldMapService.RequestWorld(Dats);
        WorldMapService.Changed += _canvas.QueueRedraw;
        VisibilityChanged += () => { if (Visible) _canvas.CentreOnPlayer(); };
    }

    public override void _ExitTree() => WorldMapService.Changed -= _canvas.QueueRedraw;

    public override void _Process(double delta)
    {
        if (Visible) WorldMapService.Poll();
    }

    public void Toggle() => Visible = !Visible;

    /// <summary>Moves the player marker.</summary>
    public void SetPlayerPosition(AcClient.Core.World.Position position)
    {
        _canvas.Player = position.Global;
        _canvas.Heading = position.Heading;
        _canvas.HasPlayer = true;
        if (Visible) _canvas.QueueRedraw();
    }

    /// <summary>Zoom (screen pixels per map pixel) and the map point at the canvas centre, in global metres. For previews.</summary>
    public void SetView(float zoom, float globalX, float globalY) => _canvas.SetView(zoom, globalX, globalY);

    private partial class MapCanvas : Control
    {
        public AcVector3 Player;
        public float Heading;
        public bool HasPlayer;
        public event Action<string>? Hovered;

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
                    Hovered?.Invoke(bx is >= 0 and < 256 && by is >= 0 and < 256
                        ? $"{MapCoordinates.FromGlobal(g.X, g.Y)}   [{bx:X2}{by:X2}]{(town is null ? "" : "   " + town.Name)}"
                        : "");
                    AcceptEvent();
                    break;
            }
        }

        public override void _Notification(int what)
        {
            if (what == NotificationMouseExit) Hovered?.Invoke("");
        }

        public override void _Draw()
        {
            DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.04f, 0.08f, 0.16f));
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
            DrawGrid(map, font);
            DrawTowns(map, font);
            if (HasPlayer) DrawPlayer(map);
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
            int size = _zoom >= 2f ? 14 : 12;
            foreach (var town in Towns.All)
            {
                if (!town.Major && _zoom < 1.6f) continue;
                var p = map.ToPixel(town.Global.X, town.Global.Y);
                var at = ToScreen(new Vector2(p.X, p.Y));
                if (at.X < -60 || at.Y < -20 || at.X > Size.X + 60 || at.Y > Size.Y + 20) continue;
                DrawCircle(at, 4f, Colors.Black);
                DrawCircle(at, 3f, Palette.Gold);
                var text = new Vector2(at.X - 60, at.Y - 7);
                DrawStringOutline(font, text, town.Name, HorizontalAlignment.Center, 120, size, 4, Colors.Black);
                DrawString(font, text, town.Name, HorizontalAlignment.Center, 120, size, Palette.Text);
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
