using Godot;
using AcClient.Core.World.Character;

namespace Virindi.Ui.Options;

/// <summary>
/// Development aid: the escape menu or one options page over a backdrop, no login needed.
/// Pages: menu, video, audio, interface, character, keys, capture (a binding waiting for a key), question (a
/// question window), map (the world map window and minimaps; reads the game files).
/// </summary>
public partial class OptionsPreview : Control
{
    private readonly Main? _main;
    private readonly string _page;

    public OptionsPreview(Main? main, string page)
    {
        _main = main;
        _page = page.ToLowerInvariant();
        Name = "OptionsPreview";
    }

    public override void _Ready()
    {
        if (_page == "selftest") SelfTest();
        if (_page == "map" && _main is not null)
        {
            // The world map window (Main has no map flag): "--options-preview map [--map-only] [--map-zoom 3]".
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(new Virindi.Ui.Map.MapPreview(_main, new AcClient.Core.Dat.DatCollection(_main.Settings.AcFolder)));
            return;
        }
        if (_page == "question")
        {
            Screen.Backdrop(this);
            QuestionWindow.Ask(this, "Buy House", "When you buy a landscape house like this one, you are restricted from buying another for 30 days. Are you sure you want to buy this house?",
                ("Buy House", null), ("Cancel", null));
            return;
        }
        Keybinds.Initialize();
        GameSettings.Current.ApplyAll(includeWindow: false);
        Screen.Backdrop(this);

        var menu = new EscapeMenu(_main);
        AddChild(menu);
        switch (_page)
        {
            case "menu": menu.Open(); break;
            case "audio": menu.OpenOptions(OptionsWindow.Page.Audio); break;
            case "interface": menu.OpenOptions(OptionsWindow.Page.Interface); break;
            case "character":
                // As a new character has them, changed only here.
                var on = new HashSet<CharacterOption> { CharacterOption.AutoRepeatAttacks, CharacterOption.IgnoreFellowshipRequests, CharacterOption.AutoTarget,
                    CharacterOption.ShareFellowshipExperience, CharacterOption.LeadMissileTargets, CharacterOption.ConfirmRareGems, CharacterOption.ShowHelm, CharacterOption.ShowCloak };
                OptionsWindow.ReadOption = o => on.Contains(o);
                OptionsWindow.SetOption = (o, v) => { if (v) on.Add(o); else on.Remove(o); };
                menu.OpenOptions(OptionsWindow.Page.Character);
                break;
            case "keys" or "capture": menu.OpenOptions(OptionsWindow.Page.Keybindings); break;
            default: menu.OpenOptions(OptionsWindow.Page.Video); break;
        }
        // "--shot file.png": save one frame after a moment and quit (to look at a layout).
        var args = OS.GetCmdlineUserArgs();
        int shot = Array.IndexOf(args, "--shot");
        if (shot >= 0 && shot + 1 < args.Length)
        {
            string file = args[shot + 1];
            GetTree().CreateTimer(2.0).Timeout += () =>
            {
                GetViewport().GetTexture().GetImage().SavePng(file);
                GetTree().Quit();
            };
        }
        if (_page == "capture")
        {
            var button = FindButton(this, "R");
            button?.EmitSignal(BaseButton.SignalName.Pressed);
        }
    }

    /// <summary>
    /// Checks the registry and settings round trips, printing PASS/FAIL lines. The player's
    /// keybinds.cfg and settings.cfg are copied aside first and put back afterwards.
    /// </summary>
    private static void SelfTest()
    {
        string[] files = { Keybinds.ConfigPath, "user://settings.cfg" };
        var saved = files.ToDictionary(f => f, f => Godot.FileAccess.FileExists(f) ? Godot.FileAccess.GetFileAsBytes(f) : null);
        int failures = 0;
        void Check(bool ok, string what)
        {
            GD.Print($"{(ok ? "PASS" : "FAIL")} {what}");
            if (!ok) failures++;
        }
        try
        {
            foreach (var f in files) DirAccess.RemoveAbsolute(f);
            Keybinds.Initialize();
            Check(Keybinds.Get(GameAction.MoveForward) == KeyChord.Of(Key.W), "default move_forward = W");
            Check(Keybinds.Get(GameAction.Walk) == KeyChord.Of(Key.Shift), "default walk = Shift");
            Check(Keybinds.Label(GameAction.TargetNext("being")) == "=", "next NPC or enemy label '='");
            Check(InputMap.HasAction(GameAction.OpenOptions) && InputMap.ActionGetEvents(GameAction.MoveForward).Count == 2, "InputMap rebuilt");

            foreach (var text in new[] { "W", "Ctrl+1", "Shift+Alt+F5", "Mouse:Middle", "Mouse:Xbutton1", "QuoteLeft", "Shift" })
                Check(KeyChord.Parse(text).ToString() == text, $"chord round trip '{text}' -> '{KeyChord.Parse(text)}'");
            Check(KeyChord.Parse("Nonsense").IsNone && KeyChord.Parse("").IsNone, "bad chord text is None");

            var displaced = Keybinds.Rebind(GameAction.Jump, 0, KeyChord.Of(Key.W));
            Check(displaced.Count == 1 && displaced[0].Action.Id == GameAction.MoveForward, "rebind reports displaced action");
            Check(Keybinds.Get(GameAction.MoveForward).IsNone && Keybinds.Get(GameAction.Jump) == KeyChord.Of(Key.W), "conflict moved the key");
            Keybinds.Rebind(GameAction.Use, 1, KeyChord.Parse("Ctrl+1"));
            Keybinds.Initialize(); // reload from disk
            Check(Keybinds.Get(GameAction.Jump) == KeyChord.Of(Key.W) && Keybinds.Get(GameAction.Use, 1) == KeyChord.Parse("Ctrl+1"), "bindings persist in keybinds.cfg");
            Check(Keybinds.Rebind(GameAction.Menu, 0, KeyChord.Of(Key.F1)).Count == 0 && Keybinds.Get(GameAction.Menu) == KeyChord.Of(Key.Escape), "menu key is fixed");

            var ctrl1 = new InputEventKey { PhysicalKeycode = Key.Key1, CtrlPressed = true, Pressed = true };
            var shift1 = new InputEventKey { PhysicalKeycode = Key.Key1, ShiftPressed = true, Pressed = true };
            Check(Keybinds.Matches(ctrl1, GameAction.Use) && !Keybinds.Matches(ctrl1, GameAction.ActionBar(1)), "exact chord wins (Ctrl+1 -> use)");
            Check(Keybinds.Matches(shift1, GameAction.ActionBar(1)), "extra modifier tolerated (Shift+1 -> slot 1)");
            Keybinds.ResetToDefaults();
            Check(Keybinds.Get(GameAction.MoveForward) == KeyChord.Of(Key.W) && Keybinds.Get(GameAction.Use, 1).IsNone, "reset to defaults");

            var settings = GameSettings.Current;
            string? changed = null;
            GameSettings.Changed += n => changed = n;
            settings.Fov = 75;
            Check(changed == nameof(GameSettings.Fov), "Changed event names the property");
            settings.ViewDistance = 99;
            Check(settings.ViewDistance == 6, "view distance clamped");
            settings.MusicVolume = 0.25f;
            settings.Save();
            var reloaded = GameSettings.Load();
            Check(Mathf.IsEqualApprox(reloaded.Fov, 75) && reloaded.ViewDistance == 6 && Mathf.IsEqualApprox(reloaded.MusicVolume, 0.25f), "settings persist");
            Check(GameSettings.Buses.All.All(b => AudioServer.GetBusIndex(b) >= 0), "audio buses exist: " + string.Join(",", Enumerable.Range(0, AudioServer.BusCount).Select(AudioServer.GetBusName)));
            var cfg = new ConfigFile();
            cfg.Load("user://settings.cfg");
            cfg.SetValue("server", "host", "example");
            cfg.Save("user://settings.cfg");
            settings.Save();
            cfg = new ConfigFile();
            cfg.Load("user://settings.cfg");
            Check((string)cfg.GetValue("server", "host", "") == "example", "GameSettings.Save keeps [server]");
            settings.ResetToDefaults();
        }
        finally
        {
            foreach (var (file, bytes) in saved)
            {
                DirAccess.RemoveAbsolute(file);
                if (bytes is null) continue;
                using var f = Godot.FileAccess.Open(file, Godot.FileAccess.ModeFlags.Write);
                f.StoreBuffer(bytes);
            }
        }
        GD.Print(failures == 0 ? "SELFTEST OK" : $"SELFTEST FAILED ({failures})");
    }

    private static Button? FindButton(Node node, string text)
    {
        if (node is Button b && b.Text == text) return b;
        foreach (var child in node.GetChildren())
            if (FindButton(child, text) is { } found) return found;
        return null;
    }
}
