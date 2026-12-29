using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// Named profiles (LifeTank's profile manager): save the whole macro's settings under a name,
/// load them on any character, or copy another character's settings onto this one.
/// </summary>
public partial class ProfilesPage : LifeTankPage
{
    public override string Title => "Profiles";
    public override int Order => 85;

    private ProfileStore _store = null!;
    private VBoxContainer _profiles = null!, _characters = null!;
    private Label _status = null!;
    private string? _usdFolder;

    protected override void Build(Control content)
    {
        _store = new ProfileStore(Driver);
        var column = SocialPageKit.Column(content);

        column.AddChild(MenuKit.Heading("Save as"));
        var save = SocialPageKit.Row();
        var name = MenuKit.Field("Profile name", 300, 40);
        save.AddChild(name);
        save.AddChild(MenuKit.Button("Save", () =>
        {
            string n = ProfileStore.Clean(name.Text);
            Say(n != "" && _store.Save(n) ? $"Saved \"{n}\"." : "Type a name (letters, digits, spaces).");
            name.Text = "";
            Fill();
        }));
        column.AddChild(save);
        column.AddChild(_status = MenuKit.Text("", MenuKit.Value));
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        BuildUsd(column);
        BuildGear(column);

        column.AddChild(MenuKit.Heading("Saved profiles"));
        _profiles = new VBoxContainer();
        _profiles.AddThemeConstantOverride("separation", 4);
        column.AddChild(_profiles);

        column.AddChild(MenuKit.Heading("Copy from a character"));
        column.AddChild(MenuKit.Text("Loading replaces every LifeTank setting of this character; the macro stops first.", MenuKit.Muted));
        _characters = new VBoxContainer();
        _characters.AddThemeConstantOverride("separation", 4);
        column.AddChild(_characters);
        Fill();
    }

    private void BuildUsd(Control column)
    {
        column.AddChild(MenuKit.Heading("Virindi Tank character settings (.usd)"));
        var help = MenuKit.Text("Import stops the macro and replaces the monster list and supported settings. " +
            "Your equipment, route, meta and loot rules stay in place. Save a named profile first to keep a copy.", MenuKit.Muted);
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(help);
        _usdFolder ??= Engine.Context.TryModule<MetaModule>()?.Settings.Folder ?? new MetaSettings().Folder;
        var path = SocialPageKit.Row();
        var folder = MenuKit.Field("Virindi Tank folder");
        folder.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        folder.Text = _usdFolder;
        var pick = new OptionButton { FitToLongestItem = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var files = SocialPageKit.Row();
        var import = MenuKit.Button("Import", () =>
        {
            if (pick.Selected < 0 || _usdFolder is null) return;
            try
            {
                string file = pick.GetItemText(pick.Selected);
                var profile = VTankCharacterProfile.Load(System.IO.Path.Combine(_usdFolder, file));
                if (Engine.Running) Engine.Stop();
                var result = profile.Apply(Engine.Context);
                Engine.Load(Engine.Save()); // refresh the settings bound to the other pages
                Changed();
                Say($"{file}  {result.Summary}");
            }
            catch (Exception ex) { Say($"Couldn't import character settings. {ex.Message}"); }
        });
        void RefreshFiles()
        {
            _usdFolder = folder.Text.Trim();
            pick.Clear();
            try
            {
                if (System.IO.Directory.Exists(_usdFolder))
                    foreach (string file in System.IO.Directory.EnumerateFiles(_usdFolder)
                        .Where(f => f.EndsWith(".usd", StringComparison.OrdinalIgnoreCase))
                        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                        pick.AddItem(System.IO.Path.GetFileName(file));
                if (pick.ItemCount == 0) Say("No .usd profiles found. Choose another folder and refresh.");
            }
            catch (Exception ex) { Say($"Couldn't list .usd profiles. {ex.Message}"); }
            import.Disabled = pick.ItemCount == 0;
        }
        folder.TextSubmitted += _ => RefreshFiles();
        folder.TextChanged += _ => import.Disabled = true;
        path.AddChild(folder);
        path.AddChild(MenuKit.Button("Refresh", RefreshFiles, low: true));
        column.AddChild(path);
        files.AddChild(pick);
        files.AddChild(import);
        column.AddChild(files);
        RefreshFiles();
    }

    private Label? _gearStatus;

    public override void Refresh()
    {
        if (_gearStatus != null && Engine.TryModule<EquipmentModule>() is { } gear)
            _gearStatus.Text = gear.Status;
    }

    private void BuildGear(Control column)
    {
        if (Engine.TryModule<EquipmentModule>() is not { } gear) return;
        column.AddChild(MenuKit.Heading("Equipment profiles"));
        var help = MenuKit.Text("Capture the gear you wear in this LifeTank profile. External .utl files use Keep rules. " +
            "Loading replaces only conflicting slots and updates combat weapons.", MenuKit.Muted);
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(help);
        var name = MenuKit.Field("Current gear name", maxLength: 128);
        var folder = MenuKit.Field("UtilityBelt equipment folder");
        name.SizeFlagsHorizontal = folder.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        folder.Text = gear.Settings.Folder;
        var pick = new OptionButton { FitToLongestItem = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        void ListGear()
        {
            pick.Clear();
            try
            {
                foreach (string n in gear.Profiles(Engine.Context)) pick.AddItem(n);
            }
            catch (Exception ex) { Say($"Could not list equipment profiles. {ex.Message}"); }
        }
        void ApplyFolder()
        {
            gear.Settings.Folder = folder.Text.Trim();
            Changed();
            ListGear();
        }
        var paths = SocialPageKit.Row();
        paths.AddChild(folder);
        paths.AddChild(MenuKit.Button("Refresh", ApplyFolder, low: true));
        folder.TextSubmitted += _ => ApplyFolder();
        column.AddChild(paths);

        var capture = SocialPageKit.Row();
        capture.AddChild(name);
        capture.AddChild(MenuKit.Button("Capture", () =>
        {
            gear.Command(Engine.Context, "create " + name.Text.Trim());
            Changed();
            ListGear();
            for (int i = 0; i < pick.ItemCount; i++)
                if (pick.GetItemText(i).Equals(name.Text.Trim(), StringComparison.OrdinalIgnoreCase)) pick.Select(i);
        }));
        column.AddChild(capture);
        void Run(string action)
        {
            if (pick.Selected >= 0) gear.Command(Engine.Context, action + " " + pick.GetItemText(pick.Selected));
        }
        var choose = SocialPageKit.Row();
        choose.AddChild(pick);
        choose.AddChild(MenuKit.Button("Test", () => Run("test"), 58, low: true));
        choose.AddChild(MenuKit.Button("Equip", () => Run("load"), 66));
        choose.AddChild(MenuKit.Button("Cancel", () => gear.Command(Engine.Context, "cancel"), 76, low: true));
        column.AddChild(choose);
        _gearStatus = MenuKit.Text(gear.Status, MenuKit.Value);
        _gearStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(_gearStatus);
        ListGear();
    }

    private void Fill()
    {
        Rows(_profiles, _store.List(), "No saved profiles yet.", n => (_store.Load(n), $"Loaded \"{n}\"."), n => _store.Delete(n));
        string me = Engine.Host.Player?.Name ?? "";
        Rows(_characters, _store.Characters().Where(c => !c.Equals(me, StringComparison.OrdinalIgnoreCase)).ToList(),
            "No other character has LifeTank settings.", n => (_store.LoadCharacter(n), $"Copied {n}'s settings."), null);
    }

    private void Rows(VBoxContainer box, IReadOnlyList<string> names, string empty, Func<string, (bool, string)> load, Func<string, bool>? delete)
    {
        foreach (var child in box.GetChildren()) child.QueueFree();
        if (names.Count == 0) { box.AddChild(MenuKit.Text(empty, MenuKit.Muted)); return; }
        foreach (var n in names)
        {
            var row = SocialPageKit.Row(8);
            row.AddChild(new Label { Text = n, CustomMinimumSize = new Vector2(300, 0) });
            row.AddChild(MenuKit.Button("Load", () => { var (ok, text) = load(n); Say(ok ? text : $"Couldn't load \"{n}\"."); }, 80, low: true));
            if (delete is not null) row.AddChild(MenuKit.Button("Delete", () => { Say(delete(n) ? $"Deleted \"{n}\"." : $"Couldn't delete \"{n}\"."); Fill(); }, 80, low: true));
            box.AddChild(row);
        }
    }

    private void Say(string text) => _status.Text = text;

    public override void _Notification(int what)
    {
        // The files may have changed (another character, "/lt profile save"): list them again when shown.
        if (what == NotificationVisibilityChanged && _store is not null && IsVisibleInTree()) Fill();
    }
}
