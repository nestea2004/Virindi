using AcClient.Core.World;
using AcClient.Core.World.Map;
using Godot;

namespace Virindi.Ui.Hud;

/// <summary>How a unit relates to the player, which tints the target frame's name bar the WoW way.</summary>
public enum FrameReaction
{
    /// <summary>Doors, portals, items, corpses: no name bar colour.</summary>
    Object,
    /// <summary>A monster you can attack.</summary>
    Hostile,
    /// <summary>A creature you cannot attack: town criers, quest givers.</summary>
    Npc,
    /// <summary>An NPC that trades.</summary>
    Vendor,
    /// <summary>Another player (non-PK).</summary>
    Player,
    /// <summary>A player killer, or a PK-lite: someone who may fight you.</summary>
    PlayerKiller,
    /// <summary>A fellowship member (the caller knows; the object's flags do not say).</summary>
    Friendly,
}

/// <summary>Picks a <see cref="FrameReaction"/> from an object's flags (the same rules the radar uses) and its colour.</summary>
public static class FrameReactions
{
    public static readonly Color HostileColour = new(0.78f, 0.13f, 0.10f);
    public static readonly Color NpcColour = new(0.86f, 0.68f, 0.14f);
    public static readonly Color PlayerColour = new(0.18f, 0.42f, 0.88f);
    public static readonly Color PlayerKillerColour = new(0.88f, 0.22f, 0.36f);
    public static readonly Color FriendlyColour = new(0.20f, 0.66f, 0.22f);
    public static readonly Color ObjectColour = new(0.30f, 0.27f, 0.22f);

    /// <param name="fellow">True when <paramref name="o"/> is in the player's fellowship.</param>
    public static FrameReaction Of(WorldObject o, bool fellow = false)
    {
        if (fellow) return FrameReaction.Friendly;
        return RadarBlips.Classify(o) switch
        {
            BlipKind.Creature => FrameReaction.Hostile,
            BlipKind.Npc => FrameReaction.Npc,
            BlipKind.Vendor => FrameReaction.Vendor,
            BlipKind.Player or BlipKind.Admin => FrameReaction.Player,
            BlipKind.PlayerKiller or BlipKind.PlayerKillerLite => FrameReaction.PlayerKiller,
            _ => FrameReaction.Object,
        };
    }

    public static Color ColourOf(FrameReaction reaction) => reaction switch
    {
        FrameReaction.Hostile => HostileColour,
        FrameReaction.Npc or FrameReaction.Vendor => NpcColour,
        FrameReaction.Player => PlayerColour,
        FrameReaction.PlayerKiller => PlayerKillerColour,
        FrameReaction.Friendly => FriendlyColour,
        _ => ObjectColour,
    };

    /// <summary>The short tag in the portrait when no level is known ("NPC", "PK"...).</summary>
    public static string BadgeOf(FrameReaction reaction) => reaction switch
    {
        FrameReaction.Npc => "NPC",
        FrameReaction.Vendor => "$",
        FrameReaction.PlayerKiller => "PK",
        FrameReaction.Player or FrameReaction.Friendly => "P",
        _ => "",
    };
}
