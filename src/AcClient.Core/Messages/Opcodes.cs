namespace AcClient.Core.Messages;

/// <summary>Top-level message opcodes (the first dword of every game message).</summary>
public enum Opcode : uint
{
    /// <summary>A player died nearby: the line for it, the victim, the killer (0 when nobody).</summary>
    PlayerKilled                    = 0x019E,
    /// <summary>One of the player's kept positions changed: sequence, which one, the position.</summary>
    PrivateUpdatePosition           = 0x02DB,
    PrivateUpdateVital              = 0x02E7,
    PrivateUpdateVitalCurrent       = 0x02E9,
    HearSpeech                      = 0x02BB,
    HearRangedSpeech                = 0x02BC,
    CharacterLogOff                 = 0xF653,
    /// <summary>To the server: delete a character. Back from it: the request was accepted, and a new CharacterList follows.</summary>
    CharacterDelete                 = 0xF655,
    CharacterEnterWorld             = 0xF657,
    CharacterList                   = 0xF658,
    CharacterError                  = 0xF659,
    ObjectCreate                    = 0xF745,
    PlayerCreate                    = 0xF746,
    ObjectDelete                    = 0xF747,
    UpdatePosition                  = 0xF748,
    ParentEvent                     = 0xF749,
    PickupEvent                     = 0xF74A,
    GameEvent                       = 0xF7B0,
    GameAction                      = 0xF7B1,
    AccountBanned                   = 0xF7C1,
    CharacterEnterWorldRequest      = 0xF7C8,
    CharacterRestore                = 0xF7D9,
    AccountBoot                     = 0xF7DC,
    TurbineChat                     = 0xF7DE,
    CharacterEnterWorldServerReady  = 0xF7DF,
    ServerMessage                   = 0xF7E0,
    ServerName                      = 0xF7E1,
    DddInterrogation                = 0xF7E5,
    DddInterrogationResponse        = 0xF7E6,
    DddBeginDdd                     = 0xF7E7,
    DddEndDdd                       = 0xF7EA,
    UpdateMotion                    = 0xF74C,
    ObjDescEvent = 0xF625,
    VectorUpdate                    = 0xF74E,
    PlayerTeleport                  = 0xF751,
    SetState                        = 0xF74B,
    Sound                           = 0xF750,
    PublicUpdatePropertyInt64       = 0x02D0,
    PublicUpdatePropertyBool        = 0x02D2,
    PlayScriptId                    = 0xF754,
    PlayEffect                      = 0xF755,
    // Inventory
    InventoryRemoveObject           = 0x0024,
    SetStackSize                    = 0x0197,
    PublicUpdatePropertyInt         = 0x02CE,
    PublicUpdateInstanceId          = 0x02DA,
    PublicUpdatePropertyString      = 0x02D6,
    /// <summary>The object changed: its whole description again, laid out as in ObjectCreate.</summary>
    UpdateObject                    = 0xF7DB,
}

/// <summary>Sub-types carried inside an <see cref="Opcode.GameEvent"/> message.</summary>
public enum GameEventType : uint
{
    PopupString                  = 0x0004,
    HouseUpdateRestrictions      = 0x0248,
    QueryItemManaResponse        = 0x0264,
    PlayerDescription            = 0x0013,
    ChannelBroadcast             = 0x0147,
    IdentifyObjectResponse       = 0x00C9,
    ApproachVendor               = 0x0062,
    WeenieError                  = 0x028A,
    WeenieErrorWithString        = 0x028B,
    Tell                         = 0x02BD,
    CommunicationTransientString = 0x02EB,
    UpdateHealth                 = 0x01C0,
    UseDone                      = 0x01C7,
    // Inventory
    InventoryPutObjInContainer   = 0x0022,
    WieldObject                  = 0x0023,
    CloseGroundContainer         = 0x0052,
    InventoryServerSaveFailed    = 0x00A0,
    ViewContents                 = 0x0196,
    InventoryPutObjectIn3D       = 0x019A,
    // Combat and magic
    AttackDone                   = 0x01A7,
    CombatCommenceAttack         = 0x01B8,
    AttackerNotification         = 0x01B1,
    DefenderNotification         = 0x01B2,
    EvasionAttackerNotification  = 0x01B3,
    EvasionDefenderNotification  = 0x01B4,
    VictimNotification           = 0x01AC,
    KillerNotification           = 0x01AD,
    MagicUpdateSpell             = 0x02C1,
    MagicRemoveSpell             = 0x01A8,
    MagicUpdateEnchantment       = 0x02C2,
    MagicRemoveEnchantment       = 0x02C3,
    MagicUpdateMultipleEnchantments = 0x02C4,
    MagicRemoveMultipleEnchantments = 0x02C5,
    MagicPurgeEnchantments       = 0x02C6,
    MagicDispelEnchantment       = 0x02C7,
    MagicDispelMultipleEnchantments = 0x02C8,
    MagicPurgeBadEnchantments    = 0x0312,
}

/// <summary>Sub-types carried inside an <see cref="Opcode.GameAction"/> message.</summary>
public enum GameActionType : uint
{
    Talk          = 0x0015,
    Tell          = 0x005D,
    ChangeCombatMode = 0x0053,
    LoginComplete = 0x00A1,
    QueryHealth   = 0x01BF,
    QueryItemMana = 0x0263,
    IdentifyObject = 0x00C8,
    TitleSet      = 0x002C,
    AddShortCut   = 0x019C,
    RemoveShortCut = 0x019D,
    AllegianceUpdateRequest = 0x001F,
    Jump          = 0xF61B,
    MoveToState   = 0xF61C,
    AutonomousPosition = 0xF753,
    UseWithTarget = 0x0035,
    VendorBuy     = 0x005F,
    VendorSell    = 0x0060,
    Use           = 0x0036,
    // Inventory
    PutItemInContainer        = 0x0019,
    GetAndWieldItem           = 0x001A,
    DropItem                  = 0x001B,
    /// <summary>Hands an item to a person or NPC: target, item, amount.</summary>
    GiveObjectRequest         = 0x00CD,
    StackableMerge            = 0x0054,
    StackableSplitToContainer = 0x0055,
    StackableSplitTo3D        = 0x0056,
    NoLongerViewingContents   = 0x0195,
    StackableSplitToWield     = 0x019B,
    // Combat and magic
    TargetedMeleeAttack       = 0x0008,
    TargetedMissileAttack     = 0x000A,
    CancelAttack              = 0x01B7,
    CastUntargetedSpell       = 0x0048,
    CastTargetedSpell         = 0x004A,
    AddSpellFavorite          = 0x01E3,
    RemoveSpellFavorite       = 0x01E4,
    /// <summary>Deletes a spell from the spellbook for good: spell id. Answered with MagicRemoveSpell.</summary>
    RemoveSpell               = 0x01A8,
}

/// <summary>Combat stances, as the server stores them (CombatMode).</summary>
public enum CombatMode : uint
{
    NonCombat = 1,
    Melee     = 2,
    Missile   = 4,
    Magic     = 8,
}

/// <summary>Fragment queue ids. The server does not check them on receipt; we use the retail ones.</summary>
public enum MessageQueue : ushort
{
    Event   = 0x01,
    Control = 0x02,
    Weenie  = 0x03,
    Login   = 0x04,
    Database = 0x05,
    UI      = 0x09,
}

public enum ChatMessageType : uint
{
    Broadcast = 0x00, AllChannels = 0x01, Speech = 0x02, Tell = 0x03, OutgoingTell = 0x04,
    System = 0x05, Combat = 0x06, Magic = 0x07, Channel = 0x08, ChannelSend = 0x09,
    Social = 0x0A, SocialSend = 0x0B, Emote = 0x0C, Advancement = 0x0D, Abuse = 0x0E,
    Help = 0x0F, Appraisal = 0x10, Spellcasting = 0x11, Allegiance = 0x12, Fellowship = 0x13,
    WorldBroadcast = 0x14, CombatEnemy = 0x15, CombatSelf = 0x16, Recall = 0x17,
    Craft = 0x18, Salvaging = 0x19, AdminTell = 0x1F,
}
