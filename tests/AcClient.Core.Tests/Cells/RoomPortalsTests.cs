using System.Numerics;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Scenery;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Cells;

public class RoomPortalsTests(CellDatFixture dat, ITestOutputHelper output) : IClassFixture<CellDatFixture>
{
    private readonly record struct Tri(Vector3 A, Vector3 B, Vector3 C, int Room);

    /// <summary>
    /// Sight lines through the real rooms and house walls, worked out without the openings: whatever room a
    /// line ends on must be shown. Doors aren't in the dats, so every doorway is open here too.
    /// </summary>
    [Theory]
    [InlineData(0xA9, 0xB4, true)]  // Holtburg
    [InlineData(0x7D, 0x64, true)]  // Yaraq
    [InlineData(0x00, 0x02, false)] // a dungeon
    [InlineData(0x01, 0x2B, false)]
    [InlineData(0x01, 0x30, false)]
    [InlineData(0x00, 0x07, false)] // the Town Network
    public void Every_room_a_sight_line_reaches_is_shown(int x, int y, bool town)
    {
        const int seed = 5;
        if (dat.Dats is not { } dats || dat.Library is not { } lib) return;
        var cells = lib.GetCells(x, y);
        var rooms = cells.Select(c => c.Cell).ToList();
        var tris = new List<Tri>();
        void Add(ModelMesh mesh, Matrix4x4 at, int room)
        {
            foreach (var sub in mesh.Submeshes)
                for (int i = 0; i + 2 < sub.Indices.Count; i += 3)
                    tris.Add(new(Vector3.Transform(sub.Positions[sub.Indices[i]], at), Vector3.Transform(sub.Positions[sub.Indices[i + 1]], at),
                        Vector3.Transform(sub.Positions[sub.Indices[i + 2]], at), room));
        }
        Matrix4x4 Place(Vector3 o, Quaternion q) => Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(o);
        for (int i = 0; i < cells.Count; i++)
            if (cells[i].Mesh is { } mesh) Add(mesh, Place(rooms[i].Frame.Origin, rooms[i].Frame.Orientation), i);
        var models = new ModelLibrary(dats.Portal);
        var info = dats.GetLandblockInfo(x, y)!;
        var shells = new List<(Vector3, Vector3)>();
        foreach (var b in info.Buildings)
        {
            int from = tris.Count;
            foreach (var (part, transform) in models.GetSetupParts(b.ModelId)) Add(part, transform * Place(b.Origin, b.Orientation), -1);
            Vector3 low = new(float.MaxValue), high = new(float.MinValue);
            foreach (var t in tris.Skip(from))
            {
                low = Vector3.Min(low, Vector3.Min(t.A, Vector3.Min(t.B, t.C)));
                high = Vector3.Max(high, Vector3.Max(t.A, Vector3.Max(t.B, t.C)));
            }
            shells.Add((low, high));
        }
        var view = new RoomPortals(rooms, lib.GetStructure, shells);
        var all = tris.ToArray();

        var rng = new Random(seed);
        var eyes = new List<(Vector3 At, bool Inside)>();
        for (int i = 0; i < 60; i++) eyes.Add((rooms[rng.Next(rooms.Count)].Frame.Origin + new Vector3(rng.NextSingle() - 0.5f, rng.NextSingle() - 0.5f, 1.7f), true));
        if (town)
            for (int i = 0; i < 60; i++)
            {
                var b = info.Buildings[rng.Next(info.Buildings.Count)].Origin;
                float turn = rng.NextSingle() * MathF.Tau;
                eyes.Add((b + new Vector3(MathF.Cos(turn) * 16, MathF.Sin(turn) * 16, 2 + rng.NextSingle() * 6), false));
            }

        // The ground hides cellars from outdoors: a line that goes under it anywhere but in a room ends there.
        bool Under(Vector3 p)
        {
            int bx = x + (int)MathF.Floor(p.X / 192), by = y + (int)MathF.Floor(p.Y / 192);
            return dats.GetLandblock(bx, by) is { } land
                && p.Z < TerrainGeometry.Height(land, dats.Region, p.X - (bx - x) * 192, p.Y - (by - y) * 192) - 0.05f;
        }
        var held = new List<int>();
        bool Buried(Vector3 eye, Vector3 end)
        {
            int steps = (int)(Vector3.Distance(eye, end) / 0.1f) + 2;
            for (int i = 1; i < steps; i++)
            {
                var p = Vector3.Lerp(eye, end, (float)i / steps);
                if (!Under(p)) continue;
                held.Clear();
                view.RoomsAt(p, held);
                if (held.Count == 0) return true;
            }
            return false;
        }

        int lines = 0, looks = 0, shown = 0;
        var missed = new HashSet<string>();
        var lens = Matrix4x4.CreatePerspectiveFieldOfView(1.2f, 1.6f, 0.05f, 2000);
        foreach (var (eye, inside) in eyes)
        {
            var at = new List<int>();
            if (view.RoomsOfEye(eye, at) != inside) continue; // see An_eye_in_a_wall_underground_sees_the_dungeon_round_it
            for (int turn = 0; turn < 3; turn++)
            {
                float h = rng.NextSingle() * MathF.Tau;
                var ahead = Vector3.Normalize(new Vector3(MathF.Cos(h), MathF.Sin(h), rng.NextSingle() * 0.8f - 0.4f));
                var clip = Matrix4x4.CreateLookAt(eye, eye + ahead, Vector3.UnitZ) * lens;
                var sky = view.Look(eye, clip, at, inside ? ScreenRect.None : ScreenRect.Whole);
                if (inside && town) view.Look(eye, clip, at, sky);
                looks++;
                shown += Enumerable.Range(0, rooms.Count).Count(view.Shows);
                Matrix4x4.Invert(clip, out var back);
                var hits = new (int Room, Vector3 At)[120];
                var rays = Enumerable.Range(0, hits.Length).Select(_ =>
                {
                    var far = Vector4.Transform(new Vector4(rng.NextSingle() * 2 - 1, rng.NextSingle() * 2 - 1, 0.9f, 1), back);
                    return Vector3.Normalize(new Vector3(far.X, far.Y, far.Z) / far.W - eye);
                }).ToArray();
                Parallel.For(0, rays.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, r => hits[r] = First(all, eye, rays[r]));
                foreach (var (room, point) in hits)
                {
                    if (room < 0) continue;
                    lines++;
                    if (!view.Shows(room) && !(town && Buried(eye, point))) missed.Add($"{rooms[room].Id:X8} from {eye} ({(inside ? "inside" : "outside")}) at {point}");
                }
            }
        }
        output.WriteLine($"{x:X2}{y:X2}: {lines} lines on rooms, {looks} looks, {(double)shown / Math.Max(1, looks):0.0} of {rooms.Count} rooms shown, {missed.Count} missed");
        foreach (var m in missed.Take(12)) output.WriteLine("  " + m);
        Assert.True(lines > 100);
        Assert.Empty(missed);
    }

    /// <summary>A camera up against a dungeon's wall is in none of its rooms: under the landscape the dungeon must still show, and from above the ground it must not.</summary>
    [Theory]
    [InlineData(0x20, 0x0F)]
    [InlineData(0x89, 0x54)]
    [InlineData(0xF9, 0x3B)]
    public void An_eye_in_a_wall_underground_sees_the_dungeon_round_it(int x, int y)
    {
        if (dat.Library is not { } lib) return;
        var rooms = lib.GetCells(x, y).Select(c => c.Cell).ToList();
        var view = new RoomPortals(rooms, lib.GetStructure, []);
        var lens = Matrix4x4.CreatePerspectiveFieldOfView(1.2f, 1.6f, 0.05f, 2000);
        var at = new List<int>();
        int tried = 0;
        for (int i = 0; i < rooms.Count; i += Math.Max(1, rooms.Count / 60))
        {
            // Out from the middle of the room until it is up against a wall.
            var eye = rooms[i].Frame.Origin + new Vector3(0, 0, 1.7f);
            if (!view.RoomsOfEye(eye, at) || !at.Contains(i)) continue;
            for (int step = 0; step < 400 && view.RoomsOfEye(eye, at); step++) eye += new Vector3(0.05f, 0.02f, 0);
            if (at.Count > 0) continue;
            tried++;
            var clip = Matrix4x4.CreateLookAt(eye, eye - Vector3.UnitX, Vector3.UnitZ) * lens;
            view.Look(eye, clip, at, ScreenRect.Whole, underground: true);
            Assert.All(view.HouseOf(i), r => Assert.True(view.Shows(r)));
            view.Look(eye, clip, at, ScreenRect.Whole);
            Assert.False(view.HouseOf(i).All(view.Shows));
        }
        output.WriteLine($"{x:X2}{y:X2}: {tried} eyes in walls");
        Assert.True(tried > 5);
    }

    /// <summary>The room of the first face a line meets from its front; walls can't be seen from behind.</summary>
    private static (int Room, Vector3 At) First(Tri[] tris, Vector3 eye, Vector3 dir)
    {
        float best = float.MaxValue;
        int room = -1;
        foreach (var t in tris)
        {
            var ab = t.B - t.A;
            var ac = t.C - t.A;
            var p = Vector3.Cross(dir, ac);
            float det = Vector3.Dot(ab, p);
            if (det < 1e-7f) continue;
            var s = eye - t.A;
            float u = Vector3.Dot(s, p) / det;
            if (u is < 0 or > 1) continue;
            var q = Vector3.Cross(s, ab);
            float v = Vector3.Dot(dir, q) / det;
            if (v < 0 || u + v > 1) continue;
            float far = Vector3.Dot(ac, q) / det;
            if (far > 0.001f && far < best) (best, room) = (far, t.Room);
        }
        return (room, eye + dir * best);
    }

    [Fact]
    public void Rooms_behind_the_camera_are_left_out_and_an_opening_without_a_shape_lets_all_through()
    {
        if (dat.Library is not { } lib) return;
        var rooms = lib.GetCells(0x01, 0x30).Select(c => c.Cell).ToList();
        var clip = Matrix4x4.CreateLookAt(default, Vector3.UnitX, Vector3.UnitZ) * Matrix4x4.CreatePerspectiveFieldOfView(1.2f, 1.6f, 0.05f, 2000);
        var blind = new RoomPortals(rooms, _ => null, []);
        blind.Look(default, clip, [0], ScreenRect.None);
        int reached = Enumerable.Range(0, rooms.Count).Count(blind.Shows);
        var view = new RoomPortals(rooms, lib.GetStructure, []);
        view.Look(rooms[0].Frame.Origin + new Vector3(0, 0, 1.7f), clip, [0], ScreenRect.None);
        Assert.True(view.Shows(0));
        Assert.True(Enumerable.Range(0, rooms.Count).Count(view.Shows) < reached);
    }
}
