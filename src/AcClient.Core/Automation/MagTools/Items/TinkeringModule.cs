using System.Globalization;
using System.Text.RegularExpressions;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;

namespace AcClient.Core.Automation.MagTools.Items;

public sealed class TinkeringSettings
{
    /// <summary>Answer Yes to the tinkering question when the chance is at least <see cref="MinimumPercent"/>.</summary>
    public bool AutoClickYes { get; set; }
    public double MinimumPercent { get; set; } = 100;
    /// <summary>The salvage material appraised by <see cref="TinkeringModule.Start"/>.</summary>
    public string Material { get; set; } = "Iron";
}

/// <summary>
/// Mag-Tools' tinkering tools (after Mag-Tools by Mag-nus). Mag-Tools works no formula out: the
/// server says the chance when you apply salvage ("You determine that you have a 67 percent
/// chance to succeed."), and Mag-Tools answers Yes for you at or above your minimum. It also
/// keeps a list of items to tinker, showing each one's workmanship and tinks so far, and can
/// appraise every bag of one material so their workmanship is known before you choose.
/// </summary>
public sealed partial class TinkeringModule : MagToolsFeature<TinkeringSettings>
{
    public override string Name => "MagTools.Tinkering";

    /// <summary>The materials Mag-Tools offered for appraising.</summary>
    public static readonly string[] Materials = ["Brass", "Granite", "Green Garnet", "Iron", "Mahogany", "Steel", "Velvet"];

    [GeneratedRegex(@"^You determine that you have a (?<percent>[\d.]+) percent chance to succeed\.?$")]
    private static partial Regex ChanceLine();

    public static readonly TimeSpan AppraiseSpacing = TimeSpan.FromSeconds(0.5);

    private readonly List<uint> _items = new();
    private DateTime _nextAppraise;

    /// <summary>The items on the tinkering list.</summary>
    public IReadOnlyList<uint> Items => _items;
    public bool Appraising { get; private set; }
    /// <summary>The last chance the server gave, and whether we answered for the player.</summary>
    public string LastChance { get; private set; } = "";

    public override void Attach(BotContext ctx) => ctx.Host.ItemsConfirmation += c => OnQuestion(ctx, c);

    /// <summary>The chance in a tinkering question, or null when it is some other question.</summary>
    public static double? Chance(ConfirmationRequest c)
    {
        var m = ChanceLine().Match(c.Text.Trim());
        return m.Success && double.TryParse(m.Groups["percent"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double p) ? p : null;
    }

    private void OnQuestion(BotContext ctx, ConfirmationRequest c)
    {
        if (Chance(c) is not { } percent) return;
        bool yes = Settings.AutoClickYes && percent >= Settings.MinimumPercent;
        LastChance = $"{percent:0.##}%" + (yes ? ": answered Yes" : "");
        if (!yes) return;
        ctx.Host.ItemsConfirm(c, true);
        ctx.Log(this, $"Tinkering chance {percent:0.##}%: Yes", BotLogLevel.Action);
    }

    /// <summary>Things one tinkers: weapons, armour, clothing, jewellery, casters.</summary>
    public static bool Tinkerable(WorldObject o) =>
        (o.Type & (ItemType.MeleeWeapon | ItemType.Armor | ItemType.Clothing | ItemType.Jewelry | ItemType.MissileWeapon | ItemType.Caster)) != 0;

    public void Add(BotContext ctx, uint item)
    {
        if (_items.Contains(item)) return;
        _items.Add(item);
        ctx.Host.Appraise(item);
    }

    public void Remove(uint item) => _items.Remove(item);

    /// <summary>Workmanship and tinks of a listed item (from its appraisal; workmanship from its details when not appraised).</summary>
    public static (double? Workmanship, int? Tinks) Info(IBotHost host, WorldObject o)
    {
        var a = host.LootAppraisal(o.Guid);
        double? work = a?.Int(Prop.Int.ItemWorkmanship) is int w ? w : o.Details.Workmanship;
        return (work, a?.Int(Prop.Int.NumTimesTinkered) ?? (a is null ? null : 0));
    }

    /// <summary>Salvage of a material is "Salvaged Iron" (bags carry the material in the name).</summary>
    public static bool IsSalvageOf(WorldObject o, string material) =>
        (o.Type & ItemType.TinkeringMaterial) != 0 && o.Name.Contains(material, StringComparison.OrdinalIgnoreCase);

    public void Start(BotContext ctx) { Appraising = true; _nextAppraise = ctx.Now; }
    public void Stop() => Appraising = false;

    public override void Background(BotContext ctx)
    {
        if (!Appraising || ctx.Now < _nextAppraise) return;
        var bag = ctx.Host.LootCarried().FirstOrDefault(o => IsSalvageOf(o, Settings.Material) && ctx.Host.LootAppraisal(o.Guid) is null);
        if (bag is null) { Appraising = false; return; }
        ctx.Host.Appraise(bag.Guid);
        _nextAppraise = ctx.Now + AppraiseSpacing;
    }
}
