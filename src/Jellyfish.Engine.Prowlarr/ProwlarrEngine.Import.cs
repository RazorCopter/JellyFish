using System;
using System.Collections.Generic;
using System.Linq;
using DryIoc;
using Jellyfish.Contracts;
using NzbDrone.Core.IndexerProxies;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Profiles;

namespace Jellyfish.Engine.Prowlarr;

/// <summary>The import of a previous Prowlarr (docs/decisioni/0007).</summary>
public sealed partial class ProwlarrEngine
{
    public JellyfishImportCheck CheckProvider(JellyfishImportedProvider provider, bool isProxy)
    {
        var container = Running();
        if (isProxy)
        {
            var proxy = ProviderImport.Find<IIndexerProxy>(container, provider);
            return proxy is null ? JellyfishImportCheck.Unsupported
                : ProviderImport.Read(proxy, provider) is null ? JellyfishImportCheck.Invalid
                : HasProxy(container, provider) ? JellyfishImportCheck.Present
                : JellyfishImportCheck.New;
        }

        // The other modules only download torrents.
        var indexer = ProviderImport.Find<IIndexer>(container, provider);
        return indexer is not { Protocol: DownloadProtocol.Torrent } ? JellyfishImportCheck.Unsupported
            : ProviderImport.Read(indexer, provider) is null ? JellyfishImportCheck.Invalid
            : HasIndexer(container, provider.Name) ? JellyfishImportCheck.Present
            : JellyfishImportCheck.New;
    }

    public bool ImportProvider(JellyfishImportedProvider provider, bool isProxy)
    {
        var container = Running();
        switch (CheckProvider(provider, isProxy))
        {
            case JellyfishImportCheck.Present:
                return false;
            case JellyfishImportCheck.New:
                break;
            default:
                throw ProviderImport.Refused();
        }

        HashSet<int> tags = [.. provider.Tags.Select(label => TagId(container, label))];
        if (isProxy)
        {
            // Through the repository: after the factory's event a health check would contact the proxy at once.
            container.Resolve<IIndexerProxyRepository>().Insert(new IndexerProxyDefinition
            {
                Name = provider.Name,
                Implementation = provider.Implementation,
                ConfigContract = provider.Contract,
                Settings = ProviderImport.Read(ProviderImport.Find<IIndexerProxy>(container, provider), provider),
                Tags = tags
            });
            return true;
        }

        // Through the repository: the factory asks a Torznab indexer for its capabilities, and refuses a tracker
        // whose definition has not been downloaded yet.
        container.Resolve<IIndexerRepository>().Insert(new IndexerDefinition
        {
            Name = provider.Name,
            Implementation = provider.Implementation,
            ConfigContract = provider.Contract,
            Settings = ProviderImport.Read(ProviderImport.Find<IIndexer>(container, provider), provider),
            Enable = provider.Enabled,
            Priority = provider.Priority is >= 1 and <= 50 ? provider.Priority : 25,
            Added = DateTime.UtcNow,
            AppProfileId = container.Resolve<IAppProfileService>().All().First().Id,
            Tags = tags
        });
        return true;
    }

    private static bool HasIndexer(IContainer container, string name)
        => container.Resolve<IIndexerRepository>().All().Any(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));

    // One FlareSolverr is enough, whatever its name: SaveFlareSolverr too knows a single one.
    private static bool HasProxy(IContainer container, JellyfishImportedProvider provider)
        => container.Resolve<IIndexerProxyFactory>().All().Any(d => string.Equals(d.Name, provider.Name, StringComparison.OrdinalIgnoreCase)
            || (d.Implementation == FlareSolverrName && provider.Implementation == FlareSolverrName));
}
