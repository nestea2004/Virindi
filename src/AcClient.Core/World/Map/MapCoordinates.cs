using System.Globalization;
using System.Numerics;

namespace AcClient.Core.World.Map;

/// <summary>
/// AC's map coordinates, as /loc and the radar print them ("42.1N, 33.6E"): one unit is 240 m,
/// and 0,0 sits 101.95 units in from the south-west corner of the world grid.
/// </summary>
public readonly record struct MapCoordinates(float NorthSouth, float EastWest)
{
    public const float MetresPerUnit = 240f;
    public const float OriginOffset = 101.95f;

    /// <summary>The map coordinates of a global position (x east, y north, metres).</summary>
    public static MapCoordinates FromGlobal(float x, float y) =>
        new(y / MetresPerUnit - OriginOffset, x / MetresPerUnit - OriginOffset);

    public static MapCoordinates FromGlobal(Vector3 global) => FromGlobal(global.X, global.Y);

    /// <summary>The global x (east) / y (north) in metres.</summary>
    public Vector2 Global => new((EastWest + OriginOffset) * MetresPerUnit, (NorthSouth + OriginOffset) * MetresPerUnit);

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture,
            $"{MathF.Abs(NorthSouth):0.0}{(NorthSouth >= 0 ? 'N' : 'S')}, {MathF.Abs(EastWest):0.0}{(EastWest >= 0 ? 'E' : 'W')}");

    /// <summary>With a second decimal, "42.08N, 33.60E": within 1.2 m, where <see cref="ToString"/> is within 12.</summary>
    public string Exact =>
        string.Create(CultureInfo.InvariantCulture,
            $"{MathF.Abs(NorthSouth):0.00}{(NorthSouth >= 0 ? 'N' : 'S')}, {MathF.Abs(EastWest):0.00}{(EastWest >= 0 ? 'E' : 'W')}");

    /// <summary>Parses "42.1N, 33.6E" (either order, comma or space separated, case-insensitive).</summary>
    public static bool TryParse(string text, out MapCoordinates coordinates)
    {
        coordinates = default;
        var parts = text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2) return false;
        float? ns = null, ew = null;
        foreach (var part in parts)
        {
            if (part.Length < 2) return false;
            char h = char.ToUpperInvariant(part[^1]);
            if (!float.TryParse(part[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) return false;
            switch (h)
            {
                case 'N': ns = v; break;
                case 'S': ns = -v; break;
                case 'E': ew = v; break;
                case 'W': ew = -v; break;
                default: return false;
            }
        }
        if (ns is null || ew is null) return false;
        coordinates = new MapCoordinates(ns.Value, ew.Value);
        return true;
    }

    public static MapCoordinates Parse(string text) =>
        TryParse(text, out var c) ? c : throw new FormatException($"Not map coordinates: \"{text}\".");
}
