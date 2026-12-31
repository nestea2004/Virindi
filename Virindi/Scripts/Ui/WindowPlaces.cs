using AcClient.Core.World.Interface;
using Godot;

namespace Virindi.Ui;

/// <summary>A window whose size is the player's to choose, kept with its place.</summary>
public interface IResizableWindow
{
    Vector2 ChosenSize { get; set; }
}

/// <summary>
/// Remembers where each character's windows were dragged to, in user://layouts.json, and
/// the layouts saved by name (@saveui, @loadui). A window calls <see cref="Keep"/> once and
/// <see cref="Dragged"/> as it is moved; it is put back whenever it opens. Windows that were never
/// moved keep opening where they always do. Main thread only.
/// </summary>
public static class WindowPlaces
{
    private const string FilePath = "user://layouts.json";

    private static readonly List<(Control Window, string Name, Func<bool>? When)> Windows = new();
    private static WindowLayouts _layouts = new();
    private static string? _character;
    private static ulong _changedAt;

    /// <summary>A character entered the world: its layout from here on.</summary>
    public static void Begin(string server, string character)
    {
        End();
        Read();
        _character = WindowLayouts.CharacterKey(server, character);
        PlaceAll();
    }

    /// <summary>Back at character select, or closing.</summary>
    public static void End()
    {
        Flush();
        _character = null;
    }

    /// <summary>
    /// Looks after a window from its constructor on. <paramref name="name"/>: what it is called in
    /// the layout, its class by default. <paramref name="when"/>: false while something else decides its place.
    /// </summary>
    public static void Keep(Control window, string? name = null, Func<bool>? when = null)
    {
        Windows.RemoveAll(w => !GodotObject.IsInstanceValid(w.Window));
        Windows.Add((window, name ?? window.GetType().Name, when));
        // Once whatever opens it has put it at its usual place.
        void Later()
        {
            if (_character is not null && window.IsVisibleInTree())
                Callable.From(() => { if (GodotObject.IsInstanceValid(window) && window.IsVisibleInTree()) Place(window); }).CallDeferred();
        }
        window.VisibilityChanged += Later;
        window.TreeEntered += Later;
    }

    /// <summary>Whether this character has put the window somewhere.</summary>
    public static bool Has(Control window) => Find(window) is { } w && Of(w.Name) is not null;

    /// <summary>The player moved or resized the window.</summary>
    public static void Dragged(Control window)
    {
        if (_character is null || Find(window) is not { } w || w.When?.Invoke() == false) return;
        var view = window.GetViewportRect().Size;
        var size = (window as IResizableWindow)?.ChosenSize ?? Vector2.Zero;
        var at = window.GlobalPosition;
        _layouts.Of(_character)[w.Name] = new WindowPlace(at.X, at.Y, size.X, size.Y, view.X, view.Y);
        _changedAt = Time.GetTicksMsec();
    }

    /// <summary>Writes the file a moment after the last drag. Called now and then by the HUD.</summary>
    public static void FlushWhenStill()
    {
        if (_changedAt != 0 && Time.GetTicksMsec() - _changedAt > 1500) Flush();
    }

    /// <summary>@saveui: this character's layout under a name; what to say about it.</summary>
    public static string Save(string name)
    {
        if (_character is null) return "You are not in the world.";
        if (name.Trim() == "") return "Usage: @saveui name. " + Saved();
        Flush();
        Read(); // another client may have saved one since
        _layouts.SaveAs(name, _character);
        return Write() ? $"Window layout saved as {name.Trim()}. @loadui {name.Trim()} brings it back, for any character." : "The window layout couldn't be saved.";
    }

    /// <summary>@loadui: puts the windows where they were when a layout was saved.</summary>
    public static string Load(string name)
    {
        if (_character is null) return "You are not in the world.";
        if (name.Trim() == "") return "Usage: @loadui name. " + Saved();
        Flush();
        Read();
        if (!_layouts.LoadInto(_character, name)) return $"There is no window layout called {name.Trim()}. " + Saved();
        PlaceAll();
        Write();
        return $"Window layout {name.Trim()} loaded.";
    }

    private static string Saved() => _layouts.Named.Count == 0 ? "None are saved yet." : "Saved: " + string.Join(", ", _layouts.Named.Keys) + ".";

    private static (Control Window, string Name, Func<bool>? When)? Find(Control window)
    {
        foreach (var w in Windows)
            if (ReferenceEquals(w.Window, window)) return w;
        return null;
    }

    private static WindowPlace? Of(string name) => _character is { } c ? _layouts.Of(c).GetValueOrDefault(name) : null;

    private static void PlaceAll()
    {
        Windows.RemoveAll(w => !GodotObject.IsInstanceValid(w.Window));
        foreach (var w in Windows.ToList())
            if (w.Window.IsVisibleInTree()) Place(w.Window);
    }

    private static void Place(Control window)
    {
        if (Find(window) is not { } w || Of(w.Name) is not { } place || w.When?.Invoke() == false) return;
        if (window is IResizableWindow sized && place is { Width: > 0, Height: > 0 }) sized.ChosenSize = new Vector2(place.Width, place.Height);
        var view = window.GetViewportRect().Size;
        var (x, y) = place.On(view.X, view.Y, window.Size.X, window.Size.Y);
        var at = new Vector2(x, y).Round();
        // Several of a kind (chests): each a step down and across from the one before.
        while (Windows.Any(o => o.Name == w.Name && o.Window != window && GodotObject.IsInstanceValid(o.Window) && o.Window.IsVisibleInTree() && o.Window.GlobalPosition == at))
            at += new Vector2(24, 24);
        window.GlobalPosition = at;
    }

    private static void Read()
    {
        try
        {
            string path = ProjectSettings.GlobalizePath(FilePath);
            _layouts = File.Exists(path) ? WindowLayouts.FromJson(File.ReadAllText(path)) ?? new WindowLayouts() : new WindowLayouts();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PushWarning($"Can't read the window layouts: {e.Message}"); }
    }

    /// <summary>Writes this character's changes over what the file has now: two clients share it.</summary>
    private static void Flush()
    {
        if (_changedAt == 0 || _character is null) return;
        _changedAt = 0;
        var mine = _layouts.Of(_character);
        Read();
        _layouts.Characters[_character] = mine;
        Write();
    }

    private static bool Write()
    {
        try
        {
            string path = ProjectSettings.GlobalizePath(FilePath), part = path + ".part";
            File.WriteAllText(part, _layouts.ToJson());
            File.Move(part, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Can't write the window layouts: {e.Message}");
            return false;
        }
    }
}
