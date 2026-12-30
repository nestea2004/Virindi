using System.Numerics;

namespace AcClient.Core.Dat.Cells;

/// <summary>A part of the screen in clip coordinates (-1 to 1 each way).</summary>
public readonly record struct ScreenRect(float MinX, float MinY, float MaxX, float MaxY)
{
    public static ScreenRect Whole { get; } = new(-1, -1, 1, 1);
    public static ScreenRect None { get; } = new(1, 1, -1, -1);
    public bool IsEmpty => MinX >= MaxX || MinY >= MaxY;

    public ScreenRect Within(ScreenRect o) => new(Math.Max(MinX, o.MinX), Math.Max(MinY, o.MinY), Math.Min(MaxX, o.MaxX), Math.Min(MaxY, o.MaxY));
    public ScreenRect With(ScreenRect o) => IsEmpty ? o : o.IsEmpty ? this
        : new(Math.Min(MinX, o.MinX), Math.Min(MinY, o.MinY), Math.Max(MaxX, o.MaxX), Math.Max(MaxY, o.MaxY));
    public bool Holds(ScreenRect o) => o.IsEmpty || (MinX <= o.MinX && MinY <= o.MinY && MaxX >= o.MaxX && MaxY >= o.MaxY);
}

/// <summary>
/// Which rooms of a landblock show from a point: the view goes from room to room through their
/// openings (cell portals), each narrowing it to the part of the screen the opening covers.
/// Every opening counts as open. Doors are the server's objects and are unknown at range, so a closed
/// one never hides a room. Whatever can't be told is drawn.
/// </summary>
public sealed class RoomPortals
{
    private const float Close = 0.75f; // so near an opening, it may cover the whole screen
    private const float Slack = 0.02f;

    private readonly record struct Opening(int To, Vector3[] Corners, Vector3 Normal, float Distance, bool Sided);

    private readonly Opening[][] _from;     // the openings of each room; To is -1 outdoors
    private readonly List<(int Room, Opening Way)> _outside = new();
    private readonly CellStruct?[] _shapes;
    private readonly Matrix4x4[] _toRoom;
    private readonly (Vector3 Low, Vector3 High)[] _boxes;
    private readonly ScreenRect[] _seen;
    private readonly List<(int[] Rooms, Vector3 Low, Vector3 High)> _houses = new(); // rooms joined by openings
    private readonly IReadOnlyList<(Vector3 Low, Vector3 High)> _buildings;
    private readonly Queue<int> _queue = new();
    private readonly bool[] _queued;

    /// <param name="buildings">The boxes round the buildings' outer walls, landblock-local.</param>
    public RoomPortals(IReadOnlyList<EnvCell> rooms, Func<EnvCell, CellStruct?> shapeOf, IReadOnlyList<(Vector3 Low, Vector3 High)> buildings)
    {
        _buildings = buildings;
        int n = rooms.Count;
        var index = new Dictionary<ushort, int>(n);
        for (int i = 0; i < n; i++) index[(ushort)rooms[i].Id] = i;
        _shapes = new CellStruct?[n];
        _toRoom = new Matrix4x4[n];
        _boxes = new (Vector3, Vector3)[n];
        _seen = new ScreenRect[n];
        _queued = new bool[n];
        var ways = new List<Opening>[n];
        for (int i = 0; i < n; i++) ways[i] = new();
        for (int i = 0; i < n; i++)
        {
            var room = rooms[i];
            var shape = _shapes[i] = shapeOf(room);
            var place = Matrix4x4.CreateFromQuaternion(room.Frame.Orientation) * Matrix4x4.CreateTranslation(room.Frame.Origin);
            Matrix4x4.Invert(place, out _toRoom[i]);
            Vector3 low = new(float.MaxValue), high = new(float.MinValue);
            foreach (var v in shape?.Vertices.Values ?? [])
            {
                var at = Vector3.Transform(v.Position, place);
                low = Vector3.Min(low, at);
                high = Vector3.Max(high, at);
            }
            _boxes[i] = (low, high);
            foreach (var portal in room.Portals)
            {
                int to = -1;
                if (!portal.LeadsOutside && !index.TryGetValue(portal.OtherCellId, out to)) continue;
                var way = OpeningOf(shape, portal.PolygonId, place) with { To = to };
                ways[i].Add(way);
                if (to < 0) _outside.Add((i, way));
            }
        }
        // A link given on one side only works both ways.
        for (int i = 0; i < n; i++)
            foreach (var way in ways[i].ToArray())
                if (way.To >= 0 && ways[way.To].All(w => w.To != i)) ways[way.To].Add(way with { To = i, Sided = false });
        _from = ways.Select(w => w.ToArray()).ToArray();

        var housed = new bool[n];
        for (int i = 0; i < n; i++)
        {
            if (housed[i]) continue;
            var house = new List<int> { i };
            housed[i] = true;
            Vector3 low = new(float.MaxValue), high = new(float.MinValue);
            for (int k = 0; k < house.Count; k++)
            {
                low = Vector3.Min(low, _boxes[house[k]].Low);
                high = Vector3.Max(high, _boxes[house[k]].High);
                foreach (var way in _from[house[k]])
                    if (way.To >= 0 && !housed[way.To]) { housed[way.To] = true; house.Add(way.To); }
            }
            if (low.X <= high.X) _houses.Add((house.ToArray(), low, high));
        }
    }

    public int Count => _from.Length;

    /// <summary>True when the last look reached the room, or it has no openings to look through.</summary>
    public bool Shows(int room) => !_seen[room].IsEmpty || _from[room].Length == 0;

    /// <summary>Every room joined to <paramref name="room"/> by openings, itself included.</summary>
    public IReadOnlyList<int> HouseOf(int room) => _houses.FirstOrDefault(h => h.Rooms.Contains(room)).Rooms ?? [room];

    /// <summary>The rooms whose space holds a point (landblock-local AC axes).</summary>
    public void RoomsAt(Vector3 point, List<int> rooms)
    {
        for (int i = 0; i < _shapes.Length; i++)
            if (Holds(i, point)) rooms.Add(i);
    }

    /// <summary>
    /// The rooms an eye is in, or none when it is up against a wall: from right on one, it may look out through
    /// the back of it.
    /// </summary>
    public bool RoomsOfEye(Vector3 eye, List<int> rooms)
    {
        rooms.Clear();
        RoomsAt(eye, rooms);
        if (rooms.Count == 0) return false;
        const float clear = 0.1f;
        foreach (var step in Around)
        {
            var at = eye + step * clear;
            if (rooms.Any(r => Holds(r, at) || _from[r].Any(w => w.To >= 0 && Holds(w.To, at)))) continue;
            rooms.Clear();
            return false;
        }
        return true;
    }

    private static readonly Vector3[] Around =
    [
        Vector3.UnitZ, -Vector3.UnitZ,
        .. Enumerable.Range(0, 8).Select(i => new Vector3(MathF.Cos(i * MathF.PI / 4), MathF.Sin(i * MathF.PI / 4), 0)),
    ];

    private bool Holds(int room, Vector3 point) =>
        point.X >= _boxes[room].Low.X && point.Y >= _boxes[room].Low.Y && point.Z >= _boxes[room].Low.Z
        && point.X <= _boxes[room].High.X && point.Y <= _boxes[room].High.Y && point.Z <= _boxes[room].High.Z
        && _shapes[room]?.PointInCell(Vector3.Transform(point, _toRoom[room])) == true;

    /// <summary>
    /// Looks from <paramref name="eye"/>. <paramref name="toClip"/> takes landblock-local AC points to clip space.
    /// The view starts in <paramref name="inside"/> with the whole screen, and outdoors with
    /// <paramref name="outdoors"/>. An eye in none of the rooms but within a building's outline may be in a
    /// wall or under the roof, where walls hide nothing: its rooms all show. So do a dungeon's round an eye
    /// that is <paramref name="underground"/>. (Not from above the ground: some stick out of the hillside over
    /// them, and must not be seen there.) Returns the part of the screen that shows outdoors from the inside rooms.
    /// </summary>
    public ScreenRect Look(Vector3 eye, in Matrix4x4 toClip, IReadOnlyList<int> inside, ScreenRect outdoors, bool underground = false)
    {
        Array.Fill(_seen, ScreenRect.None);
        Array.Clear(_queued);
        _queue.Clear();
        foreach (int room in inside) Reach(room, ScreenRect.Whole);
        if (inside.Count == 0 && (underground || _buildings.Any(b => Near(eye, b.Low, b.High))))
            foreach (var (house, low, high) in _houses)
                if (Near(eye, low, high))
                    foreach (int room in house) Reach(room, ScreenRect.Whole);
        if (!outdoors.IsEmpty)
            foreach (var (room, way) in _outside)
                Reach(room, Through(way, eye, toClip, outdoors, inward: true));

        var sky = ScreenRect.None;
        int budget = 200 + _from.Length * 32;
        while (_queue.TryDequeue(out int room))
        {
            if (--budget < 0)
            {
                Array.Fill(_seen, ScreenRect.Whole);
                return ScreenRect.Whole;
            }
            _queued[room] = false;
            foreach (var way in _from[room])
            {
                var part = Through(way, eye, toClip, _seen[room], inward: false);
                if (part.IsEmpty) continue;
                if (way.To < 0) sky = sky.With(part);
                else Reach(way.To, part);
            }
        }
        return sky;
    }

    private static bool Near(Vector3 eye, Vector3 low, Vector3 high) => Vector3.Distance(eye, Vector3.Clamp(eye, low, high)) < 0.6f;

    private void Reach(int room, ScreenRect part)
    {
        if (part.IsEmpty || (!_seen[room].IsEmpty && _seen[room].Holds(part))) return;
        _seen[room] = _seen[room].With(part);
        if (_queued[room]) return;
        _queued[room] = true;
        _queue.Enqueue(room);
    }

    private static ScreenRect Through(in Opening way, Vector3 eye, in Matrix4x4 toClip, ScreenRect view, bool inward)
    {
        if (way.Corners.Length < 3) return view; // no shape: anything may show
        Vector3 low = way.Corners[0], high = low;
        foreach (var c in way.Corners) { low = Vector3.Min(low, c); high = Vector3.Max(high, c); }
        if (Vector3.Distance(eye, Vector3.Clamp(eye, low, high)) < Close) return view;
        if (way.Sided)
        {
            // Its room lies wholly on one side, so it is looked through from that side, or from outdoors the other.
            float side = Vector3.Dot(way.Normal, eye) - way.Distance;
            if (inward ? side > 0.1f : side < -0.1f) return ScreenRect.None;
        }

        // Clipped in front of the eye, then the box round what is left.
        const float near = 0.01f;
        var box = ScreenRect.None;
        bool any = false;
        var last = Vector4.Transform(way.Corners[^1], toClip);
        foreach (var corner in way.Corners)
        {
            var at = Vector4.Transform(corner, toClip);
            if ((last.W < near) != (at.W < near)) Add(Vector4.Lerp(last, at, (near - last.W) / (at.W - last.W)));
            if (at.W >= near) Add(at);
            last = at;
        }
        return any ? new ScreenRect(box.MinX - Slack, box.MinY - Slack, box.MaxX + Slack, box.MaxY + Slack).Within(view) : ScreenRect.None;

        void Add(Vector4 p)
        {
            float x = p.X / p.W, y = p.Y / p.W;
            box = any ? new(Math.Min(box.MinX, x), Math.Min(box.MinY, y), Math.Max(box.MaxX, x), Math.Max(box.MaxY, y)) : new(x, y, x, y);
            any = true;
        }
    }

    private static Opening OpeningOf(CellStruct? shape, ushort polygonId, Matrix4x4 place)
    {
        if (shape is null || !shape.Polygons.TryGetValue(polygonId, out var polygon) || polygon.VertexIds.Length < 3
            || polygon.VertexIds.Any(v => !shape.Vertices.ContainsKey((ushort)v)))
            return new Opening(-1, [], default, 0, false);
        var corners = polygon.VertexIds.Select(v => Vector3.Transform(shape.Vertices[(ushort)v].Position, place)).ToArray();
        var normal = Vector3.Zero; // Newell's: right for any flat polygon
        for (int i = 0; i < corners.Length; i++) normal += Vector3.Cross(corners[i], corners[(i + 1) % corners.Length]);
        if (normal.LengthSquared() < 1e-8f) return new Opening(-1, corners, default, 0, false);
        normal = Vector3.Normalize(normal);
        float distance = Vector3.Dot(normal, corners[0]);
        float low = 0, high = 0;
        foreach (var v in shape.Vertices.Values)
        {
            float d = Vector3.Dot(normal, Vector3.Transform(v.Position, place)) - distance;
            low = Math.Min(low, d);
            high = Math.Max(high, d);
        }
        const float flat = 0.05f;
        if (high <= flat && low < -flat) (normal, distance, low, high) = (-normal, -distance, -high, -low);
        return new Opening(-1, corners, normal, distance, low >= -flat && high > flat);
    }
}
