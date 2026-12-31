using AcClient.Core.World.Combat;

namespace AcClient.Core.Automation.Combat;

/// <summary>Damage elements as LifeTank listed them (eDamageType), plus nether for void magic.</summary>
public enum DamageElement { Slashing, Piercing, Bludgeoning, Fire, Cold, Acid, Lightning, Nether }

/// <summary>Which school the caster attacks with.</summary>
public enum AttackSchool { War, Void }

public static class DamageElements
{
    /// <summary>The seven physical/elemental types a monster can be vulnerable to (the monster list cycles these).</summary>
    public static readonly DamageElement[] Physical =
        [DamageElement.Slashing, DamageElement.Piercing, DamageElement.Bludgeoning, DamageElement.Fire, DamageElement.Cold, DamageElement.Acid, DamageElement.Lightning];

    public static DamageElement? FromDamageType(DamageType type) => type switch
    {
        _ when (type & DamageType.Slash) != 0 => DamageElement.Slashing,
        _ when (type & DamageType.Pierce) != 0 => DamageElement.Piercing,
        _ when (type & DamageType.Bludgeon) != 0 => DamageElement.Bludgeoning,
        _ when (type & DamageType.Fire) != 0 => DamageElement.Fire,
        _ when (type & DamageType.Cold) != 0 => DamageElement.Cold,
        _ when (type & DamageType.Acid) != 0 => DamageElement.Acid,
        _ when (type & DamageType.Electric) != 0 => DamageElement.Lightning,
        _ when (type & DamageType.Nether) != 0 => DamageElement.Nether,
        _ => null,
    };

    /// <summary>The life magic vulnerability family for an element ("Fire Vulnerability Other").</summary>
    public static string VulnFamily(DamageElement e) => e switch
    {
        DamageElement.Slashing => "Blade Vulnerability Other",
        DamageElement.Piercing => "Piercing Vulnerability Other",
        DamageElement.Bludgeoning => "Bludgeoning Vulnerability Other",
        DamageElement.Fire => "Fire Vulnerability Other",
        DamageElement.Cold => "Cold Vulnerability Other",
        DamageElement.Acid => "Acid Vulnerability Other",
        DamageElement.Lightning => "Lightning Vulnerability Other",
        _ => "Nether Vulnerability Other",
    };
}

/// <summary>One line of the monster list (LifeTank's clsMonsterEntry / dbMonsters).</summary>
public sealed class MonsterEntry
{
    public string Name { get; set; } = "";
    /// <summary>Match a family of names. Exact matches take precedence, then longest prefix, then &lt;DEFAULT&gt;.</summary>
    public bool Prefix { get; set; }
    /// <summary>Exclude even when AttackAny, danger or retaliation would otherwise override the list.</summary>
    public bool NeverAttack { get; set; }
    /// <summary>Cap attack and debuff distance, in metres. Zero inherits the global ranges.</summary>
    public double Range { get; set; }
    public uint PrimaryGuid { get; set; }
    public uint SecondaryGuid { get; set; }
    public bool UseDefaultDamage { get; set; }
    /// <summary>Null inherits the caster's spell shape setting.</summary>
    public bool? Ring { get; set; }
    public bool? Streak { get; set; }
    /// <summary>The element the monster is weakest to: picks the war spell, vuln and weapon.</summary>
    public DamageElement Element { get; set; } = DamageElement.Slashing;
    public bool Vuln { get; set; } = true;
    public bool Yield { get; set; } = true;
    public bool Imperil { get; set; } = true;
    /// <summary>Higher numbers win. Monsters without a matching rule have priority 0.</summary>
    public int Priority { get; set; } = 1;
    /// <summary>The priority was chosen by the player: never set by LifeTank.</summary>
    public bool PriorityByHand { get; set; }
    /// <summary>Its level, once LifeTank has assessed one.</summary>
    public int? Level { get; set; }
    /// <summary>Attack it at all.</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>Combat settings (LifeTank's Macro tab combat controls and the Monsters tab), saved per character.</summary>
public sealed class CombatSettings
{
    public bool Enabled { get; set; } = true;

    // VTank distance settings are stored as metres, like the native LifeTank controls.
    public double AttackMinimumDistance { get; set; }
    public double ApproachDistance { get; set; }
    public int TargetSelectMethod { get; set; } = 1; // distance, angle, both
    public double TargetSelectAngleRange { get; set; } = 5;
    public bool PreferArcs { get; set; }
    public bool DebuffByPriority { get; set; }
    public double DebuffPrecastSeconds { get; set; }
    public bool UseRecklessness { get; set; }
    public int DropToPeaceModeRetryCount { get; set; }
    public bool AutoAttackPower { get; set; }
    public int DebuffSelectionMethod { get; set; } = 1;
    public bool SwitchWandToDebuff { get; set; } = true;
    /// <summary>Throw carried phials (VirindiTank's grenade list) as another way to debuff, in any combat type.</summary>
    public bool UseGrenades { get; set; }
    /// <summary>How far phials are thrown, in metres.</summary>
    public double GrenadeRange { get; set; } = 20;
    /// <summary>Count a debuff the held weapon itself puts on the target when it hits ("Cast on strike") as cast.</summary>
    public bool TrackWeaponDebuffs { get; set; }
    /// <summary>Cast a debuff that is not a projectile at a target a wall hides, rather than leave it.</summary>
    public bool AllowDebuffFallback { get; set; }
    /// <summary>Only shoot or cast at what no wall hides (VTank's "Don't Shoot at Walls").</summary>
    public bool UseProjectileAwareness { get; set; } = true;
    /// <summary>Stay this many metres inside the calculated range of the spells; null: don't calculate it.</summary>
    public double? SpellRangeFudge { get; set; }
    /// <summary>Special ammunition to prefer when carried: 0 none, 1 Raider, 2 bought with a special currency, 3 both.</summary>
    public int UseSpecialAmmo { get; set; }
    public bool DoJiggle { get; set; }
    public int? HuntDifficultyMargin { get; set; }
    public int BlacklistMonsterAttemptCount { get; set; } = 4;
    public int BlacklistMonsterTimeoutSeconds { get; set; } = 30;
    public bool DeleteGhostMonsters { get; set; }
    public bool DeleteGhostMonstersByHPTracker { get; set; }
    public int GhostDeleteHPTrackerSeconds { get; set; } = 600;
    public int GhostMonsterSpellAttemptCount { get; set; } = 20;

    // ---- targeting (chkAttackAny, chkAttackGroundOnly, chkSwitchIfBetterTarget, chkAttackVulnedOnly, chkDangerZone)
    /// <summary>Attack monsters that are not on the monster list (or disabled there).</summary>
    public bool AttackAny { get; set; }
    /// <summary>Skip targets more than a metre above or below.</summary>
    public bool AttackGroundOnly { get; set; }
    public bool SwitchIfBetterTarget { get; set; } = true;
    /// <summary>Prefer monsters that are already vulned (imperiled, for melee).</summary>
    public bool AttackVulnedFirst { get; set; } = true;
    /// <summary>When something hits you, switch to targets within <see cref="DangerZoneRadius"/>.</summary>
    public bool DangerZone { get; set; } = true;
    public double DangerZoneRadius { get; set; } = 5;
    /// <summary>When something hits you and no target is found, go after it anyway (FindLostCritter).</summary>
    public bool FindLostCritters { get; set; } = true;

    // ---- ranges, metres (txtMeleeRadius, txtArcherRadius, txtMageRadius, txtVulnRange)
    public double MeleeRadius { get; set; } = 30;
    public double ArcherRadius { get; set; } = 30;
    public double MageRadius { get; set; } = 30;
    public double VulnRange { get; set; } = 30;

    // ---- melee / missile (chAttackHeight)
    public AttackHeight AttackHeight { get; set; } = AttackHeight.Medium;
    /// <summary>Power (melee) 0..1.</summary>
    public float AttackPower { get; set; } = 1f;
    /// <summary>Accuracy (missile) 0..1.</summary>
    public float MissileAccuracy { get; set; } = 1f;

    // ---- caster (chkVuln, chkImperil, chkYield, chkDebuffFirst, chkNoWar, chkUseArcs, chkUseRings, ...)
    public AttackSchool School { get; set; } = AttackSchool.War;
    public bool Vuln { get; set; }
    public bool Imperil { get; set; }
    public bool Yield { get; set; }
    /// <summary>Debuff every monster in range before shooting any.</summary>
    public bool DebuffFirst { get; set; }
    /// <summary>Only debuff; never cast war/void.</summary>
    public bool NoWar { get; set; }
    public bool UseArcs { get; set; }
    /// <summary>Use an arc when the target is at least this far.</summary>
    public double ArcRange { get; set; } = 5;
    public bool UseRings { get; set; }
    /// <summary>Use a ring when more than <see cref="RingNum"/> monsters are within this range.</summary>
    public double RingRange { get; set; } = 5;
    public int RingNum { get; set; } = 4;
    public bool UseStreaks { get; set; }
    /// <summary>Always use <see cref="DefaultDamage"/>, whatever the monster is weak to.</summary>
    public bool ForceDefaultDmg { get; set; }
    public DamageElement DefaultDamage { get; set; } = DamageElement.Piercing;
    /// <summary>Highest war/void spell level to cast (chWarLevel).</summary>
    public int WarLevel { get; set; } = 8;
    /// <summary>Highest debuff level to cast (chVulnLevel).</summary>
    public int VulnLevel { get; set; } = 8;
    /// <summary>
    /// Further debuffs or damage-over-time spells cast once on each target before attacking, by
    /// family name ("Corrosion", "Destructive Curse", "Clumsiness Other").
    /// </summary>
    public List<string> ExtraDebuffs { get; set; } = new();
    /// <summary>Seconds before a debuff on a monster is considered worn off and cast again.</summary>
    public double DebuffSeconds { get; set; } = 120;

    // ---- blacklisting (chkEnableBlacklist, chkEnableArcherBlacklist)
    public bool EnableBlacklist { get; set; } = true;
    public bool EnableArcherBlacklist { get; set; }

    // ---- equipment (ID_WEAPON, ID_SHIELD, ID_BOW, ID_WAND, ID_ARROWS, chkAutoSwitch, WeapX)
    public uint WeaponGuid { get; set; }
    public uint ShieldGuid { get; set; }
    public uint BowGuid { get; set; }
    public uint WandGuid { get; set; }
    /// <summary>The wand a fighter or archer takes up to buff (and for other spells); 0: the Wand above, else the first one carried.</summary>
    public uint BuffWandGuid { get; set; }
    /// <summary>Name of the arrows (bolts, darts) to reload with.</summary>
    public string Arrows { get; set; } = "";
    /// <summary>Equip the weapon/wand (and arrows) set for the target's element.</summary>
    public bool AutoSwitch { get; set; }
    public Dictionary<DamageElement, uint> ElementWeapons { get; set; } = new();
    public Dictionary<DamageElement, string> ElementArrows { get; set; } = new();
    /// <summary>Stop the macro when out of arrows with none left to reload (chkLogoutOnArrows; the macro stops instead of logging out).</summary>
    public bool StopOnNoArrows { get; set; }

    // ---- damage tracking (chkEnableDOT)
    public bool TrackDamage { get; set; }

    // ---- monster list (Monsters tab)
    public bool AutoAddMonster { get; set; } = true;
    /// <summary>Learn the monsters' levels and give much tougher ones a higher priority, unless one was set by hand.</summary>
    public bool PriorityByLevel { get; set; } = true;
    public List<MonsterEntry> Monsters { get; set; } = new();
}
