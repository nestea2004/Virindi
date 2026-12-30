using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;
using AcClient.Core.World.Quests;
using AcClient.Core.World.Social;

namespace AcClient.Core.Automation.VTank.Expressions;

/// <summary>
/// The game as the expression functions see it: what they read and the actions they take.
/// <see cref="BotHostMetaWorld"/> is the real one, over LifeTank's <see cref="IBotHost"/>.
/// Ids of vitals are UB's (1 health, 2 stamina, 3 mana); attributes 1-6 (strength..self); skills are AC skill ids.
/// </summary>
public interface IMetaWorld
{
    // ---- the player
    WorldObject? Player { get; }
    string CharacterName { get; }
    Position? Position { get; }
    bool Portaling { get; }
    CombatMode CombatMode { get; }
    void SetCombatMode(CombatMode mode);

    /// <summary>Character properties by AC property id; null when not known.</summary>
    int? CharacterInt(uint key);
    long? CharacterInt64(uint key);
    double? CharacterDouble(uint key);
    bool? CharacterBool(uint key);
    string? CharacterString(uint key);

    uint VitalBase(int vital);
    uint VitalCurrent(int vital);
    uint VitalMax(int vital);
    /// <summary>0 unusable, 1 untrained, 2 trained, 3 specialised (Decal's numbering).</summary>
    int SkillTraining(uint skill);
    uint SkillBase(uint skill);
    uint SkillBuffed(uint skill);
    uint AttributeBase(int attribute);
    uint AttributeBuffed(int attribute);
    /// <summary>The vitae penalty in percent (0 for none).</summary>
    int VitaePercent { get; }

    // ---- spells
    bool KnowsSpell(uint id);
    IReadOnlyList<uint> KnownSpells { get; }
    SpellInfo? Spell(uint id);
    SpellInfo? SpellByName(string name);
    /// <summary>A spell component by its number in formulas.</summary>
    SpellComponentInfo? Component(uint id);
    /// <summary>Seconds left on an active spell on the player (infinity for permanent ones), or null when it is not on.</summary>
    double? SpellRemaining(uint id);

    // ---- objects
    IReadOnlyCollection<WorldObject> Objects { get; }
    WorldObject? Find(uint id);
    /// <summary>Everything the player carries, worn items and packs included.</summary>
    IReadOnlyList<WorldObject> Carried { get; }
    bool IsCarried(uint id);
    WorldObject? EquippedAt(EquipMask slot);
    int FreeItemSlots { get; }
    uint? OpenContainer { get; }
    uint? Selected { get; }
    bool Select(uint id);
    ItemAppraisal? Appraisal(uint id);
    void RequestAppraisal(uint id);
    /// <summary>When the server last sent an object's appraisal, or null if it never has.</summary>
    DateTimeOffset? AppraisedAt(uint id);
    /// <summary>Last known health of a creature, 0..1, or null.</summary>
    float? Health(uint id);

    // ---- actions
    void Use(uint id);
    void UseWithTarget(uint source, uint target);
    void Give(uint target, uint item, int amount);
    void Cast(uint spellId, uint? target);
    void Wield(uint item, EquipMask slot);
    void Salvage(uint ust, IReadOnlyList<uint> items);
    /// <summary>Something typed into the chat box: a line to say, or a /command.</summary>
    void ChatBox(string text);
    /// <summary>A line shown only to the player (echo[]), in a chat colour (VTank's colour numbers).</summary>
    void Echo(string text, int color);
    /// <summary>Puts text in the chat box, unsent, for the player to finish. False when there is no chat box.</summary>
    bool PasteInChat(string text);
    ISteering Steering { get; }

    // ---- social, world
    Fellowship? Fellowship { get; }
    QuestLog? Quests { get; }
    string WorldName { get; }
    /// <summary>The account's name; only ever given to metas as a hash.</summary>
    string Account { get; }
    /// <summary>Server time in seconds (the game calendar's clock), NaN when not known.</summary>
    double ServerTime { get; }
}

/// <summary>
/// What the meta runner offers expressions: its state (vtgetmetastate/vtsetmetastate), VTank settings
/// (vtgetsetting/vtsetsetting) and UtilityBelt options (uboptget/uboptset). Implemented by the meta module.
/// </summary>
public interface IMetaControl
{
    bool LegacyQuestStatus => false;
    string MetaState { get; }
    /// <summary>Changes state (as the SetState action does). False if there is no such state.</summary>
    bool SetMetaState(string state);
    /// <summary>A setting's value as text, or null when there is no such setting.</summary>
    string? GetSetting(string name);
    /// <summary>Changes a setting. False when there is no such setting or the value does not fit it.</summary>
    bool SetSetting(string name, string value);

    string? GetUbOption(string name) => null;
    bool SetUbOption(string name, string value) => false;

    /// <summary>The windows the meta has made, for the ui functions; null when there are none to have.</summary>
    Meta.MetaViews? Views => null;

    /// <summary>Gives someone what a loot profile keeps ("/ub ig"). False when something else is still being given.</summary>
    bool GiveProfile(string profile, string target) => false;
    /// <summary>Names of the links to the player's other clients on this PC.</summary>
    IReadOnlyList<string> OtherClients => [];
}
