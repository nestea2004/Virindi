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
        left.AddChild(BuffsUi.Slider("Heal at health", 0, 100, 1, heal.MinHealthThreshold, BuffsUi.Percent, v => heal.MinHealthThreshold = (int)v, Changed));
        left.AddChild(BuffsUi.Slider("Critical health", 0, 100, 1, heal.CriticalHealthThreshold, BuffsUi.Percent, v => heal.CriticalHealthThreshold = (int)v, Changed));
        left.AddChild(MenuKit.Check("Cast Heal Self", heal.UseHealSpell, on => { heal.UseHealSpell = on; Changed(); }));
        left.AddChild(MenuKit.Check("Use healing kits", heal.UseHealingKits, on => { heal.UseHealingKits = on; Changed(); }));
        left.AddChild(MenuKit.Check("Apply kits in peace stance", heal.UsePeaceHeal, on => { heal.UsePeaceHeal = on; Changed(); }));
        left.AddChild(MenuKit.Check("Drink emergency potions at critical health", heal.UseEmergItem, on => { heal.UseEmergItem = on; Changed(); }));
        left.AddChild(MenuKit.Check("Stop the macro when out of kits", heal.StopOnNoKits, on => { heal.StopOnNoKits = on; Changed(); }));
        left.AddChild(BuffsUi.Level("Heal spell level", heal.HealSpellsLevel, v => heal.HealSpellsLevel = v, Changed));
        left.AddChild(BuffsUi.Level("Emergency spell level", heal.EmergencySpellsLevel, v => heal.EmergencySpellsLevel = v, Changed));
        left.AddChild(BuffsUi.NameList("Healing kits, in order", heal.HealItems, v => heal.HealItems = v, Changed));
        left.AddChild(BuffsUi.NameList("Emergency items, in order", heal.EmergItems, v => heal.EmergItems = v, Changed));

        left.AddChild(MenuKit.Heading("VTank recharge"));
        BuildRechargeRules(left, heal);
        left.AddChild(MenuKit.Check("Allow kits in magic stance", heal.UseKitsInMagicMode,
            on => { heal.UseKitsInMagicMode = on; Changed(); }));
        left.AddChild(BuffsUi.Slider("Minimum kit chance", 0, 100, 1, heal.MinimumHealKitSuccessChance, BuffsUi.Percent,
            v => heal.MinimumHealKitSuccessChance = (int)v, Changed));
        left.AddChild(BuffsUi.Slider("Idle health", 0, 100, 1, heal.NoTargetHealthThreshold, BuffsUi.Percent,
            v => heal.NoTargetHealthThreshold = (int)v, Changed));
        left.AddChild(BuffsUi.Slider("Idle stamina", 0, 100, 1, restam.NoTargetStamThreshold, BuffsUi.Percent,
            v => restam.NoTargetStamThreshold = (int)v, Changed));
        left.AddChild(BuffsUi.Slider("Idle mana", 0, 100, 1, restam.NoTargetManaThreshold, BuffsUi.Percent,
            v => restam.NoTargetManaThreshold = (int)v, Changed));

        left.AddChild(MenuKit.Heading("Fellowship"));
        left.AddChild(MenuKit.Check("Heal fellows", fellow.HealFellow, on => { fellow.HealFellow = on; Changed(); }));
        left.AddChild(MenuKit.Check("Revitalize fellows", fellow.StamFellow, on => { fellow.StamFellow = on; Changed(); }));
        left.AddChild(BuffsUi.Slider("Heal fellows at health", 0, 100, 1, fellow.FellowHealthThreshold, BuffsUi.Percent, v => fellow.FellowHealthThreshold = (int)v, Changed));
        left.AddChild(BuffsUi.Slider("Revitalize fellows at stamina", 0, 100, 1, fellow.FellowStamThreshold, BuffsUi.Percent, v => fellow.FellowStamThreshold = (int)v, Changed));
        left.AddChild(MenuKit.Check("Infuse mana to fellows", fellow.ManaFellow, on => { fellow.ManaFellow = on; Changed(); }));
        left.AddChild(BuffsUi.Slider("Give mana at", 0, 100, 1, fellow.FellowManaThreshold, BuffsUi.Percent,
            v => fellow.FellowManaThreshold = (int)v, Changed));
        left.AddChild(BuffsUi.Slider("Range", 5, 60, 1, fellow.AssistRange, BuffsUi.Metres, v => fellow.AssistRange = v, Changed));
        left.AddChild(BuffsUi.Level("Spell level", fellow.SpellsLevel, v => fellow.SpellsLevel = v, Changed));

        right.AddChild(MenuKit.Heading("Stamina and mana"));
        right.AddChild(BuffsUi.Slider("Restore stamina at", 0, 100, 1, restam.MinStamThreshold, BuffsUi.Percent, v => restam.MinStamThreshold = (int)v, Changed));
        right.AddChild(BuffsUi.Slider("Restore mana at", 0, 100, 1, restam.MinManaThreshold, BuffsUi.Percent, v => restam.MinManaThreshold = (int)v, Changed));
        right.AddChild(MenuKit.Check("Cast stamina spells", restam.UseStamSpell, on => { restam.UseStamSpell = on; Changed(); }));
        right.AddChild(MenuKit.Check("Drink stamina potions", restam.UseStamPotion, on => { restam.UseStamPotion = on; Changed(); }));
        right.AddChild(MenuKit.Check("Restore mana by spell", restam.RegenMana, on => { restam.RegenMana = on; Changed(); }));
        right.AddChild(BuffsUi.Level("Spell level", restam.MacroSpellsLevel, v => restam.MacroSpellsLevel = v, Changed));
        right.AddChild(BuffsUi.Choice("Mana from", ManaActions, (int)restam.ManaRegenAction, i => restam.ManaRegenAction = (RegenAction)i, Changed, 230));
        right.AddChild(BuffsUi.Choice("Stamina from", ["Revitalize", "Drain stamina"], restam.StamRegenAction == RegenAction.DrainStamina ? 1 : 0,
            i => restam.StamRegenAction = i == 1 ? RegenAction.DrainStamina : RegenAction.Revitalize, Changed, 230));
        right.AddChild(BuffsUi.Slider("Drain range", 5, 40, 1, restam.DrainRange, BuffsUi.Metres, v => restam.DrainRange = v, Changed));
        right.AddChild(BuffsUi.NameList("Stamina potions, in order", restam.StamItems, v => restam.StamItems = v, Changed));

        right.AddChild(BuffsUi.NameList("Stamina kits", restam.StamKits, v => restam.StamKits = v, Changed));
        right.AddChild(BuffsUi.NameList("Mana kits", restam.ManaKits, v => restam.ManaKits = v, Changed));
        right.AddChild(BuffsUi.NameList("Mana consumables", restam.ManaItems, v => restam.ManaItems = v, Changed));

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

    private void BuildRechargeRules(Control column, HealingSettings heal)
    {
        var rules = heal.RechargeRules;
        var enabled = MenuKit.Check("Use ordered recharge rules", heal.UseRechargeRules,
            on => { heal.UseRechargeRules = on; Changed(); });
        column.AddChild(enabled);
        var pick = new OptionButton { FitToLongestItem = false, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddChild(pick);
        static OptionButton Choices(params string[] names)
        {
            var field = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            foreach (var n in names) field.AddItem(n);
            return field;
        }
        var stance = Choices("Magic", "Physical");
        var vital = Choices("Health", "Stamina", "Mana");
        var method = Choices("Kit", "Food", "Spell", "Stam to HP", "Mana to HP");
        var fields = SocialPageKit.Row();
        fields.AddChild(stance);
        fields.AddChild(vital);
        fields.AddChild(method);
        column.AddChild(fields);
        var min = new SpinBox { MinValue = 0, MaxValue = 100, Step = 1, Suffix = "%" };
        var max = new SpinBox { MinValue = 0, MaxValue = 100, Step = 1, Suffix = "%", Value = 100 };
        var limits = SocialPageKit.Row();
        limits.AddChild(MenuKit.Text("From", MenuKit.Muted));
        limits.AddChild(min);
        limits.AddChild(MenuKit.Text("to", MenuKit.Muted));
        limits.AddChild(max);
        column.AddChild(limits);
        var info = MenuKit.Text("", MenuKit.Muted);
        info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        void Select(int i)
        {
            if (i < 0 || i >= rules.Count) return;
            var r = rules[i];
            stance.Select((int)r.Stance - 1);
            vital.Select((int)r.Vital - 1);
            method.Select((int)r.Method);
            min.Value = r.MinPercent;
            max.Value = r.MaxPercent;
        }
        void Refill(int selected)
        {
            pick.Clear();
            for (int i = 0; i < rules.Count; i++)
            {
                var r = rules[i];
                pick.AddItem($"{i + 1}. {r.Stance} · {r.Vital} {r.MinPercent}–{r.MaxPercent}% · {method.GetItemText((int)r.Method)}");
            }
            enabled.Disabled = rules.Count == 0;
            if (rules.Count > 0)
            {
                pick.Select(Math.Clamp(selected, 0, rules.Count - 1));
                Select(pick.Selected);
            }
            else { heal.UseRechargeRules = false; enabled.SetPressedNoSignal(false); }
            info.Text = "LifeTank tries matching rules in order. Import a .usd or add a rule here.";
        }
        void SaveRule(bool add)
        {
            if (min.Value > max.Value) { info.Text = "Minimum must be at or below maximum."; return; }
            if (method.Selected >= 3 && vital.Selected != 0) { info.Text = "Transfers only restore health."; return; }
            int i = add ? rules.Count : pick.Selected;
            if (i < 0) return;
            var rule = new RechargeRule((RechargeVital)(vital.Selected + 1), (RechargeMethod)method.Selected,
                (int)min.Value, (int)max.Value, (RechargeStance)(stance.Selected + 1));
            if (add) rules.Add(rule); else rules[i] = rule;
            Refill(i);
            Changed();
        }
        void Move(int delta)
        {
            int i = pick.Selected, j = i + delta;
            if (i < 0 || j < 0 || j >= rules.Count) return;
            (rules[i], rules[j]) = (rules[j], rules[i]);
            Refill(j);
            Changed();
        }
        var buttons = SocialPageKit.Row();
        buttons.AddChild(MenuKit.Button("Add", () => SaveRule(true), 54));
        buttons.AddChild(MenuKit.Button("Update", () => SaveRule(false), 70));
        buttons.AddChild(MenuKit.Button("Up", () => Move(-1), 45, low: true));
        buttons.AddChild(MenuKit.Button("Down", () => Move(1), 60, low: true));
        buttons.AddChild(MenuKit.Button("Remove", () =>
        {
            if (pick.Selected < 0) return;
            int i = pick.Selected;
            rules.RemoveAt(i);
            Refill(i);
            Changed();
        }, 74, low: true));
        column.AddChild(buttons);
        column.AddChild(info);
        pick.ItemSelected += i => Select((int)i);
        Refill(0);
    }

    public override void Refresh()
    {
        var host = Engine.Host;
        _vitals.Text = VitalsInfo.Known(host)
            ? $"Health {VitalsInfo.HealthPercent(host):0}%   Stamina {VitalsInfo.StaminaPercent(host):0}%   Mana {VitalsInfo.ManaPercent(host):0}%"
            : "Not in the world";
    }
}
