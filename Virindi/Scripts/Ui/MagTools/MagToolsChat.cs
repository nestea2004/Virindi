using AcClient.Core.Automation.MagTools.Chat;
using Godot;

namespace Virindi.Ui.MagTools;

/// <summary>
/// Connects Mag-Tools' chat features to the HUD (after Mag-Tools by Mag-nus): the filter decides
/// what the chat window shows, the logger writes to user://magtools/chatlogs, and the client
/// options (frame cap, chat expanded at login) are applied when a profile loads.
/// </summary>
public partial class MagToolsChat : Node
{
    public const string LogFolder = "user://magtools/chatlogs";

    private Automation.BotDriver _driver = null!;
    private Hud.ChatFrame _chat = null!;
    private bool _focused = true;
    private string _expandedFor = "";

    public static MagToolsChat Attach(Control root, Hud.Hud hud, Automation.BotDriver driver, Hud.ChatFrame chat)
    {
        ChatLoggerModule.RootFolder = ProjectSettings.GlobalizePath(LogFolder);
        var node = new MagToolsChat { _driver = driver, _chat = chat, Name = "MagToolsChat" };
        root.AddChild(node);
        hud.HideChatLine = line => driver.Engine.TryModule<ChatFilterModule>()?.Hides(line) == true;
        driver.Engine.Loaded += node.Apply;
        node.TreeExiting += () => driver.Engine.Loaded -= node.Apply;
        node.Apply();
        return node;
    }

    private MagClientSettings? Client => _driver.Engine.TryModule<MagClientModule>()?.Settings;

    /// <summary>Applies the client options now (after a profile loaded, or the page changed them).</summary>
    public void Apply()
    {
        if (Client is not { } s) return;
        Engine.MaxFps = MagClientModule.FpsFor(s, _focused);
        string who = _driver.Engine.Host.Sheet.Name;
        if (s.MaximizeChatOnLogin && who.Length > 0 && who != _expandedFor)
        {
            _expandedFor = who;
            Callable.From(_chat.ExpandOnce).CallDeferred();
        }
    }

    private double _checkIn;

    // The name arrives with the character's first description, which may come after the profile loads.
    public override void _Process(double delta)
    {
        if ((_checkIn -= delta) > 0) return;
        _checkIn = 1;
        if (Client is { MaximizeChatOnLogin: true } && _driver.Engine.Host.Sheet.Name is { Length: > 0 } who && who != _expandedFor) Apply();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusIn) { _focused = true; Apply(); }
        else if (what == NotificationApplicationFocusOut) { _focused = false; Apply(); }
    }
}
