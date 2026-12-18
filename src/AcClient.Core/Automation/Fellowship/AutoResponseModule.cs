using System.Text.RegularExpressions;
using AcClient.Core.Messages;
using AcClient.Core.World;

namespace AcClient.Core.Automation.FellowCommands;

/// <summary>
/// One keyword rule (LifeTank's AutoResponse.xml entry, clsARObj): when a tell matches one of the
/// comma-separated <see cref="Regex"/> patterns, answer <see cref="Response"/> after
/// <see cref="Delay"/> seconds, <see cref="Repeat"/> times. The response may use [numbers] (the
/// first number in the tell), [repeat] (what follows the last ':'), [date] (the weekday) and [name].
/// </summary>
public sealed class AutoResponseRule
{
    public string Regex { get; set; } = "";
    public string Response { get; set; } = "";
    public double Delay { get; set; } = 3;
    public int Repeat { get; set; } = 1;
}

/// <summary>The auto-response options. Off by default: nothing is sent unless the player turns it on.</summary>
public sealed class AutoResponseSettings
{
    /// <summary>chkEnableAutoResponse: answer tells that match a keyword rule.</summary>
    public bool EnableAutoResponse { get; set; }
    /// <summary>Answer every other tell with <see cref="AwayMessage"/>.</summary>
    public bool EnableAwayMessage { get; set; }
    public string AwayMessage { get; set; } = "I'm away from the keyboard right now, I'll answer when I'm back.";
    /// <summary>Only answer while the macro runs.</summary>
    public bool OnlyWhileRunning { get; set; } = true;
    /// <summary>TALK_DELAY: a rule (or the away message, per sender) is used at most once in this many seconds.</summary>
    public double CooldownSeconds { get; set; } = 180;
    public List<AutoResponseRule> Rules { get; set; } = new()
    {
        new() { Regex = "\\bhi\\b,\\bhello\\b,\\bhey\\b", Response = "Hi [name]!", Delay = 4 },
        new() { Regex = "\\bafk\\b,are you there", Response = "Busy hunting, sorry.", Delay = 5 },
    };
}

/// <summary>
/// LifeTank's clsAutoResponse, as a plain answering machine: keyword replies and an away message
/// for tells from players. Opt-in; at most one answer is in flight at a time and each rule rests
/// for <see cref="AutoResponseSettings.CooldownSeconds"/> after use. Key-press actions ({...})
/// and emotes are not ported.
/// </summary>
public sealed class AutoResponseModule : BotModule<AutoResponseSettings>
{
    private BotContext? _ctx;
    private Talk? _talk;
    private readonly Dictionary<int, DateTime> _ruleUsed = new();
    private readonly Dictionary<string, DateTime> _awaySent = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Talk
    {
        public required string To;
        public required string Text;
        public required double Delay;
        public int Left;
        public DateTime At;
    }

    public override string Name => "AutoResponse";
    public override MacroState State => MacroState.Idle;
    public override int Priority => 0;
    public override bool RunsWhenStopped => true;

    /// <summary>True while an answer waits to be sent (isTalking).</summary>
    public bool Talking => _talk is not null;

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        ctx.Host.Chat += OnChat;
    }

    private void OnChat(ChatLine line)
    {
        if (_ctx is not { } ctx || line.Type != ChatMessageType.Tell || line.Sender == "") return;
        if (ctx.Host.Player?.Name is { } me && line.Sender.Equals(me, StringComparison.OrdinalIgnoreCase)) return;
        if (line.SenderGuid is { } g && !new WorldObject(g).IsPlayer) return;
        Heard(ctx, line.Sender, line.Text);
    }

    /// <summary>A tell from <paramref name="sender"/> (spamAutoResponse); public for "/lt ar: text".</summary>
    public void Heard(BotContext ctx, string sender, string text)
    {
        var s = Settings;
        if (!s.EnableAutoResponse && !s.EnableAwayMessage) return;
        if (s.OnlyWhileRunning && !ctx.Engine.Running) return;
        if (_talk is not null) return; // already talking
        if (ctx.TryModule<FellowCommandModule>() is { } fellow && fellow.IsCommand(text)) return;

        var now = ctx.Now;
        var cooldown = TimeSpan.FromSeconds(Math.Max(0, s.CooldownSeconds));
        if (s.EnableAutoResponse && Match(text) is { } index && (!_ruleUsed.TryGetValue(index, out var used) || now - used >= cooldown))
        {
            var rule = s.Rules[index];
            string reply = Expand(rule.Response, text, sender);
            _ruleUsed[index] = now;
            if (reply.Trim() == "") return;
            _talk = new Talk { To = sender, Text = reply, Delay = Math.Max(0, rule.Delay), Left = Math.Max(1, rule.Repeat), At = now + TimeSpan.FromSeconds(Math.Max(0, rule.Delay)) };
            ctx.Log(this, $"Answering {sender} in {rule.Delay:0}s: {reply}");
            return;
        }
        if (s.EnableAwayMessage && s.AwayMessage.Trim() != "" && (!_awaySent.TryGetValue(sender, out var sent) || now - sent >= cooldown))
        {
            _awaySent[sender] = now;
            _talk = new Talk { To = sender, Text = s.AwayMessage.Trim(), Delay = 2, Left = 1, At = now + TimeSpan.FromSeconds(2) };
        }
    }

    /// <summary>The index of the first rule whose patterns match (arParseString), or null.</summary>
    public int? Match(string text)
    {
        for (int i = 0; i < Settings.Rules.Count; i++)
            foreach (var pattern in Settings.Rules[i].Regex.Split(','))
            {
                if (pattern.Trim() == "") continue;
                try
                {
                    if (System.Text.RegularExpressions.Regex.IsMatch(text, pattern.Trim(), RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50))) return i;
                }
                catch (ArgumentException) { /* a bad pattern never matches */ }
                catch (RegexMatchTimeoutException) { }
            }
        return null;
    }

    /// <summary>arParseComplex: fills in the [tags] of a response.</summary>
    public static string Expand(string response, string heard, string sender, DateTime? today = null)
    {
        string result = response;
        if (result.Contains("[numbers]", StringComparison.OrdinalIgnoreCase))
        {
            var m = System.Text.RegularExpressions.Regex.Match(heard, "\\d+");
            result = Replace(result, "[numbers]", m.Success ? m.Value : "");
        }
        if (result.Contains("[repeat]", StringComparison.OrdinalIgnoreCase))
            result = Replace(result, "[repeat]", heard[(heard.LastIndexOf(':') + 1)..].Trim().ToLowerInvariant());
        if (result.Contains("[date]", StringComparison.OrdinalIgnoreCase))
            result = Replace(result, "[date]", (today ?? DateTime.Now).DayOfWeek.ToString());
        return Replace(result, "[name]", sender);
    }

    private static string Replace(string s, string tag, string value) => s.Replace(tag, value, StringComparison.OrdinalIgnoreCase);

    public override void Background(BotContext ctx)
    {
        if (_talk is not { } t || ctx.Now < t.At) return;
        ctx.Host.Tell(t.To, t.Text);
        if (--t.Left <= 0) _talk = null;
        else t.At = ctx.Now + TimeSpan.FromSeconds(t.Delay);
    }
}
