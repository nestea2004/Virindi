using Godot;

namespace Virindi.World;

/// <summary>
/// Compiles shaders before they are needed. Godot makes a material's shader when the first material of its
/// kind (see-through, cut out, glowing...) is put on something, a tenth of a second each: done as the world
/// opens, that was half a second of the freeze. Here they are made one a frame from when the game files are
/// opened, behind the login screen. Whoever needs one sooner makes it then, as before. Main thread.
/// </summary>
public static class ShaderWarmUp
{
    private static readonly Queue<Func<Material>> _todo = new();
    // A shader lives only as long as a material that uses it.
    private static readonly List<Material> _kept = new();
    private static readonly ArrayMesh _wearer = new();
    private static bool _running;

    /// <summary>Has a material of this kind made in one of the next frames.</summary>
    public static void Add(Func<Material> make)
    {
        _todo.Enqueue(make);
        if (_running || Engine.GetMainLoop() is not SceneTree tree) return;
        _running = true;
        tree.ProcessFrame += Next;
    }

    private static void Next()
    {
        if (_todo.TryDequeue(out var make))
        {
            if (_wearer.GetSurfaceCount() == 0)
            {
                var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = new[] { Vector3.Zero, Vector3.Right, Vector3.Up };
                _wearer.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            }
            var material = make();
            _wearer.SurfaceSetMaterial(0, material); // what makes Godot compile it
            _kept.Add(material);
            return;
        }
        _running = false;
        ((SceneTree)Engine.GetMainLoop()).ProcessFrame -= Next;
    }
}
