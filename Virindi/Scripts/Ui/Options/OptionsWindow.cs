using Godot;
using AcClient.Core.World.Character;

namespace Virindi.Ui.Options;

/// <summary>
/// The options window, as AC++'s Settings section of the main menu window (ACUI
/// layouts/windows/settings): pages Video, Audio, Interface, Character and Keybinds under the section row.
/// Each page is one scroll box (840 by 538) over two columns of option groups, headings with the
/// marker and line, slider rows 47, drop-down rows 32 and check rows 21, 10 apart and 20 between
/// groups, and Defaults at the bottom right (it asks first, then resets only that page; the
/// Character page has none, its options are kept on the server). Every
/// change applies at once through <see cref="GameSettings.Current"/> (or <see cref="Keybinds"/>);
/// closing the window writes settings.cfg.
/// </summary>
public partial class OptionsWindow : MenuWindow
{
    public enum Page { Video, Audio, Interface, Character, Keybindings }

    private static readonly string[] Groups = { "video", "audio", "interface" };
    private static readonly string[] Titles = { "Video", "Audio", "Interface", "Character", "Keybinds" };

    private KeybindingsTab _keys = null!;
    private readonly List<(CharacterOption Option, bool Inverted, CheckBox Box)> _character = new();

    /// <summary>
    /// The Character page's options are kept on the server, so the world screen reads one (null
    /// while not logged in) and sets it.
    /// </summary>
    public static Func<CharacterOption, bool?>? ReadOption { get; set; }
    public static Action<CharacterOption, bool>? SetOption { get; set; }

    private readonly List<Page> _shown = new(); // the pages this window has, in tab order

    /// <param name="characterPage">False at character select: the Character page needs a character in the world.</param>
    public OptionsWindow(bool characterPage = true) : base("Settings", "Close (Esc)")
    {
        Name = "Options";
        foreach (var page in Enum.GetValues<Page>())
            if (page != Page.Character || characterPage) _shown.Add(page);
        foreach (var page in _shown)
            if (page != Page.Keybindings) Fill(page, AddPage(Titles[(int)page]));
        var keys = AddPage(Titles[(int)Page.Keybindings]);
        _keys = new KeybindingsTab();
        _keys.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _keys.OffsetLeft = _keys.OffsetTop = Padding;
        _keys.OffsetRight = _keys.OffsetBottom = -Padding;
        keys.AddChild(_keys);
        _keys.DefaultsPressed += () => AskDefaults(Page.Keybindings);
        VisibilityChanged += () => { if (Visible) RefreshServerOptions(); };
    }

    /// <summary>Shows the server's current value of the character options (greyed out while not logged in).</summary>
    public void RefreshServerOptions()
    {
        foreach (var (option, inverted, box) in _character)
        {
            bool? on = ReadOption?.Invoke(option);
            box.SetPressedNoSignal(on is { } v && v != inverted);
            box.Disabled = on is null;
        }
    }

    /// <summary>True while the Keybindings tab waits for a key (Escape then cancels it, not the window).</summary>
    public bool IsCapturingKey => _keys.IsCapturing;

    public void ShowPage(Page page) => ShowPage(_shown.IndexOf(page));

    public override void Close()
    {
        _keys.CancelCapture();
        GameSettings.Current.Save();
        base.Close();
    }

    private void AskDefaults(Page page) =>
        QuestionWindow.Ask(this, "", "Set every option on this page to its default?", ("Defaults", () => ResetPage(page)), ("Cancel", null));

    private void ResetPage(Page page)
    {
        if (page == Page.Keybindings)
        {
            _keys.CancelCapture();
            Keybinds.ResetToDefaults();
            return;
        }
        GameSettings.Current.ResetToDefaults(Groups[(int)page]);
        var holder = Page(_shown.IndexOf(page));
        foreach (var child in holder.GetChildren()) { holder.RemoveChild(child); child.QueueFree(); }
        Fill(page, holder);
    }

    // ------------------------------------------------------------------ pages

    /// <summary>A page: the scroll box with its two columns, and Defaults on the bottom line.</summary>
    private void Fill(Page page, Control holder)
    {
        var content = Content(holder);
        var (box, scroll) = MenuKit.ScrollBox();
        box.Position = Vector2.Zero;
        box.Size = new Vector2(840, 538);
        content.AddChild(box);
        var sheet = new Sheet();
        scroll.AddChild(sheet);
        var s = GameSettings.Current;
        switch (page)
        {
            case Page.Video: BuildVideo(sheet, s); break;
            case Page.Audio: BuildAudio(sheet, s); break;
            case Page.Interface: BuildInterface(sheet, s); break;
            case Page.Character: BuildCharacter(sheet); return;
        }
        var defaults = MenuKit.Button("Defaults", () => AskDefaults(page));
        defaults.TooltipText = "Restore this page's defaults";
        defaults.Position = new Vector2(840 - 96, 582 - 32);
        content.AddChild(defaults);
    }

    /// <summary>
    /// The two columns inside a page's scroll box: the left 378 wide from 10, the right from
    /// 412 to the scrollbar. Headings span the column, rows sit 12 in from its sides.
    /// </summary>
    private sealed partial class Sheet : Control
    {
        public readonly VBoxContainer Left = Column(), Right = Column();
        private VBoxContainer _into;

        public Sheet()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            AddChild(Left);
            AddChild(Right);
            _into = Left;
            Left.Position = new Vector2(10, 12);
            Left.Size = new Vector2(378, 0);
            Right.Position = new Vector2(412, 12);
            Right.Size = new Vector2(404, 0);
            Left.MinimumSizeChanged += Fit;
            Right.MinimumSizeChanged += Fit;
        }

        private static VBoxContainer Column()
        {
            var column = new VBoxContainer();
            column.AddThemeConstantOverride("separation", 10);
            return column;
        }

        private void Fit()
        {
            Left.Size = new Vector2(378, 0);
            Right.Size = new Vector2(404, 0);
            CustomMinimumSize = new Vector2(0, 12 + MathF.Max(Left.GetCombinedMinimumSize().Y, Right.GetCombinedMinimumSize().Y) + 12);
        }

        /// <summary>Starts a group in the left or right column (20 below the last one).</summary>
        public void Group(string title, bool right = false)
        {
            _into = right ? Right : Left;
            if (_into.GetChildCount() > 0) _into.AddChild(new Control()); // 10 + 10: the gap between groups
            _into.AddChild(MenuKit.Heading(title));
        }

        /// <summary>Adds a row 12 in from the column's sides.</summary>
        public T Row<T>(T row) where T : Control
        {
            var margin = new MarginContainer();
            margin.AddThemeConstantOverride("margin_left", 12);
            margin.AddThemeConstantOverride("margin_right", 12);
            margin.AddChild(row);
            _into.AddChild(margin);
            return row;
        }
    }

    private static void BuildVideo(Sheet grid, GameSettings s)
    {
        grid.Group("Display Options");
        OptionButton? resolution = null;
        Choice(grid, "Window mode", new[] { "Windowed", "Borderless fullscreen", "Fullscreen" }, (int)s.WindowMode, i =>
        {
            s.WindowMode = (WindowModeSetting)i;
            if (resolution is not null) resolution.Disabled = s.WindowMode != WindowModeSetting.Windowed;
        });

        var sizes = AvailableResolutions(s.Resolution);
        resolution = Choice(grid, "Resolution", sizes.Select(r => $"{r.X} x {r.Y}").ToArray(), Math.Max(0, sizes.IndexOf(s.Resolution)),
            i => s.Resolution = sizes[i]);
        resolution.Disabled = s.WindowMode != WindowModeSetting.Windowed;
        resolution.TooltipText = "Window size (windowed mode only)";

        Choice(grid, "Vertical sync", new[] { "Off", "On", "Adaptive" }, (int)s.VSync, i => s.VSync = (VSyncSetting)i);
        var limits = GameSettings.FpsLimits;
        int fpsIndex = Array.IndexOf(limits, s.MaxFps);
        Choice(grid, "Frame rate limit", limits.Select(f => f == 0 ? "Unlimited" : $"{f} fps").ToArray(), fpsIndex < 0 ? 0 : fpsIndex,
            i => s.MaxFps = limits[i]);
        Check(grid, "Show frame rate (fps)", s.ShowFps, v => s.ShowFps = v).TooltipText = "At the top of the screen while in the world. A key turns it on and off too (Keybinds, System).";
        grid.Group("Sky and Weather");
        Check(grid, "Always daylight outdoors", s.AlwaysDaylight, v => s.AlwaysDaylight = v).TooltipText = "It stays midday for you, whatever the time in Dereth.";
        Check(grid, "Weather effects", s.Weather, v => s.Weather = v).TooltipText = "Off: no rain or snow falls around you in bad weather. The sky stays as dark as it is.";
        Check(grid, "Distance fog", s.DistanceFog, v => s.DistanceFog = v).TooltipText = "The haze that hides where the land stops being drawn. Off: you see clearly to that edge, and there are no light shafts either.";
        grid.Group("Graphics Options", right: true);
        Slider(grid, "Render scale", 50, 100, 5, s.RenderScale * 100, v => $"{v:0}%", v => s.RenderScale = (float)v / 100f);
        Choice(grid, "Anti-aliasing (MSAA)", new[] { "Off", "2x", "4x", "8x" }, (int)s.Msaa, i => s.Msaa = (MsaaSetting)i);
        Check(grid, "Smooth edges (FXAA)", s.Fxaa, v => s.Fxaa = v);
        Choice(grid, "Shadows", new[] { "Off", "Low", "Medium", "High" }, (int)s.Shadows, i => s.Shadows = (ShadowSetting)i);
        Choice(grid, "Lighting", new[] { "Classic", "Enhanced", "Ultra" }, (int)s.Lighting, i => s.Lighting = (LightingSetting)i).TooltipText =
            "Classic: the retail look.\nEnhanced: soft shadows in corners, glow, film-style colour, light shafts in the haze, portals and lifestones that glow and light the ground.\n"
            + "Ultra: Enhanced, and light bouncing off the ground and walls (the heaviest).";
        Slider(grid, "Dungeon brightness", 40, 250, 10, s.DungeonBrightness * 100, v => $"{v:0}%", v => s.DungeonBrightness = (float)v / 100f);
        grid.Group("Camera Options", right: true);
        Slider(grid, "View distance", 1, 6, 1, s.ViewDistance, v =>
        {
            int n = (int)v * 2 + 1;
            return $"{v:0} landblock{(v > 1 ? "s" : "")} ({n}x{n})";
        }, v => s.ViewDistance = (int)v);
        Slider(grid, "Field of view", 45, 100, 1, s.Fov, v => $"{v:0}°", v => s.Fov = (float)v);
    }

    private static void BuildAudio(Sheet grid, GameSettings s)
    {
        grid.Group("Sound Options");
        static string Percent(double v) => v <= 0 ? "Muted" : $"{v:0}%";
        Slider(grid, "Master volume", 0, 100, 1, s.MasterVolume * 100, Percent, v => s.MasterVolume = (float)v / 100f);
        Slider(grid, "Music", 0, 100, 1, s.MusicVolume * 100, Percent, v => s.MusicVolume = (float)v / 100f)
            .TooltipText = "Your own music, from the music folder.";
        Slider(grid, "Effects", 0, 100, 1, s.EffectsVolume * 100, Percent, v => s.EffectsVolume = (float)v / 100f);
        grid.Group("World and Interface Sounds", right: true);
        Slider(grid, "Ambient", 0, 100, 1, s.AmbientVolume * 100, Percent, v => s.AmbientVolume = (float)v / 100f);
        Slider(grid, "Interface sounds", 0, 100, 1, s.UiVolume * 100, Percent, v => s.UiVolume = (float)v / 100f);
        grid.Group("Your Music");
        var open = grid.Row(MenuKit.Button("Open music folder", Virindi.Audio.MusicPlayer.OpenFolder, 180, low: true));
        open.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        open.TooltipText = "Put MP3, OGG or WAV files in its Login, Town, Wilderness, Dungeon and Combat folders.\n/music says what is playing, /music next plays another.";
        grid.Group("Background");
        Check(grid, "Mute when Virindi isn't the active window", s.MuteInBackground, v => s.MuteInBackground = v);
    }

    private static void BuildInterface(Sheet grid, GameSettings s)
    {
        grid.Group("User Interface Options");
        // The UI scale resizes this window too, so it applies when the slider is let go.
        Slider(grid, "Interface scale", 75, 150, 5, s.UiScale * 100, v => $"{v:0}%", v => s.UiScale = (float)v / 100f, onRelease: true);
        Check(grid, "Lock windows in place", s.LockWindows, v => s.LockWindows = v).TooltipText =
            "Windows, the chat and the other pieces of the screen can't be dragged or resized by accident. /lockui does the same.\nPlugin windows keep their own locks.";
        Slider(grid, "Chat text size", GameSettings.MinChatTextSize, GameSettings.MaxChatTextSize, 1, s.ChatTextSize, v => $"{v:0} px", v => s.ChatTextSize = (int)v);
        Check(grid, "Chat timestamps", s.ChatTimestamps, v => s.ChatTimestamps = v);
        Check(grid, "Always show quest stamps in chat", s.ShowQuestStamps, v => s.ShowQuestStamps = v)
            .TooltipText = "Off: the quest list only shows in chat when you type /myquests, not when a meta or plugin asks for it";
        Check(grid, "Show names over heads", s.ShowNames, v => s.ShowNames = v);
        Check(grid, "Show all NPC and creature names", s.ShowNpcNames, v => s.ShowNpcNames = v)
            .TooltipText = "Off: only your target's name, the one under the mouse, and players'";
        ScreenshotRow(grid, s);
        ProfileRow(grid, s);
        grid.Group("Camera and Mouse Options");
        Slider(grid, "Mouse-look sensitivity", 0.1, 3, 0.05, s.MouseSensitivity, v => $"{v:0.00}x", v => s.MouseSensitivity = (float)v);
        Check(grid, "Invert mouse Y", s.InvertY, v => s.InvertY = v);
        Check(grid, "Invert zoom keys", s.InvertZoomKeys, v => s.InvertZoomKeys = v).TooltipText = "Off: Numpad + zooms out and Numpad - zooms in. On: the other way round.";
        Slider(grid, "Camera distance", 3, 60, 1, s.CameraDistance, v => $"{v:0} m", v => s.CameraDistance = (float)v);

        // Unit frames and the buff bar (top-left and top-right of the HUD).
        grid.Group("Unit Frame and Buff Options", right: true);
        var barText = Choice(grid, "Health, stamina and mana text", new[] { "Value (812 / 1000)", "Percent (81%)", "Both", "None" }, (int)s.BarText,
            i => s.BarText = (BarTextSetting)i);
        barText.TooltipText = "What the player and target frames print on their bars. A target's health is only ever known as a percentage.";
        var pulse = Check(grid, "Low-health warning", s.LowHealthWarning, v => s.LowHealthWarning = v);
        pulse.TooltipText = "The player frame pulses red while health is below a quarter.";
        // The bar itself condenses in place too: wheel over its icons resizes, Ctrl+wheel changes
        // icons per row, and its arrow tabs collapse each half; those land in these same settings.
        int minSize = GameSettings.MinBuffIconSize, maxSize = GameSettings.MaxBuffIconSize;
        int minRow = GameSettings.MinBuffsPerRow, maxRow = GameSettings.MaxBuffsPerRow;
        const string wheel = "\nOver the buff bar: mouse wheel resizes the icons, Ctrl+wheel changes icons per row, the arrow tab collapses.";
        Slider(grid, "Buff icon size", minSize, maxSize, 2, s.BuffIconSize, v => $"{v:0} px", v => s.BuffIconSize = (int)v).TooltipText = "Size of the buff icons." + wheel;
        Slider(grid, "Debuff icon size", minSize, maxSize, 2, s.DebuffIconSize, v => $"{v:0} px", v => s.DebuffIconSize = (int)v).TooltipText = "Size of the debuff icons (red edges)." + wheel;
        Slider(grid, "Buffs per row", minRow, maxRow, 1, s.BuffsPerRow, v => $"{v:0} icons", v => s.BuffsPerRow = (int)v).TooltipText = "How many buffs fit in a row before the next row starts." + wheel;
        Slider(grid, "Debuffs per row", minRow, maxRow, 1, s.DebuffsPerRow, v => $"{v:0} icons", v => s.DebuffsPerRow = (int)v).TooltipText = "How many debuffs fit in a row before the next row starts." + wheel;
        Check(grid, "Compact buff timers", s.BuffCompactTimers, v => s.BuffCompactTimers = v).TooltipText = "Small time text on the buff icons instead of a line underneath: shorter rows.";
        Check(grid, "Compact debuff timers", s.DebuffCompactTimers, v => s.DebuffCompactTimers = v).TooltipText = "Small time text on the debuff icons instead of a line underneath.";
        Check(grid, "Collapse buffs to one row", s.BuffsCollapsed, v => s.BuffsCollapsed = v).TooltipText =
            "One row of the buffs that run out soonest; item spells and the rest fold into a \"+N\" icon that lists them on hover. The arrow tab at the bar's right end toggles this.";
        Check(grid, "Collapse debuffs to one row", s.DebuffsCollapsed, v => s.DebuffsCollapsed = v).TooltipText =
            "One row of debuffs, the rest folded into a \"+N\" icon. The arrow tab beside the debuffs toggles this.";
        var items = Check(grid, "Show item spells on the buff bar", s.ShowItemSpells, v => s.ShowItemSpells = v);
        items.TooltipText = "Spells cast by worn items never wear off; turn this off to show only timed buffs, debuffs and vitae.";
    }

    /// <summary>The options the server keeps with the character: they follow it to any computer.</summary>
    private void BuildCharacter(Sheet grid)
    {
        // "inverted": the server has "ignore requests", the row says "accept requests".
        void Row(CharacterOption option, string label, string tip, bool inverted = false)
        {
            var box = Check(grid, label, false, v => SetOption?.Invoke(option, v != inverted));
            box.TooltipText = tip + "\nSaved on the server with your character; change it while logged in.";
            _character.Add((option, inverted, box));
        }

        grid.Group("Requests From Others");
        Row(CharacterOption.IgnoreFellowshipRequests, "Accept fellowship invites", "Off: invitations to join a fellowship are turned down without asking you. New characters start with this off.", inverted: true);
        Row(CharacterOption.AutoAcceptFellowship, "Join fellowships without asking", "You join a fellowship as soon as somebody invites you. \"Accept fellowship invites\" must be on too.");
        Row(CharacterOption.IgnoreTradeRequests, "Accept trade requests", "Off: nobody can open a trade with you.", inverted: true);
        Row(CharacterOption.IgnoreAllegianceRequests, "Accept allegiance requests", "Off: nobody can swear allegiance to you.", inverted: true);
        Row(CharacterOption.LetOthersGiveYouItems, "Let others give you items", "Other players can hand you items without a trade.");
        Row(CharacterOption.AcceptCorpseLooting, "Accept corpse looting permission", "Lets other players give you permission to loot their corpses, with @permit add and your name.");
        grid.Group("Fellowship");
        Row(CharacterOption.ShareFellowshipExperience, "Share experience", "Fellowships you create share their experience.");
        Row(CharacterOption.ShareFellowshipLoot, "Share loot", "The rest of your fellowship may loot what you kill.");
        grid.Group("Combat");
        Row(CharacterOption.AutoRepeatAttacks, "Repeat attacks", "Keep attacking the same target until it dies. Off: one attack each time you press the key.");
        Row(CharacterOption.AutoTarget, "Auto-target", "Attacking with nothing selected picks the nearest enemy in sight. When the one you are fighting dies, the next one is selected.");
        Row(CharacterOption.UseChargeAttack, "Charge attacks", "On: a short sprint to a melee target, which gives up if it is too far. Off: you run to it at your normal speed, however far.");
        Row(CharacterOption.LeadMissileTargets, "Lead missile targets", "Arrows, bolts and thrown weapons are aimed at where a moving target will be. Off: at where it is.");
        Row(CharacterOption.UseFastMissiles, "Fast missiles", "Arrows, bolts and thrown weapons fly faster, in a flatter line.");

        grid.Group("Chat Channels");
        Row(CharacterOption.ListenToGeneralChat, "General chat", "Hear and speak on the General channel (@general). @join general and @leave general do the same.");
        Row(CharacterOption.ListenToTradeChat, "Trade chat", "Hear and speak on the Trade channel (@trade).");
        Row(CharacterOption.ListenToLfgChat, "Looking for group chat", "Hear and speak on the LFG channel (@lfg).");
        Row(CharacterOption.ListenToRoleplayChat, "Roleplay chat", "Hear and speak on the Roleplay channel (@roleplay). New characters start with this off.");
        Row(CharacterOption.ListenToSocietyChat, "Society chat", "Hear and speak with your society (@society). New characters start with this off.");
        Row(CharacterOption.ListenToAllegianceChat, "Allegiance chat", "Hear and speak with your allegiance (@a).");

        grid.Group("Your Look", right: true);
        Row(CharacterOption.ShowHelm, "Show your helm", "Off: everybody sees your head without what you wear on it.");
        Row(CharacterOption.ShowCloak, "Show your cloak", "Off: nobody sees your cloak.");
        grid.Group("What Others See", right: true);
        Row(CharacterOption.AppearOffline, "Appear offline", "Your friends see you as offline.");
        Row(CharacterOption.ShowDateOfBirth, "Show your date of birth", "Players who examine you see when the character was made.");
        Row(CharacterOption.ShowAge, "Show your age", "Players who examine you see how long you have played.");
        Row(CharacterOption.ShowDeaths, "Show your number of deaths", "Players who examine you see how often you died.");
        Row(CharacterOption.ShowNumberOfTitles, "Show your number of titles", "Players who examine you see how many titles you have.");
        Row(CharacterOption.ShowChessRank, "Show your chess rank", "Players who examine you see your chess rank.");
        Row(CharacterOption.ShowFishingSkill, "Show your fishing skill", "Players who examine you see your fishing skill.");
        Row(CharacterOption.AttemptToDeceive, "Try to deceive other players", "When a player examines you, your Deception skill tries to hide your details.");
        grid.Group("Other", right: true);
        Row(CharacterOption.AskBeforeCrafting, "Ask before crafting", "Before tinkering, imbuing or another craft that can fail, the server asks first and the Tinkering window shows your chance. Off: it just goes ahead.");
        Row(CharacterOption.ConfirmRareGems, "Ask before using a rare gem", "The server asks first when you use a rare gem.");
        Row(CharacterOption.ShowAllegianceLogons, "Show allegiance logons", "A line in chat when a member of your allegiance logs in or out.");
        Row(CharacterOption.HideHouseBarriers, "Glow at private houses", "The glow on you when the barrier of a house you may not enter stops you. The barrier is there either way.", inverted: true);
        RefreshServerOptions();
    }

    private static List<Vector2I> AvailableResolutions(Vector2I current)
    {
        var screen = new Vector2I(int.MaxValue, int.MaxValue);
        try
        {
            if (DisplayServer.GetName() != "headless") screen = DisplayServer.ScreenGetSize();
        }
        catch (Exception) { /* keep the full list */ }
        var list = GameSettings.Resolutions.Where(r => r.X <= screen.X && r.Y <= screen.Y).ToList();
        if (!list.Contains(current)) list.Add(current);
        return list.OrderBy(r => r.X * r.Y).ToList();
    }

    // ------------------------------------------------------------------ rows

    private static OptionButton Choice(Sheet sheet, string label, string[] items, int selected, Action<int> changed)
    {
        float width = items.Max(i => Palette.Serif.GetStringSize(i, HorizontalAlignment.Left, -1, MenuKit.BodySize).X) + 56;
        var row = sheet.Row(new MenuChoice(label, items, selected, MathF.Max(80, MathF.Ceiling(width))));
        row.Drop.ItemSelected += i => changed((int)i);
        return row.Drop;
    }

    /// <summary>The folder for metas, routes and loot profiles: typed in (blank for Documents\Virindi), used from the next start.</summary>
    private static void ProfileRow(Sheet sheet, GameSettings s)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        row.AddChild(MenuKit.Text("Profile folder", MenuKit.Ink));
        var folder = MenuKit.Field("Documents\\Virindi", 100);
        folder.Text = s.ProfileFolder;
        folder.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        folder.TooltipText = "Where your metas, routes and loot profiles are, from the next start: your files are copied there. Leave blank for "
            + AcClient.Core.Automation.VTank.ProfileLibrary.DefaultRoot;
        void Take() => s.ProfileFolder = folder.Text;
        folder.TextSubmitted += _ => Take();
        folder.FocusExited += Take;
        row.AddChild(folder);
        sheet.Row(row);
    }

    /// <summary>The screenshot folder: typed in (blank for the game's own), taken on Enter or leaving the box.</summary>
    private static void ScreenshotRow(Sheet sheet, GameSettings s)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        row.AddChild(MenuKit.Text("Screenshot folder", MenuKit.Ink));
        var folder = MenuKit.Field("The game's own folder", 100); // small: it widened the column into the one beside it
        folder.Text = s.ScreenshotFolder;
        folder.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        folder.TooltipText = "Where screenshots are saved; leave blank for the game's own folder ("
            + ProjectSettings.GlobalizePath(GlobalHotkeys.DefaultScreenshotFolder) + ")";
        void Take() => s.ScreenshotFolder = folder.Text;
        folder.TextSubmitted += _ => Take();
        folder.FocusExited += Take;
        row.AddChild(folder);
        sheet.Row(row);
    }

    private static CheckBox Check(Sheet sheet, string label, bool value, Action<bool> changed) =>
        sheet.Row(MenuKit.Check(label, value, changed));

    private static MenuSlider Slider(Sheet sheet, string label, double min, double max, double step, double value,
        Func<double, string> format, Action<double> changed, bool onRelease = false)
    {
        var row = sheet.Row(new MenuSlider(label, min, max, step, value, format));
        var slider = row.Slider;
        bool dragging = false;
        slider.DragStarted += () => dragging = true;
        slider.DragEnded += moved =>
        {
            dragging = false;
            if (onRelease && moved) changed(slider.Value);
        };
        slider.ValueChanged += v =>
        {
            if (!onRelease || !dragging) changed(v);
        };
        return row;
    }
}
