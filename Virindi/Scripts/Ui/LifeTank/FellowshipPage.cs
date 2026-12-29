using AcClient.Core.Automation.FellowCommands;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>LifeTank's Auto-Fellow: who is recruited, and the waiting list for a full fellowship.</summary>
public partial class FellowshipPage : LifeTankPage
{
    public override string Title => "Recruiting";
    public override string Tab => "Fellows";
    public override int Order => 61;

    private FellowCommandModule Fellow => Engine.Module<FellowCommandModule>();

    private VBoxContainer _list = null!;
    private Label _fellowship = null!;
    private bool _listDirty = true;

    protected override void Build(Control content)
    {
        var column = SocialPageKit.Column(content);
        Fellow.List.Changed += () => _listDirty = true;
        _listDirty = true; // a rebuild starts with an empty list

        column.AddChild(MenuKit.Heading("Auto-Fellow"));
        column.AddChild(MenuKit.Check("Recruit players who tell me the password (while the macro runs)", Fellow.Settings.EnableAutoFellow, on => { Fellow.Settings.EnableAutoFellow = on; Changed(); }));
        column.AddChild(SocialPageKit.Field("Password", Fellow.Settings.FellowPassword, t => { Fellow.Settings.FellowPassword = t.Trim(); Changed(); }, 200, "xp"));
        column.AddChild(MenuKit.Check("Keep a waiting list when the fellowship is full (they tell \"list\" or \"remove\")", Fellow.Settings.AutoFellowList, on => { Fellow.Settings.AutoFellowList = on; Changed(); }));
        column.AddChild(SocialPageKit.Number("Recruit range", Fellow.Settings.MaxRecruitRange, 1, 100, 1, v => { Fellow.Settings.MaxRecruitRange = (float)v; Changed(); }, " m"));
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

        Refresh();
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
