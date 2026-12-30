using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;

namespace AcClient.Core.Plugins.Rynth;

/// <summary>
/// The one game server a server plugin (RynthColdeve, RynthILT) is for, from the manifest in its DLL. Such a
/// plugin runs only where the address connected to, or the name the server gives itself, is one of these.
/// </summary>
public sealed record RynthServer(string Id, string Name, IReadOnlyList<string> Hosts, IReadOnlyList<string> WorldNames)
{
    /// <summary>The server in a plugin's manifest; null for a plugin for every server (or a file that can't be read).</summary>
    public static RynthServer? Of(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var pe = new PEReader(file);
            return Manifest(pe) is { } json ? Parse(json) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException or JsonException or ArgumentException or InvalidOperationException) { return null; }
    }

    internal static RynthServer? Parse(ReadOnlyMemory<byte> json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("server", out var s) || s.ValueKind != JsonValueKind.Object) return null;
        string Text(string name) => s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        string[] List(string name) => s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!.Trim()).Where(t => t.Length > 0).ToArray() : [];
        string id = Text("id");
        return id.Length == 0 ? null : new RynthServer(id, Text("name") is { Length: > 0 } name ? name : id, List("hosts"), List("worldNames"));
    }

    // The manifest is a Windows resource: type 10 (RCDATA), named RYNTH_PLUGIN_MANIFEST, any language.
    private static byte[]? Manifest(PEReader pe)
    {
        var where = pe.PEHeaders.PEHeader?.ResourceTableDirectory ?? default;
        if (where.Size == 0) return null;
        var section = pe.GetSectionData(where.RelativeVirtualAddress).GetContent();
        byte[] data = System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsArray(section)!;
        int U16(int at) => BitConverter.ToUInt16(data, at);
        uint U32(int at) => BitConverter.ToUInt32(data, at);
        // An entry of the directory at this offset: where it leads, without the "is a directory" bit.
        int? Entry(int directory, Func<uint, bool> wanted)
        {
            int count = U16(directory + 12) + U16(directory + 14);
            for (int i = 0; i < count; i++)
                if (wanted(U32(directory + 16 + i * 8))) return (int)(U32(directory + 20 + i * 8) & 0x7FFFFFFF);
            return null;
        }
        bool Named(uint name)
        {
            if ((name & 0x80000000) == 0) return false;
            int at = (int)(name & 0x7FFFFFFF);
            return Encoding.Unicode.GetString(data, at + 2, U16(at) * 2) == "RYNTH_PLUGIN_MANIFEST";
        }
        if (Entry(0, id => id == 10) is not { } type || Entry(type, Named) is not { } name || Entry(name, _ => true) is not { } leaf) return null;
        int from = (int)U32(leaf) - where.RelativeVirtualAddress, size = (int)U32(leaf + 4);
        return data.AsSpan(from, size).ToArray();
    }

    /// <summary>True on this server: its address (or one under it), or a name it goes by.</summary>
    public bool Is(string? host, string? world) => Host(host) || (world?.Trim() is { Length: > 0 } w && WorldNames.Any(n => Like(w, n)));

    private bool Host(string? host)
    {
        if (host?.Trim().TrimEnd('.') is not { Length: > 0 } h) return false;
        foreach (string name in Hosts)
        {
            string n = name.TrimEnd('.');
            if (Like(h, n) || (!System.Net.IPAddress.TryParse(n, out _) && !n.Contains('*') && h.EndsWith("." + n, StringComparison.OrdinalIgnoreCase))) return true;
        }
        return false;
    }

    private static bool Like(string text, string pattern) => pattern.Contains('*')
        ? System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, text) : text.Equals(pattern, StringComparison.OrdinalIgnoreCase);

    /// <summary>What RynthCore's GetServerStateJson answers: the servers known, and the one this is.</summary>
    internal static string StateJson(IEnumerable<RynthServer> known, RynthServer? active, string owner, string host, string world)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("schema", 1);
            w.WriteNumber("revision", active is null ? 1 : 2);
            w.WriteString("host", host);
            w.WriteString("world", world);
            w.WriteString("pick", "auto");
            w.WriteString("active", active?.Id ?? "");
            w.WriteString("activeName", active?.Name ?? "");
            w.WriteString("activePlugin", owner);
            w.WriteStartArray("servers");
            foreach (var s in known)
            {
                bool on = s.Id == active?.Id;
                w.WriteStartObject();
                w.WriteString("id", s.Id);
                w.WriteString("name", s.Name);
                w.WriteBoolean("active", on);
                w.WriteBoolean("detected", on);
                w.WriteString("force", "auto");
                w.WriteBoolean("builtIn", false);
                w.WriteString("plugin", on ? owner : "");
                w.WriteString("reason", on ? Reason : "");
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private const string Reason = "You are connected to it";

    /// <summary>RynthCore's "servermenu" notice to a server's plugin: which of the servers this is. ASCII.</summary>
    internal static string Notice(IEnumerable<RynthServer> known, RynthServer? active)
    {
        var text = new StringBuilder();
        foreach (var s in known)
        {
            char on = s.Id == active?.Id ? '1' : '0';
            text.Append($"V\t{Plain(s.Id)}\t{Plain(s.Name)}\t{on}\tauto\t{on}\t{(on == '1' ? Reason : "")}\n");
        }
        return text.ToString();
    }

    private static string Plain(string text) => string.Concat(text.Select(c => c < ' ' ? ' ' : c < 128 ? c : '?'));
}
