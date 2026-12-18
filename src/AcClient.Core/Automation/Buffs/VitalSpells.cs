namespace AcClient.Core.Automation.Buffs;

/// <summary>The families of the spells the vitals modules cast (LifeTank's MacroSpells.csv).</summary>
public static class VitalSpells
{
    public const string HealSelf = "Heal Self";
    public const string HealOther = "Heal Other";
    public const string RevitalizeSelf = "Revitalize Self";
    public const string RevitalizeOther = "Revitalize Other";
    public const string StaminaToMana = "Stamina to Mana Self";
    public const string HealthToMana = "Health to Mana Self";
    public const string StaminaToHealth = "Stamina to Health Self";
    public const string DrainHealth = "Drain Health Other";
    public const string DrainStamina = "Drain Stamina Other";
    public const string DrainMana = "Drain Mana Other";

    /// <summary>LifeTank's fixed floors: under this much mana a heal first turns stamina into mana.</summary>
    public const int LowManaPoints = 30;
    /// <summary>Under this much stamina an emergency stamina-to-health is not worth it; drink instead.</summary>
    public const int LowStaminaPoints = 60;
    /// <summary>Mana under which regeneration uses the quick (emergency level) spells.</summary>
    public const int EmergencyManaPoints = 40;
    /// <summary>Stamina needed for an emergency stamina-to-mana; under it, revitalize first.</summary>
    public const int EmergencyStaminaPoints = 40;
    /// <summary>Restam stops once stamina is above this share (RESTAM_MAX_STAM_PERCENT).</summary>
    public const int RestamFullPercent = 90;
}
