using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DryIoc;
using Jellyfish.Contracts;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.Clients.QBittorrent;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.RemotePathMappings;
using NzbDrone.Core.RootFolders;

namespace Jellyfish.Engine;

/// <summary>
/// The parts of an import that movies and series share. Everything goes through the repositories: the services would
/// queue searches, read the metadata service or write a test file in the media folders.
/// </summary>
internal static class LibraryImport
{
    public static JellyfishImportState State(IContainer container, IEnumerable<int> titles)
        => new(
            titles.ToHashSet(),
            container.Resolve<IRootFolderRepository>().All().Select(r => r.Path).ToList(),
            container.Resolve<IQualityProfileService>().All().Select(p => p.Name).ToList(),
            container.Resolve<IDownloadClientFactory>().All().Any(d => d.Enable),
            container.Resolve<IRemotePathMappingRepository>().All()
                .ToLookup(m => m.Host, m => new JellyfishPathMapping(m.RemotePath, m.LocalPath), StringComparer.OrdinalIgnoreCase));

    public static bool AddRootFolder(IContainer container, string path)
    {
        if (!Path.IsPathFullyQualified(path ?? string.Empty) || !Directory.Exists(path))
        {
            throw new JellyfishEngineException(JellyfishError.InvalidRequest, "Root folder not found");
        }

        var roots = container.Resolve<IRootFolderRepository>();
        if (roots.All().Any(r => IsSame(r.Path, path)))
        {
            return false;
        }

        roots.Insert(new RootFolder { Path = path });
        return true;
    }

    public static JellyfishImportCheck CheckClient(IContainer container, JellyfishImportedProvider client)
    {
        var implementation = ProviderImport.Find<IDownloadClient>(container, client);
        return implementation is not QBittorrent ? JellyfishImportCheck.Unsupported
            : ProviderImport.Read(implementation, client) is null ? JellyfishImportCheck.Invalid
            : HasClient(container) ? JellyfishImportCheck.Present
            : JellyfishImportCheck.New;
    }

    public static bool AddClient(IContainer container, JellyfishImportedProvider client)
    {
        if (HasClient(container))
        {
            return false;
        }

        var implementation = ProviderImport.Find<IDownloadClient>(container, client);
        if (implementation is not QBittorrent || ProviderImport.Read(implementation, client) is not { } settings)
        {
            throw ProviderImport.Refused();
        }

        container.Resolve<IDownloadClientRepository>().Insert(new DownloadClientDefinition
        {
            Name = "qBittorrent",
            Implementation = client.Implementation,
            ConfigContract = client.Contract,
            Settings = settings,
            Priority = 1,
            Enable = false
        });
        return true;
    }

    public static bool AddMapping(IContainer container, string host, JellyfishPathMapping mapping)
    {
        PathMappings.Check([mapping]);
        var remote = new OsPath(mapping.RemotePath.Trim()).AsDirectory();
        if (container.Resolve<IRemotePathMappingRepository>().All()
            .Any(m => string.Equals(m.Host, host, StringComparison.OrdinalIgnoreCase) && new OsPath(m.RemotePath).AsDirectory().Equals(remote)))
        {
            return false;
        }

        PathMappings.Add(container, host, [mapping]);
        return true;
    }

    public static int ProfileId(IContainer container, string name)
        => (LibrarySettings.FindProfile(container, name) ?? LibrarySettings.Default(container)).Id;

    // Numbers that this version does not know are not an error: the engine reads the file again by itself.
    public static QualityModel ToQuality(JellyfishImportedFile file)
        => new(Quality.All.FirstOrDefault(q => q.Id == file.Quality) ?? Quality.Unknown, new Revision(file.Version, file.Real, file.IsRepack));

    public static Language ToLanguage(int number) => Language.All.FirstOrDefault(l => l.Id == number) ?? Language.Unknown;

    public static List<Language> ToLanguages(JellyfishImportedFile file)
        => file.Languages.Count == 0 ? [Language.Unknown] : file.Languages.Select(ToLanguage).Distinct().ToList();

    private static bool HasClient(IContainer container)
        => container.Resolve<IDownloadClientFactory>().All().Any(d => d.Settings is QBittorrentSettings);

    private static bool IsSame(string one, string other)
        => string.Equals(
            Path.TrimEndingDirectorySeparator(one),
            Path.TrimEndingDirectorySeparator(other),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
