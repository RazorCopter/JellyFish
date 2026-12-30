using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;

namespace Jellyfish.Plugin;

/// <summary>
/// A copy of the plugin, with its engines, that lives as long as the process. A restart from Jellyfin's interface stays
/// in the same process and loads the plugins again: the engines of the previous round cannot be unloaded, so they would
/// pile up (R-19). The code is therefore loaded once, while services and engines are created anew at every restart.
/// </summary>
internal sealed class ResidentCopy : AssemblyLoadContext
{
    private readonly string _folder;

    private ResidentCopy(string name, string folder)
        : base(name) => _folder = folder;

    /// <param name="outdated">The files have changed since the copy was loaded, and it goes on with the old code.</param>
    public static Assembly Get(out bool outdated)
    {
        var plugin = typeof(ResidentCopy).Assembly;
        var folder = Path.GetDirectoryName(plugin.Location)!;
        var prefix = $"Jellyfish {folder} ";
        var name = prefix + Stamp(folder);

        // Looked up by name: the copy that made it, at an earlier restart, shares no type with this one.
        // One for each folder, even if its files have changed: for a path already loaded .NET gives back the old code
        // to any new context, which would only cost memory. An update in another folder gets a copy of its own.
        // The whole name but for the stamp, or a folder would be taken for another whose name begins in the same way.
        var gate = ProcessWide.Gate("Jellyfish.ResidentCopy");
        gate.Wait();
        try
        {
            var context = All.FirstOrDefault(c => c.Name?.Length == name.Length && c.Name.StartsWith(prefix, StringComparison.Ordinal)) ?? new ResidentCopy(name, folder);
            outdated = context.Name != name;
            return context.LoadFromAssemblyPath(plugin.Location);
        }
        finally
        {
            gate.Release();
        }
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // Everything else comes from Jellyfin.
        var path = Path.Combine(_folder, assemblyName.Name + ".dll");
        return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
    }

    /// <summary>Changes with any library of the plugin or of its engines.</summary>
    private static string Stamp(string folder)
    {
        var files = new DirectoryInfo(folder).EnumerateFiles("*.dll", SearchOption.AllDirectories)
            .Select(f => $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}")
            .Order(StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', files))));
    }
}
