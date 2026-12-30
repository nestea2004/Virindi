using AcClient.Core.Dat;
using AcClient.Core.World.Map;
using Godot;
using Virindi.Ui.Options;
using Virindi.World;
using AcVector3 = System.Numerics.Vector3;

namespace Virindi.Ui.Map;

/// <summary>
/// The map's picture and what is drawn over it: names of places on dark plates with a stem down to
/// their spot (the more important first, the rest where there is room), your character, and the
/// place picked. Left-drag moves the ground, right-drag turns the view, the wheel zooms about the
/// pointer, a click picks a place or a spot, a double click goes closer, and on a dungeon it (or
/// a shift-click) opens the dungeon's own map. A click on a portal moves the map to where it leads.
/// </summary>
public partial class AtlasCanvas : Control
{
    private readonly TextureRect _picture = new() { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore };
    private readonly Overlay _overlay;
    private List<MapPlace> _places = MapPlaces.TownsOnly();
    private readonly List<(Rect2 Box, MapPlace Place)> _shown = new();
    private readonly List<(Rect2 Box, MapPlace Place)> _feet = new(); // the portals themselves, under their names
    private readonly HashSet<PlaceKind> _hidden = new() { PlaceKind.Npc };
    private MapPlace? _hover, _clicked;
    private Vector2 _pressedAt;
    private bool _panning, _turning, _moved;

    public AtlasCanvas()
    {
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Stop;
        _picture.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_picture);
        _overlay = new Overlay(this) { MouseFilter = MouseFilterEnum.Ignore };
        _overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_overlay);
        Resized += Fit;
    }

    /// <summary>The 3D world, once <see cref="Open"/> made it.</summary>
    public AtlasWorld? World { get; private set; }
    /// <summary>What the pointer is over on the ground (metres), or null.</summary>
    public event Action<AcVector3?>? Hovered;
    /// <summary>A place, or a bare spot, was clicked.</summary>
    public event Action<MapPlace?, AcVector3>? Picked;
    /// <summary>A dungeon was double-clicked or shift-clicked.</summary>
    public event Action<MapPlace>? Opened;

    public AcVector3 Player;
    public float Heading;
    /// <summary>Your character stands somewhere the map can show (not in a dungeon).</summary>
    public bool HasPlayer;
    /// <summary>The place picked, always named whatever the layers say.</summary>
    public MapPlace? Marked { get; private set; }

    public List<MapPlace> Places { get => _places; set { _places = value; _overlay.QueueRedraw(); } }

    /// <summary>Where the picked portal sends you, ringed on the ground.</summary>
    public MapCoordinates? Arrival { get; private set; }

    public void Mark(MapPlace? place, MapCoordinates? arrival = null) { (Marked, Arrival) = (place, arrival); _overlay.QueueRedraw(); }
    public void Repaint() => _overlay.QueueRedraw();
    public bool Shows(PlaceKind kind) => !_hidden.Contains(kind);

    public void SetLayer(PlaceKind kind, bool on)
    {
        if (on) _hidden.Remove(kind); else _hidden.Add(kind);
        _overlay.QueueRedraw();
    }

    /// <summary>Makes the 3D world the first time the map is opened.</summary>
    public void Open(DatCollection dats, ModelCache models, Texture2DArray? ground, CellBuilder? cells)
    {
        if (World is not null) return;
        World = new AtlasWorld(dats, models, ground, cells);
        AddChild(World);
        World.Moved += _overlay.QueueRedraw;
        _picture.Texture = World.GetTexture();
        Fit();
        World.Begin();
    }

    // The picture is drawn at the screen's own pixels, whatever the interface scale.
    private float Pixels => IsInsideTree() ? GetTree().Root.ContentScaleFactor : 1;

    private void Fit()
    {
        if (World is null || Size.X < 8 || Size.Y < 8) return;
        World.Size = new Vector2I((int)(Size.X * Pixels), (int)(Size.Y * Pixels));
        World.Redraw();
    }

    private Vector2? Show(float x, float y) => World?.Show(x, y) is { } p ? p / Pixels : null;

    // ------------------------------------------------------------------ the mouse

    public override void _GuiInput(InputEvent e)
    {
        if (World is not { Ready3D: true } world) return;
        switch (e)
        {
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel:
                world.Zoom(wheel.ButtonIndex == MouseButton.WheelUp ? 0.8f : 1.25f, wheel.Position * Pixels);
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } left:
                if (left.Pressed)
                {
                    // The first click already followed the portal: the second is not for what is under the pointer now.
                    if (left.DoubleClick && _clicked?.Exit is not null) { _panning = false; AcceptEvent(); break; }
                    (_panning, _moved, _pressedAt) = (true, false, left.Position);
                    // The first click may have moved the name from under the pointer: it still counts.
                    var on = At(left.Position) ?? (left.DoubleClick ? _clicked : null);
                    if ((left.DoubleClick || left.ShiftPressed) && on is { Kind: PlaceKind.Dungeon })
                    {
                        (_panning, _clicked) = (false, null); // letting go is not another click
                        Opened?.Invoke(on);
                    }
                    else if (left.DoubleClick && on is null && world.Pick(left.Position * Pixels) is { } spot)
                    {
                        world.GoTo(spot.X, spot.Y, world.Span * 0.35f);
                        _moved = true;
                    }
                }
                else
                {
                    if (_panning && !_moved) Click(left.Position);
                    _panning = false;
                }
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right or MouseButton.Middle } right:
                _turning = right.Pressed;
                AcceptEvent();
                break;
            case InputEventMouseMotion motion:
                if (_panning)
                {
                    if (!_moved && motion.Position.DistanceTo(_pressedAt) > 4) _moved = true;
                    if (_moved) world.Drag((motion.Position - motion.Relative) * Pixels, motion.Position * Pixels);
                }
                else if (_turning) world.Turn(motion.Relative.X * 0.006f, motion.Relative.Y * 0.005f);
                var over = At(motion.Position);
                if (over != _hover) { _hover = over; _overlay.QueueRedraw(); }
                MouseDefaultCursorShape = _panning && _moved ? CursorShape.Drag : over is null ? CursorShape.Arrow : CursorShape.PointingHand;
                Hovered?.Invoke(world.Pick(motion.Position * Pixels));
                AcceptEvent();
                break;
        }
    }

    public override void _Notification(int what)
    {
        if (what != NotificationMouseExit) return;
        _hover = null;
        Hovered?.Invoke(null);
        _overlay.QueueRedraw();
    }

    /// <summary>For previews: the middle of the plate naming <paramref name="name"/>, if it is on the picture.</summary>
    public Vector2? PlateOf(string name) => _shown.Where(s => s.Place.Name == name).Select(s => (Vector2?)s.Box.GetCenter()).FirstOrDefault();

    /// <summary>For previews: the middle of the swirl under the name of <paramref name="name"/>, if it is on the picture.</summary>
    public Vector2? SwirlOf(string name) => _feet.Where(f => f.Place.Name == name).Select(f => (Vector2?)f.Box.GetCenter()).FirstOrDefault();

    /// <summary>The place whose name is drawn at a point of the canvas.</summary>
    public MapPlace? At(Vector2 p)
    {
        for (int i = _shown.Count - 1; i >= 0; i--)
            if (_shown[i].Box.HasPoint(p)) return _shown[i].Place;
        foreach (var (box, place) in _feet)
            if (box.HasPoint(p)) return place;
        return null;
    }

    private void Click(Vector2 p)
    {
        _clicked = At(p);
        if (_clicked is { } place) Picked?.Invoke(place, new AcVector3(place.Global, World!.HeightAt(place.Global.X, place.Global.Y)));
        else if (World!.Pick(p * Pixels) is { } spot) Picked?.Invoke(null, spot);
    }

    // ------------------------------------------------------------------ names

    /// <summary>The widest view (metres up the picture) each kind of place is named in.</summary>
    private static float NamedWithin(MapPlace p) => p.Kind switch
    {
        PlaceKind.Town => p.Major ? float.MaxValue : 16000,
        PlaceKind.Dungeon => 9000,
        PlaceKind.Lifestone => 6000,
        PlaceKind.Portal => 4000,
        PlaceKind.Vendor => 500,
        _ => 300,
    };

    public static Color ColourOf(PlaceKind kind) => kind switch
    {
        PlaceKind.Town => Color.FromHtml("#E8C45A"),
        PlaceKind.Dungeon => Color.FromHtml("#E58A5C"),
        PlaceKind.Lifestone => Color.FromHtml("#7CB8FF"),
        PlaceKind.Portal => Color.FromHtml("#C79BFF"),
        PlaceKind.Vendor => Color.FromHtml("#8FD98A"),
        _ => Color.FromHtml("#D8D2C4"),
    };

    /// <summary>A small picture of the kind of place, about 12 across.</summary>
    public static void DrawIcon(CanvasItem on, PlaceKind kind, Vector2 at, float s = 1)
    {
        var colour = ColourOf(kind);
        switch (kind)
        {
            case PlaceKind.Town: // a house
                on.DrawColoredPolygon([at + new Vector2(0, -6) * s, at + new Vector2(6, 0) * s, at + new Vector2(-6, 0) * s], colour);
                on.DrawRect(new Rect2(at + new Vector2(-4, 0) * s, new Vector2(8, 5) * s), colour);
                on.DrawRect(new Rect2(at + new Vector2(-1, 1) * s, new Vector2(2, 4) * s), Colors.Black);
                break;
            case PlaceKind.Dungeon: // an arch
                on.DrawCircle(at + new Vector2(0, -1) * s, 5 * s, colour);
                on.DrawRect(new Rect2(at + new Vector2(-5, -1) * s, new Vector2(10, 6) * s), colour);
                on.DrawCircle(at + new Vector2(0, 0) * s, 2.6f * s, Colors.Black);
                on.DrawRect(new Rect2(at + new Vector2(-2.6f, 0) * s, new Vector2(5.2f, 5) * s), Colors.Black);
                break;
            case PlaceKind.Lifestone: // a crystal
                on.DrawColoredPolygon([at + new Vector2(0, -7) * s, at + new Vector2(4, -1) * s, at + new Vector2(0, 6) * s, at + new Vector2(-4, -1) * s], colour);
                on.DrawLine(at + new Vector2(0, -7) * s, at + new Vector2(0, 6) * s, new Color(1, 1, 1, 0.6f), 1);
                break;
            case PlaceKind.Portal: // a ring
                on.DrawArc(at, 4.5f * s, 0, Mathf.Tau, 20, colour, 2.2f * s, true);
                on.DrawCircle(at, 1.6f * s, colour);
                break;
            case PlaceKind.Vendor: // a coin
                on.DrawCircle(at, 5 * s, colour);
                on.DrawRect(new Rect2(at + new Vector2(-1, -3) * s, new Vector2(2, 6) * s), Colors.Black);
                break;
            default:
                on.DrawCircle(at + new Vector2(0, -3) * s, 2.6f * s, colour);
                on.DrawColoredPolygon([at + new Vector2(0, -1) * s, at + new Vector2(4, 5) * s, at + new Vector2(-4, 5) * s], colour);
                break;
        }
    }

    private void Draw(Control on)
    {
        _shown.Clear();
        _feet.Clear();
        var font = Palette.SerifBold;
        if (World is not { Ready3D: true } world)
        {
            on.DrawString(font, new Vector2(0, Size.Y / 2), "Reading the land of Dereth...", HorizontalAlignment.Center, Size.X, 18, Palette.Text);
            return;
        }
        float span = world.Span;
        var middle = world.Target;
        float reach = span * 4;
        var taken = new List<Rect2>();
        bool Free(Rect2 r)
        {
            foreach (var t in taken) if (t.Intersects(r)) return false;
            return true;
        }

        // Settle who gets room first, then draw the far ones first so near plates lie on top.
        var plates = new List<(MapPlace Place, Vector2 At, Rect2 Box, int Size)>();
        var dots = new List<(MapPlace Place, Vector2 At)>();
        void Try(MapPlace p, bool always)
        {
            if (Show(p.Global.X, p.Global.Y) is not { } at) return;
            int size = p.Kind == PlaceKind.Town && p.Major ? 14 : 12;
            float width = MathF.Ceiling(font.GetStringSize(p.Name, HorizontalAlignment.Left, -1, size).X) + 27;
            var box = new Rect2((at + new Vector2(-width / 2, -20 - 14)).Round(), new Vector2(width, 20));
            if (!always && !Free(box.Grow(2))) { if (span < NamedWithin(p) / 2) dots.Add((p, at)); return; }
            taken.Add(box.Grow(2));
            plates.Add((p, at, box, size));
        }
        if (Marked is { } marked) Try(marked, true);
        foreach (var kind in Enum.GetValues<PlaceKind>())
        {
            if (_hidden.Contains(kind)) continue;
            foreach (bool major in new[] { true, false })
                foreach (var p in _places)
                    if (p.Kind == kind && p.Major == major && p != Marked && span <= NamedWithin(p) && System.Numerics.Vector2.Distance(p.Global, middle) < reach) Try(p, false);
        }
        foreach (var (p, at) in dots)
        {
            on.DrawCircle(at, 3.5f, Colors.Black);
            on.DrawCircle(at, 2.5f, ColourOf(p.Kind));
            _shown.Add((new Rect2(at - new Vector2(6, 6), new Vector2(12, 12)), p));
        }
        foreach (var (p, at, box, size) in plates.OrderBy(p => p.At.Y))
        {
            bool lit = p == _hover, chosen = p == Marked;
            var colour = chosen ? MenuKit.Value : ColourOf(p.Kind);
            on.DrawLine(new Vector2(at.X, box.End.Y), at, new Color(0, 0, 0, 0.7f), 3);
            on.DrawLine(new Vector2(at.X, box.End.Y), at, colour, 1);
            on.DrawCircle(at, 4, Colors.Black);
            on.DrawCircle(at, 2.8f, colour);
            on.DrawRect(box, lit ? new Color(0.2f, 0.16f, 0.1f, 0.96f) : new Color(0.05f, 0.045f, 0.04f, 0.84f));
            on.DrawRect(box, lit || chosen ? colour : new Color(MenuKit.Line, 0.85f), false, 1);
            DrawIcon(on, p.Kind, box.Position + new Vector2(11, 10));
            on.DrawString(font, new Vector2(box.Position.X + 21, box.Position.Y + 15), p.Name, HorizontalAlignment.Left, -1, size, lit ? Colors.White : chosen ? MenuKit.Value : MenuKit.Ink);
            _shown.Add((box, p));
            if (p.HasPortal)
            {
                float tall = Math.Max(14, 5 * Size.Y / span); // about 5 m of swirl
                _feet.Add((new Rect2(at + new Vector2(-tall / 2, 7 - tall), new Vector2(tall, tall)), p));
            }
        }
        if (Arrival is { } end && Show(end.Global.X, end.Global.Y) is { } landing)
        {
            foreach (var (r, wide) in new[] { (15f, 5f), (15f, 2.5f), (5f, 2.5f) })
                on.DrawArc(landing, r, 0, Mathf.Tau, 32, wide > 4 ? new Color(0, 0, 0, 0.7f) : ColourOf(PlaceKind.Portal), wide, true);
            on.DrawStringOutline(font, landing + new Vector2(-100, 32), "You arrive here", HorizontalAlignment.Center, 200, 13, 5, Colors.Black);
            on.DrawString(font, landing + new Vector2(-100, 32), "You arrive here", HorizontalAlignment.Center, 200, 13, ColourOf(PlaceKind.Portal));
        }
        if (HasPlayer) DrawPlayer(on);
        DrawCompass(on, world.Yaw);
        DrawScale(on, world);
    }

    /// <summary>Your character: an arrow lying on the ground, pointing the way you face.</summary>
    private void DrawPlayer(Control on)
    {
        if (Show(Player.X, Player.Y) is not { } at) return;
        float metres = World!.Span / Math.Max(1, Size.Y); // a pixel's worth of ground
        Vector2 Ahead(float turn, float pixels)
        {
            float a = Heading + turn;
            return Show(Player.X + MathF.Sin(a) * pixels * metres, Player.Y + MathF.Cos(a) * pixels * metres) ?? at;
        }
        var points = new[] { Ahead(0, 15), Ahead(2.4f, 13), Ahead(MathF.PI, 5), Ahead(-2.4f, 13) };
        on.DrawCircle(at, 18, new Color(1f, 0.82f, 0.3f, 0.2f));
        on.DrawArc(at, 18, 0, Mathf.Tau, 32, new Color(1f, 0.82f, 0.3f, 0.7f), 1.5f, true);
        for (int i = 0; i < 4; i++) on.DrawPrimitive([at, points[i], points[(i + 1) % 4]], Enumerable.Repeat(new Color(1f, 0.35f, 0.25f), 3).ToArray(), []);
        on.DrawPolyline([.. points, points[0]], Colors.White, 1.5f, true);
    }

    private void DrawCompass(Control on, float yaw)
    {
        var c = new Vector2(38, Size.Y - 38);
        on.DrawCircle(c, 25, new Color(0.05f, 0.045f, 0.04f, 0.75f));
        on.DrawArc(c, 25, 0, Mathf.Tau, 40, MenuKit.Line, 1.5f, true);
        var north = new Vector2(-MathF.Sin(yaw), -MathF.Cos(yaw));
        var side = new Vector2(-north.Y, north.X);
        on.DrawColoredPolygon([c + north * 13, c + side * 4, c - side * 4], Color.FromHtml("#E2574C"));
        on.DrawColoredPolygon([c - north * 13, c - side * 4, c + side * 4], MenuKit.Muted);
        on.DrawString(Palette.SerifBold, c + north * 19 + new Vector2(-10, 4), "N", HorizontalAlignment.Center, 20, 11, MenuKit.Gold);
    }

    /// <summary>A bar of a round length, in map units (240 m) or metres, true at the middle of the picture.</summary>
    private void DrawScale(Control on, AtlasWorld world)
    {
        float perPixel = world.Span / Size.Y;
        float best = 10;
        foreach (float m in new[] { 10f, 24, 60, 120, 240, 480, 1200, 2400, 4800, 12000 }) if (m / perPixel <= 150) best = m;
        float w = best / perPixel;
        var at = new Vector2(80, Size.Y - 22);
        on.DrawRect(new Rect2(at - new Vector2(1, 1), new Vector2(w + 2, 5)), Colors.Black);
        on.DrawRect(new Rect2(at, new Vector2(w, 3)), MenuKit.Gold);
        string text = best >= 240 ? $"{best / 240:0.#} map {(best == 240 ? "unit" : "units")}" : $"{best:0} m";
        on.DrawStringOutline(Palette.SerifBold, at + new Vector2(0, -6), text, HorizontalAlignment.Left, -1, 12, 4, Colors.Black);
        on.DrawString(Palette.SerifBold, at + new Vector2(0, -6), text, HorizontalAlignment.Left, -1, 12, MenuKit.Ink);
    }

    private sealed partial class Overlay(AtlasCanvas canvas) : Control
    {
        public override void _Draw() => canvas.Draw(this);
    }
}
