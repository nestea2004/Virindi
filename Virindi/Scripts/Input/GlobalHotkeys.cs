using Godot;

namespace Virindi;

/// <summary>
/// Keys that work on every screen. <see cref="GameAction.ToggleFps"/> shows or hides the frame rate;
/// <see cref="GameAction.Screenshot"/> saves the
/// window to <c>user://screenshots/virindi-YYYYMMDD-HHMMSS.png</c>. Add one under Main.
/// </summary>
public partial class GlobalHotkeys : Node
{
    /// <summary>The game's own screenshot folder, used unless Options names another.</summary>
    public const string DefaultScreenshotFolder = "user://screenshots";

    /// <summary>Where screenshots go: the folder chosen in Options (Interface), else the game's own.</summary>
    public static string ScreenshotFolder =>
        GameSettings.Current.ScreenshotFolder is { Length: > 0 } chosen ? chosen.Replace('\\', '/').TrimEnd('/') : DefaultScreenshotFolder;

    /// <summary>Raised with the saved file's absolute path (e.g. for a chat line).</summary>
    public static event Action<string>? ScreenshotSaved;

    public GlobalHotkeys() => Name = "GlobalHotkeys";

    public override void _UnhandledInput(InputEvent e)
    {
        if (Keybinds.Matches(e, GameAction.ToggleFps))
        {
            GetViewport().SetInputAsHandled();
            GameSettings.Current.ShowFps = !GameSettings.Current.ShowFps;
            return;
        }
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
        string folder = ScreenshotFolder;
        DirAccess.MakeDirRecursiveAbsolute(folder);
        string file = $"{folder}/virindi-{DateTime.Now:yyyyMMdd-HHmmss}.png";
        if (image.SavePng(file) != Error.Ok) return null;
        string absolute = ProjectSettings.GlobalizePath(file);
        GD.Print($"Screenshot saved: {absolute}");
        return absolute;
    }
}
