using AcClient.Core.Automation.FellowCommands;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>The auto-responses to tells (opt-in): keyword answers and an away message.</summary>
public partial class AutoReplyPage : LifeTankPage
{
    public override string Title => "Auto-reply";
    public override string Tab => "Fellows";
    public override int Order => 62;

    private AutoResponseModule Responses => Engine.Module<AutoResponseModule>();
    private VBoxContainer _rules = null!;

    protected override void Build(Control content)
    {
        var column = SocialPageKit.Column(content);
        column.AddChild(MenuKit.Heading("Answer tells"));
        var r = Responses.Settings;
        column.AddChild(MenuKit.Text("Answers tells from players. Nothing is sent unless one of these is on.", MenuKit.Muted));
        column.AddChild(MenuKit.Check("Answer tells that match a keyword rule", r.EnableAutoResponse, on => { Responses.Settings.EnableAutoResponse = on; Changed(); }));
        column.AddChild(MenuKit.Check("Answer other tells with an away message", r.EnableAwayMessage, on => { Responses.Settings.EnableAwayMessage = on; Changed(); }));
        column.AddChild(SocialPageKit.Field("Away message", r.AwayMessage, t => { Responses.Settings.AwayMessage = t; Changed(); }, 560));
        column.AddChild(MenuKit.Check("Only while the macro runs", r.OnlyWhileRunning, on => { Responses.Settings.OnlyWhileRunning = on; Changed(); }));
        column.AddChild(SocialPageKit.Number("Use each answer at most every", r.CooldownSeconds, 10, 3600, 10, v => { Responses.Settings.CooldownSeconds = v; Changed(); }, " s"));
        column.AddChild(MenuKit.Text("Keyword rules: patterns are comma-separated regular expressions; the answer may use [name], [numbers], [repeat], [date].", MenuKit.Muted));
        _rules = new VBoxContainer();
        _rules.AddThemeConstantOverride("separation", 4);
        column.AddChild(_rules);
        column.AddChild(MenuKit.Button("Add rule", () => { Responses.Settings.Rules.Add(new AutoResponseRule()); Changed(); BuildRules(); }).Also(b => b.SizeFlagsHorizontal = SizeFlags.ShrinkBegin));
        BuildRules();
    }

    private void BuildRules()
    {
        foreach (var child in _rules.GetChildren()) child.QueueFree();
        var rules = Responses.Settings.Rules;
        for (int i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            var row = SocialPageKit.Row(8);
            var pattern = MenuKit.Field("hi,hello", 250);
            pattern.Text = rule.Regex;
            pattern.TextChanged += t => { rule.Regex = t; };
            pattern.FocusExited += Changed;
            var answer = MenuKit.Field("Answer", 330);
            answer.Text = rule.Response;
            answer.TextChanged += t => { rule.Response = t; };
            answer.FocusExited += Changed;
            var delay = new SpinBox { MinValue = 0, MaxValue = 120, Step = 1, Value = rule.Delay, Suffix = "s", CustomMinimumSize = new Vector2(84, MenuKit.ButtonHeight), TooltipText = "Wait before answering" };
            delay.ValueChanged += v => { rule.Delay = v; Changed(); };
            row.AddChild(pattern);
            row.AddChild(answer);
            row.AddChild(delay);
            row.AddChild(MenuKit.Button("Remove", () => { Responses.Settings.Rules.Remove(rule); Changed(); BuildRules(); }, 80));
            _rules.AddChild(row);
        }
    }
}
