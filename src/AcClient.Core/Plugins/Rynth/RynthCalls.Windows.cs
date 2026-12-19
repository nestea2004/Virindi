using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AcClient.Core.Plugins.Rynth;

// For plugins that draw their windows with ImGui themselves.
internal static unsafe partial class RynthCalls
{
    private static void Windows(ref RynthApiTable t)
    {
        t.GetUiColorFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, uint>)&GetUiColor;
        t.GetUiFontFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, IntPtr>)&GetUiFont;
        t.SetPanelOpenFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, int, int>)&SetPanelOpen;
        t.PanelDragWithLastItemFn = (IntPtr)(delegate* unmanaged[Cdecl]<void>)&PanelDrag;
        t.SetPanelPopOutFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, int, int>)&SetPanelPopOut;
        t.PanelTextSizeFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, int, int>)&PanelTextSize;
        t.PanelScaleFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, int, int>)&PanelScale;
        t.RenderSettingsDrawerFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, float, float, int, float>)&RenderSettingsDrawer;
        t.GetIconTextureFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, uint, IntPtr>)&GetIconTexture;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint GetUiColor(int token) => Ask(0u, g => g.Windows?.Colour(token) ?? 0);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr GetUiFont(int token) => Ask(IntPtr.Zero, g => g.Windows?.Font(token) ?? IntPtr.Zero);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SetPanelOpen(byte* panel, int mode) => Ask(-1, g => g.Windows?.Open(panel, mode) ?? -1);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PanelDrag() => Ask(g => { g.Windows?.Drag(); return true; });
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SetPanelPopOut(byte* panel, int mode) => Ask(-1, g => g.Windows?.PopOut(panel, mode) ?? -1);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int PanelTextSize(byte* panel, int delta) => Ask(-1, g => g.Windows?.TextSize(panel, delta) ?? -1);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static float RenderSettingsDrawer(byte* key, float width, float room, int flags) => Ask(-1f, g => g.Windows?.Drawer(key, width, room, flags) ?? -1f);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int PanelScale(byte* panel, int percent) => Ask(-1, g => g.Windows?.Scale(panel, percent) ?? -1);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr GetIconTexture(int kind, uint id) => Ask(IntPtr.Zero, g => id == 0 ? IntPtr.Zero : g.Windows?.Picture(kind, id) ?? IntPtr.Zero);
}
