using System.Collections.Concurrent;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Combat;

/// <summary>
/// Combat and spellcasting for the world screen: the combat stance toggle, the power bar
/// (hold Z / X / V to charge a high / medium / low attack, release to swing), the spellbook
/// window (B), and the action bar filled from the first spell bar (keys 1..9, 0, -, = cast on
/// the current target, or untargeted spells on yourself). Add it as a child of the world screen
/// after the HUD; it marshals the client's network-thread events itself.
/// Casting is WoW-style: a casting bar (<see cref="CastBar"/>) fills while the server works on the
/// cast and flashes the result, the bar's slots show a busy swipe meanwhile, slots are tinted
/// blue when mana is short of the spell's base cost or red when the spell is not known, and
/// hovering a slot shows the spell's card (<see cref="SpellTooltip"/>).
/// </summary>
public partial class CombatController : Node
{
    /// <summary>Seconds a full charge takes.</summary>
    private const float ChargeTime = 1.0f;
    /// <summary>Give up waiting for AttackDone / UseDone after this many seconds.</summary>
    private const double BusyTimeout = 4.0;

    /// <summary>
    /// Attack keys, by height. If the keybinding registry gains "attack_high" / "attack_medium" /
    /// "attack_low" actions they are used; otherwise these fixed keys (C is the character window).
    /// </summary>
    private static readonly (string Action, Key Key, AttackHeight Height)[] HeightKeys =
    {
        ("attack_high", Key.Z, AttackHeight.High),
        ("attack_medium", Key.X, AttackHeight.Medium),
        ("attack_low", Key.V, AttackHeight.Low),
    };

    private readonly GameClient _client;
    private readonly Func<uint?> _currentTarget;
    private readonly Hud.Hud _hud;
    private readonly ConcurrentQueue<Action> _mainThread = new();
    private DatCollection? _dats;
    private SpellData? _data;
    private SpellbookWindow _spellbook = null!;
    private SpellBarsWindow _savedBars = null!;
    private readonly Queue<SpellBarStep> _barSteps = new(); // a saved set being put on the bars
    private double _barStepWait;
    private PowerBar _powerBar = null!;
    private CastBar _castBar = null!;
    private readonly CastTracker _cast = new();
    private string? _chargeKey;
    private double _heldFor;
    /// <summary>A key let go sooner than this is a tap: attack at the bar's remembered setting.</summary>
    private const double TapTime = 0.2;
    private double _attackBusy;
    private double _usabilityPoll;
    private int _castingIndex = -1; // bar position of the spell being cast
    private (uint Item, uint Spell)? _casterSpell; // the wielded caster and the spell built into it
    private readonly uint?[] _slotSpells = new uint?[ActionBar.SlotCount]; // what each slot shows

    public CombatController(GameClient client, Func<uint?> currentTarget, Hud.Hud hud, DatCollection? dats = null)
    {
        _client = client;
        _currentTarget = currentTarget;
        _hud = hud;
        _dats = dats;
        Name = "Combat";
    }

    /// <summary>True while in a combat stance.</summary>
    public bool InCombat { get; private set; }

    /// <summary>The stance last asked for (NonCombat outside combat).</summary>
    public CombatMode Mode { get; private set; } = CombatMode.NonCombat;

    /// <summary>True while a spell is being cast: sent, and the server has not yet ended it (the slots show a swipe).</summary>
    public bool IsCasting => _cast.Awaiting;

    /// <summary>The cast in progress (or the last one), for the casting bar and previews.</summary>
    public CastTracker CastState => _cast;

    /// <summary>The casting bar, for previews.</summary>
    internal CastBar CastBar => _castBar;

    public bool SpellbookVisible => _spellbook.IsVisibleInTree();

    /// <summary>The power bar, for previews.</summary>
    internal PowerBar PowerBar => _powerBar;

    public override void _Ready()
    {
        _dats ??= FindMainDats();
        if (_dats is not null) _data = SpellData.For(_dats);
        else GD.PushWarning("Combat: no dats, so spells show without names or icons.");

        var layer = new CanvasLayer { Layer = 5, Name = "CombatLayer" };
        AddChild(layer);
        var root = new Control { Theme = Palette.CreateTheme(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(root);

        _powerBar = new PowerBar { Visible = false };
        _powerBar.SettingChosen += power => Remembered = power;
        _powerBar.AnchorLeft = _powerBar.AnchorRight = 0.5f;
        _powerBar.AnchorTop = _powerBar.AnchorBottom = 1;
        _powerBar.OffsetLeft = -_powerBar.CustomMinimumSize.X / 2;
        _powerBar.OffsetTop = -16 - 62 - 10 - 52; // above the action bar
        root.AddChild(_powerBar);

        _castBar = new CastBar { Tracker = _cast };
        _castBar.AnchorLeft = _castBar.AnchorRight = 0.5f;
        _castBar.AnchorTop = _castBar.AnchorBottom = 1;
        _castBar.OffsetLeft = -_castBar.CustomMinimumSize.X / 2;
        root.AddChild(_castBar);
        PlaceCastBar();

        _spellbook = new SpellbookWindow(_data) { Visible = false, Position = new Vector2(1600 - 16 - 420 - 230, 150) };
        _spellbook.CastRequested += id => Cast(id);
        _spellbook.SavedBarsRequested += ToggleSavedBars;
        root.AddChild(_spellbook);

        // Over every other window: it is opened from the spellbook, which may be a page of one.
        var savedLayer = new CanvasLayer { Layer = 6, Name = "SavedBarsLayer" };
        AddChild(savedLayer);
        var savedRoot = new Control { Theme = Palette.CreateTheme(), MouseFilter = Control.MouseFilterEnum.Ignore };
        savedRoot.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        savedLayer.AddChild(savedRoot);
        _savedBars = new SpellBarsWindow(() => _client.Spellbook, LoadBars) { Visible = false, Position = new Vector2(580, 220) };
        savedRoot.AddChild(_savedBars);
        _spellbook.DeleteRequested += spell => Options.QuestionWindow.Ask(savedRoot, "Delete Spell",
            $"Delete {spell.Name} from your spellbook? To cast it again you would have to learn it again.",
            ("Delete", () => Send(() => _client.DeleteSpell(spell.Id))), ("Cancel", null));

        var bar = _hud.ActionBar;
        bar.AcceptsDrop = data => SpellFromDrag(data) is not null;
        bar.SlotDropped += (index, data) => { if (SpellFromDrag(data) is { } id) Bind(index, id); };
        bar.SlotPressed += slot => bar.SelectedIndex = bar.Offset + slot; // a click selects; keys cast
        bar.NameOf = index => index == CasterSpell.Index ? (_casterSpell is { } own ? SpellName(own.Spell) : "") : _client.Spellbook.Bar(bar.Page) is var spells && index < spells.Count ? SpellName(spells[index]) : "";
        bar.ViewChanged += RefreshSpells;
        bar.SlotCleared += Unbind;
        bar.SavedBarsRequested += ToggleSavedBars;
        bar.PageChanged += _ => { _castingIndex = -1; RefreshSpells(); };

        _client.SpellbookChanged += OnSpellbookChanged;
        _client.AttackCommenced += OnAttackCommenced;
        _client.AttackDone += OnAttackDone;
        _client.CombatModeSent += OnCombatModeSent;
        _client.UseDone += OnUseDone;
        _client.Chat += OnChat;
        RefreshSpells();
    }

    public override void _ExitTree()
    {
        _client.SpellbookChanged -= OnSpellbookChanged;
        _client.AttackCommenced -= OnAttackCommenced;
        _client.AttackDone -= OnAttackDone;
        _client.CombatModeSent -= OnCombatModeSent;
        _client.UseDone -= OnUseDone;
        _client.Chat -= OnChat;
    }

    // Network thread -> main thread.
    private void OnSpellbookChanged() => _mainThread.Enqueue(RefreshSpells);
    private void OnAttackCommenced() => _mainThread.Enqueue(() => { _powerBar.Attacking = true; _attackBusy = BusyTimeout; });
    private void OnAttackDone(uint error) => _mainThread.Enqueue(EndAttack);
    private void OnUseDone(uint error) => _mainThread.Enqueue(() => { _cast.OnUseDone(error); EndCast(); });

    /// <summary>Server notices that may settle the cast ("Your spell fizzled.", "You cast ..."); speech and channels never do.</summary>
    private void OnChat(ChatLine line)
    {
        if (line.Type is ChatMessageType.System or ChatMessageType.Magic or ChatMessageType.Combat or ChatMessageType.CombatSelf or ChatMessageType.CombatEnemy)
            _mainThread.Enqueue(() => _cast.OnNotice(line.Text));
    }

    // ------------------------------------------------------------------ stance

    /// <summary>
    /// Enters combat in the stance that suits what is wielded (Missile with a bow, Magic with a
    /// wand or orb, else Melee), or leaves it. Bound to ` by the world screen.
    /// </summary>
    public void ToggleCombat() => SetCombat(!InCombat);

    private bool _settingCombat;

    /// <summary>Someone else (LifeTank) changed the stance: show it as if the key had been pressed.</summary>
    private void OnCombatModeSent(CombatMode mode) => _mainThread.Enqueue(() =>
    {
        if (_settingCombat || (mode == Mode && InCombat == (mode != CombatMode.NonCombat))) return;
        Apply(mode != CombatMode.NonCombat, mode);
    });

    public void SetCombat(bool inCombat, CombatMode? mode = null)
    {
        var wanted = inCombat ? mode ?? ChooseStance() : CombatMode.NonCombat;
        _settingCombat = true;
        try { Send(() => _client.SetCombatMode(wanted)); }
        finally { _settingCombat = false; }
        Apply(inCombat, wanted);
    }

    private void Apply(bool inCombat, CombatMode mode)
    {
        InCombat = inCombat;
        Mode = mode;
        if (!inCombat) EndCharge(send: false);
        _hud.SetCombatMode(inCombat);
        ShowSpellBars();
        _powerBar.Visible = inCombat && Mode is CombatMode.Melee or CombatMode.Missile;
        _powerBar.Missile = Mode == CombatMode.Missile;
        if (_chargeKey is null && !_powerBar.Attacking) _powerBar.Power = Remembered;
        PlaceCastBar();
    }

    /// <summary>
    /// Stacks the power bar just above the action bar and the casting bar above that (or straight
    /// above the action bar when the power bar is hidden), following wherever the HUD put the bar.
    /// </summary>
    private void PlaceCastBar()
    {
        if (_castBar is null) return;
        const float gap = 8;
        float barTop = -16 - 62; // the HUD's usual spot, until the bar has been laid out
        var bar = _hud.ActionBar;
        if (bar.IsVisibleInTree() && bar.Size.Y > 0 && _castBar.GetParentControl() is { } root && root.Size.Y > 0)
            barTop = bar.GetGlobalRect().Position.Y - root.Size.Y;
        float powerTop = barTop - gap - _powerBar.CustomMinimumSize.Y;
        _powerBar.OffsetTop = powerTop;
        _powerBar.OffsetBottom = powerTop + _powerBar.CustomMinimumSize.Y;
        float height = _castBar.CustomMinimumSize.Y;
        float top = (_powerBar.Visible ? powerTop : barTop) - gap - height;
        _castBar.OffsetTop = top;
        _castBar.OffsetBottom = top + height;
    }

    /// <summary>
    /// The spell bar and casting bar only matter with a wand, staff or orb in hand: without one
    /// they stay hidden, even in combat. Rechecked as equipment changes.
    /// </summary>
    private void ShowSpellBars()
    {
        bool caster = HasCaster(out var item);
        if (_client.PlayerGuid is not null) ShowCasterSpell(item);
        _hud.ActionBar.Visible = InCombat && caster;
        _castBar.Visible = caster;
    }

    /// <summary>True when the player wields a caster (or, before login, always: previews have no equipment).</summary>
    private bool HasCaster(out WorldObject? item)
    {
        item = null;
        if (_client.PlayerGuid is not { } me) return true;
        try { return (item = CasterSpell.Wielded(_client.Objects.Values, me)) is not null; }
        catch (InvalidOperationException) { return _hud.ActionBar.Visible; } // the network thread changed the objects mid-copy
    }

    /// <summary>Puts the spell built into the wielded caster, if it has one, at the left end of the bar.</summary>
    private void ShowCasterSpell(WorldObject? item)
    {
        (uint, uint)? now = item is { Details.SpellId: not 0 } ? (item.Guid, item.Details.SpellId) : null;
        if (now == _casterSpell) return;
        _casterSpell = now;
        if (item is null || _casterSpell is not { } own) { _hud.ActionBar.ClearCasterSlot(); return; }
        var spell = _data?.Spell(own.Spell);
        string name = SpellName(own.Spell), note = $"Built into {item.Name}, cast with the item's own mana. Click to select";
        _hud.ActionBar.SetCasterSlot(_data?.Tile(own.Spell), name, $"{name}\n{note}",
            spell is null ? null : () => SpellTooltip.Build(spell, _data?.Icon(own.Spell), footer: note));
    }

    private CombatMode ChooseStance()
    {
        if (_client.PlayerGuid is not { } me) return CombatMode.Melee;
        try { return CombatStance.ForEquipment(_client.Objects.Values.ToList(), me); }
        catch (InvalidOperationException) { return CombatMode.Melee; } // the network thread changed the objects mid-copy
    }

    // ------------------------------------------------------------------ frame loop and input

    public override void _Process(double delta)
    {
        while (_mainThread.TryDequeue(out var action)) action();

        SendBarSteps(delta);
        if (_chargeKey is not null)
        {
            // A tap uses the remembered setting; held past that, the bar charges from empty as before.
            _heldFor += delta;
            if (_heldFor > TapTime)
            {
                _powerBar.Charging = true;
                _powerBar.Power = (float)((_heldFor - TapTime) / ChargeTime);
            }
        }
        if (_attackBusy > 0 && (_attackBusy -= delta) <= 0) EndAttack();

        bool wasAwaiting = _cast.Awaiting;
        _cast.Tick(delta);
        if (wasAwaiting && !_cast.Awaiting) EndCast(); // the server never answered
        // The busy swipe runs over the estimated cast; past the estimate a sliver stays until the answer.
        _hud.ActionBar.SetSwipe(_cast.Awaiting ? (float)Math.Max(0.06, 1 - _cast.Elapsed / Math.Max(0.1, _cast.Expected)) : 0);

        if ((_usabilityPoll -= delta) <= 0)
        {
            _usabilityPoll = 0.25;
            RefreshUsability();
            ShowSpellBars();
            PlaceCastBar(); // the HUD may have moved the action bar (resize, layout)
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_hud.IsTypingChat || e is not InputEventKey key) return;
        if (MovePowerBar(e)) { GetViewport().SetInputAsHandled(); return; }
        if (key.Echo) return;

        if (Keybinds.Matches(e, GameAction.OpenSpellbook))
        {
            ToggleSpellbook();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (SpellNavigation(e)) { GetViewport().SetInputAsHandled(); return; }
        if (Keybinds.Matches(e, GameAction.CastSelected))
        {
            if (_hud.ActionBar.SelectedIndex == -1) Say("Select a spell on the bar first (click it, or use Delete / Page Down).");
            else if (!InCombat) Say("Enter combat mode (`) to cast.");
            else CastIndex(_hud.ActionBar.SelectedIndex);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (!InCombat) return;

        // Without the spell bar (no caster in hand), the number keys belong to the quick bar.
        for (int slot = 0; slot < ActionBar.SlotCount && _hud.ActionBar.Visible; slot++)
        {
            if (!Keybinds.Matches(e, GameAction.ActionBar(slot + 1))) continue;
            // The keys are bound to bar places: 1 is always the bar's first spell, however far the
            // slots are scrolled. Spells 1-12 are the bar's first view, so a key whose spell is
            // scrolled away takes the bar back to the start.
            var ui = _hud.ActionBar;
            if (ui.SlotOf(slot) < 0) ui.Offset = 0;
            ui.FlashSlot(ui.SlotOf(slot));
            CastIndex(slot);
            GetViewport().SetInputAsHandled();
            return;
        }

        foreach (var (action, fallback, height) in HeightKeys)
        {
            bool bound = InputMap.HasAction(action);
            bool matches = bound ? e.IsAction(action) : (key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode) == fallback;
            if (!matches || !_powerBar.Visible) continue;
            if (key.Pressed && _chargeKey is null) BeginCharge(action, height);
            else if (!key.Pressed && _chargeKey == action) EndCharge(send: true);
            GetViewport().SetInputAsHandled();
            return;
        }
    }

    /// <summary>The key hint for an attack height, e.g. "Z".</summary>
    public static string AttackKeyLabel(AttackHeight height)
    {
        var (action, fallback, _) = HeightKeys.First(h => h.Height == height);
        return InputMap.HasAction(action) ? Keybinds.Label(action) : OS.GetKeycodeString(fallback);
    }

    /// <summary>The spellbook, for another window (the character sheet) to show in a tab.</summary>
    public SpellbookWindow Spellbook => _spellbook;

    /// <summary>When set, the spellbook key does this (open the character sheet's Spellbook tab) instead.</summary>
    public Action? SpellbookKey { get; set; }

    public void ToggleSpellbook()
    {
        if (SpellbookKey is { } open) { RefreshSpells(); open(); return; }
        _spellbook.Visible = !_spellbook.Visible;
        if (_spellbook.Visible) RefreshSpells();
    }

    // ------------------------------------------------------------------ saved spell bars

    public void ToggleSavedBars() => _savedBars.Toggle();

    /// <summary>For previews: saves the bars, then (given a change to make first) loads them back.</summary>
    internal void PreviewSavedBars(Action? change) => _savedBars.Preview(change);

    /// <summary>Closes the saved spell bars; false if they weren't open.</summary>
    public bool CloseSavedBars()
    {
        if (!_savedBars.Visible) return false;
        _savedBars.Visible = false;
        return true;
    }

    /// <summary>Starts putting a saved set on this character's bars; returns what to tell the player.</summary>
    private string LoadBars(SpellBarSet set)
    {
        var plan = SpellBarPlan.For(set, _client.Spellbook, _data?.Table?.Spells);
        _barSteps.Clear();
        foreach (var step in plan.Steps) _barSteps.Enqueue(step);
        var text = new System.Text.StringBuilder($"Loaded \"{set.Name}\".");
        if (plan.Swapped.Count > 0) text.Append($" {plan.Swapped.Count} not known here: used the best level you know.");
        if (plan.Missing.Count > 0)
        {
            text.Append($" {plan.Missing.Count} left off, not learned (listed in chat).");
            Say($"Left off the spell bars, not learned: {string.Join(", ", plan.Missing.Select(id => _data?.Spell(id)?.Name ?? $"Spell {id}"))}.");
        }
        return text.ToString();
    }

    /// <summary>Sends a load's changes a few at a time: eight full bars are hundreds of messages.</summary>
    private void SendBarSteps(double delta)
    {
        if (_barSteps.Count == 0 || (_barStepWait -= delta) > 0) return;
        _barStepWait = 0.1;
        var some = new List<SpellBarStep>();
        while (some.Count < 10 && _barSteps.TryDequeue(out var step)) some.Add(step);
        if (!Send(() => _client.ChangeSpellBars(some))) _barSteps.Clear();
    }

    // ------------------------------------------------------------------ melee and missile

    private void BeginCharge(string key, AttackHeight height)
    {
        _chargeKey = key;
        _heldFor = 0;
        _powerBar.Height = height;
    }

    /// <summary>
    /// In melee or missile stance Delete / Page Down (the spell keys in magic) move the power bar
    /// left and right, repeating while held; with Ctrl they go to the ends. True if handled.
    /// </summary>
    private bool MovePowerBar(InputEvent e)
    {
        if (!InCombat || !_powerBar.Visible || _chargeKey is not null || e is not InputEventKey { Pressed: true }) return false;
        float? to = Keybinds.Matches(e, GameAction.FirstSpell) ? 0f
            : Keybinds.Matches(e, GameAction.LastSpell) ? 1f
            : Keybinds.Matches(e, GameAction.PreviousSpell, allowEcho: true) ? Remembered - PowerStep
            : Keybinds.Matches(e, GameAction.NextSpell, allowEcho: true) ? Remembered + PowerStep
            : null;
        if (to is not { } value) return false;
        Remembered = Math.Clamp(value, 0f, 1f);
        if (!_powerBar.Attacking) _powerBar.Power = Remembered;
        return true;
    }

    private const float PowerStep = 0.05f;

    /// <summary>The bar's remembered setting for the current stance: missile accuracy or melee power.</summary>
    private float Remembered
    {
        get => Mode == CombatMode.Missile ? GameSettings.Current.MissileAccuracy : GameSettings.Current.MeleePower;
        set
        {
            if (Mode == CombatMode.Missile) GameSettings.Current.MissileAccuracy = value;
            else GameSettings.Current.MeleePower = value;
            GameSettings.Current.Save();
        }
    }

    private void EndCharge(bool send)
    {
        if (_chargeKey is null) return;
        _chargeKey = null;
        bool charged = _powerBar.Charging;
        _powerBar.Charging = false;
        if (charged) Remembered = _powerBar.Power; // where it was let go is the new setting
        else _powerBar.Power = Remembered;
        if (send) Attack(_powerBar.Height, _powerBar.Power);
    }

    /// <summary>
    /// The "Auto Target" character option: picks (and selects) the closest enemy, or null when the
    /// option is off or none is in sight. Asked when attacking with nothing to attack selected.
    /// </summary>
    public Func<uint?>? AutoTarget { get; set; }

    /// <summary>Whether what is selected can be attacked: a creature or player, still there.</summary>
    private bool CanAttack() =>
        _currentTarget() is { } target && target != _client.PlayerGuid && _client.Objects.TryGetValue(target, out var o)
        && o.IsCreature && o.IsInWorld && (o.DescriptionFlags & AcClient.Core.World.Interaction.ObjectDescriptionFlags.Attackable) != 0;

    /// <summary>Attacks the current target at a height with power (or accuracy) 0..1.</summary>
    public void Attack(AttackHeight height, float power)
    {
        if ((CanAttack() ? _currentTarget() : AutoTarget?.Invoke() ?? _currentTarget()) is not { } target)
        {
            Say("You must select a target to attack.");
            return;
        }
        bool missile = Mode == CombatMode.Missile;
        if (Send(() => _client.Attack(target, height, power, missile)))
        {
            _powerBar.Attacking = true;
            _attackBusy = BusyTimeout;
        }
    }

    private void EndAttack()
    {
        _attackBusy = 0;
        _powerBar.Attacking = false;
        if (_chargeKey is null) _powerBar.Power = Remembered;
    }

    // ------------------------------------------------------------------ magic

    /// <summary>Keys that move the selection through the spells on the bar, and through the bars. True if handled.</summary>
    private bool SpellNavigation(InputEvent e)
    {
        var ui = _hud.ActionBar;
        // Exact chords first: Ctrl+Insert must not also count as plain Insert.
        if (Keybinds.Matches(e, GameAction.FirstSpellBar)) { ui.Page = 0; return true; }
        if (Keybinds.Matches(e, GameAction.LastSpellBar)) { ui.Page = ActionBar.PageCount - 1; return true; }
        int count = _client.Spellbook.Bar(ui.Page).Count;
        if (Keybinds.Matches(e, GameAction.FirstSpell) || Keybinds.Matches(e, GameAction.LastSpell))
        {
            ui.SelectedIndex = count == 0 ? -1 : Keybinds.Matches(e, GameAction.FirstSpell) ? 0 : count - 1;
            return true;
        }
        if (Keybinds.Matches(e, GameAction.PreviousSpellBar)) { ui.Page--; return true; }
        if (Keybinds.Matches(e, GameAction.NextSpellBar)) { ui.Page++; return true; }
        int step = Keybinds.Matches(e, GameAction.NextSpell) ? 1 : Keybinds.Matches(e, GameAction.PreviousSpell) ? -1 : 0;
        if (step == 0) return false;
        // Step through every spell on this bar (the slots scroll along). Past the last spell it comes
        // round to the first, and back from the first to the last; it never leaves the bar, since
        // changing bar is its own key (Insert / Page Up).
        // The wielded caster's own spell comes before the first.
        ui.StepSelection(step);
        return true;
    }

    /// <summary>Casts the spell at bar position <paramref name="index"/> (not a slot: the bar may be scrolled).</summary>
    private void CastIndex(int index)
    {
        if (index == CasterSpell.Index)
        {
            if (CastCasterSpell()) { _castingIndex = index; _hud.ActionBar.SetActive(index); }
            return;
        }
        var bar = _client.Spellbook.Bar(_hud.ActionBar.Page);
        if (index < 0 || index >= bar.Count) return;
        if (Cast(bar[index])) { _castingIndex = index; _hud.ActionBar.SetActive(_hud.ActionBar.SlotOf(index)); }
    }

    /// <summary>
    /// Casts a learned spell: Self spells at yourself, untargeted ones (recalls) at nothing, others
    /// on the current target (or on yourself for beneficial spells when nothing is selected).
    /// False if nothing was sent.
    /// </summary>
    public bool Cast(uint spellId)
    {
        if (IsCasting)
        {
            Say("You are already casting a spell.");
            return false;
        }
        var spell = _data?.Spell(spellId);
        uint? target = null;
        if (spell is { IsSelf: true })
            target = _client.PlayerGuid;
        else if (spell is null || !spell.IsUntargeted)
        {
            target = _currentTarget() ?? (spell is { IsBeneficial: true } ? _client.PlayerGuid : null);
            if (target is null)
            {
                Say($"Select a target for {spell?.Name ?? "that spell"} first.");
                return false;
            }
        }
        if (!Send(() => _client.Cast(spellId, target))) return false;
        BeginCast(spellId);
        return true;
    }

    /// <summary>Casts the wielded caster's own spell, by using the item on the target. False if nothing was sent.</summary>
    private bool CastCasterSpell()
    {
        if (_casterSpell is not { } own || _client.PlayerGuid is not { } me) return false;
        if (IsCasting)
        {
            Say("You are already casting a spell.");
            return false;
        }
        if (CasterSpell.Target(_data?.Spell(own.Spell), me, _currentTarget()) is not { } target)
        {
            Say($"Select a target for {SpellName(own.Spell)} first.");
            return false;
        }
        if (!Send(() => _client.UseWithTarget(own.Item, target))) return false;
        BeginCast(own.Spell);
        return true;
    }

    /// <summary>Starts the casting bar and the slots' swipe for a cast just sent.</summary>
    internal void BeginCast(uint spellId)
    {
        var spell = _data?.Spell(spellId);
        _cast.Begin(spellId, spell?.Name ?? $"Spell {spellId}", CastTracker.EstimateSeconds(spell));
        _castBar.SetSpell(_data?.Tile(spellId, 30), spell is null ? Palette.Gold : SpellData.SchoolColour(spell.School));
    }

    private void EndCast()
    {
        _castingIndex = -1;
        _hud.ActionBar.SetSwipe(0);
        _hud.ActionBar.SetActive(-1);
    }

    // ------------------------------------------------------------------ spell bar and book

    private void Bind(int slot, uint spellId)
    {
        var ui = _hud.ActionBar;
        int position = Math.Min(ui.Offset + slot, _client.Spellbook.Bar(ui.Page).Count); // a drop past the end appends
        Send(() => _client.AddSpellFavorite(spellId, position, ui.Page), refresh: true);
    }

    private void Unbind(int slot)
    {
        var bar = _client.Spellbook.Bar(_hud.ActionBar.Page);
        int index = _hud.ActionBar.Offset + slot;
        if (index < bar.Count) Send(() => _client.RemoveSpellFavorite(bar[index], _hud.ActionBar.Page), refresh: true);
    }

    private string SpellName(uint id) => _data?.Spell(id)?.Name ?? $"Spell {id}";

    private void RefreshSpells()
    {
        var bar = _client.Spellbook.Bar(_hud.ActionBar.Page);
        var ui = _hud.ActionBar;
        ui.Total = bar.Count;
        for (int i = 0; i < ActionBar.SlotCount; i++)
        {
            int index = ui.Offset + i;
            int key = index; // the number keys go by bar position, not by slot
            if (index >= bar.Count)
            {
                _slotSpells[i] = null;
                ui.SetSlot(i, null, "", "");
                ui.SetSlotTooltip(i, null);
                ui.SetSlotState(i, SlotState.Ready);
                continue;
            }
            uint id = bar[index];
            _slotSpells[i] = id;
            var spell = _data?.Spell(id);
            string name = SpellName(id);
            string tip = spell is null ? name : $"{name}\n{SpellData.SchoolName(spell.School)}, level {SpellText.Roman(spell.Level)}, {spell.BaseMana} mana";
            ui.SetSlot(i, _data?.Tile(id), name, tip);
            ui.SetSlotTooltip(i, spell is null ? null : () => SpellTooltip.Build(spell, _data?.Icon(id), ActionBar.KeyHintOf(key), Usability(id),
                "Click to select · right-click to take off the bar"));
        }
        ui.SetActive(ui.SlotOf(_castingIndex));
        RefreshUsability();
        _spellbook.SetSpells(_client.Spellbook.Known);
    }

    /// <summary>Whether a spell on the bar can be cast now: known, and mana at least its base cost.</summary>
    private SpellUsability Usability(uint spellId)
    {
        var mana = _client.Sheet.Mana;
        uint cost = _data?.Spell(spellId)?.BaseMana ?? 0;
        // Before the first vitals arrive (max 0) nothing is known about mana: don't tint.
        return SpellUse.Check(_client.Spellbook.Knows(spellId), mana.Max == 0 ? 0 : cost, mana.Current);
    }

    /// <summary>Re-tints the slots for mana and known spells (polled: mana changes all the time).</summary>
    private void RefreshUsability()
    {
        var ui = _hud.ActionBar;
        for (int i = 0; i < ActionBar.SlotCount; i++)
            ui.SetSlotState(i, _slotSpells[i] is not { } id ? SlotState.Ready : Usability(id) switch
            {
                SpellUsability.LowMana => SlotState.Short,
                SpellUsability.NotKnown => SlotState.Unusable,
                _ => SlotState.Ready,
            });
    }

    private static uint? SpellFromDrag(Variant data) =>
        data.VariantType == Variant.Type.Dictionary && data.AsGodotDictionary() is { } d && d.TryGetValue(SpellbookWindow.DragKey, out var id)
            ? id.AsUInt32()
            : null;

    // ------------------------------------------------------------------ helpers

    /// <summary>Runs a client call; when not connected (previews, after a drop) it says so in chat instead of throwing.</summary>
    private bool Send(Action send, bool refresh = false)
    {
        bool sent;
        try { send(); sent = true; }
        catch (InvalidOperationException) { sent = false; }
        if (refresh) RefreshSpells();
        return sent;
    }

    private void Say(string text) => _hud.OnChat(new ChatLine(ChatMessageType.System, "", text));

    private DatCollection? FindMainDats()
    {
        for (var node = GetParent(); node is not null; node = node.GetParent())
            if (node is Main main) return main.Dats;
        return null;
    }

}
