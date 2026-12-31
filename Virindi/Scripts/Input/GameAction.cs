namespace Virindi;

/// <summary>
/// The names of every bindable action. They are also the Godot InputMap action names, so
/// <c>Input.IsActionPressed(GameAction.Jump)</c> works as well as <see cref="Keybinds.IsPressed"/>.
/// </summary>
public static class GameAction
{
    // Movement (held).
    public const string MoveForward = "move_forward";
    public const string MoveBack = "move_back";
    public const string TurnLeft = "turn_left";
    public const string TurnRight = "turn_right";
    public const string StrafeLeft = "strafe_left";
    public const string StrafeRight = "strafe_right";
    public const string Walk = "walk";
    public const string Jump = "jump";
    public const string Autorun = "autorun";

    // Combat and interaction.
    public const string CombatToggle = "combat_toggle";
    public const string Use = "use";
    public const string PickUp = "pick_up";
    public const string TargetNearestEnemy = "target_nearest_enemy";
    public const string TargetNextEnemy = "target_next_enemy";
    public const string TargetPreviousEnemy = "target_previous_enemy";
    /// <summary>Nearest / next / previous of a group: "being", "player", "npc", "item" or "corpse" (enemies have their own above).</summary>
    public static string TargetNearest(string group) => $"target_nearest_{group}";
    public static string TargetNext(string group) => $"target_next_{group}";
    public static string TargetPrevious(string group) => $"target_previous_{group}";
    public static readonly (string Id, string Plural)[] TargetGroups =
        { ("being", "NPCs or enemies"), ("player", "players"), ("npc", "NPCs"), ("item", "items"), ("corpse", "corpses") };
    /// <summary>The original client's other selection keys, and its examine key.</summary>
    public const string SelectLastAttacker = "select_last_attacker";
    public const string SelectPrevious = "select_previous";
    public const string SelectSelf = "select_self";
    public const string Examine = "examine_selected";
    /// <summary>Melee and missile attacks by height (hold to charge the power bar, tap for its setting).</summary>
    public const string AttackHigh = "attack_high";
    public const string AttackMedium = "attack_medium";
    public const string AttackLow = "attack_low";

    /// <summary>Action bar slot <paramref name="slot"/> (1-12).</summary>
    public static string ActionBar(int slot) => $"action_bar_{slot}";
    /// <summary>Quick bar (item shortcut) slot <paramref name="slot"/> (1-9).</summary>
    public static string QuickSlot(int slot) => $"quick_slot_{slot}";
    public const string PreviousSpell = "previous_spell";
    public const string NextSpell = "next_spell";
    public const string PreviousSpellBar = "previous_spell_bar";
    public const string NextSpellBar = "next_spell_bar";
    public const string CastSelected = "cast_selected";
    public const string FirstSpell = "first_spell";
    public const string LastSpell = "last_spell";
    public const string FirstSpellBar = "first_spell_bar";
    public const string LastSpellBar = "last_spell_bar";

    // Camera.
    /// <summary>Puts the camera back behind the character and lets it follow again (retail CameraViewDefault).</summary>
    public const string CameraReset = "camera_reset";

    /// <summary>Looks out of the character's own eyes, or back (retail CameraViewFirstPerson).</summary>
    public const string FirstPerson = "first_person";

    /// <summary>Held: the camera swings round, over or in and out smoothly (the original's numpad keys).</summary>
    public const string CameraLeft = "camera_left";
    public const string CameraRight = "camera_right";
    public const string CameraUp = "camera_up";
    public const string CameraDown = "camera_down";
    public const string ZoomIn = "camera_zoom_in";
    public const string ZoomOut = "camera_zoom_out";

    /// <summary>Resting poses, held until you move or press the key again.</summary>
    public const string Sit = "sit";
    public const string Crouch = "crouch";
    public const string LieDown = "lie_down";

    // Windows.
    public const string Menu = "menu";
    public const string OpenInventory = "open_inventory";
    public const string OpenPaperdoll = "open_paperdoll";
    public const string OpenSpellbook = "open_spellbook";
    public const string OpenCharacter = "open_character";
    public const string OpenMap = "open_map";
    public const string OpenFriends = "open_friends";
    public const string OpenOptions = "open_options";
    public const string OpenQuests = "open_quests";
    public const string OpenLifeTank = "open_lifetank";
    public const string OpenMagTools = "open_magtools";
    public const string OpenHousing = "open_housing";
    public const string GestureWheel = "gesture_wheel";
    public const string TradeWithTarget = "trade_with_target";

    // Chat.
    public const string ChatFocus = "chat_focus";
    public const string Reply = "reply";

    // System.
    public const string Screenshot = "screenshot";
    public const string ToggleFps = "toggle_fps";
    public const string DebugCollision = "debug_collision";
}
