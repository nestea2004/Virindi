using AcClient.Core.Automation.FellowCommands;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// LifeTank's fellowship options (Macro tab: Auto-Fellow, the waiting list) and the auto-responses
/// to tells (opt-in: an away message and keyword answers).
/// </summary>
public partial class FellowshipPage : LifeTankPage
{
    public override string Title => "Fellowship";
    public override int Order => 60;

    private FellowCommandModule Fellow => Engine.Module<FellowCommandModule>();
    private AutoResponseModule Responses => Engine.Module<AutoResponseModule>();

    private VBoxContainer _list = null!, _rules = null!;
    private Label _fellowship = null!;
    private bool _listDirty = true;

    protected override void Build(Control content)
    {
        var column = SocialPageKit.Column(content);
        Fellow.List.Changed += () => _listDirty = true;

        column.AddChild(MenuKit.Heading("Auto-Fellow"));
        column.AddChild(MenuKit.Check("Recruit players who tell me the password (while the macro runs)", Fellow.Settings.EnableAutoFellow, on => { Fellow.Settings.EnableAutoFellow = on; Changed(); }));
        column.AddChild(SocialPageKit.Field("Password", Fellow.Settings.FellowPassword, t => { Fellow.Settings.FellowPassword = t.Trim(); Changed(); }, 200, "xp"));
        column.AddChild(MenuKit.Check("Keep a waiting list when the fellowship is full (tell \"list\" / \"remove\", \"!crash\" in /f)", Fellow.Settings.AutoFellowList, on => { Fellow.Settings.AutoFellowList = on; Changed(); }));
        column.AddChild(SocialPageKit.Number("Recruit range", Fellow.Settings.MaxRecruitRange, 1, 100, 1, v => { Fellow.Settings.MaxRecruitRange = (float)v; Changed(); }, " m"));
        column.AddChild(MenuKit.Check("Answer fellows who tell me \"heal\", \"stam\", \"mana\" or \"buffs\"", Fellow.Settings.AnswerRequests, on => { Fellow.Settings.AnswerRequests = on; Changed(); }));
        column.AddChild(_fellowship = MenuKit.Text("", MenuKit.Muted));

        column.AddChild(MenuKit.Heading("Waiting list"));
        var add = SocialPageKit.Row();
        var name = MenuKit.Field("Player name", 240);
        add.AddChild(name);
        add.AddChild(MenuKit.Button("Add", () => { if (name.Text.Trim() != "") { Fellow.List.Add(name.Text.Trim()); name.Text = ""; } }));
        add.AddChild(MenuKit.Button("Clear", () => Fellow.List.Clear()));
        column.AddChild(add);
        _list = new VBoxContainer();
        _list.AddThemeConstantOverride("separation", 4);
        column.AddChild(_list);

        column.AddChild(MenuKit.Heading("Auto-response"));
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
        column.AddChild(MenuKit.Button("Add rule", () => { Responses.Settings.Rules.Add(new AutoResponseRule()); Changed(); BuildRules(); }));
        BuildRules();
        Refresh();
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

    private void BuildList()
    {
        _listDirty = false;
        foreach (var child in _list.GetChildren()) child.QueueFree();
        var names = Fellow.List.Names;
        if (names.Count == 0) { _list.AddChild(MenuKit.Text("Nobody is waiting.", MenuKit.Muted)); return; }
        for (int i = 0; i < names.Count; i++)
        {
            int index = i;
            var row = SocialPageKit.Row(8);
            row.AddChild(new Label { Text = $"{i + 1}.", CustomMinimumSize = new Vector2(28, 0) });
            row.AddChild(new Label { Text = names[i], CustomMinimumSize = new Vector2(240, 0) });
            row.AddChild(MenuKit.Button("Up", () => Fellow.List.Move(index, -1), 60, low: true));
            row.AddChild(MenuKit.Button("Down", () => Fellow.List.Move(index, 1), 60, low: true));
            row.AddChild(MenuKit.Button("Remove", () => Fellow.List.Remove(names[index]), 80, low: true));
            _list.AddChild(row);
        }
    }

    public override void Refresh()
    {
        if (_listDirty) BuildList();
        var f = Engine.Host.SocialFellowship;
        string pending = Fellow.PendingRecruit is { } p ? $"  Recruiting {p}..." : "";
        _fellowship.Text = (f is null ? "You are not in a fellowship." : $"Fellowship \"{f.Name}\": {f.Members.Count} of {FellowList.MaxFellows} — {string.Join(", ", f.Members.Select(m => m.Name))}") + pending;
    }
}
