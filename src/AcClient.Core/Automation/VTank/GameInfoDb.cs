using AcClient.Core.Automation.VTank.Meta;

namespace AcClient.Core.Automation.VTank;

/// <summary>A thrown phial: what it needs to be wielded (a skill or attribute) and the debuff it casts when it hits.</summary>
public sealed record GrenadeInfo(string Name, int WieldType, int WieldStat, int WieldValue, uint Spell, int Spellcraft);

/// <summary>
/// A kind of ammunition: the launcher it is for (5 bow, 6 crossbow, 7 atlatl), the base missile skill it
/// needs, its element (<see cref="GameInfoDb.ElementOf"/>), its damage, whether it is special (1 Raider, 2 bought
/// with a special currency), and a second skill requirement.
/// </summary>
public sealed record AmmoInfo(string Name, int Launcher, int Skill, int Element, int Quality, int Special, int Skill2, int Skill2Value);

/// <summary>
/// VirindiTank's own game database (gameinfodb.ugd, in the user's VirindiTank folder): the tables combat uses.
/// It is read from there each session and nothing of it comes with LifeTank; without the file the lists are empty.
/// </summary>
public sealed class GameInfoDb
{
    public const string FileName = "gameinfodb.ugd";
    private const int MaxBytes = 8 * 1024 * 1024;

    public static readonly GameInfoDb Empty = new();

    public IReadOnlyDictionary<string, GrenadeInfo> Grenades { get; private init; } = new Dictionary<string, GrenadeInfo>();
    public IReadOnlyDictionary<string, AmmoInfo> Ammo { get; private init; } = new Dictionary<string, AmmoInfo>();
    /// <summary>Why nothing was read, or null.</summary>
    public string? Error { get; private init; }

    /// <summary>Reads the database in <paramref name="folder"/>. Never throws: see <see cref="Error"/>.</summary>
    public static GameInfoDb Load(string folder)
    {
        try
        {
            var file = new FileInfo(Path.Combine(folder, FileName));
            if (!file.Exists) return new GameInfoDb { Error = $"There is no {FileName} in the VirindiTank folder." };
            if (file.Length > MaxBytes) return new GameInfoDb { Error = $"{FileName} exceeds 8 MiB." };
            return Parse(File.ReadAllBytes(file.FullName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or ArgumentException or NotSupportedException)
        {
            return new GameInfoDb { Error = $"{FileName} could not be read: {e.Message}" };
        }
    }

    /// <summary>The file: a table count, then each table's name and the table.</summary>
    public static GameInfoDb Parse(byte[] bytes)
    {
        var reader = new MetaReader(bytes);
        if (!int.TryParse(reader.Line(), out int count) || count is < 1 or > 128) throw new FormatException("Invalid table count.");
        var grenades = new Dictionary<string, GrenadeInfo>(StringComparer.OrdinalIgnoreCase);
        var ammo = new Dictionary<string, AmmoInfo>(StringComparer.OrdinalIgnoreCase);
        for (int n = 0; n < count; n++)
        {
            string name = reader.Line();
            var t = reader.ReadTable();
            if (name is not ("GrenadeOptions" or "AmmunitionOptions")) continue;
            for (int i = 0; i < t.Rows.Count; i++)
            {
                int Number(string column) => t.Get(i, column)?.Int ?? 0;
                string item = t.Get(i, name == "GrenadeOptions" ? "GrenName" : "AmmoName")?.Text.Trim() ?? "";
                if (item.Length == 0) continue;
                if (name == "GrenadeOptions")
                {
                    if (Number("Spell") <= 0) continue;
                    grenades[item] = new(item, Number("WieldReqType"), Number("WieldReqAttribute"), Number("WieldReqValue"),
                        (uint)Number("Spell"), Number("Spellcraft"));
                }
                else
                    ammo[item] = new(item, Number("LauncherType"), Number("WieldReq"), Number("Element"), Number("Quality"),
                        Number("Special"), Number("WieldReq2Skill"), Number("WieldReq2Value"));
            }
        }
        return new GameInfoDb { Grenades = grenades, Ammo = ammo };
    }

    /// <summary>The database's element numbers; null for prismatic (100) and anything unknown.</summary>
    public static Combat.DamageElement? ElementOf(int number) => number switch
    {
        0 => Combat.DamageElement.Piercing,
        1 => Combat.DamageElement.Bludgeoning,
        2 => Combat.DamageElement.Slashing,
        3 => Combat.DamageElement.Acid,
        4 => Combat.DamageElement.Lightning,
        5 => Combat.DamageElement.Cold,
        6 => Combat.DamageElement.Fire,
        _ => null,
    };
}
