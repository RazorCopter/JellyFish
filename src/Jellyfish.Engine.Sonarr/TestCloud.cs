using System.Collections.Generic;
using DryIoc;
using NzbDrone.Common.Cloud;
using NzbDrone.Common.Http;
using NzbDrone.Core.DataAugmentation.Scene;
using NzbDrone.Core.DataAugmentation.Xem;
using NzbDrone.Core.DataAugmentation.Xem.Model;

namespace Jellyfish.Engine.Sonarr;

/// <summary>
/// For the tests only: replaces every online service of Sonarr (metadata, updates, notices) with a fake one,
/// and TheXEM, which has a fixed address, with an empty one. See TestAddress.
/// </summary>
internal sealed class TestCloud : ISonarrCloudRequestBuilder, IXemProxy
{
    private TestCloud(string address)
    {
        Services = new HttpRequestBuilder(address + "/services/").CreateFactory();
        SkyHookTvdb = new HttpRequestBuilder(address + "/tvdb/{route}/").CreateFactory();
    }

    public IHttpRequestBuilderFactory Services { get; }

    public IHttpRequestBuilderFactory SkyHookTvdb { get; }

    public static void Register(IContainer container)
    {
        if (TestAddress.Read() is { } address)
        {
            var cloud = new TestCloud(address);
            container.RegisterInstance<ISonarrCloudRequestBuilder>(cloud, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
            container.RegisterInstance<IXemProxy>(cloud, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        }
    }

    public List<int> GetXemSeriesIds() => [];

    public List<XemSceneTvdbMapping> GetSceneTvdbMappings(int id) => [];

    public List<SceneMapping> GetSceneTvdbNames() => [];
}
