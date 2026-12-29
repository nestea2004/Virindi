using System.Globalization;
using System.Text.RegularExpressions;

namespace AcClient.Core.Automation.MagTools.Macros;

public sealed class AutoConfirmSettings
{
    /// <summary>Say yes to a craft (tinkering, cooking, ...) when its chance is at least <see cref="MinimumPercent"/>.</summary>
    public bool AutoYesOnCraft { get; set; }
    public double MinimumPercent { get; set; } = 100;
}

/// <summary>
/// Answers the server's "you have a N percent chance to succeed" confirmation for crafts with
/// yes when the chance is high enough (after Mag-Tools by Mag-nus, which clicked Yes at 100%).
/// Other modules can expect a confirmation they caused (<see cref="Expect"/>), e.g. carving a
/// heart, and have it answered yes for a few seconds.
/// </summary>
public sealed partial class AutoConfirmModule : MagToolsFeature<AutoConfirmSettings>, IMagToolsSwitch
{
    public string SwitchGroup => "Macros";
    public string SwitchLabel => "Auto yes on crafts";
    public string SwitchHelp => "Say yes to a craft when its chance is high enough";
    public bool SwitchOn { get => Settings.AutoYesOnCraft; set => Settings.AutoYesOnCraft = value; }

    public override string Name => "MagAutoConfirm";

    [GeneratedRegex(@"^You determine that you have an? (?<percent>[\d.,]+) percent chance to succeed\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex ChanceText();

    private DateTime _expectUntil;
    private BotContext? _ctx;

    /// <summary>The last confirmation and what was done about it, for the page.</summary>
    public string LastAnswer { get; private set; } = "";

    /// <summary>The chance a craft confirmation's text gives, or null when the text isn't one.</summary>
    public static double? ChanceOf(string text)
    {
        var m = ChanceText().Match(text.Trim());
        return m.Success && double.TryParse(m.Groups["percent"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : null;
    }

    /// <summary>Answers the next confirmation yes, whatever it is, if it comes within <paramref name="window"/>.</summary>
    public void Expect(TimeSpan window)
    {
        if (_ctx is { } ctx) _expectUntil = ctx.Now + window;
    }

    private ConfirmationRequest? _unanswered;

    // Meta preparation is separate from crafts: it applies once, to a YesNo dialog only.
    internal Func<bool?>? PreparedYesNo { get; set; }

    /// <summary>"/mt click yes|no|ok": answers the last confirmation left for the player.</summary>
    public bool Click(BotContext ctx, string answer)
    {
        if (_unanswered is not { } request) return false;
        _unanswered = null;
        bool yes = answer is "yes" or "ok" or "y";
        ctx.Host.MagAnswerConfirmation(request, yes);
        LastAnswer = $"{(yes ? "Yes" : "No")} (/mt click): \"{request.Text}\"";
        ctx.Log(this, LastAnswer, BotLogLevel.Action);
        return true;
    }

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        if (ctx.Host is GameClientBotHost real) real.MagClickHandler = answer => Click(ctx, answer);
        ctx.Host.MagConfirmationRequested += request =>
        {
            _unanswered = request;
            if (request.Kind == ConfirmationKind.YesNo && PreparedYesNo is { } prepared)
            {
                PreparedYesNo = null;
                if (prepared() is { } yes)
                {
                    Answer(ctx, request, "/ub prepclick", yes);
                    return;
                }
            }
            if (ctx.Now < _expectUntil)
            {
                _expectUntil = DateTime.MinValue;
                Answer(ctx, request, "expected after an inventory action");
                return;
            }
            if (!Settings.AutoYesOnCraft || request.Kind != ConfirmationKind.Craft) return;
            if (ChanceOf(request.Text) is { } chance && chance >= Settings.MinimumPercent)
                Answer(ctx, request, $"{chance:0.#}% chance");
            else LastAnswer = $"Left for you: \"{request.Text}\"";
        };
    }

    private void Answer(BotContext ctx, ConfirmationRequest request, string why, bool yes = true)
    {
        if (ReferenceEquals(_unanswered, request)) _unanswered = null;
        ctx.Host.MagAnswerConfirmation(request, yes);
        LastAnswer = $"{(yes ? "Yes" : "No")} ({why}): \"{request.Text}\"";
        ctx.Log(this, LastAnswer, BotLogLevel.Action);
    }
}
