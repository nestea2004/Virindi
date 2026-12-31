using AcClient.Core.Dat.CharGen;
using AcClient.Core.Messages;
using Godot;
using Virindi.Ui.Character;
using Virindi.World;

namespace Virindi.Ui;

/// <summary>
/// Character select in the classic MMO arrangement, dressed in ACUI art: the realm's crest across
/// the top, the roster down the right (each card with the heritage's icon, level and heritage, and
/// where and when the character was last played), the selected character on a pedestal in their
/// home town with their name and turn arrows beneath, and a large Enter World at the bottom. The
/// edges of the scene are shaded so the frames read over it. Double-click a card, or press
/// Enter, to play; Up and Down pick a card. The button at the foot of the roster deletes the
/// selected character, or restores one that is still waiting to be deleted. Options (or its key)
/// opens the game's Settings window.
/// </summary>
public partial class CharacterSelectScreen : Node
{
    private static readonly Color Deleting = new(1f, 0.45f, 0.40f);

    private readonly Main _main;
    private CharacterList? _previewList;
    private readonly ServerName? _previewServer;
    private readonly List<Button> _cards = new();
    private readonly Dictionary<uint, (string Name, Texture2D? Icon)> _heritages = new();
    private int _selected = -1;
    private Button _enter = null!, _delete = null!;
    private CanvasLayer _layer = null!;
    private DeleteCharacterWindow? _asking;
    private readonly Virindi.Ui.Options.EscapeMenu _options = new(null) { OptionsOnly = true };
    private bool _busy;
    private Label _status = null!, _name = null!, _subtitle = null!, _whereabouts = null!;
    private TownBackdrop _backdrop = null!;
    private readonly List<Label> _cardNames = new();
    private readonly List<Control> _cardAccents = new();
    private ScrollContainer _scroll = null!;
    private Control _root = null!;
    private ColorRect _veil = null!;
    private Tween? _opening;
    private const int MaxEmptySlots = 1;
    private static readonly Color NameSelected = Palette.TitleGold;
    private static readonly Color NameIdle = Palette.TitleGold.Lerp(Palette.TextDim, 0.45f);

    public CharacterSelectScreen(Main main) => _main = main;

    /// <summary>For the offline preview: a made-up roster and realm instead of a connection's.</summary>
    public CharacterSelectScreen(Main main, CharacterList preview, ServerName server) : this(main)
    {
        _previewList = preview;
        _previewServer = server;
    }

    private CharacterList List => _previewList ?? _main.Client!.Characters!;
    private IReadOnlyList<CharacterEntry> Characters => List.Characters;
    private ServerName? Server => _previewServer ?? _main.Client?.Server;
    private string Account => _previewList?.Account ?? _main.Client!.Characters?.Account ?? _main.Client!.Account;

    public override void _Ready()
    {
        LoadHeritages();
        _backdrop = new TownBackdrop(_main, pedestal: true);
        AddChild(_backdrop);
        BuildUi();
        if (Characters.Count > 0) Select(0); // the server lists the last character played first

        // Open gently: the scene comes up out of black and the interface fades in over it.
        _root.Modulate = Colors.White with { A = 0 };
        _opening = CreateTween().SetParallel();
        _opening.TweenProperty(_veil, "color:a", 0f, 0.6f).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
        _opening.TweenProperty(_root, "modulate:a", 1f, 0.5f).SetDelay(0.1f).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        // (Dragging on the scene turns the character: see TownBackdrop.)
        if (_asking is null && !_busy && !_options.IsOpen && Keybinds.Matches(e, GameAction.OpenOptions))
        {
            OpenOptions();
            GetViewport().SetInputAsHandled();
        }
        else if (_asking is null && !_busy && !_options.IsOpen && e is InputEventKey { Pressed: true, Echo: false } k)
        {
            if (k.Keycode is Key.Enter or Key.KpEnter) EnterWorld();
            else if (k.Keycode == Key.Up && _selected > 0) Select(_selected - 1);
            else if (k.Keycode == Key.Down && _selected < Characters.Count - 1) Select(_selected + 1);
        }
    }

    /// <summary>Heritage names and icons from the character generation table (names alone if it can't be read).</summary>
    private void LoadHeritages()
    {
        try
        {
            if (_main.Dats is { } dats && CharGenData.Load(dats.Portal) is { } data)
            {
                var icons = CharacterData.For(dats);
                foreach (var h in data.Heritages) _heritages[h.Id] = (h.Name, icons.Icon(h.Icon));
            }
        }
        catch (Exception ex) { GD.PushWarning($"Heritage table unreadable: {ex.Message}"); }
    }

    private string HeritageName(int id) =>
        _heritages.TryGetValue((uint)id, out var h) ? h.Name : id switch
        {
            1 => "Aluvian", 2 => "Gharu'ndim", 3 => "Sho", 4 => "Viamontian", 5 => "Umbraen", 6 => "Gear Knight",
            7 => "Tumerok", 8 => "Lugian", 9 => "Empyrean", 10 => "Penumbraen", 11 => "Undead", _ => "",
        };

    // ------------------------------------------------------------------ interface

    /// <summary>The Settings window, optionally on one page.</summary>
    public void OpenOptions(Virindi.Ui.Options.OptionsWindow.Page? page = null)
    {
        if (!_busy) _options.OpenOptions(page);
    }

    private void BuildUi()
    {
        BuildFrames();
        var optionsLayer = new CanvasLayer { Layer = 5 }; // over the frames, which are built again when the roster changes
        AddChild(optionsLayer);
        optionsLayer.AddChild(_options);

        // A black veil over everything, for fading in on open and out on Enter World.
        var veilLayer = new CanvasLayer { Layer = 10 };
        AddChild(veilLayer);
        _veil = new ColorRect { Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Ignore };
        _veil.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        veilLayer.AddChild(_veil);
    }

    /// <summary>Everything but the veil; built again when the roster changes.</summary>
    private void BuildFrames()
    {
        var layer = _layer = new CanvasLayer();
        AddChild(layer);
        var root = new Control { Theme = Palette.CreateTheme(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(root);
        _root = root;

        // Shade the top and bottom of the scene, cinema-style, so the frames stand out.
        root.AddChild(Shade(top: true, 170));
        root.AddChild(Shade(top: false, 260));

        root.AddChild(RealmCrest());
        root.AddChild(Roster());
        BuildCentre(root);

        // Log out, bottom left.
        var logout = AcuiArt.LowButton(new Button { Text = "Log Out", CustomMinimumSize = new Vector2(130, 36), TooltipText = "Back to the login screen" }, 16);
        logout.Icon = AcuiArt.Get("status_sym_logoff_gold");
        logout.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        logout.GrowVertical = Control.GrowDirection.Begin;
        logout.OffsetLeft = logout.OffsetRight = 24;
        logout.OffsetTop = logout.OffsetBottom = -24;
        logout.Pressed += async () => { if (_previewList is not null) return; await _main.DisconnectAsync(); _main.ShowLogin(); };
        root.AddChild(logout);

        var options = AcuiArt.LowButton(new Button { Text = "Options", CustomMinimumSize = new Vector2(130, 46), TooltipText = $"Video, sound, interface and keys ({Keybinds.Label(GameAction.OpenOptions)})", FocusMode = Control.FocusModeEnum.None }, 16);
        options.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        options.GrowVertical = Control.GrowDirection.Begin;
        options.OffsetLeft = options.OffsetRight = 24 + 130 + 10;
        options.OffsetTop = options.OffsetBottom = -24;
        options.Pressed += () => OpenOptions();
        root.AddChild(options);

        var account = Screen.Caption($"Account: {Account}");
        account.AddThemeColorOverride("font_color", Palette.TextDim);
        account.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        account.GrowVertical = Control.GrowDirection.Begin;
        account.OffsetLeft = account.OffsetRight = 28;
        account.OffsetTop = account.OffsetBottom = -70;
        root.AddChild(account);
    }

    /// <summary>A full-width band, black at the screen edge fading to clear.</summary>
    private static Control Shade(bool top, float height)
    {
        var fade = new GradientTexture2D
        {
            Width = 1, Height = (int)height,
            FillFrom = top ? Vector2.Zero : Vector2.Down,
            FillTo = top ? Vector2.Down : Vector2.Zero,
            Gradient = new Gradient
            {
                Offsets = [0f, 0.5f, 1f],
                Colors = [new Color(0, 0, 0, 0.86f), new Color(0, 0, 0, 0.28f), new Color(0, 0, 0, 0)]
            }
        };
        var band = new TextureRect { Texture = fade, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = Control.MouseFilterEnum.Ignore };
        band.SetAnchorsAndOffsetsPreset(top ? Control.LayoutPreset.TopWide : Control.LayoutPreset.BottomWide);
        if (top) band.OffsetBottom = height;
        else band.OffsetTop = -height;
        return band;
    }

    /// <summary>The realm's name in gold between gem rules, with how many are online.</summary>
    private Control RealmCrest()
    {
        var crest = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(460, 0) };
        crest.AddThemeConstantOverride("separation", 2);
        crest.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop);
        crest.GrowHorizontal = Control.GrowDirection.Both;
        crest.OffsetTop = crest.OffsetBottom = 22;

        crest.OffsetLeft = crest.OffsetRight = -192;
        var banner = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        banner.AddThemeConstantOverride("separation", 16);
        banner.AddChild(AcuiArt.HeadingLine());
        var realm = Centred(new Label { Text = Server?.Name ?? "Dereth" });
        realm.AddThemeFontOverride("font", Palette.SerifBold);
        realm.AddThemeFontSizeOverride("font_size", 34);
        realm.AddThemeColorOverride("font_color", Palette.TitleGold);
        realm.AddThemeConstantOverride("outline_size", 8);
        realm.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        banner.AddChild(realm);
        banner.AddChild(AcuiArt.HeadingLine());
        crest.AddChild(banner);
        crest.AddChild(AcuiArt.Rule());
        if (Server is { } s)
        {
            var population = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
            population.AddChild(new TextureRect { Texture = AcuiArt.Get("dot_green"), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore });
            var online = Centred(Screen.Caption($"{s.Online} {(s.Online == 1 ? "adventurer" : "adventurers")} online"));
            online.AddThemeColorOverride("font_color", Palette.Text);
            online.AddThemeConstantOverride("outline_size", 4);
            online.AddThemeColorOverride("font_outline_color", Colors.Black);
            population.AddChild(online);
            crest.AddChild(population);
        }
        return crest;
    }

    private Control Roster()
    {
        var roster = new PanelContainer { CustomMinimumSize = new Vector2(360, 0) };
        roster.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.RightWide);
        roster.OffsetLeft = -384; roster.OffsetRight = -24; roster.OffsetTop = 24; roster.OffsetBottom = -24;
        roster.AddThemeStyleboxOverride("panel", AcuiArt.Window(side: 14, bottom: 14));

        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 8);
        roster.AddChild(stack);
        var title = Palette.TitleRow("Characters", out var titleLabel, 19);
        title.MouseFilter = Control.MouseFilterEnum.Ignore;
        var count = new Label { Text = $"{Characters.Count} / {List.SlotCount}", SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, TooltipText = "Character slots used" };
        count.AddThemeColorOverride("font_color", Palette.TextDim);
        count.AddThemeFontSizeOverride("font_size", 14);
        title.AddChild(count);
        stack.AddChild(title);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _scroll = scroll;
        AcuiArt.ChainScrollBar(scroll.GetVScrollBar());
        stack.AddChild(scroll);
        var cards = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        cards.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(cards);
        for (int i = 0; i < Characters.Count; i++)
        {
            var card = CharacterCard(Characters[i], i);
            cards.AddChild(card);
            _cards.Add(card);
        }
        if (Characters.Count == 0)
        {
            var none = Screen.Caption("No characters yet.\nCreate one below to begin your journey in Dereth.");
            none.HorizontalAlignment = HorizontalAlignment.Center;
            none.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            cards.AddChild(none);
        }
        // A few open slots after the roster, each a door to character creation.
        int open = (int)Math.Min(Math.Max(0L, List.SlotCount - Characters.Count), MaxEmptySlots);
        for (int i = 0; i < open; i++) cards.AddChild(EmptySlotCard());

        stack.AddChild(AcuiArt.Rule());
        bool full = Characters.Count >= List.SlotCount;
        var create = new Button { Text = "Create New Character", CustomMinimumSize = new Vector2(0, 44), Disabled = full };
        create.AddThemeFontOverride("font", Palette.SerifBold);
        create.AddThemeFontSizeOverride("font_size", 17);
        create.TooltipText = full ? "Every character slot is in use." : "Make a new character.";
        create.Pressed += () => { if (_previewList is null) _main.ShowCharGen(); };
        stack.AddChild(create);
        _delete = AcuiArt.LowButton(new Button { Text = "Delete Character", CustomMinimumSize = new Vector2(0, 34), Disabled = Characters.Count == 0, FocusMode = Control.FocusModeEnum.None }, 15);
        _delete.Pressed += DeleteOrRestore;
        stack.AddChild(_delete);
        return roster;
    }

    /// <summary>The selected character's name, heritage and whereabouts under the pedestal, then Enter World.</summary>
    private void BuildCentre(Control root)
    {
        var plate = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(500, 0) };
        var plateStyle = AcuiArt.Window(titleHeight: 0, side: 22, bottom: 14);
        plateStyle.ContentMarginTop = 12;
        plate.AddThemeStyleboxOverride("panel", plateStyle);
        plate.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterBottom);
        plate.GrowHorizontal = Control.GrowDirection.Both;
        plate.GrowVertical = Control.GrowDirection.Begin;
        // Centred on the space left of the roster.
        plate.OffsetLeft = plate.OffsetRight = -192;
        plate.OffsetTop = plate.OffsetBottom = -24;
        root.AddChild(plate);
        var centre = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        centre.AddThemeConstantOverride("separation", 4);
        plate.AddChild(centre);

        // Name between turn arrows.
        var nameRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        nameRow.AddThemeConstantOverride("separation", 18);
        nameRow.AddChild(TurnButton(-120));
        _name = new Label { HorizontalAlignment = HorizontalAlignment.Center, CustomMinimumSize = new Vector2(316, 0), ClipText = true };
        _name.AddThemeFontOverride("font", Palette.SerifBold);
        _name.AddThemeFontSizeOverride("font_size", 36);
        _name.AddThemeColorOverride("font_color", Palette.TitleGold);
        _name.AddThemeConstantOverride("outline_size", 8);
        _name.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.9f));
        nameRow.AddChild(_name);
        nameRow.AddChild(TurnButton(120));
        centre.AddChild(nameRow);

        _subtitle = OutlinedCaption(17, Palette.Text);
        _subtitle.Visible = false;
        centre.AddChild(_subtitle);
        _whereabouts = OutlinedCaption(14, Palette.TextDim);
        _whereabouts.Visible = false;
        centre.AddChild(_whereabouts);
        centre.AddChild(AcuiArt.Rule());

        _enter = new Button { Text = "Enter World", CustomMinimumSize = new Vector2(310, 52), Disabled = Characters.Count == 0, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter, FocusMode = Control.FocusModeEnum.None };
        _enter.AddThemeFontOverride("font", Palette.SerifBold);
        _enter.AddThemeFontSizeOverride("font_size", 25);
        _enter.AddThemeColorOverride("font_color", Palette.TitleGold);
        _enter.AddThemeColorOverride("font_hover_color", Palette.Ink);
        _enter.AddThemeColorOverride("font_disabled_color", Palette.InkDisabled);
        _enter.AddThemeConstantOverride("outline_size", 4);
        _enter.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.8f));
        _enter.Pressed += EnterWorld;
        centre.AddChild(_enter);

        _status = OutlinedCaption(14, Palette.Text);
        if (Characters.Count == 0) _status.Text = "This account has no characters yet. Create one to begin.";
        _status.Visible = _status.Text != "";
        centre.AddChild(_status);

        // Quiet reminders of the keys, under everything.
        if (Characters.Count > 0)
        {
            var hint = OutlinedCaption(12, Palette.TextDim);
            hint.Text = "Enter to play     ·     ↑ ↓ to select     ·     Drag to turn";
            centre.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4), MouseFilter = Control.MouseFilterEnum.Ignore });
            centre.AddChild(hint);
        }
    }

    /// <summary>Hold to turn the character (drag on the scene works too).</summary>
    private AcuiButton TurnButton(float speed)
    {
        var button = new AcuiButton(speed < 0 ? "page_arrow_left" : "page_arrow_right", 40)
        {
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, TooltipText = "Hold to turn"
        };
        button.ButtonDown += () => _backdrop.TurnSpeed = speed;
        button.ButtonUp += () => _backdrop.TurnSpeed = 0;
        return button;
    }

    private Button CharacterCard(CharacterEntry character, int index)
    {
        var card = new Button { ToggleMode = true, CustomMinimumSize = new Vector2(0, 70), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FocusMode = Control.FocusModeEnum.None };
        // ACUI's list rows: ready, hover, and the selected row's bronze glow.
        card.AddThemeStyleboxOverride("normal", AcuiArt.Row("ready", 10, 6));
        card.AddThemeStyleboxOverride("hover", AcuiArt.Row("hover", 10, 6));
        card.AddThemeStyleboxOverride("pressed", AcuiArt.Row("selected", 10, 6));
        card.AddThemeStyleboxOverride("hover_pressed", AcuiArt.Row("selected", 10, 6));
        card.Pressed += () => Select(index);
        card.GuiInput += e => { if (e is InputEventMouseButton { DoubleClick: true }) EnterWorld(); };

        var look = _main.Looks.Get(Account, character.Name);
        var details = _main.Looks.Details(Account, character.Name);
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 10);
        row.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        row.OffsetLeft = 10; row.OffsetRight = -32; row.OffsetTop = 6; row.OffsetBottom = -6;
        card.AddChild(row);
        AddHoverLift(card, row);

        var accent = new TextureRect
        {
            Texture = AcuiArt.Get("rule_gem"), MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, Visible = false
        };
        accent.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterRight);
        accent.GrowHorizontal = Control.GrowDirection.Begin;
        accent.GrowVertical = Control.GrowDirection.Both;
        accent.OffsetRight = accent.OffsetLeft = -10;
        card.AddChild(accent);
        _cardAccents.Add(accent);

        // Heritage icon in a small dark frame.
        var frame = new PanelContainer { CustomMinimumSize = new Vector2(52, 52), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        frame.AddThemeStyleboxOverride("panel", AcuiArt.Nine("slot_filled_ready", 4));
        var icon = look is not null && _heritages.TryGetValue((uint)look.Heritage, out var h) ? h.Icon : null;
        if (icon is not null)
            frame.AddChild(new TextureRect { Texture = icon, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore });
        else
        {
            // Not seen yet: the name's first letter stands in for the heritage icon.
            var initial = Centred(new Label { Text = character.Name.TrimStart('+')[..1].ToUpperInvariant(), MouseFilter = Control.MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center });
            initial.AddThemeFontOverride("font", Palette.SerifBold);
            initial.AddThemeFontSizeOverride("font_size", 26);
            initial.AddThemeColorOverride("font_color", Palette.TextDim);
            frame.AddChild(initial);
        }
        row.AddChild(frame);

        var text = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        text.AddThemeConstantOverride("separation", 0);
        row.AddChild(text);
        var name = new Label { Text = character.Name.TrimStart('+'), ClipText = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        name.AddThemeFontOverride("font", Palette.SerifBold);
        name.AddThemeFontSizeOverride("font_size", 19);
        name.AddThemeColorOverride("font_color", NameIdle);
        name.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.8f));
        name.AddThemeConstantOverride("shadow_offset_y", 1);
        text.AddChild(name);
        _cardNames.Add(name);
        text.AddChild(CardLine(Describe(look, details) is { Length: > 0 } d ? d : "Details available after login", Palette.Text));
        if (character.PendingDeletion)
            text.AddChild(CardLine("Waiting to be deleted", Deleting)); // (servers don't say for how long)
        else if (Whereabouts(details) is { Length: > 0 } w)
            text.AddChild(CardLine(w, Palette.TextDim));
        return card;
    }

    /// <summary>A muted placeholder for an unused slot; clicking it opens character creation.</summary>
    private Button EmptySlotCard()
    {
        var card = new Button { CustomMinimumSize = new Vector2(0, 58), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FocusMode = Control.FocusModeEnum.None, TooltipText = "Make a new character." };
        card.AddThemeStyleboxOverride("normal", AcuiArt.Row("ready", 10, 6));
        card.AddThemeStyleboxOverride("hover", AcuiArt.Row("hover", 10, 6));
        card.AddThemeStyleboxOverride("pressed", AcuiArt.Row("hover", 10, 6));
        card.SelfModulate = Colors.White with { A = 0.55f };
        card.Pressed += () => { if (_previewList is null) _main.ShowCharGen(); };

        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Modulate = Colors.White with { A = 0.75f } };
        row.AddThemeConstantOverride("separation", 10);
        row.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        row.OffsetLeft = 10; row.OffsetRight = -32; row.OffsetTop = 6; row.OffsetBottom = -6;
        card.AddChild(row);
        AddHoverLift(card, row, restAlpha: 0.75f);

        // An empty frame, the same width as the icons above, with a plus in it.
        var frame = new PanelContainer { CustomMinimumSize = new Vector2(52, 42), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        frame.AddThemeStyleboxOverride("panel", AcuiArt.Nine("slot_empty_ready", 4));
        var plus = Centred(new Label { Text = "+", VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore });
        plus.AddThemeFontOverride("font", Palette.SerifBold);
        plus.AddThemeFontSizeOverride("font_size", 24);
        plus.AddThemeColorOverride("font_color", Palette.TextDim);
        frame.AddChild(plus);
        row.AddChild(frame);

        var text = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        text.AddThemeConstantOverride("separation", 0);
        row.AddChild(text);
        var label = new Label { Text = "Empty slot", MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontOverride("font", Palette.Serif);
        label.AddThemeFontSizeOverride("font_size", 17);
        label.AddThemeColorOverride("font_color", Palette.TextDim);
        text.AddChild(label);
        text.AddChild(CardLine("Create a new character", Palette.TextDim));
        return card;
    }

    /// <summary>On hover, the card brightens and its contents ease a few pixels to the right.</summary>
    private void AddHoverLift(Button card, Control content, float restAlpha = 1f)
    {
        float left = content.OffsetLeft, right = content.OffsetRight;
        Tween? tween = null;
        void Go(bool over)
        {
            tween?.Kill();
            tween = card.CreateTween().SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            tween.TweenProperty(card, "modulate", over ? new Color(1.12f, 1.10f, 1.05f) : Colors.White, 0.15f);
            tween.TweenProperty(content, "offset_left", left + (over ? 4 : 0), 0.15f);
            tween.TweenProperty(content, "offset_right", right + (over ? 4 : 0), 0.15f);
            tween.TweenProperty(content, "modulate:a", over ? Mathf.Min(1f, restAlpha + 0.3f) : restAlpha, 0.15f);
        }
        card.MouseEntered += () => Go(true);
        card.MouseExited += () => Go(false);
    }

    private static Label CardLine(string text, Color colour)
    {
        var label = new Label { Text = text, ClipText = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", 13);
        label.AddThemeColorOverride("font_color", colour);
        return label;
    }

    /// <summary>"Level 275 Aluvian", whatever of it is known.</summary>
    private string Describe(CharacterLook? look, CharacterDetails? details)
    {
        string heritage = look is not null ? HeritageName(look.Heritage) : "";
        string level = details is { Level: > 0 } ? $"Level {details.Level}" : "";
        return string.Join(' ', new[] { level, heritage }.Where(p => p != ""));
    }

    /// <summary>"Arwic  ·  2 days ago".</summary>
    private static string Whereabouts(CharacterDetails? details)
    {
        if (details is null) return "";
        var parts = new List<string>();
        if (details.Place is { } place) parts.Add(place);
        if (details.LastPlayed is { } at) parts.Add(Ago(DateTimeOffset.UtcNow - at));
        return string.Join("  ·  ", parts);
    }

    internal static string Ago(TimeSpan t) =>
        t.TotalMinutes < 2 ? "just now"
        : t.TotalHours < 1 ? $"{(int)t.TotalMinutes} minutes ago"
        : t.TotalDays < 1 ? ((int)t.TotalHours == 1 ? "an hour ago" : $"{(int)t.TotalHours} hours ago")
        : (int)t.TotalDays == 1 ? "yesterday" : $"{(int)t.TotalDays} days ago";

    private static Label OutlinedCaption(int size, Color colour)
    {
        var label = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeConstantOverride("outline_size", 5);
        label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        return label;
    }

    private static Label Centred(Label label)
    {
        label.HorizontalAlignment = HorizontalAlignment.Center;
        return label;
    }

    private void Select(int index)
    {
        _selected = index;
        for (int i = 0; i < _cards.Count; i++)
        {
            bool on = i == index;
            _cards[i].ButtonPressed = on;
            _cardAccents[i].Visible = on;
            _cardNames[i].AddThemeColorOverride("font_color", on ? NameSelected : NameIdle);
        }
        var character = Characters[index];
        var look = _main.Looks.Get(Account, character.Name);
        var details = _main.Looks.Details(Account, character.Name);
        _name.Text = character.Name.TrimStart('+');
        _scroll.EnsureControlVisible(_cards[index]);
        _subtitle.Text = Describe(look, details);
        _subtitle.Visible = _subtitle.Text != "";
        _whereabouts.Text = details?.Place is { } place ? $"Last seen in {place}" : "";
        _whereabouts.Visible = _whereabouts.Text != "";
        _backdrop.ShowCharacter(look);

        bool waiting = character.PendingDeletion;
        _delete.Text = waiting ? "Restore Character" : "Delete Character";
        _delete.TooltipText = waiting ? $"Keep {_name.Text} after all." : $"Delete {_name.Text}. You are asked first.";
        _enter.Disabled = waiting;
        Say(waiting ? $"{_name.Text} is waiting to be deleted. Restore it to play." : "");
    }

    private void Say(string status)
    {
        _status.Text = status;
        _status.Visible = status != "";
    }

    // ------------------------------------------------------------------ deleting and restoring

    private void DeleteOrRestore()
    {
        if (_selected < 0 || _busy || _asking is not null) return;
        var character = Characters[_selected];
        if (character.PendingDeletion) { Change(character, restore: true); return; }
        string about = Describe(_main.Looks.Get(Account, character.Name), _main.Looks.Details(Account, character.Name));
        _asking = new DeleteCharacterWindow(character.Name.TrimStart('+'), about);
        _asking.Answered += yes =>
        {
            _asking?.QueueFree();
            _asking = null;
            if (yes) Change(character, restore: false);
        };
        _root.AddChild(_asking);
    }

    /// <summary>Asks the server to delete or restore a character, then shows the roster as it now is.</summary>
    private async void Change(CharacterEntry character, bool restore)
    {
        string name = character.Name.TrimStart('+');
        _busy = true;
        foreach (var button in _root.FindChildren("*", nameof(Button), true, false).Cast<Button>()) button.Disabled = true;
        Say(restore ? $"Restoring {name}..." : $"Deleting {name}...");
        CharacterChange answer;
        try
        {
            answer = _previewList is not null ? Pretend(character, restore)
                : restore ? await _main.Client!.RestoreCharacterAsync(character.Id)
                : await _main.Client!.DeleteCharacterAsync(character.Id);
        }
        catch (Exception ex) { answer = new($"That didn't work: {ex.Message}"); }
        // The connection may have dropped meanwhile, and the login screen taken over.
        if (!IsInstanceValid(this) || !IsInsideTree() || IsQueuedForDeletion()) return;
        _busy = false;
        Rebuild(character.Id);
        if (!answer.Ok) Say(answer.Problem);
        else if (restore) Say($"{name} is restored.");
    }

    /// <summary>The frames again for a changed roster, over the same scene, with a character selected.</summary>
    private void Rebuild(uint select)
    {
        _opening?.Kill();
        _veil.Color = Colors.Black with { A = 0 };
        double scrolled = _scroll.ScrollVertical;
        _layer.QueueFree();
        _cards.Clear();
        _cardNames.Clear();
        _cardAccents.Clear();
        _selected = -1;
        BuildFrames();
        if (Characters.Count == 0) { _backdrop.ShowCharacter(null); return; }
        int index = Characters.ToList().FindIndex(c => c.Id == select);
        Select(Math.Max(0, index));
        // The new cards have no size until they are laid out.
        Callable.From(() => { _scroll.ScrollVertical = (int)scrolled; if (_selected >= 0) _scroll.EnsureControlVisible(_cards[_selected]); }).CallDeferred();
    }

    /// <summary>What a server would answer, for the offline preview.</summary>
    private CharacterChange Pretend(CharacterEntry character, bool restore)
    {
        _previewList = _previewList! with
        {
            Characters = Characters.Select(c => c.Id == character.Id ? c with { DeletionSeconds = restore ? 0u : 1u } : c).ToArray()
        };
        return CharacterChange.Done;
    }

    /// <summary>For the preview's pictures: "ask" opens the question, "delete" also answers it, "restore" then takes it back.</summary>
    public void Demonstrate(string step)
    {
        DeleteOrRestore();
        if (step == "ask") return;
        _asking!.Confirm();
        if (step == "restore") DeleteOrRestore();
    }

    private async void EnterWorld()
    {
        if (_selected < 0 || _enter.Disabled || _previewList is not null) return;
        var character = Characters[_selected];
        _enter.Disabled = true;
        _status.Text = $"Entering the world as {character.Name.TrimStart('+')}...";
        _status.Visible = true;
        try
        {
            // Fade to black first, blocking clicks while it plays.
            _opening?.Kill();
            _root.Modulate = Colors.White;
            _veil.MouseFilter = Control.MouseFilterEnum.Stop;
            var fade = CreateTween();
            fade.TweenProperty(_veil, "color:a", 1f, 0.3f).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.In);
            await ToSignal(fade, Tween.SignalName.Finished);

            // Show the world first so it is listening when the first objects arrive.
            var client = _main.Client!;
            if (!await _main.ShowWorldAsync()) return;
            await client.EnterWorldAsync(character.Id);
        }
        catch (Exception ex)
        {
            _main.ShowLogin($"Could not enter the world: {ex.Message}");
        }
    }
}
