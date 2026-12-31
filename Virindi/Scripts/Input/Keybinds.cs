using Godot;

namespace Virindi;

/// <summary>How an action is read: held (movement, polled every frame) or pressed (fires once).</summary>
public enum ActionKind { Held, Pressed }

/// <summary>One entry in the keybinding registry.</summary>
public sealed record ActionInfo(string Id, string Label, string Category, ActionKind Kind, KeyChord DefaultPrimary, KeyChord DefaultSecondary, bool Fixed = false);

/// <summary>
/// The central registry of bindable actions. Each action has two slots (primary and secondary);
/// the player's choices live in <c>user://keybinds.cfg</c> and are rebuilt into Godot's InputMap
/// by <see cref="Initialize"/>, so both <see cref="IsPressed"/> and Godot's own
/// <c>Input.IsActionPressed(name)</c> see them.
///
/// Extra modifiers are tolerated (Shift+W still runs forward, 1 still fires while walking)
/// unless another action is bound to exactly that chord (Shift+1), which then wins.
/// </summary>
public static class Keybinds
{
    public const string ConfigPath = "user://keybinds.cfg";
    public const int Slots = 2;

    private static readonly List<ActionInfo> _actions = BuildActions();
    private static readonly Dictionary<string, ActionInfo> _byId = _actions.ToDictionary(a => a.Id);
    private static readonly Dictionary<string, KeyChord[]> _bindings = new();
    private static bool _initialized;

    /// <summary>Raised after any binding changes (rebind, reset, load).</summary>
    public static event Action? Changed;

    public static IReadOnlyList<ActionInfo> Actions => _actions;

    public static ActionInfo? Info(string action) => _byId.GetValueOrDefault(action);

    // ------------------------------------------------------------------ registry

    private static List<ActionInfo> BuildActions()
    {
        var list = new List<ActionInfo>();
        void Add(string id, string label, string category, ActionKind kind, Key primary, Key secondary = Key.None, bool isFixed = false) =>
            list.Add(new ActionInfo(id, label, category, kind, KeyChord.Of(primary), KeyChord.Of(secondary), isFixed));
        void AddChord(string id, string label, string category, KeyChord primary) =>
            list.Add(new ActionInfo(id, label, category, ActionKind.Pressed, primary, KeyChord.None, false));

        const string Movement = "Movement", Combat = "Combat", Bar = "Action bar", Windows = "Windows", Chat = "Chat", System = "System";
        Add(GameAction.MoveForward, "Move forward", Movement, ActionKind.Held, Key.W, Key.Up);
        Add(GameAction.MoveBack, "Move back", Movement, ActionKind.Held, Key.S, Key.Down);
        Add(GameAction.TurnLeft, "Turn left", Movement, ActionKind.Held, Key.A, Key.Left);
        Add(GameAction.TurnRight, "Turn right", Movement, ActionKind.Held, Key.D, Key.Right);
        Add(GameAction.StrafeLeft, "Sidestep left", Movement, ActionKind.Held, Key.Q);
        Add(GameAction.StrafeRight, "Sidestep right", Movement, ActionKind.Held, Key.E);
        Add(GameAction.Walk, "Walk (hold)", Movement, ActionKind.Held, Key.Shift);
        Add(GameAction.Jump, "Jump", Movement, ActionKind.Held, Key.Space);
        Add(GameAction.Autorun, "Autorun", Movement, ActionKind.Pressed, Key.Numlock);

        Add(GameAction.Sit, "Sit down (or stand up)", Movement, ActionKind.Pressed, Key.Comma);
        Add(GameAction.Crouch, "Crouch (or stand up)", Movement, ActionKind.Pressed, Key.N);
        Add(GameAction.LieDown, "Lie down (or stand up)", Movement, ActionKind.Pressed, Key.Period);
        Add(GameAction.CameraLeft, "Swing camera left (hold)", "Camera", ActionKind.Held, Key.Kp4);
        Add(GameAction.CameraRight, "Swing camera right (hold)", "Camera", ActionKind.Held, Key.Kp6);
        Add(GameAction.CameraUp, "Raise camera (hold)", "Camera", ActionKind.Held, Key.Kp8);
        Add(GameAction.CameraDown, "Lower camera (hold)", "Camera", ActionKind.Held, Key.Kp2);
        Add(GameAction.ZoomIn, "Zoom in (hold)", "Camera", ActionKind.Held, Key.KpSubtract);
        Add(GameAction.ZoomOut, "Zoom out (hold)", "Camera", ActionKind.Held, Key.KpAdd);
        Add(GameAction.CameraReset, "Reset camera behind you", "Camera", ActionKind.Pressed, Key.Kp0);
        Add(GameAction.FirstPerson, "First-person view", "Camera", ActionKind.Pressed, Key.KpPeriod);

        Add(GameAction.CombatToggle, "Toggle combat mode", Combat, ActionKind.Pressed, Key.Quoteleft);
        Add(GameAction.Use, "Use selected", Combat, ActionKind.Pressed, Key.R);
        Add(GameAction.PickUp, "Pick up selected", Combat, ActionKind.Pressed, Key.F);
        // WoW-style targeting: Tab cycles enemies in front, Shift+Tab goes back, Backspace takes the nearest.
        Add(GameAction.TargetNearestEnemy, "Target nearest enemy", Combat, ActionKind.Pressed, Key.Backspace, Key.Bracketleft);
        Add(GameAction.TargetNextEnemy, "Target next enemy", Combat, ActionKind.Pressed, Key.Tab);
        AddChord(GameAction.TargetPreviousEnemy, "Target previous enemy", Combat, new KeyChord(Key.Tab, Shift: true));
        // Cycling other things, as the original client's selection keys: unbound until you choose keys.
        foreach (var (group, plural) in GameAction.TargetGroups)
        {
            // = and - step through everyone on the radar, as in the original client.
            bool being = group == "being";
            string one = being ? "NPC or enemy" : plural.TrimEnd('s');
            Add(GameAction.TargetNearest(group), $"Target nearest {one}", Combat, ActionKind.Pressed, Key.None);
            Add(GameAction.TargetNext(group), $"Target next {one}", Combat, ActionKind.Pressed, being ? Key.Equal : Key.None);
            Add(GameAction.TargetPrevious(group), $"Target previous {one}", Combat, ActionKind.Pressed, being ? Key.Minus : Key.None);
        }
        Add(GameAction.SelectLastAttacker, "Target last attacker", Combat, ActionKind.Pressed, Key.Home);
        Add(GameAction.SelectPrevious, "Select previous selection", Combat, ActionKind.Pressed, Key.Y);
        Add(GameAction.SelectSelf, "Select yourself", Combat, ActionKind.Pressed, Key.U);
        Add(GameAction.Examine, "Examine selected", Combat, ActionKind.Pressed, Key.T);
        Add(GameAction.AttackHigh, "Attack high", Combat, ActionKind.Held, Key.Z);
        Add(GameAction.AttackMedium, "Attack medium", Combat, ActionKind.Held, Key.X);
        Add(GameAction.AttackLow, "Attack low", Combat, ActionKind.Held, Key.V);

        Key[] barKeys = { Key.Key1, Key.Key2, Key.Key3, Key.Key4, Key.Key5, Key.Key6, Key.Key7, Key.Key8, Key.Key9, Key.Key0, Key.Minus, Key.Equal };
        for (int i = 0; i < barKeys.Length; i++)
            if (i < 10) Add(GameAction.ActionBar(i + 1), $"Action bar slot {i + 1}", Bar, ActionKind.Pressed, barKeys[i]);
            else AddChord(GameAction.ActionBar(i + 1), $"Action bar slot {i + 1}", Bar, new KeyChord(barKeys[i], Ctrl: true)); // plain - and = target
        // The quick bar: Ctrl+1-9 always; plain 1-9 too while no spell bar is showing.
        for (int i = 0; i < 9; i++)
            AddChord(GameAction.QuickSlot(i + 1), $"Quick bar slot {i + 1}", Bar, new KeyChord(barKeys[i], Ctrl: true));
        // Retail AC magic-combat defaults: Insert / Page Up change tab, Delete / Page Down change
        // spell, End casts; with Ctrl they jump to the first / last.
        Add(GameAction.PreviousSpellBar, "Previous spell bar", Bar, ActionKind.Pressed, Key.Insert);
        Add(GameAction.NextSpellBar, "Next spell bar", Bar, ActionKind.Pressed, Key.Pageup);
        Add(GameAction.PreviousSpell, "Select previous spell", Bar, ActionKind.Pressed, Key.Delete);
        Add(GameAction.NextSpell, "Select next spell", Bar, ActionKind.Pressed, Key.Pagedown);
        Add(GameAction.CastSelected, "Cast selected spell", Bar, ActionKind.Pressed, Key.End);
        AddChord(GameAction.FirstSpellBar, "First spell bar", Bar, new KeyChord(Key.Insert, Ctrl: true));
        AddChord(GameAction.LastSpellBar, "Last spell bar", Bar, new KeyChord(Key.Pageup, Ctrl: true));
        AddChord(GameAction.FirstSpell, "Select first spell", Bar, new KeyChord(Key.Delete, Ctrl: true));
        AddChord(GameAction.LastSpell, "Select last spell", Bar, new KeyChord(Key.Pagedown, Ctrl: true));

        Add(GameAction.Menu, "Game menu", Windows, ActionKind.Pressed, Key.Escape, isFixed: true);
        Add(GameAction.OpenInventory, "Inventory", Windows, ActionKind.Pressed, Key.I);
        Add(GameAction.OpenPaperdoll, "Equipment (paperdoll)", Windows, ActionKind.Pressed, Key.P);
        Add(GameAction.OpenSpellbook, "Spellbook", Windows, ActionKind.Pressed, Key.B);
        Add(GameAction.OpenCharacter, "Character", Windows, ActionKind.Pressed, Key.C);
        Add(GameAction.OpenMap, "Map", Windows, ActionKind.Pressed, Key.M);
        Add(GameAction.OpenFriends, "Friends", Windows, ActionKind.Pressed, Key.O);
        Add(GameAction.OpenQuests, "Quest log", Windows, ActionKind.Pressed, Key.L);
        Add(GameAction.OpenHousing, "My House", Windows, ActionKind.Pressed, Key.H);
        Add(GameAction.GestureWheel, "Gesture wheel (hold, or tap)", Windows, ActionKind.Pressed, Key.G);
        Add(GameAction.TradeWithTarget, "Trade with the selected player", Windows, ActionKind.Pressed, Key.None);
        Add(GameAction.OpenLifeTank, "LifeTank macro", Windows, ActionKind.Pressed, Key.K);
        Add(GameAction.OpenMagTools, "Mag-Tools", Windows, ActionKind.Pressed, Key.J);
        Add(GameAction.OpenOptions, "Options", Windows, ActionKind.Pressed, Key.F10);

        Add(GameAction.ChatFocus, "Open chat", Chat, ActionKind.Pressed, Key.Enter, Key.KpEnter);
        AddChord(GameAction.Reply, "Reply to last tell", Chat, new KeyChord(Key.R, Ctrl: true)); // Backspace targets now

        Add(GameAction.Screenshot, "Screenshot", System, ActionKind.Pressed, Key.F12, Key.Print);
        AddChord(GameAction.ToggleFps, "Show frame rate", System, new KeyChord(Key.F, Ctrl: true));
        Add(GameAction.DebugCollision, "Show collision shapes", System, ActionKind.Pressed, Key.F3);
        return list;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>True while the action is held (call from _Process / _PhysicsProcess).</summary>
    public static bool IsPressed(string action)
    {
        EnsureInitialized();
        return InputMap.HasAction(action) && Godot.Input.IsActionPressed(action);
    }

    /// <summary>True on the frame the action went down (polling; call from _Process).</summary>
    public static bool JustPressed(string action)
    {
        EnsureInitialized();
        if (!InputMap.HasAction(action) || !Godot.Input.IsActionJustPressed(action)) return false;
        return !Exact(action) || Godot.Input.IsActionJustPressed(action, exactMatch: true)
            || !_actions.Any(a => a.Id != action && a.Kind == ActionKind.Pressed && Godot.Input.IsActionJustPressed(a.Id, exactMatch: true));
    }

    public static bool JustReleased(string action)
    {
        EnsureInitialized();
        return InputMap.HasAction(action) && Godot.Input.IsActionJustReleased(action);
    }

    /// <summary>
    /// True when <paramref name="e"/> is the press (not echo) of the action. For _Input / _UnhandledInput.
    /// Extra modifiers are tolerated (1 still fires while Shift is held to walk) unless another
    /// action is bound to exactly that chord (Shift+1), which then wins.
    /// </summary>
    public static bool Matches(InputEvent e, string action, bool allowEcho = false)
    {
        EnsureInitialized();
        if (!InputMap.HasAction(action) || !e.IsActionPressed(action, allowEcho)) return false;
        return !Exact(action) || e.IsActionPressed(action, allowEcho, exactMatch: true)
            || !_actions.Any(a => a.Id != action && a.Kind == ActionKind.Pressed && e.IsActionPressed(a.Id, allowEcho, exactMatch: true));
    }

    private static bool Exact(string action) => _byId.TryGetValue(action, out var info) && info.Kind == ActionKind.Pressed;

    /// <summary>The action's binding in <paramref name="slot"/> (0 primary, 1 secondary).</summary>
    public static KeyChord Get(string action, int slot = 0)
    {
        EnsureInitialized();
        return _bindings.TryGetValue(action, out var chords) && slot is >= 0 and < Slots ? chords[slot] : KeyChord.None;
    }

    /// <summary>The key to print on a hint, e.g. "I" or "Ctrl+1"; empty when unbound.</summary>
    public static string Label(string action)
    {
        var primary = Get(action, 0);
        return (primary.IsNone ? Get(action, 1) : primary).Display();
    }

    /// <summary>Every other (action, slot) already using <paramref name="chord"/>.</summary>
    public static List<(ActionInfo Action, int Slot)> Conflicts(KeyChord chord, string? except = null, int exceptSlot = -1)
    {
        EnsureInitialized();
        var found = new List<(ActionInfo, int)>();
        if (chord.IsNone) return found;
        foreach (var info in _actions)
        for (int slot = 0; slot < Slots; slot++)
        {
            if (info.Id == except && slot == exceptSlot) continue;
            if (Get(info.Id, slot) == chord) found.Add((info, slot));
        }
        return found;
    }

    // ------------------------------------------------------------------ changes

    /// <summary>
    /// Binds <paramref name="chord"/> to the action's slot. Any other action using the same chord
    /// loses it (returned, so the UI can say so). Saves and rebuilds the InputMap.
    /// </summary>
    public static List<(ActionInfo Action, int Slot)> Rebind(string action, int slot, KeyChord chord)
    {
        EnsureInitialized();
        if (!_byId.TryGetValue(action, out var info) || info.Fixed || slot is < 0 or >= Slots) return new();
        var displaced = Conflicts(chord, action, slot);
        foreach (var (other, otherSlot) in displaced) _bindings[other.Id][otherSlot] = KeyChord.None;
        _bindings[action][slot] = chord;
        Commit();
        return displaced;
    }

    public static void Clear(string action, int slot) => Rebind(action, slot, KeyChord.None);

    /// <summary>Options' "Invert zoom keys": Numpad + zooms in and - out, instead of + out and - in.</summary>
    public static bool ZoomInverted
    {
        get => Get(GameAction.ZoomIn) == KeyChord.Of(Key.KpAdd);
        set
        {
            if (value == ZoomInverted) return;
            Rebind(GameAction.ZoomIn, 0, KeyChord.Of(value ? Key.KpAdd : Key.KpSubtract));
            Rebind(GameAction.ZoomOut, 0, KeyChord.Of(value ? Key.KpSubtract : Key.KpAdd));
        }
    }

    public static void ResetToDefaults()
    {
        foreach (var info in _actions) _bindings[info.Id] = new[] { info.DefaultPrimary, info.DefaultSecondary };
        Commit();
    }

    private static void Commit()
    {
        Apply();
        Save();
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------ persistence

    /// <summary>Loads keybinds.cfg and rebuilds the InputMap. Safe to call more than once.</summary>
    public static void Initialize()
    {
        _initialized = true;
        Load();
        Apply();
        Changed?.Invoke();
    }

    private static void EnsureInitialized()
    {
        if (!_initialized) Initialize();
    }

    private static void Load()
    {
        foreach (var info in _actions) _bindings[info.Id] = new[] { info.DefaultPrimary, info.DefaultSecondary };
        var config = new ConfigFile();
        if (config.Load(ConfigPath) != Error.Ok) return;
        foreach (var info in _actions)
        {
            if (info.Fixed || !config.HasSectionKey("bindings", info.Id)) continue;
            var stored = config.GetValue("bindings", info.Id).AsStringArray();
            var chords = _bindings[info.Id];
            for (int slot = 0; slot < Slots; slot++)
                chords[slot] = slot < stored.Length ? KeyChord.Parse(stored[slot]) : KeyChord.None;
        }
        // Before version 2, - and = were the last two action bar slots: they target now, and the slots take Ctrl with them.
        if (config.GetValue("meta", "version", 1).AsInt32() < 2)
            foreach (var (slot, key) in new[] { (11, Key.Minus), (12, Key.Equal) })
            {
                var chords = _bindings[GameAction.ActionBar(slot)];
                var moved = new KeyChord(key, Ctrl: true);
                bool taken = _bindings.Values.Any(b => b.Contains(moved));
                for (int i = 0; i < Slots; i++)
                    if (chords[i] == KeyChord.Of(key)) { chords[i] = taken ? KeyChord.None : moved; taken = true; }
            }
        // Version 2 files from 0.5.6 may hold the zoom keys the other way round, as it had them.
        if (config.GetValue("meta", "version", 1).AsInt32() < 3
            && _bindings[GameAction.ZoomIn][0] == KeyChord.Of(Key.KpAdd) && _bindings[GameAction.ZoomOut][0] == KeyChord.Of(Key.KpSubtract))
            (_bindings[GameAction.ZoomIn][0], _bindings[GameAction.ZoomOut][0]) = (KeyChord.Of(Key.KpSubtract), KeyChord.Of(Key.KpAdd));
        // Actions added since the file was saved start with their defaults, but your own
        // bindings come first: a default key you already use elsewhere is left off.
        var yours = _actions.Where(a => !a.Fixed && config.HasSectionKey("bindings", a.Id))
            .SelectMany(a => _bindings[a.Id]).Where(c => !c.IsNone).ToHashSet();
        foreach (var info in _actions)
        {
            if (info.Fixed || config.HasSectionKey("bindings", info.Id)) continue;
            var chords = _bindings[info.Id];
            for (int slot = 0; slot < Slots; slot++)
                if (yours.Contains(chords[slot])) chords[slot] = KeyChord.None;
        }
    }

    private static void Save()
    {
        var config = new ConfigFile();
        config.SetValue("meta", "version", 3);
        foreach (var info in _actions)
        {
            if (info.Fixed) continue;
            var chords = _bindings[info.Id];
            config.SetValue("bindings", info.Id, new string[] { chords[0].ToString(), chords[1].ToString() });
        }
        config.Save(ConfigPath);
    }

    /// <summary>Rebuilds every registered action in Godot's InputMap from the current bindings.</summary>
    private static void Apply()
    {
        foreach (var info in _actions)
        {
            if (!InputMap.HasAction(info.Id)) InputMap.AddAction(info.Id, 0.5f);
            InputMap.ActionEraseEvents(info.Id);
            foreach (var chord in _bindings[info.Id])
                if (chord.ToEvent() is { } e) InputMap.ActionAddEvent(info.Id, e);
        }
    }
}
