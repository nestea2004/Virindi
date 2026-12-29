using AcClient.Core.Servers;
using Godot;
using FileAccess = Godot.FileAccess;

namespace Virindi.Ui;

/// <summary>
/// Pick a server to play on: the community server list (downloaded from <see cref="ServerList.SourceUrl"/>,
/// with the last good copy kept for offline use) and the player's favourites, which can be starred
/// from the list or added by hand. Choosing one raises <see cref="Chosen"/>; favourites are saved
/// in <see cref="Settings"/> as they change.
/// </summary>
public partial class ServerBrowser : PanelContainer
{
    private const string CachePath = "user://servers.xml";

    private readonly Settings _settings;
    private readonly ServerFavorites _favorites;
    private IReadOnlyList<ServerEntry> _listed = [];

    private enum View { Favorites, All, PvE, PvP }
    private View _view = View.All;

    private Tree _tree = null!;
    private LineEdit _search = null!;
    private readonly Dictionary<View, Button> _tabs = new();
    private Button _star = null!, _accept = null!;
    private Label _status = null!, _details = null!;
    private HBoxContainer _links = null!;
    private Control _customRow = null!;
    private LineEdit _customName = null!, _customHost = null!, _customPort = null!;
    private OptionButton _customType = null!;
    private HttpRequest _http = null!;

    private static readonly Color RowA = new(0.07f, 0.07f, 0.09f, 0.95f), RowB = new(0.10f, 0.10f, 0.12f, 0.95f);
    private static readonly Color PvPColour = new(1f, 0.38f, 0.30f), PvEColour = new(0.50f, 0.88f, 0.50f);

    public ServerBrowser(Settings settings)
    {
        _settings = settings;
        _favorites = ServerFavorites.Load(settings.Favorites);
        // First run: the server already set up becomes a favourite, so it stays one click away.
        if (settings.Favorites.Length == 0 && settings.Host.Trim() != "")
        {
            _favorites.AddCustom(settings.ServerName != "" ? settings.ServerName : settings.Host, settings.Host, settings.Port);
            settings.Favorites = _favorites.Save();
            settings.Save();
        }
    }

    /// <summary>A server was chosen: fill in the login fields with it.</summary>
    public event Action<ServerEntry>? Chosen;

    /// <summary>The favourites as the login screen's quick list shows them (custom first).</summary>
    public IReadOnlyList<ServerEntry> Favorites => _favorites.Resolve(_listed);

    /// <summary>The name of the listed or favourite server at this address, or "" if it is not one.</summary>
    public string NameFor(string host, int port)
    {
        string key = ServerEntry.KeyOf(host, port);
        return Favorites.Concat(_listed).FirstOrDefault(e => e.Key == key)?.Name ?? "";
    }

    /// <summary>Raised when favourites change (starred, unstarred, added).</summary>
    public event Action? FavoritesChanged;

    /// <summary>
    /// Laid out like a classic MMO realm list: a title bar, a table with alternating rows and the
    /// type coloured, view tabs along the bottom edge, and Cancel / Accept centred under it.
    /// </summary>
    public override void _Ready()
    {
        Theme = Palette.CreateTheme();
        CustomMinimumSize = new Vector2(860, 600);
        var window = AcuiArt.Window(side: AcuiWindowBox.FrameWidth, bottom: AcuiWindowBox.FrameWidth);
        AddThemeStyleboxOverride("panel", window);

        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 0);
        AddChild(stack);

        // Title bar.
        var bar = new MarginContainer();
        bar.AddThemeConstantOverride("margin_left", 8);
        bar.AddThemeConstantOverride("margin_right", 8);
        stack.AddChild(bar);
        var barRow = Palette.TitleRow("", out var title, 19);
        barRow.MouseFilter = MouseFilterEnum.Ignore;
        bar.AddChild(barRow);
        barRow.MoveChild(title, 0);
        barRow.AddChild(new Control { CustomMinimumSize = new Vector2(24, 0) });
        barRow.MoveChild(barRow.GetChild(1), 0);
        title.Text = "Server Selection";
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var close = AcuiArt.CloseButton();
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.Pressed += () => Visible = false;
        barRow.AddChild(close);

        var body = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top" }) body.AddThemeConstantOverride($"margin_{side}", 14);
        body.AddThemeConstantOverride("margin_bottom", 0);
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        stack.AddChild(body);
        var inner = new VBoxContainer();
        inner.AddThemeConstantOverride("separation", 8);
        body.AddChild(inner);

        // Search and refresh, small, above the table.
        var tools = new HBoxContainer();
        tools.AddThemeConstantOverride("separation", 8);
        inner.AddChild(tools);
        _status = Screen.Caption("");
        _status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        tools.AddChild(_status);
        _search = new LineEdit { PlaceholderText = "Search servers", CustomMinimumSize = new Vector2(240, 0), ClearButtonEnabled = true };
        _search.TextChanged += _ => Fill();
        tools.AddChild(_search);
        var refresh = new Button { Text = "Refresh", TooltipText = "Download the server list again" };
        refresh.Pressed += Download;
        tools.AddChild(refresh);

        // The table.
        _tree = new Tree
        {
            Columns = 6,
            HideRoot = true,
            ColumnTitlesVisible = true,
            SelectMode = Tree.SelectModeEnum.Row,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _tree.AddThemeStyleboxOverride("panel", AcuiArt.ListBox(3));
        _tree.AddThemeColorOverride("font_selected_color", Palette.Ink);
        _tree.AddThemeConstantOverride("v_separation", 6);
        string[] titles = { "", "Server Name", "Type", "Emulator", "Status", "Address" };
        int[] widths = { 30, 260, 70, 90, 110, 230 };
        for (int i = 0; i < titles.Length; i++)
        {
            _tree.SetColumnTitle(i, titles[i]);
            _tree.SetColumnTitleAlignment(i, i == 1 ? HorizontalAlignment.Left : HorizontalAlignment.Center);
            _tree.SetColumnExpand(i, i is 1 or 5);
            _tree.SetColumnCustomMinimumWidth(i, widths[i]);
        }
        _tree.ItemSelected += ShowSelected;
        _tree.ItemActivated += UseSelected; // double-click or Enter
        _tree.ItemMouseSelected += (_, button) => { if (button == (long)MouseButton.Left && _tree.GetSelectedColumn() == 0) Callable.From(ToggleSelected).CallDeferred(); }; // the tree can't be refilled during its own click
        inner.AddChild(_tree);

        // Details of the selected server.
        _details = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(0, 36) };
        _details.AddThemeColorOverride("font_color", Palette.Text);
        inner.AddChild(_details);
        var detailRow = new HBoxContainer();
        inner.AddChild(detailRow);
        _links = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _links.AddThemeConstantOverride("separation", 14);
        detailRow.AddChild(_links);
        _star = new Button { Text = "★ Add to favourites", Disabled = true };
        _star.Pressed += ToggleSelected;
        detailRow.AddChild(_star);

        // Add a server by hand (hidden until asked for).
        var customRow = new HBoxContainer { Visible = false };
        customRow.AddThemeConstantOverride("separation", 8);
        _customRow = customRow;
        inner.AddChild(customRow);
        _customName = new LineEdit { PlaceholderText = "Name", CustomMinimumSize = new Vector2(170, 0) };
        _customHost = new LineEdit { PlaceholderText = "Host (e.g. play.example.com)", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _customPort = new LineEdit { PlaceholderText = "Port", Text = "9000", CustomMinimumSize = new Vector2(70, 0) };
        _customType = new OptionButton();
        _customType.AddItem("PvE");
        _customType.AddItem("PvP");
        var add = new Button { Text = "Add" };
        add.Pressed += AddCustom;
        foreach (var c in new Control[] { _customName, _customHost, _customPort, _customType, add }) customRow.AddChild(c);

        // Bottom edge: view tabs on the left, "add" on the right, Cancel / Accept centred below.
        var tabsRow = new HBoxContainer();
        tabsRow.AddThemeConstantOverride("separation", 2);
        inner.AddChild(tabsRow);
        foreach (var (view, text) in new[] { (View.Favorites, "★ Favourites"), (View.All, "All Servers"), (View.PvE, "PvE"), (View.PvP, "PvP") })
        {
            var tab = new Button { Text = text, ToggleMode = true, CustomMinimumSize = new Vector2(110, 32), FocusMode = FocusModeEnum.None };
            AcuiArt.StyleSideTab(tab, 14);
            tab.Pressed += () => SelectView(view);
            _tabs[view] = tab;
            tabsRow.AddChild(tab);
        }
        tabsRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var addToggle = new Button { Text = "Add a server..." };
        addToggle.Pressed += () => { customRow.Visible = !customRow.Visible; if (customRow.Visible) _customName.GrabFocus(); };
        tabsRow.AddChild(addToggle);

        var footer = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        footer.AddThemeConstantOverride("separation", 16);
        var footerMargin = new MarginContainer();
        footerMargin.AddThemeConstantOverride("margin_top", 6);
        footerMargin.AddThemeConstantOverride("margin_bottom", 14);
        footerMargin.AddChild(footer);
        stack.AddChild(footerMargin);
        var cancel = new Button { Text = "Cancel", CustomMinimumSize = new Vector2(160, 38) };
        cancel.Pressed += () => Visible = false;
        _accept = new Button { Text = "Accept", Disabled = true, CustomMinimumSize = new Vector2(160, 38) };
        _accept.Pressed += UseSelected;
        footer.AddChild(cancel);
        footer.AddChild(_accept);

        _http = new HttpRequest { Timeout = 15 };
        _http.RequestCompleted += OnDownloaded;
        AddChild(_http);

        LoadCache();
        bool previewAll = OS.GetCmdlineUserArgs().Contains("--servers-all"); // dev: render the full list
        SelectView(Favorites.Count > 0 && !previewAll ? View.Favorites : View.All);
        Download();
    }

    private void SelectView(View view)
    {
        _view = view;
        foreach (var (v, tab) in _tabs)
        {
            tab.ButtonPressed = v == view;
            tab.Modulate = v == view ? Colors.White : new Color(1, 1, 1, 0.55f);
        }
        Fill();
    }

    // ------------------------------------------------------------------ the list

    private void LoadCache()
    {
        if (!FileAccess.FileExists(CachePath)) return;
        try { _listed = ServerList.Parse(FileAccess.GetFileAsString(CachePath)); }
        catch (Exception) { _listed = []; }
    }

    private void Download()
    {
        _status.Text = "Downloading the server list...";
        _http.CancelRequest();
        if (_http.Request(ServerList.SourceUrl) != Error.Ok) _status.Text = "Couldn't start the download; showing the saved list.";
    }

    private void OnDownloaded(long result, long code, string[] headers, byte[] body)
    {
        if (result == (long)HttpRequest.Result.Success && code == 200)
        {
            string xml = System.Text.Encoding.UTF8.GetString(body);
            try
            {
                var parsed = ServerList.Parse(xml);
                if (parsed.Count > 0)
                {
                    _listed = parsed;
                    using var file = FileAccess.Open(CachePath, FileAccess.ModeFlags.Write);
                    file?.StoreString(xml);
                    _status.Text = $"{parsed.Count} servers on the community list.";
                    Fill();
                    FavoritesChanged?.Invoke(); // starred names can now be resolved
                    return;
                }
            }
            catch (Exception) { }
            _status.Text = "The downloaded list couldn't be read; showing the saved list.";
        }
        else
        {
            _status.Text = _listed.Count > 0
                ? $"Offline: showing the saved list ({_listed.Count} servers)."
                : "Couldn't download the server list. You can still add servers by hand.";
        }
        Fill();
    }

    private void Fill()
    {
        _tree.Clear();
        var root = _tree.CreateItem();
        string query = _search.Text.Trim();
        var source = _view == View.Favorites ? Favorites : _listed;
        int row = 0;
        foreach (var s in source)
        {
            if (_view == View.PvE && s.IsPvP || _view == View.PvP && !s.IsPvP) continue;
            if (query != "" && !(s.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || s.Emulator.Contains(query, StringComparison.OrdinalIgnoreCase)
                || s.Address.Contains(query, StringComparison.OrdinalIgnoreCase))) continue;
            var item = _tree.CreateItem(root);
            item.SetText(0, _favorites.IsFavorite(s) ? "★" : "☆");
            item.SetCustomColor(0, _favorites.IsFavorite(s) ? Palette.Gold : Palette.TextDim);
            item.SetTooltipText(0, "Click to add to or remove from favourites");
            item.SetText(1, s.IsCustom ? $"{s.Name}  (yours)" : s.Name);
            item.SetCustomColor(1, Palette.Gold.Lightened(0.25f));
            item.SetText(2, s.Type);
            item.SetCustomColor(2, s.IsPvP ? PvPColour : PvEColour);
            item.SetText(3, s.Emulator);
            item.SetText(4, s.Status);
            item.SetCustomColor(4, s.Status == "Stable" ? Palette.Text : Palette.TextDim);
            item.SetText(5, s.Address);
            item.SetCustomColor(5, Palette.TextDim);
            for (int c = 0; c < 6; c++)
            {
                item.SetCustomBgColor(c, row % 2 == 0 ? RowA : RowB);
                if (c != 1 && c != 5) item.SetTextAlignment(c, HorizontalAlignment.Center);
            }
            row++;
            item.SetMetadata(0, s.Key + "|" + (s.IsCustom ? "1" : "0"));
            if (s.Key == ServerEntry.KeyOf(_settings.Host, _settings.Port)) item.Select(1);
        }
        if (root.GetChildCount() == 0)
        {
            var empty = _tree.CreateItem(root);
            empty.SetText(1, _view == View.Favorites ? "No favourites yet: star a server under All Servers, or use Add a server..." : "No servers match.");
            empty.SetSelectable(0, false);
            for (int i = 0; i < 6; i++) empty.SetSelectable(i, false);
        }
        ShowSelected();
    }

    private ServerEntry? Selected()
    {
        if (_tree.GetSelected() is not { } item || item.GetMetadata(0).VariantType != Variant.Type.String) return null;
        var parts = item.GetMetadata(0).AsString().Split('|');
        var pool = parts[1] == "1" ? _favorites.Custom : _listed.Concat(Favorites);
        return pool.FirstOrDefault(s => s.Key == parts[0]);
    }

    private void ShowSelected()
    {
        var s = Selected();
        _star.Disabled = _accept.Disabled = s is null;
        foreach (var child in _links.GetChildren()) child.QueueFree();
        if (s is null) { _details.Text = ""; return; }
        _star.Text = _favorites.IsFavorite(s) ? (s.IsCustom ? "Remove" : "★ Remove from favourites") : "★ Add to favourites";
        _details.Text = s.Description != "" ? s.Description : s.IsCustom ? "A server you added." : "";
        AddLink("Website", ServerList.LinkFor(s.Website));
        AddLink("Discord", ServerList.LinkFor(s.Discord));
    }

    private void AddLink(string text, string url)
    {
        if (url == "") return;
        var link = new LinkButton { Text = text, TooltipText = url, Underline = LinkButton.UnderlineMode.OnHover };
        link.AddThemeColorOverride("font_color", Palette.Gold);
        link.Pressed += () => OS.ShellOpen(url);
        _links.AddChild(link);
    }

    // ------------------------------------------------------------------ actions

    private void ToggleSelected()
    {
        if (Selected() is not { } s) return;
        _favorites.Toggle(s);
        SaveFavorites();
        Fill();
    }

    private void UseSelected()
    {
        if (Selected() is not { } s) return;
        Chosen?.Invoke(s);
        Visible = false;
    }

    private void AddCustom()
    {
        if (!int.TryParse(_customPort.Text.Trim(), out int port) || !_favorites.AddCustom(_customName.Text, _customHost.Text, port, _customType.GetItemText(_customType.Selected)))
        {
            _status.Text = "Enter a host name and a port number (1-65535).";
            return;
        }
        _status.Text = $"Added {(_customName.Text.Trim() is { Length: > 0 } n ? n : _customHost.Text.Trim())} to your favourites.";
        _customName.Text = _customHost.Text = "";
        _customPort.Text = "9000";
        SaveFavorites();
        _customRow.Visible = false;
        SelectView(View.Favorites);
    }

    private void SaveFavorites()
    {
        _settings.Favorites = _favorites.Save();
        _settings.Save();
        FavoritesChanged?.Invoke();
    }
}
