using System.Numerics;
using AcClient.Core.World.Map;

namespace AcClient.Core.World.Housing;

/// <summary>The server's answer to "which houses of this type are for sale": the cells they stand in, and how many houses there are.</summary>
public sealed record HouseListings(HouseType Type, IReadOnlyList<uint> Cells, int Total);

/// <summary>A house for sale, placed on the map: where it is and the town nearest to it.</summary>
public sealed record HousePlace(uint Cell, Vector2 Global, Town Town)
{
    public MapCoordinates Coordinates => MapCoordinates.FromGlobal(Global.X, Global.Y);

    /// <summary>"2.1 NE of Rithwic", or "At Rithwic" within half a map unit.</summary>
    public string NearTown
    {
        get
        {
            float units = Units(Town.Global, Global);
            return units < 0.5f ? $"At {Town.Name}" : $"{Way(Town.Global, Global)} of {Town.Name}";
        }
    }

    /// <summary>How far and which way to walk from <paramref name="from"/>: "12.3 SW", in map units.</summary>
    public string WayFrom(Vector2 from) => Way(from, Global);

    private static float Units(Vector2 a, Vector2 b) => Vector2.Distance(a, b) / MapCoordinates.MetresPerUnit;

    private static string Way(Vector2 from, Vector2 to)
    {
        string[] points = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
        var d = to - from;
        int i = (int)MathF.Round(MathF.Atan2(d.X, d.Y) / (MathF.PI / 4));
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Units(from, to):0.0} {points[(i + 8) % 8]}");
    }

    /// <summary>
    /// The middle of a cell on the world grid. Outdoor cells are 24 m squares numbered north then
    /// east from 1; indoor cells (0x0100 on) are placed by <paramref name="indoor"/> (local to the
    /// landblock), else by the landblock's middle.
    /// </summary>
    public static Vector2 GlobalOf(uint cell, Func<uint, Vector2?>? indoor = null)
    {
        var corner = new Vector2((cell >> 24) * 192f, (cell >> 16 & 0xFF) * 192f);
        int low = (int)(cell & 0xFFFF);
        if (low is >= 1 and <= 64) return corner + new Vector2((low - 1) / 8 * 24f + 12f, (low - 1) % 8 * 24f + 12f);
        return corner + (indoor?.Invoke(cell) ?? new Vector2(96f, 96f));
    }

    /// <summary>
    /// The listed houses whose nearest town's name contains <paramref name="town"/>: nearest to
    /// <paramref name="from"/> first, or by town and distance from it when that isn't known.
    /// </summary>
    public static IReadOnlyList<HousePlace> Find(HouseListings listings, string town = "", Vector2? from = null, Func<uint, Vector2?>? indoor = null)
    {
        var places = listings.Cells.Select(c =>
        {
            var at = GlobalOf(c, indoor);
            return new HousePlace(c, at, Towns.Near(at.X, at.Y, float.MaxValue)!);
        }).Where(p => p.Town.Name.Contains(town.Trim(), StringComparison.OrdinalIgnoreCase));
        return (from is { } me
            ? places.OrderBy(p => Vector2.Distance(me, p.Global))
            : places.OrderBy(p => p.Town.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => Vector2.Distance(p.Town.Global, p.Global))).ToList();
    }
}
