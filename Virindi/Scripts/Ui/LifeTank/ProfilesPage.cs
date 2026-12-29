using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.Automation.VTank;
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
    private OptionButton _usd = null!;
    private Button _import = null!;
    private Label _folders = null!;

    protected override void Build(Control content)
    {
        _store = new ProfileStore(Driver);
        var column = SocialPageKit.Column(content);

        column.AddChild(MenuKit.Heading("LifeTank profiles"));
        var save = SocialPageKit.Row();
        var name = MenuKit.Field("Profile name", 300, 40);
        save.AddChild(name);
        save.AddChild(MenuKit.Button("Save as", () =>
        {
            string n = ProfileStore.Clean(name.Text);
            Say(n != "" && _store.Save(n) ? $"Saved \"{n}\"." : "Type a name (letters, digits, spaces).");
            name.Text = "";
            Fill();
        }));
        column.AddChild(save);
        column.AddChild(_status = MenuKit.Text("", MenuKit.Value));
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        _profiles = new VBoxContainer();
        _profiles.AddThemeConstantOverride("separation", 4);
        column.AddChild(_profiles);

        BuildVTank(column);

        column.AddChild(MenuKit.Heading("Copy from a character"));
        column.AddChild(MenuKit.Text("Loading replaces every LifeTank setting of this character; the macro stops first.", MenuKit.Muted));
        _characters = new VBoxContainer();
        _characters.AddThemeConstantOverride("separation", 4);
        column.AddChild(_characters);
        Fill();
    }

    /// <summary>The one place for VirindiTank's folder: metas, routes, loot profiles and character settings are all read from it.</summary>
    private void BuildVTank(Control column)
    {
        column.AddChild(MenuKit.Heading("Virindi Tank"));
        var place = SocialPageKit.Row();
        place.AddChild(MenuKit.Text("Folder", MenuKit.Ink));
        var folder = MenuKit.Field("Virindi Tank folder");
        folder.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        folder.Text = Meta.Folder;
        folder.TooltipText = "Where your .met, .nav, .utl and .usd files are. They are only read, never changed.";
        void SetFolder()
        {
            string path = folder.Text.Trim().Trim('"');
            if (path.Length == 0) path = new MetaSettings().Folder;
            folder.Text = Meta.Folder = path;
            if (Engine.TryModule<NavModule>() is { } nav) nav.Settings.VTankFolder = path;
            if (Engine.TryModule<LootModule>() is { } loot) loot.Settings.VTankProfileFolder = path;
            Changed();
            ListUsd();
        }
        folder.TextSubmitted += _ => SetFolder();
        place.AddChild(folder);
        place.AddChild(MenuKit.Button("Use", SetFolder, min: 90));
        column.AddChild(place);
        column.AddChild(_folders = MenuKit.Text("", MenuKit.Muted));
        _folders.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        var files = SocialPageKit.Row();
        files.AddChild(MenuKit.Text("Character settings", MenuKit.Ink));
        files.AddChild(_usd = new OptionButton { FitToLongestItem = false, SizeFlagsHorizontal = SizeFlags.ExpandFill });
        files.AddChild(_import = MenuKit.Button("Import", ImportUsd, min: 90));
        _import.TooltipText = "Stops the macro and replaces the monster list and the settings LifeTank knows. Your equipment, route, meta and loot rules stay. Save a profile first to keep a copy.";
        column.AddChild(files);
        ListUsd();
    }

    private MetaSettings Meta => Engine.Module<MetaModule>().Settings;

    private void ListUsd()
    {
        _usd.Clear();
        bool found = System.IO.Directory.Exists(Meta.Folder);
        try
        {
            if (found)
                foreach (string file in System.IO.Directory.EnumerateFiles(Meta.Folder)
                    .Where(f => f.EndsWith(".usd", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    _usd.AddItem(System.IO.Path.GetFileName(file));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Say($"Couldn't list the .usd files. {ex.Message}"); }
        _import.Disabled = _usd.ItemCount == 0;
        // Older profiles could have a folder for each: say so until one is chosen for all.
        var others = new List<string>();
        if (Engine.TryModule<NavModule>() is { } nav && !Same(nav.Settings.VTankFolder)) others.Add("Routes: " + nav.Settings.VTankFolder);
        if (Engine.TryModule<LootModule>() is { } loot && !Same(loot.Settings.VTankProfileFolder)) others.Add("Loot profiles: " + loot.Settings.VTankProfileFolder);
        _folders.Text = !found ? "Folder not found." : others.Count > 0 ? string.Join("\n", others) + "\nPress Use to read everything from the folder above." : "";
        _folders.Visible = _folders.Text.Length > 0;
        bool Same(string other) => other.TrimEnd('\\', '/').Equals(Meta.Folder.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    private void ImportUsd()
    {
        if (_usd.Selected < 0) return;
        try
        {
            string file = _usd.GetItemText(_usd.Selected);
            var profile = VTankCharacterProfile.Load(System.IO.Path.Combine(Meta.Folder, file));
            if (Engine.Running) Engine.Stop();
            var result = profile.Apply(Engine.Context);
            Engine.Load(Engine.Save()); // refresh the settings bound to the other pages
            Changed();
            Say($"{file}  {result.Summary}");
        }
        catch (Exception ex) { Say($"Couldn't import character settings. {ex.Message}"); }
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
