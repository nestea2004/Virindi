using AcClient.Core.World.Social;
using Godot;
using Virindi.Ui.Social;

namespace Virindi.Ui.Hud;

/// <summary>Asks for a name and what kinds of chat to show: for a new tab, or one of the extra chat windows.</summary>
public static class ChatFilterPopup
{
    public static void Ask(Control owner, string title, string name, ChatCategory mask, string button, Action<string, ChatCategory> done)
    {
        var popup = new PopupPanel { Title = title };
        var frame = AcuiArt.Window(titleHeight: 0, side: 14, bottom: 14);
        frame.ContentMarginTop = 12;
        frame.Shadow = false;
        popup.AddThemeStyleboxOverride("panel", frame);
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 6);
        popup.AddChild(stack);

        stack.AddChild(Screen.Caption("Name"));
        var field = new LineEdit { Text = name, PlaceholderText = "e.g. Trade", CustomMinimumSize = new Vector2(220, 30) };
        stack.AddChild(field);
        stack.AddChild(Screen.Caption("Show"));
        var grid = new GridContainer { Columns = 2 };
        stack.AddChild(grid);
        var boxes = new List<(CheckBox Box, ChatCategory Category)>();
        foreach (var (category, label) in ChatCategories.Named)
        {
            var box = new CheckBox { Text = label, FocusMode = Control.FocusModeEnum.None, ButtonPressed = (mask & category) != 0 };
            box.AddThemeColorOverride("font_color", ChatStyle.Of(category));
            box.AddThemeColorOverride("font_pressed_color", ChatStyle.Of(category));
            box.AddThemeColorOverride("font_hover_pressed_color", ChatStyle.Of(category).Lightened(0.25f));
            grid.AddChild(box);
            boxes.Add((box, category));
        }
        var create = new Button { Text = button, CustomMinimumSize = new Vector2(0, 30) };
        create.Pressed += () =>
        {
            var chosen = boxes.Where(b => b.Box.ButtonPressed).Aggregate(ChatCategory.None, (m, b) => m | b.Category);
            string text = field.Text.Trim();
            if (text == "" || chosen == ChatCategory.None) return;
            done(text, chosen);
            popup.QueueFree();
        };
        stack.AddChild(create);

        popup.PopupHide += () => { if (GodotObject.IsInstanceValid(popup)) popup.QueueFree(); };
        owner.AddChild(popup);
        popup.PopupCentered();
        field.GrabFocus();
    }
}
