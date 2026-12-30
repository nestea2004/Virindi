using Godot;

namespace Virindi.Ui;

/// <summary>The town streams in under the painting. A click, Enter, Escape or Space skips it.</summary>
public partial class OpeningSplash : Control
{
    private readonly Texture2D _painting = GD.Load<Texture2D>("res://Assets/opening.png");
    private readonly Font _title = new FontVariation { BaseFont = Palette.Serif, SpacingGlyph = 9 };
    private bool _leaving;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Resized += QueueRedraw;
        GetTree().CreateTimer(1.45).Timeout += Dismiss;
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.Escape or Key.Space }
            or InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            Dismiss();
        if (e is InputEventKey or InputEventMouseButton) GetViewport().SetInputAsHandled();
    }

    private void Dismiss()
    {
        if (_leaving || !IsInsideTree()) return;
        _leaving = true;
        var fade = CreateTween().SetTrans(Tween.TransitionType.Sine);
        fade.TweenProperty(this, "modulate:a", 0f, 0.4);
        fade.TweenCallback(Callable.From(GetParent().QueueFree));
    }

    public override void _Draw()
    {
        // Fit the entire composition, including the hood on ultrawide screens.
        DrawRect(new Rect2(Vector2.Zero, Size), new Color("100a07"));
        var art = _painting.GetSize();
        float scale = Mathf.Min(Size.X / art.X, Size.Y / art.Y);
        var rect = new Rect2((Size - art * scale) / 2, art * scale);
        DrawTextureRect(_painting, rect, false);
        float unit = rect.Size.X / 1600;
        var centre = rect.Position + rect.Size * new Vector2(0.256f, 0.475f);
        int size = Mathf.RoundToInt(122 * unit);
        const string title = "VIRINDI";
        var extent = _title.GetStringSize(title, fontSize: size);
        var start = centre + new Vector2(-extent.X / 2, _title.GetAscent(size) - extent.Y / 2);
        DrawString(_title, start + Vector2.Down * 4, title, fontSize: size, modulate: new Color("170c06"));
        DrawString(_title, start, title, fontSize: size, modulate: new Color("f6d99e"));

        var gold = new Color("c79951");
        var mid = centre + Vector2.Down * 94 * unit;
        foreach (int side in new[] { -1, 1 })
        {
            var axis = Vector2.Right * side * unit;
            DrawLine(mid + axis * 20, mid + axis * 204, gold, 1.4f * unit, true);
            DrawCircle(mid + axis * 212, 2 * unit, gold);
        }
        var x = Vector2.Right * 12 * unit;
        var y = Vector2.Down * 8 * unit;
        DrawPolyline([mid - x, mid - y, mid + x, mid + y, mid - x], gold, 1.6f * unit, true);
        DrawCircle(mid, 3 * unit, new Color("f6d99e"));
    }
}
