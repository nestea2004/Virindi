using AcClient.Core.World.Combat;
using Godot;

namespace Virindi.Ui.Combat;

/// <summary>
/// Saved spell bars: names the eight bars as they are now, and puts a saved set on whichever
/// character is playing. Opened from the spellbook and from the number beside the spell bar.
/// Before a load, the bars being replaced are kept as <see cref="Backup"/>.
/// </summary>
public partial class SpellBarsWindow : Control
{
    /// <summary>The set the last load replaced; loading it takes that load back.</summary>
    public const string Backup = "Before last load";

    private const float W = 440, H = 420;
    private readonly Func<Spellbook> _book;
    private readonly Func<SpellBarSet, string> _load;
    private readonly AcppFrame _frame = new();
    private readonly AcppRowList _list = new(icons: false);
    private readonly LineEdit _name;
    private readonly Button _save, _loadButton, _delete;
    private readonly Label _status;
    private List<SpellBarSet> _sets = new();
    private string? _armedDelete, _armedReplace;
    private bool _dragging;

    /// <param name="book">The character's spell bars.</param>
    /// <param name="load">Puts a set on the bars and says what happened.</param>
    public SpellBarsWindow(Func<Spellbook> book, Func<SpellBarSet, string> load)
    {
        _book = book;
        _load = load;
        WindowPlaces.Keep(this);
        Theme = Virindi.Ui.Options.MenuKit.Theme;
        CustomMinimumSize = new Vector2(W, H);
        Size = CustomMinimumSize;
        MouseFilter = MouseFilterEnum.Stop;

        var close = AcuiArt.CloseButton("Close").At(W - 37, 11, 24, 24);
        close.Pressed += () => Visible = false;
        AddChild(close);

        var scroll = Acpp.Scroll().At(20, 52, W - 40, 192);
        scroll.AddChild(_list);
        AddChild(scroll);
        _list.Selected += _ => { Disarm(); _name!.Text = Selected?.Name == Backup ? "" : Selected?.Name ?? ""; UpdateButtons(); };
        _list.Activated += _ => LoadSelected();

        _loadButton = Button("Load", 20, 252, 196, "Put the selected set on this character's eight spell bars (double-click does too)");
        _loadButton.Pressed += LoadSelected;
        _delete = Button("Delete", W - 216, 252, 196, "Delete the selected set");
        _delete.Pressed += DeleteSelected;

        _name = new LineEdit { PlaceholderText = "Name for these bars", MaxLength = 32 }.At(20, 296, W - 40 - 128, 32);
        _name.TextChanged += _ => { Disarm(); UpdateButtons(); };
        _name.TextSubmitted += _ => SaveNamed();
        AddChild(_name);
        _save = Button("Save", W - 140, 296, 120, "Save this character's eight spell bars under this name");
        _save.Pressed += SaveNamed;

        _status = Acpp.Text("", 14, Acpp.Muted, rect: new Rect2(20, 338, W - 40, 66), wrap: W - 40, lineStep: 20);
        AddChild(_status);
        AddChild(new AcppFrameOverlay(_frame));
    }

    private Button Button(string text, float x, float y, float w, string tooltip)
    {
        var b = Acpp.RedButton(text).At(x, y, w, 32);
        b.TooltipText = tooltip;
        AddChild(b);
        return b;
    }

    private SpellBarSet? Selected => _list.SelectedEntry?.Key is string name ? _sets.Find(s => s.Name == name) : null;

    /// <summary>Opens (reading the saved sets again: another client may have changed them) or closes.</summary>
    public void Toggle()
    {
        Visible = !Visible;
        if (!Visible) return;
        MoveToFront();
        Refresh();
        Say(_sets.Count == 0 ? "Name your bars and press Save. They can then be loaded on any character, on any realm." : "");
    }

    private void Refresh(string? select = null)
    {
        _sets = SpellBarFiles.List();
        _list.SetEntries(_sets.Select(s => new AcppRowList.Entry($"{s.Name}  ({s.Count} {(s.Count == 1 ? "spell" : "spells")})", null, s.Name, s.Name == Backup ? Acpp.Muted : null)));
        if (select is not null) _list.Select(select, notify: false);
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _loadButton.Disabled = _delete.Disabled = Selected is null;
        _save.Disabled = SpellBarSet.FileName(_name.Text) == "";
    }

    private void Disarm()
    {
        _armedDelete = _armedReplace = null;
        _delete.Text = "Delete";
        _save.Text = "Save";
    }

    private void SaveNamed()
    {
        string name = SpellBarSet.FileName(_name.Text);
        if (name == "") return;
        var set = SpellBarSet.Of(name, _book());
        if (set.Count == 0) { Say("There are no spells on this character's bars to save."); return; }
        if (_armedReplace != name && _sets.Find(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } old)
        {
            Disarm();
            _armedReplace = name;
            _save.Text = "Replace";
            Say($"\"{old.Name}\" is already saved. Press Replace to save these bars over it.");
            return;
        }
        Disarm();
        bool saved = SpellBarFiles.Save(set);
        Refresh(name);
        _name.ReleaseFocus();
        Say(saved ? $"Saved {set.Count} spells as \"{name}\"." : "Couldn't write the file.");
    }

    private void LoadSelected()
    {
        if (Selected is not { } set) return;
        Disarm();
        var before = SpellBarSet.Of(Backup, _book());
        if (before.Count > 0 && !SpellBarFiles.Save(before))
        {
            Say("Not loaded: the bars you have now couldn't be backed up first.");
            return;
        }
        string result = _load(set);
        Refresh(set.Name);
        Say(result);
    }

    private void DeleteSelected()
    {
        if (Selected is not { } set) return;
        if (_armedDelete != set.Name)
        {
            Disarm();
            _armedDelete = set.Name;
            _delete.Text = "Really delete?";
            return;
        }
        Disarm();
        bool gone = SpellBarFiles.Delete(set.Name);
        Refresh();
        Say(gone ? $"Deleted \"{set.Name}\"." : "Couldn't delete the file.");
    }

    /// <summary>For previews: saves under "War mage", then (given a change to make first) loads it back.</summary>
    internal void Preview(Action? change)
    {
        _name.Text = "War mage";
        SaveNamed();
        if (_armedReplace is not null) SaveNamed();
        if (change is null) return;
        change();
        LoadSelected();
    }

    private void Say(string text) => _status.Text = text;

    public override void _Draw()
    {
        _frame.Draw(this, new Rect2(Vector2.Zero, Size));
        Acpp.DrawHeading(this, new Vector2(20, 18), "Saved Spell Bars", W - 50);
        Acpp.DrawNine(this, "list_box", new Rect2(20, 52, W - 40, 192));
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
        {
            _dragging = b.Pressed && b.Position.Y < 46;
            if (b.Pressed) _name.ReleaseFocus();
            AcceptEvent();
        }
        else if (e is InputEventMouseMotion m && _dragging && !GameSettings.Current.LockWindows)
        {
            Position = (Position + m.Relative).Clamp(Vector2.Zero, (GetParentAreaSize() - Size).Max(Vector2.Zero));
            WindowPlaces.Dragged(this);
            AcceptEvent();
        }
    }

    public override void _Notification(int what)
    {
        if (what != NotificationVisibilityChanged || !IsInsideTree()) return;
        if (!Visible) { _name.ReleaseFocus(); Disarm(); }
        else if (GetParent() is Control) Position = Position.Clamp(Vector2.Zero, (GetParentAreaSize() - Size).Max(Vector2.Zero));
    }
}
