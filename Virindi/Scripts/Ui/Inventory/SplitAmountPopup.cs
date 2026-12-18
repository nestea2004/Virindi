using System;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Inventory;

/// <summary>
/// Asks how many to take off a stack when it is Shift-dragged. A quick amount moves at once; or
/// type one and press Enter (or Split). Esc, Cancel or a click elsewhere cancels.
/// </summary>
public partial class SplitAmountPopup : PanelContainer
{
    private readonly Label _title;
    private readonly GridContainer _presets;
    private readonly SpinBox _amount;
    private Action<int>? _answer;

    public SplitAmountPopup()
    {
        Name = "SplitAmount";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        CustomMinimumSize = new Vector2(250, 0);
        AddThemeStyleboxOverride("panel", HudArt.ThinPanel(10));

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        AddChild(box);

        _title = new Label { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, CustomMinimumSize = new Vector2(230, 0) };
        _title.AddThemeFontOverride("font", Palette.Serif);
        _title.AddThemeColorOverride("font_color", Palette.Gold);
        box.AddChild(_title);

        _presets = new GridContainer { Columns = 4 }; // a wrapping row sizes itself as one button per line here
        _presets.AddThemeConstantOverride("h_separation", 4);
        _presets.AddThemeConstantOverride("v_separation", 4);
        _presets.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        box.AddChild(_presets);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        box.AddChild(row);
        row.AddChild(new Label { Text = "Amount" });
        _amount = new SpinBox { MinValue = 1, MaxValue = 1, Step = 1, Rounded = true, CustomMinimumSize = new Vector2(86, 0) };
        _amount.GetLineEdit().TextSubmitted += text => Answer(Typed(text));
        row.AddChild(_amount);
        var split = new Button { Text = "Split", TooltipText = "Move this many (Enter)" };
        split.Pressed += () => Answer(Typed(_amount.GetLineEdit().Text));
        row.AddChild(split);
        var cancel = new Button { Text = "Cancel", TooltipText = "Leave the stack as it is (Esc)" };
        cancel.Pressed += Close;
        row.AddChild(cancel);
    }

    /// <summary>Opens beside <paramref name="at"/> for <paramref name="item"/>; <paramref name="answer"/> gets the amount unless cancelled.</summary>
    public void Ask(WorldObject item, Vector2 at, Action<int> answer)
    {
        int stack = item.Details.StackSize ?? 1;
        _answer = answer;
        _title.Text = $"Split {item.Name} ({stack:N0})";
        _title.TooltipText = _title.Text;
        foreach (var old in _presets.GetChildren()) { _presets.RemoveChild(old); old.QueueFree(); }
        foreach (int n in StackSplit.Presets(stack))
        {
            var quick = new Button { Text = n.ToString("N0"), CustomMinimumSize = new Vector2(54, 0), TooltipText = $"Move {n:N0}, leave {stack - n:N0}" };
            quick.Pressed += () => Answer(n);
            _presets.AddChild(quick);
        }
        _amount.MaxValue = Math.Max(1, stack - 1);
        _amount.Value = StackSplit.Default(stack);
        Visible = true;
        ResetSize();
        Callable.From(() => Place(at)).CallDeferred(); // once the new buttons have their size
        var line = _amount.GetLineEdit();
        line.GrabFocus();
        line.SelectAll();
    }

    public void Close()
    {
        _answer = null;
        Visible = false;
    }

    private void Place(Vector2 at)
    {
        ResetSize();
        var view = GetViewportRect().Size;
        var size = Size;
        GlobalPosition = new Vector2(Mathf.Clamp(at.X + 12, 0, Math.Max(0, view.X - size.X)), Mathf.Clamp(at.Y - size.Y / 2, 0, Math.Max(0, view.Y - size.Y)));
    }

    private int Typed(string text) =>
        int.TryParse(text.Replace(",", "").Trim(), out int n) ? n : (int)_amount.Value;

    private void Answer(int amount)
    {
        var answer = _answer;
        Close();
        answer?.Invoke(amount);
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible) return;
        if (e is InputEventKey { Pressed: true, Keycode: Key.Escape })
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseButton { Pressed: true } click && !GetGlobalRect().HasPoint(click.Position))
            Close(); // a click elsewhere: cancel, and let the click do what it does
    }
}
