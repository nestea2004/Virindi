using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Map;
using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// Development view of the HUD's combat feedback with no login (run with "-- --hud-preview"):
/// the real <see cref="Hud"/> on an unconnected client, fed a scripted fight on a timer. You
/// arrive in Holtburg (place banner), trade blows with a drudge (floating damage, crits,
/// evades, a resist, spell damage), get a few errors (one repeated, so it counts up), a level-up
/// notice, experience and a gift, drop to low health (red edge glow) and are healed (green).
/// Two placeholder figures mark where the target and your character would stand.
/// </summary>
public partial class HudPreview : Node
{
    private static readonly Vector2 TargetAt = new(930, 420), SelfAt = new(800, 540);

    private readonly Main _main;
    private GameClient _client = null!;
    private Hud _hud = null!;
    private readonly List<(double At, Action Do)> _script = new();
    private double _clock;

    public HudPreview(Main main)
    {
        _main = main;
        Name = "HudPreview";
    }

    public override void _Ready()
    {
        var backdrop = new CanvasLayer { Layer = -1 };
        var sky = new ColorRect { Color = new Color(0.20f, 0.27f, 0.33f) };
        sky.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        backdrop.AddChild(sky);
        var ground = new ColorRect { Color = new Color(0.22f, 0.30f, 0.17f), AnchorTop = 0.55f, AnchorRight = 1, AnchorBottom = 1 };
        backdrop.AddChild(ground);
        backdrop.AddChild(Figure(TargetAt, new Vector2(46, 90), new Color(0.35f, 0.25f, 0.18f)));
        backdrop.AddChild(Figure(SelfAt, new Vector2(56, 120), new Color(0.15f, 0.17f, 0.25f)));
        AddChild(backdrop);

        _client = new GameClient();
        _client.Sheet.Name = "Virindi Tester";
        _client.Sheet.Level = 87;
        _client.Sheet.Endurance = 100;
        _client.Sheet.VitalRanks[0] = 150; // 200 health
        _client.Sheet.VitalCurrent[0] = 184;
        _client.Character.Level = 87;
        _client.Character.TotalXp = 1_000_000;

        _hud = new Hud(_client);
        AddChild(_hud);
        _hud.CombatTextTargetAnchor = _ => TargetAt;
        _hud.CombatTextSelfAnchor = () => SelfAt;
        if (OS.GetCmdlineUserArgs().Contains("--jump")) // dev: a jump charging (add "--precision" for the slow fill)
        {
            bool precision = OS.GetCmdlineUserArgs().Contains("--precision");
            _hud.JumpBar.Source = () => (true, precision ? 0.437f : 0.68f, precision, 0f);
        }
        _hud.SetTarget(new WorldObject(0x80001234) { Name = "Drudge Skulker", Type = ItemType.Creature });
        _hud.SetTargetHealth(0.8f);
        if (OS.GetCmdlineUserArgs().Contains("--hover")) // dev: the mouse-over card on a monster
        {
            var drudge = new WorldObject(0x80001234) { Name = "Drudge Skulker", Type = ItemType.Creature };
            _hud.ShowWorldTooltip(AcClient.Core.World.Appraisal.HoverInfo.Build(drudge, null, 0.8f, fellow: false, self: false),
                FrameReactions.HostileColour.Lightened(0.25f), new Vector2(980, 420));
        }
        _hud.SetCombatMode(true);
        // "--player-target": another player targeted (shows the Trade button).
        if (OS.GetCmdlineUserArgs().Contains("--player-target"))
            _hud.SetTarget(new WorldObject(0x50000077) { Name = "Some Player", Type = ItemType.Creature });
        // Burden: 90%, then over (the readout under the bars).
        // "--menu-check": presses Quest log and World map twice each, saying what is open and what the mouse would hit.
        if (OS.GetCmdlineUserArgs().Contains("--menu-check"))
            GetTree().CreateTimer(1.5).Timeout += () =>
            {
                foreach (var label in new[] { "Quest log", "Quest log", "World map", "World map" })
                {
                    var button = FindButton(_hud.Menu, label);
                    if (button is null) { GD.Print($"MENU no button {label}"); continue; }
                    var middle = button.GetGlobalRect().GetCenter();
                    button.EmitSignal(BaseButton.SignalName.Pressed);
                    var covers = new System.Collections.Generic.List<string>();
                    Covering(GetTree().Root, middle, button, covers);
                    GD.Print($"MENU {label}: quests open {_hud.Quests.Visible}; over the button: {(covers.Count == 0 ? "nothing" : string.Join(", ", covers))}");
                }
            };
        // "--wheel [page] [slice]": the gesture wheel, with one gesture pointed at.
        int wheelAt = System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--wheel");
        if (wheelAt >= 0)
        {
            int Number(int i) => i < OS.GetCmdlineUserArgs().Length && int.TryParse(OS.GetCmdlineUserArgs()[i], out int n) ? n : 0;
            var me = new WorldObject(0x50000001) { Name = "Virindi Tester", SetupId = 0x02000001, MotionTableId = 0x09000001 };
            var wheel = new Virindi.Ui.Emotes.GestureWheelUi { Models = _main.Models, Character = () => me };
            AddChild(wheel);
            if (OS.GetCmdlineUserArgs().Contains("--wheel-check")) CheckWheel(wheel);
            else GetTree().CreateTimer(0.8).Timeout += () => wheel.Demo(Number(wheelAt + 1), Number(wheelAt + 2));
        }
        // "--chat-windows": the four extra chat windows, with some lines in them.
        if (OS.GetCmdlineUserArgs().Contains("--chat-windows"))
        {
            foreach (var window in _hud.Chat.Windows) window.IsOpen = true;
            _hud.OnChat(new ChatLine(ChatMessageType.Tell, "Asheron", "Seek me at the Lost Mages' cave.") { Channel = "Tell" });
            _hud.OnChat(new ChatLine(ChatMessageType.Fellowship, "Elysa", "Ready when you are.") { Channel = "Fellowship" });
            _hud.OnChat(new ChatLine(ChatMessageType.Social, "Lilitha", "Which way to Holtburg?") { Channel = "General" });
            _hud.OnChat(new ChatLine(ChatMessageType.Social, "Borelean", "Well met, travellers.") { Channel = "Roleplay" });
        }
        // "--popup": two pop-up messages from the server, one after the other.
        if (OS.GetCmdlineUserArgs().Contains("--popup"))
        {
            _client.Popups.Enqueue("Welcome to Asheron's Call!\n\nTo begin your training, speak to the Society Greeter by double-clicking on them.\n\nGood luck, and enjoy your stay in Dereth.");
            _client.Popups.Enqueue(string.Join("\n", Enumerable.Range(1, 60).Select(i => $"Line {i} of a very long message.")));
            AddChild(new ServerPopups(() => _client.Popups.TryDequeue(out var text) ? text : null, () => true));
        }
        // "--ui-check": presses, drags and drops with a made-up mouse, for the sounds ("--ui-sounds" names them).
        if (OS.GetCmdlineUserArgs().Contains("--ui-check")) CheckClicks();
        // "--layout-check": moves windows as the player would, saves and loads a layout, and says where they are.
        if (OS.GetCmdlineUserArgs().Contains("--layout-check")) CheckLayout();
        // "--shot file.png": save one frame after a moment and quit.
        var shotArgs = OS.GetCmdlineUserArgs();
        int shotAt = System.Array.IndexOf(shotArgs, "--shot");
        if (shotAt >= 0 && shotAt + 1 < shotArgs.Length)
        {
            string file = shotArgs[shotAt + 1];
            GetTree().CreateTimer(2.0).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(file); GetTree().Quit(); };
        }
        _hud.OnSheetChanged(_client.Sheet);

        Script();
    }

    private async void CheckClicks()
    {
        async System.Threading.Tasks.Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
        async System.Threading.Tasks.Task Send(InputEvent e) { Godot.Input.ParseInputEvent(e); await Wait(0.1); }
        var toWindow = GetViewport().GetFinalTransform();
        async System.Threading.Tasks.Task Click(Vector2 at)
        {
            at = toWindow * at;
            await Send(new InputEventMouseMotion { Position = at, GlobalPosition = at });
            await Send(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at });
            await Send(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = at, GlobalPosition = at });
        }
        await Wait(8); // after the fight
        if (FindButton(_hud.Menu, "Quest log") is { } log)
        {
            GD.Print("CLICK the quest log button");
            await Click(log.GetGlobalRect().GetCenter());
            GD.Print($"CLICK quests open {_hud.Quests.Visible}");
        }
        GD.Print("CLICK the open world");
        await Click(new Vector2(1200, 300));
        GD.Print("CLICK a drag let go over nothing");
        _hud.Menu.ForceDrag("something", new Label { Text = "x" });
        await Wait(0.2);
        await Click(new Vector2(1200, 300));
        await Wait(0.3);
        GetTree().Quit();
    }

    private async void CheckLayout()
    {
        async System.Threading.Tasks.Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
        var windows = new Control[] { _hud.Quests, _hud.Social, _hud.Chat, _hud.Chat.Windows[0] };
        void Say(string what) => GD.Print($"LAYOUT {what}: " + string.Join("; ", windows.Select(w => $"{w.GetType().Name} {w.GlobalPosition} {w.Size}")));
        void Move(Control window, Vector2 to) { window.GlobalPosition = to; WindowPlaces.Dragged(window); }
        await Wait(0.5);
        WindowPlaces.Begin("Preview", "Tester");
        _hud.Quests.Visible = _hud.Social.Visible = _hud.Chat.Windows[0].IsOpen = true;
        await Wait(0.2);
        Say("opened");
        Move(_hud.Quests, new Vector2(700, 60));
        Move(_hud.Social, new Vector2(300, 90));
        Move(_hud.Chat, new Vector2(60, 200));
        _hud.Chat.Windows[0].ChosenSize = new Vector2(500, 100);
        Move(_hud.Chat.Windows[0], new Vector2(620, 640));
        Say("moved");
        _hud.Chat.Commands.TryHandle("@saveui One");
        foreach (var window in windows) Move(window, new Vector2(10, 10));
        _hud.Quests.Visible = false;
        _hud.Chat.Commands.TryHandle("@loadui one");
        _hud.Quests.Visible = true;
        await Wait(0.2);
        Say("loaded");
        WindowPlaces.Begin("Preview", "Another");
        await Wait(0.1);
        Move(_hud.Quests, new Vector2(100, 100));
        WindowPlaces.Begin("Preview", "Tester");
        _hud.Quests.Visible = false;
        await Wait(0.1);
        _hud.Quests.Visible = true;
        await Wait(0.2);
        Say("back as the first character");
        WindowPlaces.End();
        GetTree().Quit();
    }

    /// <summary>
    /// "--wheel --wheel-check" (run with --headless, where the mouse is wherever events put it): works the
    /// wheel with made-up key presses and mouse moves and prints what it chose.
    /// </summary>
    private async void CheckWheel(Virindi.Ui.Emotes.GestureWheelUi wheel)
    {
        uint? chosen = null;
        wheel.Chosen += motion => chosen = motion;
        var middle = GetViewport().GetVisibleRect().Size / 2;
        var toWindow = GetViewport().GetFinalTransform(); // events come in window pixels
        async System.Threading.Tasks.Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
        async System.Threading.Tasks.Task Send(InputEvent e) { Godot.Input.ParseInputEvent(e); await Wait(0.05); }
        async System.Threading.Tasks.Task Press(Key key, bool down) => await Send(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down });
        async System.Threading.Tasks.Task Mouse(Vector2 at) { at = toWindow * at; await Send(new InputEventMouseMotion { Position = at, GlobalPosition = at }); }
        async System.Threading.Tasks.Task Click(MouseButton button, Vector2 at)
        {
            at = toWindow * at;
            await Send(new InputEventMouseButton { ButtonIndex = button, Pressed = true, Position = at, GlobalPosition = at });
            await Send(new InputEventMouseButton { ButtonIndex = button, Pressed = false, Position = at, GlobalPosition = at });
        }
        async System.Threading.Tasks.Task Open() { chosen = null; await Mouse(middle); await Press(Key.G, true); wheel.Open(); }
        async System.Threading.Tasks.Task Tap() { await Open(); await Press(Key.G, false); }
        void Say(string what, uint? expected, bool open = false) =>
            GD.Print($"WHEEL {(chosen == expected && wheel.IsOpen == open ? "ok" : "WRONG")} {what}: {(chosen is { } c ? $"{c:X8}" : "nothing")}, {(wheel.IsOpen ? "open" : "closed")}");
        uint Motion(int page, int slice) => AcClient.Core.World.Social.GestureWheel.Pages[page].Choices[slice].Motion;

        await Wait(1);
        await Open(); await Mouse(middle + new Vector2(0, -150)); await Wait(0.3); await Press(Key.G, false);
        Say("hold, point up, let go", Motion(0, 0));
        await Open(); await Mouse(middle + new Vector2(0, 400)); await Press(Key.G, false);
        Say("a quick flick past the rim", Motion(0, 5));
        await Open(); await Wait(0.4); await Press(Key.G, false);
        Say("hold and let go without moving", null);
        await Tap(); Say("tap", null, open: true);
        await Click(MouseButton.WheelDown, middle); await Mouse(middle + new Vector2(0, -150)); await Click(MouseButton.Left, middle + new Vector2(0, -150));
        Say("then scroll and click", Motion(1, 0));
        await Tap(); await Press(Key.G, true); await Press(Key.G, false); Say("tap twice", null);
        await Tap(); await Press(Key.Escape, true); await Press(Key.Escape, false); Say("Esc", null);
        await Tap(); await Click(MouseButton.Right, middle); Say("right-click", null);
        await Tap(); await Mouse(new Vector2(5, 5)); await Click(MouseButton.Left, new Vector2(5, 5)); Say("click outside", null);
        await Tap(); await Mouse(middle + new Vector2(0, 150)); await Click(MouseButton.Left, middle); Say("click the hub", null);
        GetTree().Quit();
    }

    private static ColorRect Figure(Vector2 head, Vector2 size, Color colour) =>
        new() { Color = colour, Position = head + new Vector2(-size.X / 2, 10), Size = size };

    /// <summary>The fight, as (seconds, what happens).</summary>
    private void Script()
    {
        At(0.2, () => _hud.SetPlayerPosition(InHoltburg()));
        // Blows traded with the drudge every 0.4 s.
        for (int i = 0; i < 15; i++)
        {
            double t = 0.4 + i * 0.4;
            int n = i;
            At(t, () => _hud.OnCombatNotice(n % 5 == 3
                ? new CombatNotice(CombatNoticeKind.TheyEvaded, "Drudge Skulker")
                : new CombatNotice(CombatNoticeKind.YouHit, "Drudge Skulker", DamageType.Slash, 0.1, (uint)(11 + n * 3 % 9), Critical: n % 4 == 2)));
            if (n % 2 == 1)
                At(t + 0.15, () => _hud.OnCombatNotice(n == 5
                    ? new CombatNotice(CombatNoticeKind.YouEvaded, "Drudge Skulker")
                    : new CombatNotice(CombatNoticeKind.YouWereHit, "Drudge Skulker", DamageType.Pierce, 0.05, (uint)(4 + n), DamageLocation.UpperArm)));
        }
        At(1.0, () => Say("You're too busy!"));
        At(1.3, () => Say("You're too busy!"));
        At(1.6, () => Say("You're too busy!"));
        At(2.0, () => Say("Your target is out of range!"));
        At(2.4, () => _hud.OnChat(new ChatLine(ChatMessageType.Advancement, "", "You are now level 88!")));
        At(2.0, () => _client.Character.TotalXp += 12_480);
        At(2.6, () => Magic("Critical hit! You scorch Drudge Skulker for 58 points with Flame Bolt VI."));
        At(3.2, () => Magic("Drudge Skulker resists your spell"));
        At(3.6, () => Magic("Drudge Skulker freezes you for 21 points with Frost Bolt III."));
        At(3.0, () => Health(48));
        At(4.0, () => _hud.OnChat(new ChatLine(ChatMessageType.System, "", "Town Crier gives you Pyreal Mote.")));
        At(4.4, () => _client.Character.TotalXp += 3_100);
        At(5.6, () => Say("You don't have enough Mana to cast this spell."));
        At(6.6, () => Health(130));
    }

    private void At(double seconds, Action action) => _script.Add((seconds, action));
    private void Say(string text) => _hud.OnChat(new ChatLine(ChatMessageType.System, "", text));
    private void Magic(string text) => _hud.OnChat(new ChatLine(ChatMessageType.Magic, "", text));

    private void Health(uint current)
    {
        _client.Sheet.VitalCurrent[0] = current;
        _hud.OnSheetChanged(_client.Sheet);
    }

    /// <summary>An outdoor position in the middle of Holtburg.</summary>
    private static Position InHoltburg()
    {
        var g = Towns.All.First(t => t.Name == "Holtburg").Global;
        int bx = (int)(g.X / 192), by = (int)(g.Y / 192);
        float lx = g.X - bx * 192, ly = g.Y - by * 192;
        uint cell = (uint)(bx << 24 | by << 16 | ((int)(lx / 24) * 8 + (int)(ly / 24) + 1));
        return new Position(cell, new System.Numerics.Vector3(lx, ly, 60), System.Numerics.Quaternion.Identity);
    }

    // "--slow 150": holds every frame up that many milliseconds, to see the frame rate counter say so.
    private static readonly int Slow = Array.IndexOf(OS.GetCmdlineUserArgs(), "--slow") is >= 0 and var at && int.TryParse(OS.GetCmdlineUserArgs().ElementAtOrDefault(at + 1), out int ms) ? ms : 0;

    public override void _Process(double delta)
    {
        if (Slow > 0) using (FrameWatch.Time("a test")) System.Threading.Thread.Sleep(Slow);
        _clock += delta;
        for (int i = 0; i < _script.Count; i++)
        {
            if (_script[i].At > _clock) continue;
            var action = _script[i].Do;
            _script.RemoveAt(i--);
            action();
        }
    }

    /// <summary>Visible controls that would take a click at <paramref name="at"/>, besides <paramref name="button"/> and what holds it.</summary>
    private static void Covering(Node node, Vector2 at, Control button, System.Collections.Generic.List<string> found)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is Control c)
            {
                if (!c.IsVisibleInTree()) continue;
                if (c != button && !c.IsAncestorOf(button) && c.MouseFilter != Control.MouseFilterEnum.Ignore && c.GetGlobalRect().HasPoint(at))
                    found.Add($"{c.GetType().Name} {c.Name}");
            }
            Covering(child, at, button, found);
        }
    }

    private static Button? FindButton(Node node, string tooltip)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is Button b && b.TooltipText == tooltip) return b;
            if (FindButton(child, tooltip) is { } found) return found;
        }
        return null;
    }
}
