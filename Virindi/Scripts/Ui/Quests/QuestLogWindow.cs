using AcClient.Core.World.Quests;
using Godot;

namespace Virindi.Ui.Quests;

/// <summary>
/// The quest log (L), laid out like WoW Classic's: the quest list on top, grouped under
/// collapsible place headers and coloured by state (yellow: can be done now, green: done and on
/// its timer, grey: finished for good) with a tag on the right; below it the selected quest on a
/// parchment page (who gave it and where, what they said, progress and timers); Track, Refresh
/// and Close along the bottom. Tabs split the list: Active (can be done now, or on its timer),
/// Available (quests in the quest list, after Oracle of Dereth, that you haven't picked up: where
/// they start and how), Done (finished for good) and Talk (NPC conversations). Flags of the harder realms are grouped
/// under their realm, closed until opened. Contracts lists the contracts held. Movable by its title bar.
/// </summary>
public partial class QuestLogWindow : PanelContainer
{
    public static readonly Color ReadyColour = new(1f, 0.82f, 0f);
    public static readonly Color CooldownColour = new(0.25f, 0.75f, 0.25f);
    public static readonly Color FinishedColour = new(0.55f, 0.55f, 0.55f);
    private static readonly Color HeaderColour = new(0.80f, 0.70f, 0.45f);
    private static readonly Color Parchment = Color.FromHtml("#E8D7AE");
    private static readonly Color ParchmentEdge = Color.FromHtml("#6B4A26");
    private static readonly Color InkBrown = Color.FromHtml("#2E1B08");
    private static readonly Color HeadingBrown = Color.FromHtml("#5A3510");
    private static readonly Color InkFaded = Color.FromHtml("#6E5638");

    private const string NoPlace = "Earlier quests";

    private enum Tab { Active, Contracts, Available, Done, Talk }
    private const string Elsewhere = "Elsewhere";
    private string? _selectedOffer;
    private Tab _tab = Tab.Active;
    private readonly Dictionary<Tab, Button> _tabs = [];
    /// <summary>Realm groups start closed: hundreds of flags repeat in every realm.</summary>
    private readonly HashSet<string> _opened = [];

    private readonly QuestJournal? _journal;
    private readonly VBoxContainer _list, _page;
    private readonly Label _count, _status;
    private readonly Button _track;
    private readonly HashSet<string> _collapsed = [];
    private readonly List<(Label Tag, QuestEntry Quest)> _tags = [];
    private string? _selectedQuest, _selectedSpeaker;
    private double _tick;

    /// <summary>The log to show when there is no journal (the offline preview).</summary>
    public QuestLog? PreviewLog { get; set; }

    private QuestLog? Log => _journal?.Log ?? PreviewLog;

    public QuestLogWindow(QuestJournal? journal)
    {
        _journal = journal;
        Name = "QuestLog";
        Visible = false;
        CustomMinimumSize = new Vector2(430, 690);
        AddThemeStyleboxOverride("panel", AcuiArt.Window());

        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 6);
        AddChild(stack);

        WindowPlaces.Keep(this);
        var title = Palette.TitleRow("Quest Log", out _);
        title.GuiInput += e =>
        {
            if (e is not InputEventMouseMotion { ButtonMask: MouseButtonMask.Left } m || GameSettings.Current.LockWindows) return;
            Position += m.Relative;
            WindowPlaces.Dragged(this);
        };
        _count = new Label { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        _count.AddThemeColorOverride("font_color", Palette.TextDim);
        _count.AddThemeFontSizeOverride("font_size", 13);
        title.AddChild(_count);
        var close = AcuiArt.CloseButton("Close (L)");
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.Pressed += () => Visible = false;
        title.AddChild(close);
        stack.AddChild(title);

        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 4);
        foreach (var (tab, tip) in new[]
        {
            (Tab.Active, "Quests you can do now, or that are on their timer"),
            (Tab.Contracts, "The contracts you hold: what to do, how far you are and where to go"),
            (Tab.Available, "Quests you haven't picked up yet: where they start and how"),
            (Tab.Done, "Quests finished for good"),
            (Tab.Talk, "What NPCs have said to you"),
        })
        {
            var button = AcuiArt.LowButton(new Button { Text = tab.ToString(), ToggleMode = true, TooltipText = tip, FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill }, 12, 4);
            button.Pressed += () => { _tab = tab; _selectedQuest = null; _selectedSpeaker = null; _selectedOffer = null; Rebuild(); };
            _tabs[tab] = button;
            tabs.AddChild(button);
        }
        stack.AddChild(tabs);

        // The list, in a dark inset.
        var listBox = new PanelContainer { CustomMinimumSize = new Vector2(0, 250) };
        listBox.AddThemeStyleboxOverride("panel", AcuiArt.ListBox(4));
        var listScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        listBox.AddChild(listScroll);
        _list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _list.AddThemeConstantOverride("separation", 0);
        listScroll.AddChild(_list);
        stack.AddChild(listBox);

        // The parchment page.
        var paper = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        paper.AddThemeStyleboxOverride("panel", Palette.Box(Parchment, ParchmentEdge, border: 2, radius: 3, margin: 14));
        var pageScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        paper.AddChild(pageScroll);
        _page = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _page.AddThemeConstantOverride("separation", 6);
        pageScroll.AddChild(_page);
        stack.AddChild(paper);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 6);
        _track = AcuiArt.LowButton(new Button { Text = "Track", TooltipText = "Show this quest on screen, under the minimap" });
        _track.Pressed += ToggleTrack;
        buttons.AddChild(_track);
        var refresh = AcuiArt.LowButton(new Button { Text = "Refresh", TooltipText = "Ask the server for your quests (@myquests)" });
        refresh.Pressed += () => { _journal?.Refresh(); _status.Text = "Asking the server…"; };
        buttons.AddChild(refresh);
        buttons.AddChild(MakeAbandon());
        buttons.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var exit = AcuiArt.LowButton(new Button { Text = "Close" });
        exit.Pressed += () => Visible = false;
        buttons.AddChild(exit);
        stack.AddChild(buttons);

        _status = Screen.Caption("");
        _status.AddThemeColorOverride("font_color", Palette.TextDim);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        stack.AddChild(_status);

        VisibilityChanged += () =>
        {
            if (!Visible) return;
            _journal?.Refresh();
            Rebuild();
        };
    }

    public override void _Ready()
    {
        if (_journal is not null) _journal.Changed += OnChanged;
        Rebuild();
    }

    public override void _ExitTree()
    {
        if (_journal is not null) _journal.Changed -= OnChanged;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Keybinds.Matches(e, GameAction.OpenQuests) || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return;
        Toggle();
        GetViewport().SetInputAsHandled();
    }

    public void Toggle() => Visible = !Visible;

    /// <summary>Selects a quest (by its server name) and shows it, on its tab, its group opened.</summary>
    public void Select(string questName)
    {
        _selectedQuest = questName;
        _selectedSpeaker = null;
        if (Log?.Find(questName) is { } q)
        {
            _tab = q.StatusAt(DateTimeOffset.Now) == QuestStatus.Finished ? Tab.Done : Tab.Active;
            if (q.Realm is { } realm) _opened.Add(realm + " realm");
        }
        Rebuild();
    }

    /// <summary>Shows a quest the character hasn't picked up, on the Available tab, its place opened.</summary>
    public void SelectOffer(string questName)
    {
        _tab = Tab.Available;
        _selectedOffer = questName;
        if (Catalog?.Quests.FirstOrDefault(q => q.Name == questName) is { } quest) _opened.Add("available:" + Region(quest));
        Rebuild();
    }

    /// <summary>Shows a tab by name: Active, Contracts, Available, Done or Talk.</summary>
    public void ShowTab(string tab)
    {
        if (!Enum.TryParse(tab, true, out Tab t)) return;
        _tab = t;
        _selectedQuest = null;
        _selectedSpeaker = null;
        Rebuild();
    }

    /// <summary>Shows an NPC's conversation.</summary>
    public void ShowSpeaker(string speaker)
    {
        _tab = Tab.Talk;
        _selectedSpeaker = speaker;
        _selectedQuest = null;
        Rebuild();
    }

    private bool _dirty;

    /// <summary>
    /// The log changed: rebuilt once, on the next frame. /myquests brings hundreds of lines in one
    /// frame; rebuilding the whole list for each made tens of thousands of controls at once and
    /// crashed the game (twice, 2026-12-24).
    /// </summary>
    private void OnChanged() => _dirty = true;

    public override void _Process(double delta)
    {
        if (_dirty && Visible) { _dirty = false; Rebuild(); }
        if (!Visible || (_tick -= delta) > 0) return;
        _tick = 1;
        var now = DateTimeOffset.Now;
        foreach (var (tag, quest) in _tags) SetTag(tag, quest, now);
        if (_tab is Tab.Active or Tab.Done && _selectedQuest is not null && Log?.Find(_selectedQuest) is { } q) ShowQuest(q, now);
        if (_tab == Tab.Contracts) TickContracts(now);
        if (_tab == Tab.Available && _offers is null && Catalog is not null) Rebuild(); // the list just loaded
        UpdateStatus(now);
    }

    // ---- the list ----

    private void Rebuild()
    {
        foreach (var child in _list.GetChildren()) { _list.RemoveChild(child); child.QueueFree(); }
        _tags.Clear();
        _contractTags.Clear();
        _contractTimer = null;
        _abandon.Visible = false;
        foreach (var (tab, button) in _tabs)
        {
            button.SetPressedNoSignal(tab == _tab);
            var colour = tab == _tab ? Palette.TitleGold : Palette.TextDim;
            foreach (var state in new[] { "font_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
                button.AddThemeColorOverride(state, colour);
        }
        var log = Log;
        var now = DateTimeOffset.Now;
        var shown = log is null ? [] : log.Quests.Where(q => _tab == Tab.Done ? q.StatusAt(now) == QuestStatus.Finished : q.StatusAt(now) != QuestStatus.Finished).ToList();
        if (log is not null)
        {
            int done = log.Quests.Count(q => q.StatusAt(now) == QuestStatus.Finished);
            _count.Text = $"{log.Quests.Count - done} active · {done} done";
            _tabs[Tab.Active].Text = $"Active ({log.Quests.Count - done})";
            _tabs[Tab.Done].Text = $"Done ({done})";
            _tabs[Tab.Talk].Text = $"Talk ({log.Conversations.Count})";
            _tabs[Tab.Available].Text = Catalog is null ? "Available" : $"Available ({Offers(log).Count})";
        }

        _tabs[Tab.Contracts].Text = $"Contracts ({Held.Count})";
        if (_tab == Tab.Contracts)
        {
            RebuildContracts(now);
            UpdateStatus(now);
            return;
        }

        if (_tab == Tab.Available && log is not null)
        {
            RebuildAvailable(log, now);
            return;
        }

        bool talk = _tab == Tab.Talk;
        if (log is null || (talk ? log.Conversations.Count == 0 : shown.Count == 0))
        {
            string text = log?.ServerDisabled == true && !talk ? ""
                : talk ? "No one has spoken to you yet."
                : _tab == Tab.Done ? "Nothing finished for good yet."
                : "No quests yet. Talk to people: what they ask of you appears here.";
            var empty = Screen.Caption(text);
            empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _list.AddChild(empty);
            ShowNothing();
            UpdateStatus(now);
            return;
        }

        if (talk)
        {
            foreach (var (speaker, lines) in log.Conversations.OrderByDescending(kv => kv.Value.Count > 0 ? kv.Value[^1].At : default))
                AddSpeakerRow(speaker, lines.Count);
            if (_selectedSpeaker is null || !log.Conversations.ContainsKey(_selectedSpeaker))
                _selectedSpeaker = log.Conversations.OrderByDescending(kv => kv.Value.Count > 0 ? kv.Value[^1].At : default).First().Key;
            ShowConversation(_selectedSpeaker, log.Conversations[_selectedSpeaker]);
            UpdateStatus(now);
            return;
        }

        if (_selectedQuest is null || !shown.Any(q => q.Name == _selectedQuest))
            _selectedQuest = shown.Where(q => q.Realm is null).DefaultIfEmpty(shown[0])
                .OrderBy(q => q.StatusAt(now)).ThenByDescending(q => q.LastSolved ?? q.FirstSeen).First().Name;

        // Place groups, newest activity first; then quests with no known place; then the realms, in order.
        var groups = shown
            .GroupBy(q => q.Realm is { } realm ? realm + " realm" : q.Place ?? NoPlace)
            .OrderBy(g => RealmRank(g.Key))
            .ThenBy(g => g.Key == NoPlace)
            .ThenByDescending(g => g.Max(q => q.LastSolved ?? q.FirstSeen));
        foreach (var group in groups)
        {
            bool realm = RealmRank(group.Key) > 0;
            bool open = realm ? _opened.Contains(group.Key) : !_collapsed.Contains(group.Key);
            AddHeader(group.Key, group.Count(), open, realm);
            if (!open) continue;
            foreach (var quest in group.OrderBy(q => q.StatusAt(now)).ThenBy(q => q.Title, StringComparer.OrdinalIgnoreCase))
                AddQuestRow(quest, now);
        }

        if (log.Find(_selectedQuest!) is { } q) ShowQuest(q, now);
        else ShowNothing();
        UpdateStatus(now);
    }

    /// <summary>The quest list, when Virindi has it (the journal loads it); the preview sets its own.</summary>
    public QuestCatalog? Catalog { get => _catalog ?? QuestJournal.Catalog; set => _catalog = value; }
    private QuestCatalog? _catalog;

    private List<CatalogQuest>? _offers;
    private int _offersFor = -1;

    /// <summary>The quests not picked up yet, worked out again when the log's quests change.</summary>
    private List<CatalogQuest> Offers(QuestLog log)
    {
        if (Catalog is null) return [];
        int stamp = log.Quests.Count;
        if (_offers is null || _offersFor != stamp)
        {
            _offers = Catalog?.NotPickedUp(log.Quests.Select(q => q.Name)).ToList() ?? [];
            _offersFor = stamp;
        }
        return _offers;
    }

    private void RebuildAvailable(QuestLog log, DateTimeOffset now)
    {
        var offers = Offers(log);
        if (offers.Count == 0)
        {
            var empty = Screen.Caption(Catalog is null ? "The quest list isn't loaded." : "You have picked up every quest the list knows.");
            empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _list.AddChild(empty);
            ShowNothing();
            UpdateStatus(now);
            return;
        }
        // By the town nearest where each starts, closed until opened; quests whose start isn't known last.
        foreach (var group in offers.GroupBy(Region).OrderBy(g => g.Key == Elsewhere).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            string key = "available:" + group.Key;
            bool open = _opened.Contains(key);
            AddHeader(group.Key, group.Count(), open, realm: true, key: key);
            if (!open) continue;
            foreach (var quest in group.OrderBy(q => q.Name, StringComparer.OrdinalIgnoreCase))
            {
                var row = Row(quest.Name == _selectedOffer, () => { _selectedOffer = quest.Name; Rebuild(); });
                var name = RowLabel(quest.Name, ReadyColour);
                name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                name.ClipText = true;
                var tag = RowLabel(quest.Repeatable ? "(Repeatable)" : "", ReadyColour);
                var line = (HBoxContainer)row.GetChild(0);
                line.AddChild(name);
                line.AddChild(tag);
                _list.AddChild(row);
            }
        }
        if (offers.FirstOrDefault(q => q.Name == _selectedOffer) is { } chosen) ShowOffer(chosen);
        else ShowNothing();
        UpdateStatus(now);
    }

    /// <summary>"Near Holtburg": the town nearest the quest's start; else "Elsewhere".</summary>
    private static string Region(CatalogQuest quest)
    {
        if (quest.Coordinates is { } c && AcClient.Core.World.Map.MapCoordinates.TryParse(c, out var at)
            && AcClient.Core.World.Map.Towns.Near(at.Global.X, at.Global.Y, float.MaxValue) is { } town)
            return "Near " + town.Name;
        if (quest.Place is { } place && AcClient.Core.World.Map.Towns.All.FirstOrDefault(t => place.Contains(t.Name, StringComparison.OrdinalIgnoreCase)) is { } named)
            return "Near " + named.Name;
        return Elsewhere;
    }

    private void ShowOffer(CatalogQuest quest)
    {
        ClearPage();
        _track.Disabled = true;
        _track.Text = "Track";
        PageTitle(quest.Name);
        var where = new List<string>();
        if (quest.Place is not null) where.Add(quest.Place);
        if (quest.Coordinates is not null) where.Add(quest.Coordinates);
        if (Region(quest) is var region && region != Elsewhere) where.Add(region.ToLowerInvariant()[..1] + region[1..]);
        if (where.Count > 0) PageText("Starts at " + string.Join(", ", where), InkFaded, 13);
        if (quest.Repeatable) PageText("Repeatable.", InkFaded, 13);
        PageHeading("Description");
        PageText(quest.Info.Length > 0 ? quest.Info : "The quest list says nothing more about it.", quest.Info.Length > 0 ? InkBrown : InkFaded);
        if (quest.Steps.Count > 0)
        {
            PageHeading("How to do it");
            for (int i = 0; i < quest.Steps.Count; i++) PageText($"{i + 1}. {quest.Steps[i]}", InkBrown);
        }
        PageHeading(quest.Flags.Count == 1 ? "Quest flag" : "Quest flags");
        PageText(string.Join(", ", quest.Flags), InkFaded, 12);
        PageText("From the quest list after Oracle of Dereth by Advis Eveldan. It may be out of date, or wrong for your server.", InkFaded, 11);
    }

    /// <summary>0 for a place group, else the realm's place in <see cref="Titles.RealmOrder"/> (from 1).</summary>
    private static int RealmRank(string group) =>
        group.EndsWith(" realm", StringComparison.Ordinal) ? Array.IndexOf(Titles.RealmOrder, group[..^6]) + 2 : 0;

    private void AddHeader(string text, int count, bool open, bool realm, string? key = null)
    {
        key ??= text;
        var header = new Button
        {
            Text = $"{(open ? "–  " : "+  ")}{text}  ({count})",
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            FocusMode = FocusModeEnum.None,
            CustomMinimumSize = new Vector2(0, 22),
        };
        header.AddThemeFontOverride("font", Palette.SerifBold);
        header.AddThemeFontSizeOverride("font_size", 14);
        foreach (var state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color" })
            header.AddThemeColorOverride(state, state == "font_hover_color" ? Palette.TitleGold : HeaderColour);
        header.Pressed += () =>
        {
            var set = realm ? _opened : _collapsed;
            if (!set.Remove(key)) set.Add(key);
            Rebuild();
        };
        _list.AddChild(header);
    }

    private void AddQuestRow(QuestEntry quest, DateTimeOffset now)
    {
        var row = Row(quest.Name == _selectedQuest, () => { _selectedQuest = quest.Name; _selectedSpeaker = null; Rebuild(); });
        var colour = ColourOf(quest.StatusAt(now));
        var name = RowLabel((quest.Tracked ? "◆ " : "") + quest.Title, colour);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.ClipText = true;
        var tag = RowLabel("", colour);
        tag.HorizontalAlignment = HorizontalAlignment.Right;
        SetTag(tag, quest, now);
        _tags.Add((tag, quest));
        var line = (HBoxContainer)row.GetChild(0);
        line.AddChild(name);
        line.AddChild(tag);
        _list.AddChild(row);
    }

    private void AddSpeakerRow(string speaker, int lines)
    {
        var row = Row(speaker == _selectedSpeaker, () => { _selectedSpeaker = speaker; _selectedQuest = null; Rebuild(); });
        var name = RowLabel(speaker, Palette.Text);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var tag = RowLabel(lines == 1 ? "1 line" : $"{lines} lines", Palette.TextDim);
        var line = (HBoxContainer)row.GetChild(0);
        line.AddChild(name);
        line.AddChild(tag);
        _list.AddChild(row);
    }

    /// <summary>A clickable list row indented under its header, highlighted when selected.</summary>
    private static Button Row(bool selected, Action pressed)
    {
        var row = new Button { Flat = !selected, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 21) };
        if (selected) row.AddThemeStyleboxOverride("normal", Palette.Box(new Color(0.85f, 0.65f, 0.2f, 0.22f), new Color(0.85f, 0.65f, 0.2f, 0.5f), border: 1, radius: 2, margin: 0));
        row.Pressed += pressed;
        var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        line.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        line.OffsetLeft = 22;
        line.OffsetRight = -6;
        row.AddChild(line);
        return row;
    }

    private static Label RowLabel(string text, Color colour)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center, SizeFlagsVertical = SizeFlags.ExpandFill };
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeFontSizeOverride("font_size", 14);
        return label;
    }

    private static void SetTag(Label tag, QuestEntry quest, DateTimeOffset now) =>
        tag.Text = quest.StatusAt(now) switch
        {
            QuestStatus.Finished => "(Complete)",
            QuestStatus.Cooldown => $"({Short(quest.NextSolveAt!.Value - now)})",
            _ => quest.Solves > 0 ? "(Repeatable)" : "",
        };

    public static Color ColourOf(QuestStatus status) => status switch
    {
        QuestStatus.Finished => FinishedColour,
        QuestStatus.Cooldown => CooldownColour,
        _ => ReadyColour,
    };

    // ---- the parchment page ----

    private void ClearPage()
    {
        foreach (var child in _page.GetChildren()) { _page.RemoveChild(child); child.QueueFree(); }
    }

    private void ShowNothing()
    {
        ClearPage();
        _track.Disabled = true;
        PageText("Choose a quest above to read about it.", InkFaded);
    }

    private void ShowQuest(QuestEntry quest, DateTimeOffset now)
    {
        ClearPage();
        _track.Disabled = _journal is null && PreviewLog is null;
        _track.Text = quest.Tracked ? "Untrack" : "Track";

        PageTitle(quest.Title);
        if (Catalog?.ForFlag(quest.Name) is { } part && !part.Name.Equals(quest.Title, StringComparison.OrdinalIgnoreCase))
            PageText($"Part of {part.Name}", HeadingBrown, 13);
        if (quest.Realm is { } realmName) PageText($"{realmName} realm", HeadingBrown, 13);
        if (quest.Giver is not null || quest.Place is not null)
            PageText($"{(quest.Giver is not null ? $"From {quest.Giver}" : "Picked up")}{(quest.Place is not null ? $" in {quest.Place}" : "")}, {quest.FirstSeen.LocalDateTime:MMM d, yyyy}", InkFaded, 13);

        PageHeading("Description");
        if (quest.Notes.Count > 0)
            foreach (var note in quest.Notes) PageText($"“{note.Text}”", InkBrown);
        else if (!Titles.SaysNothing(quest.Message) && quest.Message.Trim().TrimEnd('.') != quest.Title) PageText(quest.Message.Trim(), InkBrown);
        else PageText("No words were recorded for this quest. Whoever gave it to you can tell you more.", InkFaded);

        PageHeading("Progress");
        var status = quest.StatusAt(now);
        PageText(quest.Solves switch { 0 => "Not completed yet.", 1 => "Completed once.", var n => $"Completed {n} times." }, InkBrown);
        if (quest.LastSolved is { } last) PageText($"Last completed {last.LocalDateTime:MMM d, yyyy h:mm tt}.", InkBrown);
        PageText(status switch
        {
            QuestStatus.Finished => "Finished: it can't be done again.",
            QuestStatus.Cooldown => $"Can be done again in {Long(quest.NextSolveAt!.Value - now)} ({quest.NextSolveAt.Value.LocalDateTime:MMM d, h:mm tt}).",
            _ => quest.Solves > 0 ? "Can be done again now." : "Can be done now.",
        }, ColourOnParchment(status));
        if (quest.MaxSolves > 0) PageText($"Limit: {quest.MaxSolves} {(quest.MaxSolves == 1 ? "time" : "times")}.", InkFaded, 13);
        if (quest.Cooldown > TimeSpan.Zero) PageText($"Wait between completions: {Long(quest.Cooldown)}.", InkFaded, 13);

        PageHeading("Quest flag");
        PageText(quest.Name, InkFaded, 12);
    }

    private void ShowConversation(string speaker, List<JournalLine> lines)
    {
        ClearPage();
        _track.Disabled = true;
        PageTitle(speaker);
        if (lines.Count > 0 && lines[^1].Place is { } place) PageText($"Last spoke in {place}", InkFaded, 13);
        PageHeading("What they said");
        DateTime? day = null;
        foreach (var line in lines)
        {
            var at = line.At.LocalDateTime;
            if (day != at.Date) { day = at.Date; PageText(at.ToString("dddd, MMM d"), HeadingBrown, 12); }
            PageText($"“{line.Text}”", InkBrown);
        }
    }

    private void PageTitle(string text)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeFontOverride("font", Palette.SerifBold);
        label.AddThemeFontSizeOverride("font_size", 21);
        label.AddThemeColorOverride("font_color", InkBrown);
        Plain(label);
        _page.AddChild(label);
    }

    private void PageHeading(string text)
    {
        var label = new Label { Text = text };
        label.AddThemeFontOverride("font", Palette.SerifBold);
        label.AddThemeFontSizeOverride("font_size", 16);
        label.AddThemeColorOverride("font_color", HeadingBrown);
        _page.AddChild(new Control { CustomMinimumSize = new Vector2(0, 2) });
        Plain(label);
        _page.AddChild(label);
    }

    private Label PageText(string text, Color colour, int size = 14)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(360, 0) };
        label.AddThemeFontOverride("font", Palette.Serif);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour);
        Plain(label);
        _page.AddChild(label);
        return label;
    }

    /// <summary>Ink on paper: no HUD outline or shadow.</summary>
    private static void Plain(Label label)
    {
        label.AddThemeConstantOverride("outline_size", 0);
        label.AddThemeColorOverride("font_shadow_color", Colors.Transparent);
    }

    /// <summary>The list colours are too light to read on parchment: darker versions.</summary>
    private static Color ColourOnParchment(QuestStatus status) => status switch
    {
        QuestStatus.Finished => InkFaded,
        QuestStatus.Cooldown => Color.FromHtml("#1F6B1F"),
        _ => Color.FromHtml("#8A5A00"),
    };

    private void ToggleTrack()
    {
        if (_tab == Tab.Contracts)
        {
            if (_selectedContract is { } id) Log?.SetContractTracked(id, !Log.TrackedContracts.Contains(id));
            if (_journal is null) Rebuild();
            return;
        }
        if (_selectedQuest is null || Log?.Find(_selectedQuest) is not { } quest) return;
        Log.SetTracked(quest.Name, !quest.Tracked);
        if (_journal is null) Rebuild();
    }

    private void UpdateStatus(DateTimeOffset now)
    {
        var log = Log;
        _status.Text = log is null ? ""
            : log.ServerDisabled ? "This server has quest info turned off, so only what NPCs say is kept. An admin can turn it on with: /modifybool quest_info_enabled true"
            : log.Refreshing ? "Asking the server…"
            : log.LastRefreshed is { } at ? $"Updated {Ago(now - at)}."
            : "";
    }

    // ---- times ----

    /// <summary>"2d 4h", "3h 5m", "4m 10s", "12s".</summary>
    public static string Short(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalDays >= 1 ? $"{(int)t.TotalDays}d {t.Hours}h"
            : t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m"
            : t.TotalMinutes >= 1 ? $"{t.Minutes}m {t.Seconds}s"
            : $"{t.Seconds}s";
    }

    private static string Long(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        var parts = new List<string>();
        if (t.Days > 0) parts.Add(Plural(t.Days, "day"));
        if (t.Hours > 0) parts.Add(Plural(t.Hours, "hour"));
        if (t.Minutes > 0 && t.Days == 0) parts.Add(Plural(t.Minutes, "minute"));
        if (parts.Count == 0) parts.Add(Plural(Math.Max(1, t.Seconds), "second"));
        return string.Join(", ", parts);
    }

    private static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    private static string Ago(TimeSpan t) => t.TotalSeconds < 10 ? "just now" : $"{Short(t)} ago";
}
