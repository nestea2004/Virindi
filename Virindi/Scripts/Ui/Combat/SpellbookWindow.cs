using AcClient.Core.Dat.Spells;
using AcClient.Core.World.Combat;
using Godot;

namespace Virindi.Ui.Combat;

/// <summary>
/// The spellbook, built as AC++'s Spells section, Spellbook page (layouts/windows/spells): 880 by
/// 700; the learned spells in a list at the left (32 high rows on the row pieces, the spell's icon
/// 28, the name 15); at the right the Schools and Levels check boxes that filter it (Self and
/// Other, Harmful and Beneficial narrow it when one of a pair is ticked; Recalls shows only the
/// spells that take you somewhere, Fellowship only those that reach your whole fellowship) and the
/// selected spell's description. Virindi's own: the count beside the Spells heading, By Name (the order), the spell's card
/// on hover, double-click casts (<see cref="CastRequested"/>), and dragging a row carries
/// <c>{"spell": id}</c>, which the action bar accepts. Drag it by its upper row; embedded in the
/// character window (<see cref="Embed"/>) it shows only its page, in the same place.
/// </summary>
public partial class SpellbookWindow : Control
{
    public const string DragKey = "spell";

    private static readonly MagicSchool[] Schools = { MagicSchool.Creature, MagicSchool.Item, MagicSchool.Life, MagicSchool.War, MagicSchool.Void };

    /// <summary>Where the check boxes' columns start, and the last one's end: the third is wide enough for "Fellowship".</summary>
    private static readonly int[] ColumnX = { 0, 96, 188, 300, 400 };

    private readonly SpellData? _data;
    private readonly AcppFrame _frame = new();
    private readonly Control _chrome = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly AcppRowList _list = new(icons: true);
    private readonly Dictionary<MagicSchool, CheckBox> _schoolChecks = new();
    private readonly Dictionary<int, CheckBox> _levelChecks = new();
    private CheckBox _self = null!, _other = null!, _harmful = null!, _beneficial = null!, _recalls = null!, _fellowship = null!, _byName = null!;
    private readonly Details _details;
    private readonly BaseButton _delete;
    private IReadOnlyList<uint> _known = Array.Empty<uint>();
    private bool _embedded, _dragging, _quiet;
    private string _count = "";

    public SpellbookWindow(SpellData? data)
    {
        _data = data;
        WindowPlaces.Keep(this, when: () => !_embedded);
        Theme = Palette.CreateTheme();
        CustomMinimumSize = new Vector2(880, 700);
        Size = CustomMinimumSize;
        MouseFilter = MouseFilterEnum.Stop;

        AddChild(_chrome.At(0, 0, 880, 700));
        var section = new AcppTabRow(section: true) { MouseFilter = MouseFilterEnum.Ignore }.At(4, 12, 872, 34);
        section.Add("Spells");
        _chrome.AddChild(section);
        var tabs = new AcppTabRow { MouseFilter = MouseFilterEnum.Ignore }.At(4, 48, 872, 34);
        tabs.Add("Spellbook");
        _chrome.AddChild(tabs);
        var close = AcuiArt.CloseButton("Close (B)").At(843, 11, 24, 24);
        close.Pressed += () => Visible = false;
        _chrome.AddChild(close);

        var scroll = Acpp.Scroll().At(20, 126, 408, 514);
        scroll.AddChild(_list);
        AddChild(scroll);
        _list.Selected += e => ShowDetails(e.Key is SpellInfo s ? s : null);
        _list.Activated += e => { if (e.Key is SpellInfo s) CastRequested?.Invoke(s.Id); };
        _list.Card = e => e.Key is SpellInfo s ? SpellTooltip.Build(s, e.Icon, footer: "Double-click to cast · drag to the action bar") : null;
        _list.DragData = e => e.Key is SpellInfo s ? (new Godot.Collections.Dictionary { [DragKey] = s.Id }, e.Icon) : null;

        var saved = Acpp.RedButton("Save or Load Spell Bars").At(20, 648, 262, 32);
        saved.TooltipText = "Save your spell bars under a name, or load a saved set: they work on every character and realm";
        saved.Pressed += () => SavedBarsRequested?.Invoke();
        AddChild(saved);

        _delete = Acpp.RedButton("Delete Spell").At(290, 648, 138, 32);
        _delete.TooltipText = "Delete the selected spell from your spellbook for good (asks first)";
        _delete.Pressed += AskDelete;
        AddChild(_delete);

        // Schools: three rows 29 apart, in four columns (ColumnX).
        (string Name, int Col, int Row)[] schoolPlaces = { ("Creature", 0, 0), ("Item", 1, 0), ("Life", 0, 1), ("War", 1, 1), ("Void", 0, 2) };
        for (int i = 0; i < Schools.Length; i++)
        {
            var school = Schools[i];
            var check = Check(schoolPlaces[i].Name, schoolPlaces[i].Col, 130 + 29 * schoolPlaces[i].Row, true);
            check.TooltipText = $"Show {SpellData.SchoolName(school)} spells";
            _schoolChecks[school] = check;
        }
        _self = Check("Self", 2, 130, false, "Only spells cast on yourself (tick one of Self and Other)");
        _other = Check("Other", 2, 159, false, "Only spells cast on others");
        _harmful = Check("Harmful", 3, 130, false, "Only harmful spells (tick one of Harmful and Beneficial)");
        _beneficial = Check("Beneficial", 3, 159, false, "Only beneficial spells");
        _recalls = Check("Recalls", 1, 188, false, "Only recall spells: Lifestone Recall and Sending, portal recalls, town and quest sendings");
        _fellowship = Check("Fellowship", 2, 188, false, "Only spells that reach your whole fellowship");
        _byName = Check("By Name", 3, 188, false, "Sort by name, else by level, highest first");
        int top = Math.Max(8, data?.Table?.Spells.Values.Max(s => s.Level) ?? 8), across = (top + 1) / 2; // level IX on some servers
        for (int level = 1; level <= top; level++)
        {
            var check = Check(level.ToString(), 0, level <= across ? 261 : 290, true, $"Show level {Roman(level)} spells");
            check.Position += new Vector2((level - 1) % across * (400 / across), 0);
            check.Size = new Vector2(400 / across - 4, 24);
            _levelChecks[level] = check;
        }

        _details = new Details().At(452, 363, 408, 317);
        AddChild(_details);
        AddChild(new AcppFrameOverlay(_frame) { Name = "Frame" });
    }

    private CheckBox Check(string text, int col, int y, bool on, string tooltip = "")
    {
        var check = Acpp.Check(text).At(464 + ColumnX[col], y - 5, ColumnX[col + 1] - ColumnX[col] - 2, 24);
        check.SetPressedNoSignal(on);
        check.TooltipText = tooltip;
        check.Toggled += _ => { if (!_quiet) Rebuild(); };
        AddChild(check);
        return check;
    }

    /// <summary>The saved spell bars button was pressed.</summary>
    public event Action? SavedBarsRequested;

    /// <summary>Delete Spell was pressed for the selected spell; nothing is asked or sent yet.</summary>
    public event Action<SpellInfo>? DeleteRequested;

    internal void AskDelete()
    {
        if (_list.SelectedEntry?.Key is SpellInfo s) DeleteRequested?.Invoke(s);
    }

    /// <summary>A spell row was double-clicked.</summary>
    public event Action<uint>? CastRequested;

    /// <summary>Shows these learned spells (ids not in the spell table are listed by number).</summary>
    public void SetSpells(IReadOnlyList<uint> known)
    {
        _known = known;
        Rebuild();
    }

    /// <summary>Shows only one school (null for all).</summary>
    public void SetSchool(MagicSchool? school)
    {
        _quiet = true;
        foreach (var (s, check) in _schoolChecks) check.ButtonPressed = school is null || s == school;
        _quiet = false;
        Rebuild();
    }

    /// <summary>Shows only spells of one level, 1 to 8 (0 for all).</summary>
    public void SetLevel(int level)
    {
        _quiet = true;
        foreach (var (l, check) in _levelChecks) check.ButtonPressed = level == 0 || l == level;
        _quiet = false;
        Rebuild();
    }

    /// <summary>A spell level as the game writes it: I to IX.</summary>
    public static string Roman(int level) => SpellText.Roman(level);

    public void SetSortByName(bool byName) => _byName.ButtonPressed = byName;

    /// <summary>Shows only the recall spells (Lifestone Recall and Sending, portal recalls, sendings), or all.</summary>
    public void SetRecallsOnly(bool on) => _recalls.ButtonPressed = on;

    /// <summary>Shows only the spells that reach the whole fellowship, or all.</summary>
    public void SetFellowshipOnly(bool on) => _fellowship.ButtonPressed = on;

    /// <summary>
    /// For a page of another window (the character window): no frame, tabs or close button, no
    /// dragging; the page keeps its place in window coordinates.
    /// </summary>
    public void Embed()
    {
        _embedded = true;
        _chrome.Visible = false;
        GetNode<Control>("Frame").Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        QueueRedraw();
    }

    private void Rebuild()
    {
        bool onlySelf = _self.ButtonPressed && !_other.ButtonPressed, onlyOther = _other.ButtonPressed && !_self.ButtonPressed;
        bool onlyHarmful = _harmful.ButtonPressed && !_beneficial.ButtonPressed, onlyGood = _beneficial.ButtonPressed && !_harmful.ButtonPressed;
        var spells = _known
            .Select(id => _data?.Spell(id) ?? new SpellInfo(id, $"Spell {id}", "", MagicSchool.None, 0, 0, 0, 0, 0, 0, 0, 0, 0, Array.Empty<uint>()))
            .Where(s => !_schoolChecks.TryGetValue(s.School, out var check) || check.ButtonPressed)
            .Where(s => !_levelChecks.TryGetValue(s.Level, out var check) || check.ButtonPressed)
            .Where(s => !onlySelf || (s.Flags & SpellFlags.SelfTargeted) != 0)
            .Where(s => !onlyOther || (s.Flags & SpellFlags.SelfTargeted) == 0)
            .Where(s => !onlyHarmful || !s.IsBeneficial)
            .Where(s => !onlyGood || s.IsBeneficial)
            .Where(s => !_recalls.ButtonPressed || s.IsRecall)
            .Where(s => !_fellowship.ButtonPressed || s.IsFellowship)
            .ToList();
        var sorted = _byName.ButtonPressed
            ? spells.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            : spells.OrderByDescending(s => s.Level).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase);
        _list.SetEntries(sorted.Select(s => new AcppRowList.Entry(s.Name, _data?.IconTexture(s.IconId), s)));
        if (_list.SelectedEntry is null && _list.Entries.Count > 0) _list.Select(_list.Entries[0].Key);
        else ShowDetails(_list.SelectedEntry?.Key as SpellInfo);
        _count = spells.Count == _known.Count ? $"{_known.Count} spells" : $"{spells.Count} of {_known.Count}";
        QueueRedraw();
    }

    private void ShowDetails(SpellInfo? spell)
    {
        _details.Show(spell, spell is null ? null : _data?.IconTexture(spell.IconId));
        _delete.Disabled = spell is null;
    }

    public override void _Draw()
    {
        if (!_embedded) _frame.Draw(this, new Rect2(Vector2.Zero, Size));
        Acpp.DrawHeading(this, new Vector2(20, 98), "Spells", 330);
        Acpp.DrawText(this, _count, new Rect2(334, 100, 94, 17), 13, Acpp.Muted, align: HorizontalAlignment.Right);
        Acpp.DrawHeading(this, new Vector2(452, 98), "Schools", 860);
        Acpp.DrawHeading(this, new Vector2(452, 229), "Levels", 860);
        Acpp.DrawHeading(this, new Vector2(452, 331), "Spell Description", 860);
        Acpp.DrawNine(this, "list_box", new Rect2(20, 126, 408, 514));
        Acpp.DrawNine(this, "inset", new Rect2(452, 363, 408, 317));
    }

    public override void _GuiInput(InputEvent e)
    {
        if (_embedded) return;
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
        {
            _dragging = b.Pressed && b.Position.Y < 46;
            if (b.Pressed) MoveToFront();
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
        // Kept on screen when shown (it is placed for a smaller window by its owner).
        if (what == NotificationVisibilityChanged && Visible && !_embedded && GetParent() is Control)
            Position = Position.Clamp(Vector2.Zero, (GetParentAreaSize() - Size).Max(Vector2.Zero));
    }

    /// <summary>
    /// The selected spell's description in the inset: its icon (32) and name in gold, then
    /// School, Difficulty, Base Mana, Target and Level as rows 28 high (every other one shaded),
    /// the values bold green at the right; the spell's text under them.
    /// </summary>
    private sealed partial class Details : Control
    {
        private SpellInfo? _spell;
        private Texture2D? _icon;
        private readonly Label _text;

        public Details()
        {
            MouseFilter = MouseFilterEnum.Ignore;
            TextureFilter = TextureFilterEnum.Linear;
            _text = Acpp.Text("", 15, Acpp.Ink, rect: new Rect2(12, 200, 384, 100), wrap: 384, lineStep: 21);
            AddChild(_text);
        }

        public void Show(SpellInfo? spell, Texture2D? icon)
        {
            _spell = spell;
            _icon = icon;
            _text.Text = spell?.Description ?? "";
            QueueRedraw();
        }

        public override void _Draw()
        {
            if (_spell is not { } s)
            {
                Acpp.DrawText(this, "Select a spell to read about it.", new Rect2(12, 18, 384, 17), 15, Acpp.Muted);
                return;
            }
            if (_icon is not null) DrawTextureRect(_icon, new Rect2(12, 10, 32, 32), false);
            Acpp.DrawText(this, s.Name, new Rect2(54, 18, 342, 17), 15, Acpp.Gold);
            var rows = new List<(string, string)>
            {
                ("School", SpellTooltip.SchoolTitle(s.School) is { Length: > 0 } school ? school : "None"),
                ("Difficulty", s.Power.ToString("N0")),
                ("Base Mana", s.BaseMana > 0 ? s.BaseMana.ToString("N0") : "None"),
                ("Target", SpellText.Targets(s) is { Length: > 0 } t ? t : "-"),
                ("Level", s.Level > 0 ? Roman(s.Level) : "-"),
            };
            for (int i = 0; i < rows.Count; i++)
            {
                float y = 50 + 28 * i;
                if (i % 2 == 0) DrawRect(new Rect2(12, y, 384, 28), Acpp.DetailShade);
                Acpp.DrawText(this, rows[i].Item1, new Rect2(12, y + 5, 200, 17), 15, Acpp.Ink);
                Acpp.DrawText(this, rows[i].Item2, new Rect2(12, y + 5, 384, 17), 15, Acpp.Green, true, HorizontalAlignment.Right);
            }
        }
    }
}
