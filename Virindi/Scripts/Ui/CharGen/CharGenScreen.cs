using AcClient.Core.Dat.CharGen;
using AcClient.Core.Messages;
using AcClient.Core.World;
using Godot;
using Virindi.Ui.Character;
using Feature = AcClient.Core.Dat.CharGen.CharGenDraft.Feature;

namespace Virindi.Ui.CharGen;

/// <summary>
/// Character creation, laid out like the classic MMO screen: heritages and gender down the
/// left, the new character on a plinth in their home town in the middle (drag to turn), and
/// the steps on the right: Appearance (arrows through every look), Profession (the dat's
/// templates), Attributes and Skills. Name, Randomize, Back and Create run along the bottom.
/// </summary>
public partial class CharGenScreen : Node
{
    public enum Page { Appearance, Profession, Attributes, Skills }

    private const uint HumanMotionTable = 0x09000001;

    private readonly Main _main;
    private readonly CharGenDraft _draft;
    private readonly CharacterData _data;
    private readonly Func<CharacterCreateRequest, Task<CharacterCreateResponse>> _create;
    private readonly Action _back;
    private readonly Dictionary<uint, PaletteSet?> _paletteSets = new();
    private readonly Dictionary<uint, ClothingTable?> _clothing = new();
    private readonly Dictionary<Page, Button> _tabs = new();
    private readonly Dictionary<Heritage, Button> _heritageButtons = new();
    private readonly List<Button> _genderButtons = new();
    private readonly bool _grabFocus;
    private Page _page;
    private TownBackdrop _backdrop = null!;
    private VBoxContainer _pageBox = null!;
    private Label _status = null!, _credits = null!, _heritageText = null!, _title = null!;
    private LineEdit _name = null!;
    private OptionButton _town = null!;
    private Button _accept = null!;
    private bool _lookDirty = true, _pageDirty = true, _busy;
    private int _townHeritage = -1;

    /// <param name="create">Sends the character to the server.</param>
    /// <param name="back">Leaves without creating (back to character select).</param>
    public CharGenScreen(Main main, CharGenDraft draft, Func<CharacterCreateRequest, Task<CharacterCreateResponse>> create, Action back, Page page = Page.Appearance, bool grabFocus = true)
    {
        _main = main;
        _draft = draft;
        _data = CharacterData.For(main.Dats!);
        _create = create;
        _back = back;
        _page = page;
        _grabFocus = grabFocus;
        _draft.Changed += () => { _lookDirty = true; _pageDirty = true; };
    }

    /// <summary>The draft for a server's dats, or null (with a reason) when the dats lack the tables.</summary>
    public static CharGenDraft? NewDraft(Main main, out string? problem)
    {
        problem = null;
        try
        {
            var data = CharGenData.Load(main.Dats!.Portal);
            var skills = CharacterData.For(main.Dats).Rules?.SkillTable;
            if (data is null || skills is null || data.Heritages.Count == 0) { problem = "The portal dat has no character generation table."; return null; }
            return new CharGenDraft(data, skills);
        }
        catch (Exception ex)
        {
            problem = $"Could not read the character generation table: {ex.Message}";
            return null;
        }
    }

    public override void _Ready()
    {
        _backdrop = new TownBackdrop(_main, pedestal: true);
        AddChild(_backdrop);
        BuildUi();
        ShowPage(_page);
    }

    public override void _Process(double delta)
    {
        if (_lookDirty) { _lookDirty = false; RefreshLook(); }
        if (_pageDirty) { _pageDirty = false; RefreshPanels(); }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) _back();
    }

    // ------------------------------------------------------------------ the figure

    private void RefreshLook()
    {
        var look = _draft.Look(PaletteSetFor, ClothingFor);
        _backdrop.ShowCharacter(new CharacterLook(look.Setup, _draft.Sex.MotionTable != 0 ? _draft.Sex.MotionTable : HumanMotionTable, 1f, look.Look, (int)_draft.Heritage.Id));
    }

    private PaletteSet? PaletteSetFor(uint id)
    {
        if (!_paletteSets.TryGetValue(id, out var set))
        {
            try { set = PaletteSet.Load(_main.Dats!.Portal, id); }
            catch (Exception) { set = null; }
            _paletteSets[id] = set;
        }
        return set;
    }

    private ClothingTable? ClothingFor(uint id)
    {
        if (!_clothing.TryGetValue(id, out var table))
        {
            try { table = ClothingTable.Load(_main.Dats!.Portal, id); }
            catch (Exception) { table = null; }
            _clothing[id] = table;
        }
        return table;
    }

    // ------------------------------------------------------------------ layout

    private void BuildUi()
    {
        var layer = new CanvasLayer();
        AddChild(layer);
        var root = new Control { Theme = Palette.CreateTheme(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(root);

        // Title banner, top centre.
        var banner = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        var bannerFrame = AcuiArt.Window(titleHeight: 0, side: 28, bottom: 10);
        bannerFrame.ContentMarginTop = 8;
        banner.AddThemeStyleboxOverride("panel", bannerFrame);
        banner.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop);
        banner.GrowHorizontal = Control.GrowDirection.Both;
        banner.OffsetTop = banner.OffsetBottom = 18;
        _title = Screen.Title("Create a Character", 26);
        banner.AddChild(_title);
        root.AddChild(banner);

        root.AddChild(LeftPanel());
        root.AddChild(RightPanel());
        root.AddChild(BottomBar());
    }

    private static PanelContainer Panel(Control.LayoutPreset side, float width)
    {
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(width, 0) };
        panel.SetAnchorsAndOffsetsPreset(side);
        bool left = side == Control.LayoutPreset.LeftWide;
        panel.OffsetLeft = left ? 20 : -width - 20;
        panel.OffsetRight = left ? width + 20 : -20;
        panel.OffsetTop = 20;
        panel.OffsetBottom = -96;
        panel.AddThemeStyleboxOverride("panel", AcuiArt.Window(side: 14, bottom: 14));
        return panel;
    }

    private Control LeftPanel()
    {
        var panel = Panel(Control.LayoutPreset.LeftWide, 300);
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 8);
        panel.AddChild(stack);
        var title = Palette.TitleRow("Heritage", out var titleLabel, 19);
        titleLabel.HorizontalAlignment = HorizontalAlignment.Center;
        title.MouseFilter = Control.MouseFilterEnum.Ignore;
        stack.AddChild(title);

        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 6);
        stack.AddChild(grid);
        foreach (var heritage in _draft.Heritages)
        {
            var button = new Button
            {
                Text = heritage.Name, ToggleMode = true, Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(132, 40), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                Icon = _data.Icon(heritage.Icon), ExpandIcon = true, FocusMode = Control.FocusModeEnum.None,
                ClipText = true,
            };
            button.AddThemeConstantOverride("icon_max_width", 30);
            StyleRow(button, 14);
            button.Pressed += () => { _draft.SetHeritage(heritage); _name.Text = _draft.Name; };
            grid.AddChild(button);
            _heritageButtons[heritage] = button;
        }

        stack.AddChild(AcuiArt.Heading("Gender", out _));
        var genders = new HBoxContainer();
        genders.AddThemeConstantOverride("separation", 6);
        stack.AddChild(genders);
        for (int i = 0; i < 2; i++)
        {
            int index = i;
            var button = new Button { ToggleMode = true, CustomMinimumSize = new Vector2(0, 34), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FocusMode = Control.FocusModeEnum.None };
            StyleRow(button, 15);
            button.Pressed += () => { if (index < _draft.Heritage.Genders.Count) _draft.SetGender(_draft.Heritage.Genders[index]); };
            genders.AddChild(button);
            _genderButtons.Add(button);
        }

        stack.AddChild(AcuiArt.Heading("Starting Town", out _));
        _town = new OptionButton { FocusMode = Control.FocusModeEnum.None };
        _town.ItemSelected += i => _draft.StartArea = (uint)_town.GetItemId((int)i);
        stack.AddChild(_town);

        _heritageText = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsVertical = Control.SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Bottom };
        _heritageText.AddThemeColorOverride("font_color", Palette.TextDim);
        _heritageText.AddThemeFontSizeOverride("font_size", 13);
        stack.AddChild(_heritageText);
        return panel;
    }

    private Control RightPanel()
    {
        var panel = Panel(Control.LayoutPreset.RightWide, 360);
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 8);
        panel.AddChild(stack);

        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 2);
        stack.AddChild(tabs);
        foreach (var page in Enum.GetValues<Page>())
        {
            var tab = new Button { Text = page.ToString(), ToggleMode = true, FocusMode = Control.FocusModeEnum.None, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = false };
            AcuiArt.StyleTab(tab, 13, 6);
            tab.Pressed += () => ShowPage(page);
            tabs.AddChild(tab);
            _tabs[page] = tab;
        }

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        AcuiArt.ChainScrollBar(scroll.GetVScrollBar());
        stack.AddChild(scroll);
        _pageBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _pageBox.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(_pageBox);

        _credits = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _credits.AddThemeColorOverride("font_color", Palette.TitleGold);
        stack.AddChild(_credits);
        return panel;
    }

    private Control BottomBar()
    {
        var bar = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        bar.AddThemeConstantOverride("separation", 10);
        bar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        bar.OffsetLeft = 20; bar.OffsetRight = -20; bar.OffsetTop = -84; bar.OffsetBottom = -40;

        var back = new Button { Text = "Back", CustomMinimumSize = new Vector2(140, 44), FocusMode = Control.FocusModeEnum.None };
        back.Pressed += _back;
        bar.AddChild(back);
        bar.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore });

        var nameLabel = new Label { Text = "Name", VerticalAlignment = VerticalAlignment.Center };
        Palette.StyleHeading(nameLabel, 18);
        bar.AddChild(nameLabel);
        _name = new LineEdit { PlaceholderText = "Your character's name", MaxLength = CharGenDraft.MaxNameLength, CustomMinimumSize = new Vector2(300, 44) };
        _name.AddThemeFontSizeOverride("font_size", 19);
        _name.TextChanged += text => { _draft.Name = text; _pageDirty = true; };
        _name.TextSubmitted += _ => Accept();
        bar.AddChild(_name);
        var randomize = new Button { Text = "Randomize", CustomMinimumSize = new Vector2(130, 44), FocusMode = Control.FocusModeEnum.None, TooltipText = "A random look for this heritage and gender." };
        randomize.Pressed += _draft.RandomizeLook;
        bar.AddChild(randomize);

        bar.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore });
        _accept = new Button { Text = "Create", CustomMinimumSize = new Vector2(180, 48), FocusMode = Control.FocusModeEnum.None };
        _accept.AddThemeFontSizeOverride("font_size", 21);
        _accept.Pressed += Accept;
        bar.AddChild(_accept);

        // The status line sits under the bar.
        var holder = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        holder.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        holder.AddChild(bar);
        _status = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _status.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterBottom);
        _status.GrowHorizontal = Control.GrowDirection.Both;
        _status.GrowVertical = Control.GrowDirection.Begin;
        _status.OffsetTop = _status.OffsetBottom = -12;
        holder.AddChild(_status);
        if (_grabFocus) _name.CallDeferred(Control.MethodName.GrabFocus);
        return holder;
    }

    private static void StyleRow(Button button, int fontSize)
    {
        button.AddThemeFontSizeOverride("font_size", fontSize);
        button.AddThemeStyleboxOverride("normal", AcuiArt.Row("ready", 8, 4));
        button.AddThemeStyleboxOverride("hover", AcuiArt.Row("hover", 8, 4));
        button.AddThemeStyleboxOverride("pressed", AcuiArt.Row("selected", 8, 4));
        button.AddThemeStyleboxOverride("hover_pressed", AcuiArt.Row("selected", 8, 4));
        button.AddThemeFontOverride("font", Palette.Serif);
        button.AddThemeColorOverride("font_color", Palette.Text);
        button.AddThemeColorOverride("font_pressed_color", Palette.TitleGold);
        button.AddThemeColorOverride("font_hover_pressed_color", Palette.TitleGold);
    }

    // ------------------------------------------------------------------ panels

    private void ShowPage(Page page)
    {
        _page = page;
        foreach (var (p, tab) in _tabs) tab.ButtonPressed = p == page;
        _pageDirty = true;
    }

    private void RefreshPanels()
    {
        foreach (var (heritage, button) in _heritageButtons) button.ButtonPressed = heritage == _draft.Heritage;
        for (int i = 0; i < _genderButtons.Count; i++)
        {
            var button = _genderButtons[i];
            button.Visible = i < _draft.Heritage.Genders.Count;
            if (!button.Visible) continue;
            button.Text = _draft.Heritage.Genders[i].Name;
            button.ButtonPressed = _draft.Heritage.Genders[i] == _draft.Sex;
        }
        if (_townHeritage != (int)_draft.Heritage.Id)
        {
            _townHeritage = (int)_draft.Heritage.Id;
            _town.Clear();
            foreach (var (index, area) in _draft.StartAreas) _town.AddItem(area.Name, (int)index);
        }
        _town.Select(_town.GetItemIndex((int)_draft.StartArea));
        _heritageText.Text = $"{_draft.Heritage.Name}: {_draft.Heritage.AttributeCredits} attribute points and {_draft.Heritage.SkillCredits} skill credits to spend."
            + (_draft.Heritage.Skills.Count > 0 ? $"\n{string.Join(", ", _draft.Heritage.Skills.Select(s => _data.Rules?.Skill(s.Skill)?.Name ?? $"skill {s.Skill}"))} comes cheaper." : "");

        foreach (var child in _pageBox.GetChildren()) { _pageBox.RemoveChild(child); child.QueueFree(); }
        switch (_page)
        {
            case Page.Appearance: BuildAppearance(); break;
            case Page.Profession: BuildProfession(); break;
            case Page.Attributes: BuildAttributes(); break;
            case Page.Skills: BuildSkills(); break;
        }
        _credits.Text = $"Attributes left: {_draft.AttributesLeft}    Skill credits left: {_draft.SkillCreditsLeft}";
        if (!_busy)
        {
            _status.Text = _draft.Problem ?? $"Ready: {_draft.Heritage.Name} {_draft.CurrentTemplate.Name}, starting in {_draft.Data.StarterAreas[(int)_draft.StartArea].Name}.";
            _status.Modulate = _draft.Problem is null ? Palette.TitleGold : Palette.TextDim;
        }
        _accept.Disabled = _busy || _draft.Problem is not null;
    }

    private static readonly (string Heading, (Feature Feature, string Name)[] Rows)[] AppearanceRows =
    [
        ("Body", [(Feature.Skin, "Skin")]),
        ("Hair", [(Feature.HairStyle, "Style"), (Feature.HairColor, "Colour"), (Feature.HairShade, "Shade")]),
        ("Face", [(Feature.EyeColor, "Eye Colour"), (Feature.Eyes, "Eyes"), (Feature.Nose, "Nose"), (Feature.Mouth, "Mouth")]),
        ("Clothing", [(Feature.Headgear, "Headgear"), (Feature.HeadgearColor, "Colour"), (Feature.Shirt, "Shirt"), (Feature.ShirtColor, "Colour"),
                      (Feature.Pants, "Pants"), (Feature.PantsColor, "Colour"), (Feature.Footwear, "Footwear"), (Feature.FootwearColor, "Colour")]),
    ];

    private void BuildAppearance()
    {
        foreach (var (heading, rows) in AppearanceRows)
        {
            _pageBox.AddChild(AcuiArt.Heading(heading, out _, 15));
            foreach (var (feature, name) in rows)
            {
                if (_draft.Choices(feature) <= 0) continue;
                if (feature == Feature.HeadgearColor && _draft.Appearance.HeadgearStyle == CharGenAppearance.NoHeadgear) continue;
                _pageBox.AddChild(StepRow(name, _draft.Describe(feature), _draft.Choices(feature) > 1, d => _draft.Step(feature, d)));
            }
        }
    }

    private static HBoxContainer StepRow(string name, string value, bool enabled, Action<int> step)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 4);
        var label = new Label { Text = name, CustomMinimumSize = new Vector2(104, 0), VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeColorOverride("font_color", Palette.Text);
        row.AddChild(label);
        var left = new AcuiButton("page_arrow_left", 26) { Disabled = !enabled, TooltipText = "Previous" };
        left.Pressed += () => step(-1);
        row.AddChild(left);
        var shown = new Label { Text = value, HorizontalAlignment = HorizontalAlignment.Center, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, VerticalAlignment = VerticalAlignment.Center };
        shown.AddThemeColorOverride("font_color", Palette.TitleGold);
        row.AddChild(shown);
        var right = new AcuiButton("page_arrow_right", 26) { Disabled = !enabled, TooltipText = "Next" };
        right.Pressed += () => step(1);
        row.AddChild(right);
        return row;
    }

    private void BuildProfession()
    {
        _pageBox.AddChild(AcuiArt.Heading("Profession", out _, 15));
        var note = Screen.Caption("A profession sets your attributes and skills. Fine-tune them on the next pages.");
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _pageBox.AddChild(note);
        var templates = _draft.Heritage.Templates;
        for (int i = 0; i < templates.Count; i++)
        {
            int index = i;
            var t = templates[i];
            string skills = _draft.IsCustom(i) ? "Choose your own attributes and skills."
                : string.Join(", ", t.SpecializedSkills.Select(s => SkillName(s) + " (spec)").Concat(t.TrainedSkills.Select(SkillName)));
            var button = new Button
            {
                Text = $"{t.Name}\n{skills}", ToggleMode = true, ButtonPressed = i == _draft.Template, Alignment = HorizontalAlignment.Left,
                Icon = _data.Icon(t.Icon), ExpandIcon = true, FocusMode = Control.FocusModeEnum.None,
                AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0, 52),
            };
            button.AddThemeConstantOverride("icon_max_width", 40);
            StyleRow(button, 13);
            button.Pressed += () => _draft.ApplyTemplate(index);
            _pageBox.AddChild(button);
        }
    }

    private string SkillName(uint id) => _data.Rules?.Skill(id)?.Name ?? $"skill {id}";

    private void BuildAttributes()
    {
        _pageBox.AddChild(AcuiArt.Heading("Attributes", out _, 15));
        var note = Screen.Caption($"Each attribute is {CharGenDraft.MinAttribute} to {CharGenDraft.MaxAttribute}; together they share {_draft.Heritage.AttributeCredits} points.");
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _pageBox.AddChild(note);
        for (int i = 0; i < 6; i++)
        {
            int index = i;
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            var label = new Label { Text = CharGenDraft.AttributeNames[i], CustomMinimumSize = new Vector2(110, 0), VerticalAlignment = VerticalAlignment.Center };
            row.AddChild(label);
            var slider = new HSlider
            {
                MinValue = CharGenDraft.MinAttribute, MaxValue = CharGenDraft.MaxAttribute, Step = 1, Value = _draft.Attribute(i),
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, FocusMode = Control.FocusModeEnum.None,
            };
            var value = new SpinBox { MinValue = CharGenDraft.MinAttribute, MaxValue = CharGenDraft.MaxAttribute, Value = _draft.Attribute(i), CustomMinimumSize = new Vector2(84, 0) };
            slider.ValueChanged += v => { _draft.SetAttribute(index, (int)v); slider.SetValueNoSignal(_draft.Attribute(index)); value.SetValueNoSignal(_draft.Attribute(index)); _pageDirty = false; UpdateCredits(); };
            value.ValueChanged += v => { _draft.SetAttribute(index, (int)v); slider.SetValueNoSignal(_draft.Attribute(index)); value.SetValueNoSignal(_draft.Attribute(index)); _pageDirty = false; UpdateCredits(); };
            row.AddChild(slider);
            row.AddChild(value);
            _pageBox.AddChild(row);
        }
    }

    /// <summary>Just the totals, so dragging a slider doesn't rebuild the page under the mouse.</summary>
    private void UpdateCredits()
    {
        _credits.Text = $"Attributes left: {_draft.AttributesLeft}    Skill credits left: {_draft.SkillCreditsLeft}";
        _accept.Disabled = _busy || _draft.Problem is not null;
    }

    private void BuildSkills()
    {
        _pageBox.AddChild(AcuiArt.Heading("Skills", out _, 15));
        var note = Screen.Caption("Click a skill or its + to train it, and again to specialize it. Its - (or a right-click) takes it back a step and returns the credits. Free skills are always trained.");
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _pageBox.AddChild(note);
        foreach (var group in _draft.Skills.GroupBy(s => _draft.Skill(s.Id)).OrderByDescending(g => g.Key))
        {
            _pageBox.AddChild(AcuiArt.Heading(group.Key switch { SkillAdvancement.Specialized => "Specialized", SkillAdvancement.Trained => "Trained", _ => "Untrained" }, out _, 14));
            foreach (var skill in group)
            {
                uint id = skill.Id;
                bool free = _draft.IsFree(id);
                string cost = group.Key switch
                {
                    SkillAdvancement.Specialized => $"{_draft.SpecializeCost(id)}",
                    SkillAdvancement.Trained when free => _draft.CanSpecialize(id) ? $"free, spec {_draft.SpecializeCost(id)}" : "free",
                    SkillAdvancement.Trained => _draft.CanSpecialize(id) ? $"{_draft.TrainCost(id)}, spec {_draft.SpecializeCost(id)}" : $"{_draft.TrainCost(id)}",
                    _ => $"train {_draft.TrainCost(id)}",
                };
                var button = new Button
                {
                    Text = $"{skill.Name}   ({cost})", Alignment = HorizontalAlignment.Left, Icon = _data.Icon(skill.IconId), ExpandIcon = true,
                    FocusMode = Control.FocusModeEnum.None, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 28),
                    TooltipText = skill.Description,
                };
                button.AddThemeConstantOverride("icon_max_width", 20);
                StyleRow(button, 13);
                if (group.Key == SkillAdvancement.Specialized) button.AddThemeColorOverride("font_color", Palette.TitleGold);
                button.Pressed += () => RaiseSkill(id);
                button.GuiInput += e => { if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }) LowerSkill(id); };
                var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                row.AddThemeConstantOverride("separation", 4);
                row.AddChild(button);
                row.AddChild(StepButton("-", _draft.CanLowerSkill(id), group.Key == SkillAdvancement.Specialized ? "Back to trained" : "Untrain", () => LowerSkill(id)));
                row.AddChild(StepButton("+", _draft.CanRaiseSkill(id), group.Key == SkillAdvancement.Untrained ? "Train" : "Specialize", () => RaiseSkill(id)));
                _pageBox.AddChild(row);
            }
        }
    }

    private static Button StepButton(string text, bool enabled, string tooltip, Action pressed)
    {
        var button = new Button { Text = text, Disabled = !enabled, TooltipText = enabled ? tooltip : "", FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(32, 28) };
        StyleRow(button, 18);
        button.AddThemeColorOverride("font_color", Palette.TitleGold);
        button.AddThemeStyleboxOverride("disabled", AcuiArt.Row("ready", 8, 4));
        button.AddThemeColorOverride("font_disabled_color", Palette.TextDim with { A = 0.35f });
        button.Pressed += pressed;
        return button;
    }

    private void RaiseSkill(uint id)
    {
        if (_draft.RaiseSkill(id)) return;
        Say(_draft.Skill(id) == SkillAdvancement.Specialized ? $"{SkillName(id)} is already specialized."
            : _draft.Skill(id) == SkillAdvancement.Trained && !_draft.CanSpecialize(id) ? $"{SkillName(id)} can't be specialized here."
            : $"Not enough skill credits for {SkillName(id)}.");
    }

    private void LowerSkill(uint id)
    {
        if (_draft.LowerSkill(id)) return;
        Say(_draft.Skill(id) == SkillAdvancement.Trained ? $"{SkillName(id)} is free and stays trained." : $"{SkillName(id)} isn't trained.");
    }

    private void Say(string text)
    {
        _status.Text = text;
        _status.Modulate = Palette.TextDim;
    }

    // ------------------------------------------------------------------ create

    private async void Accept()
    {
        if (_busy) return;
        if (_draft.Problem is { } problem) { _status.Text = problem; return; }
        _busy = true;
        _accept.Disabled = true;
        _status.Text = $"Creating {_draft.Name.Trim()}...";
        _status.Modulate = Palette.Text;
        try
        {
            var response = await _create(_draft.ToRequest());
            _busy = false;
            if (!response.Ok)
            {
                _status.Text = response.Describe();
                _status.Modulate = Palette.ChatCombat;
                _accept.Disabled = false;
                return;
            }
            RememberLook(response);
            _back();
        }
        catch (Exception ex)
        {
            _busy = false;
            _accept.Disabled = false;
            _status.Text = $"Could not create the character: {ex.Message}";
            _status.Modulate = Palette.ChatCombat;
        }
    }

    /// <summary>Saves the new character's look so character select can show them before they've been in the world.</summary>
    private void RememberLook(CharacterCreateResponse response)
    {
        if (_main.Client is not { } client || string.IsNullOrEmpty(response.Name)) return;
        var look = _draft.Look(PaletteSetFor, ClothingFor);
        var me = new WorldObject(response.Guid) { Name = response.Name, SetupId = look.Setup, MotionTableId = _draft.Sex.MotionTable, Appearance = look.Look, Scale = 1f };
        _main.Looks.Remember(client.Characters?.Account ?? client.Account, me, (int)_draft.Heritage.Id);
    }
}
