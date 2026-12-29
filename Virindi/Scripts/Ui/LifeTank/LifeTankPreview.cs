using AcClient.Core.Session;
using Godot;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// Development aid (<c>--lifetank-preview [page title]</c>): the LifeTank window on an offline
/// client, opened at the named page (e.g. "--lifetank-preview Loot"), with a few log lines;
/// "--reload" also loads a profile (as at login) and refreshes every page after the rebuild.
/// </summary>
public partial class LifeTankPreview : Control
{
    private readonly Main _main;
    private readonly string? _page;

    public LifeTankPreview(Main main, string? page)
    {
        _main = main;
        _page = page;
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var ground = new ColorRect { Color = new Color(0.16f, 0.2f, 0.15f) };
        ground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(ground);

        var driver = new Automation.BotDriver(new GameClient(), _main, null, _ => { });
        AddChild(driver);
        driver.Engine.Log("Macro", "Started (Normal, Melee)", AcClient.Core.Automation.BotLogLevel.Action);
        driver.Engine.Log("Combat", "Attacking Drudge Slinker");
        driver.Engine.Log("Healing", "Health at 42%: drinking a Healing Potion", AcClient.Core.Automation.BotLogLevel.Warning);

        var window = new LifeTankWindow(driver) { Visible = true, Position = new Vector2(460, 40) };
        AddChild(window);
        // The mini remote and the HUD beside it, clear of the window.
        AddChild(new MiniRemote(driver, window));
        AddChild(new MacroHud(driver));
        AddChild(new MetaWindows(driver));
        if (OS.GetCmdlineUserArgs().Contains("--meta-window") && driver.Engine.TryModule<AcClient.Core.Automation.VTank.Meta.MetaModule>() is { } meta)
            MetaWindowCheck(meta, window);
        if (OS.GetCmdlineUserArgs().Contains("--reload"))
        {
            // As at login: a profile loads and the pages rebuild.
            driver.Engine.Load(driver.Engine.Save());
            GD.Print("LifeTank reload: every page rebuilt.");
        }
        if (_page is not null && !_page.StartsWith("--") && !window.Open(_page)) GD.Print($"LifeTank has no page {_page}.");
        string? After(string flag) => Array.IndexOf(OS.GetCmdlineUserArgs(), flag) is >= 0 and var at && at + 1 < OS.GetCmdlineUserArgs().Length ? OS.GetCmdlineUserArgs()[at + 1] : null;
        if (OS.GetCmdlineUserArgs().Contains("--loot-click")) LootClick(window);
        if (After("--shot") is { } file) TakeOne(window, file);
        if (After("--shots") is { } folder) TakeAll(window, folder);
    }

    /// <summary>"--meta-window": a window as a meta makes it, with one of its buttons clicked with the mouse; prints what the meta did.</summary>
    private async void MetaWindowCheck(AcClient.Core.Automation.VTank.Meta.MetaModule meta, LifeTankWindow window)
    {
        window.Visible = false;
        meta.Views.Set(AcClient.Core.Automation.VTank.Meta.MetaView.Parse("Sample", "<view width=\"100\" height=\"110\" title=\"Quest run\"><control type=\"layout\">"
            + "<control type=\"static\" name=\"Info\" left=\"5\" top=\"5\" width=\"90\" height=\"16\" text=\"Pick one\" />"
            + "<control type=\"button\" name=\"Go\" left=\"5\" top=\"27\" width=\"90\" height=\"20\" text=\"Flag first\" actionexpr=\"uisetlabel[uigetcontrol[Sample,Info],Flagging]\" setstate=\"CheckRoute\" />"
            + "<control type=\"button\" name=\"No\" left=\"5\" top=\"52\" width=\"90\" height=\"20\" text=\"No flag\" />"
            + "<control type=\"button\" name=\"Stop\" left=\"5\" top=\"85\" width=\"90\" height=\"15\" text=\"STOP\" setstate=\"Default\" /></control></view>"));
        await ToSignal(GetTree().CreateTimer(0.7), SceneTreeTimer.SignalName.Timeout);
        var go = FindChildren("*", "Button", true, false).OfType<Button>().First(b => b.Text == "Flag first");
        var at = go.GetGlobalRect().GetCenter();
        GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at }, inLocalCoords: true);
        foreach (bool down in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at }, inLocalCoords: true);
        await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
        GD.Print($"META state {meta.CurrentState}, label {meta.Views.Find("Sample")?.Find("Info")?.Text}");
    }

    /// <summary>"--loot-click": clicks the third loot profile with the mouse, as a player would, and prints what is loaded.</summary>
    private async void LootClick(LifeTankWindow window)
    {
        window.Open("VTank profile");
        await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
        var page = window.Views.OfType<LootProfilePage>().First();
        var picks = page.FindChildren("*", "Button", true, false).OfType<Button>().Where(b => b.TooltipText.EndsWith(".utl", StringComparison.OrdinalIgnoreCase)).ToList();
        GD.Print($"LOOT profiles listed: {picks.Count}");
        if (picks.Count > 2)
        {
            var at = picks[2].GetGlobalRect().GetCenter();
            GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at });
            foreach (bool down in new[] { true, false })
                GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at });
            await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
        }
        GD.Print(string.Join(" | ", page.FindChildren("*", "Label", true, false).OfType<Label>().Where(l => l.IsVisibleInTree()).Select(l => l.Text)));
    }

    /// <summary>"--shot file.png": saves one frame after a moment and quits (to look at a layout).</summary>
    private async void TakeOne(LifeTankWindow window, string file)
    {
        await ToSignal(GetTree().CreateTimer(2.0), SceneTreeTimer.SignalName.Timeout);
        if (OS.GetCmdlineUserArgs().Contains("--fit-check")) FitCheck(window);
        GetViewport().GetTexture().GetImage().SavePng(file);
        GetTree().Quit();
    }

    /// <summary>"--shots folder": every page in turn, checked for fit and saved as Tab-Page.png.</summary>
    private async void TakeAll(LifeTankWindow window, string folder)
    {
        await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
        foreach (var page in window.Views.ToList())
        {
            window.Open(page.Title);
            await ToSignal(GetTree().CreateTimer(0.4), SceneTreeTimer.SignalName.Timeout);
            string name = page.Tab == page.Title ? page.Title : $"{page.Tab}-{page.Title}";
            GD.Print(name);
            FitCheck(window);
            GetViewport().GetTexture().GetImage().GetRegion(new Rect2I((Vector2I)window.Position - new Vector2I(10, 10), (Vector2I)window.Size + new Vector2I(20, 20)))
                .SavePng(System.IO.Path.Combine(folder, name.Replace(' ', '_') + ".png"));
        }
        GetTree().Quit();
    }

    /// <summary>
    /// "--fit-check": prints every visible control that sticks out of the window: past its right
    /// edge anywhere, or past its bottom when not inside a scroll area (which clips and scrolls).
    /// </summary>
    private static void FitCheck(Control window)
    {
        var bounds = window.GetGlobalRect().Grow(-2);
        int problems = 0;
        void Walk(Node node, bool scrolled)
        {
            foreach (var child in node.GetChildren())
            {
                if (child is not Control c) { Walk(child, scrolled); continue; }
                if (!c.IsVisibleInTree()) continue;
                var r = c.GetGlobalRect();
                float right = r.End.X - bounds.End.X, below = r.End.Y - bounds.End.Y;
                if (r.Size.X > 0 && (right > 0.5f || (!scrolled && below > 0.5f)))
                {
                    problems++;
                    GD.Print($"OVERFLOW {window.GetPathTo(c)} ({c.GetType().Name}) right {right:0} px, below {below:0} px");
                }
                Walk(c, scrolled || c is ScrollContainer);
            }
        }
        Walk(window, false);
        GD.Print(problems == 0 ? "FIT ok" : $"FIT {problems} control(s) stick out");
    }
}
