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

        var window = new LifeTankWindow(driver) { Visible = true, Position = new Vector2(40, 40) };
        AddChild(window);
        // The mini remote beside it (the window's own pages are the main thing here).
        AddChild(new MiniRemote(driver, window));
        AddChild(new MacroHud(driver));
        // "--shot file.png": save one frame after a moment and quit (to look at a layout).
        int shot = Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot");
        if (shot >= 0 && shot + 1 < OS.GetCmdlineUserArgs().Length)
        {
            string file = OS.GetCmdlineUserArgs()[shot + 1];
            GetTree().CreateTimer(2.0).Timeout += () =>
            {
                GetViewport().GetTexture().GetImage().SavePng(file);
                GetTree().Quit();
            };
        }
        if (OS.GetCmdlineUserArgs().Contains("--reload"))
        {
            // As at login: a profile loads and the pages rebuild; then every page refreshes.
            driver.Engine.Load(driver.Engine.Save());
            for (int i = 0; ; i++)
            {
                Control shown;
                try { shown = window.Page(i); } catch (ArgumentOutOfRangeException) { break; }
                window.ShowPage(i);
                if (shown is LifeTankPage page) page.Refresh();
            }
            GD.Print("LifeTank reload: every page refreshed after a rebuild.");
        }
        if (_page is not null)
            for (int i = 0; ; i++)
            {
                Control page;
                try { page = window.Page(i); } catch (ArgumentOutOfRangeException) { break; }
                if (page.Name.ToString().Equals(_page.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) { window.ShowPage(i); break; }
            }
    }
}
