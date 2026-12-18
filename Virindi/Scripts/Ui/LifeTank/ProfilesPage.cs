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
