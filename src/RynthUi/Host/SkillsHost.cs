// What RynthCore's Skills panel (ImGui/Panels/SkillsFace*.cs, as copied) needs beside it in Virindi: the
// portal dat's skill and XP tables from Virindi's dats, RynthILT's progression commands, and stand-ins for
// Aelrynth's skill mastery (only drawn on Aelrynth, which Virindi doesn't tell apart).
using System;
using System.Collections.Generic;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.Compatibility
{
    /// <summary>The portal dat, as far as the Skills panel reads it: whole files by id, from Virindi's dats.</summary>
    internal sealed class AcDatFile : IDisposable
    {
        public static string? FindPortalDat() => RynthUi.PortalFile != null ? "client_portal.dat" : null;

        public static AcDatFile? Open(string path, out string why)
        {
            why = RynthUi.PortalFile != null ? "" : "Virindi's dats aren't open";
            return RynthUi.PortalFile != null ? new AcDatFile() : null;
        }

        public byte[]? Read(uint fileId, int maxBytes) => RynthUi.PortalFile?.Invoke(fileId) is { } b && b.Length <= maxBytes ? b : null;

        public void Dispose() { }
    }

    /// <summary>One trained skill's mastery, as Aelrynth's /mastery-data sends it.</summary>
    internal sealed class MasterySkill
    {
        public int Id;
        public string Key = "", Name = "", Points = "";
        public bool Specialized, Ceiling, Locked;
        public long Base, Current, Next;
        public int Ranks, Bonus, Afford;
    }

    /// <summary>One /mastery-data reply.</summary>
    internal sealed class MasteryData
    {
        public bool Ok, Enabled, RequireCap;
        public string Why = "";
        public long Radiance;
        public int PerPoint = 1, CeilingPoints;
        public Dictionary<int, MasterySkill> Skills = new();
    }

    internal sealed class MasterySnapshot
    {
        public required MasteryData Data { get; init; }
        public required int Version { get; init; }
        public required long ReceivedMs { get; init; }
        public required long EarnedAtReceipt { get; init; }
    }

    /// <summary>Aelrynth's skill mastery: never asked for in Virindi.</summary>
    internal static class MasteryFeed
    {
        public static MasterySnapshot? Snapshot => null;
        public static bool Unsupported => true;
        public static bool NoChatHook => true;
        public static void PanelOpened() { }
        public static bool QueueRaise(MasterySkill skill, int count, out string why) { why = "Skill mastery is Aelrynth's, and not in Virindi."; return false; }
        public static long EstimateRadiance(MasterySnapshot s) => 0;
    }

    internal static class ServerInfo
    {
        public static bool IsAelrynth => false;
    }
}

namespace RynthCore.Engine.UI.Data
{
    /// <summary>The Progression tab's commands: RynthILT's "prog ...", else an older RynthAi's.</summary>
    internal static unsafe class IltCommands
    {
        public static void Progression(string value)
        {
            var command = (delegate* unmanaged[Cdecl]<IntPtr, void>)(RynthUi.Export?.Invoke("RynthILT", "RynthILTCommand") ?? IntPtr.Zero);
            if (command == null) { RynthAiCommands.ApplyRemoteCommand("prog", value); return; }
            IntPtr text = System.Runtime.InteropServices.Marshal.StringToCoTaskMemUTF8("prog " + value);
            try { command(text); }
            finally { System.Runtime.InteropServices.Marshal.FreeCoTaskMem(text); }
        }
    }
}
