using System.Runtime.InteropServices;
using System.Text.Json;
using AcClient.Core.Automation.Nav;

namespace Virindi.Automation;

/// <summary>
/// LifeTank's traveller: RynthNav's Go, through the plugin's own exports (RynthNavCommand for
/// "/rnav go …" and "/rnav stop", RynthNavGetStatusJsonUtf8 for how the trip stands). Called on
/// the game thread, which is also where the plugins tick and RynthUi polls, so the status
/// export's buffer (freed on its next call) is copied before anything else can call it.
/// </summary>
public sealed unsafe class RynthNavTravel : ITravel
{
    private const string Plugin = "RynthNav";
    private TravelReport? _report;
    private ulong _readAt;

    private static IntPtr Export(string name) => RynthCore.Engine.RynthUi.Export?.Invoke(Plugin, name) ?? IntPtr.Zero;

    public bool Available => Export("RynthNavCommand") != IntPtr.Zero && Export("RynthNavGetStatusJsonUtf8") != IntPtr.Zero;

    public void Go(string place) => Command("go " + place);

    public void Stop() => Command("stop");

    public TravelReport? Report
    {
        get
        {
            ulong now = Godot.Time.GetTicksMsec();
            if (_report is null || now - _readAt >= 200) { _report = Read(); _readAt = now; }
            return _report;
        }
    }

    private static void Command(string text)
    {
        var command = (delegate* unmanaged[Cdecl]<IntPtr, void>)Export("RynthNavCommand");
        if (command == null) return;
        IntPtr p = Marshal.StringToCoTaskMemUTF8(text);
        try { command(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    private static TravelReport? Read()
    {
        var get = (delegate* unmanaged[Cdecl]<IntPtr>)Export("RynthNavGetStatusJsonUtf8");
        if (get == null) return null;
        IntPtr ptr = get();
        string? json = ptr == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(ptr);
        return json is null ? null : Parse(json);
    }

    /// <summary>"goto" (0 or 1) and "go":{"line":…} from RynthNav's status.</summary>
    public static TravelReport? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            bool active = r.TryGetProperty("goto", out var g) && (g.ValueKind == JsonValueKind.Number ? g.GetInt32() != 0 : g.ValueKind == JsonValueKind.True);
            string line = r.TryGetProperty("go", out var go) && go.ValueKind == JsonValueKind.Object && go.TryGetProperty("line", out var l)
                ? l.GetString() ?? "" : r.TryGetProperty("status", out var st) ? st.GetString() ?? "" : "";
            return new TravelReport(active, line);
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }
}
