using AcClient.Core.World.Social;
using AcClient.Core.World.Character;
using Godot;

namespace Virindi.Ui.Character;

/// <summary>
/// The character window, built as AC++'s Character section (layouts/windows/character): 880 by
/// 700, the frame and stone ground, the upper tab row holding the window's name, the page tabs
/// under it (<c>Attributes</c>, <c>Skills</c>, <c>Titles</c>, <c>Information</c>, then Virindi's own
/// <c>Equipment</c>, <c>Spellbook</c> and <c>Vassals</c>). Attributes and Skills: the character's
/// name, heritage and title, level and experience at the left; the list at the right (headings,
/// 28 high rows, base and buffed values); the raise box under it for the selected row, with the
/// XP to Raise bar and the +10 and single raise arrows (train for an untrained skill). Titles: the
/// list of titles and the current display title with its button. Drag it by its upper row.
/// Main thread only; the sheet may change on the network thread and is redrawn on the next frame.
/// </summary>
public partial class CharacterWindow : Control
{
    public static readonly Vector2 WindowSize = new(880, 700);

    private readonly CharacterStats _stats;
    private readonly CharacterData? _data;
    private readonly CharacterCommands _commands;
    private readonly AcppFrame _frame = new();
    private volatile bool _dirty = true;
    private bool _dragging;

    public CharacterWindow(CharacterStats stats, CharacterData? data, CharacterCommands commands)
    {
        _stats = stats;
        _data = data;
        _commands = commands;
        Theme = Palette.CreateTheme();
        CustomMinimumSize = WindowSize;
        Size = WindowSize;
        MouseFilter = MouseFilterEnum.Stop;
        Build();
    }

    private CharacterRules? Rules => _data?.Rules;

    public override void _EnterTree() => _stats.CharacterChanged += MarkDirty;
    public override void _ExitTree() => _stats.CharacterChanged -= MarkDirty;

    private void MarkDirty() => _dirty = true;

    /// <summary>
    /// The window's pages. <see cref="Character"/> is the equipment page (the paperdoll key opens
    /// it); <see cref="Untrained"/> is the Skills page scrolled to the untrained skills.
    /// </summary>
    public enum Page { Character, Skills, Untrained, Spellbook, Vassals, Attributes, Titles, Information }

    private static readonly (Page Page, string Name)[] Tabs =
    {
        (Page.Attributes, "Attributes"), (Page.Skills, "Skills"), (Page.Titles, "Titles"), (Page.Information, "Information"),
        (Page.Character, "Equipment"), (Page.Spellbook, "Spellbook"), (Page.Vassals, "Vassals"),
    };

    private readonly Dictionary<Page, Control> _pages = new();
    private AcppTabRow _tabs = null!;
    private Control _equipmentLeft = null!, _equipmentRight = null!, _spellbookHost = null!, _vassalsHost = null!;
    private Action? _refreshEquipment;

    /// <summary>The page shown.</summary>
    public Page Current { get; private set; } = Page.Attributes;

    /// <summary>The C key: the Attributes page, or closes.</summary>
    public void Toggle() => Open(Page.Attributes);

    /// <summary>The window was opened (it was hidden); the world asks the server for fresh allegiance data.</summary>
    public event Action? Opened;

    /// <summary>Opens on <paramref name="page"/>; closes if that page is already showing (the key pressed again).</summary>
    public void Open(Page page)
    {
        if (Visible && Current == Shown(page)) { Visible = false; return; }
        bool wasHidden = !Visible;
        ShowPage(page);
        Visible = true;
        if (wasHidden) Opened?.Invoke();
        _dirty = true;
        MoveToFront();
    }

    private static Page Shown(Page page) => page == Page.Untrained ? Page.Skills : page;

    public void ShowPage(Page page)
    {
        var shown = Shown(page);
        Current = shown;
        foreach (var (p, content) in _pages) content.Visible = p == shown;
        _tabs.Selected = Array.FindIndex(Tabs, t => t.Page == shown);
        if (shown == Page.Character) _refreshEquipment?.Invoke();
        if (page == Page.Untrained) CallDeferred(MethodName.ScrollToUntrained);
        else if (page == Page.Skills) _skillScroll.ScrollVertical = 0;
        _dirty = true;
    }

    private void ScrollToUntrained()
    {
        lock (_stats.SyncRoot) Refresh();
        float top = _skills.TopOf(i => i.Heading && i.Name.StartsWith("Untrained"));
        if (top >= 0) _skillScroll.ScrollVertical = (int)top;
    }

    /// <summary>Scrolls the skill list (previews and tests).</summary>
    public void ScrollSkills(int pixels) => _skillScroll.ScrollVertical = pixels;

    /// <summary>
    /// Puts the equipment slots and character model on the Equipment page. A column of several
    /// parts (the paperdoll, then allegiance and fellowship) is laid out side by side: the first
    /// in the left box, the rest in the right one.
    /// </summary>
    public void AttachEquipment(Control view, Action refresh)
    {
        view.GetParent()?.RemoveChild(view);
        foreach (var host in new[] { _equipmentLeft, _equipmentRight })
            foreach (var child in host.GetChildren()) child.QueueFree();
        if (view is BoxContainer column && column.GetChildCount() > 1)
        {
            var parts = column.GetChildren().OfType<Control>().ToList();
            foreach (var part in parts) column.RemoveChild(part);
            column.QueueFree();
            _equipmentLeft.AddChild(parts[0]);
            var rest = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            rest.AddThemeConstantOverride("separation", 14);
            foreach (var part in parts.Skip(1)) rest.AddChild(part);
            _equipmentRight.AddChild(rest);
        }
        else _equipmentLeft.AddChild(view);
        _refreshEquipment = refresh;
        if (Visible && Current == Page.Character) refresh();
    }

    /// <summary>Puts the vassal list on its page.</summary>
    public void AttachVassals(Control view)
    {
        view.GetParent()?.RemoveChild(view);
        foreach (var child in _vassalsHost.GetChildren()) child.QueueFree();
        view.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _vassalsHost.AddChild(view);
    }

    /// <summary>Puts the spellbook on its page (an embedded <see cref="Combat.SpellbookWindow"/> lays out in window coordinates).</summary>
    public void AttachSpellbook(Control book)
    {
        book.GetParent()?.RemoveChild(book);
        foreach (var child in _spellbookHost.GetChildren()) child.QueueFree();
        book.Visible = true;
        book.Position = Vector2.Zero;
        book.Size = WindowSize;
        _spellbookHost.AddChild(book);
    }

    // ------------------------------------------------------------------ titles

    private Func<TitleList>? _titleList;
    private Func<uint, string>? _titleName;
    private Action<uint>? _setTitle;
    private TitleList? _shownTitles;

    /// <summary>Fills the Titles page from the player's collected titles and shows the chosen one.</summary>
    public void AttachTitles(Func<TitleList> titles, Func<uint, string> name, Action<uint> set)
    {
        _titleList = titles;
        _titleName = name;
        _setTitle = set;
        _shownTitles = null;
    }

    private string TitleName(uint id) => _titleName?.Invoke(id) ?? $"Title {id}";

    private void RefreshTitles()
    {
        if (_titleList?.Invoke() is not { } list || ReferenceEquals(list, _shownTitles)) return;
        bool first = _shownTitles is null;
        _shownTitles = list;
        var named = list.Owned.Distinct().Select(id => new AcppRowList.Entry(TitleName(id), null, id))
            .OrderBy(t => t.Text, StringComparer.OrdinalIgnoreCase).ToList();
        _titleRows.SetEntries(named);
        // Until a title is clicked the current one is selected.
        if (first || _titleRows.SelectedEntry is null) _titleRows.Select(list.Display, notify: false);
        _currentTitle.Text = list.Display != 0 && list.Owned.Contains(list.Display) ? TitleName(list.Display) : "None";
        _setTitleButton.Disabled = named.Count == 0;
        _titlesHeading.Text = named.Count == 0 ? "No titles yet" : "";
        _dirty = true;
    }

    private void SetSelectedTitle()
    {
        if (_titleRows.SelectedEntry?.Key is uint id && _shownTitles?.Display != id) _setTitle?.Invoke(id);
    }

    public override void _Process(double delta)
    {
        if (Visible) RefreshTitles();
        if (!_dirty || !Visible) return;
        _dirty = false;
        lock (_stats.SyncRoot) Refresh();
    }

    // ------------------------------------------------------------------ layout

    private readonly List<Summary> _summaries = new();
    private AcppStatList _attributes = null!, _skills = null!, _infoLeft = null!, _infoRight = null!;
    private ScrollContainer _skillScroll = null!;
    private RaiseBox _attributeRaise = null!, _skillRaise = null!;
    private AcppRowList _titleRows = null!;
    private Label _currentTitle = null!, _titlesHeading = null!;
    private Button _setTitleButton = null!;

    private void Build()
    {
        // The upper row holds the window's name as its one section tab; the page tabs are under it.
        var section = new AcppTabRow(section: true) { MouseFilter = MouseFilterEnum.Ignore }.At(4, 12, 872, 34);
        section.Add("Character");
        AddChild(section);
        _tabs = new AcppTabRow().At(4, 48, 872, 34);
        foreach (var (_, name) in Tabs) _tabs.Add(name);
        _tabs.Clicked += i => ShowPage(Tabs[i].Page);
        AddChild(_tabs);
        var close = AcuiArt.CloseButton("Close (C)").At(843, 11, 24, 24);
        close.Pressed += () => Visible = false;
        AddChild(close);

        AddPage(Page.Attributes, BuildAttributes());
        AddPage(Page.Skills, BuildSkills());
        AddPage(Page.Titles, BuildTitles());
        AddPage(Page.Information, BuildInformation());
        AddPage(Page.Character, BuildEquipment());
        _spellbookHost = new Control { MouseFilter = MouseFilterEnum.Ignore }.At(0, 0, WindowSize.X, WindowSize.Y);
        _spellbookHost.AddChild(Acpp.Text("Your spellbook shows here in game.", 15, Acpp.Muted, rect: new Rect2(20, 98, 840, 21)));
        AddPage(Page.Spellbook, _spellbookHost);
        AddPage(Page.Vassals, BuildVassals());

        AddChild(new AcppFrameOverlay(_frame));
        ShowPage(Page.Attributes);
    }

    private void AddPage(Page page, Control content)
    {
        content.Position = Vector2.Zero;
        content.Size = WindowSize;
        content.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(content);
        _pages[page] = content;
    }

    public override void _Draw() => _frame.Draw(this, new Rect2(Vector2.Zero, Size));

    /// <summary>A page that draws its boxes (list_box, inset) under its controls, in window coordinates.</summary>
    private sealed partial class PageBack : Control
    {
        public readonly List<(string Piece, Rect2 Box)> Boxes = new();
        public readonly List<(Vector2 At, string Title, float LineEnd)> Headings = new();

        public PageBack() => MouseFilter = MouseFilterEnum.Ignore;

        public override void _Draw()
        {
            foreach (var (piece, box) in Boxes) Acpp.DrawNine(this, piece, box);
            foreach (var (at, title, end) in Headings) Acpp.DrawHeading(this, at, title, end);
        }
    }

    private static ScrollContainer ScrollAt(Control parent, Rect2 rect, Control content)
    {
        var scroll = Acpp.Scroll().At(rect.Position.X, rect.Position.Y, rect.Size.X, rect.Size.Y);
        scroll.AddChild(content);
        parent.AddChild(scroll);
        return scroll;
    }

    private Control BuildAttributes()
    {
        var page = new PageBack();
        _summaries.Add(new Summary().At(20, 98, 367, 310));
        page.AddChild(_summaries[^1]);
        page.Boxes.Add(("list_box", new Rect2(411, 98, 449, 320)));
        page.Boxes.Add(("inset", new Rect2(411, 432, 449, 140)));
        _attributes = new AcppStatList();
        ScrollAt(page, new Rect2(411, 98, 449, 320), _attributes);
        _attributeRaise = new RaiseBox(this, skills: false).At(411, 432, 449, 140);
        page.AddChild(_attributeRaise);
        _attributes.Selected += _ => { lock (_stats.SyncRoot) UpdateRaise(); };
        return page;
    }

    private Control BuildSkills()
    {
        var page = new PageBack();
        _summaries.Add(new Summary().At(20, 98, 367, 310));
        page.AddChild(_summaries[^1]);
        page.Boxes.Add(("list_box", new Rect2(411, 98, 449, 428)));
        page.Boxes.Add(("inset", new Rect2(411, 540, 449, 140)));
        _skills = new AcppStatList(iconSize: 20);
        _skillScroll = ScrollAt(page, new Rect2(411, 98, 449, 428), _skills);
        _skillRaise = new RaiseBox(this, skills: true).At(411, 540, 449, 140);
        page.AddChild(_skillRaise);
        _skills.Selected += _ => { lock (_stats.SyncRoot) UpdateRaise(); };
        return page;
    }

    private Control BuildTitles()
    {
        var page = new PageBack();
        page.Headings.Add((new Vector2(20, 98), "All Available Titles", 536));
        page.Headings.Add((new Vector2(560, 98), "Current Display Title", 860));
        page.Boxes.Add(("list_box", new Rect2(20, 126, 516, 554)));
        _titleRows = new AcppRowList(icons: false);
        ScrollAt(page, new Rect2(20, 126, 516, 554), _titleRows);
        _titleRows.Activated += _ => SetSelectedTitle();
        _titlesHeading = Acpp.Text("", 15, Acpp.Muted, rect: new Rect2(28, 134, 486, 18));
        page.AddChild(_titlesHeading);
        _currentTitle = Acpp.Text("None", 17, Acpp.Gold, bold: true, rect: new Rect2(572, 132, 276, 19), ellipsis: true);
        page.AddChild(_currentTitle);
        _setTitleButton = Acpp.RedButton("Set as Display Title").At(572, 172, 276, 32);
        _setTitleButton.TooltipText = "Show the selected title with your name (or double-click it).";
        _setTitleButton.Pressed += SetSelectedTitle;
        page.AddChild(_setTitleButton);
        return page;
    }

    private Control BuildInformation()
    {
        var page = new PageBack();
        page.Boxes.Add(("list_box", new Rect2(20, 98, 363, 582)));
        page.Boxes.Add(("list_box", new Rect2(407, 98, 453, 582)));
        _infoLeft = new AcppStatList(AcppStatList.Style.Info) { MouseFilter = MouseFilterEnum.Pass };
        _infoRight = new AcppStatList(AcppStatList.Style.Info) { MouseFilter = MouseFilterEnum.Pass };
        ScrollAt(page, new Rect2(20, 98, 363, 582), _infoLeft);
        ScrollAt(page, new Rect2(407, 98, 453, 582), _infoRight);
        return page;
    }

    private Control BuildEquipment()
    {
        var page = new PageBack();
        page.Boxes.Add(("list_box", new Rect2(20, 98, 400, 582)));
        page.Boxes.Add(("list_box", new Rect2(436, 98, 424, 582)));
        var left = new CenterContainer().At(20, 98, 400, 582);
        _equipmentLeft = left;
        left.AddChild(Acpp.Text("Equipment shows here in game.", 15, Acpp.Muted));
        page.AddChild(left);
        var right = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var side in new[] { "left", "right", "top", "bottom" }) right.AddThemeConstantOverride("margin_" + side, 12);
        _equipmentRight = right;
        ScrollAt(page, new Rect2(436, 98, 424, 582), right);
        return page;
    }

    private Control BuildVassals()
    {
        var page = new PageBack();
        page.Boxes.Add(("list_box", new Rect2(20, 98, 840, 582)));
        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 12);
        _vassalsHost = margin;
        margin.AddChild(Acpp.Text("Your vassals show here in game.", 15, Acpp.Muted));
        ScrollAt(page, new Rect2(20, 98, 840, 582), margin);
        return page;
    }

    // ------------------------------------------------------------------ refresh

    private void Refresh()
    {
        var s = _stats;
        string heritage = CharacterStats.HeritageName(s.Heritage);
        string gender = s.Gender switch { 1 => "Male", 2 => "Female", _ => "" };
        string title = _shownTitles is { Display: > 0 } t && t.Owned.Contains(t.Display) ? TitleName(t.Display) : "";
        var progress = Rules?.LevelProgress(s);
        foreach (var summary in _summaries) summary.Show(s, $"{gender} {heritage} {title}".Trim(), progress);

        var attributes = new List<AcppStatItem> { new() { Heading = true, Name = "Attributes" } };
        foreach (var id in Enum.GetValues<AttributeId>())
        {
            var a = s.Attribute(id);
            uint current = s.AttributeCurrent(id);
            attributes.Add(new AcppStatItem
            {
                Key = id, Name = id.ToString(), Base = $"({a.Base})", Value = current.ToString(),
                ValueColour = current < a.Base ? Acpp.Red : Acpp.Green,
                Tooltip = $"{id}: {a.Base} base ({a.Start} innate + {a.Ranks} raised)" + (current != a.Base ? $", {current} with enchantments" : "") +
                    $"\n{a.XpSpent:N0} XP spent.\n{AttributeHelp(id)}",
            });
        }
        attributes.Add(new AcppStatItem { Heading = true, Name = "Vitals" });
        foreach (var id in Enum.GetValues<VitalId>())
        {
            var v = s.Vital(id);
            uint max = s.VitalMax(id);
            attributes.Add(new AcppStatItem
            {
                Key = id, Name = id.ToString(), Value = $"{v.Current}/{max}",
                Tooltip = $"{id}: {v.Current} of {max} ({VitalHelp(id)} + {v.Start} innate + {v.Ranks} raised)\n{v.XpSpent:N0} XP spent.",
            });
        }
        _attributes.SetItems(attributes);
        if (_attributes.SelectedItem is null) _attributes.Select(null);
        RefreshSkills();
        RefreshInformation();
        UpdateRaise();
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
        var items = new List<AcppStatItem>();
        void Group(string heading, IEnumerable<(SkillStat Skill, SkillInfo? Info)> group)
        {
            var list = group.ToList();
            if (list.Count == 0) return;
            items.Add(new AcppStatItem { Heading = true, Name = heading });
            foreach (var (skill, info) in list) items.Add(SkillItem(skill, info));
        }
        bool Usable((SkillStat Skill, SkillInfo? Info) k) => k.Info?.UsableUntrained ?? true;
        Group("Specialized Skills", visible.Where(k => k.Skill.Training == SkillTraining.Specialized));
        Group("Trained Skills", visible.Where(k => k.Skill.Training == SkillTraining.Trained));
        Group("Untrained Skills", visible.Where(k => k.Skill.Training == SkillTraining.Untrained && Usable(k)));
        Group("Unusable Skills", visible.Where(k => k.Skill.Training == SkillTraining.Untrained && !Usable(k)));
        _skills.SetItems(items);
        if (_skills.SelectedItem is null) _skills.Select(null);
    }

    private AcppStatItem SkillItem(SkillStat skill, SkillInfo? info)
    {
        var s = _stats;
        uint baseLevel = s.SkillBase(skill.Id, info);
        uint buffed = s.SkillBuffed(skill.Id, info);
        bool usable = skill.Training != SkillTraining.Untrained || (info?.UsableUntrained ?? true);
        string formula = info?.Formula.Describe() ?? "";
        var tip = $"{info?.Name ?? $"Skill {skill.Id}"} ({skill.Training})\n";
        tip += usable ? $"Level {buffed}" + (buffed != baseLevel ? $" ({baseLevel} base)" : "") : "Cannot be used until trained";
        if (usable && formula != "") tip += $"\n  from {formula}" + (skill.InitLevel > 0 ? $" + {skill.InitLevel} bonus" : "") + $" + {skill.Ranks} raised";
        if (skill.XpSpent > 0) tip += $"\n{skill.XpSpent:N0} XP spent.";
        if (info is { Description: { Length: > 0 } d }) tip += $"\n\n{d}";
        return new AcppStatItem
        {
            Key = skill.Id, Name = info?.Name ?? $"Skill {skill.Id}", Icon = _data?.SkillIcon(skill.Id),
            Base = usable ? $"({baseLevel})" : "", Value = usable ? buffed.ToString() : "-",
            ValueColour = !usable ? Acpp.Muted : buffed < baseLevel ? Acpp.Red : Acpp.Green,
            NameColour = usable ? Acpp.Ink : Acpp.Muted,
            Tooltip = tip,
        };
    }

    private void RefreshInformation()
    {
        var s = _stats;
        var left = new List<AcppStatItem>
        {
            new() { Heading = true, Name = "Character" },
            Info("Level", s.Level > 0 ? s.Level.ToString() : "-"),
            Info("Heritage", CharacterStats.HeritageName(s.Heritage)),
            Info("Time Played", s.Age > 0 ? Played(s.Age) : "-"),
            Info("Deaths", s.Deaths.ToString("N0")),
        };
        if (s.PackSlots is int packs) left.Add(Info("Pack Slots", packs.ToString()));
        left.Add(new AcppStatItem { Heading = true, Name = "Innate Attributes" });
        foreach (var id in Enum.GetValues<AttributeId>()) left.Add(Info(id.ToString(), s.Attribute(id).Start.ToString()));
        _infoLeft.SetItems(left);

        var right = new List<AcppStatItem>
        {
            new() { Heading = true, Name = "Experience" },
            Info("Total XP", s.TotalXp.ToString("N0")),
            Info("Unassigned XP", s.UnassignedXp.ToString("N0")),
        };
        if (Rules?.LevelProgress(s) is var (into, span) && span > 0)
        {
            right.Add(Info("Level Progress", $"{into:N0} / {span:N0}"));
            right.Add(Info("XP to Next Level", (span - into).ToString("N0")));
        }
        right.Add(new AcppStatItem { Heading = true, Name = "Skill Credits" });
        right.Add(Info("Skill Credits Available", s.SkillCredits.ToString()));
        if (s.TotalSkillCredits > 0) right.Add(Info("Skill Credits Earned", s.TotalSkillCredits.ToString()));
        right.Add(new AcppStatItem { Heading = true, Name = "Experience Spent" });
        foreach (var id in Enum.GetValues<AttributeId>()) right.Add(Info(id.ToString(), s.Attribute(id).XpSpent.ToString("N0")));
        _infoRight.SetItems(right);
    }

    private static AcppStatItem Info(string name, string value) => new() { Name = name, Value = value };

    private static string Played(int seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalDays >= 1 ? $"{(int)t.TotalDays}d {t.Hours}h {t.Minutes}m" : $"{t.Hours}h {t.Minutes}m";
    }

    /// <summary>Fills the raise boxes for the selected attribute, vital and skill.</summary>
    private void UpdateRaise()
    {
        var s = _stats;
        long available = s.UnassignedXp;
        switch (_attributes.SelectedItem?.Key)
        {
            case AttributeId id:
            {
                var a = s.Attribute(id);
                uint current = s.AttributeCurrent(id);
                _attributeRaise.Show($"{id}: {current}", (int)current - (int)a.Base, Rules?.AttributeCost(a, 1), Rules?.AttributeCost(a, 10), available, s.SkillCredits,
                    a.Ranks, Rules?.AttributeMaxRank ?? 0, () => RaiseAttribute(id, 10), () => RaiseAttribute(id, 1));
                break;
            }
            case VitalId id:
            {
                var v = s.Vital(id);
                _attributeRaise.Show($"{id}: {s.VitalMax(id)}", 0, Rules?.VitalCost(v, 1), Rules?.VitalCost(v, 10), available, s.SkillCredits,
                    v.Ranks, Rules?.VitalMaxRank ?? 0, () => RaiseVital(id, 10), () => RaiseVital(id, 1));
                break;
            }
            default: _attributeRaise.Clear(available, s.SkillCredits); break;
        }

        if (_skills.SelectedItem?.Key is uint skillId && s.FindSkill(skillId) is { } skill)
        {
            var info = Rules?.Skill(skillId);
            string name = info?.Name ?? $"Skill {skillId}";
            if (skill.Training is SkillTraining.Trained or SkillTraining.Specialized)
            {
                uint baseLevel = s.SkillBase(skillId, info), buffed = s.SkillBuffed(skillId, info);
                _skillRaise.Show($"{name}: {buffed}", (int)buffed - (int)baseLevel, Rules?.SkillCost(skill, 1), Rules?.SkillCost(skill, 10), available, s.SkillCredits,
                    skill.Ranks, Rules?.SkillMaxRank(skill.Training) ?? 0, () => RaiseSkill(skillId, 10), () => RaiseSkill(skillId, 1));
            }
            else
            {
                uint level = s.SkillBuffed(skillId, info);
                bool usable = info?.UsableUntrained ?? true;
                _skillRaise.ShowTrain(usable ? $"{name}: {level}" : name, Rules?.TrainCost(skill), s.SkillCredits, available, () => TrainSkill(skillId),
                    info is { SpecializedCost: > 0 and < 100 } && Rules?.TrainCost(skill) is { } c ? $" (specializing later costs {info.SpecializedCost - c} more)" : "");
            }
        }
        else _skillRaise.Clear(available, s.SkillCredits);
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

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
        {
            _dragging = b.Pressed && b.Position.Y < 46;
            if (b.Pressed) MoveToFront();
            AcceptEvent();
        }
        else if (e is InputEventMouseMotion m && _dragging)
        {
            var parent = GetParentAreaSize();
            Position = (Position + m.Relative).Clamp(Vector2.Zero, (parent - Size).Max(Vector2.Zero));
            AcceptEvent();
        }
    }

    // ------------------------------------------------------------------ text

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

    // ------------------------------------------------------------------ parts

    /// <summary>
    /// The left column of Attributes and Skills (367 wide, from 20, 98): the name bold 17 gold,
    /// the heritage and title line, a line for the character's state, the rule with its gem, the
    /// level bold 46 gold, three value rows 40 apart and the level's bar with its percent.
    /// </summary>
    private sealed partial class Summary : Control
    {
        private readonly Label _name, _heritage, _state, _level;
        private readonly Label[] _labels = new Label[3], _values = new Label[3];
        private readonly AcppMeter _bar;
        private readonly Label _percent;

        public Summary()
        {
            MouseFilter = MouseFilterEnum.Ignore;
            _name = Add(Acpp.Text("", 17, Acpp.Gold, true, new Rect2(0, 2, 367, 19), HorizontalAlignment.Center, ellipsis: true));
            _heritage = Add(Acpp.Text("", 15, Acpp.Muted, rect: new Rect2(0, 24, 367, 17), align: HorizontalAlignment.Center, ellipsis: true));
            _state = Add(Acpp.Text("", 15, Acpp.Muted, rect: new Rect2(0, 45, 367, 17), align: HorizontalAlignment.Center, ellipsis: true));
            _level = Add(Acpp.Text("", 46, Acpp.Gold, true, new Rect2(0, 94, 367, 53), HorizontalAlignment.Center, shadow: 2));
            string[] names = { "Level Progress", "Total XP", "XP to Next Level" };
            for (int i = 0; i < 3; i++)
            {
                _labels[i] = Add(Acpp.Text(names[i], 15, Acpp.Ink, rect: new Rect2(8, 159 + 40 * i, 200, 17)));
                _values[i] = Add(Acpp.Text("", 15, Acpp.Green, true, new Rect2(108, 159 + 40 * i, 251, 17), HorizontalAlignment.Right));
            }
            _bar = new AcppMeter("meter_xp").At(12, 274, 343, 24);
            AddChild(_bar);
            _percent = Add(Acpp.Text("", 12, Acpp.Ink, true, new Rect2(20, 280, 60, 15), shadow: 1));
        }

        private Label Add(Label label) { AddChild(label); return label; }

        public override void _Draw()
        {
            Acpp.DrawNine(this, "rule", new Rect2(0, 76, 367, 6));
            Acpp.DrawWhole(this, "rule_gem", new Vector2(177, 76));
        }

        public void Show(CharacterStats s, string heritage, (long Into, long Span)? progress)
        {
            _name.Text = s.Name == "" ? "Character" : s.Name;
            _heritage.Text = heritage;
            _state.Text = s.Deaths > 0 ? $"{s.Deaths:N0} death{(s.Deaths == 1 ? "" : "s")}" : "";
            _level.Text = s.Level > 0 ? s.Level.ToString() : "-";
            _values[1].Text = s.TotalXp.ToString("N0");
            if (progress is var (into, span) && span > 0)
            {
                _values[0].Text = $"{into:N0} / {span:N0}";
                _values[2].Text = (span - into).ToString("N0");
                float share = into / (float)span;
                _bar.Share = share;
                _percent.Text = $"{(int)(share * 100)}%";
                _bar.TooltipText = $"{span - into:N0} experience to level {s.Level + 1}.";
            }
            else
            {
                _values[0].Text = _values[2].Text = progress is null ? "-" : "Maximum level";
                _bar.Share = progress is null ? 0 : 1;
                _percent.Text = progress is null ? "" : "100%";
            }
        }
    }

    /// <summary>
    /// The raise box (the inset, 449 by 140): the selected row's name and value bold 17 gold and
    /// its bonus in green; the XP to Raise bar (367 by 30, filled by the share of the cost you
    /// have, the cost at its right); Unassigned Experience; Skill Credits Available; the +10 and
    /// single raise arrows in the column at the right. An untrained skill: Skill Credits to Train
    /// and the one arrow.
    /// </summary>
    private sealed partial class RaiseBox : Control
    {
        private readonly Label _name, _bonus, _meterLabel, _cost, _unassigned, _credits, _creditsLabel;
        private readonly AcppMeter _meter;
        private readonly AcppRaise _ten, _one;
        private Action? _onTen, _onOne;

        public RaiseBox(CharacterWindow owner, bool skills)
        {
            MouseFilter = MouseFilterEnum.Ignore;
            _name = Add(Acpp.Text("", 17, Acpp.Gold, true, new Rect2(12, 12, 360, 19)));
            _bonus = Add(Acpp.Text("", 17, Acpp.Green, true, new Rect2(12, 12, 80, 19)));
            _meter = new AcppMeter("meter_raise").At(12, 36, 367, 30);
            AddChild(_meter);
            _meterLabel = Add(Acpp.Text("XP to Raise", 15, Acpp.Ink, rect: new Rect2(20, 42, 200, 19), shadow: 1));
            _cost = Add(Acpp.Text("", 15, Acpp.Ink, true, new Rect2(200, 42, 171, 19), HorizontalAlignment.Right, shadow: 1));
            Add(Acpp.Text("Unassigned Experience", 15, Acpp.Ink, rect: new Rect2(12, 75, 200, 17)));
            _unassigned = Add(Acpp.Text("", 15, Acpp.Green, true, new Rect2(12, 75, 367, 17), HorizontalAlignment.Right));
            _creditsLabel = Add(Acpp.Text("Skill Credits Available", 15, Acpp.Ink, rect: new Rect2(12, 107, 200, 17)));
            _credits = Add(Acpp.Text("", 15, Acpp.Green, true, new Rect2(12, 107, 367, 17), HorizontalAlignment.Right));
            _ten = new AcppRaise("+10").At(400, 38, 30, 26);
            _one = new AcppRaise().At(400, 71, 30, 26);
            _ten.Pressed += () => _onTen?.Invoke();
            _one.Pressed += () => _onOne?.Invoke();
            AddChild(_ten);
            AddChild(_one);
        }

        private Label Add(Label label) { AddChild(label); return label; }

        private void Name(string text, int bonus)
        {
            _name.Text = text;
            _bonus.Text = bonus == 0 ? "" : bonus > 0 ? $"(+{bonus})" : $"({bonus})";
            _bonus.AddThemeColorOverride("font_color", bonus >= 0 ? Acpp.Green : Acpp.Red);
            _bonus.Position = new Vector2(12 + Mathf.Round(Acpp.Measure(text, 17, true)) + 5, 12);
        }

        public void Clear(long available, int credits)
        {
            Name("", 0);
            _meter.Share = 0;
            _cost.Text = "";
            _ten.Disabled = _one.Disabled = true;
            _onTen = _onOne = null;
            Totals(available, credits);
        }

        private void Totals(long available, int credits)
        {
            _unassigned.Text = available.ToString("N0");
            _credits.Text = credits.ToString();
        }

        public void Show(string name, int bonus, uint? one, uint? ten, long available, int credits, uint ranks, int maxRank, Action raiseTen, Action raiseOne)
        {
            Name(name, bonus);
            Totals(available, credits);
            _meter.Visible = _meterLabel.Visible = _ten.Visible = true;
            _meterLabel.Text = "XP to Raise";
            _creditsLabel.Text = "Skill Credits Available";
            _onTen = raiseTen;
            _onOne = raiseOne;
            _cost.Text = one is { } c ? c.ToString("N0") : maxRank > 0 ? "Maximum" : "";
            _meter.Share = one is { } cost && cost > 0 ? Math.Min(1f, available / (float)cost) : one is null && maxRank > 0 ? 1 : 0;
            Configure(_one, one, available, ranks, maxRank, 1);
            Configure(_ten, ten, available, ranks, maxRank, 10);
        }

        public void ShowTrain(string name, int? cost, int credits, long available, Action train, string note)
        {
            Name(name, 0);
            Totals(available, credits);
            _ten.Visible = false;
            _meter.Visible = true;
            _meterLabel.Text = "Skill Credits to Train";
            _cost.Text = cost is { } c ? c.ToString() : "";
            _meter.Share = cost is { } n && n > 0 ? Math.Min(1f, credits / (float)n) : 0;
            _onOne = train;
            _one.Disabled = cost is not { } k || k > credits;
            _one.TooltipText = cost is { } t
                ? $"Train for {t} skill credit{(t == 1 ? "" : "s")}{note}." + (t > credits ? $"\nYou have {credits}." : "")
                : "This skill cannot be trained with credits.";
        }

        private static void Configure(AcppRaise button, uint? cost, long available, uint ranks, int maxRank, int step)
        {
            if (cost is not { } c)
            {
                button.Disabled = true;
                button.TooltipText = maxRank > 0 ? $"Rank {ranks} is the most this can be raised." : "Experience table not loaded.";
                return;
            }
            int gained = Math.Min(step, maxRank - (int)ranks);
            button.Disabled = c > available;
            button.TooltipText = $"Raise {gained} rank{(gained == 1 ? "" : "s")} ({ranks} → {ranks + gained}) for {c:N0} XP." +
                (c > available ? $"\nYou need {c - available:N0} more unassigned experience." : "");
        }
    }
}
