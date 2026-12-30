using System;
using NLog;

namespace Jellyfish.Engine;

/// <summary>
/// For the tests only: address of a fake online service. Only http on 127.0.0.1 is accepted,
/// so a stray variable can never send requests elsewhere.
/// </summary>
internal static class TestAddress
{
    private const string Variable = "JELLYFISH_METADATA_URL";

    /// <summary>Returns the address without a final slash, or null when the real services are to be used.</summary>
    public static string Read()
    {
        var value = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        var log = LogManager.GetLogger(nameof(TestAddress));
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp || uri.Host != "127.0.0.1")
        {
            log.Warn("{0} ignored: only http://127.0.0.1 is accepted", Variable);
            return null;
        }

        log.Warn("Test metadata service in use on 127.0.0.1:{0}", uri.Port);
        return $"http://127.0.0.1:{uri.Port}";
    }
}
