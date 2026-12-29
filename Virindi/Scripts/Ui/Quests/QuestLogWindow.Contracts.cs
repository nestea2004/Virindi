using AcClient.Core.Dat;
using AcClient.Core.World;
using AcClient.Core.World.Map;
using AcClient.Core.World.Quests;
using Godot;

namespace Virindi.Ui.Quests;

/// <summary>
/// The quest log's Contracts tab (retail's contract tracker): the contracts the character holds,
/// grouped by where they stand; on the page what to do, how far it is, who gives and pays it, where
/// (each with a map button), its timers, and Abandon.
/// </summary>
public partial class QuestLogWindow
{
    private uint? _selectedContract;
    private readonly List<(Label Tag, HeldContract Held)> _contractTags = [];
    private Label? _contractTimer;
    private ContractStatus _contractShownAs;
    private Button _abandon = null!;
    private double _abandonAsked;
    private uint _abandonFor;

    /// <summary>The contracts to show without a journal (the offline preview).</summary>
    public IReadOnlyDictionary<uint, HeldContract>? PreviewContracts { get; set; }
    public IReadOnlyDictionary<uint, ContractInfo>? PreviewContractInfos { get; set; }

    /// <summary>Shows a place on the world map: global x and y, a label, and the window to open beside; gives the map's left edge.</summary>
    public Func<float, float, string, Rect2, float>? ShowOnMap { get; set; }

    private IReadOnlyDictionary<uint, HeldContract> Held => _journal?.HeldContracts ?? PreviewContracts ?? new Dictionary<uint, HeldContract>();
    private ContractInfo? InfoOf(uint id) => (_journal?.ContractInfos ?? PreviewContractInfos)?.GetValueOrDefault(id);

    /// <summary>Selects a contract and shows it on the Contracts tab.</summary>
    public void SelectContract(uint id)
    {
        _tab = Tab.Contracts;
        _selectedContract = id;
        if (Held.TryGetValue(id, out var c)) _collapsed.Remove("contracts:" + c.StatusAt(DateTimeOffset.Now, InfoOf(id)?.Needed));
        Rebuild();
    }

    private Button MakeAbandon()
    {
        _abandon = AcuiArt.LowButton(new Button { Text = "Abandon", Visible = false });
        _abandon.Pressed += () =>
        {
            if (_selectedContract is not { } id || !Held.ContainsKey(id)) return;
            if (_abandonAsked <= 0)
            {
                _abandonAsked = 5; // the second press, within this time, does it
                _abandon.Text = "Really abandon?";
                return;
            }
            ResetAbandon();
            _journal?.Abandon(id);
        };
        ResetAbandon();
        return _abandon;
    }

    private void ResetAbandon()
    {
        _abandonAsked = 0;
        _abandon.Text = "Abandon";
        _abandon.TooltipText = "Give this contract up (press twice). The quest itself isn't undone.";
    }

    private static string GroupName(ContractStatus status) => status switch
    {
        ContractStatus.ReadyToHandIn => "Ready to hand in",
        ContractStatus.InProgress => "In progress",
        ContractStatus.NotStarted => "Not started",
        ContractStatus.Waiting => "Waiting to repeat",
        _ => "Done",
    };

    public static Color ColourOf(ContractStatus status) => status switch
    {
        ContractStatus.ReadyToHandIn => new Color(0.45f, 1f, 0.45f),
        ContractStatus.InProgress => ReadyColour,
        ContractStatus.NotStarted => Palette.Text,
        ContractStatus.Waiting => CooldownColour,
        _ => FinishedColour,
    };

    public static string NameOf(uint id, ContractInfo? info) => info?.Name is { Length: > 0 } name ? name : $"Contract {id}";

    /// <summary>The short state beside a contract: "7/20", "2h 5m", "Hand in".</summary>
    public static string ShortState(HeldContract c, ContractInfo? info, DateTimeOffset now) => c.StatusAt(now, info?.Needed) switch
    {
        ContractStatus.ReadyToHandIn => "Hand in",
        ContractStatus.Waiting => Short(c.RepeatsAt!.Value - now),
        ContractStatus.InProgress when info?.Needed is { } needed => $"{c.Count}/{needed}",
        ContractStatus.InProgress when c.DoneAt is { } done && done > now => Short(done - now),
        ContractStatus.Done => "Complete",
        _ => "",
    };

    private void RebuildContracts(DateTimeOffset now)
    {
        var held = Held;
        if (held.Count == 0)
        {
            var empty = Screen.Caption("You hold no contracts. They are sold by contract brokers in the towns: use one from your pack to take it on.");
            empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _list.AddChild(empty);
            ShowNothing();
            return;
        }
        var rows = held.Values.Select(c => (Held: c, Info: InfoOf(c.Id), Status: c.StatusAt(now, InfoOf(c.Id)?.Needed))).ToList();
        if (_selectedContract is not { } picked || !held.ContainsKey(picked))
            _selectedContract = rows.OrderBy(r => r.Status).ThenBy(r => NameOf(r.Held.Id, r.Info), StringComparer.OrdinalIgnoreCase).First().Held.Id;
        foreach (var group in rows.GroupBy(r => r.Status).OrderBy(g => g.Key))
        {
            string key = "contracts:" + group.Key;
            bool open = !_collapsed.Contains(key);
            AddHeader(GroupName(group.Key), group.Count(), open, realm: false, key: key);
            if (!open) continue;
            foreach (var (c, info, status) in group.OrderBy(r => NameOf(r.Held.Id, r.Info), StringComparer.OrdinalIgnoreCase))
            {
                var row = Row(c.Id == _selectedContract, () => { _selectedContract = c.Id; Rebuild(); });
                var name = RowLabel((Log?.TrackedContracts.Contains(c.Id) == true ? "◆ " : "") + NameOf(c.Id, info), ColourOf(status));
                name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                name.ClipText = true;
                var tag = RowLabel(TagText(c, info, now), ColourOf(status));
                _contractTags.Add((tag, c));
                var line = (HBoxContainer)row.GetChild(0);
                line.AddChild(name);
                line.AddChild(tag);
                _list.AddChild(row);
            }
        }
        ShowContract(held[_selectedContract.Value], now);
    }

    private static string TagText(HeldContract c, ContractInfo? info, DateTimeOffset now) =>
        ShortState(c, info, now) is { Length: > 0 } s ? $"({s})" : "";

    private void ShowContract(HeldContract c, DateTimeOffset now)
    {
        ClearPage();
        var info = InfoOf(c.Id);
        var status = _contractShownAs = c.StatusAt(now, info?.Needed);
        bool tracked = Log?.TrackedContracts.Contains(c.Id) == true;
        _track.Disabled = Log is null;
        _track.Text = tracked ? "Untrack" : "Track";
        _abandon.Visible = true;
        if (_abandonFor != c.Id) ResetAbandon();
        _abandonFor = c.Id;

        PageTitle(NameOf(c.Id, info));
        PageHeading("What to do");
        PageText(info?.Description is { Length: > 0 } what ? what : "The game files say nothing about this contract.", info?.Description is { Length: > 0 } ? InkBrown : InkFaded);

        PageHeading("Progress");
        bool counted = false;
        if (status is ContractStatus.InProgress or ContractStatus.ReadyToHandIn && info?.Progress(c.Count) is { } progress)
        {
            PageText(progress, InkBrown, 16);
            counted = true;
        }
        if (!counted || status != ContractStatus.InProgress) PageText(status switch
        {
            ContractStatus.ReadyToHandIn => info?.EndNpc is { Length: > 0 } payer ? $"All done: go back to {payer}." : "All done: hand it in.",
            ContractStatus.InProgress => "In progress.",
            ContractStatus.NotStarted => c.Stage == HeldContract.DoneOrPendingRepeat ? "It can be done again now."
                : info?.StartNpc is { Length: > 0 } giver ? $"Not started: talk to {giver}." : "Not started.",
            ContractStatus.Waiting => "Done, and waiting to be repeated.",
            _ => "Done.",
        }, status == ContractStatus.NotStarted ? InkBrown : ColourOnParchment(status is ContractStatus.InProgress ? QuestStatus.Ready : status == ContractStatus.Done ? QuestStatus.Finished : QuestStatus.Cooldown));
        _contractTimer = PageText(TimerText(c, now), InkFaded, 13);
        _contractTimer.Visible = _contractTimer.Text.Length > 0;

        if (info is null) return;
        bool same = info.StartNpc == info.EndNpc && info.Start?.Cell == info.End?.Cell;
        if (info.StartNpc.Length > 0 || info.Start is not null) PagePlace(same ? "Starts and ends with" : "Starts with", info.StartNpc, info.Start);
        if (!same && (info.EndNpc.Length > 0 || info.End is not null)) PagePlace("Hand in to", info.EndNpc, info.End);
        if (info.Area is { } area && area.Cell != info.Start?.Cell) PagePlace("Where to go", "", area);
    }

    private static string TimerText(HeldContract c, DateTimeOffset now)
    {
        var lines = new List<string>();
        if (c.RepeatsAt is { } again && again > now) lines.Add($"Can be done again in {Long(again - now)} ({again.LocalDateTime:MMM d, h:mm tt}).");
        if (c.DoneAt is { } done && done > now) lines.Add($"Time left: {Long(done - now)}.");
        return string.Join("\n", lines);
    }

    /// <summary>A person or place of a contract: where it is, and a button that shows it on the map.</summary>
    private void PagePlace(string heading, string who, Position? at)
    {
        PageHeading(heading);
        if (at is not { } p) { PageText(who, InkBrown); return; }
        // A dungeon's rooms lie outside their landblock's square or carry a dungeon's name: no spot on the map.
        string dungeon = p.IsIndoors ? Virindi.Ui.Map.DungeonNames.For(p.Cell >> 16) : "";
        bool below = p.IsIndoors && (dungeon.Length > 0 || p.Local.X is < 0 or > 192 || p.Local.Y is < 0 or > 192);
        var coordinates = MapCoordinates.FromGlobal(p.Global);
        string where = below ? dungeon.Length > 0 ? $"In {dungeon}" : "In a dungeon"
            : coordinates + (Towns.Near(p.Global.X, p.Global.Y, 2400) is { } town ? $", near {town.Name}" : "");
        PageText(who.Length > 0 ? $"{who}\n{where}" : where, InkBrown);
        if (below || (_journal is not null && ShowOnMap is null)) return;
        var map = AcuiArt.LowButton(new Button { Text = "Show on map", FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ShrinkBegin }, 12);
        string label = who.Length > 0 ? who : _selectedContract is { } id ? NameOf(id, InfoOf(id)) : "Contract";
        map.Pressed += () => ShowOnMap?.Invoke(p.Global.X, p.Global.Y, $"{label}, {coordinates}", GetGlobalRect());
        _page.AddChild(map);
    }

    /// <summary>Each second: the counts and timers, without rebuilding the page under the mouse.</summary>
    private void TickContracts(DateTimeOffset now)
    {
        if (_abandonAsked > 0 && (_abandonAsked -= 1) <= 0) ResetAbandon();
        foreach (var (tag, c) in _contractTags) tag.Text = TagText(c, InfoOf(c.Id), now);
        if (_selectedContract is not { } id || !Held.TryGetValue(id, out var held)) return;
        if (held.StatusAt(now, InfoOf(id)?.Needed) != _contractShownAs) { Rebuild(); return; }
        if (_contractTimer is null) return;
        _contractTimer.Text = TimerText(held, now);
        _contractTimer.Visible = _contractTimer.Text.Length > 0;
    }
}
