using System.Runtime.InteropServices;

namespace RynthCore.Engine.Plugins;

/// <summary>
/// v71 <c>UiGetInfo</c> result. Pack 4, 480 bytes in format 1; later versions only append.
/// Mirrored by RynthCore.PluginSdk (UiInfoNative in RynthCoreApiNative.cs).
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal unsafe struct UiInfoNative
{
    /// <summary>In: the caller's sizeof. Out: bytes written.</summary>
    public uint Size;
    /// <summary>bit0 ImGui available, bit1 in world, bit2 pop-outs available.</summary>
    public uint Flags;
    /// <summary>Highest display-list format the engine replays.</summary>
    public ushort MaxFormatVersion;
    /// <summary>The ops replayed within MaxFormatVersion: 2 = + Image, ImageButton, InputInt, InputFloat,
    /// DragInt, DragFloat (2026-09-30). 0 on older engines (the field was reserved) = Phase 1 ops only.</summary>
    public ushort OpLevel;
    public uint MaxOpsPerWindow;
    public uint MaxBytesPerWindow;
    public uint MaxWindowsPerOwner;
    public uint MaxBytesPerSubmit;
    public float DisplayWidth;
    public float DisplayHeight;
    public float UiScale;
    public float TextLineHeight;
    public float FrameHeight;
    public float ItemSpacingX;
    public float ItemSpacingY;
    public float FramePaddingX;
    public float FramePaddingY;
    /// <summary>Default font advance of ' '..'~' (95), pixels at UiScale.</summary>
    public fixed float AsciiAdvance[95];
    public uint FrameCounter;
    public fixed uint Reserved[8];
}
