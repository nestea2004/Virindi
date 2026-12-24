using AcClient.Core.Plugins.Rynth;
using Godot;
using Virindi.World;
using AcPosition = AcClient.Core.World.Position;
using SysVector2 = System.Numerics.Vector2;
using SysVector3 = System.Numerics.Vector3;

namespace Virindi.Plugins;

/// <summary>
/// The rings, lines and triangles plugins mark the world with (RynthAi's route, RynthVision's radar
/// ring). As in RynthCore, the marks last one tick: they're wiped before the plugins' turns and the
/// plugins give them again. The mesh is rebuilt only when this tick's marks differ from the last.
/// </summary>
public partial class PluginView : MeshInstance3D, IRynthView
{
    private readonly record struct Corner(Vector3 At, Color Colour);
    private const int RingSides = 32, Most = 60_000;

    private readonly Func<AcPosition?> _player;
    private readonly List<Corner> _corners = new();  // this tick's, as the plugins give them
    private readonly List<Corner> _shown = new();    // the last committed tick's, in the mesh
    private readonly ImmediateMesh _mesh = new();
    private bool _changed;
    private System.Numerics.Vector3 _origin, _shownOrigin;

    public PluginView(Func<AcPosition?> player)
    {
        _player = player;
        Name = "PluginMarks";
        Mesh = _mesh;
        CastShadow = ShadowCastingSetting.Off;
        MaterialOverride = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
    }

    public uint LightFloor { get => DungeonLight.Floor; set => DungeonLight.Floor = value; }
    public (uint Client, uint Applied) Ambient => (DungeonLight.Asked, DungeonLight.Drawn);

    // The floor goes with the plugins that set it.
    public override void _ExitTree() => DungeonLight.Floor = 0;

    private Vector3 Spot(SysVector3 local) =>
        _player() is { } me ? AcSpace.ToGodot(me.Global - me.Local + local) : Vector3.Zero;

    private static Color Of(uint argb) => new((argb >> 16 & 255) / 255f, (argb >> 8 & 255) / 255f, (argb & 255) / 255f, (argb >> 24) / 255f);

    public SysVector2 Size => GetViewport()?.GetVisibleRect().Size * GetTree().Root.ContentScaleFactor is { } s ? new(s.X, s.Y) : default;

    public bool Project(SysVector3 at, out SysVector2 screen)
    {
        screen = default;
        if (!IsInsideTree() || GetViewport().GetCamera3D() is not { } camera) return false;
        var spot = Spot(at);
        if (camera.IsPositionBehind(spot)) return false;
        var s = camera.UnprojectPosition(spot) * GetTree().Root.ContentScaleFactor; // plugins draw in real pixels
        screen = new(s.X, s.Y);
        return true;
    }

    public void Clear() => _corners.Clear();

    public void BeginFrame() => _corners.Clear();

    public void CommitFrame()
    {
        if (_origin == _shownOrigin && _corners.Count == _shown.Count && System.Linq.Enumerable.SequenceEqual(_corners, _shown)) return;
        _shown.Clear();
        _shown.AddRange(_corners);
        _shownOrigin = _origin;
        _changed = true;
    }

    private void Add(Vector3 a, Vector3 b, Vector3 c, Color colour)
    {
        if (_corners.Count >= Most || !a.IsFinite() || !b.IsFinite() || !c.IsFinite()) return;
        if (_corners.Count == 0) _origin = AcSpace.Origin;
        _corners.Add(new(a, colour));
        _corners.Add(new(b, colour));
        _corners.Add(new(c, colour));
    }

    private void Four(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color colour) { Add(a, b, c, colour); Add(a, c, d, colour); }

    public void Ring(SysVector3 at, float radius, float thickness, float height, uint argb)
    {
        var (centre, colour) = (Spot(at), Of(argb));
        float inner = MathF.Max(0, radius - thickness / 2), outer = radius + thickness / 2;
        var up = new Vector3(0, MathF.Max(0.01f, height), 0);
        for (int i = 0; i < RingSides; i++)
        {
            Vector3 a = Vector3.Right.Rotated(Vector3.Up, Mathf.Tau * i / RingSides), b = Vector3.Right.Rotated(Vector3.Up, Mathf.Tau * (i + 1) / RingSides);
            Four(centre + a * inner + up, centre + a * outer + up, centre + b * outer + up, centre + b * inner + up, colour);
            Four(centre + a * outer, centre + a * outer + up, centre + b * outer + up, centre + b * outer, colour);
        }
    }

    public void Line(SysVector3 from, SysVector3 to, float thickness, uint argb)
    {
        Vector3 a = Spot(from), b = Spot(to), along = b - a;
        if (along.LengthSquared() < 1e-6f) return;
        along = along.Normalized();
        var side = along.Cross(MathF.Abs(along.Y) > 0.95f ? Vector3.Right : Vector3.Up).Normalized();
        var over = side.Cross(along) * (thickness / 2);
        side *= thickness / 2;
        var colour = Of(argb);
        Four(a - side, a + side, b + side, b - side, colour); // a cross of two ribbons shows from every side
        Four(a - over, a + over, b + over, b - over, colour);
    }

    public void Triangle(SysVector3 a, SysVector3 b, SysVector3 c, uint argb) => Add(Spot(a), Spot(b), Spot(c), Of(argb));

    public override void _Process(double delta)
    {
        // The world is laid out again around a new origin now and then: what was marked moves with it.
        Position = AcSpace.ToGodot(_shownOrigin);
        if (!_changed) return;
        _changed = false;
        _mesh.ClearSurfaces();
        if (_shown.Count == 0) return;
        _mesh.SurfaceBegin(Godot.Mesh.PrimitiveType.Triangles);
        foreach (var c in _shown) { _mesh.SurfaceSetColor(c.Colour); _mesh.SurfaceAddVertex(c.At); }
        _mesh.SurfaceEnd();
    }
}
