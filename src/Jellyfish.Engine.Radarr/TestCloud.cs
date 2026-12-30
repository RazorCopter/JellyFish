using DryIoc;
using NzbDrone.Common.Cloud;
using NzbDrone.Common.Http;

namespace Jellyfish.Engine.Radarr;

/// <summary>
/// For the tests only: replaces every online service of Radarr (metadata, updates, notices) with a fake one.
/// See TestAddress.
/// </summary>
internal sealed class TestCloud : IRadarrCloudRequestBuilder
{
    private TestCloud(string address)
    {
        Services = new HttpRequestBuilder(address + "/services/").CreateFactory();
        TMDB = new HttpRequestBuilder(address + "/tmdb/{api}/{route}/{id}{secondaryRoute}").CreateFactory();
        RadarrMetadata = new HttpRequestBuilder(address + "/v1/{route}").CreateFactory();
    }

    public IHttpRequestBuilderFactory Services { get; }

    public IHttpRequestBuilderFactory TMDB { get; }

    public IHttpRequestBuilderFactory RadarrMetadata { get; }

    public static void Register(IContainer container)
    {
        if (TestAddress.Read() is { } address)
        {
            container.RegisterInstance<IRadarrCloudRequestBuilder>(new TestCloud(address), ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        }
    }
}
