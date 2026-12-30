using System.Drawing;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using AcClient.Core.World.Appearance;

namespace AcClient.Core.Automation.VTank.Loot;

/// <summary>
/// The colours behind the loot profiles' "similar colour" rules, after VTClassic: each palette an item was
/// dyed with stands for one colour, the one in the middle of the range it replaces, and that is compared
/// with the rule's by hue, and by saturation and brightness together.
/// </summary>
public static class VTankColors
{
    /// <summary>The colours (0xAARRGGBB) of a palette from the dats; set by the front end. Null: no item has a known colour.</summary>
    public static Func<uint, uint[]?>? Palettes { get; set; }

    /// <summary>The colour a palette swap stands for: black when the palette can't be read, null when no palettes can.</summary>
    public static Color? Example(SubPalette swap, Func<uint, uint[]?>? palettes)
    {
        if (palettes is null) return null;
        int at = swap.Offset * 8 + swap.Length * 4;
        return palettes(swap.PaletteId) is { } colors && at < colors.Length ? Color.FromArgb(unchecked((int)colors[at])) : Color.Black;
    }

    /// <summary>Whether two colours are alike. Hue is compared as VTClassic does, without going round the circle: 359 and 1 are far apart.</summary>
    public static bool Similar(Color wanted, Color found, double maxHue, double maxSaturationValue)
    {
        var (h1, s1, v1) = Hsv(wanted);
        var (h2, s2, v2) = Hsv(found);
        return !(Math.Abs(h2 - h1) > maxHue) && !(Math.Sqrt((s2 - s1) * (s2 - s1) + (v2 - v1) * (v2 - v1)) > maxSaturationValue);
    }

    private static (double H, double S, double V) Hsv(Color c)
    {
        int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
        return (c.GetHue(), max == 0 ? 0 : 1 - (double)min / max, max / 255.0);
    }

    // ------------------------------------------------------------------ armour groups

    /// <summary>Where VTClassic is installed: its list of which palette of an armour is its trim, its base... is read there, never shipped.</summary>
    public static string Folder { get; set; } = @"C:\Turbine\Plugins-Dev\VirindiTankClassicLooter";

    private static (string Folder, IReadOnlyDictionary<string, int[]> Groups)? _read;

    /// <summary>The palette places an armour group ("Celdon (Veins)") is about; empty when it isn't known.</summary>
    public static int[] Group(string name)
    {
        string folder = Folder;
        if (_read is not { } read || read.Folder != folder) _read = read = (folder, ReadGroups(folder));
        return read.Groups.GetValueOrDefault(name) ?? [];
    }

    public static IReadOnlyDictionary<string, int[]> ReadGroups(string folder)
    {
        var groups = new Dictionary<string, int[]>();
        foreach (string file in new[] { "ColorSlots.Default.xml", "ColorSlots.User.xml" }) // the user's own replace the usual ones
            try
            {
                string path = Path.Combine(folder, file);
                if (!File.Exists(path)) continue;
                using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 1024 * 1024 });
                foreach (var slot in XDocument.Load(reader).Root!.Elements().Where(e => e.Name.LocalName.Equals("slotdef", StringComparison.OrdinalIgnoreCase)))
                    if ((string?)slot.Attribute("name") is { } name)
                        groups[name] = slot.Elements("entry").Select(e => int.Parse((string?)e.Attribute("value") ?? "", CultureInfo.InvariantCulture)).ToArray();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException or FormatException or OverflowException or ArgumentException) { }
        return groups;
    }
}
