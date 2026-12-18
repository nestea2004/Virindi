using System.Text;
using AcClient.Core.Automation.MagTools.Chat;
using AcClient.Core.Messages;
using Godot;
using Virindi.Ui.LifeTank;
using Virindi.Ui.Options;

namespace Virindi.Ui.MagTools;

/// <summary>
/// Mag-Tools' chat page (after Mag-Tools by Mag-nus): the chat logger's history with a search by
/// channel, words and days, an import of Mag-Tools' own log files, the chat filter's options and
/// the client options (frame cap, chat expanded at login).
/// </summary>
public partial class ChatPage : MagToolsPage
{
    public override string Title => "Chat";
    public override int Order => 60;

    private static readonly (string Label, int Days)[] Ranges = [("Today", 1), ("3 days", 3), ("7 days", 7), ("30 days", 30), ("All", 0)];

    private ChatLoggerModule Logger => Engine.Module<ChatLoggerModule>();
    private ChatFilterModule Filter => Engine.Module<ChatFilterModule>();
    private MagClientModule ClientOptions => Engine.Module<MagClientModule>();

    private LoggedChannel _channels = LoggedChannel.All;
    private string _text = "";
    private int _days;
    private RichTextLabel _log = null!;
    private Label _status = null!;
    private int _shownVersion = -1;

    protected override void Build(Control content)
    {
        _shownVersion = -1;
        if (MagToolsPreview.Active && Logger.Log.Count == 0) AddSamples();
        var row = new HBoxContainer();
        row.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        row.AddThemeConstantOverride("separation", 16);
        content.AddChild(row);

        var left = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.7f };
        left.AddThemeConstantOverride("separation", 6);
        row.AddChild(left);
        BuildLog(left);

        var (box, scroll) = MenuKit.ScrollBox();
        box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.SizeFlagsVertical = SizeFlags.ExpandFill;
        box.CustomMinimumSize = new Vector2(280, 0);
        var right = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        right.AddThemeConstantOverride("separation", 2);
        var pad = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var side in new[] { "left", "right", "top", "bottom" }) pad.AddThemeConstantOverride("margin_" + side, 8);
        pad.AddChild(right);
        scroll.AddChild(pad);
        row.AddChild(box);
        BuildFilter(right);
        BuildClient(right);
        Refresh();
    }

    private void BuildLog(VBoxContainer column)
    {
        var s = Logger.Settings;
        column.AddChild(MenuKit.Heading("Chat log"));
        var options = SocialPageKit.Row(14);
        options.AddChild(MenuKit.Check("Log chat", s.Enabled, on => { s.Enabled = on; Changed(); }));
        options.AddChild(MenuKit.Check("Keep on disk", s.Persistent, on => { s.Persistent = on; Changed(); }));
        options.AddChild(MenuKit.Button("Open folder", () => OS.ShellOpen(ProjectSettings.GlobalizePath(MagToolsChat.LogFolder)), 120, low: true));
        column.AddChild(options);

        // Channels: the search's (what the list shows); right-click a box to also stop logging it.
        var channels = new HFlowContainer();
        channels.AddThemeConstantOverride("h_separation", 10);
        foreach (var c in ChatChannels.Listed)
        {
            var channel = c;
            var box = MenuKit.Check(ChatChannels.NameOf(c), (_channels & c) != 0, on => { _channels = on ? _channels | channel : _channels & ~channel; Redraw(); });
            box.TooltipText = (s.Channels & c) != 0 ? "Shown. Logged." : "Shown. Not logged (right-click to log it).";
            box.GuiInput += e =>
            {
                if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }) return;
                s.Channels ^= channel;
                box.TooltipText = (s.Channels & channel) != 0 ? "Shown. Logged." : "Shown. Not logged (right-click to log it).";
                box.Modulate = (s.Channels & channel) != 0 ? Colors.White : new Color(1, 1, 1, 0.5f);
                Changed();
            };
            if ((s.Channels & c) == 0) box.Modulate = new Color(1, 1, 1, 0.5f);
            channels.AddChild(box);
        }
        column.AddChild(channels);

        var search = SocialPageKit.Row(10);
        var find = MenuKit.Field("Find words or a name", 120);
        find.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        find.TextChanged += t => { _text = t.Trim(); Redraw(); };
        search.AddChild(find);
        var range = new OptionButton { CustomMinimumSize = new Vector2(110, 0) };
        foreach (var (label, _) in Ranges) range.AddItem(label);
        range.Selected = Ranges.Length - 1;
        range.ItemSelected += i => { _days = Ranges[(int)i].Days; Redraw(); };
        search.AddChild(range);
        search.AddChild(MenuKit.Button("Clear", () => { Logger.Log.Clear(); Redraw(); }, 80, low: true));
        column.AddChild(search);

        var (box2, scroll) = MenuKit.ScrollBox(dark: true);
        box2.SizeFlagsVertical = SizeFlags.ExpandFill;
        _log = new RichTextLabel { BbcodeEnabled = true, FitContent = true, ScrollFollowing = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, SelectionEnabled = true };
        _log.AddThemeFontSizeOverride("normal_font_size", 14);
        scroll.AddChild(_log);
        column.AddChild(box2);

        var import = SocialPageKit.Row(10);
        var folder = MenuKit.Field("Mag-Tools folder (blank: usual)", 120);
        folder.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        folder.TooltipText = "Default: " + MagToolsChatImport.DefaultFolder;
        folder.Text = s.ImportFolder;
        folder.TextChanged += t => { s.ImportFolder = t.Trim(); Changed(); };
        import.AddChild(folder);
        import.AddChild(MenuKit.Button("Import Mag-Tools logs", () =>
        {
            string from = s.ImportFolder.Length > 0 ? s.ImportFolder : MagToolsChatImport.DefaultFolder;
            int n = Logger.Import(from, Logger.Character.Length > 0 ? Logger.Character : null);
            if (n == 0 && Logger.Character.Length > 0) n = Logger.Import(from); // no log for this character: every one found
            _status.Text = n > 0 ? $"Imported {n:N0} lines from {from}" : $"No Mag-Tools chat logs found in {from}";
            Redraw();
        }, 190, low: true));
        column.AddChild(import);
        _status = MenuKit.Text("", MenuKit.Muted, size: 13);
        column.AddChild(_status);
    }

    private void BuildFilter(VBoxContainer column)
    {
        var s = Filter.Settings;
        column.AddChild(MenuKit.Heading("Chat filter"));
        column.AddChild(MenuKit.Check("Hide the lines ticked below", s.Enabled, on => { s.Enabled = on; Changed(); }));
        string group = "";
        foreach (var option in ChatFilterRules.Options)
        {
            if (option.Group != group)
            {
                group = option.Group;
                column.AddChild(MenuKit.Text(group, MenuKit.TableHead, size: 14));
            }
            var o = option;
            column.AddChild(MenuKit.Check(o.Label, o.Get(s), on => { o.Set(s, on); Changed(); }));
        }
        column.AddChild(MenuKit.Text("Also hide lines matching (one regular expression a line)", MenuKit.TableHead, size: 14));
        var patterns = new TextEdit { Text = string.Join("\n", s.Patterns), CustomMinimumSize = new Vector2(0, 70), WrapMode = TextEdit.LineWrappingMode.Boundary };
        var warning = MenuKit.Text("", MenuKit.Warning, size: 13);
        patterns.TextChanged += () =>
        {
            s.Patterns = patterns.Text.Split('\n').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            var bad = s.Patterns.Where(p => ChatFilterRules.Pattern(p) is null).ToList();
            warning.Text = bad.Count == 0 ? "" : "Not a valid pattern: " + string.Join(", ", bad);
            Changed();
        };
        column.AddChild(patterns);
        column.AddChild(warning);
    }

    private void BuildClient(VBoxContainer column)
    {
        var s = ClientOptions.Settings;
        column.AddChild(MenuKit.Heading("Client"));
        column.AddChild(MenuKit.Check("Expand the chat at login", s.MaximizeChatOnLogin, on => { s.MaximizeChatOnLogin = on; Changed(); }));
        column.AddChild(BuffsUi.Slider("Frame cap", 0, 240, 10, s.MaxFps, v => v <= 0 ? "Off" : $"{v:0} fps", v => s.MaxFps = (int)v, Saved));
        column.AddChild(BuffsUi.Slider("When not focused", 0, 60, 5, s.UnfocusedFps, v => v <= 0 ? "Same" : $"{v:0} fps", v => s.UnfocusedFps = (int)v, Saved));
    }

    private void Saved()
    {
        Changed();
        GetTree()?.Root.FindChild("MagToolsChat", true, false)?.Call(nameof(MagToolsChat.Apply));
    }

    private void Redraw() { _shownVersion = -1; Refresh(); }

    public override void Refresh()
    {
        if (_log is null || !IsInstanceValid(_log)) return;
        var log = Logger.Log;
        if (log.Version == _shownVersion) return;
        _shownVersion = log.Version;
        var search = new ChatSearch(_channels, _text, _days > 0 ? DateTime.Today.AddDays(1 - _days) : null);
        var found = log.Find(search);
        var text = new StringBuilder();
        foreach (var line in found.Skip(Math.Max(0, found.Count - 500)))
            text.Append($"[color=#7D7A73]{line.Time:MM-dd HH:mm}[/color] [color={Colour(line.Channel)}]{Escape(ChannelTag(line))}{Escape(line.Display)}[/color]\n");
        _log.Text = text.ToString();
        _status.Text = found.Count > 500 ? $"{found.Count:N0} lines found; showing the last 500" : $"{found.Count:N0} lines";
        if (Filter.Hidden > 0) _status.Text += $" · {Filter.Hidden:N0} hidden from chat this session";
    }

    private static string ChannelTag(LoggedChat c) => c.Channel is LoggedChannel.Area or LoggedChannel.Tells or LoggedChannel.Emotes ? "" : $"[{ChatChannels.NameOf(c.Channel)}] ";

    private static string Escape(string s) => s.Replace("[", "[lb]");

    private static string Colour(LoggedChannel c) => c switch
    {
        LoggedChannel.Tells => "#E9A6F2",
        LoggedChannel.Fellowship => "#79D9E8",
        LoggedChannel.Allegiance => "#E6C85A",
        LoggedChannel.Trade => "#E8B279",
        LoggedChannel.Lfg => "#9FD279",
        LoggedChannel.Emotes => "#BDB8AC",
        LoggedChannel.Area => "#F9F9F3",
        _ => "#C9D6F2",
    };

    private void AddSamples()
    {
        var now = DateTime.Now;
        (int Minutes, LoggedChannel Channel, string Sender, string Text)[] lines =
        [
            (95, LoggedChannel.General, "Aerin", "Anyone know where the Black Marrow keys drop?"),
            (80, LoggedChannel.Trade, "Torvald", "WTB salvaged steel, paying 50k a bag"),
            (60, LoggedChannel.Tells, "Mira", "Want to run Aerlinthe in ten?"),
            (58, LoggedChannel.Tells, "You", "Sure, invite me when you're ready"),
            (40, LoggedChannel.Fellowship, "Mira", "Recall to the lifestone, regroup at the portal"),
            (30, LoggedChannel.Area, "Torvald", "Thanks for the buffs!"),
            (20, LoggedChannel.Allegiance, "Halvard", "Monarch's raid starts at the top of the hour"),
            (5, LoggedChannel.Lfg, "Edda", "LF2M for Graveyard, level 150+"),
        ];
        foreach (var l in lines) Logger.Log.Add(new LoggedChat(now.AddMinutes(-l.Minutes), l.Channel, l.Sender, l.Text), write: false);
    }
}
