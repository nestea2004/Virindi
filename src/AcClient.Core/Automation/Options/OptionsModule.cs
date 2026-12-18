using AcClient.Core.Messages;
using AcClient.Core.World.Social;

namespace AcClient.Core.Automation.Options;

/// <summary>LifeTank's Options tab: the HUD and the message monitor (clsUIOptions, clsUIMsgLog).</summary>
public sealed class OptionsSettings
{
    /// <summary>chkEnableHUD: show the macro HUD panel.</summary>
    public bool EnableHUD { get; set; } = true;
    /// <summary>macroHUDposX / macroHUDposY: where the HUD panel was dragged to (negative: default place).</summary>
    public float MacroHudX { get; set; } = -1;
    public float MacroHudY { get; set; } = -1;
    /// <summary>Show the mini remote: a small panel of switches (on, buff, combat, navigate, loot, meta), after VTank's.</summary>
    public bool EnableMiniRemote { get; set; } = true;
    public float MiniRemoteX { get; set; } = -1;
    public float MiniRemoteY { get; set; } = -1;

    /// <summary>chkMonitorTells / chkMonitorPublic / chkMonitorFellowship: what the message log keeps.</summary>
    public bool MonitorTells { get; set; } = true;
    public bool MonitorPublic { get; set; } = true;
    public bool MonitorFellowship { get; set; } = true;
}

/// <summary>One line of the message log: a tell, public speech or fellowship chat heard while macroing.</summary>
public sealed record MessageLogLine(DateTime Time, MessageLogKind Kind, string Sender, string Text);

/// <summary>LifeTank's eMessageTypes (T, P, F).</summary>
public enum MessageLogKind { Tell, Public, Fellowship }

/// <summary>
/// Holds the Options tab's settings and keeps the message log (LifeTank's clsUIMsgLog): tells,
/// public chat and fellowship chat, so they can be read after a long run.
/// </summary>
public sealed class OptionsModule : BotModule<OptionsSettings>
{
    public const int MaxMessages = 300;
    private readonly List<MessageLogLine> _messages = new();
    private BotContext? _ctx;

    public override string Name => "Options";
    public override MacroState State => MacroState.Idle;
    public override int Priority => 0;

    public IReadOnlyList<MessageLogLine> Messages => _messages;

    /// <summary>A line was added to the message log.</summary>
    public event Action<MessageLogLine>? MessageLogged;

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        ctx.Host.Chat += OnChat;
    }

    private void OnChat(ChatLine line)
    {
        if (_ctx is null || line.Sender == "") return;
        if (_ctx.Host.Player?.Name is { } me && line.Sender.Equals(me, StringComparison.OrdinalIgnoreCase)) return;
        MessageLogKind? kind = ChatCategories.Of(line) switch
        {
            ChatCategory.Tell when line.Type is ChatMessageType.Tell && Settings.MonitorTells => MessageLogKind.Tell,
            ChatCategory.Speech when Settings.MonitorPublic => MessageLogKind.Public,
            ChatCategory.Fellowship when Settings.MonitorFellowship => MessageLogKind.Fellowship,
            _ => null,
        };
        if (kind is not { } k) return;
        var entry = new MessageLogLine(_ctx.Now, k, line.Sender, line.Text);
        _messages.Add(entry);
        if (_messages.Count > MaxMessages) _messages.RemoveRange(0, _messages.Count - MaxMessages);
        MessageLogged?.Invoke(entry);
    }

    /// <summary>btnClearMessageLog.</summary>
    public void ClearMessages() => _messages.Clear();
}
