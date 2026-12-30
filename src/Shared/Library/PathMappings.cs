using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DryIoc;
using Jellyfish.Contracts;
using NzbDrone.Common.Disk;
using NzbDrone.Core.RemotePathMappings;

namespace Jellyfish.Engine;

/// <summary>
/// Where the folders seen by a download client are found by this server.
/// The files of this folder are compiled into the movie and series adapters only.
/// </summary>
internal static class PathMappings
{
    /// <summary>Checks everything that can be checked, before anything is saved.</summary>
    public static void Check(IReadOnlyList<JellyfishPathMapping> mappings)
    {
        foreach (var mapping in mappings)
        {
            if (string.IsNullOrWhiteSpace(mapping?.RemotePath) || !Path.IsPathFullyQualified(mapping.LocalPath ?? string.Empty) || !Directory.Exists(mapping.LocalPath))
            {
                throw Invalid($"local folder not found: {mapping?.LocalPath}");
            }

            if (!Remote(mapping).IsRooted)
            {
                throw Invalid($"a full remote path is needed: {mapping.RemotePath}");
            }
        }

        if (mappings.GroupBy(m => Remote(m).FullPath).Any(g => g.Count() > 1))
        {
            throw Invalid("the same remote path is given twice");
        }
    }

    public static IReadOnlyList<JellyfishPathMapping> Read(IContainer container, string host)
        => Of(container, host).Select(m => new JellyfishPathMapping(m.RemotePath, m.LocalPath)).ToList();

    /// <summary>Adds the mappings, or updates those of the same remote path.</summary>
    public static void Add(IContainer container, string host, IReadOnlyList<JellyfishPathMapping> mappings)
    {
        var service = container.Resolve<IRemotePathMappingService>();
        foreach (var mapping in mappings)
        {
            foreach (var existing in Of(container, host).Where(m => new OsPath(m.RemotePath).Equals(Remote(mapping))))
            {
                service.Remove(existing.Id);
            }

            service.Add(new RemotePathMapping { Host = host, RemotePath = mapping.RemotePath.Trim(), LocalPath = mapping.LocalPath.Trim() });
        }
    }

    /// <summary>Makes these the only mappings of the host.</summary>
    public static void Replace(IContainer container, string host, IReadOnlyList<JellyfishPathMapping> mappings)
    {
        var service = container.Resolve<IRemotePathMappingService>();
        foreach (var existing in Of(container, host))
        {
            service.Remove(existing.Id);
        }

        Add(container, host, mappings);
    }

    private static List<RemotePathMapping> Of(IContainer container, string host)
        => container.Resolve<IRemotePathMappingService>().All().Where(m => string.Equals(m.Host, host, StringComparison.OrdinalIgnoreCase)).ToList();

    private static OsPath Remote(JellyfishPathMapping mapping) => new OsPath(mapping.RemotePath.Trim()).AsDirectory();

    private static JellyfishEngineException Invalid(string message) => new(JellyfishError.InvalidRequest, "Path mapping: " + message);
}
