using AcClient.Core.Servers;
using Godot;

namespace Virindi.Ui;

/// <summary>Server, account and password. Remembers everything but the password.</summary>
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

        (string.IsNullOrEmpty(s.Account) ? _account : _password).CallDeferred(Control.MethodName.GrabFocus);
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
