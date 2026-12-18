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
/// facing arrow, the map coordinates and the town or landblock name. Zoom with the mouse wheel or
/// the +/- buttons; the compass button switches between rotating and north-up.
/// </summary>
public partial class Minimap : VBoxContainer
{
    /// <summary>Default radius of the radar, in AC units (metres).</summary>
    public const float Range = 120f;
    public const float MinRange = 30f;
    public const float MaxRange = 4000f;
    private const float Diameter = 180f;

    private readonly Label _coordinates;
    private readonly Label _place;
    private readonly Radar _radar;
    private readonly Button _modeButton;

    public Minimap()
    {
        AddThemeConstantOverride("separation", 4);

        var plate = new PanelContainer();
        plate.AddThemeStyleboxOverride("panel", HudArt.ThinPanel(margin: 4));
        AddChild(plate);
        var lines = new VBoxContainer();
        lines.AddThemeConstantOverride("separation", 0);
        plate.AddChild(lines);

        _coordinates = new Label { Text = "--", HorizontalAlignment = HorizontalAlignment.Center };
        _coordinates.AddThemeColorOverride("font_color", HudArt.Gold);
        _coordinates.AddThemeFontSizeOverride("font_size", 14);
        lines.AddChild(_coordinates);
        _place = new Label { Text = "", HorizontalAlignment = HorizontalAlignment.Center, Visible = false };
        _place.AddThemeColorOverride("font_color", HudArt.Ink);
        _place.AddThemeFontSizeOverride("font_size", 12);
        lines.AddChild(_place);

        _radar = new Radar { CustomMinimumSize = new Vector2(Diameter, Diameter), MouseFilter = MouseFilterEnum.Stop };
        _radar.Zoomed += () => _radar.QueueRedraw();
        AddChild(_radar);

        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        buttons.AddThemeConstantOverride("separation", 4);
        AddChild(buttons);
        buttons.AddChild(SmallButton("-", "Zoom out", () => _radar.Zoom(1.5f)));
        _modeButton = SmallButton("N", "North-up / rotating", ToggleNorthUp);
        buttons.AddChild(_modeButton);
        buttons.AddChild(SmallButton("+", "Zoom in", () => _radar.Zoom(1f / 1.5f)));
        UpdateModeButton();
    }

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
        set { _radar.RangeMetres = Math.Clamp(value, MinRange, MaxRange); _radar.QueueRedraw(); }
    }

    public override void _Ready()
    {
        Dats ??= WorldMapService.FindDats(this);
        if (Dats is not null) WorldMapService.RequestWorld(Dats);
        WorldMapService.Changed += OnMapsChanged;
    }

    public override void _ExitTree() => WorldMapService.Changed -= OnMapsChanged;

    public override void _Process(double delta) => WorldMapService.Poll();

    private void OnMapsChanged() => _radar.QueueRedraw();

    /// <summary>Recentres the radar on the player and updates the heading arrow, coordinates and place name.</summary>
    public void SetPlayerPosition(AcClient.Core.World.Position position)
    {
        var global = position.Global;
        _coordinates.Text = MapCoordinates.FromGlobal(global).ToString();
        var town = Towns.Near(global.X, global.Y);
        _place.Text = town?.Name ?? (position.IsIndoors ? $"Indoors ({position.Cell >> 16:X4})" : $"Landblock {position.Cell >> 16:X4}");
        _place.Visible = true;
        _radar.Centre = global;
        _radar.Heading = position.Heading;
        _radar.Indoors = position.IsIndoors;
        _radar.HasCentre = true;
        if (Dats is not null && !position.IsIndoors) WorldMapService.RequestLocal(Dats, position.LandblockX, position.LandblockY);
        _radar.QueueRedraw();
    }

    /// <summary>Replaces the blips with the given objects, skipping the player, hidden objects and anything not in the world.</summary>
    public void SetObjects(IReadOnlyCollection<WorldObject> objects, uint? playerGuid)
    {
        _radar.Blips.Clear();
        foreach (var o in objects)
        {
            if (o.Guid == playerGuid || !o.IsInWorld) continue;
            if ((o.DescriptionFlags & ObjectDescriptionFlags.UiHidden) != 0) continue;
            var global = o.Position!.Value.Global;
            var kind = RadarBlips.Classify(o);
            _radar.Blips.Add(new Blip(global.X, global.Y, ToColor(RadarBlips.ColourOf(kind)), RadarBlips.SizeOf(kind), kind));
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
        _modeButton.Text = _radar.NorthUp ? "N" : "@";
        _modeButton.TooltipText = _radar.NorthUp ? "North-up (click to turn with you)" : "Turning with you (click for north-up)";
    }

    private static Button SmallButton(string text, string tooltip, Action pressed)
    {
        var b = new Button { Text = text, TooltipText = tooltip, CustomMinimumSize = new Vector2(28, 22), FocusMode = FocusModeEnum.None };
        b.AddThemeFontSizeOverride("font_size", 13);
        b.Pressed += pressed;
        return b;
    }

    /// <summary>One dot: a global east/north position, a colour, a size in pixels and what it is.</summary>
    private readonly record struct Blip(float East, float North, Color Colour, float Radius, BlipKind Kind);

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
            void fragment() {
                vec2 p = UV * 2.0 - 1.0;
                float r = length(p);
                float c = cos(rotation), s = sin(rotation);
                vec2 q = vec2(p.x * c - p.y * s, p.x * s + p.y * c);
                vec2 uv = centre_uv + q * half_uv;
                vec4 col = texture(map_tex, uv);
                if (has_map < 0.5 || uv.x < 0.0 || uv.y < 0.0 || uv.x > 1.0 || uv.y > 1.0) col = sea;
                col.rgb *= mix(1.0, 0.65, smoothstep(0.7, 1.0, r));
                COLOR = vec4(col.rgb, (1.0 - smoothstep(0.985, 1.0, r)) * 0.95);
            }
            """;

        public readonly List<Blip> Blips = new();
        public AcVector3 Centre;
        public float Heading;
        public bool HasCentre;
        public bool Indoors;
        public bool NorthUp;
        public float RangeMetres = Range;
        public event Action? Zoomed;

        private readonly ShaderMaterial _material = new() { Shader = new Shader { Code = ShaderCode } };
        private readonly Face _face;

        public Radar()
        {
            _face = new Face { Material = _material, MouseFilter = MouseFilterEnum.Ignore };
            _face.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(_face);
            _face.ShowBehindParent = true;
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

        public override void _Draw()
        {
            float radius = Size.X / 2f;
            var middle = Size / 2f;
            float scale = (radius - 4f) / RangeMetres;

            UpdateFace(radius);

            if (HasCentre)
            {
                // Range ring at half radius, labelled.
                DrawArc(middle, radius * 0.5f, 0, Mathf.Tau, 48, new Color(1, 1, 1, 0.18f), 1f, antialiased: true);
                foreach (var blip in Blips)
                {
                    var offset = ToScreen(blip.East - Centre.X, blip.North - Centre.Y, scale);
                    if (offset.Length() > radius - 5f) continue;
                    DrawBlip(middle + offset, blip);
                }
                DrawPlayerArrow(middle);
            }
            else DrawCircle(middle, radius, HudArt.Ground with { A = 0.92f });

            // The rim: the ACUI meters' bevel, gold above and bronze below.
            HudArt.DrawBevelRing(this, middle, radius - 2f, 3.5f);
            DrawArc(middle, radius - 4.3f, 0, Mathf.Tau, 64, new Color(0, 0, 0, 0.6f), 1f, antialiased: true);

            var font = GetThemeDefaultFont();
            // The N marker sits on the ring where north is.
            var north = middle + new Vector2(0, -(radius - 9f)).Rotated(-ViewRotation);
            DrawCircle(north, 9f, new Color(0.07f, 0.06f, 0.05f, 0.97f));
            HudArt.DrawBevelRing(this, north, 8.5f, 1.6f);
            DrawString(font, north + new Vector2(-9f, 5f), "N", HorizontalAlignment.Center, 18f, 13, HudArt.Gold);

            string range = RangeMetres >= 1000 ? $"{RangeMetres / 1000f:0.#} km" : $"{RangeMetres:0} m";
            DrawString(font, new Vector2(middle.X - 30f, Size.Y - 8f), range, HorizontalAlignment.Center, 60f, 11, new Color(HudArt.Ink, 0.9f));
        }

        /// <summary>Points the shader at the detailed patch when it covers the view, else at the world map.</summary>
        private void UpdateFace(float radius)
        {
            MapImage? map = null;
            Texture2D? texture = null;
            if (HasCentre && !Indoors)
            {
                if (WorldMapService.Local is { } local && WorldMapService.LocalTexture is { } lt && Covers(local, RangeMetres * 1.42f))
                    (map, texture) = (local, lt);
                else if (WorldMapService.World is { } world && WorldMapService.WorldTexture is { } wt)
                    (map, texture) = (world, wt);
            }
            _material.SetShaderParameter("has_map", map is null ? 0f : 1f);
            if (map is not null)
            {
                var uv = map.ToUv(Centre.X, Centre.Y);
                _material.SetShaderParameter("map_tex", texture!);
                _material.SetShaderParameter("centre_uv", new Vector2(uv.X, uv.Y));
                _material.SetShaderParameter("half_uv", new Vector2(RangeMetres / map.WidthMetres, RangeMetres / map.HeightMetres) * (radius / (radius - 4f)));
            }
            _material.SetShaderParameter("rotation", ViewRotation);
            _face.Texture = texture ?? _face.Placeholder;
            _face.QueueRedraw();
        }

        private bool Covers(MapImage map, float reach) =>
            Centre.X - reach >= map.WestEdge && Centre.X + reach <= map.WestEdge + map.WidthMetres
            && Centre.Y - reach >= map.SouthEdge && Centre.Y + reach <= map.SouthEdge + map.HeightMetres;

        private void DrawBlip(Vector2 at, Blip blip)
        {
            float r = blip.Radius;
            switch (blip.Kind)
            {
                case BlipKind.Portal:
                    DrawCircle(at, r + 1f, Colors.Black);
                    DrawCircle(at, r, blip.Colour);
                    DrawCircle(at, r * 0.45f, Colors.Black);
                    break;
                case BlipKind.LifeStone:
                    var diamond = new[] { at + new Vector2(0, -r - 1), at + new Vector2(r + 1, 0), at + new Vector2(0, r + 1), at + new Vector2(-r - 1, 0) };
                    DrawColoredPolygon(diamond, blip.Colour);
                    DrawPolyline([.. diamond, diamond[0]], Colors.Black, 1f, antialiased: true);
                    break;
                default:
                    DrawCircle(at, r + 0.8f, new Color(0, 0, 0, 0.85f));
                    DrawCircle(at, r, blip.Colour);
                    break;
            }
        }

        /// <summary>A gold arrowhead at the centre: points up when the map turns, along the heading when north-up.</summary>
        private void DrawPlayerArrow(Vector2 middle)
        {
            float angle = Heading - ViewRotation; // 0 = up, clockwise
            var forward = new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle));
            var right = new Vector2(-forward.Y, forward.X);
            var tip = middle + forward * 9f;
            var tail = middle - forward * 6f;
            var points = new[] { tip, tail + right * 6f, middle - forward * 2.5f, tail - right * 6f };
            DrawColoredPolygon(points, Palette.Gold);
            DrawPolyline([points[0], points[1], points[2], points[3], points[0]], Colors.Black, 1.2f, antialiased: true);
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
