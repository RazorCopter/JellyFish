using System.Reflection;
using Jellyfin.Data.Events.Users;
using MediaBrowser.Controller.Events;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfish.Plugin;

/// <summary>Entry point of the resident copy, called at every start of the server.</summary>
public static class ResidentServices
{
    private static readonly TypeInfo[] Controllers =
        [.. typeof(ResidentServices).Assembly.DefinedTypes.Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t))];

    /// <summary>Gets a value indicating whether an update waits for the process (the container) to start again.</summary>
    public static bool Outdated { get; private set; }

    // Only types of .NET and Jellyfin may appear here: those of the plugin are not the same on the two sides.
    public static void Register(IServiceCollection services, Func<string, object?> read, Action<string, object?> write, Action save, bool outdated)
    {
        Outdated = outdated;
        Settings.Current = new Settings(read, write, save);

        services.AddSingleton<EngineManager>();
        services.AddSingleton<CatalogLibrary>();
        services.AddSingleton<TmdbClient>();
        services.AddSingleton<TmdbArtwork>();
        services.AddSingleton<Preferences>();
        services.AddSingleton<RequestService>();
        services.AddSingleton<TelegramClient>();
        services.AddSingleton<NotificationService>();
        services.AddSingleton<DiscoverService>();
        services.AddSingleton<ImportService>();
        services.AddScoped<IEventConsumer<UserDeletedEventArgs>, RequestUserDeleted>();
        services.AddHostedService(provider => provider.GetRequiredService<EngineManager>());
        services.AddHostedService<ImportFileRequest>();
        services.AddHostedService(provider => provider.GetRequiredService<NotificationService>());
        services.AddSingleton<CopyService>();
        services.AddHostedService(provider => provider.GetRequiredService<CopyService>());

        // Jellyfin creates the controllers as services.
        foreach (var controller in Controllers)
        {
            services.AddTransient(controller);
        }

        services.AddTransient<IStartupFilter, ControllerProvider>();
    }

    /// <summary>
    /// Puts the controllers of this copy in the place of the same ones from the copy of Jellyfin, which has no services.
    /// </summary>
    private sealed class ControllerProvider(ApplicationPartManager manager) : IStartupFilter, IApplicationFeatureProvider<ControllerFeature>
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            manager.FeatureProviders.Add(this);
            return next;
        }

        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            var name = Controllers[0].Assembly.GetName().Name;
            foreach (var other in feature.Controllers.Where(c => c.Assembly.GetName().Name == name).ToList())
            {
                feature.Controllers.Remove(other);
            }

            foreach (var controller in Controllers)
            {
                feature.Controllers.Add(controller);
            }
        }
    }
}
