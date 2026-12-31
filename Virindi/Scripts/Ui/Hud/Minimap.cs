using AcClient.Core.Dat;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Map;
using Godot;
using Virindi.Ui.Map;
using AcVector3 = System.Numerics.Vector3;

namespace Virindi.Ui.Hud;

/// <summary>
/// A round radar over a map of the land around the player (made from the dats), turning with the
/// player or held north-up, with dots for everything nearby in AC's radar colours, the player's
/// facing arrow, the map coordinates and the town or landblock name. Drawn as AC++'s Compass (ACUI
/// layout <c>compass/holtburg</c>, standards/windows/compass.md): the 15-wide gold ring with its
/// dark graduations and N, E, S, W in bold green, small gems on the ring between W and N, the
/// gold character arrow, and under the ring the coordinate plates (132 by 28 on near black, a
/// thin line, corners 4, bold 15) and a line in the muted colour. It keeps Virindi's minimap
/// size (180 across, WoW's corner) and its own uses: the lower plate names the place, the line
/// gives the radius shown, and the gems zoom out, switch north-up and zoom in. Zoom with the
/// mouse wheel too. Indoors it draws the floor plan (<see cref="FloorPlan"/>): the level you are
/// on bright, the ones above and below dim. Hover a mark for its name, click it to target it.
/// </summary>
public partial class Minimap : VBoxContainer
{
    /// <summary>
    /// The macro's route to draw on the radar while it is walked or recorded: the waypoints (AC
    /// global x east, y north) and the index of the next one; null draws none. Set by LifeTank's Nav page.
    /// </summary>
    public static Func<(IReadOnlyList<Vector2> Points, int Next)?>? RouteSource { get; set; }

    /// <summary>Default radius of the radar, in AC units (metres).</summary>
    public const float Range = 120f;
    /// <summary>The radar's radius in dungeons, kept apart from the one outdoors.</summary>
    public const float DungeonRange = 35f;
    public const float MinRange = 15f;
    public const float MaxRange = 4000f;
    private const float Diameter = 180f;

    /// <summary>The plates under the ring (standards/windows/compass.md).</summary>
    private static readonly Vector2 PlateSize = new(132, 28);
    private static readonly Color PlateGround = new("#020203");

    private readonly Label _coordinates;
    private readonly Label _place;
    private readonly Label _range;
    private readonly Radar _radar;
    private readonly Radar.Gem _modeGem;

    public Minimap()
    {
        AddThemeConstantOverride("separation", 3);

        _radar = new Radar { CustomMinimumSize = new Vector2(Diameter, Diameter), MouseFilter = MouseFilterEnum.Stop };
        _radar.Zoomed += UpdateRange;
        AddChild(_radar);
        // The gems on the ring, a step apart along the band from NW: zoom out toward W, the mode at NW, zoom in toward N.
        _radar.AddGem("sym_zoom_out_sm", "Zoom out", -1, () => _radar.Zoom(1.5f));
        _modeGem = _radar.AddGem("sym_compass_sm", "", 0, ToggleNorthUp);
        _radar.AddGem("sym_zoom_in_sm", "Zoom in", 1, () => _radar.Zoom(1f / 1.5f));

        AddChild(new Control { CustomMinimumSize = new Vector2(0, 12 - 3), MouseFilter = MouseFilterEnum.Ignore }); // the first plate 15 under the ring's band
        _coordinates = Plate("--", WindowArt.Ink);
        _place = Plate("", WindowArt.Ink);

        _range = new Label { HorizontalAlignment = HorizontalAlignment.Center, CustomMinimumSize = new Vector2(0, 19), VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        _range.AddThemeFontOverride("font", Palette.Serif);
        _range.AddThemeFontSizeOverride("font_size", 13);
        _range.AddThemeColorOverride("font_color", WindowArt.Muted);
        _range.AddThemeConstantOverride("outline_size", 0);
        AddChild(_range);
        UpdateModeButton();
        UpdateRange();
    }

    /// <summary>A coordinate plate: near black, a thin line, corners rounded by 4, a bold 15 line.</summary>
    /// <summary>Sets a plate's text, shrinking the type (15 down to 11) so a long dungeon name fits.</summary>
    private static void SetPlateText(Label label, string text)
    {
        if (label.Text == text) return;
        label.Text = text;
        int size = 15;
        float room = PlateSize.X - 12;
        while (size > 11 && Palette.SerifBold.GetStringSize(text, HorizontalAlignment.Left, -1, size).X > room) size--;
        label.AddThemeFontSizeOverride("font_size", size);
    }

    private Label Plate(string text, Color colour)
    {
        var box = new StyleBoxFlat { BgColor = PlateGround, BorderColor = WindowArt.BorderLine, AntiAliasing = true };
        box.SetBorderWidthAll(1);
        box.SetCornerRadiusAll(4);
        box.ContentMarginLeft = box.ContentMarginRight = 6;
        var plate = new PanelContainer { CustomMinimumSize = PlateSize, SizeFlagsHorizontal = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
        plate.AddThemeStyleboxOverride("panel", box);
        var label = new Label
        {
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            CustomMinimumSize = new Vector2(PlateSize.X - 12, 0),
        };
        label.AddThemeFontOverride("font", Palette.SerifBold);
        label.AddThemeFontSizeOverride("font_size", 15);
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeConstantOverride("outline_size", 0);
        plate.AddChild(label);
        AddChild(plate);
        return label;
    }

    private void UpdateRange()
    {
        float r = _radar.RangeMetres;
        _range.Text = r >= 1000 ? $"{r / 1000f:0.#} km" : $"{r:0} m";
        _radar.QueueRedraw();
    }

    /// <summary>A mark on the radar was clicked: the object's guid.</summary>
    public event Action<uint>? Picked { add => _radar.Picked += value; remove => _radar.Picked -= value; }

    /// <summary>The target, ringed on the radar; null for none.</summary>
    public uint? Target { set { _radar.Target = value; _radar.QueueRedraw(); } }

    /// <summary>The dats to draw the land from; found from <see cref="Main"/> when not set.</summary>
    public DatCollection? Dats { get; set; }

    /// <summary>True to keep north at the top; false (the default) turns the map with the player.</summary>
    public bool NorthUp
    {
        get => _radar.NorthUp;
        set { _radar.NorthUp = value; UpdateModeButton(); _radar.QueueRedraw(); }
    }

    /// <summary>The radius shown, in metres.</summary>
    public float RangeMetres
    {
        get => _radar.RangeMetres;
        set { _radar.RangeMetres = Math.Clamp(value, MinRange, MaxRange); UpdateRange(); }
    }

    public override void _Ready()
    {
        Dats ??= WorldMapService.FindDats(this);
        if (Dats is not null) WorldMapService.RequestWorld(Dats);
        WorldMapService.Changed += OnMapsChanged;
    }

    /// <summary>Whether the player is in a dungeon (not outdoors or in a building).</summary>
    public bool InDungeon => _radar.InDungeon;

    public override void _ExitTree() => WorldMapService.Changed -= OnMapsChanged;

    public override void _Process(double delta) => WorldMapService.Poll();

    private void OnMapsChanged() => _radar.QueueRedraw();

    /// <summary>Recentres the radar on the player and updates the heading arrow, coordinates and place name.</summary>
    public void SetPlayerPosition(AcClient.Core.World.Position position)
    {
        var global = position.Global;
        if (Dats is not null && position.IsIndoors) WorldMapService.RequestPlan(Dats, position.LandblockX, position.LandblockY);
        var plan = WorldMapService.Plan is { } p && p.BlockX == position.LandblockX && p.BlockY == position.LandblockY ? p : null;
        // A dungeon's place on the world grid means nothing: no coordinates, town or land there.
        bool dungeon = position.IsIndoors && plan?.SeesOutside(position.Cell) != true;
        var town = dungeon ? null : Towns.Near(global.X, global.Y);
        // In a dungeon the upper plate names it (RynthNav's Atlas, or a portal seen leading there), else says Dungeon; the lower one goes.
        string dungeonName = dungeon ? DungeonNames.For(position.Cell >> 16) : "";
        SetPlateText(_coordinates, dungeon ? (dungeonName.Length > 0 ? dungeonName : "Dungeon") : MapCoordinates.FromGlobal(global).ToString());
        _place.Text = town?.Name ?? (position.IsIndoors && !dungeon ? $"Indoors ({position.Cell >> 16:X4})" : $"Landblock {position.Cell >> 16:X4}");
        if (_place.GetParent() is Control lower) lower.Visible = !dungeon; // a dungeon's landblock number means nothing to read
        _radar.Plan = position.IsIndoors ? plan : null;
        if (_radar.InDungeon != dungeon)
        {
            _radar.InDungeon = dungeon;
            UpdateRange();
        }
        _radar.Centre = global;
        _radar.Heading = position.Heading;
        _radar.HasCentre = true;
        if (Dats is not null && !dungeon) WorldMapService.RequestLocal(Dats, position.LandblockX, position.LandblockY);
        _radar.QueueRedraw();
    }

    /// <summary>Replaces the blips with the given objects, skipping the player, hidden objects and anything not in the world.</summary>
    /// <param name="fellowship">Yours: its members are green triangles, the leader's pointing up.</param>
    /// <param name="monarch">Yours, 0 for none: players under it are hollow squares.</param>
    public void SetObjects(IReadOnlyCollection<WorldObject> objects, uint? playerGuid,
        AcClient.Core.World.Social.Fellowship? fellowship = null, uint monarch = 0)
    {
        _radar.Blips.Clear();
        foreach (var o in objects)
        {
            if (o.Guid == playerGuid || !o.IsInWorld) continue;
            if (!RadarBlips.IsShown(o)) continue;
            var global = o.Position!.Value.Global;
            var kind = RadarBlips.Classify(o);
            uint colour = RadarBlips.ColourOf((RadarColor)o.Details.RadarBlipColor) ?? RadarBlips.ColourOf(kind);
            var bond = RadarBlips.BondOf(o, fellowship, monarch);
            if (bond is BlipBond.Fellow or BlipBond.FellowshipLeader) colour = RadarBlips.ColourOf(RadarColor.BrightGreen)!.Value;
            _radar.Blips.Add(new Blip(global.X, global.Y, global.Z, ToColor(colour), RadarBlips.SizeOf(kind), kind, o.Guid, o.Name, bond));
        }
        // Draw the important dots last, on top.
        _radar.Blips.Sort((a, b) => Priority(a.Kind).CompareTo(Priority(b.Kind)));
        _radar.QueueRedraw();
    }

    private static int Priority(BlipKind kind) => kind switch
    {
        BlipKind.Item or BlipKind.Door or BlipKind.Corpse => 0,
        BlipKind.Creature => 1,
        BlipKind.Npc or BlipKind.Vendor => 2,
        BlipKind.Portal or BlipKind.LifeStone => 3,
        _ => 4,
    };

    /// <summary>0xRRGGBBAA to a Godot colour.</summary>
    public static Color ToColor(uint rgba) => new(rgba);

    private void ToggleNorthUp() => NorthUp = !NorthUp;

    private void UpdateModeButton()
    {
        _modeGem.Lit = _radar.NorthUp;
        _modeGem.TooltipText = _radar.NorthUp ? "North-up (click to turn with you)" : "Turning with you (click for north-up)";
    }

    /// <summary>One mark: a global position, a colour, a size in pixels, and what and who it is.</summary>
    private readonly record struct Blip(float East, float North, float Up, Color Colour, float Radius, BlipKind Kind, uint Guid, string Name, BlipBond Bond);

    /// <summary>The round radar face: the map (drawn by a shader so it can turn and clip to the circle), then dots and arrow.</summary>
    private partial class Radar : Control
    {
        private const string ShaderCode = """
            shader_type canvas_item;
            uniform sampler2D map_tex : filter_linear_mipmap, repeat_disable;
            uniform vec2 centre_uv;
            uniform vec2 half_uv;
            uniform float rotation;
            uniform float has_map;
            uniform vec4 sea : source_color = vec4(0.06, 0.12, 0.22, 1.0);
            uniform float disc = 1.0; // the map's radius as a share of the face's (inside the ring's band)
            void fragment() {
                vec2 p = UV * 2.0 - 1.0;
                float r = length(p);
                float c = cos(rotation), s = sin(rotation);
                vec2 q = vec2(p.x * c - p.y * s, p.x * s + p.y * c);
                vec2 uv = centre_uv + q * half_uv;
                vec4 col = texture(map_tex, uv);
                if (has_map < 0.5 || uv.x < 0.0 || uv.y < 0.0 || uv.x > 1.0 || uv.y > 1.0) col = sea;
                COLOR = vec4(col.rgb, 1.0 - smoothstep(disc - 0.01, disc, r));
            }
            """;

        public readonly List<Blip> Blips = new();
        public AcVector3 Centre;
        public float Heading;
        public bool HasCentre;
        public bool NorthUp;
        private float _outdoors = Range, _inDungeon = DungeonRange;
        /// <summary>The radius shown; dungeons and outdoors each keep their own.</summary>
        public float RangeMetres
        {
            get => InDungeon ? _inDungeon : _outdoors;
            set { if (InDungeon) _inDungeon = value; else _outdoors = value; }
        }
        public event Action? Zoomed;

        private readonly ShaderMaterial _material = new() { Shader = new Shader { Code = ShaderCode } };
        private readonly Face _face;

        public Radar()
        {
            _face = new Face { Material = _material, MouseFilter = MouseFilterEnum.Ignore };
            _face.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(_face);
            _face.ShowBehindParent = true;
            AddPlan();
        }

        public void Zoom(float factor)
        {
            RangeMetres = Math.Clamp(RangeMetres * factor, MinRange, MaxRange);
            Zoomed?.Invoke();
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouseButton { Pressed: true } wheel)
            {
                if (wheel.ButtonIndex == MouseButton.WheelUp) { Zoom(1f / 1.25f); AcceptEvent(); }
                else if (wheel.ButtonIndex == MouseButton.WheelDown) { Zoom(1.25f); AcceptEvent(); }
                else if (wheel.ButtonIndex == MouseButton.Left && PickAt(wheel.Position)) AcceptEvent();
            }
        }

        /// <summary>Screen rotation applied to world offsets: the map turns by -heading when not north-up.</summary>
        private float ViewRotation => NorthUp ? 0f : Heading;

        /// <summary>World offset (metres east, north) to a pixel offset from the centre.</summary>
        private Vector2 ToScreen(float east, float north, float scale)
        {
            // Map "up" on screen is the heading direction; rotate world offsets by -heading.
            var v = new Vector2(east, -north) * scale;
            return v.Rotated(-ViewRotation);
        }

        /// <summary>The ring band's colours from its outer edge inward, one per pixel (the layout's ring: a shadow, a dark rim, the gold).</summary>
        private static readonly Color[] Band = Array.ConvertAll(new[]
        {
            "#140E0800", "#1C140B82", "#22170DE1", "#25190E", "#342615", "#685331", "#B0945C", "#D0AF6E",
            "#CCAA69", "#C6A566", "#C3A264", "#C0A063", "#BE9D61", "#BC9C60", "#BA9A5F", "#B9995E",
        }, c => new Color(c));
        private static readonly Color Graduation = new("#302110");
        private static readonly Color ArrowFill = new("#FFB020"), ArrowEdge = new("#281D0E");

        /// <summary>The map's radius: inside the ring's 16 (its band and shadow).</summary>
        private float MapRadius => Size.X / 2f - Band.Length;

        /// <summary>The middle of the band, where the letters and gems sit.</summary>
        private float BandMiddle => Size.X / 2f - 3 - 6.5f;

        public override void _Draw()
        {
            float radius = Size.X / 2f;
            var middle = Size / 2f;
            float mapRadius = MapRadius;
            float scale = mapRadius / RangeMetres;

            UpdateFace(radius);
            _plan.QueueRedraw();

            if (HasCentre)
            {
                // Range ring at half radius.
                DrawArc(middle, mapRadius * 0.5f, 0, Mathf.Tau, 48, new Color(1, 1, 1, 0.18f), 1f, antialiased: true);
                if (RouteSource?.Invoke() is { Points.Count: > 0 } route) DrawRoute(middle, scale, mapRadius, route.Points, route.Next);
                foreach (var blip in Blips)
                {
                    var offset = ToScreen(blip.East - Centre.X, blip.North - Centre.Y, scale);
                    if (offset.Length() > mapRadius - 3f) continue;
                    DrawBlip(middle + offset, blip);
                }
                DrawPlayerArrow(middle);
            }
            else DrawCircle(middle, mapRadius + 1, PlateGroundColour);

            // The ring: one pixel of band colour after another, outside in.
            for (int i = 0; i < Band.Length; i++)
                DrawArc(middle, radius - i - 0.5f, 0, Mathf.Tau, 128, Band[i], 1.25f, antialiased: true);
            // Graduations hang in from the band's outer edge: every 5 degrees, longer every 15, longest at NE, SE, SW and NW; none by the letters.
            for (int deg = 0; deg < 360; deg += 5)
            {
                int fromLetter = deg % 90;
                if (fromLetter <= 5 || fromLetter >= 85) continue; // the letters' room on a small ring
                var (length, width) = deg % 45 == 0 ? (8.0f, 1.8f) : deg % 15 == 0 ? (5.5f, 1.4f) : (3.2f, 1.1f);
                var along = Direction(deg);
                float outer = radius - 3.2f;
                DrawLine(middle + along * outer, middle + along * (outer - length), Graduation, width, antialiased: true);
            }
            var bold = Palette.SerifBold;
            foreach (var (letter, deg) in new[] { ("N", 0), ("E", 90), ("S", 180), ("W", 270) })
            {
                var at = middle + Direction(deg) * BandMiddle;
                WindowArt.DrawText(this, bold, 13, letter, new Rect2(at.X - 10, at.Y - 7.5f, 20, 15), HorizontalAlignment.Center, WindowArt.Green, edge: 1, edgeColour: Graduation);
            }
            PlaceGems();
        }

        private static readonly Color PlateGroundColour = new("#020203"), ConeColour = new(1f, 0.86f, 0.5f, 0.22f);

        /// <summary>A unit vector on screen for a compass bearing (degrees clockwise from north), turned with the map.</summary>
        private Vector2 Direction(float degrees)
        {
            float a = Mathf.DegToRad(degrees) - ViewRotation;
            return new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
        }

        // ---------------------------------------------------------------- gems on the ring

        private readonly List<(Gem Gem, int Step)> _gems = new();

        /// <summary>Adds a small gem on the ring at NW plus <paramref name="step"/> steps along the band (negative toward W).</summary>
        public Gem AddGem(string sign, string tooltip, int step, Action pressed)
        {
            var gem = new Gem(sign) { TooltipText = tooltip };
            gem.Pressed += pressed;
            AddChild(gem);
            _gems.Add((gem, step));
            return gem;
        }

        /// <summary>The gems' spacing along the band: AC++'s 38 is for a ring of 248 and up; this smaller one keeps them clear of N and W.</summary>
        private const float GemStep = 32f;

        private void PlaceGems()
        {
            // The gems keep their place on the screen's NW whichever way the map turns.
            float r = BandMiddle;
            foreach (var (gem, step) in _gems)
            {
                float a = Mathf.DegToRad(-45f) + step * GemStep / r;
                var at = Size / 2f + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * r;
                gem.Position = (at - Gem.Box / 2f).Round();
            }
        }

        /// <summary>A small gem (28 across, <c>gem_sm</c>) with its sign, lit or not; hover and press looks as the pieces give them.</summary>
        public partial class Gem : Control
        {
            public static readonly Vector2 Box = new(28, 28);
            private readonly string _sign;
            private bool _hover, _held, _lit;

            public event Action? Pressed;

            public Gem(string sign)
            {
                _sign = sign;
                Size = CustomMinimumSize = Box;
                MouseFilter = MouseFilterEnum.Stop;
                MouseDefaultCursorShape = CursorShape.PointingHand;
                MouseEntered += () => { _hover = true; QueueRedraw(); };
                MouseExited += () => { _hover = false; _held = false; QueueRedraw(); };
            }

            public bool Lit
            {
                get => _lit;
                set { _lit = value; QueueRedraw(); }
            }

            public override void _GuiInput(InputEvent e)
            {
                if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left } click) return;
                if (click.Pressed) _held = true;
                else if (_held)
                {
                    _held = false;
                    if (_hover) Pressed?.Invoke();
                }
                QueueRedraw();
                AcceptEvent();
            }

            public override void _Draw()
            {
                string body = _lit ? "gem_sm_on" : "gem_sm_off";
                string look = _held ? (_lit ? "gem_sm_on_held" : "gem_sm_held") : _hover ? body + "_hover" : body;
                WindowArt.DrawPiece(this, AcuiArt.Get(look) is null ? body : look, new Vector2(-14, -14));
                WindowArt.DrawPiece(this, _sign + (_lit ? "_on" : "_off"), new Vector2(-4, -4));
            }
        }

        /// <summary>Points the shader at the detailed patch when it covers the view, else at the world map.</summary>
        private void UpdateFace(float radius)
        {
            MapImage? map = null;
            Texture2D? texture = null;
            if (HasCentre && !InDungeon)
            {
                if (WorldMapService.Local is { } local && WorldMapService.LocalTexture is { } lt && Covers(local, RangeMetres * 1.42f))
                    (map, texture) = (local, lt);
                else if (WorldMapService.World is { } world && WorldMapService.WorldTexture is { } wt)
                    (map, texture) = (world, wt);
            }
            _material.SetShaderParameter("has_map", map is null ? 0f : 1f);
            _material.SetShaderParameter("sea", InDungeon ? DungeonGround : SeaGround);
            if (map is not null)
            {
                var uv = map.ToUv(Centre.X, Centre.Y);
                _material.SetShaderParameter("map_tex", texture!);
                _material.SetShaderParameter("centre_uv", new Vector2(uv.X, uv.Y));
                _material.SetShaderParameter("half_uv", new Vector2(RangeMetres / map.WidthMetres, RangeMetres / map.HeightMetres) * (radius / MapRadius));
            }
            _material.SetShaderParameter("rotation", ViewRotation);
            _material.SetShaderParameter("disc", (MapRadius + 1f) / radius);
            _face.Texture = texture ?? _face.Placeholder;
            _face.QueueRedraw();
        }

        private bool Covers(MapImage map, float reach) =>
            Centre.X - reach >= map.WestEdge && Centre.X + reach <= map.WestEdge + map.WidthMetres
            && Centre.Y - reach >= map.SouthEdge && Centre.Y + reach <= map.SouthEdge + map.HeightMetres;

        private static readonly Color RouteLine = new(0.96f, 0.92f, 0.70f, 0.55f), RouteNext = new("#79D279");

        /// <summary>The route: a thin line through its waypoints, a dot on each, the next one green.</summary>
        private void DrawRoute(Vector2 middle, float scale, float mapRadius, IReadOnlyList<Vector2> points, int next)
        {
            float inside = mapRadius - 2f;
            Vector2 At(Vector2 p) => middle + ToScreen(p.X - Centre.X, p.Y - Centre.Y, scale);
            bool In(Vector2 s) => (s - middle).Length() <= inside;
            for (int i = 1; i < points.Count; i++)
            {
                var a = At(points[i - 1]);
                var b = At(points[i]);
                if (In(a) && In(b)) DrawLine(a, b, RouteLine, 1.2f, antialiased: true);
            }
            for (int i = 0; i < points.Count; i++)
            {
                var at = At(points[i]);
                if (!In(at)) continue;
                if (i == next) { DrawCircle(at, 3.2f, Colors.Black); DrawCircle(at, 2.4f, RouteNext); }
                else DrawCircle(at, 1.6f, RouteLine);
            }
        }

        /// <summary>
        /// The Compass's character arrow at the centre (gold #FFB020, edge #281D0E 1.5 wide, a notched
        /// tail), two thirds of its size for the smaller ring: points up when the map turns, along the heading when north-up.
        /// </summary>
        private void DrawPlayerArrow(Vector2 middle)
        {
            float angle = Heading - ViewRotation; // 0 = up, clockwise
            var forward = new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle));
            var right = new Vector2(-forward.Y, forward.X);
            // A faint cone ahead, the way the camera looks, so facing reads at a glance in tight rooms.
            float cone = MapRadius * 0.55f, spread = Mathf.DegToRad(30f);
            var fan = new List<Vector2> { middle };
            for (int i = 0; i <= 8; i++)
            {
                float a = angle - spread + 2 * spread * i / 8f;
                fan.Add(middle + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * cone);
            }
            var shades = fan.Select((_, i) => i == 0 ? ConeColour : ConeColour with { A = 0f }).ToArray();
            DrawPolygon([.. fan], shades);

            var tip = middle + forward * 12f;
            var tail = middle - forward * 10f;
            var points = new[] { tip, tail + right * 8.5f, middle - forward * 4f, tail - right * 8.5f };
            DrawColoredPolygon(points, ArrowFill);
            DrawPolyline([points[0], points[1], points[2], points[3], points[0]], ArrowEdge, 1.5f, antialiased: true);
        }

        /// <summary>The shader-drawn map disc, behind the radar's own drawing.</summary>
        private partial class Face : Control
        {
            public Texture2D Placeholder { get; } = ImageTexture.CreateFromImage(Image.CreateEmpty(1, 1, false, Image.Format.Rgba8));
            public Texture2D? Texture;
            public override void _Draw()
            {
                if (Texture is not null) DrawTextureRect(Texture, new Rect2(Vector2.Zero, Size), false);
            }
        }
    }
}
