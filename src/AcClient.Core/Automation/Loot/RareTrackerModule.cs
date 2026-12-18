using System.Text.RegularExpressions;
using AcClient.Core.Messages;

namespace AcClient.Core.Automation.Loot;

/// <summary>One rare someone found.</summary>
public sealed class RareFind
{
    public DateTime Time { get; set; }
    public string Finder { get; set; } = "";
    public string Item { get; set; } = "";
    public bool Mine { get; set; }
}

public sealed class RareTrackerSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Also note rares found by other players nearby.</summary>
    public bool TrackOthers { get; set; } = true;
    /// <summary>The rares noticed, newest last (at most 200 kept).</summary>
    public List<RareFind> Found { get; set; } = new();
}

/// <summary>
/// LifeTank's rare tracker (clsLoot.OnRareFound / clsRareTracker): notices "X has discovered the Y!"
/// and keeps a list of the rares found, even while the macro is stopped. LifeTank uploaded them to a
/// rare-tracking website; this keeps them in the character's profile instead and sends nothing anywhere.
/// </summary>
public sealed class RareTrackerModule : BotModule<RareTrackerSettings>
{
    public override string Name => "RareTracker";
    public override MacroState State => MacroState.Idle;
    public override int Priority => 0;
    public override bool RunsWhenStopped => true;

    private const int Kept = 200;
    private static readonly Regex Discovered = new(@"^(.+?) has discovered the (.+?)!?\s*$", RegexOptions.Compiled);
    private BotContext _ctx = null!;

    /// <summary>A rare was noticed.</summary>
    public event Action<RareFind>? RareFound;

    public int MineCount => Settings.Found.Count(f => f.Mine);

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        ctx.Host.Chat += OnChat;
    }

    private void OnChat(ChatLine line)
    {
        if (!Settings.Enabled) return;
        var m = Discovered.Match(line.Text.Trim());
        if (!m.Success) return;
        string finder = m.Groups[1].Value.Trim(), item = m.Groups[2].Value.Trim();
        bool mine = string.Equals(finder, _ctx.Host.Player?.Name, StringComparison.OrdinalIgnoreCase);
        if (!mine && !Settings.TrackOthers) return;
        var find = new RareFind { Time = _ctx.Now, Finder = finder, Item = item, Mine = mine };
        Settings.Found.Add(find);
        if (Settings.Found.Count > Kept) Settings.Found.RemoveRange(0, Settings.Found.Count - Kept);
        _ctx.Log(this, mine ? $"You found a rare: {item}!" : $"{finder} found a rare: {item}", mine ? BotLogLevel.Action : BotLogLevel.Info);
        RareFound?.Invoke(find);
    }
}
