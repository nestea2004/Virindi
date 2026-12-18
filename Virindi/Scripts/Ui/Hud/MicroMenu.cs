using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// The row of window buttons in the bottom-right corner (WoW's micro menu): Character, Inventory,
/// Spellbook, Quest log, Social, Map and Options, with ACUI symbols. A click does what the window's key
/// does (it sends that key's input action), so every window keeps one way of opening and
/// closing; the tooltip names the key as currently bound.
/// </summary>
public partial class MicroMenu : HBoxContainer
{
    public const int ButtonSize = 30;
    public const int Height = ButtonSize;

    // Each its own symbol and colour, so they tell apart at a glance.
    private static readonly (string Action, string Label, string Icon, Color Tint)[] Buttons =
    [
        (GameAction.OpenCharacter, "Character", "sym_character_xs", new Color(0.96f, 0.90f, 0.72f)),
        (GameAction.OpenInventory, "Inventory", "game/mainpack_closed", Colors.White),
        (GameAction.OpenSpellbook, "Spellbook", "sym_spells_xs", new Color(0.78f, 0.58f, 1.00f)),
        (GameAction.OpenQuests, "Quest log", "sym_wiki_sm", new Color(1.00f, 0.74f, 0.25f)),
        (GameAction.OpenLifeTank, "LifeTank macro", "sym_autotarget_sm", new Color(1.00f, 0.42f, 0.38f)),
        (GameAction.OpenMagTools, "Mag-Tools", "sym_shortcut_menu_xs", new Color(0.35f, 0.88f, 0.85f)),
        (GameAction.OpenHousing, "My House", "sym_home_sm", new Color(0.92f, 0.62f, 0.42f)),
        (GameAction.OpenFriends, "Social", "sym_community_xs", new Color(0.50f, 0.90f, 0.45f)),
        (GameAction.OpenMap, "World map", "sym_world_xs", new Color(0.45f, 0.72f, 1.00f)),
        (GameAction.OpenOptions, "Options", "sym_settings_xs", new Color(0.80f, 0.80f, 0.82f)),
    ];

    /// <summary>Optional: a click on a button calls this instead of sending the key (for windows opened another way).</summary>
    public Dictionary<string, Action> Handlers { get; } = new();

    public MicroMenu()
    {
        Name = "MicroMenu";
        AddThemeConstantOverride("separation", 3);
        MouseFilter = MouseFilterEnum.Ignore;
        foreach (var (action, label, icon, tint) in Buttons) AddChild(new MenuButton(this, action, label, icon, tint));
    }

    private void Press(string action)
    {
        if (Handlers.TryGetValue(action, out var handler)) { handler(); return; }
        Godot.Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        Godot.Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
    }

    private partial class MenuButton : Button
    {
        private readonly MicroMenu _menu;
        private readonly string _action, _label;
        private readonly Texture2D? _idle, _lit;
        private readonly bool _symbol;

        private readonly Color _tint;

        public MenuButton(MicroMenu menu, string action, string label, string icon, Color tint)
        {
            _menu = menu;
            _action = action;
            _label = label;
            _symbol = !icon.StartsWith("game/");
            _tint = tint;
            // The idle symbols are drawn dark (for parchment): repaint them in the button's own colour; brighter on hover.
            _idle = _symbol ? Glyph(icon + "_off", tint) : AcuiArt.Get(icon);
            _lit = _symbol ? Glyph(icon + "_off", tint.Lightened(0.45f)) : _idle;
            CustomMinimumSize = new Vector2(ButtonSize, ButtonSize);
            TooltipText = label;
            FocusMode = FocusModeEnum.None;
            ExpandIcon = true;
            IconAlignment = HorizontalAlignment.Center;
            AddThemeConstantOverride("icon_max_width", _symbol ? ButtonSize - 12 : ButtonSize - 4);
            foreach (var state in new[] { "icon_normal_color", "icon_hover_color", "icon_pressed_color", "icon_hover_pressed_color", "icon_focus_color" })
                AddThemeColorOverride(state, Colors.White);
            foreach (var (state, piece) in new[] { ("normal", "status_btn_ready"), ("hover", "status_btn_hover"), ("pressed", "status_btn_held"), ("hover_pressed", "status_btn_held") })
            {
                var box = AcuiArt.Nine(piece, 3);
                AddThemeStyleboxOverride(state, box);
            }
            Icon = _idle;
            MouseEntered += () => Icon = _lit;
            MouseExited += () => Icon = _idle;
            Pressed += () => _menu.Press(_action);
        }

        /// <summary>
        /// The symbol cropped to its drawn pixels (the pieces carry wide padding), optionally
        /// repainted in <paramref name="colour"/> keeping its alpha and some shading.
        /// </summary>
        private static Texture2D? Glyph(string name, Color? colour)
        {
            if (AcuiArt.Get(name)?.GetImage() is not { } image) return null;
            if (image.IsCompressed()) image.Decompress();
            image.Convert(Image.Format.Rgba8);
            var used = image.GetUsedRect().Grow(1).Intersection(new Rect2I(0, 0, image.GetWidth(), image.GetHeight()));
            if (used.Size.X > 0 && used.Size.Y > 0) image = image.GetRegion(used);
            if (colour is { } c)
                for (int y = 0; y < image.GetHeight(); y++)
                    for (int x = 0; x < image.GetWidth(); x++)
                    {
                        var p = image.GetPixel(x, y);
                        if (p.A <= 0) continue;
                        float shade = 0.8f + 0.2f * Math.Clamp(p.Luminance * 2f, 0, 1);
                        image.SetPixel(x, y, new Color(c.R * shade, c.G * shade, c.B * shade, p.A));
                    }
            return ImageTexture.CreateFromImage(image);
        }

        /// <summary>A thin strip of the button's colour along its foot, so the row reads as distinct buttons.</summary>
        public override void _Draw()
        {
            var strip = _tint with { A = 0.85f };
            DrawRect(new Rect2(4, Size.Y - 4, Size.X - 8, 2), strip);
        }

        public override string _GetTooltip(Vector2 atPosition)
        {
            var key = Keybinds.Get(_action);
            return key.Key == Key.None ? _label : $"{_label} ({key})";
        }
    }
}
