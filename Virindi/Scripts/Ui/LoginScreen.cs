using AcClient.Core.Servers;
using AcClient.Core.Session;
using Godot;

namespace Virindi.Ui;

/// <summary>
/// Server, account and password, and the saved accounts to pick from. A password is kept only when
/// "Remember password" is ticked, and then only sealed by Windows for this user (see
/// <see cref="SavedAccounts"/>). "--account name[@server]" on the command line logs a saved account
/// straight in, so each account can have its own shortcut and several can run side by side.
/// </summary>
public partial class LoginScreen : Control
{
    private readonly Main _main;
    private readonly string? _message;
    private LineEdit _host = null!, _port = null!, _account = null!, _password = null!, _folder = null!;
    private Button _connect = null!;
    private Label _status = null!;
    private OptionButton _quick = null!;
    private ServerBrowser _browser = null!;
    private IReadOnlyList<ServerEntry> _quickList = [];
    private CheckBox _remember = null!, _dualLog = null!;
    /// <summary>The saved accounts beside the picked one's servers, or the server and name fields: one or the other shows.</summary>
    private HBoxContainer _savedBox = null!;
    private VBoxContainer _accountRows = null!, _serverRows = null!, _serverBox = null!;
    private Button _back = null!;
    private SavedAccount? _chosen;
    private const int SavedMin = 140, SavedMax = 340;
    private Label _folderLine = null!;
    private SavedAccounts _accounts = null!;
    private const string AccountsFile = "user://accounts.json";
    /// <summary>"--account" is acted on once a run, at the first login screen (not after a disconnect).</summary>
    private static bool _autoTried;

    public LoginScreen(Main main, string? message)
    {
        _main = main;
        _message = message;
    }

    public override void _Ready()
    {
        if (_main.Dats is not null)
        {
            // Main puts a 3D town behind this screen; only the theme and size are needed here.
            Theme = Palette.CreateTheme();
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }
        else
        {
            Screen.Backdrop(this);
        }
        var stack = Screen.CentredPanel(this, 560);
        stack.AddThemeConstantOverride("separation", 6);

        // Title, then one line: what it is and which build.
        stack.AddChild(Screen.Title("Virindi"));
        var about = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        about.AddThemeConstantOverride("separation", 6);
        about.AddChild(Screen.Caption("An Asheron's Call client  ·"));
        var version = Screen.Caption(VersionInfo.Name);
        version.AddThemeColorOverride("font_color", Virindi.Ui.Hud.HudArt.Gold);
        about.AddChild(version);
        stack.AddChild(about);
        stack.AddChild(AcuiArt.Rule());

        var s = _main.Settings;
        // Back at the login screen: whatever account this client had is logged out.
        ClientInstances.Release();
        _accounts = LoadAccounts();

        // Saved accounts, under their servers: pick one and log in (shown once there are any).
        _savedBox = Row(stack);
        _accountRows = SavedColumn("Accounts", 0.8f, "Another account...", "Log in with an account that isn't in the list", NewLogin);
        _serverRows = SavedColumn("Servers", 1f, "Browse servers...", "The full server list: star a server to keep it here, or accept one to log in there", OpenBrowser);

        // Server: a favourite or the full list, or typed; the port beside the address.
        _serverBox = new VBoxContainer();
        _serverBox.AddThemeConstantOverride("separation", 6);
        stack.AddChild(_serverBox);
        _back = new Button { Text = "< Saved accounts", Flat = true, SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        _back.Pressed += BackToSaved;
        _serverBox.AddChild(_back);
        _serverBox.AddChild(Screen.Caption("Server"));
        var pick = Row(_serverBox);
        _quick = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 34), FitToLongestItem = false };
        _quick.ItemSelected += OnQuickPicked;
        pick.AddChild(_quick);
        var browse = new Button { Text = "Browse...", CustomMinimumSize = new Vector2(76, 34), TooltipText = "The full server list" };
        browse.Pressed += OpenBrowser;
        pick.AddChild(browse);
        var address = Row(_serverBox);
        _host = new LineEdit { Text = s.Host, PlaceholderText = "server address", SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 34) };
        address.AddChild(_host);
        _port = new LineEdit { Text = s.Port.ToString(), PlaceholderText = "port", CustomMinimumSize = new Vector2(76, 34), TooltipText = "Port (ACE's default is 9000)" };
        address.AddChild(_port);
        Gap(_serverBox);

        // Account and password, side by side under their names.
        var login = Row(stack);
        _account = Column(login, "Account", new LineEdit { Text = s.Account, PlaceholderText = "account name" });
        _password = Column(login, "Password", new LineEdit { Secret = true, PlaceholderText = "password" });
        var checks = Row(stack);
        _remember = new CheckBox { Text = "Remember password", Disabled = !_accounts.CanKeepPasswords, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _remember.TooltipText = _accounts.CanKeepPasswords
            ? "Keep the password, sealed by Windows so only your Windows sign-in on this computer can open it."
            : "Passwords can only be kept on Windows.";
        checks.AddChild(_remember);
        _dualLog = new CheckBox { Text = "Allow dual logging", ButtonPressed = s.AllowDualLog };
        _dualLog.TooltipText = "More than one Virindi at once, each with its own account.\n"
            + "Off: Virindi won't log in while another Virindi is running.\n"
            + "Either way, the same account can't be logged in on the same server twice.";
        _dualLog.Toggled += on => { _main.Settings.AllowDualLog = on; _main.Settings.Save(); };
        checks.AddChild(_dualLog);

        _connect = new Button { Text = "Connect", CustomMinimumSize = new Vector2(0, 42), ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        _connect.AddThemeFontSizeOverride("font_size", 17);
        _connect.Pressed += Connect;
        stack.AddChild(_connect);

        _status = new Label { Text = _message ?? "", HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _status.AddThemeColorOverride("font_color", _message is null ? Palette.TextDim : Palette.ChatCombat);
        stack.AddChild(_status);

        // The dat folder is set once: a line to change it, opened by itself when the dats weren't found.
        stack.AddChild(AcuiArt.Rule());
        var folderRow = Row(stack);
        _folderLine = Screen.Caption("");
        _folderLine.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _folderLine.ClipText = true;
        folderRow.AddChild(_folderLine);
        var change = new Button { Text = "Change", Flat = true, TooltipText = "The Asheron's Call folder that holds the .dat files" };
        folderRow.AddChild(change);
        _folder = new LineEdit { Text = s.AcFolder, PlaceholderText = @"C:\Turbine\Asheron's Call", CustomMinimumSize = new Vector2(0, 34), Visible = _main.Dats is null };
        _folder.TextChanged += _ => ShowFolder();
        stack.AddChild(_folder);
        change.Pressed += () => { _folder.Visible = !_folder.Visible; if (_folder.Visible) _folder.GrabFocus(); };
        ShowFolder();

        var centre = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        centre.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(centre);
        _browser = new ServerBrowser(s) { Visible = false };
        _browser.Chosen += UseServer;
        _browser.FavoritesChanged += () => { FillQuick(); RefreshServers(); };
        centre.AddChild(_browser);
        FillQuick();
        if (OS.GetCmdlineUserArgs().Contains("--servers-preview")) _browser.Visible = true; // dev: render the browser

        foreach (var field in new[] { _host, _port, _account, _password })
            field.TextSubmitted += _ => Connect();

        FillSaved();
        if (_accounts.All.Count == 0 || Preview && OS.GetCmdlineUserArgs().Contains("--form")) ShowForm();
        else if (Preview) Choose(_accounts.All.First(a => a.HasPassword != OS.GetCmdlineUserArgs().Contains("--no-password")));
        else if (_accounts.Find(s.Account, s.Host, s.Port) is { } last) Choose(last);
        else Choose(_accounts.All[0]);
        // Capture startup separately from the settled town, with preview accounts only.
        if (Preview && Array.IndexOf(OS.GetCmdlineUserArgs(), "--first-shot") is >= 0 and var first && first + 1 < OS.GetCmdlineUserArgs().Length)
        {
            void CaptureFirst()
            {
                RenderingServer.FramePostDraw -= CaptureFirst;
                if (IsInstanceValid(this) && IsInsideTree())
                    GetViewport().GetTexture().GetImage().SavePng(OS.GetCmdlineUserArgs()[first + 1]);
            }
            RenderingServer.FramePostDraw += CaptureFirst;
        }
        if (Preview && Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot") is >= 0 and var shot && shot + 1 < OS.GetCmdlineUserArgs().Length)
        {
            string path = OS.GetCmdlineUserArgs()[shot + 1];
            if (OS.GetCmdlineUserArgs().Contains("--try")) TryClicks();
            GetTree().CreateTimer(OS.GetCmdlineUserArgs().Contains("--try") ? 4.5 : 2).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(path); GetTree().Quit(); };
        }
        Callable.From(FocusNext).CallDeferred();
        AutoLogin();
    }

    /// <summary>Dev ("--login-preview --try"): real clicks on the list, printing what each did.</summary>
    private async void TryClicks()
    {
        async System.Threading.Tasks.Task Click(Control on, bool twice = false)
        {
            if (on is Button { ButtonGroup: not null } listed && listed.GetParent()?.GetParent() is ScrollContainer scroll)
            {
                scroll.EnsureControlVisible(listed);
                await ToSignal(GetTree().CreateTimer(0.05), SceneTreeTimer.SignalName.Timeout);
            }
            var at = on.GetGlobalTransformWithCanvas() * (on.Size / 2);
            foreach (bool second in twice ? new[] { false, true } : [false])
            foreach (bool down in new[] { true, false })
                GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, DoubleClick = second && down, Position = at, GlobalPosition = at }, true);
            await ToSignal(GetTree().CreateTimer(0.2), SceneTreeTimer.SignalName.Timeout);
            GD.Print($"try: button \"{_connect.Text}\", password shown {_password.IsVisibleInTree()}, accounts {_accounts.All.Count}, says \"{_status.Text}\"");
        }
        Button RowOf(VBoxContainer rows, string key) => rows.GetChildren().OfType<Button>().First(r => r.GetMeta("key").AsString().StartsWith(key));
        Button ForgetOf(string server) => (Button)RowOf(_serverRows, server).GetChild(0).GetChild(2);
        await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
        await Click(RowOf(_accountRows, "muleaccount"));
        await Click(RowOf(_accountRows, "archeraccount"), twice: true);
        await Click(RowOf(_accountRows, "mainaccount"));
        await Click(RowOf(_serverRows, "third"), twice: true);
        await Click(ForgetOf("another"));
        await Click(ForgetOf("another"));
        await Click(RowOf(_serverRows, "favourite"));
        // The browser: star the first server on the full list, then accept one that isn't a favourite.
        await Click(_serverRows.GetParent().GetParent().GetParent().GetChildren().OfType<Button>().First());
        GD.Print($"try: browser open {_browser.Visible}, {_serverRows.GetChildCount()} servers listed");
        await Click(_browser.FindChildren("*", "Button", true, false).OfType<Button>().First(b => b.Text == "All Servers"));
        var tree = (Tree)_browser.FindChildren("*", "Tree", true, false)[0];
        var star = tree.GetItemAreaRect(tree.GetRoot().GetFirstChild(), 0);
        var probe = new Control { Position = star.Position + new Vector2(0, 30), Size = star.Size, MouseFilter = MouseFilterEnum.Ignore };
        tree.AddChild(probe);
        await Click(probe);
        GD.Print($"try: starred, {_serverRows.GetChildCount()} servers listed");
        _browser.Visible = false;
        UseServer(new ServerEntry("Picked Server", "picked.server", 9000));
        GD.Print($"try: accepted, {_serverRows.GetChildCount()} servers listed, button \"{_connect.Text}\"");
    }

    private static HBoxContainer Row(Container parent)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        parent.AddChild(row);
        return row;
    }

    /// <summary>A caption over a field, as one column of a row.</summary>
    private static LineEdit Column(HBoxContainer row, string caption, LineEdit field)
    {
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 4);
        column.AddChild(Screen.Caption(caption));
        field.CustomMinimumSize = new Vector2(0, 34);
        column.AddChild(field);
        row.AddChild(column);
        return field;
    }

    private static void Gap(Container parent) => parent.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4) });

    private void ShowFolder()
    {
        string folder = _folder.Text.Trim();
        bool missing = _main.Dats is null;
        _folderLine.Text = missing ? "Game files not found: set the Asheron's Call folder" : "Game files: " + (folder.Length > 0 ? folder : "(not set)");
        _folderLine.AddThemeColorOverride("font_color", missing ? Palette.ChatCombat : Palette.TextDim);
    }

    /// <summary>Why this login mustn't go ahead (dual logging off with another Virindi running, or the account in use), or null.</summary>
    private string? DualLogProblem(string account, string host, int port)
    {
        if (!_dualLog.ButtonPressed && ClientInstances.OthersRunning() is > 0 and var others)
            return $"Another Virindi is already running{(others > 1 ? $" ({others} of them)" : "")}. Tick \"Allow dual logging\" to log in more than one.";
        if (!ClientInstances.TryTake(account, host, port))
            return "Same account can't be logged in on the same server twice: it's logged in from another Virindi.";
        return null;
    }

    private static bool Preview => OS.GetCmdlineUserArgs().Contains("--login-preview");

    private static SavedAccounts LoadAccounts()
    {
        // Dev: "--login-preview [--shot file.png]" shows made-up accounts and never reads or writes the real file.
        if (Preview)
        {
            // "--form": the fields for another account; "--no-password": pick one without a kept password.
            var sample = new SavedAccounts(OperatingSystem.IsWindows() ? new WindowsPasswordSeal() : null);
            sample.Remember("mainaccount", "play.example.org", 9000, "Example Server", "example", true, DateTime.UtcNow);
            sample.Remember("muleaccount", "play.example.org", 9000, "Example Server", "", false, DateTime.UtcNow.AddMinutes(-5));
            sample.Remember("archeraccount", "play.example.org", 9000, "Example Server", "example", true, DateTime.UtcNow.AddDays(-3));
            foreach (var name in new[] { "Another Server", "Third Server", "Faraway Server" })
                sample.Remember("mainaccount", name.Replace(' ', '.').ToLowerInvariant(), 9000, name, "example", true, DateTime.UtcNow.AddDays(-20));
            return sample;
        }
        IPasswordSeal? seal = OperatingSystem.IsWindows() ? new WindowsPasswordSeal() : null;
        string? json = Godot.FileAccess.FileExists(AccountsFile) ? Godot.FileAccess.GetFileAsString(AccountsFile) : null;
        return SavedAccounts.FromJson(json, seal);
    }

    private void SaveAccounts()
    {
        if (Preview) return;
        using var file = Godot.FileAccess.Open(AccountsFile, Godot.FileAccess.ModeFlags.Write);
        file?.StoreString(_accounts.ToJson());
    }

    /// <summary>One of the two lists: its heading, its rows, and a way to something that isn't in it.</summary>
    private VBoxContainer SavedColumn(string title, float share, string other, string tip, Action onOther)
    {
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = share };
        column.AddThemeConstantOverride("separation", 4);
        _savedBox.AddChild(column);
        var heading = new Label { Text = title };
        Palette.StyleHeading(heading, 15);
        column.AddChild(heading);
        var well = new PanelContainer();
        well.AddThemeStyleboxOverride("panel", AcuiArt.ListBox());
        column.AddChild(well);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true, CustomMinimumSize = new Vector2(0, SavedMin) };
        well.AddChild(scroll);
        var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(rows);
        var button = new Button { Text = other, Flat = true, SizeFlagsHorizontal = SizeFlags.ShrinkBegin, TooltipText = tip };
        button.Pressed += onOther;
        column.AddChild(button);
        return rows;
    }

    private static bool InUse(SavedAccount a) => Preview ? a.Account == "archeraccount" : ClientInstances.InUse(a.Account, a.Host, a.Port);

    private static void Clear(Container rows)
    {
        foreach (var old in rows.GetChildren()) { rows.RemoveChild(old); old.QueueFree(); }
    }

    /// <summary>Refills the accounts; <see cref="Choose"/> then fills the servers.</summary>
    private void FillSaved()
    {
        _chosen = null;
        Clear(_accountRows);
        var group = new ButtonGroup();
        foreach (var (name, servers) in _accounts.ByAccount())
        {
            bool playing = servers.Any(InUse);
            // The server it was last on, unless it's the account already picked.
            _accountRows.AddChild(SavedRow(name, name, playing ? "playing now" : "", playing, group,
                () => { if (_chosen is not { } c || !SameName(c.Account, name)) Choose(servers.MaxBy(a => a.LastUsed)!); }));
        }
        FitSaved();
    }

    private IEnumerable<ServerEntry> Favourites => Preview
        ? _browser.Favorites.Concat([new ServerEntry("Favourite Server", "favourite.server", 9000), new ServerEntry("Third Server", "third.server", 9000)])
        : _browser.Favorites;

    private void OpenBrowser() { _browser.Visible = true; _browser.MoveToFront(); }

    /// <summary>The favourites changed: the list again, with the same server picked and what was typed left alone.</summary>
    private void RefreshServers()
    {
        if (_chosen is not { } a) return;
        FillServers(a.Account);
        Mark(_serverRows, KeyOf(a));
    }

    private void FillServers(string account)
    {
        Clear(_serverRows);
        var group = new ButtonGroup();
        var favourites = Favourites.ToList();
        // A server picked in the browser shows here too, for as long as it's the one picked.
        foreach (var a in _accounts.ServersFor(account, favourites.Select(f => (f.Name, f.Host, f.Port)), _chosen))
        {
            bool playing = InUse(a), saved = _accounts.IsSaved(a), starred = favourites.Any(f => f.Key == ServerEntry.KeyOf(a.Host, a.Port));
            string note = playing ? "playing now" : !saved ? "no login yet" : !a.HasPassword ? "password needed" : CharacterSelectScreen.Ago(DateTime.UtcNow - a.LastUsed);
            var row = SavedRow(KeyOf(a), (starred ? "★ " : "") + a.Server, note, playing, group, () => Choose(a));
            if (saved) AddForget(row, a);
            else row.GetChild(0).AddChild(new Control { CustomMinimumSize = new Vector2(20, 0), MouseFilter = MouseFilterEnum.Ignore }); // lines up with the x above
            _serverRows.AddChild(row);
        }
        FitSaved();
    }

    /// <summary>Both lists as tall as the longer one, within limits; past that they scroll.</summary>
    private void FitSaved() => Callable.From(() =>
    {
        float height = Math.Clamp(Math.Max(_accountRows.GetCombinedMinimumSize().Y, _serverRows.GetCombinedMinimumSize().Y), SavedMin, SavedMax);
        foreach (var rows in new[] { _accountRows, _serverRows }) rows.GetParent<Control>().CustomMinimumSize = new Vector2(0, height);
    }).CallDeferred();

    private static bool SameName(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    private static string KeyOf(SavedAccount a) => $"{a.Host}:{a.Port}";

    private Button SavedRow(string key, string text, string about, bool playing, ButtonGroup group, Action pick)
    {
        var row = new Button { ToggleMode = true, ButtonGroup = group, CustomMinimumSize = new Vector2(0, 32), TooltipText = $"{text}\nDouble-click to log in" };
        row.SetMeta("key", key);
        row.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        row.AddThemeStyleboxOverride("hover", AcuiArt.Row("hover"));
        foreach (string state in new[] { "pressed", "hover_pressed" }) row.AddThemeStyleboxOverride(state, AcuiArt.Row("selected"));
        // The first click of a double-click has picked it by the time the second arrives.
        row.Pressed += () => { pick(); FocusNext(); };
        row.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, DoubleClick: true } && !_connect.Disabled && _password.Text.Length > 0)
                Callable.From(Connect).CallDeferred();
        };

        var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        line.AddThemeConstantOverride("separation", 6);
        line.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        line.OffsetLeft = 10;
        line.OffsetRight = -4;
        row.AddChild(line);
        line.AddChild(new Label { Text = text, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        var note = Screen.Caption(about);
        note.AddThemeColorOverride("font_color", playing ? Virindi.Ui.Hud.HudArt.Gold : Virindi.Ui.Hud.HudArt.InkMuted);
        note.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        note.MouseFilter = MouseFilterEnum.Ignore;
        line.AddChild(note);
        return row;
    }

    /// <summary>A small x at the end of a server's row. Forgetting asks once more, on the button itself.</summary>
    private void AddForget(Button row, SavedAccount a)
    {
        var forget = new Button { Text = "x", Flat = true, FocusMode = FocusModeEnum.None, SizeFlagsVertical = SizeFlags.ShrinkCenter, TooltipText = $"Forget {a.Label} and its kept password" };
        bool sure = false;
        forget.Pressed += () =>
        {
            if (sure) { Forget(a); return; }
            sure = true;
            forget.Text = "Forget?";
            GetTree().CreateTimer(3).Timeout += () => { if (IsInstanceValid(forget)) { sure = false; forget.Text = "x"; } };
        };
        row.GetChild(0).AddChild(forget);
    }

    private void Mark(VBoxContainer rows, string key)
    {
        foreach (var row in rows.GetChildren().OfType<Button>())
        {
            bool mine = SameName(row.GetMeta("key").AsString(), key);
            row.SetPressedNoSignal(mine);
            row.GetChild(0).GetChild<Label>(1).SelfModulate = mine ? new Color(1.45f, 1.45f, 1.45f) : Colors.White; // readable on the gold
            if (mine) GetTree().CreateTimer(0.1).Timeout += () => { if (IsInstanceValid(row)) rows.GetParent<ScrollContainer>().EnsureControlVisible(row); }; // once laid out
        }
    }

    /// <summary>Picks an account on a server: only its password shows, and only when none is kept.</summary>
    private void Choose(SavedAccount a)
    {
        bool sameName = _chosen is { } before && SameName(before.Account, a.Account);
        _chosen = a;
        _host.Text = a.Host;
        _port.Text = a.Port.ToString();
        _account.Text = a.Account;
        string? password = _accounts.Password(a);
        _password.Text = password ?? "";
        _remember.ButtonPressed = password is not null;
        FillQuick();
        if (!sameName) FillServers(a.Account);
        else if (!_serverRows.GetChildren().Any(row => SameName(row.GetMeta("key").AsString(), KeyOf(a)))) FillServers(a.Account);
        Mark(_accountRows, a.Account);
        Mark(_serverRows, KeyOf(a));
        ShowParts(saved: true, password: password is null);
        Show(a.HasPassword && password is null ? "The kept password couldn't be opened here; type it again." : "");
    }

    /// <summary>The list or the server and name fields, and whether the password shows.</summary>
    private void ShowParts(bool saved, bool password)
    {
        _savedBox.Visible = saved;
        _serverBox.Visible = !saved;
        _back.Visible = _accounts.All.Count > 0;
        _account.GetParent<Control>().Visible = !saved;
        _password.GetParent<Control>().Visible = password;
        _connect.Text = saved && _chosen is { } a ? $"Log in: {a.Label}" : "Connect";
    }

    private void ShowForm()
    {
        _chosen = null;
        ShowParts(saved: false, password: true);
    }

    /// <summary>The fields, for an account that isn't saved.</summary>
    private void NewLogin()
    {
        _account.Text = "";
        _password.Text = "";
        _remember.ButtonPressed = false;
        ShowForm();
        Show("");
        FocusNext();
    }

    private void BackToSaved()
    {
        if (_accounts.All.Count > 0) Choose(_accounts.All[0]);
        FocusNext();
    }

    /// <summary>To the first thing still to fill in, else the login button (so Enter logs in).</summary>
    private void FocusNext() =>
        (_host.IsVisibleInTree() && _host.Text.Length == 0 ? _host : _account.IsVisibleInTree() && _account.Text.Length == 0 ? _account : _password.IsVisibleInTree() ? _password : (Control)_connect).GrabFocus();

    private void Forget(SavedAccount a)
    {
        _accounts.Forget(a);
        SaveAccounts();
        // Stay on what was picked, else the same account's next server, else the last account used.
        var next = _chosen is { } c && !(SameName(c.Account, a.Account) && KeyOf(c) == KeyOf(a)) ? c : _accounts.All.FirstOrDefault(o => SameName(o.Account, a.Account)) ?? _accounts.All.FirstOrDefault();
        FillSaved();
        if (next is null) NewLogin();
        else Choose(next);
        Show($"Forgot {a.Label}.");
    }

    /// <summary>"--account name[@server]": fill in that saved account and connect, when its password is kept.</summary>
    private void AutoLogin()
    {
        if (_autoTried) return;
        _autoTried = true;
        var args = OS.GetCmdlineUserArgs();
        int at = Array.IndexOf(args, "--account");
        if (at < 0 || at + 1 >= args.Length) return;
        if (_accounts.Find(args[at + 1]) is not { } a) { Show($"There's no saved account \"{args[at + 1]}\".", error: true); return; }
        Choose(a);
        if (_password.Text.Length > 0) Callable.From(Connect).CallDeferred();
    }

    /// <summary>Refills the favourites drop-down, showing the current server when it is one of them.</summary>
    private void FillQuick()
    {
        _quickList = _browser.Favorites;
        _quick.Clear();
        _quick.AddItem(_quickList.Count == 0 ? "No favourites yet (Browse... to add some)" : "Favourite servers...");
        // Just the name, with (PvE) / (PvP) when the list says which; the address is in the fields below.
        foreach (var f in _quickList) _quick.AddItem(f.Type != "" ? $"{f.Name} ({f.Type})" : f.Name);
        string current = ServerEntry.KeyOf(_host.Text, int.TryParse(_port.Text, out int p) ? p : 0);
        int index = _quickList.ToList().FindIndex(f => f.Key == current);
        _quick.Selected = index + 1;
    }

    private void OnQuickPicked(long index)
    {
        if (index >= 1 && index <= _quickList.Count) UseServer(_quickList[(int)index - 1]);
    }

    private void UseServer(ServerEntry server)
    {
        // With an account picked, it's that account's server; otherwise it goes into the fields.
        if (_chosen is { } account)
        {
            Choose(_accounts.Find(account.Account, server.Host, server.Port)
                ?? new SavedAccount { Account = account.Account, Host = server.Host, Port = server.Port, ServerName = server.Name });
            FocusNext();
            return;
        }
        _host.Text = server.Host;
        _port.Text = server.Port.ToString();
        Show($"Server: {server.Name} ({server.Address})");
        FillQuick();
        (_account.Text.Trim() == "" ? _account : _password).GrabFocus();
    }

    private async void Connect()
    {
        if (Preview) { Show($"(preview) would log in as {_account.Text} on {_host.Text}"); return; }
        if (_host.Text.Trim() == "") { Show("Enter a server address, or pick one with Browse servers.", error: true); return; }
        if (!int.TryParse(_port.Text, out int port)) { Show("The port must be a number.", error: true); return; }
        if (_account.Text.Trim() == "" || _password.Text == "") { Show("Enter your account and password.", error: true); return; }

        if (DualLogProblem(_account.Text.Trim(), _host.Text.Trim(), port) is { } problem) { Show(problem, error: true); return; }

        var s = _main.Settings;
        s.Host = _host.Text.Trim();
        s.Port = port;
        s.Account = _account.Text.Trim();
        s.AcFolder = _folder.Text.Trim();
        // The list's name for this address (a typed address that isn't on the list has none).
        s.ServerName = _browser.NameFor(s.Host, s.Port);
        s.Save();

        _connect.Disabled = true;
        Show($"Connecting to {(s.ServerName != "" ? s.ServerName : s.Host)}...");
        string password = _password.Text;
        _password.Text = "";
        try
        {
            await _main.LoginAsync(s.Host, s.Port, s.Account, password);
            // It worked: remember the account (and the password, sealed, if asked).
            _accounts.Remember(s.Account, s.Host, s.Port, s.ServerName, password, _remember.ButtonPressed, DateTime.UtcNow);
            SaveAccounts();
            _main.ShowCharacterSelect();
        }
        catch (Exception ex)
        {
            Show(ex.Message, error: true);
            ClientInstances.Release(); // not logged in: the account is free again
            _connect.Disabled = false;
            // The kept password is put back to try again, and shown in case it's the wrong one.
            if (_chosen is { } a) _password.Text = _accounts.Password(a) ?? "";
            _password.GetParent<Control>().Visible = true;
            _password.GrabFocus();
        }
    }

    private void Show(string text, bool error = false)
    {
        _status.Text = text;
        _status.AddThemeColorOverride("font_color", error ? Palette.ChatCombat : Palette.TextDim);
    }
}
