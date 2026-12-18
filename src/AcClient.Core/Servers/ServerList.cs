using System.Xml.Linq;

namespace AcClient.Core.Servers;

/// <summary>
/// One server from the community server list (acresources/serverslist format: Servers.xml), or one
/// the player added by hand. <see cref="Key"/> (host:port, lower case) identifies it for favourites.
/// </summary>
public sealed record ServerEntry(
    string Name,
    string Host,
    int Port,
    string Description = "",
    string Emulator = "",
    string Type = "",
    string Status = "",
    string Website = "",
    string Discord = "",
    string Id = "",
    bool IsCustom = false)
{
    public string Key => KeyOf(Host, Port);
    public string Address => $"{Host}:{Port}";
    public bool IsPvP => Type.Equals("PvP", StringComparison.OrdinalIgnoreCase);

    public static string KeyOf(string host, int port) => $"{host.Trim().ToLowerInvariant()}:{port}";
}

/// <summary>Reads the community server list (an &lt;ArrayOfServerItem&gt; of &lt;ServerItem&gt; elements).</summary>
public static class ServerList
{
    /// <summary>Where the list is published (raw Servers.xml on the repository's default branch).</summary>
    public const string SourceUrl = "https://raw.githubusercontent.com/nestea2004/AC-Severlists/master/Servers.xml";

    /// <summary>
    /// Parses Servers.xml. Entries without a host or a valid port are skipped, as are duplicates
    /// of the same address; the result is sorted by name. Throws if the text is not XML.
    /// </summary>
    public static IReadOnlyList<ServerEntry> Parse(string xml)
    {
        var doc = XDocument.Parse(xml);
        var seen = new HashSet<string>();
        var list = new List<ServerEntry>();
        foreach (var item in doc.Descendants().Where(e => e.Name.LocalName == "ServerItem"))
        {
            string Field(string name) => item.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() ?? "";
            string host = Field("server_host");
            if (host == "" || !int.TryParse(Field("server_port"), out int port) || port is <= 0 or > 65535) continue;
            var entry = new ServerEntry(
                Name: Field("name") is { Length: > 0 } n ? n : host,
                Host: host,
                Port: port,
                Description: Field("description"),
                Emulator: Field("emu"),
                Type: Field("type"),
                Status: Field("status"),
                Website: Field("website_url"),
                Discord: Field("discord_url"),
                Id: Field("id"));
            if (seen.Add(entry.Key)) list.Add(entry);
        }
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    /// <summary>A link from the list as something a browser can open ("gdleac.com" gets https://), or "" if it isn't one.</summary>
    public static string LinkFor(string value)
    {
        value = value.Trim();
        if (value == "" || value.Contains(' ')) return "";
        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return Uri.TryCreate(value, UriKind.Absolute, out _) ? value : "";
        return value.Contains('.') && Uri.TryCreate("https://" + value, UriKind.Absolute, out var u) ? u.ToString() : "";
    }
}

/// <summary>
/// The player's favourite servers: listed servers they starred (by address) and servers they
/// added by hand. Stored as plain lines so the client can keep it in its settings file.
/// </summary>
public sealed class ServerFavorites
{
    private readonly List<string> _starred = new();
    private readonly List<ServerEntry> _custom = new();

    public IReadOnlyList<ServerEntry> Custom => _custom;

    public bool IsFavorite(ServerEntry server) => server.IsCustom ? _custom.Any(c => c.Key == server.Key) : _starred.Contains(server.Key);

    /// <summary>Stars or unstars a listed server; a custom one is removed when unstarred.</summary>
    public bool Toggle(ServerEntry server)
    {
        if (server.IsCustom)
        {
            _custom.RemoveAll(c => c.Key == server.Key);
            return false;
        }
        if (_starred.Remove(server.Key)) return false;
        _starred.Add(server.Key);
        return true;
    }

    /// <summary>Adds (or renames) a hand-entered server. False if the host or port is unusable.</summary>
    public bool AddCustom(string name, string host, int port, string type = "")
    {
        host = host.Trim();
        if (host == "" || host.Contains(' ') || port is <= 0 or > 65535) return false;
        type = type.Trim() is "PvE" or "PvP" ? type.Trim() : "";
        var entry = new ServerEntry(name.Trim() is { Length: > 0 } n ? n : host, host, port, Type: type, IsCustom: true);
        _custom.RemoveAll(c => c.Key == entry.Key);
        _custom.Add(entry);
        return true;
    }

    /// <summary>The favourites in display order: custom servers, then starred ones found in <paramref name="listed"/>
    /// (starred servers no longer on the list still show, by address).</summary>
    public IReadOnlyList<ServerEntry> Resolve(IReadOnlyList<ServerEntry> listed)
    {
        var byKey = listed.GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.First());
        var result = new List<ServerEntry>(_custom);
        foreach (string key in _starred)
        {
            if (byKey.TryGetValue(key, out var s)) result.Add(s);
            else if (Split(key) is { } hp) result.Add(new ServerEntry(key, hp.Host, hp.Port));
        }
        return result;
    }

    /// <summary>One line per favourite: "star|host:port" or "custom|name|host:port|type".</summary>
    public string[] Save() =>
        _custom.Select(c => $"custom|{c.Name.Replace('|', '/')}|{c.Key}|{c.Type}")
            .Concat(_starred.Select(k => $"star|{k}")).ToArray();

    public static ServerFavorites Load(IEnumerable<string>? lines)
    {
        var f = new ServerFavorites();
        foreach (var line in lines ?? [])
        {
            var parts = line.Split('|');
            if (parts is ["star", var key] && Split(key) is not null && !f._starred.Contains(key)) f._starred.Add(key);
            else if (parts is ["custom", var name, var address, ..] && Split(address) is { } hp)
                f.AddCustom(name, hp.Host, hp.Port, parts.Length > 3 ? parts[3] : "");
        }
        return f;
    }

    private static (string Host, int Port)? Split(string key)
    {
        int colon = key.LastIndexOf(':');
        return colon > 0 && int.TryParse(key[(colon + 1)..], out int port) ? (key[..colon], port) : null;
    }
}
