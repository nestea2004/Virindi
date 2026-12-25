using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace AcClient.Core;

/// <summary>
/// Has the runtime compile code before it is needed. .NET compiles each method the first time it runs,
/// and the first second in the world runs thousands: more than half of the freeze on entering it was that.
/// </summary>
public static class WarmUp
{
    /// <summary>The game turns this on as it starts. Off (tests), nothing is compiled ahead and plugins start all at once.</summary>
    public static bool Enabled { get; set; }

    /// <summary>Compiles every method of these assemblies on threads of their own, giving way to everything else.</summary>
    /// <param name="stop">Asked now and then: true ends it early.</param>
    public static Task Compile(IEnumerable<Assembly> assemblies, Func<bool>? stop = null)
    {
        if (!Enabled) return Task.CompletedTask;
        var list = assemblies.ToArray();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var types = new ConcurrentQueue<Type>();
        var ready = new ManualResetEventSlim();
        int threads = Math.Clamp(Environment.ProcessorCount / 4, 1, 4), left = threads;
        for (int i = 0; i < threads; i++)
        {
            bool first = i == 0; // it lists the types, the others help
            new Thread(() =>
            {
                try
                {
                    if (first) { foreach (var a in list) foreach (var t in TypesOf(a)) types.Enqueue(t); ready.Set(); }
                    else ready.Wait();
                    while (stop?.Invoke() != true && types.TryDequeue(out var type)) Compile(type);
                }
                catch (Exception) { ready.Set(); /* it only saves time: whatever is left compiles when it is used */ }
                finally { if (Interlocked.Decrement(ref left) == 0) done.TrySetResult(); }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Warm-up" }.Start();
        }
        return done.Task;
    }

    private static IEnumerable<Type> TypesOf(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types.OfType<Type>(); }
    }

    private static void Compile(Type type)
    {
        const BindingFlags Own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        // Generic code is compiled per use: there is nothing to compile yet.
        if (type.ContainsGenericParameters || type.IsInterface) return;
        foreach (MethodBase m in type.GetMethods(Own).Concat<MethodBase>(type.GetConstructors(Own)))
        {
            if (m.IsAbstract || m.ContainsGenericParameters || m.IsConstructor && m.IsStatic) continue;
            if ((m.GetMethodImplementationFlags() & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) != 0 || (m.Attributes & MethodAttributes.PinvokeImpl) != 0) continue;
            try { RuntimeHelpers.PrepareMethod(m.MethodHandle); }
            catch (Exception) { /* a method that can't be compiled yet (a missing library): on to the next */ }
        }
    }
}
