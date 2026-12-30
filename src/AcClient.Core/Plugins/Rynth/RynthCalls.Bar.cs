using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Plugins.Rynth;

// What an item bar and an appraisal window need (RynthDefective): the game's shortcut slots, its panels,
// things dragged out of the pack, what the player picked, and everything known of an object at once.
internal static unsafe partial class RynthCalls
{
    private static void Bar(ref RynthApiTable t)
    {
        t.GetShortcutsFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, uint*, int, int>)&GetShortcuts;
        t.ShortcutActionFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, int, uint, int>)&ShortcutAction;
        t.GetActionKeysFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, byte*, int, int>)&GetActionKeys;
        t.AcPanelFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, int, int>)&AcPanel;
        t.DropTargetFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, float, float, float, float, int, int*, uint>)&DropTarget;
        t.GetPlayerPickFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, uint*, int>)&GetPlayerPick;
        t.GetCreatureAttributesFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, uint*, int>)&GetCreatureAttributes;
        t.GetObjectPropertiesFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, byte*, int, int>)&GetObjectProperties;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetShortcuts(uint* objects, uint* spells, int max) => Ask(0, g =>
    {
        if (g.Shortcuts?.Invoke() is not { } slots || objects == null || spells == null || g.Host.PlayerGuid is null) return 0;
        for (int i = 0; i < Math.Min(max, Shortcuts.Count); i++)
        {
            var slot = slots[i];
            objects[i] = slot?.ObjectId ?? 0;
            spells[i] = slot is { ObjectId: 0 } spell ? spell.SpellId : 0u;
        }
        return Shortcuts.Count;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ShortcutAction(int op, int slot, uint item) => Ask(g =>
    {
        if (g.Shortcut is not { } act || op is < 0 or > 2 || slot is < 0 or >= Shortcuts.Count || (op == 1 && g.Host.Find(item) is null)) return false;
        g.Post(() => act(op, slot, item));
        return true;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetActionKeys(byte* action, byte* text, int length)
    {
        string? name = Marshal.PtrToStringUTF8((IntPtr)action);
        return Ask(0, g =>
        {
            byte[] keys = Encoding.UTF8.GetBytes(name is null ? "" : g.Keys?.Invoke(name) ?? "");
            if (text == null || length <= keys.Length) return 0;
            keys.CopyTo(new Span<byte>(text, length));
            text[keys.Length] = 0;
            return keys.Length;
        });
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int AcPanel(int panel, int op) => Ask(-1, g =>
    {
        if (g.Panel is not { } act) return -1;
        if (op == 0) return act(panel, 0);
        if (act(panel, 0) < 0) return -1;
        g.Post(() => act(panel, op));
        return 1;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint DropTarget(byte* window, float left, float top, float right, float bottom, int accepting, int* dragging)
    {
        string? name = Marshal.PtrToStringUTF8((IntPtr)window);
        return Ask(0u, g =>
        {
            if (name is null || g.Windows is not { } windows) return 0u;
            uint item = windows.Dropped(name, left, top, right, bottom, accepting != 0, out bool drag);
            if (dragging != null) *dragging = drag ? 1 : 0;
            return item;
        });
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetPlayerPick(uint* id, uint* kind) => Ask(0, g =>
    {
        var (count, what, how) = g.LastPick;
        Put(id, what);
        Put(kind, how);
        return count;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetCreatureAttributes(uint id, uint* values, uint* enchanted) => Ask(g =>
    {
        if (values == null || g.Host.LootAppraisal(id)?.Creature?.Attributes is not { Length: >= 6 } a) return false;
        for (int i = 0; i < 6; i++) values[i] = a[i];
        return Put(enchanted, 0u); // which of them a spell raised isn't kept
    });

    // The record its SDK reads (ObjectPropertyTypes.cs): "RPD1", a version, flags, the last appraisal's time,
    // a count, then a kind, a key and a value each. The answer is its size; written only when it fits.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectProperties(uint id, byte* record, int length) => Ask(0, g =>
    {
        if (g.Host.Find(id) is not { } o) return 0;
        var appraisal = g.Host.LootAppraisal(id);
        bool me = id == g.Host.PlayerGuid;
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        int count = 0;
        void Entry(byte kind, uint key) { w.Write(kind); w.Write(key); count++; }
        w.Write(0x31445052u);
        w.Write((ushort)1);
        w.Write((ushort)((appraisal is null ? 0 : 1) | (me ? 8 : 0) | 0x10));
        w.Write(g.Acts?.AppraisedAt(id) ?? 0L);
        w.Write(0u);
        // What the game shows of an object without an appraisal comes first and wins.
        uint[] shown = [1, 5, 6, 7, 9, 10, 11, 12, 18, 19, 91, 92, 131];
        foreach (uint key in shown.Union(appraisal?.Ints.Keys ?? Enumerable.Empty<uint>()))
            if (Int(g, id, key) is { } v) { Entry(0, key); w.Write(v); }
        foreach (var (key, v) in appraisal?.Int64s ?? []) { Entry(1, key); w.Write(v); }
        foreach (var (key, v) in appraisal?.Bools ?? []) { Entry(2, key); w.Write((byte)(v ? 1 : 0)); }
        foreach (var (key, v) in appraisal?.Floats ?? []) { Entry(3, key); w.Write(v); }
        foreach (var (key, v) in (appraisal?.Strings ?? []).Where(s => s.Key != Prop.Str.Name).Append(new(Prop.Str.Name, o.Name)))
        {
            byte[] text = Encoding.UTF8.GetBytes(v);
            if (text.Length > ushort.MaxValue) continue;
            Entry(4, key);
            w.Write((ushort)text.Length);
            w.Write(text);
        }
        foreach (var (key, v) in (appraisal?.DataIds ?? []).Where(d => d.Key != 8).Append(new(8, o.Details.IconId))) { Entry(5, key); w.Write(v); }
        foreach (var (key, v) in new[] { (2u, o.ContainerId), (3u, o.WielderId) }) if (v != 0) { Entry(6, key); w.Write(v); }
        foreach (uint spell in appraisal?.Spells ?? []) Entry(7, spell);
        w.Flush();
        byte[] all = stream.ToArray();
        BitConverter.TryWriteBytes(all.AsSpan(16), count);
        if (record != null && all.Length <= length) all.CopyTo(new Span<byte>(record, length));
        return all.Length;
    });
}
