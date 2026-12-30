using System.Diagnostics;
using AcClient.Core.Session;
using AcClient.Core.World;
using Godot;

namespace Virindi.World;

/// <summary>
/// "--login-check XXYYNNNN" (a room): enters the world with no server, among 300 made-up objects of as many
/// models, and prints every frame of the first seconds that took long and what it went on. The character
/// select screen's town shows first, as in the game: it gets the graphics card ready for much of the world. Run it with
/// APPDATA set to a scratch folder: it plays as a character of its own and saves like any game.
/// "--bug C:/some/folder" writes a "/bug" report there at the same time, after logging a made-up login and speech.
/// "--map-key" opens and closes the map with M, also with its text boxes in use, and prints what happened.
/// "--reply-key" presses Ctrl+R before and after a made-up tell, and with RynthChat being typed in, and prints what the chat line holds.
/// "--press C" presses a key three seconds before the end, to see its window in the "--shot".
/// </summary>
public partial class LoginCheck : Node
{
    private const int Objects = 300;
    private readonly int _seconds = 12;
    private readonly Dictionary<string, double> _parts = new();
    private readonly Stopwatch _all = new();
    private double _last, _longest, _jit;
    private int _frames, _over50;
    private bool _pressed;

    public static GameClient Client(Main main, string[] args)
    {
        uint cell = Convert.ToUInt32(args[0], 16);
        var middle = main.Dats!.Cell.Read(cell) is { } data ? AcClient.Core.Dat.Cells.EnvCell.Parse(data).Frame.Origin : throw new ArgumentException("no such room");
        WorldObject Make(uint guid, string name, uint setup, ItemType type, System.Numerics.Vector3 at) => new(guid)
        {
            Name = name, SetupId = setup, Type = type,
            Position = new Position(cell, at, System.Numerics.Quaternion.Identity),
        };
        var setups = main.Dats.Portal.Entries().Select(e => e.Id).Where(id => id >> 24 == 0x02).Order().ToList();
        var things = new List<WorldObject> { Make(0x50000001, "Login Check", 0x02000001, ItemType.Creature, middle) };
        things[0].MotionTableId = 0x09000001;
        for (int i = 0; i < Objects; i++)
        {
            var at = middle + new System.Numerics.Vector3(MathF.Cos(i) * (3 + i * 0.1f), MathF.Sin(i) * (3 + i * 0.1f), 0);
            things.Add(Make(0x70000000 + (uint)i, $"Thing {i}", setups[(int)((long)i * setups.Count / Objects)], i % 4 == 0 ? ItemType.Creature : ItemType.Misc, at));
        }
        _ = main.GroundTextures; // the login screen's town has made these by then
        var client = new GameClient();
        client.Pretend(things.ToArray());
        return client;
    }

    public LoginCheck()
    {
        var args = OS.GetCmdlineUserArgs();
        int at = Array.IndexOf(args, "--login-seconds");
        if (at >= 0 && at + 1 < args.Length && int.TryParse(args[at + 1], out int seconds))
            _seconds = Math.Clamp(seconds, 12, 3600);
        FrameWatch.Trace = (part, ms) => _parts[part] = _parts.GetValueOrDefault(part) + ms;
    }

    private async Task MapKey()
    {
        var map = GetParent().FindChildren("*", "", true, false).OfType<Virindi.Ui.Map.WorldMapWindow>().First();
        async Task Press(Key key, string when, bool open)
        {
            foreach (bool down in new[] { true, false })
                Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = down && key == Key.M ? 'm' : 0, Pressed = down });
            for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print($"map key: {key} {when}: map {(map.Visible ? "open" : "closed")}, {(map.Visible == open ? "right" : "WRONG")}");
        }
        void Type(Control inside, string box) => inside.FindChildren("*", nameof(LineEdit), true, false).OfType<LineEdit>().First(l => l.PlaceholderText.StartsWith(box)).Edit();
        await Press(Key.M, "in the world", true);
        await Press(Key.M, "again", false);
        await Press(Key.M, "to search", true);
        Type(map, "Search");
        await Press(Key.M, "typed in the search", true);
        map.Visible = false;
        await Press(Key.M, "after closing it with the search in use", true);
        map.Plot(0x01F6);
        Type(map.Plotter, "Route name");
        await Press(Key.M, "typed in a route's name", true);
        map.Visible = false;
        await Press(Key.M, "after closing it with the name in use", true);
        await Press(Key.Escape, "with the map open", false);
        await Press(Key.M, "after Escape", true);
    }

    private async Task ReplyKey()
    {
        var chat = GetParent().FindChildren("*", "", true, false).OfType<Virindi.Ui.Hud.ChatFrame>().First();
        var line = chat.FindChildren("*", nameof(LineEdit), true, false).OfType<LineEdit>().First(l => l.PlaceholderText.StartsWith("Press Enter"));
        async Task Press(string when, string expected, bool ctrl = true)
        {
            foreach (bool down in new[] { true, false })
                Input.ParseInputEvent(new InputEventKey { Keycode = Key.R, PhysicalKeycode = Key.R, CtrlPressed = ctrl, Pressed = down });
            for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            bool right = line.Text == expected && chat.IsTyping == (expected != "");
            GD.Print($"reply key: {when}: chat line \"{line.Text}\", {(chat.IsTyping ? "typing" : "not typing")}, {(right ? "right" : "WRONG")}");
        }
        chat.Commands.ReplyTarget = null;
        await Press("with no tell yet", "");
        chat.Commands.ReplyTarget = "Some Body";
        await Press("after a tell", "/t Some Body, ");
        line.Text = "/t Some Body, hello";
        await Press("while typing", "/t Some Body, hello");
        line.Clear();
        line.ReleaseFocus();
        await Press("plain R", "", ctrl: false);
        RynthCore.Engine.RynthUi.BeginChat();
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await Press($"with RynthChat's line {(RynthCore.Engine.RynthUi.Typing ? "in use" : "NOT in use, so this proves nothing")}", "");
    }

    private Task<bool>? _opening;
    private double _signingIn = 8; // about what logging in and choosing a character takes
    private Virindi.Ui.TownBackdrop? _town;

    public override void _Ready() => AddChild(_town = new Virindi.Ui.TownBackdrop((Main)GetParent(), pedestal: true));

    public override void _Process(double delta)
    {
        if (_signingIn > 0)
        {
            if ((_signingIn -= delta) > 0) return;
            _jit = System.Runtime.JitInfo.GetCompilationTime(currentThread: true).TotalMilliseconds;
            _parts.Clear(); // Exclude the town preview from the first world frame.
            _all.Start();
            _town?.QueueFree(); // as leaving the character select screen does
            _opening = ((Main)GetParent()).ShowWorldAsync();
        }
        if (_opening is { IsCompleted: true } opening)
        {
            if (!opening.IsCompletedSuccessfully || !opening.Result)
            {
                GD.PushError($"World failed to open: {opening.Exception}");
                GetTree().Quit(1);
                return;
            }
            GD.Print($"World ready in {_all.Elapsed.TotalMilliseconds:0} ms ({_frames + 1} frames)");
            _opening = null;
        }
        double jit = System.Runtime.JitInfo.GetCompilationTime(currentThread: true).TotalMilliseconds;
        if (jit - _jit > 3) _parts["(compiling code)"] = jit - _jit;
        _jit = jit;
        double now = _all.Elapsed.TotalMilliseconds, took = now - _last;
        _last = now;
        _frames++;
        _longest = Math.Max(_longest, took);
        if (took > 50)
        {
            _over50++;
            GD.Print($"at {now / 1000:0.00} s, a frame of {took:0} ms: " + string.Join(", ", _parts.Where(p => p.Value >= 3).OrderByDescending(p => p.Value).Select(p => $"{p.Key} {p.Value:0}")));
        }
        _parts.Clear();
        if (!_pressed && now >= (_seconds - 3) * 1000)
        {
            _pressed = true;
            var args = OS.GetCmdlineUserArgs();
            if (Array.IndexOf(args, "--bug") is >= 0 and var bug && bug + 1 < args.Length)
            {
                BugReporter.Folder = args[bug + 1];
                BugReporter.Logins.Add("previewlogin");
                GD.Print("Connecting to nowhere as previewlogin...");
                GD.Print("[Plugins] [BuffChat] pending=1 type=2 text='Somebody says, \"overheard words\"'");
                GetParent().FindChildren("*", "", true, false).OfType<Virindi.Ui.Hud.ChatFrame>().First().Commands.TryHandle("/bug the door is missing");
            }
            if (args.Contains("--map-key")) _ = MapKey();
            if (args.Contains("--reply-key")) _ = ReplyKey();
            if (Array.IndexOf(args, "--press") is >= 0 and var press && press + 1 < args.Length)
            {
                var key = OS.FindKeycodeFromString(args[press + 1]);
                foreach (bool down in new[] { true, false })
                    Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down });
            }
        }
        if (now < _seconds * 1000) return;
        GD.Print($"longest frame {_longest:0} ms, {_over50} over 50 ms, {_frames} frames in {_seconds:0} s");
        int drawn = GetParent().FindChildren("*", nameof(Node3D), true, false).OfType<ObjectMarker>().Count();
        GD.Print($"{drawn} of {Objects + 1} objects drawn");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot") is >= 0 and var at) GetViewport().GetTexture().GetImage().SavePng(OS.GetCmdlineUserArgs()[at + 1]);
        FrameWatch.Trace = null;
        GetTree().Quit();
    }
}
