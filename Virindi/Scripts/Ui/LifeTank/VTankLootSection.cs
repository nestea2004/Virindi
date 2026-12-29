using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.VTank.Loot;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// The VTank profile page's parts: the switch that lets a VTClassic loot profile (.utl) decide, the
/// profiles in the VirindiTank folder (filtered; a click loads one and puts it in use), and its rules.
/// </summary>
internal sealed class VTankLootSection(LootModule loot, Action changed)
{
    private LootSettings S => loot.Settings;
    private VBoxContainer _files = null!;
    private Label _status = null!, _rulesTitle = null!;
    private ItemList _rules = null!;
    private LineEdit _ruleFilter = null!;
    private string _fileFilter = "";
    private readonly List<(string File, Button Pick)> _picks = new();
    private CheckBox _use = null!;
    private string _shownPath = "";
    private VTankLootProfile? _shown;
    private string _shownName = "";

    /// <summary>The options, for the page's left column.</summary>
    public Control BuildOptions()
    {
        var column = LootKit.Column(4);
        column.AddChild(MenuKit.Heading("Profiles (.utl)"));
        var use = _use = MenuKit.Check("Use a VTank loot profile", S.UseVTankProfile, v =>
        {
            S.UseVTankProfile = v;
            changed();
            UpdateStatus();
        });
        use.TooltipText = "The profile decides what to keep, salvage and sell; My rules are not used.";
        column.AddChild(use);

        var filter = LootKit.Name("", "Filter", v => { _fileFilter = v; ShowFiles(); }, 0);
        filter.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        column.AddChild(filter);

        var (box, rows) = LootKit.List(340);
        box.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _files = rows;
        column.AddChild(box);

        _status = MenuKit.Text("", MenuKit.Muted, size: MenuKit.BodySize - 2);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.CustomMinimumSize = new Vector2(10, 0);
        column.AddChild(_status);

        string path = S.VTankProfilePath;
        // Development aid: --vtank-loot=<file> shows that profile (nothing is saved).
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--vtank-loot=", StringComparison.Ordinal)) is { } arg)
            path = arg["--vtank-loot=".Length..];
        ShowFiles();
        Show(path);
        return column;
    }

    /// <summary>The loaded profile's rules, for the page's right column.</summary>
    public Control BuildRules()
    {
        var column = LootKit.Column(4);
        column.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        var head = LootKit.Row(8);
        _rulesTitle = MenuKit.Text("", MenuKit.Gold, bold: true);
        _rulesTitle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _rulesTitle.ClipText = true;
        head.AddChild(_rulesTitle);
        _ruleFilter = MenuKit.Field("Find rule", 150);
        _ruleFilter.TextChanged += _ => ShowRules();
        head.AddChild(_ruleFilter);
        column.AddChild(head);

        var box = new PanelContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 400) };
        box.AddThemeStyleboxOverride("panel", MenuKit.DarkListBox());
        _rules = new ItemList
        {
            MaxTextLines = 1, SelectMode = ItemList.SelectModeEnum.Single, FocusMode = Control.FocusModeEnum.None,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        _rules.AddThemeStyleboxOverride("panel", new StyleBoxEmpty { ContentMarginLeft = 6, ContentMarginRight = 4, ContentMarginTop = 4, ContentMarginBottom = 4 });
        _rules.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        _rules.AddThemeStyleboxOverride("selected", new StyleBoxFlat { BgColor = MenuKit.RowSelected });
        _rules.AddThemeStyleboxOverride("selected_focus", new StyleBoxFlat { BgColor = MenuKit.RowSelected });
        _rules.AddThemeStyleboxOverride("hovered", new StyleBoxFlat { BgColor = MenuKit.RowHover });
        _rules.AddThemeFontSizeOverride("font_size", MenuKit.BodySize - 2);
        _rules.AddThemeColorOverride("font_color", MenuKit.Ink);
        _rules.AddThemeColorOverride("font_selected_color", MenuKit.Gold);
        _rules.AddThemeColorOverride("font_hovered_color", MenuKit.Gold);
        _rules.AddThemeConstantOverride("v_separation", 3);
        box.AddChild(_rules);
        column.AddChild(box);
        ShowRules();
        return column;
    }

    private IEnumerable<string> ProfileFiles()
    {
        string folder = S.VTankProfileFolder.Trim();
        if (folder.Length == 0 || !Directory.Exists(folder)) return Array.Empty<string>();
        try
        {
            return Directory.EnumerateFiles(folder, "*.utl", SearchOption.AllDirectories)
                .OrderBy(f => Path.GetRelativePath(folder, f), StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    private string _listed = "";

    /// <summary>Follows changes made elsewhere: the folder (Profiles tab), the profile (a meta's "/vt loot load") and the looting switch.</summary>
    public void Refresh()
    {
        if (_listed != S.VTankProfileFolder) ShowFiles();
        _use.SetPressedNoSignal(S.UseVTankProfile);
        if (_shownPath != S.VTankProfilePath) Show(S.VTankProfilePath);
        UpdateStatus();
    }

    private void ShowFiles()
    {
        if (_files is null) return;
        _listed = S.VTankProfileFolder;
        LootKit.Clear(_files);
        _picks.Clear();
        string folder = S.VTankProfileFolder.Trim();
        var files = ProfileFiles().ToList();
        var shown = files.Where(f => _fileFilter.Length == 0 || Path.GetRelativePath(folder, f).Contains(_fileFilter, StringComparison.OrdinalIgnoreCase)).ToList();
        if (files.Count == 0)
            _files.AddChild(MenuKit.Text(Directory.Exists(folder) ? "No .utl profiles in this folder." : "Folder not found: set it on the Profiles tab.", MenuKit.Muted));
        else if (shown.Count == 0)
            _files.AddChild(MenuKit.Text("Nothing matches the filter.", MenuKit.Muted));
        foreach (string file in shown)
        {
            string name = Path.GetRelativePath(folder, file)[..^4];
            var pick = new Button
            {
                Text = name, Flat = true, Alignment = HorizontalAlignment.Left, FocusMode = Control.FocusModeEnum.None,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, CustomMinimumSize = new Vector2(0, 22),
            };
            pick.AddThemeFontSizeOverride("font_size", MenuKit.BodySize - 2);
            pick.AddThemeColorOverride("font_hover_color", MenuKit.Gold);
            pick.Pressed += () => Load(file);
            _picks.Add((file, pick));
            pick.TooltipText = file;
            _files.AddChild(pick);
        }
        MarkShown();
        UpdateStatus();
    }

    /// <summary>The loaded profile's row in gold.</summary>
    private void MarkShown()
    {
        foreach (var (file, pick) in _picks)
            pick.AddThemeColorOverride("font_color", string.Equals(file, _shownPath, StringComparison.OrdinalIgnoreCase) ? MenuKit.Gold : MenuKit.Ink);
    }

    /// <summary>Loads a profile and puts it in use, as "/vt loot load" does.</summary>
    private void Load(string file)
    {
        S.VTankProfilePath = file;
        S.UseVTankProfile = true;
        _use.SetPressedNoSignal(true);
        changed();
        Show(file);
    }

    private void Show(string path)
    {
        _shownPath = path;
        _shown = path.Length > 0 ? loot.LoadProfile(path) : null;
        MarkShown();
        _shownName = Path.GetFileNameWithoutExtension(path);
        ShowRules();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (_status is null) return;
        if (loot.ProfileError is { } error && _shown is null && _shownPath.Length > 0)
        {
            _status.Text = $"Can't read {_shownName}: {error}";
            _status.AddThemeColorOverride("font_color", MenuKit.Warning);
            return;
        }
        _status.AddThemeColorOverride("font_color", MenuKit.Muted);
        if (_shown is not { } p)
        {
            _status.Text = S.UseVTankProfile ? "On, but no profile is loaded: click one above." : "Off: My rules decide.";
            return;
        }
        int off = p.Rules.Count(r => r.Disabled);
        int cant = p.Rules.Count(r => !r.Disabled && r.Unsupported.Any());
        string text = $"{_shownName}: {p.Rules.Count} rules ({off} off)";
        if (cant > 0) text += $", {cant} can't be checked here";
        if (p.Truncated) text += ", file ends early";
        text += S.UseVTankProfile ? ". In use." : ". Not in use (turn it on above).";
        if (S.UseVTankProfile && !S.EnableLooting)
        {
            text += " Looting itself is off: turn on \"Enable looting\" on the Looting view.";
            _status.AddThemeColorOverride("font_color", MenuKit.Warning);
        }
        _status.Text = text;
    }

    private void ShowRules()
    {
        if (_rules is null) return;
        _rules.Clear();
        if (_shown is not { } p)
        {
            _rulesTitle.Text = "VTank rules";
            _rules.AddItem("Click a profile to load it and see its rules.", selectable: false);
            _rules.SetItemCustomFgColor(0, MenuKit.Muted);
            return;
        }
        string find = _ruleFilter?.Text.Trim() ?? "";
        int shown = 0;
        foreach (var rule in p.Rules)
        {
            string reqs = string.Join("; ", rule.Requirements.Where(q => q.Type != VTankLootRuleType.DisabledRule).Select(q => q.ToString()));
            string name = rule.Name.Trim().Length > 0 ? rule.Name.Trim() : "(no name)";
            if (find.Length > 0 && !name.Contains(find, StringComparison.OrdinalIgnoreCase) && !reqs.Contains(find, StringComparison.OrdinalIgnoreCase)) continue;
            int i = _rules.AddItem($"{name}   [{rule.ActionText}]{(rule.Disabled ? "  off" : "")}    {(reqs.Length > 0 ? reqs : "always")}");
            _rules.SetItemTooltip(i, $"{name}\n{rule.ActionText}\n" + string.Join("\n", rule.Requirements.Select(q => q.ToString())));
            if (rule.Disabled) _rules.SetItemCustomFgColor(i, MenuKit.Disabled);
            else if (rule.Unsupported.Any()) _rules.SetItemCustomFgColor(i, MenuKit.Warning);
            shown++;
        }
        _rulesTitle.Text = find.Length > 0 ? $"VTank rules: {_shownName} ({shown} of {p.Rules.Count})" : $"VTank rules: {_shownName} ({p.Rules.Count})";
    }
}
