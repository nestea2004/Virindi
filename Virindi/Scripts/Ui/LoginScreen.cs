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
    private OptionButton _saved = null!;
    private Button _forget = null!;
    private CheckBox _remember = null!;
    private SavedAccounts _accounts = null!;
    private IReadOnlyList<SavedAccount> _savedList = [];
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
        var stack = Screen.CentredPanel(this, 420);

        stack.AddChild(Screen.Title("Virindi"));
        var subtitle = Screen.Caption("An Asheron's Call client");
        subtitle.HorizontalAlignment = HorizontalAlignment.Center;
        stack.AddChild(subtitle);
        var version = Screen.Caption(VersionInfo.Name);
        version.HorizontalAlignment = HorizontalAlignment.Center;
        version.AddThemeColorOverride("font_color", Virindi.Ui.Hud.HudArt.Gold);
        stack.AddChild(version);
        stack.AddChild(AcuiArt.Rule());

        var s = _main.Settings;
        _accounts = LoadAccounts();

        // Saved accounts: pick one to fill in the server, account and (if kept) password.
        stack.AddChild(Screen.Caption("Saved accounts"));
        var savedRow = new HBoxContainer();
        savedRow.AddThemeConstantOverride("separation", 8);
        stack.AddChild(savedRow);
        _saved = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 34), FitToLongestItem = false };
        _saved.ItemSelected += i => { if (i >= 1 && i <= _savedList.Count) UseAccount(_savedList[(int)i - 1]); };
        savedRow.AddChild(_saved);
        _forget = new Button { Text = "Forget", CustomMinimumSize = new Vector2(0, 34), TooltipText = "Forget the chosen account and its password" };
        _forget.Pressed += ForgetChosen;
        savedRow.AddChild(_forget);

        // Favourites at a click, and the full server list.
        stack.AddChild(Screen.Caption("Favourite servers"));
        var pick = new HBoxContainer();
        pick.AddThemeConstantOverride("separation", 8);
        stack.AddChild(pick);
        _quick = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 34), FitToLongestItem = false };
        _quick.ItemSelected += OnQuickPicked;
        pick.AddChild(_quick);
        var browse = new Button { Text = "Browse servers...", CustomMinimumSize = new Vector2(0, 34) };
        browse.Pressed += () => { _browser.Visible = true; _browser.MoveToFront(); };
        pick.AddChild(browse);

        _host = Screen.Field(stack, "Server", s.Host);
        _host.PlaceholderText = "your.server.address (or Browse servers)";
        _port = Screen.Field(stack, "Port", s.Port.ToString());
        _account = Screen.Field(stack, "Account", s.Account);
        _password = Screen.Field(stack, "Password", "", secret: true);
        _remember = new CheckBox { Text = "Remember password", Disabled = !_accounts.CanKeepPasswords };
        _remember.TooltipText = _accounts.CanKeepPasswords
            ? "Keep the password, sealed by Windows so only your Windows sign-in on this computer can open it."
            : "Passwords can only be kept on Windows.";
        stack.AddChild(_remember);
        _folder = Screen.Field(stack, "Asheron's Call folder (for the .dat files)", s.AcFolder);

        _connect = new Button { Text = "Connect", CustomMinimumSize = new Vector2(0, 40) };
        _connect.Pressed += Connect;
        stack.AddChild(_connect);

        _status = new Label { Text = _message ?? "", HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _status.AddThemeColorOverride("font_color", _message is null ? Palette.TextDim : Palette.ChatCombat);
        stack.AddChild(_status);

        var centre = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        centre.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(centre);
        _browser = new ServerBrowser(s) { Visible = false };
        _browser.Chosen += UseServer;
        _browser.FavoritesChanged += FillQuick;
        centre.AddChild(_browser);
        FillQuick();
        if (OS.GetCmdlineUserArgs().Contains("--servers-preview")) _browser.Visible = true; // dev: render the browser

        foreach (var field in new[] { _host, _port, _account, _password })
            field.TextSubmitted += _ => Connect();

        FillSaved();
        if (Preview && _accounts.All.FirstOrDefault() is { } sample) UseAccount(sample, quiet: true);
        else if (_accounts.Find(s.Account, s.Host, s.Port) is { } last) UseAccount(last, quiet: true);
        if (Preview && Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot") is >= 0 and var shot && shot + 1 < OS.GetCmdlineUserArgs().Length)
        {
            string path = OS.GetCmdlineUserArgs()[shot + 1];
            GetTree().CreateTimer(1.5).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(path); GetTree().Quit(); };
        }
        (string.IsNullOrEmpty(s.Account) ? _account : _password).CallDeferred(Control.MethodName.GrabFocus);
        AutoLogin();
    }

    private static bool Preview => OS.GetCmdlineUserArgs().Contains("--login-preview");

    private static SavedAccounts LoadAccounts()
    {
        // Dev: "--login-preview [--shot file.png]" shows made-up accounts and never reads or writes the real file.
        if (Preview)
        {
            var sample = new SavedAccounts(null);
            sample.Remember("mainaccount", "play.example.org", 9000, "Example Server", "", false, DateTime.UtcNow);
            sample.Remember("muleaccount", "play.example.org", 9000, "Example Server", "", false, DateTime.UtcNow.AddMinutes(-5));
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

    private void FillSaved()
    {
        _savedList = _accounts.All;
        _saved.Clear();
        _saved.AddItem(_savedList.Count == 0 ? "None yet (they're saved as you log in)" : "Choose an account...");
        foreach (var a in _savedList) _saved.AddItem(a.Label + (a.HasPassword ? "" : "  (no password kept)"));
        int at = _savedList.ToList().FindIndex(a => a.Is(_account.Text.Trim(), _host.Text.Trim(), int.TryParse(_port.Text, out int p) ? p : 0));
        _saved.Selected = at + 1;
        _forget.Disabled = at < 0;
    }

    private void UseAccount(SavedAccount a, bool quiet = false)
    {
        _host.Text = a.Host;
        _port.Text = a.Port.ToString();
        _account.Text = a.Account;
        string? password = _accounts.Password(a);
        _password.Text = password ?? "";
        _remember.ButtonPressed = password is not null;
        FillQuick();
        FillSaved();
        if (!quiet) Show(a.HasPassword && password is null ? $"{a.Label}: the kept password couldn't be opened here; type it again." : a.Label);
        (password is null ? (Control)_password : _connect).GrabFocus();
    }

    private void ForgetChosen()
    {
        int i = _saved.Selected;
        if (i < 1 || i > _savedList.Count) return;
        var a = _savedList[i - 1];
        _accounts.Forget(a);
        SaveAccounts();
        _password.Text = "";
        _remember.ButtonPressed = false;
        FillSaved();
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
        UseAccount(a);
        if (_password.Text.Length > 0) Callable.From(Connect).CallDeferred();
    }

    /// <summary>Refills the favourites drop-down, showing the current server when it is one of them.</summary>
    private void FillQuick()
    {
        _quickList = _browser.Favorites;
        _quick.Clear();
        _quick.AddItem(_quickList.Count == 0 ? "No favourites yet (Browse servers...)" : "Choose a favourite...");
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
        _host.Text = server.Host;
        _port.Text = server.Port.ToString();
        Show($"Server: {server.Name} ({server.Address})");
        FillQuick();
        (_account.Text.Trim() == "" ? _account : _password).GrabFocus();
    }

    private async void Connect()
    {
        if (_host.Text.Trim() == "") { Show("Enter a server address, or pick one with Browse servers.", error: true); return; }
        if (!int.TryParse(_port.Text, out int port)) { Show("The port must be a number.", error: true); return; }
        if (_account.Text.Trim() == "" || _password.Text == "") { Show("Enter your account and password.", error: true); return; }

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
            _connect.Disabled = false;
            _password.GrabFocus();
        }
    }

    private void Show(string text, bool error = false)
    {
        _status.Text = text;
        _status.AddThemeColorOverride("font_color", error ? Palette.ChatCombat : Palette.TextDim);
    }
}
