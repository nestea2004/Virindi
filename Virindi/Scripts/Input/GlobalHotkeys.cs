using Godot;

namespace Virindi;

/// <summary>
/// Keys that work on every screen. Today: <see cref="GameAction.Screenshot"/>, which saves the
/// window to <c>user://screenshots/virindi-YYYYMMDD-HHMMSS.png</c>. Add one under Main.
/// </summary>
public partial class GlobalHotkeys : Node
{
    public const string ScreenshotFolder = "user://screenshots";

    /// <summary>Raised with the saved file's absolute path (e.g. for a chat line).</summary>
    public static event Action<string>? ScreenshotSaved;

    public GlobalHotkeys() => Name = "GlobalHotkeys";

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Keybinds.Matches(e, GameAction.Screenshot)) return;
        GetViewport().SetInputAsHandled();
        CallDeferred(MethodName.Capture); // after this frame is drawn
    }

    private void Capture()
    {
        var path = TakeScreenshot(GetViewport());
        if (path is not null) ScreenshotSaved?.Invoke(path);
    }

    /// <summary>Saves the viewport as PNG; returns the absolute path, or null on failure.</summary>
    public static string? TakeScreenshot(Viewport viewport)
    {
        var image = viewport.GetTexture().GetImage();
        DirAccess.MakeDirRecursiveAbsolute(ScreenshotFolder);
        string file = $"{ScreenshotFolder}/virindi-{DateTime.Now:yyyyMMdd-HHmmss}.png";
        if (image.SavePng(file) != Error.Ok) return null;
        string absolute = ProjectSettings.GlobalizePath(file);
        GD.Print($"Screenshot saved: {absolute}");
        return absolute;
    }
}
