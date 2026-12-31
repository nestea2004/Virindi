using AcClient.Core.World.Social;
using AcClient.Core.World.Character;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Character;

/// <summary>
/// The character sheet: a header with name, level, heritage, the level's XP bar, unassigned XP
/// and skill credits; attributes and vitals with raise buttons (+1 / +10, showing the XP cost);
/// and skills grouped Specialized / Trained / Untrained with icons, levels, raise and train
/// buttons. Drag it by its title. Main thread only; the sheet may change on the network thread
/// and is redrawn on the next frame.
/// </summary>
public partial class CharacterWindow : PanelContainer
{
    private const int IconSize = 24;

    private readonly CharacterStats _stats;
    private readonly CharacterData? _data;
    private readonly CharacterCommands _commands;
    private volatile bool _dirty = true;

    private Label _name = null!, _subtitle = null!, _unassigned = null!, _credits = null!, _totalXp = null!, _nextLevel = null!, _luminance = null!;
    private XpMeter _xpBar = null!;
    private readonly Dictionary<AttributeId, StatRow> _attributeRows = new();
    private readonly Dictionary<VitalId, StatRow> _vitalRows = new();
    private readonly Dictionary<uint, SkillRow> _skillRows = new();
    private readonly Dictionary<SkillTraining, (Heading Header, VBoxContainer List)> _groups = new();

    private bool _dragging;
    private ScrollContainer _skillScroll = null!;

    /// <summary>Scrolls the skill list (previews and tests).</summary>
    public void ScrollSkills(int pixels) => _skillScroll.ScrollVertical = pixels;

    public CharacterWindow(CharacterStats stats, CharacterData? data, CharacterCommands commands)
    {
        _stats = stats;
        _data = data;
        _commands = commands;
        WindowPlaces.Keep(this);
        Theme = CreateTheme();
        CustomMinimumSize = new Vector2(960, 640);
        MouseFilter = MouseFilterEnum.Stop;
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        Build();
        AddChild(new AcppFrameOverlay(_frame));
    }

    private CharacterRules? Rules => _data?.Rules;

    /// <summary>AC++'s window ground (stone, grain, cloud and the body's fade) under a title bar; its frame is drawn over the content.</summary>
    private readonly AcppFrame _frame = new() { TitleBar = true, BodyTop = 44 };

    public override void _Draw() => _frame.Draw(this, new Rect2(Vector2.Zero, Size));

    public override void _EnterTree() => _stats.CharacterChanged += MarkDirty;
    public override void _ExitTree() => _stats.CharacterChanged -= MarkDirty;

    private void MarkDirty() => _dirty = true;

    /// <summary>The spells on the player, and the sheet the vitals come from: buffed values with them, base values without.</summary>
    public Func<(AcClient.Core.World.Combat.EnchantmentRegistry Spells, AcClient.Core.World.CharacterSheet Sheet)>? Buffs { get; set; }

    /// <summary>A buff began or ended: the buffed values change. Any thread.</summary>
    public void SpellsChanged() => _dirty = true;

    private uint AttributeNow(AttributeId id) =>
        Buffs?.Invoke() is { } b ? AcClient.Core.World.Combat.BuffedSkills.Attribute(_stats, id, b.Spells) : _stats.AttributeCurrent(id);

    private uint SkillNow(uint id, SkillInfo? info) =>
        Buffs?.Invoke() is { } b ? AcClient.Core.World.Combat.BuffedSkills.Skill(_stats, id, info, b.Spells) : _stats.SkillBuffed(id, info);

    /// <summary>The sheet's tabs, down its right edge.</summary>
    public enum Page { Character, Skills, Untrained, Spellbook, Vassals, Society, Info }

    /// <summary>The burden carried and the capacity at 100%, for the Info tab; null until known.</summary>
    public Func<(int Carried, int Capacity)?>? Burden { get; set; }

    /// <summary>How many commendation ribbons are carried, for the Society tab.</summary>
    public Func<int>? Ribbons { get; set; }

    private readonly SocietyView _society = new();
    private double _societyAge;
    private VBoxContainer _info = null!;
    private string _infoShown = "";

    private readonly Dictionary<Page, (Control Content, Button Tab)> _pages = new();
    private PanelContainer _equipmentHost = null!, _spellbookHost = null!, _vassalsHost = null!;
    private Action? _refreshEquipment;
    private Label _skillsCredits = null!, _untrainedCredits = null!;

    /// <summary>The tab shown.</summary>
    public Page Current { get; private set; } = Page.Character;

    public void Toggle() => Open(Page.Character);

    /// <summary>The sheet was opened (it was hidden); the world asks the server for fresh allegiance data.</summary>
    public event Action? Opened;

    /// <summary>Opens on <paramref name="page"/>; closes if that tab is already showing (the key pressed again).</summary>
    public void Open(Page page)
    {
        if (Visible && Current == page) { Visible = false; return; }
        bool wasHidden = !Visible;
        ShowPage(page);
        Visible = true;
        if (wasHidden) Opened?.Invoke();
        _dirty = true;
        MoveToFront();
    }

    public void ShowPage(Page page)
    {
        Current = page;
        foreach (var (p, (content, tab)) in _pages)
        {
            content.Visible = p == page;
            tab.SetPressedNoSignal(p == page);
        }
        if (page == Page.Character) _refreshEquipment?.Invoke();
        if (page is Page.Info or Page.Society) _dirty = true;
    }

    /// <summary>The character's overall ratings as last appraised; null before that.</summary>
    public Func<IReadOnlyList<(string Label, int Value)>?>? Ratings { get; set; }
    /// <summary>Asks the server to appraise the character, for <see cref="Ratings"/>.</summary>
    public Action? AskRatings { get; set; }
    private ulong _ratingsAsked;

    /// <summary>The character's own appraisal arrived. Any thread.</summary>
    public void InfoArrived() => _dirty = true;

    /// <summary>Something the Info tab shows (the burden) changed: refresh it if it is showing.</summary>
    public void InfoChanged()
    {
        if (Visible && Current == Page.Info) _dirty = true;
    }

    /// <summary>Rebuilds the Info tab when its text changed (called with the stats locked).</summary>
    private void RefreshInfo()
    {
        var paragraphs = AcClient.Core.World.Character.CharacterInfo.Paragraphs(_stats, burden: Burden?.Invoke(), ratings: Ratings?.Invoke());
        // Gear and buffs change the ratings: ask again now and then while the tab is being read.
        ulong now = Time.GetTicksMsec();
        if (Visible && Current == Page.Info && (_ratingsAsked == 0 || now - _ratingsAsked > 5000))
        {
            _ratingsAsked = now;
            AskRatings?.Invoke();
        }
        string text = string.Join("\n\n", paragraphs.Select(p => string.Join("\n", p)));
        if (text == _infoShown) return;
        _infoShown = text;
        foreach (var child in _info.GetChildren()) child.QueueFree();
        if (paragraphs.Count == 0) paragraphs = [["Your character's details show here once you are in the world."]];
        foreach (var paragraph in paragraphs)
        {
            bool heading = paragraph.Count == 1 && paragraph[0].EndsWith(':');
            var label = new Label
            {
                Text = string.Join("\n", paragraph),
                HorizontalAlignment = HorizontalAlignment.Center,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(200, 0),
            };
            label.AddThemeFontOverride("font", heading ? Acpp.Bold : Acpp.Regular);
            label.AddThemeFontSizeOverride("font_size", 15);
            label.AddThemeColorOverride("font_color", heading ? Acpp.Gold : Acpp.Ink);
            label.AddThemeColorOverride("font_shadow_color", Colors.Black);
            label.AddThemeConstantOverride("shadow_offset_y", 1);
            _info.AddChild(label);
        }
    }

    /// <summary>Puts the equipment slots and character model on the Character tab.</summary>
    public void AttachEquipment(Control view, Action refresh)
    {
        view.GetParent()?.RemoveChild(view);
        foreach (var child in _equipmentHost.GetChildren()) child.QueueFree();
        _equipmentHost.AddChild(view);
        _refreshEquipment = refresh;
        if (Visible && Current == Page.Character) refresh();
    }

    /// <summary>Puts the vassal list in its tab.</summary>
    public void AttachVassals(Control view)
    {
        view.GetParent()?.RemoveChild(view);
        foreach (var child in _vassalsHost.GetChildren()) child.QueueFree();
        _vassalsHost.AddChild(view);
    }

    /// <summary>Puts the spellbook in its tab.</summary>
    public void AttachSpellbook(Control book)
    {
        book.GetParent()?.RemoveChild(book);
        foreach (var child in _spellbookHost.GetChildren()) child.QueueFree();
        book.Visible = true;
        _spellbookHost.AddChild(book);
    }

    private OptionButton _titles = null!;
    private Func<TitleList>? _titleList;
    private Func<uint, string>? _titleName;
    private Action<uint>? _setTitle;
    private TitleList? _shownTitles;
    private readonly List<uint> _titleIds = new();

    /// <summary>Fills the title picker from the player's collected titles and shows the chosen one.</summary>
    public void AttachTitles(Func<TitleList> titles, Func<uint, string> name, Action<uint> set)
    {
        _titleList = titles;
        _titleName = name;
        _setTitle = set;
        _shownTitles = null;
    }

    private void RefreshTitles()
    {
        if (_titleList?.Invoke() is not { } list || ReferenceEquals(list, _shownTitles)) return;
        _shownTitles = list;
        _titles.Clear();
        _titleIds.Clear();
        var named = list.Owned.Distinct().Select(id => (Id: id, Name: _titleName?.Invoke(id) ?? $"Title {id}"))
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (named.Count == 0)
        {
            _titles.AddItem("No titles");
            _titles.Disabled = true;
            return;
        }
        _titles.Disabled = false;
        foreach (var (id, name) in named)
        {
            _titles.AddItem(name);
            _titleIds.Add(id);
        }
        int shown = _titleIds.IndexOf(list.Display);
        _titles.Select(shown);
        _titles.TooltipText = $"{named.Count} title{(named.Count == 1 ? "" : "s")} collected: pick the one shown with your name.";
    }

    private void OnTitlePicked(long index)
    {
        if (index < 0 || index >= _titleIds.Count) return;
        uint id = _titleIds[(int)index];
        if (_shownTitles?.Display != id) _setTitle?.Invoke(id);
    }

    public override void _Process(double delta)
    {
        if (Visible) RefreshTitles();
        // Ribbons come and go with the pack: look again twice a second while the tab is read.
        if (Visible && Current == Page.Society && (_societyAge += delta) > 0.5) { _societyAge = 0; _dirty = true; }
        if (!_dirty || !Visible) return;
        _dirty = false;
        lock (_stats.SyncRoot) Refresh();
    }

    // ------------------------------------------------------------------ layout

    private void Build()
    {
        // The content sits inside the frame; the frame overlay itself covers the whole window.
        var inside = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        inside.AddThemeConstantOverride("margin_left", 14);
        inside.AddThemeConstantOverride("margin_right", 14);
        inside.AddThemeConstantOverride("margin_top", 6);
        inside.AddThemeConstantOverride("margin_bottom", 14);
        AddChild(inside);
        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 6);
        inside.AddChild(root);

        // Title bar: the name centred, close on the right; drag by it.
        var title = new HBoxContainer { MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.Move, CustomMinimumSize = new Vector2(0, AcuiWindowBox.TitleBarHeight - 2) };
        title.GuiInput += OnTitleInput;
        // The title picker, then the name: "[Champion of Dereth ▾]  +Aerin".
        var centre = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
        centre.AddThemeConstantOverride("separation", 10);
        _titles = new OptionButton { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(200, 28), SizeFlagsVertical = SizeFlags.ShrinkCenter, TooltipText = "Your titles: pick the one shown with your name.", FitToLongestItem = false, ClipText = true };
        _titles.AddThemeFontSizeOverride("font_size", 15);
        _titles.AddThemeFontOverride("font", Acpp.Regular);
        _titles.AddThemeColorOverride("font_color", Acpp.Gold);
        _titles.AddItem("No titles");
        _titles.Disabled = true;
        _titles.ItemSelected += OnTitlePicked;
        centre.AddChild(_titles);
        _name = new Label { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Pass };
        Palette.StyleTitle(_name, 18);
        centre.AddChild(_name);
        title.AddChild(centre);
        var close = AcuiArt.CloseButton("Close (C)");
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.Pressed += () => Visible = false;
        title.AddChild(close);
        root.AddChild(title);

        _subtitle = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _subtitle.AddThemeColorOverride("font_color", Acpp.Gold);
        _subtitle.AddThemeFontSizeOverride("font_size", 15);
        _subtitle.AddThemeFontOverride("font", Acpp.Regular);
        _subtitle.AddThemeColorOverride("font_shadow_color", Colors.Black);
        _subtitle.AddThemeConstantOverride("shadow_offset_y", 1);
        root.AddChild(_subtitle);

        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 0);
        root.AddChild(body);
        var pages = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddChild(pages);
        var tabs = new VBoxContainer { CustomMinimumSize = new Vector2(96, 0) };
        tabs.AddThemeConstantOverride("separation", 4);
        body.AddChild(tabs);

        // Character: equipment and model on the left, stats on the right.
        var character = new HBoxContainer();
        character.AddThemeConstantOverride("separation", 10);
        _equipmentHost = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        _equipmentHost.AddThemeStyleboxOverride("panel", AcuiArt.Inset(8));
        var noEquipment = new Label { Text = "Equipment shows here in game.", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, CustomMinimumSize = new Vector2(380, 0) };
        noEquipment.AddThemeColorOverride("font_color", Acpp.Muted);
        _equipmentHost.AddChild(noEquipment);
        character.AddChild(_equipmentHost);
        character.AddChild(Framed(BuildStats()));
        AddPage(pages, tabs, Page.Character, "Character", character);

        // Skills: specialized and trained. Untrained on their own tab.
        var trained = SkillPage(out _skillsCredits, SkillTraining.Specialized, SkillTraining.Trained);
        AddPage(pages, tabs, Page.Skills, "Skills", trained);
        var untrained = SkillPage(out _untrainedCredits, SkillTraining.Untrained);
        AddPage(pages, tabs, Page.Untrained, "Untrained", untrained);

        _spellbookHost = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        _spellbookHost.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        var noBook = new Label { Text = "Your spellbook shows here in game.", HorizontalAlignment = HorizontalAlignment.Center };
        noBook.AddThemeColorOverride("font_color", Acpp.Muted);
        _spellbookHost.AddChild(noBook);
        AddPage(pages, tabs, Page.Spellbook, "Spellbook", _spellbookHost);

        _vassalsHost = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        _vassalsHost.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        var noVassals = new Label { Text = "Your vassals show here in game.", HorizontalAlignment = HorizontalAlignment.Center };
        noVassals.AddThemeColorOverride("font_color", Acpp.Muted);
        _vassalsHost.AddChild(noVassals);
        AddPage(pages, tabs, Page.Vassals, "Vassals", _vassalsHost);

        var societyScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var societyMargin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var side in new[] { "left", "right", "top", "bottom" }) societyMargin.AddThemeConstantOverride($"margin_{side}", 14);
        societyMargin.AddChild(_society);
        societyScroll.AddChild(societyMargin);
        AddPage(pages, tabs, Page.Society, "Society", Framed(societyScroll));

        // Info: the retail Character Information panel (birth, time played, deaths, endurance benefits, augmentations...).
        var infoScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _info.AddThemeConstantOverride("separation", 12);
        var infoMargin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var side in new[] { "left", "right", "top", "bottom" }) infoMargin.AddThemeConstantOverride($"margin_{side}", 14);
        infoMargin.AddChild(_info);
        infoScroll.AddChild(infoMargin);
        AddPage(pages, tabs, Page.Info, "Info", Framed(infoScroll));

        ShowPage(Page.Character);
    }

    private void AddPage(Control pages, VBoxContainer tabs, Page page, string name, Control content)
    {
        content.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        content.SizeFlagsVertical = SizeFlags.ExpandFill;
        pages.AddChild(content);
        var tab = new Button { Text = name, ToggleMode = true, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(92, 52), Alignment = HorizontalAlignment.Center };
        AcuiArt.StyleSideTab(tab, 15);
        tab.AddThemeFontOverride("font", Acpp.Bold);
        tab.Pressed += () => ShowPage(page);
        var keys = page switch { Page.Character => "C", Page.Spellbook => "B", _ => "" };
        tab.TooltipText = keys == "" ? name : $"{name} ({keys})";
        tabs.AddChild(tab);
        _pages[page] = (content, tab);
    }

    /// <summary>The right side of the Character tab: experience, then attributes and vitals with raise buttons.</summary>
    private Control BuildStats()
    {
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, CustomMinimumSize = new Vector2(380, 0), SizeFlagsVertical = SizeFlags.ExpandFill };
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 3);
        scroll.AddChild(list);

        list.AddChild(Band("Experience"));
        _xpBar = new XpMeter();
        list.AddChild(_xpBar);
        _totalXp = new Label { MouseFilter = MouseFilterEnum.Pass };
        _totalXp.AddThemeColorOverride("font_color", Acpp.Muted);
        _totalXp.AddThemeFontSizeOverride("font_size", 14);
        list.AddChild(_totalXp);
        _nextLevel = new Label { MouseFilter = MouseFilterEnum.Pass };
        _luminance = new Label { MouseFilter = MouseFilterEnum.Pass, TooltipText = "Luminance you have, and the most you can hold." };
        _unassigned = new Label { MouseFilter = MouseFilterEnum.Pass, TooltipText = "Experience earned but not yet spent on attributes, vitals or skills." };
        _credits = new Label { MouseFilter = MouseFilterEnum.Pass, TooltipText = "Skill credits train new skills. You earn more as you level." };
        foreach (var l in new[] { _nextLevel, _unassigned, _luminance, _credits }) { l.AddThemeFontSizeOverride("font_size", 15); list.AddChild(l); }

        list.AddChild(Band("Attributes"));
        foreach (var id in Enum.GetValues<AttributeId>())
        {
            var row = new StatRow(id.ToString(), AttributeHelp(id));
            row.RaiseOne.Pressed += () => RaiseAttribute(id, 1);
            row.RaiseTen.Pressed += () => RaiseAttribute(id, 10);
            _attributeRows[id] = row;
            list.AddChild(row);
        }
        list.AddChild(Band("Vitals"));
        foreach (var id in Enum.GetValues<VitalId>())
        {
            var row = new StatRow(id.ToString(), VitalHelp(id), VitalColour(id));
            row.RaiseOne.Pressed += () => RaiseVital(id, 1);
            row.RaiseTen.Pressed += () => RaiseVital(id, 10);
            _vitalRows[id] = row;
            list.AddChild(row);
        }
        var legend = new Label { Text = "Buttons show the experience a raise costs. Hover a row for details.", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        legend.AddThemeColorOverride("font_color", Acpp.Muted);
        legend.AddThemeFontSizeOverride("font_size", 13);
        list.AddChild(legend);
        return scroll;
    }

    /// <summary>A skills tab: credits on top, then a scrolling list per training level.</summary>
    private Control SkillPage(out Label credits, params SkillTraining[] trainings)
    {
        var page = new VBoxContainer();
        page.AddThemeConstantOverride("separation", 6);
        credits = new Label { MouseFilter = MouseFilterEnum.Pass, TooltipText = "Skill credits train new skills. You earn more as you level." };
        credits.AddThemeColorOverride("font_color", Acpp.Muted);
        credits.AddThemeFontSizeOverride("font_size", 15);
        page.AddChild(credits);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var skills = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        skills.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(skills);
        if (trainings.Contains(SkillTraining.Trained)) _skillScroll = scroll;
        page.AddChild(Framed(scroll));
        foreach (var training in trainings)
        {
            string help = training switch
            {
                SkillTraining.Specialized => "Specialized skills advance furthest and get the largest bonus.",
                SkillTraining.Trained => "Trained skills can be raised with experience.",
                _ => "Untrained skills: spend skill credits to train them. Some cannot be used until trained.",
            };
            var header = Band(training.ToString(), help);
            var list = new VBoxContainer();
            list.AddThemeConstantOverride("separation", 2);
            skills.AddChild(header);
            skills.AddChild(list);
            skills.AddChild(new Control { CustomMinimumSize = new Vector2(0, 6) });
            _groups[training] = (header, list);
        }
        return page;
    }

    /// <summary>A section heading as AC++ draws one: the diamond, the title in gold and the heading line.</summary>
    private static Heading Band(string text, string tooltip = "") => new(text) { TooltipText = tooltip };

    private sealed partial class Heading : Control
    {
        private string _text;

        public Heading(string text)
        {
            _text = text;
            CustomMinimumSize = new Vector2(0, 28);
            MouseFilter = MouseFilterEnum.Pass;
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
        }

        public string Text { get => _text; set { _text = value; QueueRedraw(); } }

        public override void _Draw() => Acpp.DrawHeading(this, new Vector2(0, 5), _text, Size.X);
    }

    /// <summary>The experience meter (meter_xp), its text centred over it.</summary>
    private sealed partial class XpMeter : Control
    {
        private readonly AcppMeter _meter = new("meter_xp") { MouseFilter = MouseFilterEnum.Ignore };
        private readonly Label _label = Acpp.Text("", 13, Acpp.Ink, true, align: HorizontalAlignment.Center, shadow: 1);

        public XpMeter()
        {
            CustomMinimumSize = new Vector2(0, 24);
            MouseFilter = MouseFilterEnum.Pass;
            _meter.SetAnchorsPreset(LayoutPreset.FullRect);
            _label.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(_meter);
            AddChild(_label);
        }

        public void SetValue(float share, string text)
        {
            _meter.Share = share;
            _label.Text = text;
        }
    }

    private static PanelContainer Framed(Control content, bool expand = true)
    {
        var frame = new PanelContainer { SizeFlagsVertical = expand ? SizeFlags.ExpandFill : SizeFlags.Fill };
        frame.AddThemeStyleboxOverride("panel", AcuiArt.ListBox(8));
        frame.AddChild(content);
        if (content is ScrollContainer) frame.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return frame;
    }

    private static Label SectionHeader(string text, string tooltip)
    {
        var label = new Label { Text = text.ToUpperInvariant(), TooltipText = tooltip, MouseFilter = MouseFilterEnum.Pass };
        label.AddThemeColorOverride("font_color", Palette.PanelEdgeBright);
        label.AddThemeFontSizeOverride("font_size", 13);
        return label;
    }

    // ------------------------------------------------------------------ refresh

    private void Refresh()
    {
        if (Current == Page.Info) RefreshInfo();
        if (Current == Page.Society) _society.Show(AcClient.Core.World.Character.Society.From(_stats.Int), Ribbons?.Invoke() ?? 0);
        var s = _stats;
        _name.Text = s.Name == "" ? "Character" : s.Name;
        string heritage = CharacterStats.HeritageName(s.Heritage);
        string gender = s.Gender switch { 1 => "Male", 2 => "Female", _ => "" };
        _subtitle.Text = string.Join(" ", new[] { s.Level > 0 ? $"Level {s.Level}" : "", $"{gender} {heritage}".Trim() }.Where(t => t != ""));
        if (s.Int(CharacterStats.PropPlayerKillerStatus) is { } pk) _subtitle.Text += "  ·  " + (AcClient.Core.World.Appraisal.CreatureSheet.PkStatus(pk) ?? "Non-Player Killer");
        _totalXp.Text = $"Total XP {s.TotalXp:N0}";
        _totalXp.TooltipText = s.Deaths > 0 ? $"Deaths: {s.Deaths:N0}" : "";

        var (into, span) = Rules?.LevelProgress(s) ?? (0, 0);
        long past = Rules?.XpPastTable(s) ?? 0;
        if (span > 0)
        {
            _xpBar.SetValue(into / (float)span, $"{into:N0} / {span:N0} to level {s.Level + 1}");
            _xpBar.TooltipText = $"{span - into:N0} experience to level {s.Level + 1}.";
            _nextLevel.Text = $"XP to next level  {span - into:N0}";
        }
        else if (past > 0)
        {
            // Past 275 on a server whose level costs aren't known.
            _xpBar.SetValue(1, $"{past:N0} XP past level {Rules!.Xp.MaxLevel}");
            _xpBar.TooltipText = "This server's level costs aren't known.";
            _nextLevel.Text = $"XP past level {Rules.Xp.MaxLevel}  {past:N0}";
        }
        else
        {
            _xpBar.SetValue(Rules is null ? 0 : 1, Rules is null ? "" : s.Level > 0 ? "Maximum level" : "");
            _xpBar.TooltipText = "";
        }
        _nextLevel.Visible = span > 0 || past > 0;
        long mostLuminance = s.Int64(CharacterStats.PropMaximumLuminance) ?? 0;
        _luminance.Visible = mostLuminance > 0;
        _luminance.Text = $"Luminance  {s.Int64(CharacterStats.PropAvailableLuminance) ?? 0:N0} / {mostLuminance:N0}";
        _unassigned.Text = $"Unassigned XP  {s.UnassignedXp:N0}";
        _credits.Text = s.TotalSkillCredits > 0 ? $"Skill credits  {s.SkillCredits} / {s.TotalSkillCredits}" : $"Skill credits  {s.SkillCredits}";
        _skillsCredits.Text = _untrainedCredits.Text = $"{_credits.Text}      Unassigned XP  {s.UnassignedXp:N0}";

        foreach (var (id, row) in _attributeRows)
        {
            var a = s.Attribute(id);
            uint current = AttributeNow(id);
            row.SetValue(current == a.Base ? $"{a.Base}" : $"{current} / {a.Base}", current > a.Base ? BuffColour : current < a.Base ? DebuffColour : Acpp.Ink);
            row.Tooltip = $"{id}: {a.Base} base ({a.Start} innate + {a.Ranks} raised)" +
                (current != a.Base ? $", {current} with enchantments" : "") +
                $"\n{a.XpSpent:N0} XP spent.\n{AttributeHelp(id)}";
            SetRaise(row, Rules?.AttributeCost(a, 1), Rules?.AttributeCost(a, 10), a.Ranks, Rules?.AttributeMaxRank ?? 0);
        }
        var buffedVitals = Buffs?.Invoke() is { } spells ? AcClient.Core.World.Combat.BuffedVitals.Of(spells.Sheet, spells.Spells) : null;
        foreach (var (id, row) in _vitalRows)
        {
            var v = s.Vital(id);
            uint max = buffedVitals?[((int)id - 1) / 2].Max ?? s.VitalMax(id);
            row.SetValue($"{v.Current} / {max}", Acpp.Ink);
            row.Tooltip = $"{id}: {v.Current} of {max} ({VitalHelp(id)} + {v.Start} innate + {v.Ranks} raised)\n{v.XpSpent:N0} XP spent.";
            SetRaise(row, Rules?.VitalCost(v, 1), Rules?.VitalCost(v, 10), v.Ranks, Rules?.VitalMaxRank ?? 0);
        }
        RefreshSkills();
    }

    private void SetRaise(StatRow row, uint? one, uint? ten, uint ranks, int maxRank)
    {
        long available = _stats.UnassignedXp;
        Configure(row.RaiseOne, "+1", one, available, ranks, maxRank, 1);
        Configure(row.RaiseTen, "+10", ten, available, ranks, maxRank, 10);
    }

    private static void Configure(Button button, string label, uint? cost, long available, uint ranks, int maxRank, int step)
    {
        if (cost is not { } c)
        {
            button.Text = maxRank > 0 ? "max" : label;
            button.Disabled = true;
            button.TooltipText = maxRank > 0 ? $"Rank {ranks} is the most this can be raised." : "Experience table not loaded.";
            return;
        }
        int gained = Math.Min(step, maxRank - (int)ranks);
        button.Text = $"{label}  {Short(c)}";
        button.Disabled = c > available;
        button.TooltipText = $"Raise {gained} rank{(gained == 1 ? "" : "s")} ({ranks} → {ranks + gained}) for {c:N0} XP." +
            (c > available ? $"\nYou need {c - available:N0} more unassigned experience." : "");
    }

    private void RefreshSkills()
    {
        var s = _stats;
        var visible = s.Skills.Values
            .Where(k => k.Training is SkillTraining.Specialized or SkillTraining.Trained or SkillTraining.Untrained)
            .Select(k => (Skill: k, Info: Rules?.Skill(k.Id)))
            .Where(k => Rules is null || k.Info is not null)
            .OrderBy(k => k.Info?.Name ?? $"Skill {k.Skill.Id}")
            .ToList();

        foreach (var (_, list) in _groups.Values)
            foreach (var child in list.GetChildren()) list.RemoveChild(child);

        var seen = new HashSet<uint>();
        foreach (var (skill, info) in visible)
        {
            seen.Add(skill.Id);
            if (!_skillRows.TryGetValue(skill.Id, out var row))
            {
                uint id = skill.Id;
                row = new SkillRow(info?.Name ?? $"Skill {id}", _data?.SkillIcon(id));
                row.RaiseOne.Pressed += () => RaiseSkill(id, 1);
                row.RaiseTen.Pressed += () => RaiseSkill(id, 10);
                row.Train.Pressed += () => TrainSkill(id);
                _skillRows[id] = row;
            }
            _groups[skill.Training].List.AddChild(row);
            UpdateSkillRow(row, skill, info);
        }
        foreach (uint gone in _skillRows.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _skillRows[gone].QueueFree();
            _skillRows.Remove(gone);
        }
        foreach (var (training, (header, list)) in _groups)
        {
            int count = list.GetChildCount();
            header.Text = $"{training}  ({count})";
            header.Visible = list.Visible = count > 0;
        }
    }

    private void UpdateSkillRow(SkillRow row, SkillStat skill, SkillInfo? info)
    {
        var s = _stats;
        uint baseLevel = s.SkillBase(skill.Id, info);
        uint buffed = SkillNow(skill.Id, info);
        bool usable = skill.Training != SkillTraining.Untrained || (info?.UsableUntrained ?? true);
        row.SetLevel(usable ? buffed.ToString() : "-",
            !usable ? Acpp.DisabledText : buffed > baseLevel ? BuffColour : buffed < baseLevel ? DebuffColour : Acpp.Ink);
        row.SetNameColour(skill.Training switch
        {
            SkillTraining.Specialized => Acpp.Gold,
            SkillTraining.Trained => Acpp.Ink,
            _ => Acpp.DisabledText,
        });

        string formula = info?.Formula.Describe() ?? "";
        var tip = $"{info?.Name ?? $"Skill {skill.Id}"} ({skill.Training})\n";
        tip += usable ? $"Level {buffed}" + (buffed != baseLevel ? $" ({baseLevel} base)" : "") : "Cannot be used until trained";
        if (usable && formula != "") tip += $"\n  from {formula}" + (skill.InitLevel > 0 ? $" + {skill.InitLevel} bonus" : "") + $" + {skill.Ranks} raised";
        if (skill.XpSpent > 0) tip += $"\n{skill.XpSpent:N0} XP spent.";
        if (info is { Description: { Length: > 0 } d }) tip += $"\n\n{d}";
        row.Tooltip = tip;

        bool trained = skill.Training is SkillTraining.Trained or SkillTraining.Specialized;
        row.RaiseOne.Visible = row.RaiseTen.Visible = trained;
        row.Train.Visible = !trained;
        if (trained)
        {
            int maxRank = Rules?.SkillMaxRank(skill.Training) ?? 0;
            Configure(row.RaiseOne, "+1", Rules?.SkillCost(skill, 1), s.UnassignedXp, skill.Ranks, maxRank, 1);
            Configure(row.RaiseTen, "+10", Rules?.SkillCost(skill, 10), s.UnassignedXp, skill.Ranks, maxRank, 10);
        }
        else if (Rules?.TrainCost(skill) is { } credits)
        {
            row.Train.Modulate = Colors.White;
            row.Train.Text = $"Train  {credits} cr";
            row.Train.Disabled = credits > s.SkillCredits;
            row.Train.TooltipText = $"Train {info?.Name} for {credits} skill credit{(credits == 1 ? "" : "s")}" +
                (info is { SpecializedCost: > 0 and < 100 } ? $" (specializing later costs {info.SpecializedCost - credits} more)." : ".") +
                (credits > s.SkillCredits ? $"\nYou have {s.SkillCredits}." : "");
        }
        else
        {
            // Nothing to train (always-trained skills): keep the space so levels stay aligned.
            row.Train.Text = "";
            row.Train.Disabled = true;
            row.Train.TooltipText = "";
            row.Train.Modulate = Colors.Transparent;
        }
    }

    // ------------------------------------------------------------------ actions

    private void RaiseAttribute(AttributeId id, int ranks)
    {
        if (Rules?.AttributeCost(_stats.Attribute(id), ranks) is { } xp) _commands.RaiseAttribute(id, xp);
    }

    private void RaiseVital(VitalId id, int ranks)
    {
        if (Rules?.VitalCost(_stats.Vital(id), ranks) is { } xp) _commands.RaiseVital(id, xp);
    }

    private void RaiseSkill(uint id, int ranks)
    {
        if (_stats.FindSkill(id) is { } skill && Rules?.SkillCost(skill, ranks) is { } xp) _commands.RaiseSkill(id, xp);
    }

    private void TrainSkill(uint id)
    {
        if (_stats.FindSkill(id) is { } skill && Rules?.TrainCost(skill) is { } credits) _commands.TrainSkill(id, credits);
    }

    // ------------------------------------------------------------------ dragging

    private void OnTitleInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b) _dragging = b.Pressed;
        else if (e is InputEventMouseMotion m && _dragging && !GameSettings.Current.LockWindows)
        {
            var parent = GetParentAreaSize();
            Position = (Position + m.Relative).Clamp(Vector2.Zero, (parent - Size).Max(Vector2.Zero));
            WindowPlaces.Dragged(this);
        }
    }

    // ------------------------------------------------------------------ text and colours

    private static readonly Color BuffColour = new(0.50f, 0.90f, 0.50f);
    private static readonly Color DebuffColour = new(0.95f, 0.45f, 0.40f);

    private static Color VitalColour(VitalId id) => id switch
    {
        VitalId.Health => Palette.Health,
        VitalId.Stamina => Palette.Stamina,
        _ => Palette.Mana,
    };

    private static string AttributeHelp(AttributeId id) => id switch
    {
        AttributeId.Strength => "Melee damage, carrying capacity, many weapon skills.",
        AttributeId.Endurance => "Health and stamina; resisting damage.",
        AttributeId.Quickness => "Running speed and defence.",
        AttributeId.Coordination => "Accuracy with weapons and defence.",
        AttributeId.Focus => "Magic, crafting and lore skills.",
        AttributeId.Self => "Mana and magic skills.",
        _ => "",
    };

    private static string VitalHelp(VitalId id) => id switch
    {
        VitalId.Health => "Endurance / 2",
        VitalId.Stamina => "Endurance",
        _ => "Self",
    };

    /// <summary>1234 → "1,234"; 12345 → "12.3k"; 4567890 → "4.57M"; 1.2e9 → "1.20B".</summary>
    internal static string Short(long xp) => xp switch
    {
        < 10_000 => xp.ToString("N0"),
        < 1_000_000 => $"{xp / 1000.0:0.#}k",
        < 1_000_000_000 => $"{xp / 1_000_000.0:0.##}M",
        _ => $"{xp / 1_000_000_000.0:0.00}B",
    };

    private static Theme CreateTheme()
    {
        var theme = Palette.CreateTheme();
        theme.DefaultFont = Acpp.Regular;
        theme.DefaultFontSize = 15;
        theme.SetColor("font_color", "Label", Acpp.Ink);
        theme.SetColor("font_color", "TooltipLabel", Acpp.Ink);
        // The raise buttons are many and small: ACUI's low red button (2 px frame).
        theme.SetStylebox("normal", "Button", AcuiArt.Nine("button_red_low", 6, 2, 6, 2));
        theme.SetStylebox("hover", "Button", AcuiArt.Nine("button_red_low_hover", 6, 2, 6, 2));
        theme.SetStylebox("pressed", "Button", AcuiArt.Nine("button_red_low_pressed", 6, 3, 6, 1));
        theme.SetStylebox("hover_pressed", "Button", AcuiArt.Nine("button_red_low_pressed", 6, 3, 6, 1));
        theme.SetStylebox("disabled", "Button", AcuiArt.Nine("button_red_low_disabled", 6, 2, 6, 2));
        theme.SetFontSize("font_size", "Button", 13);
        theme.SetFont("font", "Button", Acpp.Regular);
        return theme;
    }

    // ------------------------------------------------------------------ rows

    /// <summary>An attribute or vital: name, value, +1 and +10 buttons.</summary>
    private sealed partial class StatRow : PanelContainer
    {
        private readonly Label _value;
        public Button RaiseOne { get; } = RaiseButton(88);
        public Button RaiseTen { get; } = RaiseButton(92);

        public StatRow(string name, string help, Color? accent = null)
        {
            AcuiArt.HoverRow(this);
            MouseFilter = MouseFilterEnum.Pass;
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            AddChild(row);
            if (accent is { } colour)
                row.AddChild(new ColorRect { Color = colour, CustomMinimumSize = new Vector2(4, 0), MouseFilter = MouseFilterEnum.Ignore });
            var label = new Label { Text = name, SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
            row.AddChild(label);
            _value = new Label { HorizontalAlignment = HorizontalAlignment.Right, CustomMinimumSize = new Vector2(72, 0), MouseFilter = MouseFilterEnum.Ignore };
            _value.AddThemeColorOverride("font_color", Acpp.Ink);
            row.AddChild(_value);
            row.AddChild(RaiseOne);
            row.AddChild(RaiseTen);
            TooltipText = help;
        }

        public string Tooltip { set => TooltipText = value; }

        public void SetValue(string text, Color colour)
        {
            _value.Text = text;
            _value.AddThemeColorOverride("font_color", colour);
        }
    }

    /// <summary>A skill: icon, name, level, and either raise buttons or a train button.</summary>
    private sealed partial class SkillRow : PanelContainer
    {
        private readonly Label _name, _level;
        public Button RaiseOne { get; } = RaiseButton(84);
        public Button RaiseTen { get; } = RaiseButton(88);
        public Button Train { get; } = RaiseButton(176);

        public SkillRow(string name, Texture2D? icon)
        {
            AcuiArt.HoverRow(this);
            MouseFilter = MouseFilterEnum.Pass;
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            AddChild(row);

            var frame = new PanelContainer { CustomMinimumSize = new Vector2(IconSize + 2, IconSize + 2), MouseFilter = MouseFilterEnum.Ignore };
            frame.AddThemeStyleboxOverride("panel", Palette.ThinBox(new Color(0, 0, 0, 0.6f), margin: 1));
            frame.AddChild(new TextureRect
            {
                Texture = icon,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(IconSize, IconSize),
                MouseFilter = MouseFilterEnum.Ignore,
            });
            row.AddChild(frame);

            _name = new Label { Text = name, SizeFlagsHorizontal = SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
            row.AddChild(_name);
            _level = new Label { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, CustomMinimumSize = new Vector2(44, 0), MouseFilter = MouseFilterEnum.Ignore };
            row.AddChild(_level);
            row.AddChild(RaiseOne);
            row.AddChild(RaiseTen);
            row.AddChild(Train);
        }

        public string Tooltip { set => TooltipText = value; }

        public void SetLevel(string text, Color colour)
        {
            _level.Text = text;
            _level.AddThemeColorOverride("font_color", colour);
        }

        public void SetNameColour(Color colour) => _name.AddThemeColorOverride("font_color", colour);
    }

    private static Button RaiseButton(int width) => new()
    {
        CustomMinimumSize = new Vector2(width, 24),
        FocusMode = FocusModeEnum.None,
        ClipText = true,
        SizeFlagsVertical = SizeFlags.ShrinkCenter,
    };

}
