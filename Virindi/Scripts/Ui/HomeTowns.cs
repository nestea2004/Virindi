namespace Virindi.Ui;

/// <summary>A place the menu backdrop can show, given as AC map coordinates (what /loc prints).</summary>
public readonly record struct HomeTown(string Name, string Coordinates)
{
    /// <summary>The AC global x/y (metres) of the coordinates, e.g. "42.1N, 33.6E".</summary>
    public System.Numerics.Vector2 Global
    {
        get
        {
            var parts = Coordinates.Split(',', StringSplitOptions.TrimEntries);
            float ns = Axis(parts[0], 'N', 'S'), ew = Axis(parts[1], 'E', 'W');
            return new((ew + 101.95f) * 240f, (ns + 101.95f) * 240f);
        }
    }

    private static float Axis(string text, char positive, char negative)
    {
        char hemisphere = char.ToUpperInvariant(text[^1]);
        float value = float.Parse(text[..^1], System.Globalization.CultureInfo.InvariantCulture);
        return hemisphere == negative ? -value : value;
    }
}

/// <summary>
/// Which town each heritage's characters are shown in on the login and character select
/// screens. Add a heritage by adding a line; coordinates are as /loc reports them.
/// </summary>
public static class HomeTowns
{
    /// <summary>Characters never seen in the world, or of a heritage not listed below.</summary>
    // TODO: Mount Crater, once its coordinates are known; Holtburg stands in until then.
    public static readonly HomeTown Default = new("Holtburg", "42.1N, 33.6E");

    private static readonly Dictionary<int, HomeTown> ByHeritage = new()
    {
        [1] = new("Holtburg", "42.1N, 33.6E"),  // Aluvian
        [2] = new("Yaraq", "21.5S, 1.8W"),      // Gharu'ndim
        [3] = new("Shoushi", "33.5S, 72.8E"),   // Sho
    };

    public static HomeTown For(int heritage) => ByHeritage.GetValueOrDefault(heritage, Default);
}
