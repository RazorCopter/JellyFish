using Jellyfish.Contracts;

namespace Jellyfish.Host;

public static class EngineLoader
{
    private static readonly Dictionary<string, Type> Loaded = new(StringComparer.Ordinal);

    /// <summary>
    /// Creates the single <see cref="IEngine"/> implementation of an adapter assembly. The assemblies are loaded only
    /// the first time: an engine cannot be unloaded, and another copy would stay in memory too.
    /// </summary>
    public static IEngine Load(string adapterPath)
    {
        adapterPath = Path.GetFullPath(adapterPath);
        lock (Loaded)
        {
            if (!Loaded.TryGetValue(adapterPath, out var type))
            {
                type = new EngineLoadContext(adapterPath).LoadFromAssemblyPath(adapterPath).GetExportedTypes()
                    .Single(t => !t.IsAbstract && typeof(IEngine).IsAssignableFrom(t));
                Loaded.Add(adapterPath, type);
            }

            return (IEngine)Activator.CreateInstance(type)!;
        }
    }

    /// <summary>After a failure the static state of the engine is not to be trusted: the next start gets a new copy.</summary>
    public static void Forget(IEngine engine)
    {
        lock (Loaded)
        {
            foreach (var path in Loaded.Where(l => l.Value == engine.GetType()).Select(l => l.Key).ToList())
            {
                Loaded.Remove(path);
            }
        }
    }
}
