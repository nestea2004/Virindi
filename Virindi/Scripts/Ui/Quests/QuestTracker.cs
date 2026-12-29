using AcClient.Core.World.Quests;
using Godot;

namespace Virindi.Ui.Quests;

/// <summary>
/// WoW's on-screen quest tracker: the quests marked Track in the quest log, under the minimap,
/// each with its state ("Can be done now", "Again in 2h 5m", "Complete"). Click a title to open
/// it in the log. Hidden when nothing is tracked.
/// </summary>
public partial class QuestTracker : VBoxContainer
{
    public const float Width = 230;
    private const int MaxShown = 6;

    private readonly QuestJournal? _journal;
    private double _tick;
    private string _shown = "";

    /// <summary>Opens a quest in the log (set by the HUD).</summary>
    public Action<string>? OpenQuest { get; set; }

    /// <summary>Opens a contract in the log (set by the HUD).</summary>
    public Action<uint>? OpenContract { get; set; }

    public IReadOnlyDictionary<uint, HeldContract>? PreviewContracts { get; set; }
    public IReadOnlyDictionary<uint, AcClient.Core.Dat.ContractInfo>? PreviewContractInfos { get; set; }

    /// <summary>The log to show without a journal (the offline preview).</summary>
    public QuestLog? PreviewLog { get; set; }

    private QuestLog? Log => _journal?.Log ?? PreviewLog;

    public QuestTracker(QuestJournal? journal)
    {
        _journal = journal;
        Name = "QuestTracker";
        CustomMinimumSize = new Vector2(Width, 0);
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeConstantOverride("separation", 1);
    }

    public override void _Ready()
    {
        if (_journal is not null) _journal.Changed += Rebuild;
        Rebuild();
    }

    public override void _ExitTree()
    {
        if (_journal is not null) _journal.Changed -= Rebuild;
    }

    public override void _Process(double delta)
    {
        if ((_tick -= delta) > 0) return;
        _tick = 1;
        Rebuild();
    }

    private void Rebuild()
    {
        var now = DateTimeOffset.Now;
        var tracked = Log?.Quests.Where(q => q.Tracked).OrderBy(q => q.StatusAt(now)).ThenBy(q => q.NextSolveAt ?? DateTimeOffset.MinValue).Take(MaxShown).ToList() ?? [];
        // Rebuilt only when what it says changes (a click is not lost to a rebuild under the mouse).
        var held = _journal?.HeldContracts ?? PreviewContracts;
        var infos = _journal?.ContractInfos ?? PreviewContractInfos;
        var contracts = (Log?.TrackedContracts ?? new HashSet<uint>()).Where(id => held?.ContainsKey(id) == true)
            .Select(id => (Held: held![id], Info: infos?.GetValueOrDefault(id)))
            .Select(c => (c.Held, c.Info, Status: c.Held.StatusAt(now, c.Info?.Needed)))
            .OrderBy(c => c.Status).ThenBy(c => c.Held.Id).Take(MaxShown).ToList();
        string shown = string.Join("|", contracts.Select(c => $"{c.Held.Id}/{c.Status}/{QuestLogWindow.ShortState(c.Held, c.Info, now)}")) + "||" + string.Join("|", tracked.Select(q => $"{q.Title}/{q.StatusAt(now)}/{(q.NextSolveAt is { } n ? QuestLogWindow.Short(n - now) : "")}"));
        bool any = tracked.Count + contracts.Count > 0;
        if (shown == _shown && GetChildCount() > 0 == any) return;
        _shown = shown;
        foreach (var child in GetChildren()) { RemoveChild(child); child.QueueFree(); }
        Visible = any;
        if (!Visible) return;

        if (contracts.Count > 0) AddChild(Line("Contracts", Palette.TitleGold, 14, bold: true));
        foreach (var (c, info, status) in contracts)
        {
            uint id = c.Id;
            AddChild(Link(QuestLogWindow.NameOf(id, info), QuestLogWindow.ColourOf(status), () => OpenContract?.Invoke(id)));
            AddChild(Line(status switch
            {
                ContractStatus.ReadyToHandIn => info?.EndNpc is { Length: > 0 } npc ? $"- Hand in to {npc}" : "- Hand it in",
                ContractStatus.InProgress => info?.Progress(c.Count) is { } p ? $"- {p}" : "- In progress",
                ContractStatus.Waiting => $"- Again in {QuestLogWindow.ShortState(c, info, now)}",
                ContractStatus.Done => "- Complete",
                _ => info?.StartNpc is { Length: > 0 } giver ? $"- Talk to {giver}" : "- Not started",
            }, Palette.Ink, 13));
        }
        if (tracked.Count == 0) return;
        var header = Line("Quests", Palette.TitleGold, 14, bold: true);
        AddChild(header);
        foreach (var quest in tracked)
        {
            var status = quest.StatusAt(now);
            string name = quest.Name;
            AddChild(Link(quest.Title, QuestLogWindow.ColourOf(status), () => OpenQuest?.Invoke(name)));
            AddChild(Line(status switch
            {
                QuestStatus.Finished => "- Complete",
                QuestStatus.Cooldown => $"- Again in {QuestLogWindow.Short(quest.NextSolveAt!.Value - now)}",
                _ => quest.Solves > 0 ? "- Can be done again now" : "- Can be done now",
            }, Palette.Ink, 13));
        }
    }

    private static Button Link(string text, Color colour, Action open)
    {
        var title = new Button
        {
            Text = text, Flat = true, FocusMode = FocusModeEnum.None, Alignment = HorizontalAlignment.Right,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, CustomMinimumSize = new Vector2(Width, 18), TooltipText = "Open in the quest log (L)",
        };
        title.AddThemeFontSizeOverride("font_size", 14);
        foreach (var state in new[] { "font_color", "font_pressed_color", "font_focus_color" })
            title.AddThemeColorOverride(state, colour);
        title.AddThemeColorOverride("font_hover_color", Palette.Ink);
        title.AddThemeConstantOverride("outline_size", 3);
        title.AddThemeColorOverride("font_outline_color", Colors.Black);
        title.Pressed += open;
        return title;
    }

    private static Label Line(string text, Color colour, int size, bool bold = false)
    {
        var label = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Right, MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(Width, 0) };
        if (bold) label.AddThemeFontOverride("font", Palette.SerifBold);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeConstantOverride("outline_size", 3);
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        return label;
    }
}
