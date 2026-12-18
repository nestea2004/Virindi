using AcClient.Core.World.Interaction;
using AcClient.Core.World.Map;

namespace AcClient.Core.World.Appraisal;

/// <summary>How a hover line is drawn: the name in its reaction or quality colour, then plain, good, bad, dim or hint text.</summary>
public enum HoverTone { Name, Plain, Good, Bad, Dim, Hint }

public sealed record HoverLine(string Text, HoverTone Tone);

/// <summary>
/// The few lines of a WoW-style mouse-over tooltip for something in the world: name, level and
/// kind, allegiance or fellowship for players, health when known, stack/value/burden for items,
/// and what clicking does. Uses only what the client already has (the CreateObject and any cached
/// appraisal); it never asks the server. Engine-free.
/// </summary>
public static class HoverInfo
{
    public static IReadOnlyList<HoverLine> Build(WorldObject o, ItemAppraisal? a, float? health, bool fellow, bool self, MotionState? motion = null)
    {
        var lines = new List<HoverLine> { new(o.Name == "" ? "Something" : o.Name, HoverTone.Name) };
        var kind = Interactions.Classify(o);
        switch (RadarBlips.Classify(o))
        {
            case BlipKind.Player or BlipKind.PlayerKiller or BlipKind.PlayerKillerLite or BlipKind.Admin:
                Player(lines, o, a, fellow, self);
                break;
            case BlipKind.Creature:
                lines.Add(new(a is null ? "Level ??" : CreatureSheet.Subtitle(a, player: false) is { Length: > 0 } s ? s : "Level ??", HoverTone.Plain));
                break;
            case BlipKind.Npc:
                lines.Add(new(a is not null && CreatureSheet.Level(a) is int npcLevel and > 0 ? $"Level {npcLevel} NPC" : "NPC", HoverTone.Plain));
                break;
            case BlipKind.Vendor:
                lines.Add(new("Vendor", HoverTone.Plain));
                break;
            case BlipKind.Portal:
                lines.Add(new("Portal", HoverTone.Plain));
                break;
            case BlipKind.LifeStone:
                lines.Add(new("Lifestone", HoverTone.Plain));
                break;
            case BlipKind.Corpse:
                lines.Add(new("Corpse", HoverTone.Plain));
                break;
            default:
                Item(lines, o, kind);
                break;
        }

        if (o.IsCreature && health is float h && h >= 0)
            lines.Add(new($"Health {Math.Round(Math.Clamp(h, 0f, 1f) * 100)}%", h < 0.25f ? HoverTone.Bad : HoverTone.Plain));

        if (!self)
        {
            // Monsters are fought, not used: no "R: Talk" on a drudge.
            string hint = RadarBlips.Classify(o) == BlipKind.Creature ? "" : Interactions.UseHint(o, motion);
            if (o.IsCreature || o.IsPlayer) hint = hint == "" ? "Right-click to inspect" : $"{hint}  -  Right-click to inspect";
            if (hint != "") lines.Add(new(hint, HoverTone.Hint));
        }
        return lines;
    }

    private static void Player(List<HoverLine> lines, WorldObject o, ItemAppraisal? a, bool fellow, bool self)
    {
        if (a is not null && CreatureSheet.Subtitle(a, player: true) is { Length: > 0 } subtitle) lines.Add(new(subtitle, HoverTone.Plain));
        else lines.Add(new(self ? "You" : "Player", HoverTone.Plain));
        var blip = RadarBlips.Classify(o);
        if (blip == BlipKind.PlayerKiller) lines.Add(new("Player Killer", HoverTone.Bad));
        else if (blip == BlipKind.PlayerKillerLite) lines.Add(new("PK Lite", HoverTone.Bad));
        if (a is null) return;
        if (a.String(CreatureSheet.Ids.AllegianceName) is { Length: > 0 } allegiance && allegiance != o.Name)
            lines.Add(new($"<{allegiance}>", HoverTone.Plain));
        if (a.String(CreatureSheet.Ids.Fellowship) is { Length: > 0 } fellowship)
            lines.Add(new($"Fellowship: {fellowship}", fellow ? HoverTone.Good : HoverTone.Dim));
    }

    private static void Item(List<HoverLine> lines, WorldObject o, InteractionKind kind)
    {
        var d = o.Details;
        string what = kind switch
        {
            InteractionKind.Door => "Door",
            InteractionKind.Container => "Container",
            InteractionKind.Switch => "Switch",
            _ => TypeName(o.Type),
        };
        if (d.StackSize is int stack and > 1) what = $"{what}  x{stack:N0}";
        if (what != "") lines.Add(new(what, HoverTone.Plain));
        var money = new List<string>();
        if (d.Value is int value and > 0) money.Add($"Value {value:N0}");
        if (d.Burden is int burden and > 0) money.Add($"Burden {burden:N0}");
        if (money.Count > 0) lines.Add(new(string.Join("   ", money), HoverTone.Dim));
    }

    /// <summary>A short word for the object's main type bit ("Weapon", "Armor", "Food"...); empty when unknown.</summary>
    public static string TypeName(ItemType t)
    {
        if ((t & (ItemType.MeleeWeapon | ItemType.MissileWeapon)) != 0) return "Weapon";
        if ((t & ItemType.Caster) != 0) return "Caster";
        if ((t & ItemType.Armor) != 0) return "Armor";
        if ((t & ItemType.Clothing) != 0) return "Clothing";
        if ((t & ItemType.Jewelry) != 0) return "Jewelry";
        if ((t & ItemType.Food) != 0) return "Food";
        if ((t & ItemType.Money) != 0) return "Money";
        if ((t & ItemType.Gem) != 0) return "Gem";
        if ((t & ItemType.SpellComponents) != 0) return "Spell component";
        if ((t & ItemType.Writable) != 0) return "Book";
        if ((t & ItemType.Key) != 0) return "Key";
        if ((t & ItemType.ManaStone) != 0) return "Mana stone";
        if ((t & ItemType.Container) != 0) return "Container";
        if ((t & ItemType.PromissoryNote) != 0) return "Trade note";
        if ((t & (ItemType.TinkeringTool | ItemType.TinkeringMaterial)) != 0) return "Tinkering";
        if ((t & (ItemType.CraftAlchemyBase | ItemType.CraftAlchemyIntermediate | ItemType.CraftCookingBase | ItemType.CraftFletchingBase | ItemType.CraftFletchingIntermediate)) != 0) return "Trade skill";
        if ((t & ItemType.Gameboard) != 0) return "Game board";
        return "";
    }
}
