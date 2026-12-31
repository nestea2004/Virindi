using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Inventory;

/// <summary>
/// The item selected in a pack or on the paperdoll, under the target's frame, as the original's
/// selected object bar: its icon and name, how full its mana is (the server is asked) and, for a
/// stack, how many there are with a slider for how many the next drag takes. Main thread only.
/// </summary>
public partial class SelectedItemFrame : PanelContainer
{
    /// <summary>Seconds between asking for the mana again, while it is selected.</summary>
    private const double AskEvery = 10;

    private readonly InventoryContext _context;
    private readonly TextureRect _icon;
    private readonly Label _name, _count;
    private readonly StatusBar _mana;
    private readonly Control _stackRow;
    private readonly HSlider _slider;
    private readonly LineEdit _typed;
    private uint _shown;
    private int _stack;
    private bool _setting;
    private double _askIn;

    /// <summary>Asks the server how full an item's mana is; <see cref="SetMana"/> takes the answer.</summary>
    public Action<uint>? AskMana { get; set; }

    public SelectedItemFrame(InventoryContext context)
    {
        _context = context;
        Name = "SelectedItem";
        Visible = false;
        CustomMinimumSize = new Vector2(240, 0);
        AddThemeStyleboxOverride("panel", WindowArt.WindowBox(WindowArt.VitalsGround, left: 6, top: 5, right: 6, bottom: 5));
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 8);
        AddChild(row);
        _icon = new TextureRect
        {
            CustomMinimumSize = new Vector2(32, 32), SizeFlagsVertical = SizeFlags.ShrinkCenter,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore,
        };
        row.AddChild(_icon);
        var stack = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
        stack.AddThemeConstantOverride("separation", 3);
        row.AddChild(stack);
        _name = new Label { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        _name.AddThemeFontOverride("font", Palette.SerifBold);
        _name.AddThemeFontSizeOverride("font_size", 12);
        _name.AddThemeColorOverride("font_color", HudArt.Gold);
        stack.AddChild(_name);
        _mana = new StatusBar(Palette.Mana, 11, StatusBar.BarLook.Toolbar)
        {
            CustomMinimumSize = UnitFrame.TargetMeter, SizeFlagsHorizontal = SizeFlags.ShrinkBegin, Visible = false, TooltipText = "The item's mana",
        };
        stack.AddChild(_mana);

        var amount = new HBoxContainer { Visible = false };
        amount.AddThemeConstantOverride("separation", 6);
        _stackRow = amount;
        _slider = new HSlider
        {
            MinValue = 1, MaxValue = 1, Step = 1, Rounded = true, FocusMode = FocusModeEnum.None,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter,
            TooltipText = "How many the next drag of this stack takes: to another slot, the ground or someone",
        };
        _slider.ValueChanged += v => { if (!_setting) Choose((int)v); };
        amount.AddChild(_slider);
        _typed = new LineEdit { CustomMinimumSize = new Vector2(52, 0), Alignment = HorizontalAlignment.Right, TooltipText = "Type how many and press Enter" };
        _typed.AddThemeFontSizeOverride("font_size", 12);
        _typed.TextSubmitted += text =>
        {
            Choose(int.TryParse(text.Replace(",", "").Trim(), out int n) ? n : _stack);
            _typed.ReleaseFocus();
        };
        amount.AddChild(_typed);
        _count = new Label();
        _count.AddThemeFontSizeOverride("font_size", 12);
        amount.AddChild(_count);
        stack.AddChild(amount);
    }

    /// <summary>The server's answer: how full, or null for an item without mana.</summary>
    public void SetMana(uint item, float? fraction)
    {
        if (item != _shown) return;
        _mana.Visible = fraction is not null;
        if (fraction is { } f) _mana.SetValue(f, $"{Mathf.Round(f * 100):0}%");
        else _askIn = double.PositiveInfinity; // it has none: no need to ask again
        ResetSize();
    }

    private void Choose(int amount)
    {
        amount = StackSplit.Clamp(amount, _stack);
        _context.SplitAmount = amount < _stack ? amount : null;
        ShowAmount();
    }

    private void ShowAmount()
    {
        _setting = true;
        _slider.MaxValue = _stack;
        _slider.Value = _context.SplitAmount ?? _stack;
        _setting = false;
        if (!_typed.HasFocus() || _slider.HasFocus()) _typed.Text = (_context.SplitAmount ?? _stack).ToString();
        _count.Text = $"of {_stack:N0}";
    }

    public override void _Process(double delta)
    {
        var item = _context.Picked == 0 ? null : _context.Model.Get(_context.Picked);
        Visible = item is not null;
        if (item is null) { _shown = 0; return; }
        if (item.Guid != _shown)
        {
            _shown = item.Guid;
            _stack = -1;
            _askIn = 0;
            _mana.Visible = false;
            _typed.ReleaseFocus();
            _icon.Texture = _context.Icons?.For(item);
        }
        _askIn -= delta;
        if (_askIn <= 0)
        {
            _askIn = AskEvery;
            if (_context.Model.IsCarried(item.Guid)) AskMana?.Invoke(item.Guid);
        }
        int stack = Math.Max(1, item.Details.StackSize ?? 1);
        if (stack != _stack)
        {
            _stack = stack;
            if (_context.SplitAmount >= stack) _context.SplitAmount = null;
            _name.Text = stack > 1 && item.Details.PluralName is { Length: > 0 } many ? many : item.Name;
            _name.TooltipText = _name.Text;
            _stackRow.Visible = stack > 1;
            ShowAmount();
            ResetSize();
        }
        else if ((int)_slider.Value != (_context.SplitAmount ?? stack)) ShowAmount(); // used by a drag
    }
}
