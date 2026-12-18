using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// LifeTank's vitals settings (from its Macro tab): when and how to heal, restore stamina and
/// mana, help the fellowship, and keep worn items in mana.
/// </summary>
public partial class VitalsPage : LifeTankPage
{
    public override string Title => "Vitals";
    public override int Order => 35;

    private Label _vitals = null!;

    private static readonly string[] ManaActions = ["Stamina to mana", "Health to mana", "Drain health, then health to mana", "Drain stamina", "Drain mana"];

    protected override void Build(Control content)
    {
        BuffsUi.EnsureSpellTable(Driver);
        var heal = Engine.Module<HealingModule>().Settings;
        var restam = Engine.Module<RestamModule>().Settings;
        var fellow = Engine.Module<FellowHealModule>().Settings;
        var mana = Engine.Module<ManaModule>().Settings;
        var (left, right) = BuffsUi.Columns(content, 410);

        left.AddChild(_vitals = MenuKit.Text("", MenuKit.Value, bold: true));
        left.AddChild(MenuKit.Heading("Healing"));
        left.AddChild(BuffsUi.Slider("Heal at health", 5, 95, 1, heal.MinHealthThreshold, BuffsUi.Percent, v => heal.MinHealthThreshold = (int)v, Changed));
        left.AddChild(BuffsUi.Slider("Critical health", 5, 95, 1, heal.CriticalHealthThreshold, BuffsUi.Percent, v => heal.CriticalHealthThreshold = (int)v, Changed));
        left.AddChild(MenuKit.Check("Cast Heal Self", heal.UseHealSpell, on => { heal.UseHealSpell = on; Changed(); }));
        left.AddChild(MenuKit.Check("Use healing kits", heal.UseHealingKits, on => { heal.UseHealingKits = on; Changed(); }));
        left.AddChild(MenuKit.Check("Apply kits in peace stance", heal.UsePeaceHeal, on => { heal.UsePeaceHeal = on; Changed(); }));
        left.AddChild(MenuKit.Check("Drink emergency potions at critical health", heal.UseEmergItem, on => { heal.UseEmergItem = on; Changed(); }));
        left.AddChild(MenuKit.Check("Stop the macro when out of kits", heal.StopOnNoKits, on => { heal.StopOnNoKits = on; Changed(); }));
        left.AddChild(BuffsUi.Level("Heal spell level", heal.HealSpellsLevel, v => heal.HealSpellsLevel = v, Changed));
        left.AddChild(BuffsUi.Level("Emergency spell level", heal.EmergencySpellsLevel, v => heal.EmergencySpellsLevel = v, Changed));
        left.AddChild(BuffsUi.NameList("Healing kits, in order", heal.HealItems, v => heal.HealItems = v, Changed));
        left.AddChild(BuffsUi.NameList("Emergency items, in order", heal.EmergItems, v => heal.EmergItems = v, Changed));

        left.AddChild(MenuKit.Heading("Fellowship"));
        left.AddChild(MenuKit.Check("Heal fellows", fellow.HealFellow, on => { fellow.HealFellow = on; Changed(); }));
        left.AddChild(MenuKit.Check("Revitalize fellows", fellow.StamFellow, on => { fellow.StamFellow = on; Changed(); }));
        left.AddChild(BuffsUi.Slider("Heal fellows at health", 5, 95, 1, fellow.FellowHealthThreshold, BuffsUi.Percent, v => fellow.FellowHealthThreshold = (int)v, Changed));
        left.AddChild(BuffsUi.Slider("Revitalize fellows at stamina", 5, 95, 1, fellow.FellowStamThreshold, BuffsUi.Percent, v => fellow.FellowStamThreshold = (int)v, Changed));
        left.AddChild(BuffsUi.Slider("Range", 5, 60, 1, fellow.AssistRange, BuffsUi.Metres, v => fellow.AssistRange = v, Changed));
        left.AddChild(BuffsUi.Level("Spell level", fellow.SpellsLevel, v => fellow.SpellsLevel = v, Changed));

        right.AddChild(MenuKit.Heading("Stamina and mana"));
        right.AddChild(BuffsUi.Slider("Restore stamina at", 5, 95, 1, restam.MinStamThreshold, BuffsUi.Percent, v => restam.MinStamThreshold = (int)v, Changed));
        right.AddChild(BuffsUi.Slider("Restore mana at", 5, 95, 1, restam.MinManaThreshold, BuffsUi.Percent, v => restam.MinManaThreshold = (int)v, Changed));
        right.AddChild(MenuKit.Check("Cast stamina spells", restam.UseStamSpell, on => { restam.UseStamSpell = on; Changed(); }));
        right.AddChild(MenuKit.Check("Drink stamina potions", restam.UseStamPotion, on => { restam.UseStamPotion = on; Changed(); }));
        right.AddChild(MenuKit.Check("Restore mana by spell", restam.RegenMana, on => { restam.RegenMana = on; Changed(); }));
        right.AddChild(BuffsUi.Level("Spell level", restam.MacroSpellsLevel, v => restam.MacroSpellsLevel = v, Changed));
        right.AddChild(BuffsUi.Choice("Mana from", ManaActions, (int)restam.ManaRegenAction, i => restam.ManaRegenAction = (RegenAction)i, Changed, 230));
        right.AddChild(BuffsUi.Choice("Stamina from", ["Revitalize", "Drain stamina"], restam.StamRegenAction == RegenAction.DrainStamina ? 1 : 0,
            i => restam.StamRegenAction = i == 1 ? RegenAction.DrainStamina : RegenAction.Revitalize, Changed, 230));
        right.AddChild(BuffsUi.Slider("Drain range", 5, 40, 1, restam.DrainRange, BuffsUi.Metres, v => restam.DrainRange = v, Changed));
        right.AddChild(BuffsUi.NameList("Stamina potions, in order", restam.StamItems, v => restam.StamItems = v, Changed));

        right.AddChild(MenuKit.Heading("Item mana"));
        var refill = MenuKit.Check("Refill worn items' mana", mana.UseManaCharge, on => { mana.UseManaCharge = on; Changed(); });
        refill.TooltipText = "From mana charges and stones in your packs (side packs too)";
        right.AddChild(refill);
        var below = BuffsUi.Slider("Refill below", 0, 90, 5, mana.RefillBelowPercent, BuffsUi.Percent, v => mana.RefillBelowPercent = (int)v, Changed);
        below.TooltipText = "Refill as soon as anything you wear drops below this much of its mana (checked every minute). 0: only when the game warns";
        right.AddChild(below);
        right.AddChild(MenuKit.Check("Use charged mana stones", mana.UseManaStone, on => { mana.UseManaStone = on; Changed(); }));
        right.AddChild(MenuKit.Check("Use massive mana charges", mana.UseMassiveCharges, on => { mana.UseMassiveCharges = on; Changed(); }));
        right.AddChild(MenuKit.Check("Fill empty stones (destroys the item drained)", mana.RechargeManaStones, on => { mana.RechargeManaStones = on; Changed(); }));
        right.AddChild(BuffsUi.NameList("Items to drain", mana.ManaDrainItems, v => mana.ManaDrainItems = v, Changed, "item names, comma separated"));
        Refresh();
    }

    public override void Refresh()
    {
        var host = Engine.Host;
        _vitals.Text = VitalsInfo.Known(host)
            ? $"Health {VitalsInfo.HealthPercent(host):0}%   Stamina {VitalsInfo.StaminaPercent(host):0}%   Mana {VitalsInfo.ManaPercent(host):0}%"
            : "Not in the world";
    }
}
