using System.Reflection;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfish.Plugin;

/// <summary>
/// Runs in the copy of the plugin that Jellyfin loads anew at every restart from its interface, and hands over to the
/// resident copy (see <see cref="ResidentCopy"/>). Of the copy of Jellyfin only <see cref="Plugin"/> stays in use: it
/// owns the configuration, which the resident copy reads and writes through the functions passed here.
/// </summary>
public sealed class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
        => ResidentCopy.Get(out var outdated)
            .GetType(typeof(ResidentServices).FullName!, true)!
            .GetMethod(nameof(ResidentServices.Register))!
            .CreateDelegate<Action<IServiceCollection, Func<string, object?>, Action<string, object?>, Action, bool>>()(
                serviceCollection,
                name => Plugin.Instance is not { } plugin ? null
                    : name == nameof(Plugin.ConfigurationFilePath) ? plugin.ConfigurationFilePath
                    : Setting(name).GetValue(plugin.Configuration),
                (name, value) =>
                {
                    if (Plugin.Instance is { } plugin)
                    {
                        Setting(name).SetValue(plugin.Configuration, value);
                    }
                },
                () => Plugin.Instance?.SaveConfiguration(),
                outdated);

    private static PropertyInfo Setting(string name) => typeof(PluginConfiguration).GetProperty(name)!;
}
