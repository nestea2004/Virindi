namespace AcClient.Core.Automation.Loot;

/// <summary>The Loot page's settings (LifeTank's Loot tab: chkEnableLooting, txtPickupRange, the filters...).</summary>
public sealed class LootSettings
{
    public bool LootAllCorpses { get; set; }
    public double MinCorpseRange { get; set; }
    public int CorpseCacheTimeoutMinutes { get; set; } = 5;
    public double CorpseItemAppearanceTimeoutSeconds { get; set; }
    public double CorpseItemIDTimeoutSeconds { get; set; } = 4;
    public int BlacklistCorpseOpenAttemptCount { get; set; } = 4;
    public int BlacklistCorpseOpenTimeoutSeconds { get; set; } = 15;
    public int CorpseOpenTimeoutSeconds { get; set; } = 3;
    public int CorpseLootItemMaxAttempts { get; set; } = 4;
    public bool EnableLooting { get; set; }
    /// <summary>Loot before fighting the next monster (LifeTank's chkBoostLootPriority). Off: loot only while combat has nothing to do.</summary>
    public bool BoostLootPriority { get; set; }
    /// <summary>Also pick up wanted items lying on the ground.</summary>
    public bool LootGround { get; set; }
    /// <summary>Also open corpses of monsters a fellow killed (the server decides whether loot is shared).</summary>
    public bool LootFellowshipKills { get; set; }
    /// <summary>Only open corpses named in <see cref="Corpses"/>.</summary>
    public bool FilterCorpses { get; set; }
    /// <summary>Open a corpse with a rare in it even when looting is off (LifeTank always did).</summary>
    public bool LootRares { get; set; } = true;
    /// <summary>Require an appraisal confirming a rare before opening a corpse.</summary>
    public bool LootOnlyRareCorpses { get; set; }
    /// <summary>How far (metres) to look for corpses and items.</summary>
    public double PickupRange { get; set; } = 25;
    /// <summary>Stop picking up while fewer item slots than this are free in the packs.</summary>
    public int MinFreeSlots { get; set; } = 1;
    /// <summary>Close the corpse after looting it.</summary>
    public bool CloseCorpses { get; set; } = true;

    // ---- what to keep
    /// <summary>Keep items with major / minor spells by the rules below (LifeTank's chkLootAny).</summary>
    public bool LootAny { get; set; }
    public bool PickupMajors { get; set; } = true;
    /// <summary>Majors: ignore Bane spells (a major Bane alone doesn't count).</summary>
    public bool MajorIgnoreBane { get; set; }
    public bool PickupMinors { get; set; }
    public bool MinorWard { get; set; }
    public bool MinorAttribute { get; set; }
    public bool MinorMastery { get; set; }
    /// <summary>Keep anything worth at least <see cref="PickupMinValue"/>.</summary>
    public bool PickupValuable { get; set; }
    public int PickupMinValue { get; set; } = 5000;
    /// <summary>With <see cref="PickupValuable"/>: only when value / burden is at least <see cref="MinBurdenRatio"/>.</summary>
    public bool BurdenRatio { get; set; }
    public int MinBurdenRatio { get; set; } = 20;
    public bool LootArmors { get; set; }
    public bool LootWeapons { get; set; }
    public bool LootWands { get; set; }
    public bool LootSalvages { get; set; }
    /// <summary>Keep scrolls of spells not yet learned.</summary>
    public bool UnknownScrolls { get; set; }

    // ---- VirindiTank loot profile
    /// <summary>Where VTank keeps its profiles (the default VirindiTank folder of a Decal install).</summary>
    public const string DefaultVTankFolder = @"C:\Turbine\Plugins-Dev\VirindiTank";
    /// <summary>Let a VTClassic loot profile (.utl) decide what to keep, salvage and sell, instead of the filters above.</summary>
    public bool UseVTankProfile { get; set; }
    /// <summary>The profile's full path.</summary>
    public string VTankProfilePath { get; set; } = "";
    /// <summary>The folder the Loot page lists profiles from.</summary>
    public string VTankProfileFolder { get; set; } = DefaultVTankFolder;

    public List<LootFilter> Filters { get; set; } = new();
    public List<LootNameEntry> Pickup { get; set; } = new();
    public List<LootNameEntry> Ignore { get; set; } = new();
    public List<LootNameEntry> Corpses { get; set; } = new();

    /// <summary>LifeTank's MustIdItems: whether items have to be appraised before deciding.</summary>
    public bool MustAppraise => LootAny || LootArmors || LootWeapons || LootWands || LootSalvages || UnknownScrolls;

    public IEnumerable<LootFilter> FiltersOf(LootFilterKind kind) => Filters.Where(f => f.Kind == kind);
}
