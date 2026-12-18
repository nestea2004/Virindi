using AcClient.Core.Session;
using Godot;

namespace Virindi.Ui.MagTools;

/// <summary>
/// Development aid (<c>--magtools-preview [page title]</c>): the Mag-Tools window on an offline
/// client, opened at the named page (e.g. "--magtools-preview Combat"). Pages can check for
/// the flag to show sample data.
/// </summary>
public partial class MagToolsPreview : Control
{
    private readonly Main _main;
    private readonly string? _page;

    public MagToolsPreview(Main main, string? page)
    {
        _main = main;
        _page = page;
    }

    public static bool Active => OS.GetCmdlineUserArgs().Contains("--magtools-preview");

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var ground = new ColorRect { Color = new Color(0.16f, 0.2f, 0.15f) };
        ground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(ground);

        var driver = new Automation.BotDriver(new GameClient(), _main, null, _ => { });
        AddChild(driver);
        var window = new MagToolsWindow(driver) { Visible = true, Position = new Vector2(40, 40) };
        AddChild(window);
        if (_page is null) return;
        for (int i = 0; ; i++)
        {
            Control page;
            try { page = window.Page(i); } catch (ArgumentOutOfRangeException) { break; }
            if (page.Name.ToString().Equals(_page.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) { window.ShowPage(i); break; }
        }
    }
}
