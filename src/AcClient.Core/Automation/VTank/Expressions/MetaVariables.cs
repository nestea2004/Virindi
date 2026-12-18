using System.Text.Json;
using System.Text.Json.Nodes;

namespace AcClient.Core.Automation.VTank.Expressions;

/// <summary>
/// The three kinds of meta variables: <c>$name</c> / getvar (memory, gone when the client closes),
/// <c>@name</c> / getpvar (kept per character) and <c>&amp;name</c> / getgvar (kept per server, shared by
/// every character there). Names ignore case. A variable never set reads as 0.
/// </summary>
public sealed class MetaVariables
{
    public MetaVariables(IMetaVariableStore? persistent = null, IMetaVariableStore? global = null)
    {
        Memory = new MetaVariableScope(null);
        Persistent = new MetaVariableScope(persistent);
        Global = new MetaVariableScope(global);
    }

    public MetaVariableScope Memory { get; }
    public MetaVariableScope Persistent { get; }
    public MetaVariableScope Global { get; }

    /// <summary>The scope a variable sigil names: '$' memory, '@' persistent, '&amp;' global.</summary>
    public MetaVariableScope Scope(char sigil) => sigil switch
    {
        '@' => Persistent,
        '&' => Global,
        _ => Memory,
    };
}

/// <summary>One kind of variable. Thread-safe; writes go to the store (if any) straight away.</summary>
public sealed class MetaVariableScope
{
    private readonly Dictionary<string, object> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly IMetaVariableStore? _store;
    private readonly object _lock = new();

    internal MetaVariableScope(IMetaVariableStore? store)
    {
        _store = store;
        if (store?.Load() is { } saved)
            foreach (var (name, json) in saved)
                if (MetaValueJson.Decode(json) is { } v) _values[name] = v;
    }

    public bool Has(string name) { lock (_lock) return _values.ContainsKey(name); }

    public object Get(string name) { lock (_lock) return _values.TryGetValue(name, out var v) ? v : MetaValue.Zero; }

    public void Set(string name, object value)
    {
        lock (_lock) { _values[name] = MetaValue.From(value); Save(); }
    }

    /// <summary>Creates the variable as 0 if it is missing. True if it was already there.</summary>
    public bool Touch(string name)
    {
        lock (_lock)
        {
            if (_values.ContainsKey(name)) return true;
            _values[name] = MetaValue.Zero;
            Save();
            return false;
        }
    }

    public bool Clear(string name)
    {
        lock (_lock)
        {
            if (!_values.Remove(name)) return false;
            Save();
            return true;
        }
    }

    public void ClearAll()
    {
        lock (_lock) { _values.Clear(); Save(); }
    }

    public IReadOnlyDictionary<string, object> Snapshot() { lock (_lock) return new Dictionary<string, object>(_values, StringComparer.OrdinalIgnoreCase); }

    private void Save()
    {
        if (_store is null) return;
        var encoded = new Dictionary<string, string>();
        foreach (var (k, v) in _values) if (MetaValueJson.Encode(v) is { } json) encoded[k] = json;
        _store.Save(encoded);
    }
}

/// <summary>Where kept variables live between sessions: name to encoded value (<see cref="MetaValueJson"/>).</summary>
public interface IMetaVariableStore
{
    IReadOnlyDictionary<string, string>? Load();
    void Save(IReadOnlyDictionary<string, string> values);
}

/// <summary>Kept variables in one JSON file. <see cref="ForCharacter"/> and <see cref="ForServer"/> name the usual files.</summary>
public sealed class JsonFileMetaVariableStore(string path) : IMetaVariableStore
{
    public string Path { get; } = path;

    public static JsonFileMetaVariableStore ForCharacter(string folder, string server, string character) =>
        new(System.IO.Path.Combine(folder, "metavars", Safe(server), Safe(character) + ".json"));

    public static JsonFileMetaVariableStore ForServer(string folder, string server) =>
        new(System.IO.Path.Combine(folder, "metavars", Safe(server), "_global.json"));

    private static string Safe(string name)
    {
        var bad = System.IO.Path.GetInvalidFileNameChars();
        var s = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim();
        return s.Length == 0 ? "_" : s;
    }

    public IReadOnlyDictionary<string, string>? Load()
    {
        try
        {
            if (!File.Exists(Path)) return null;
            var obj = JsonNode.Parse(File.ReadAllText(Path)) as JsonObject;
            return obj?.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value!.ToJsonString());
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public void Save(IReadOnlyDictionary<string, string> values)
    {
        try
        {
            var obj = new JsonObject();
            foreach (var (k, v) in values) obj[k] = JsonNode.Parse(v);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            var tmp = Path + ".tmp";
            File.WriteAllText(tmp, obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, Path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>
/// Values as JSON for keeping: numbers and text as themselves, lists as arrays, dictionaries as
/// {"$dict":{...}}, objects as {"$object":id}, coordinates as {"$coords":[ns,ew,z]}. Stopwatches are not kept.
/// </summary>
public static class MetaValueJson
{
    public static string? Encode(object value) => ToNode(value)?.ToJsonString();

    public static object? Decode(string json)
    {
        try { return FromNode(JsonNode.Parse(json)); }
        catch (JsonException) { return null; }
    }

    private static JsonNode? ToNode(object value) => value switch
    {
        double d => double.IsFinite(d) ? JsonValue.Create(d) : JsonValue.Create(MetaValue.FormatNumber(d)),
        string s => JsonValue.Create(s),
        MetaList l => new JsonArray(l.Items.Select(ToNode).Where(n => n is not null).ToArray()),
        MetaDict dict => new JsonObject { ["$dict"] = new JsonObject(dict.Items.Select(kv => new KeyValuePair<string, JsonNode?>(kv.Key, ToNode(kv.Value)))) },
        MetaObject o => new JsonObject { ["$object"] = o.Id },
        MetaCoordinates c => new JsonObject { ["$coords"] = new JsonArray(c.NorthSouth, c.EastWest, c.Z) },
        _ => null,
    };

    private static object? FromNode(JsonNode? node)
    {
        switch (node)
        {
            case null: return null;
            case JsonArray a: return new MetaList(a.Select(FromNode).Where(v => v is not null)!);
            case JsonObject o:
                if (o["$dict"] is JsonObject d)
                {
                    var dict = new MetaDict();
                    foreach (var (k, v) in d) if (FromNode(v) is { } val) dict.Items[k] = val;
                    return dict;
                }
                if (o["$object"] is JsonValue id) return new MetaObject(id.GetValue<uint>());
                if (o["$coords"] is JsonArray c && c.Count == 3)
                    return new MetaCoordinates(c[0]!.GetValue<double>(), c[1]!.GetValue<double>(), c[2]!.GetValue<double>());
                return null;
            case JsonValue v:
                if (v.TryGetValue(out double num)) return num;
                if (v.TryGetValue(out string? s)) return s;
                if (v.TryGetValue(out bool b)) return MetaValue.Bool(b);
                return null;
            default: return null;
        }
    }
}
