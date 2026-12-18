using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Social;

namespace AcClient.Core.Automation;

/// <summary>What the healing and buffing modules need of the game beyond the foundation.</summary>
public partial interface IBotHost
{
    /// <summary>
    /// The spell table (every spell's name, school, category, level, flags), keyed by spell id;
    /// empty until the client's dats are known.
    /// </summary>
    IReadOnlyDictionary<uint, SpellInfo> BuffsSpellTable { get; }

    /// <summary>The player's stance, as the server last showed it (NonCombat, Melee, Missile, Magic).</summary>
    CombatMode BuffsCombatMode { get; }

    /// <summary>The player's fellowship (members with their vitals), or null.</summary>
    Fellowship? BuffsFellowship { get; }

    /// <summary>What the server said when the item was last appraised (its mana, its spells), or null.</summary>
    ItemAppraisal? BuffsAppraisal(uint guid);
}

public sealed partial class GameClientBotHost
{
    private static readonly IReadOnlyDictionary<uint, SpellInfo> NoSpells = new Dictionary<uint, SpellInfo>();

    /// <summary>
    /// The spell table, if set apart from <see cref="CombatSpellTable"/> (which BotDriver sets at
    /// start and is used otherwise). Without either, the buffing and healing modules cast nothing.
    /// </summary>
    public SpellTable? BuffsSpells { get; set; }

    public IReadOnlyDictionary<uint, SpellInfo> BuffsSpellTable => BuffsSpells?.Spells ?? CombatSpellTable ?? NoSpells;

    public CombatMode BuffsCombatMode
    {
        get
        {
            // The motion table is written on the network thread; a torn read just means "not yet".
            try { return PlayerGuid is { } me && _client.Motions.TryGetValue(me, out var motion) ? Buffs.Stances.ModeOf(motion.Stance) : CombatMode.NonCombat; }
            catch (InvalidOperationException) { return CombatMode.NonCombat; }
        }
    }

    public Fellowship? BuffsFellowship => _client.Social.Fellowship;

    public ItemAppraisal? BuffsAppraisal(uint guid) => _client.Appraisals.TryGetValue(guid, out var a) ? a : null;
}
