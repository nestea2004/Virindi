using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Social;

namespace AcClient.Core.Tests.Automation;

/// <summary>The healing and buffing modules' part of the fake game.</summary>
public sealed partial class FakeBotHost
{
    /// <summary>The spell table the tests give the character (see Buffs.SpellFixtures).</summary>
    public Dictionary<uint, SpellInfo> SpellTable { get; set; } = new();
    public IReadOnlyDictionary<uint, SpellInfo> BuffsSpellTable => SpellTable;

    /// <summary>The spell components by number, as the dats have them; null as before they are read.</summary>
    public IReadOnlyDictionary<uint, SpellComponentInfo>? ExprComponents { get; set; }

    /// <summary>The stance the server shows; a SetCombatMode request is only recorded, so tests set this.</summary>
    public CombatMode Stance { get; set; } = CombatMode.Magic;
    public CombatMode BuffsCombatMode => Stance;

    public Fellowship? Fellowship { get; set; }
    public Fellowship? BuffsFellowship => Fellowship;

    public Dictionary<uint, ItemAppraisal> Appraisals { get; } = new();
    public ItemAppraisal? BuffsAppraisal(uint guid) => Appraisals.TryGetValue(guid, out var a) ? a : null;

    /// <summary>A line from the server in the chat window.</summary>
    public void ServerSays(string text, ChatMessageType type = ChatMessageType.Magic) => Say(new ChatLine(type, "", text));
}
