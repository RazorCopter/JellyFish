using System.Reflection;
using System.Runtime.Loader;
using Jellyfish.Contracts;

namespace Jellyfish.Host;

/// <summary>
/// Private context of one engine. Never unloaded: see EngineLoader.
/// The plugin, and therefore Contracts, must not be in a collectible context (see ResidentCopy).
/// </summary>
public sealed class EngineLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver;

    public EngineLoadContext(string adapterPath)
        : base(Path.GetFileNameWithoutExtension(adapterPath))
    {
        _resolver = new AssemblyDependencyResolver(adapterPath);
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // Contracts must be the very same assembly on both sides, otherwise the casts fail.
        var contracts = typeof(IEngine).Assembly;
        if (assemblyName.Name == contracts.GetName().Name)
        {
            return contracts;
        }

        var path = _resolver.ResolveAssemblyToPath(assemblyName);
        return path is null ? null : LoadFromAssemblyPath(path);
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? nint.Zero : LoadUnmanagedDllFromPath(path);
    }
}
