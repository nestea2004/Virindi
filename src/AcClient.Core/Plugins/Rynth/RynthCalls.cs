using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Inventory;
using AcClient.Core.World.Map;

namespace AcClient.Core.Plugins.Rynth;

/// <summary>
/// The calls behind <see cref="RynthApiTable"/>: so far everything that reads the game, the selection and
/// chat. The calls that act (move, attack, cast, use, trade) are left empty until they are done, and a
/// plugin sees them as not offered. Function pointers can't carry an object, so the game is static.
/// An exception must never leave one of these: it would end the process.
/// </summary>
internal static unsafe partial class RynthCalls
{
    /// <summary>The interface version these calls keep to. A call that isn't done yet is empty, which a plugin checks for.</summary>
    public const uint Version = 105;

    // Whose turn it is, on this thread only: a window belongs to the plugin whose call this is in.
    [ThreadStatic] private static RynthPlugin? _turn;

    /// <summary>Marks a call into a plugin; disposed, the turn goes back to whoever had it.</summary>
    public static Turn Into(RynthPlugin plugin) { var was = _turn; _turn = plugin; return new Turn(was); }
    public readonly ref struct Turn(RynthPlugin? was) { public void Dispose() => _turn = was; }

    private static volatile RynthGame? _game;
    private static uint _lastSelected;

    public static void Attach(RynthGame game) { _lastSelected = 0; _game = game; }
    public static void Detach(RynthGame game) { if (_game == game) _game = null; }
    public static void SelectionWas(uint guid) => _lastSelected = guid;

    public static RynthApiTable Table(IntPtr imgui)
    {
        var table = Reads();
        table.ImGuiContext = imgui;
        Acts(ref table);
        Items(ref table);
        Bar(ref table);
        Windows(ref table);
        Training(ref table);
        return table;
    }

    private static RynthApiTable Reads() => new()
    {
        Version = Version,
        LogFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&Log,
        WriteToChatFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, int, int>)&WriteToChat,
        InvokeChatParserFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, int>)&InvokeChatParser,
        SelectItemFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&SelectItem,
        SetSelectedObjectIdFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&SelectItem,
        GetSelectedItemIdFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint>)&GetSelectedItemId,
        GetPreviousSelectedItemIdFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint>)&GetPreviousSelectedItemId,
        GetPlayerIdFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint>)&GetPlayerId,
        GetGroundContainerIdFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint>)&GetGroundContainerId,
        GetNumContainedItemsFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&GetNumContainedItems,
        GetNumContainedContainersFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&GetNumContainedContainers,
        GetCurCoordsFn = (IntPtr)(delegate* unmanaged[Cdecl]<double*, double*, int>)&GetCurCoords,
        GetPlayerPoseFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, float*, float*, float*, float*, float*, float*, float*, int>)&GetPlayerPose,
        IsPortalingFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&IsPortaling,
        GetPlayerHeadingFn = (IntPtr)(delegate* unmanaged[Cdecl]<float*, int>)&GetPlayerHeading,
        GetObjectHeadingFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, float*, int>)&GetObjectHeading,
        GetObjectNameFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, IntPtr>)&GetObjectName,
        GetPlayerVitalsFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, uint*, uint*, uint*, uint*, uint*, int>)&GetPlayerVitals,
        GetPlayerBaseVitalsFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, uint*, uint*, int>)&GetPlayerBaseVitals,
        GetObjectPositionFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, float*, float*, float*, int>)&GetObjectPosition,
        GetItemTypeFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, int>)&GetItemType,
        GetObjectIntPropertyFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int*, int>)&GetObjectInt,
        GetObjectBoolPropertyFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int*, int>)&GetObjectBool,
        GetObjectDoublePropertyFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, double*, int>)&GetObjectDouble,
        GetObjectQuadPropertyFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, long*, int>)&GetObjectQuad,
        GetObjectStringPropertyFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, IntPtr>)&GetObjectString,
        GetObjectDataIdPropertyFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, uint*, int>)&GetObjectDataId,
        GetObjectWcidFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint>)&GetObjectWcid,
        GetObjectBitfieldFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint>)&GetObjectBitfield,
        GetObjectStateFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, int>)&GetObjectState,
        GetObjectWielderInfoFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, uint*, int>)&GetObjectWielderInfo,
        GetObjectOwnershipInfoFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, uint*, uint*, int>)&GetObjectOwnershipInfo,
        GetObjectSpellIdsFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, int, int>)&GetObjectSpellIds,
        GetContainerContentsFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, int, int>)&GetContainerContents,
        GetLiveObjectIdsFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, int, int>)&GetLiveObjectIds,
        HasAppraisalDataFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&HasAppraisalData,
        IsSpellKnownFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int>)&IsSpellKnown,
        ReadKnownSpellsFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, int, int>)&ReadKnownSpells,
        ReadPlayerEnchantmentsFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, double*, int, int>)&ReadPlayerEnchantments,
        GetServerTimeFn = (IntPtr)(delegate* unmanaged[Cdecl]<double>)&GetServerTime,
        GetCurrentCombatModeFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&GetCurrentCombatMode,
        GetVitaeFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, float>)&GetVitae,
        GetAccountNameFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr>)&GetAccountName,
        UiSubmitFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, int, int>)&UiSubmit,
        UiPollEventsFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, int, int*, int>)&UiPollEvents,
        UiGetInfoFn = (IntPtr)(delegate* unmanaged[Cdecl]<void*, int>)&UiGetInfo,
        GetObjectInstanceIdPropertyFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, uint*, int>)&GetObjectInstanceId,
        GetWorldNameFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr>)&GetWorldName,
    };

    private static T Ask<T>(T otherwise, Func<RynthGame, T> answer)
    {
        if (_game is not { } game) return otherwise;
        try { return answer(game); }
        catch { return otherwise; } // also a list changed on the network thread mid-read: "not now"
    }

    private static int Ask(Func<RynthGame, bool> answer) => Ask(false, answer) ? 1 : 0;

    // Text handed back stays valid for a while after the call: the last 256 answers are kept.
    private static readonly IntPtr[] Texts = new IntPtr[256];
    private static int _nextText;

    private static IntPtr Text(string? text)
    {
        if (text is null) return IntPtr.Zero;
        IntPtr made = Marshal.StringToHGlobalAnsi(text);
        lock (Texts)
        {
            Marshal.FreeHGlobal(Texts[_nextText]);
            Texts[_nextText] = made;
            _nextText = (_nextText + 1) % Texts.Length;
        }
        return made;
    }

    private static bool Put<T>(T* to, T? value) where T : unmanaged
    {
        if (to == null || value is not { } v) return false;
        *to = v;
        return true;
    }

    private static int Fill(IEnumerable<uint> ids, uint* to, int max)
    {
        int n = 0;
        if (to != null) foreach (uint id in ids) { if (n >= max) break; to[n++] = id; }
        return n;
    }

    // ---- chat, log, selection

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Log(IntPtr text) { string? t = Marshal.PtrToStringAnsi(text); Ask(0, g => { g.Log?.Invoke(t ?? ""); return 0; }); }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int WriteToChat(IntPtr text, int type)
    {
        string? t = Marshal.PtrToStringUni(text);
        return Ask(g => { if (t is null || g.Write is not { } write) return false; g.Post(() => write(t.TrimEnd('\r', '\n'), (ChatMessageType)type)); return true; });
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int InvokeChatParser(IntPtr text)
    {
        string? t = Marshal.PtrToStringUni(text);
        return Ask(g => { if (string.IsNullOrWhiteSpace(t) || g.Command is not { } command) return false; g.Post(() => command(t)); return true; });
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SelectItem(uint id) => Ask(g => { if (g.Host.Find(id) is null) return false; g.Acts?.Selecting(id); g.SelectedByPlugin = id; g.Post(() => g.Host.MagSelect(id)); return true; });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint GetSelectedItemId() => Ask(0u, g => g.Host.MagSelected ?? 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint GetPreviousSelectedItemId() => _lastSelected;

    // ---- windows of a plugin's own

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int UiSubmit(byte* data, int length) =>
        _turn is not { } plugin ? -2 : Ask(-1, g => data == null || length <= 0 ? -1 : g.Windows?.Submit(plugin.Name, data, length) ?? -1);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int UiPollEvents(byte* buffer, int capacity, int* remaining)
    {
        if (remaining != null) *remaining = 0;
        return _turn is not { } plugin ? -2 : Ask(0, g => buffer == null || capacity <= 0 ? 0 : g.Windows?.Events(plugin.Name, buffer, capacity, remaining) ?? 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int UiGetInfo(void* info) => Ask(0, g => info == null ? 0 : g.Windows?.Info(info) ?? 0);

    // ---- the player

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint GetPlayerId() => Ask(0u, g => g.Host.PlayerGuid ?? 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetPlayerPose(uint* cell, float* x, float* y, float* z, float* qw, float* qx, float* qy, float* qz) => Ask(g =>
        g.Host.NavPosition is { } p && Place(p, cell, x, y, z) && Put(qw, p.Rotation.W) && Put(qx, p.Rotation.X) && Put(qy, p.Rotation.Y) && Put(qz, p.Rotation.Z));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetPlayerHeading(float* degrees) => Ask(g => Put(degrees, Degrees(g.Host.NavPosition)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectHeading(uint id, float* degrees) => Ask(g => Put(degrees, Degrees(Where(g, id))));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetCurCoords(double* northSouth, double* eastWest) => Ask(g =>
    {
        if (g.Host.NavPosition is not { } p) return false;
        var at = MapCoordinates.FromGlobal(p.Global);
        return Put(northSouth, at.NorthSouth) && Put(eastWest, at.EastWest);
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int IsPortaling() => Ask(g => g.Host.NavTeleporting);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetPlayerVitals(uint* hp, uint* maxHp, uint* stamina, uint* maxStamina, uint* mana, uint* maxMana) => Ask(g =>
    {
        // No endurance: the character's sheet isn't here yet, and zero health would read as dead.
        if (g.Host.PlayerGuid is null || g.Host.Sheet.Endurance == 0) return false;
        var v = BuffedVitals.Of(g.Host.Sheet, g.Host.Enchantments);
        return Put(hp, v[0].Current) && Put(maxHp, v[0].Max) && Put(stamina, v[1].Current) && Put(maxStamina, v[1].Max) && Put(mana, v[2].Current) && Put(maxMana, v[2].Max);
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetPlayerBaseVitals(uint* hp, uint* stamina, uint* mana) => Ask(g =>
        g.Host.PlayerGuid is not null && g.Host.Sheet.Endurance != 0 && Put(hp, g.Host.Sheet.Health.Max) && Put(stamina, g.Host.Sheet.Stamina.Max) && Put(mana, g.Host.Sheet.Mana.Max));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetCurrentCombatMode() => Ask((int)CombatMode.NonCombat, g => (int)g.Host.BuffsCombatMode);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static float GetVitae(uint player) => Ask(1f, g => g.Host.Enchantments.Snapshot().FirstOrDefault(e => e.Spell.IsVitae)?.Spell.StatModValue ?? 1f);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int IsSpellKnown(uint id, uint spell) => Ask(g => id == g.Host.PlayerGuid && g.Host.Spellbook.Knows(spell));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ReadKnownSpells(uint* spells, int max) => Ask(0, g => Fill(g.Host.Spellbook.Known, spells, max));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ReadPlayerEnchantments(uint* spells, double* expires, int max) => Ask(-1, g =>
    {
        if (g.Host.PlayerGuid is null || spells == null || expires == null) return -1;
        double now = g.Host.ExprServerTime;
        if (double.IsNaN(now)) return -1;
        int n = 0;
        foreach (var e in g.Host.Enchantments.Snapshot())
        {
            if (n >= max) break;
            if (e.Spell.IsVitae || e.Spell.IsCooldown) continue;
            spells[n] = e.Spell.SpellId;
            expires[n++] = double.IsInfinity(e.Remaining) ? double.MaxValue : now + e.Remaining;
        }
        return n;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static double GetServerTime() => Ask(0.0, g => double.IsNaN(g.Host.ExprServerTime) ? 0 : g.Host.ExprServerTime);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr GetAccountName() => Ask(IntPtr.Zero, g => Text(g.Account?.Invoke()));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr GetWorldName() => Ask(IntPtr.Zero, g => g.Host.ExprWorldName is { Length: > 0 } name ? Text(name) : IntPtr.Zero);

    // ---- objects

    private static Position? Where(RynthGame g, uint id) => id == g.Host.PlayerGuid ? g.Host.NavPosition : g.Host.Find(id)?.Position;

    private static float? Degrees(Position? p) => p is { } at ? (at.Heading * 180f / MathF.PI + 360f) % 360f : null;

    private static bool Place(Position p, uint* cell, float* x, float* y, float* z) =>
        Put(cell, p.Cell) && Put(x, p.Local.X) && Put(y, p.Local.Y) && Put(z, p.Local.Z);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectPosition(uint id, uint* cell, float* x, float* y, float* z) => Ask(g => Where(g, id) is { } p && Place(p, cell, x, y, z));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr GetObjectName(uint id) => Ask(IntPtr.Zero, g => g.Host.Find(id) is { Name.Length: > 0 } o ? Text(o.Name) : IntPtr.Zero);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetItemType(uint id, uint* type) => Ask(g => Put(type, (uint?)g.Host.Find(id)?.Type));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint GetObjectWcid(uint id) => Ask(0u, g => g.Host.Find(id)?.WeenieClassId ?? 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint GetObjectBitfield(uint id) => Ask(0u, g => (uint)(g.Host.Find(id)?.DescriptionFlags ?? 0));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectState(uint id, uint* state) => Ask(g => Put(state, (uint?)g.Host.Find(id)?.PhysicsState));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectWielderInfo(uint id, uint* wielder, uint* location) => Ask(g =>
        g.Host.Find(id) is { } o && Put(wielder, o.WielderId) && Put(location, (uint)o.Details.CurrentWieldedLocation));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectOwnershipInfo(uint id, uint* container, uint* wielder, uint* location) => Ask(g =>
        g.Host.Find(id) is { } o && Put(container, o.ContainerId) && Put(wielder, o.WielderId) && Put(location, (uint)o.Details.CurrentWieldedLocation));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetLiveObjectIds(uint* ids, int max) => Ask(0, g => Fill(g.Host.Objects.Select(o => o.Guid), ids, max));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint GetGroundContainerId() => Ask(0u, g => g.Host.ExprOpenContainer ?? 0);

    // The original client lists what the player wears in the player's own contents too.
    private static IEnumerable<WorldObject> Contents(RynthGame g, uint id) => id == g.Host.PlayerGuid
        ? g.Host.LootItemsIn(id).Concat(g.Host.LootEquipped.Select(e => e.Item)).DistinctBy(o => o.Guid)
        : g.Host.LootItemsIn(id);

    private static bool IsPack(WorldObject o) => o.Details.ItemsCapacity is > 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetContainerContents(uint id, uint* ids, int max) => Ask(0, g => Fill(Contents(g, id).Select(o => o.Guid), ids, max));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetNumContainedItems(uint id) => Ask(-1, g => g.Host.Find(id) is null ? -1 : Contents(g, id).Count(o => !IsPack(o)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetNumContainedContainers(uint id) => Ask(-1, g => g.Host.Find(id) is null ? -1 : Contents(g, id).Count(IsPack));

    // ---- properties: what the object's description says now, else what the last assessment said

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int HasAppraisalData(uint id) => Ask(g => g.Host.LootAppraisal(id) is not null);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectInt(uint id, uint key, int* value) => Ask(g => Put(value, Int(g, id, key)));

    private static int? Int(RynthGame g, uint id, uint key)
    {
        if (id == g.Host.PlayerGuid && g.Host.ExprCharacter.Int(key) is { } own) return own;
        if (g.Host.Find(id) is not { } o) return null;
        var d = o.Details;
        int? now = key switch
        {
            Prop.Int.ItemType => (int)o.Type,
            Prop.Int.EncumbranceVal => d.Burden,
            6 => d.ItemsCapacity,
            7 => d.ContainersCapacity,
            Prop.Int.ValidLocations when d.ValidLocations != EquipMask.None => (int)d.ValidLocations,
            10 when d.CurrentWieldedLocation != EquipMask.None => (int)d.CurrentWieldedLocation,
            Prop.Int.MaxStackSize => d.MaxStackSize,
            Prop.Int.StackSize => d.StackSize,
            18 when d.UiEffects != 0 => (int)d.UiEffects,
            19 => d.Value,
            91 => d.MaxStructure,
            92 => d.Structure,
            131 when d.MaterialType != 0 => (int)d.MaterialType,
            _ => null,
        };
        return now ?? g.Host.LootAppraisal(id)?.Int(key);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectBool(uint id, uint key, int* value) => Ask(g =>
        Put(value, g.Host.LootAppraisal(id) is { } a && a.Bools.TryGetValue(key, out bool v) ? v ? 1 : 0 : null));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectDouble(uint id, uint key, double* value) => Ask(g => Put(value, g.Host.LootAppraisal(id)?.Float(key)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectQuad(uint id, uint key, long* value) => Ask(g =>
    {
        if (id == g.Host.PlayerGuid && g.Host.ExprCharacter.Int64(key) is { } own) return Put(value, own);
        return Put(value, g.Host.LootAppraisal(id) is { } a && a.Int64s.TryGetValue(key, out long v) ? v : null);
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr GetObjectString(uint id, uint key) => Ask(IntPtr.Zero, g =>
        Text(key == Prop.Str.Name ? g.Host.Find(id)?.Name : g.Host.LootAppraisal(id)?.String(key)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectDataId(uint id, uint key, uint* value) => Ask(g =>
    {
        uint now = g.Host.Find(id) is not { Details: var d } ? 0 : key switch
        {
            8 => d.IconId,
            Prop.Did.Spell => d.SpellId,
            50 => d.IconOverlayId,
            52 => d.IconUnderlayId,
            _ => 0,
        };
        return Put(value, now != 0 ? now : g.Host.LootAppraisal(id)?.DataId(key));
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectInstanceId(uint id, uint key, uint* value) => Ask(g => g.Host.Find(id) is { } o && Put(value, key switch
    {
        2 when o.ContainerId != 0 => o.ContainerId,
        3 when o.WielderId != 0 => o.WielderId,
        25 when o.Details.MonarchId != 0 => o.Details.MonarchId,
        32 when o.Details.HouseOwner != 0 => o.Details.HouseOwner,
        _ => (uint?)null,
    }));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectSpellIds(uint id, uint* spells, int max) => Ask(-1, g =>
        g.Host.LootAppraisal(id) is { } a ? Fill(a.Spells.Where(s => (s & ItemAppraisal.ActiveEnchantment) == 0), spells, max) : -1);
}
