using Jellyfish.Contracts;

namespace Jellyfish.Plugin;

/// <summary>Finds on this server the paths written by the previous programs, which usually ran in Linux containers.</summary>
internal sealed class ImportPaths
{
    private static readonly StringComparison Comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly List<JellyfishPathMapping> _mappings;

    public ImportPaths(IReadOnlyList<JellyfishPathMapping> mappings)
    {
        foreach (var mapping in mappings)
        {
            if (mapping is null || !IsFull(mapping.RemotePath) || !Path.IsPathFullyQualified(mapping.LocalPath ?? string.Empty) || !Directory.Exists(mapping.LocalPath))
            {
                throw new JellyfishEngineException(JellyfishError.InvalidRequest, $"Path mapping: full path or local folder not found: {mapping?.RemotePath} -> {mapping?.LocalPath}");
            }
        }

        // The most specific one first.
        _mappings = mappings.Select(m => new JellyfishPathMapping(Trim(m.RemotePath), Path.TrimEndingDirectorySeparator(m.LocalPath))).OrderByDescending(m => m.RemotePath.Length).ToList();
        if (_mappings.DistinctBy(m => m.RemotePath).Count() != _mappings.Count)
        {
            throw new JellyfishEngineException(JellyfishError.InvalidRequest, "Path mapping: the same path is given twice");
        }
    }

    /// <summary>Gets those that change something.</summary>
    public IEnumerable<JellyfishPathMapping> Changes => _mappings.Where(m => !string.Equals(m.RemotePath, m.LocalPath, StringComparison.Ordinal));

    /// <summary>Null when the path means nothing on this server.</summary>
    public string? Find(string? path)
    {
        if (!IsFull(path) || HasParent(path!))
        {
            return null;
        }

        var clean = Trim(path!);
        foreach (var mapping in _mappings)
        {
            if (Contains(mapping.RemotePath, clean))
            {
                var rest = clean[mapping.RemotePath.Length..].Trim('/', '\\');
                return rest.Length == 0 ? mapping.LocalPath : Path.Combine(mapping.LocalPath, Local(rest));
            }
        }

        return Path.IsPathFullyQualified(clean) ? clean : null;
    }

    /// <summary>Adds a relative path of the previous programs; null when it would leave the folder.</summary>
    public static string? Inside(string folder, string? relative)
        => string.IsNullOrWhiteSpace(relative) || IsFull(relative) || Path.IsPathRooted(relative) || HasParent(relative) ? null : Path.Combine(folder, Local(relative));

    public static bool IsUnder(string folder, string path)
    {
        var parent = Path.TrimEndingDirectorySeparator(folder);
        return path.StartsWith(parent, Comparison) && (path.Length == parent.Length || Path.EndsInDirectorySeparator(parent) || path[parent.Length] == Path.DirectorySeparatorChar);
    }

    public static bool IsSame(string one, string other)
        => string.Equals(Path.TrimEndingDirectorySeparator(one), Path.TrimEndingDirectorySeparator(other), Comparison);

    /// <summary>On Linux a backslash is a plain character of a name.</summary>
    public static string Local(string relative) => OperatingSystem.IsWindows() ? relative.Replace('/', '\\') : relative;

    public static bool Contains(string folder, string path)
        => path.StartsWith(folder, StringComparison.Ordinal) && (path.Length == folder.Length || folder.EndsWith('/') || path[folder.Length] is '/' or '\\');

    private static bool HasParent(string path) => path.Split('/', '\\').Contains("..");

    private static string Trim(string path)
    {
        var trimmed = path.Trim().TrimEnd('/', '\\');
        return trimmed.Length == 0 ? "/" : trimmed;
    }

    private static bool IsFull(string? path)
        => path?.TrimStart() is { Length: > 0 } text && (text[0] == '/' || text.StartsWith(@"\\", StringComparison.Ordinal) || (text.Length > 2 && char.IsAsciiLetter(text[0]) && text[1] == ':'));
}
