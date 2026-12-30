using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AcClient.Core.Automation;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Plugins.Rynth;

// Items, trades and shops; then what plugins ask of each other and of Virindi itself, and marks in the 3D view.
internal static unsafe partial class RynthCalls
{
    private static void Items(ref RynthApiTable t)
    {
        t.MoveItemExternalFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int, int>)&MoveItemExternal;
        t.MoveItemInternalFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int, int, int>)&MoveItemInternal;
        t.PutItemInContainerFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int, int>)&PutItemInContainer;
        t.SplitStackInternalFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int, int, int>)&SplitStack;
        t.MergeStackInternalFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int>)&MergeStack;
        t.WieldItemFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int>)&WieldItem;
        t.GiveObjectToFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int, int>)&GiveObjectTo;
        t.CloseContainerFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&CloseContainer;
        t.SalvageDirectFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, int, int>)&SalvageDirect;
        t.SalvagePanelOpenFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&SalvagePanelOpen;
        t.SalvagePanelAddItemFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&SalvagePanelAddItem;
        t.SalvagePanelExecuteFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&SalvagePanelExecute;
        t.ReadObjectEnchantmentsFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, double*, int, int>)&ReadObjectEnchantments;
        t.GetWieldedItemsFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, uint*, int, int>)&GetWieldedItems;
        t.GetContainerOrderFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int, uint*, int, int>)&GetContainerOrder;
        t.GetTradeStateFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, int>)&GetTradeState;
        t.GetTradeItemsFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, uint*, int, int>)&GetTradeItems;
        t.TradeOpenFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&TradeOpen;
        t.TradeAddFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int>)&TradeAdd;
        t.TradeAcceptFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&TradeAccept;
        t.TradeDeclineFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&TradeDecline;
        t.TradeResetFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&TradeReset;
        t.TradeCloseFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&TradeClose;
        t.GetVendorInfoFn = (IntPtr)(delegate* unmanaged[Cdecl]<ShopNative*, int>)&GetVendorInfo;
        t.GetVendorItemsFn = (IntPtr)(delegate* unmanaged[Cdecl]<ShopItemNative*, int, int>)&GetVendorItems;
        t.VendorBuyFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, int, uint>)&VendorBuy;
        t.VendorSellFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, int, uint>)&VendorSell;
        t.GetVendorTradeStatusFn = (IntPtr)(delegate* unmanaged[Cdecl]<ShopStatusNative*, int>)&GetVendorTradeStatus;
        t.SetServerMessageInterestFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, int, uint*, int, int>)&SetServerMessageInterest;
        t.GetVTankStateFn = (IntPtr)(delegate* unmanaged[Cdecl]<int*, int>)&GetLifeTankState;
        t.GetPluginSnapshotJsonFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)&GetPluginSnapshot;
        t.GetPluginExportJsonFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)&GetPluginExport;
        t.SendPluginCommandFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, int>)&SendPluginCommand;
        t.GetPluginInterfaceFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, void*>)&GetPluginInterface;
        t.WorldToScreenFn = (IntPtr)(delegate* unmanaged[Cdecl]<float, float, float, float*, float*, int>)&WorldToScreen;
        t.GetViewportSizeFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, uint*, int>)&GetViewportSize;
        t.Nav3DClearFn = (IntPtr)(delegate* unmanaged[Cdecl]<void>)&Nav3DClear;
        t.SetAmbientLightFloorFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&SetAmbientLightFloor;
        t.GetAmbientLightFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, uint*, int>)&GetAmbientLight;
        t.GetClientDataFolderFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, int, int>)&GetClientDataFolder;
        t.GetObjectBodyFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, float*, float*, int>)&GetObjectBody;
        t.GetServerStateJsonFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, int, int>)&GetServerStateJson;
        t.GetCharacterOptionsFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, uint*, int>)&GetCharacterOptions;
        t.Nav3DAddRingFn = (IntPtr)(delegate* unmanaged[Cdecl]<float, float, float, float, float, uint, void>)&Nav3DAddRing;
        t.Nav3DAddRingExFn = (IntPtr)(delegate* unmanaged[Cdecl]<float, float, float, float, float, float, uint, void>)&Nav3DAddRingEx;
        t.Nav3DAddLineFn = (IntPtr)(delegate* unmanaged[Cdecl]<float, float, float, float, float, float, float, uint, void>)&Nav3DAddLine;
        t.Nav3DAddTriangleFn = (IntPtr)(delegate* unmanaged[Cdecl]<float, float, float, float, float, float, float, float, float, uint, void>)&Nav3DAddTriangle;
    }

    // ---- items

    private static int Stack(RynthGame g, uint id) => Math.Max(1, (int)(g.Host.Find(id)?.Details.StackSize ?? 1));

    private static int MoveTo(uint item, uint container, int slot) =>
        Act((g, _) => slot >= 0 && Known(g, item) && container != 0, (h, _) => h.MoveItem(item, container, slot));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int MoveItemExternal(uint item, uint container, int amount) => amount < 0 ? 0 : MoveTo(item, container, 0);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int MoveItemInternal(uint item, uint container, int slot, int amount) => amount <= 0 ? 0 : MoveTo(item, container, slot);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int PutItemInContainer(uint item, uint container, int slot) => MoveTo(item, container, slot);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SplitStack(uint item, uint container, int slot, int amount) => Act((g, _) => slot >= 0 && amount > 0 && Known(g, item) && container != 0,
        (h, _) => h.PluginsSplit(item, container, slot, amount));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int MergeStack(uint from, uint to) => Ask(g =>
    {
        if (from == to || g.Host.Find(to) is not { } onto || !Known(g, from)) return false;
        int amount = Math.Min(Stack(g, from), (int)(onto.Details.MaxStackSize ?? 1) - Stack(g, to));
        if (amount <= 0) return false;
        g.Post(() => g.Host.ItemsMerge(from, to, amount));
        return true;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int WieldItem(uint item, uint where) => Act((g, _) => where != 0 && Known(g, item), (h, _) => h.Wield(item, (EquipMask)where));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GiveObjectTo(uint item, uint target, int amount) => Ask(g =>
    {
        if (!Known(g, item) || !Known(g, target) || amount < 0) return false;
        int give = amount == 0 ? Stack(g, item) : amount;
        g.Post(() => g.Host.Give(target, item, give));
        return true;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int CloseContainer(uint id) => Act((_, _) => id != 0, (h, _) => h.LootClose(id));

    private static int Salvage(uint tool, uint[] items) => Ask(0, g =>
    {
        if (!Known(g, tool) || items.Length is 0 or > 100 || items.Contains(0u) || items.Contains(tool)) return 0;
        g.Post(() => g.Host.LootSalvage(tool, items));
        return items.Length;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SalvageDirect(uint tool, uint* items, int count) =>
        items == null || count is <= 0 or > 100 ? 0 : Salvage(tool, new ReadOnlySpan<uint>(items, count).ToArray());

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SalvagePanelOpen(uint tool) => Ask(g =>
    {
        if (g.Acts is not { } a || !Known(g, tool)) return false;
        a.SalvageTool = tool;
        a.SalvageItems.Clear();
        return true;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SalvagePanelAddItem(uint item) => Ask(g =>
    {
        if (g.Acts is not { SalvageTool: not 0 } a || !Known(g, item)) return false;
        a.SalvageItems.Add(item);
        return true;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SalvagePanelExecute() => Ask(g =>
    {
        if (g.Acts is not { SalvageTool: not 0 } a || Salvage(a.SalvageTool, a.SalvageItems.ToArray()) == 0) return false;
        a.SalvageItems.Clear();
        return true;
    });

    // Spells on an item are known from its assessment, which doesn't say how long they last.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ReadObjectEnchantments(uint id, uint* spells, double* expires, int max) => Ask(-1, g =>
    {
        if (spells == null || expires == null || g.Host.LootAppraisal(id) is not { } a) return -1;
        int n = Fill(a.Spells.Where(s => (s & ItemAppraisal.ActiveEnchantment) != 0).Select(s => s & ~ItemAppraisal.ActiveEnchantment), spells, max);
        for (int i = 0; i < n; i++) expires[i] = double.MaxValue;
        return n;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetWieldedItems(uint* ids, uint* where, int max) => Ask(-1, g =>
    {
        if (g.Host.PlayerGuid is null || ids == null || where == null) return -1;
        int n = 0;
        foreach (var (slot, item) in g.Host.LootEquipped)
        {
            if (n >= max) break;
            ids[n] = item.Guid;
            where[n++] = (uint)slot;
        }
        return n;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetContainerOrder(uint id, int packs, uint* ids, int max) => Ask(-1, g =>
    {
        if (!Known(g, id)) return -1;
        var list = (packs == 1 ? g.Host.ItemsSidePacks : g.Host.LootItemsIn(id).Where(o => !IsPack(o))).Select(o => o.Guid).ToList();
        Fill(list, ids, max);
        return list.Count;
    });

    // ---- trade

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetTradeState(uint* to) => Ask(0, g =>
    {
        if (to == null || g.Acts is not { Trade: var t } a) return 0;
        uint size = Math.Min(to[0], 96) & ~3u; // the caller says how much room it has
        uint[] fields =
        [
            size, (t.Open ? 1u : 0) | (t.IAccept ? 2u : 0) | (t.TheyAccept ? 4u : 0) | 8 | 16, t.Generation, t.Sequence, t.Partner, t.Initiator,
            (uint)a.Mine.Length, (uint)a.Theirs.Length, t.LastEvent, t.Failures, t.FailedItem, t.FailedWhy, 1, t.AcceptedBy, t.DeclinedBy, t.ResetBy,
            t.Completed, t.TheirAccepts, 0, 0, 0, 0, 0, 0,
        ];
        fields.AsSpan(0, (int)size / 4).CopyTo(new Span<uint>(to, (int)size / 4));
        return (int)size;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetTradeItems(int side, uint* ids, int max) => Ask(-1, g =>
    {
        if (side is not (1 or 2) || g.Acts is not { } a) return -1;
        var list = side == 1 ? a.Mine : a.Theirs;
        Fill(list, ids, max);
        return list.Length;
    });

    private static int InTrade(Action<IBotHost, RynthActs> act) => Act((_, a) => a.Trade.Open, act);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int TradeOpen(uint id) => Act((g, _) => g.Host.Find(id) is { IsPlayer: true } && id != g.Host.PlayerGuid, (h, _) => h.PluginsTrade(TradeAction.Open, id));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int TradeAdd(uint item, uint slot) => InTrade((h, _) => h.ItemsTradeAdd(item));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int TradeAccept() => InTrade((h, a) => h.ItemsTradeAccept(a.Trade.Partner));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int TradeDecline() => InTrade((h, _) => h.PluginsTrade(TradeAction.Decline));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int TradeReset() => InTrade((h, _) => h.PluginsTrade(TradeAction.Reset));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int TradeClose() => InTrade((h, _) => h.PluginsTrade(TradeAction.Close));

    // ---- shops (laid out as RynthCore's VendorInfoNative, VendorItemNative and VendorTradeStatusNative)

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ShopNative
    {
        public uint Vendor, Generation;
        public int Mode;
        public uint Types;
        public int MinValue, MaxValue, Magic;
        public float BuyRate, SellRate;
        public uint Currency;
        public int CurrencyThere, CurrencyHere, Coins, Items;
        public uint Flags, Reserved;
        public fixed byte Name[64];
        public fixed byte CurrencyName[64];
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ShopItemNative
    {
        public uint Id, Wcid, Type, Icon;
        public int Amount, Stack, MaxStack, Value, UnitValue, UnitPrice, Burden;
        public uint Flags, Reserved0, Reserved1;
        public fixed byte Name[64];
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ShopStatusNative
    {
        public uint Id;
        public int State, Result, Buy;
        public uint Vendor;
        public int Count, Estimate;
        public uint Reserved;
        public fixed byte Message[128];
    }

    private static void Copy(string text, byte* to, int room)
    {
        int n = 0;
        foreach (char c in text)
        {
            if (n >= room - 1) break;
            to[n++] = c < 256 ? (byte)c : (byte)'?';
        }
        to[n] = 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetVendorInfo(ShopNative* to) => Ask(g =>
    {
        if (to == null) return false;
        *to = default;
        if (g.Host.ItemsVendor is not { } v || g.Acts is not { } a) return false;
        bool tokens = v.CurrencyWcid != 0;
        *to = new ShopNative
        {
            Vendor = v.Guid, Generation = Math.Max(1, a.ShopLists), Types = (uint)v.BuysTypes,
            MinValue = (int)Math.Min(v.MinValue, int.MaxValue), MaxValue = (int)Math.Min(v.MaxValue, int.MaxValue), Magic = v.BuysMagic ? 1 : 0,
            BuyRate = v.BuyRate, SellRate = v.SellRate, Currency = v.CurrencyWcid, CurrencyThere = tokens ? (int)v.CurrencyAmount : -1,
            CurrencyHere = tokens ? g.Host.LootCarried().Where(o => o.WeenieClassId == v.CurrencyWcid).Sum(o => Math.Max(1, (int)(o.Details.StackSize ?? 1))) : -1,
            Coins = g.Host.ExprCharacter.Int(20) ?? -1, // coin value
            Items = v.Items.Count, Flags = 1u | (a.Shop.State == 2 ? 2u : 0),
        };
        Copy(g.Host.Find(v.Guid)?.Name ?? "", to->Name, 64);
        Copy(v.CurrencyName, to->CurrencyName, 64);
        return true;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetVendorItems(ShopItemNative* to, int max) => Ask(-1, g =>
    {
        if (g.Host.ItemsVendor is not { } v) return -1;
        for (int i = 0; to != null && i < v.Items.Count && i < max; i++)
        {
            var (stock, item) = (v.Items[i].Stock, v.Items[i].Item);
            var d = item.Details;
            int most = (int)(d.MaxStackSize ?? 1);
            to[i] = new ShopItemNative
            {
                Id = item.Guid, Wcid = item.WeenieClassId, Type = (uint)item.Type, Icon = d.IconId, Amount = stock, Stack = (int)(d.StackSize ?? 1), MaxStack = most,
                Value = (int)(d.Value ?? 0), UnitValue = (int)VendorInfo.UnitValue(item), UnitPrice = (int)Math.Min(int.MaxValue, v.BuyCost(item, 1)),
                Burden = (int)(d.Burden ?? 0), Flags = (stock < 0 ? 1u : 0) | (most > 1 ? 2u : 0) | (IsPack(item) ? 4u : 0),
            };
            Copy(item.Name, to[i].Name, 64);
        }
        return v.Items.Count;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint VendorBuy(uint vendor, uint* pairs, int count)
    {
        var items = new List<(uint, uint)>();
        for (int i = 0; pairs != null && i < count; i++)
            if ((int)pairs[i * 2 + 1] > 0) items.Add((pairs[i * 2 + 1], pairs[i * 2]));
        return Ask(0u, g => g.Acts?.Order(true, vendor, items) ?? 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint VendorSell(uint vendor, uint* ids, int count)
    {
        uint[] sold = ids == null || count <= 0 ? [] : new ReadOnlySpan<uint>(ids, count).ToArray();
        return Ask(0u, g => g.Acts?.Order(false, vendor, sold.Select(i => ((uint)Stack(g, i), i)).ToList()) ?? 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetVendorTradeStatus(ShopStatusNative* to) => Ask(g =>
    {
        if (to == null) return false;
        *to = default;
        if (g.Acts is not { Shop: { Id: > 0 } s }) return false;
        *to = new ShopStatusNative { Id = s.Id, State = s.State, Result = s.Result, Buy = s.Buy ? 1 : 0, Vendor = s.Vendor, Count = s.Count, Estimate = s.Estimate };
        Copy(s.Message, to->Message, 128);
        return true;
    });

    // ---- other plugins, LifeTank, and the server's messages as they came

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SetServerMessageInterest(uint* opcodes, int count, uint* events, int eventCount)
    {
        if (_turn is not { } plugin) return -1;
        if (count < 0 || eventCount < 0 || (count > 0 && opcodes == null) || (eventCount > 0 && events == null)) return -3;
        if (plugin.Export("RynthPluginOnServerMessage") == IntPtr.Zero) return 0;
        plugin.Wants = (new ReadOnlySpan<uint>(opcodes, count).ToArray(), new ReadOnlySpan<uint>(events, eventCount).ToArray());
        return 1;
    }

    private static bool _wasHeld;
    private static int _heldChanges;

    /// <summary>LifeTank stands where the original had VTank: RynthAi stops itself, and won't start, while this says it runs.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetLifeTankState(int* changes) => Ask(0, g =>
    {
        bool on = g.Held;
        if (on != _wasHeld) { _wasHeld = on; _heldChanges++; }
        Put(changes, _heldChanges);
        return on ? 3 : 1;
    });

    private static IntPtr Export(IntPtr plugin, string export) =>
        Marshal.PtrToStringAnsi(plugin) is { Length: > 0 } name ? Ask(IntPtr.Zero, g => g.Find?.Invoke(name)?.Export(export) ?? IntPtr.Zero) : IntPtr.Zero;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr GetPluginSnapshot(IntPtr plugin)
    {
        var f = (delegate* unmanaged[Cdecl]<IntPtr>)Export(plugin, "RynthPluginGetSnapshotJson");
        return f == null ? IntPtr.Zero : f();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr GetPluginExport(IntPtr plugin, IntPtr export)
    {
        // Only the getters that take nothing: any other export called like this would read rubbish.
        if (Marshal.PtrToStringAnsi(export) is not { } name || !name.StartsWith("RynthPluginGet", StringComparison.Ordinal) || !name.EndsWith("Json", StringComparison.Ordinal))
            return IntPtr.Zero;
        var f = (delegate* unmanaged[Cdecl]<IntPtr>)Export(plugin, name);
        return f == null ? IntPtr.Zero : f();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SendPluginCommand(IntPtr plugin, IntPtr action, IntPtr value)
    {
        var f = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)Export(plugin, "RynthPluginApplyRemoteCommand");
        if (f == null) return 0;
        f(action, value);
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void* GetPluginInterface(IntPtr plugin, IntPtr iface, uint version)
    {
        if (Marshal.PtrToStringAnsi(plugin) == "Virindi") return Marshal.PtrToStringAnsi(iface) == "Virindi.World" && version == 1 ? WorldTable : null;
        var f = (delegate* unmanaged[Cdecl]<IntPtr, uint, void*>)Export(plugin, "RynthPluginQueryInterface");
        return f == null ? null : f(iface, version);
    }

    // What RynthAi read from the original client's memory (its Shared/HostWorld.cs has the other half).
    private static readonly IntPtr* WorldTable = MakeWorld();

    private static IntPtr* MakeWorld()
    {
        var t = (IntPtr*)NativeMemory.Alloc(4, (nuint)sizeof(IntPtr));
        t[0] = (IntPtr)(delegate* unmanaged[Cdecl]<double>)&GetClock;
        t[1] = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, uint*, int>)&GetFellowship;
        t[2] = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, int*, int, int>)&GetFellows;
        t[3] = (IntPtr)(delegate* unmanaged[Cdecl]<uint, IntPtr>)&GetFellowName;
        return t;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static double GetClock() => Ask(0.0, g => double.IsNaN(g.Host.ExprServerTime) ? 0 : g.Host.ExprServerTime);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetFellowship(uint* leader, uint* flags) => Ask(0, g =>
    {
        if (g.Host.SocialFellowship is not { } f) return 0;
        Put(leader, f.Leader);
        Put(flags, (f.ShareXp ? 1u : 0) | (f.Open ? 2u : 0) | (f.Locked ? 4u : 0) | (f.Leader == g.Host.PlayerGuid ? 8u : 0));
        return f.Members.Count;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetFellows(uint* ids, int* levels, int max) => Ask(0, g =>
    {
        int n = 0;
        foreach (var m in g.Host.SocialFellowship?.Members ?? [])
        {
            if (n >= max) break;
            ids[n] = m.Guid;
            levels[n++] = (int)m.Level;
        }
        return n;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr GetFellowName(uint id) => Ask(IntPtr.Zero, g =>
        Text(id == 0 ? g.Host.SocialFellowship?.Name : g.Host.SocialFellowship?.Members.FirstOrDefault(m => m.Guid == id)?.Name));

    // ---- marks in the 3D view. The plugins' order is east, up, north.

    private static Vector3 At(float east, float up, float north) => new(east, north, up);
    private static void Mark(Action<IRynthView> draw) => Ask(g => { if (g.View is { } v) draw(v); return true; });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int WorldToScreen(float x, float y, float z, float* sx, float* sy) =>
        Ask(g => g.View is { } v && v.Project(At(x, y, z), out var s) && Put(sx, s.X) && Put(sy, s.Y));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetViewportSize(uint* width, uint* height) => Ask(g => g.View is { Size: var s } && Put(width, (uint)s.X) && Put(height, (uint)s.Y));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Nav3DClear() => Mark(v => v.Clear());

    // ---- the ambient light's floor (RynthVision's Dungeon Light) and the dat folder.

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SetAmbientLightFloor(uint rgb) => Ask(g => { if (g.View is not { } v) return false; v.LightFloor = rgb & 0x00FFFFFFu; return true; });
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetAmbientLight(uint* client, uint* applied) =>
        Ask(g => g.View is { } v && v.Ambient is var (c, a) && Put(client, c) && Put(applied, a));

    /// <summary>An object's model, height and radius: RynthAi aims its shots by them, as the server does.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectBody(uint id, uint* setup, float* height, float* radius) => Ask(g =>
        g.Host.Find(id) is { } o && g.Body?.Invoke(o) is var (h, r) && Put(setup, o.SetupId) && Put(height, h) && Put(radius, r));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetCharacterOptions(uint* one, uint* two) => Ask(g => g.Options?.Invoke() is var (a, b) && Put(one, a) && Put(two, b));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetServerStateJson(byte* utf8, int length) => Ask(-1, g =>
    {
        if (g.ServerState?.Invoke() is not { } json) return -1;
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(json);
        if (utf8 != null && length > bytes.Length)
        {
            bytes.CopyTo(new Span<byte>(utf8, length));
            utf8[bytes.Length] = 0;
        }
        return bytes.Length;
    });

    /// <summary>The folder Virindi reads the dats from (RYNTHCORE_AC_DIR, which Virindi sets): its UTF-8 bytes, and the count needed.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetClientDataFolder(byte* utf8, int length)
    {
        try
        {
            string? dir = Environment.GetEnvironmentVariable("RYNTHCORE_AC_DIR");
            if (string.IsNullOrEmpty(dir)) return 0;
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(dir);
            if (utf8 != null && length > bytes.Length)
            {
                for (int i = 0; i < bytes.Length; i++) utf8[i] = bytes[i];
                utf8[bytes.Length] = 0;
            }
            return bytes.Length;
        }
        catch { return 0; }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Nav3DAddRing(float x, float y, float z, float radius, float thickness, uint argb) => Mark(v => v.Ring(At(x, y, z), radius, thickness, thickness, argb));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Nav3DAddRingEx(float x, float y, float z, float radius, float thickness, float height, uint argb) =>
        Mark(v => v.Ring(At(x, y, z), radius, thickness, height, argb));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Nav3DAddLine(float x1, float y1, float z1, float x2, float y2, float z2, float thickness, uint argb) =>
        Mark(v => v.Line(At(x1, y1, z1), At(x2, y2, z2), thickness, argb));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Nav3DAddTriangle(float x1, float y1, float z1, float x2, float y2, float z2, float x3, float y3, float z3, uint argb) =>
        Mark(v => v.Triangle(At(x1, y1, z1), At(x2, y2, z2), At(x3, y3, z3), argb));
}
