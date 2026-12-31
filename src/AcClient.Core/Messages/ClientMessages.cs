using AcClient.Core.Net;

namespace AcClient.Core.Messages;

/// <summary>Builders for the client-to-server messages.</summary>
public static class ClientMessages
{
    /// <summary>
    /// Body of the LoginRequest packet. The server only accepts client version "1802"
    /// and NetAuthType 2 (account + password).
    /// </summary>
    public static byte[] LoginRequest(string account, string password, uint timestamp)
    {
        const uint netAuthAccountPassword = 0x00000002;

        var rest = new PacketWriter();
        rest.Write(netAuthAccountPassword);
        rest.Write(0u);          // auth flags
        rest.Write(timestamp);
        rest.WriteString16L(account);
        rest.WriteString16L(""); // "log in as" account, admin-only
        rest.WriteString32L(password);

        var w = new PacketWriter();
        w.WriteString16L("1802");
        w.Write((uint)rest.Length); // bytes that follow this field
        w.Write(rest.Span);
        return w.ToArray();
    }

    /// <summary>
    /// Answers the DAT interrogation with an empty iteration list. ACE treats that as
    /// "up to date" and replies with EndDDD, so no DAT patching is attempted.
    /// </summary>
    public static GameMessage DddInterrogationResponse()
    {
        var w = new PacketWriter();
        w.Write(1u); // client language: English
        w.Write(0);  // iterations with keys: none
        w.Write(0);  // iterations without keys: none
        w.Write(0u); // flags
        return new GameMessage(Opcode.DddInterrogationResponse, w.ToArray(), MessageQueue.Database);
    }

    public static GameMessage CharacterEnterWorldRequest() =>
        new(Opcode.CharacterEnterWorldRequest, Array.Empty<byte>(), MessageQueue.Login);

    public static GameMessage CharacterEnterWorld(uint characterId, string account)
    {
        var w = new PacketWriter();
        w.Write(characterId);
        w.WriteString16L(account);
        return new GameMessage(Opcode.CharacterEnterWorld, w.ToArray(), MessageQueue.Login);
    }

    public static GameMessage CharacterLogOff() =>
        new(Opcode.CharacterLogOff, Array.Empty<byte>(), MessageQueue.Login);

    public static GameMessage GameAction(uint sequence, GameActionType action, Action<PacketWriter>? body = null)
    {
        var w = new PacketWriter();
        w.Write(sequence);
        w.Write((uint)action);
        body?.Invoke(w);
        return new GameMessage(Opcode.GameAction, w.ToArray(), MessageQueue.Weenie);
    }

    public static GameMessage Talk(uint sequence, string text) =>
        GameAction(sequence, GameActionType.Talk, w => w.WriteString16L(text));

    public static GameMessage Tell(uint sequence, string target, string text) =>
        GameAction(sequence, GameActionType.Tell, w => { w.WriteString16L(text); w.WriteString16L(target); });

    public static GameMessage ChangeCombatMode(uint sequence, CombatMode mode) =>
        GameAction(sequence, GameActionType.ChangeCombatMode, w => w.Write((uint)mode));

    public static GameMessage LoginComplete(uint sequence) =>
        GameAction(sequence, GameActionType.LoginComplete);

    /// <summary>Asks for a target's health; the server answers with an UpdateHealth event.</summary>
    /// <summary>IdentifyObject (0x00C8): appraise an object; the answer is GameEvent IdentifyObjectResponse.</summary>
    public static GameMessage IdentifyObject(uint sequence, uint target) =>
        GameAction(sequence, GameActionType.IdentifyObject, w => w.Write(target));

    /// <summary>Asks for an AllegianceUpdate: a flag ACE reads but ignores (1, "for the allegiance panel").</summary>
    public static GameMessage AllegianceUpdateRequest(uint sequence) =>
        GameAction(sequence, GameActionType.AllegianceUpdateRequest, w =>
        {
            w.Write(1u);
            // "XP64": asks for the whole count of experience passed up (PropertyInt64 9001), which the
            // answer itself holds only 32 bits of. Servers that don't know it ignore it.
            w.Write(0x34365058u);
        });

    /// <summary>Shows one of the player's titles with their name: the title id.</summary>
    public static GameMessage SetTitle(uint sequence, uint title) =>
        GameAction(sequence, GameActionType.TitleSet, w => w.Write(title));

    /// <summary>Puts an object (or a spell, with object 0) in shortcut slot <paramref name="index"/>: index, object, spell id and layer (ushorts).</summary>
    public static GameMessage AddShortcut(uint sequence, int index, uint objectId, ushort spellId = 0, ushort layer = 0) =>
        GameAction(sequence, GameActionType.AddShortCut, w => w.Write((uint)index).Write(objectId).Write(spellId).Write(layer));

    public static GameMessage RemoveShortcut(uint sequence, int index) =>
        GameAction(sequence, GameActionType.RemoveShortCut, w => w.Write((uint)index));

    public static GameMessage QueryHealth(uint sequence, uint target) =>
        GameAction(sequence, GameActionType.QueryHealth, w => w.Write(target));

    /// <summary>Asks how full an item's mana is (answered by QueryItemManaResponse).</summary>
    public static GameMessage QueryItemMana(uint sequence, uint item) =>
        GameAction(sequence, GameActionType.QueryItemMana, w => w.Write(item));

    /// <summary>Uses an object (opens a door, talks to an NPC, enters a portal): the object's guid.</summary>
    public static GameMessage Use(uint sequence, uint target) =>
        GameAction(sequence, GameActionType.Use, w => w.Write(target));

    /// <summary>Uses one object on another (a key or lockpick on a door): source guid, then target guid.</summary>
    public static GameMessage UseWithTarget(uint sequence, uint source, uint target) =>
        GameAction(sequence, GameActionType.UseWithTarget, w => w.Write(source).Write(target));

    /// <summary>Vendor_Buy (0x005F): vendor, a list of (amount, item guid), then the alternate currency (0: pyreals).</summary>
    public static GameMessage VendorBuy(uint sequence, uint vendor, IReadOnlyList<(uint Amount, uint Item)> items, uint currency = 0) =>
        GameAction(sequence, GameActionType.VendorBuy, w =>
        {
            w.Write(vendor).Write((uint)items.Count);
            foreach (var (amount, item) in items) w.Write(amount).Write(item);
            w.Write(currency);
        });

    /// <summary>Vendor_Sell (0x0060): vendor, then a list of (amount, item guid).</summary>
    public static GameMessage VendorSell(uint sequence, uint vendor, IReadOnlyList<(uint Amount, uint Item)> items) =>
        GameAction(sequence, GameActionType.VendorSell, w =>
        {
            w.Write(vendor).Write((uint)items.Count);
            foreach (var (amount, item) in items) w.Write(amount).Write(item);
        });
}
