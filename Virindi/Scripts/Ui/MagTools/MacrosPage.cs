using AcClient.Core.Automation.MagTools.Macros;
using Godot;
using Virindi.Ui.LifeTank;
using Virindi.Ui.Options;

namespace Virindi.Ui.MagTools;

/// <summary>
/// The Macros page: lines run at login and on a clock, the idle inventory chores, the craft
/// confirmation, log out on death and one touch heal (after Mag-Tools by Mag-nus).
/// </summary>
public partial class MacrosPage : MagToolsPage
{
    public override string Title => "Macros";
    public override int Order => 80;

    private LoginActionsModule _login = null!;
    private PeriodicCommandsModule _periodic = null!;
    private IdleActionsModule _idle = null!;
    private AutoConfirmModule _confirm = null!;
    private LogOutOnDeathModule _death = null!;
    private OneTouchHealModule _heal = null!;
    private Label _idleLast = null!, _confirmLast = null!, _healLast = null!;
    private bool _hooked;

    protected override void Build(Control content)
    {
        _login = Engine.Module<LoginActionsModule>();
        _periodic = Engine.Module<PeriodicCommandsModule>();
        _idle = Engine.Module<IdleActionsModule>();
        _confirm = Engine.Module<AutoConfirmModule>();
        _death = Engine.Module<LogOutOnDeathModule>();
        _heal = Engine.Module<OneTouchHealModule>();
        if (!_hooked)
        {
            _hooked = true;
            // "Open main pack on login": the inventory window, as the I key opens it.
            _login.OpenMainPackRequested += () => Callable.From(OpenMainPack).CallDeferred();
        }
        if (MagToolsPreview.Active && _login.Settings.OnLogin.Count == 0) Sample();

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        content.AddChild(scroll);
        var columns = LootKit.Row(24);
        columns.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(columns);
        var left = LootKit.Column(6);
        var right = LootKit.Column(6);
        columns.AddChild(left);
        columns.AddChild(right);

        // ---- login
        var l = _login.Settings;
        left.AddChild(MenuKit.Heading("Login"));
        left.AddChild(MenuKit.Check("Run these when this character logs in", l.Enabled, v => { l.Enabled = v; Changed(); }));
        left.AddChild(MenuKit.Text("As the character appears:", MenuKit.Muted));
        left.AddChild(LineList(l.OnLogin, "e.g. /f Hello, @hom, /mt jump", 84));
        left.AddChild(MenuKit.Text("Once the world has loaded:", MenuKit.Muted));
        left.AddChild(LineList(l.OnLoginComplete, "e.g. /vt meta load Farming", 84));
        left.AddChild(LootKit.Number("Loaded after (s)", l.LoginCompleteSeconds, 0, 120, v => { l.LoginCompleteSeconds = v; Changed(); }));
        left.AddChild(LootKit.Number("Seconds between lines", l.SecondsBetween, 0, 30, v => { l.SecondsBetween = v; Changed(); }));
        left.AddChild(MenuKit.Check("Open the main pack on login", l.OpenMainPackOnLogin, v => { l.OpenMainPackOnLogin = v; Changed(); }));

        // ---- periodic
        var p = _periodic.Settings;
        left.AddChild(MenuKit.Heading("Periodic commands"));
        left.AddChild(MenuKit.Check("Run lines on a clock while logged in", p.Enabled, v => { p.Enabled = v; Changed(); }));
        left.AddChild(PeriodicList(p));

        // ---- idle chores
        var i = _idle.Settings;
        right.AddChild(MenuKit.Heading("When idle"));
        right.AddChild(MenuKit.Text("In peace stance, with the macro idle:", MenuKit.Muted));
        right.AddChild(MenuKit.Check("Reveal Coalesced Aetheria", i.RevealAetheria, v => { i.RevealAetheria = v; Changed(); }));
        right.AddChild(MenuKit.Check("Carve hearts (lockpick trained)", i.CarveHearts, v => { i.CarveHearts = v; Changed(); }));
        right.AddChild(MenuKit.Check("Mend shattered keys (lockpick trained)", i.FixShatteredKeys, v => { i.FixShatteredKeys = v; Changed(); }));
        right.AddChild(MenuKit.Check("Put legendary keys on a keyring", i.RingKeys, v => { i.RingKeys = v; Changed(); }));
        right.AddChild(MenuKit.Check("Take keys off it near a chest", i.DeringKeys, v => { i.DeringKeys = v; Changed(); }));
        right.AddChild(_idleLast = MenuKit.Text("", MenuKit.Muted));

        // ---- crafting
        var c = _confirm.Settings;
        right.AddChild(MenuKit.Heading("Crafting"));
        right.AddChild(MenuKit.Check("Say yes to a craft's chance", c.AutoYesOnCraft, v => { c.AutoYesOnCraft = v; Changed(); }));
        right.AddChild(LootKit.Indented(LootKit.Number("At or above (%)", c.MinimumPercent, 1, 100, v => { c.MinimumPercent = v; Changed(); }, 126)));
        right.AddChild(_confirmLast = MenuKit.Text("", MenuKit.Muted));

        // ---- safety and healing
        right.AddChild(MenuKit.Heading("Death and healing"));
        right.AddChild(MenuKit.Check("Log out when I die (macro on or off)", _death.Settings.Enabled, v => { _death.Settings.Enabled = v; Changed(); }));
        right.AddChild(MenuKit.Check("One touch heal", _heal.Settings.Enabled, v => { _heal.Settings.Enabled = v; Changed(); }));
        var healRow = LootKit.Row();
        healRow.AddChild(MenuKit.Button("Heal now", () => _heal.Heal(Engine.Context)));
        healRow.AddChild(_healLast = MenuKit.Text("", MenuKit.Muted));
        right.AddChild(LootKit.Indented(healRow));
        Refresh();
    }

    public override void Refresh()
    {
        if (_idleLast is null) return;
        _idleLast.Text = _idle.LastAction.Length > 0 ? "Last: " + _idle.LastAction : "";
        _confirmLast.Text = _confirm.LastAnswer;
        _healLast.Text = _heal.LastResult;
    }

    private void OpenMainPack()
    {
        Input.ParseInputEvent(new InputEventAction { Action = GameAction.OpenInventory, Pressed = true });
        Input.ParseInputEvent(new InputEventAction { Action = GameAction.OpenInventory, Pressed = false });
    }

    /// <summary>A list of chat lines with a remove button each, and a field to add one.</summary>
    private Control LineList(List<string> lines, string placeholder, float height)
    {
        var column = LootKit.Column(4);
        var (box, rows) = LootKit.List(height);
        box.CustomMinimumSize = new Vector2(380, height);
        column.AddChild(box);
        void Fill()
        {
            LootKit.Clear(rows);
            if (lines.Count == 0) rows.AddChild(MenuKit.Text("(none)", MenuKit.Muted));
            for (int n = 0; n < lines.Count; n++)
            {
                int at = n;
                var row = LootKit.Row(6);
                var text = MenuKit.Text(lines[at], MenuKit.Value);
                text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                text.ClipText = true;
                row.AddChild(text);
                row.AddChild(MenuKit.Button("Up", () => { if (at > 0) { (lines[at - 1], lines[at]) = (lines[at], lines[at - 1]); Changed(); Fill(); } }, 48, low: true));
                row.AddChild(MenuKit.Button("Remove", () => { lines.RemoveAt(at); Changed(); Fill(); }, 72, low: true));
                rows.AddChild(row);
            }
        }
        Fill();
        var add = LootKit.Row(6);
        var field = MenuKit.Field(placeholder, 290);
        void Add()
        {
            if (field.Text.Trim() is { Length: > 0 } line) { lines.Add(line); field.Text = ""; Changed(); Fill(); }
        }
        field.TextSubmitted += _ => Add();
        add.AddChild(field);
        add.AddChild(MenuKit.Button("Add", Add, 84));
        column.AddChild(add);
        return column;
    }

    private Control PeriodicList(PeriodicCommandsSettings settings)
    {
        var column = LootKit.Column(4);
        var (box, rows) = LootKit.List(110);
        box.CustomMinimumSize = new Vector2(380, 110);
        column.AddChild(box);
        void Fill()
        {
            LootKit.Clear(rows);
            if (settings.Commands.Count == 0) rows.AddChild(MenuKit.Text("(none)", MenuKit.Muted));
            foreach (var command in settings.Commands.ToList())
            {
                var row = LootKit.Row(6);
                var on = new CheckBox { ButtonPressed = command.Enabled, FocusMode = FocusModeEnum.None };
                on.Toggled += v => { command.Enabled = v; Changed(); };
                row.AddChild(on);
                var text = MenuKit.Text(command.ToString(), MenuKit.Value);
                text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                text.ClipText = true;
                row.AddChild(text);
                row.AddChild(MenuKit.Button("Remove", () => { settings.Commands.Remove(command); Changed(); Fill(); }, 72, low: true));
                rows.AddChild(row);
            }
        }
        Fill();
        var field = MenuKit.Field("e.g. /mt trade reset", 380);
        column.AddChild(field);
        var add = LootKit.Row(6);
        int every = 60, offset = 0;
        add.AddChild(MenuKit.Text("Every (min)", MenuKit.Ink));
        add.AddChild(LootKit.Spin(every, 1, 1440, v => every = v, 76));
        add.AddChild(MenuKit.Text("+ offset", MenuKit.Ink));
        add.AddChild(LootKit.Spin(offset, 0, 1439, v => offset = v, 76));
        void Add()
        {
            if (field.Text.Trim() is not { Length: > 0 } line) return;
            settings.Commands.Add(new PeriodicCommand { Command = line, IntervalMinutes = every, OffsetMinutes = offset });
            field.Text = "";
            Changed();
            Fill();
        }
        field.TextSubmitted += _ => Add();
        add.AddChild(MenuKit.Button("Add", Add, 72));
        column.AddChild(add);
        column.AddChild(MenuKit.Text("Counted from midnight, local time: every 60 + 30 runs at every half past.", MenuKit.Muted));
        return column;
    }

    private void Sample()
    {
        _login.Settings.OnLogin = ["/f Back online", "@hom"];
        _login.Settings.OnLoginComplete = ["/vt meta load Farming"];
        _periodic.Settings.Commands = [new PeriodicCommand { Command = "/mt trade reset", IntervalMinutes = 60 }, new PeriodicCommand { Command = "/a Recruiting!", IntervalMinutes = 30, OffsetMinutes = 15 }];
        _idle.Settings.CarveHearts = true;
    }
}
