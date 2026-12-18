using Godot;

namespace Virindi.World;

/// <summary>
/// A world of its own holding only the sky objects, seen from the origin by a camera that copies
/// the active camera's rotation and field of view each frame. Its picture is the main world's
/// background (see <see cref="SkyController"/>). Sky models keep their dat sizes (the cloud layer
/// spans 20 km); nothing here is depth-tested, so only draw order matters.
/// </summary>
public partial class SkyViewport : SubViewport
{
    private readonly Camera3D _camera = new() { Name = "SkyCamera", Near = 1f, Far = 40000f };
    private readonly Node3D _root = new() { Name = "SkyObjects" };

    public SkyViewport(ModelCache models, Func<uint, AcClient.Core.Dat.Textures.SurfaceInfo?> surfaceInfo)
    {
        Name = "SkyViewport";
        OwnWorld3D = true;
        TransparentBg = false;
        RenderTargetUpdateMode = UpdateMode.Always;
        Size = new Vector2I(1280, 720);
        Pieces = new SkyPieces(models, surfaceInfo, _root, inWorld: false);
    }

    public SkyPieces Pieces { get; }

    public override void _Ready()
    {
        AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black },
        });
        AddChild(_root);
        AddChild(_camera);
        _camera.Current = true;
    }

    /// <summary>Turns with <paramref name="camera"/> (staying at the origin) and matches the screen size.</summary>
    public void Follow(Camera3D? camera, Vector2 screenSize)
    {
        var size = new Vector2I(Math.Max(1, (int)screenSize.X), Math.Max(1, (int)screenSize.Y));
        if (Size != size) Size = size;
        if (camera is null) return;
        _camera.GlobalBasis = camera.GlobalBasis.Orthonormalized();
        _camera.Fov = camera.Fov;
        _camera.KeepAspect = camera.KeepAspect;
    }
}
