using System.Numerics;

namespace AcClient.Core.World.Map;

/// <summary>A named place on the map. <see cref="Major"/> places are labelled at every zoom.</summary>
public sealed record Town(string Name, MapCoordinates Coordinates, bool Major = true)
{
    public Vector2 Global => Coordinates.Global;
}

/// <summary>
/// Dereth's towns by /loc-style coordinates, taken from the Asheron's Call Community Wiki
/// (asheron.fandom.com) town pages: the town's stated location, else the coordinates its
/// portals lead to. The Map tests check that each lies on or next to a built-up landblock.
/// Add a town by adding a line.
/// </summary>
public static class Towns
{
    public static readonly IReadOnlyList<Town> All =
    [
        // Aluvian
        T("Holtburg", "42.1N, 33.6E"),
        T("Arwic", "33.6N, 56.8E"),
        T("Cragstone", "26.0N, 48.4E"),
        T("Rithwic", "10.8N, 59.3E"),
        T("Eastham", "17.5N, 63.4E"),
        T("Glenden Wood", "29.7N, 26.5E"),
        T("Lytelthorpe", "0.9N, 51.1E"),
        T("Dryreach", "8.1S, 73.0E"),
        T("Stonehold", "68.7N, 21.8W"),
        T("Fort Tethana", "1.5N, 71.8W"),
        T("Plateau Village", "44.5N, 43.1W", false),
        T("Danby's Outpost", "23.4N, 28.6W", false),
        T("Merwart Village", "79.9N, 59.0E", false),
        T("Linvak Tukal", "77.8S, 28.0E", false),
        T("Candeth Keep", "87.5S, 67.1W", false),
        // Gharu'ndim
        T("Yaraq", "21.5S, 1.8W"),
        T("Samsur", "3.2S, 19.0E"),
        T("Zaikhal", "13.7N, 0.6E"),
        T("Al-Arqas", "31.2S, 13.7E"),
        T("Al-Jalima", "7.4N, 4.8E"),
        T("Uziz", "25.2S, 28.3E"),
        T("Tufa", "13.9S, 5.0E"),
        T("Khayyaban", "47.6S, 24.7E"),
        T("Xarabydun", "41.9S, 16.1E", false),
        T("Qalaba'r", "74.6S, 19.6E"),
        T("Ayan Baqur", "60.0S, 88.0W", false),
        // Sho
        T("Shoushi", "33.5S, 72.8E"),
        T("Hebian-to", "38.9S, 82.6E"),
        T("Lin", "54.5S, 73.1E"),
        T("Yanshi", "12.1S, 42.4E"),
        T("Nanto", "52.5S, 82.1E"),
        T("Baishi", "49.3S, 62.9E"),
        T("Mayoi", "61.6S, 81.9E"),
        T("Sawato", "28.7S, 59.3E"),
        T("Kryst", "74.6S, 84.2E", false),
        T("Kara", "83.5S, 47.6E", false),
        T("Tou-Tou", "28.1S, 95.4E", false),
        T("Wai Jhou", "62.0S, 51.4W", false),
        // Marae Lassel and the northwest
        T("Timaru", "44.2N, 78.0W", false),
        T("Ahurenga", "47.0N, 90.3W", false),
        T("Greenspire", "42.9N, 66.9W", false),
        T("Bluespire", "39.4N, 75.4W", false),
        T("Redspire", "40.8N, 83.1W", false),
        T("Sanamar", "72.1N, 60.9W", false),
    ];

    private static Town T(string name, string coordinates, bool major = true) =>
        new(name, MapCoordinates.Parse(coordinates), major);

    /// <summary>The nearest town within <paramref name="maxMetres"/> of a global position, or null.</summary>
    public static Town? Near(float x, float y, float maxMetres = 600f)
    {
        Town? best = null;
        float bestDistance = maxMetres;
        var p = new Vector2(x, y);
        foreach (var town in All)
        {
            float d = Vector2.Distance(town.Global, p);
            if (d <= bestDistance) { bestDistance = d; best = town; }
        }
        return best;
    }
}
