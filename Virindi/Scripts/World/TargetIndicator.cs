using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using Godot;

namespace Virindi.World;

/// <summary>
/// Marks the selected target: a turning rune sigil on the ground around it (see
/// Shaders/target_sigil.gdshader) and a small crystal shard hovering over its head. Both take
/// the colour of what the target is (hostile, NPC, player, portal, thing) and snap in with a
/// short lock-on when a new target is picked.
/// </summary>
public partial class TargetIndicator : Node3D
{
    private const float LockSeconds = 0.25f;

    private static readonly Color Hostile = new(1f, 0.32f, 0.18f);
    private static readonly Color Npc = new(1f, 0.8f, 0.3f);
    private static readonly Color Player = new(0.35f, 0.75f, 1f);
    private static readonly Color Portal = new(0.75f, 0.4f, 1f);
    private static readonly Color Thing = new(0.45f, 1f, 0.85f);

    private readonly MeshInstance3D _sigil = new() { Name = "Sigil", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    private readonly MeshInstance3D _shard = new() { Name = "Shard", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    private readonly ShaderMaterial _sigilMaterial = new() { Shader = GD.Load<Shader>("res://Shaders/target_sigil.gdshader") };
    private readonly StandardMaterial3D _shardMaterial = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        EmissionEnabled = true,
    };
    private ObjectMarker? _target;
    private float _radius = 1f;
    private float _lock;

    public override void _Ready()
    {
        Name = "TargetIndicator";
        _sigil.Mesh = new PlaneMesh { Size = Vector2.One * 2 };
        _sigil.MaterialOverride = _sigilMaterial;
        AddChild(_sigil);

        _shard.Mesh = Crystal(0.11f, 0.18f);
        _shard.MaterialOverride = _shardMaterial;
        AddChild(_shard);
        Visible = false;
    }

    /// <summary>Shows the indicator on <paramref name="target"/>, or hides it when null.</summary>
    public void SetTarget(ObjectMarker? target)
    {
        if (target == _target) return;
        _target = target;
        Visible = target is not null;
        if (target is null) return;

        var colour = ColourOf(target.Object);
        _sigilMaterial.SetShaderParameter("colour", colour);
        _shardMaterial.AlbedoColor = colour with { A = 0.9f };
        _shardMaterial.Emission = colour;
        // Ring size from how big the thing is: a person ~1.3 m across, a big creature more.
        _radius = Mathf.Clamp(target.PickHeight * 0.4f, 0.65f, 4f);
        _lock = LockSeconds;
        Follow(0);
    }

    public override void _Process(double delta)
    {
        if (_target is null) return;
        if (!IsInstanceValid(_target) || !_target.IsInsideTree())
        {
            SetTarget(null); // the target left the world
            return;
        }
        Follow((float)delta);
    }

    private void Follow(float delta)
    {
        var marker = _target!;
        GlobalPosition = marker.GlobalPosition;

        // Lock-on: the sigil starts wide and dim, then snaps to size.
        _lock = Mathf.Max(0, _lock - delta);
        float k = 1 - _lock / LockSeconds;
        float eased = 1 - (1 - k) * (1 - k);
        float size = _radius * Mathf.Lerp(1.6f, 1f, eased);
        _sigil.Scale = new Vector3(size, 1, size);
        _sigil.Position = new Vector3(0, 0.06f, 0);
        _sigilMaterial.SetShaderParameter("intensity", eased);

        // The shard turns and bobs above the head (over the name label).
        float time = (float)Time.GetTicksMsec() / 1000f;
        _shard.Position = new Vector3(0, marker.PickHeight + 0.95f + 0.06f * Mathf.Sin(time * 2.2f), 0);
        _shard.Rotation = new Vector3(0, time * 1.8f, 0);
        _shard.Scale = Vector3.One * Mathf.Lerp(2.2f, 1f, eased);
    }

    /// <summary>A long octahedron (a cut crystal): four sides meeting at a top and a bottom point.</summary>
    private static ArrayMesh Crystal(float radius, float halfHeight)
    {
        var top = new Vector3(0, halfHeight, 0);
        var bottom = new Vector3(0, -halfHeight * 1.4f, 0);
        Vector3[] rim = [new(radius, 0, 0), new(0, 0, radius), new(-radius, 0, 0), new(0, 0, -radius)];
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        for (int i = 0; i < 4; i++)
        {
            var a = rim[i];
            var b = rim[(i + 1) % 4];
            st.AddVertex(top); st.AddVertex(b); st.AddVertex(a);
            st.AddVertex(bottom); st.AddVertex(a); st.AddVertex(b);
        }
        st.GenerateNormals();
        return st.Commit();
    }

    private static Color ColourOf(WorldObject o) => Interactions.Classify(o) switch
    {
        InteractionKind.Creature => Hostile,
        InteractionKind.Npc or InteractionKind.Vendor => Npc,
        InteractionKind.Player => Player,
        InteractionKind.Portal or InteractionKind.LifeStone => Portal,
        _ => Thing,
    };
}
