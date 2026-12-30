using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace AcClient.Core.Plugins.Rynth;

/// <summary>
/// A RynthSuite plugin DLL loaded into this process. The plugins are written as native DLLs with C
/// exports; built as ordinary .NET assemblies they keep those methods, marked
/// [UnmanagedCallersOnly(EntryPoint = "...")], and are found by that name. Each plugin gets its own load
/// context, with its own copies of its libraries.
/// </summary>
public sealed class RynthPluginFile
{
    private readonly Dictionary<string, IntPtr> _exports = new(StringComparer.Ordinal);
    private readonly Context _context;
    private volatile bool _gone;

    /// <summary>Done once the plugin's code is compiled, in the background (see <see cref="WarmUp"/>).</summary>
    public Task Warm { get; }

    private RynthPluginFile(Context context, Assembly assembly)
    {
        _context = context;
        foreach (var type in assembly.GetTypes())
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
                if (m.GetCustomAttribute<UnmanagedCallersOnlyAttribute>()?.EntryPoint is { Length: > 0 } entry)
                    _exports[entry] = m.MethodHandle.GetFunctionPointer();
        Warm = WarmUp.Enabled ? Prepare(assembly) : Task.CompletedTask;
    }

    private async Task Prepare(Assembly assembly)
    {
        await WarmUp.Compile([assembly], () => _gone).ConfigureAwait(false);
        await Task.Run(() => PrepareJson(assembly)).ConfigureAwait(false);
    }

    // A plugin reads its settings as it logs in, and .NET compiles the JSON code for each type in them on
    // first use: most of RynthAi's login. Working out the types' metadata does that ahead of time; it reads
    // no file and makes none of the plugin's own objects.
    private void PrepareJson(Assembly assembly)
    {
        try
        {
            foreach (var type in assembly.GetTypes().Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(JsonSerializerContext))))
            {
                if (type.GetProperty("Default", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not JsonSerializerContext context) continue;
                foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (_gone) return;
                    if (typeof(JsonTypeInfo).IsAssignableFrom(p.PropertyType)) (p.GetValue(context) as JsonTypeInfo)?.MakeReadOnly();
                }
            }
        }
        catch (Exception) { /* it only saves time: whatever is left is worked out when it is used */ }
    }

    /// <summary>The function with this export name, or zero when the plugin doesn't have it.</summary>
    public IntPtr Export(string name) => _exports.GetValueOrDefault(name);

    /// <summary>Why this file can't run here, in words for the player; null when it can.</summary>
    public static string? WhyNot(string path)
    {
        try
        {
            using var file = Open(path);
            using var pe = new PEReader(file);
            if (!pe.HasMetadata || pe.PEHeaders.CorHeader is not { } cor)
                return "it is the build for the original client; Virindi needs the 64-bit .NET build";
            bool x86 = pe.PEHeaders.CoffHeader.Machine == Machine.I386 && (cor.Flags & CorFlags.Requires32Bit) != 0;
            if (x86) return "it is a 32-bit build; Virindi needs the 64-bit .NET build";
            // RynthAi as published reads the original client's memory at fixed addresses, which is a crash here.
            return Path.GetFileNameWithoutExtension(path).EndsWith(".RynthAi", StringComparison.OrdinalIgnoreCase) && !Defines(pe.GetMetadataReader(), "HostWorld")
                ? "it reads the original client's memory directly, which would crash Virindi; it needs the build with Virindi's patch" : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return "the file can't be read: " + e.Message;
        }
    }

    private static bool Defines(MetadataReader meta, string type) =>
        meta.TypeDefinitions.Any(t => meta.StringComparer.Equals(meta.GetTypeDefinition(t).Name, type));

    // Files read ahead of time, with their code compiling: each is handed out once, since a plugin keeps state.
    private static readonly Dictionary<string, (DateTime Written, RynthPluginFile File)> Ahead = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reads the plugins of a folder and compiles their code in the background, before anyone enters the
    /// world, so that <see cref="Load"/> finds them ready. Runs none of it. Any thread.
    /// </summary>
    public static Task Prepare(string folder) => Task.Run(() =>
    {
        foreach (string file in RynthPlugins.FilesIn(folder))
        {
            string path = Path.GetFullPath(file);
            try
            {
                lock (Ahead)
                {
                    if (Ahead.TryGetValue(path, out var known) && known.Written == File.GetLastWriteTimeUtc(path)) continue;
                    if (WhyNot(path) is not null || RynthServer.Of(path) is not null) continue; // which server isn't known yet
                    if (known.File is { } old) old.Unload();
                    Ahead[path] = (File.GetLastWriteTimeUtc(path), Read(path));
                }
            }
            catch (Exception) { /* loading it for real says what is wrong with it */ }
        }
    });

    public static RynthPluginFile Load(string path)
    {
        lock (Ahead)
            if (Ahead.Remove(Path.GetFullPath(path), out var ready))
            {
                if (ready.Written == File.GetLastWriteTimeUtc(path)) return ready.File;
                ready.File.Unload(); // replaced since
            }
        return Read(path);
    }

    private static RynthPluginFile Read(string path)
    {
        var context = new Context(Path.GetFileNameWithoutExtension(path), Path.GetDirectoryName(Path.GetFullPath(path))!);
        return new RynthPluginFile(context, context.Read(path));
    }

    /// <summary>Lets go of the plugin's code. Nothing may call its exports after this.</summary>
    public void Unload()
    {
        _gone = true;
        _exports.Clear();
        _context.Unload();
    }

    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private sealed class Context(string name, string folder) : AssemblyLoadContext("plugin " + name, isCollectible: true)
    {
        // Read into memory, so the file can be replaced while the game runs.
        public Assembly Read(string path)
        {
            using var file = Open(path);
            return LoadFromStream(file);
        }

        protected override Assembly? Load(AssemblyName assembly)
        {
            string own = Path.Combine(folder, assembly.Name + ".dll");
            if (File.Exists(own)) return Read(own);
            // ImGui is Virindi's own: a plugin draws in the same one. Virindi may not be in the default context.
            return assembly.Name == "ImGui.NET" ? AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == assembly.Name) : null;
        }
    }
}
