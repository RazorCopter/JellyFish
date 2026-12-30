using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfish.Plugin;

public sealed class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Gets or sets a value indicating whether the movie module (Radarr) starts with the server.</summary>
    public bool EnableMovies { get; set; }

    /// <summary>Gets or sets a value indicating whether the series module (Sonarr) starts with the server.</summary>
    public bool EnableSeries { get; set; }

    /// <summary>Gets or sets a value indicating whether the tracker module (Prowlarr) starts with the server.</summary>
    public bool EnableTracker { get; set; }

    /// <summary>Gets or sets a value indicating whether users may ask for titles, within their limits.</summary>
    public bool EnableRequests { get; set; }

    /// <summary>Gets or sets the folder that receives the requested movies.</summary>
    public string? MoviesRootFolder { get; set; }

    /// <summary>Gets or sets the folder that receives the requested series.</summary>
    public string? SeriesRootFolder { get; set; }
}

public sealed class Plugin : BasePlugin<PluginConfiguration>
{
    private readonly Lock _saving = new();

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        KeepReadable();
        Instance = this;
    }

    /// <summary>Gets the plugin of Jellyfin. Only for <see cref="ServiceRegistrator"/>: everything else runs in the resident copy, where it is null, and uses <see cref="Settings.Current"/>.</summary>
    public static Plugin? Instance { get; private set; }

    public override string Name => "Jellyfish";

    public override Guid Id => Guid.Parse("b7a1c3e4-5d2f-4a8b-9c61-2f0e8d4a7b95");

    public override string Description => "Moduli film, serie, tracker, richieste e download per Jellyfin.";

    private string LastGood => ConfigurationFilePath + ".copia";

    /// <summary>
    /// The file is replaced only once the new one is complete. Jellyfin writes over it: a crash, or a full disk, in that moment
    /// leaves half a file, and at the next start Jellyfin takes the initial values in its place, with every module off.
    /// </summary>
    public override void SaveConfiguration(PluginConfiguration config)
    {
        lock (_saving)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigurationFilePath)!);
            Replace(ConfigurationFilePath, part => XmlSerializer.SerializeToFile(config, part));
            try
            {
                Replace(LastGood, part => File.Copy(ConfigurationFilePath, part, true));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The settings are saved: only the spare copy stays the one before, until the next time.
            }
        }
    }

    private static void Replace(string file, Action<string> write)
    {
        var part = file + ".parte";
        write(part);
        using (var stream = new FileStream(part, FileMode.Open, FileAccess.ReadWrite))
        {
            stream.Flush(true);
        }

        File.Move(part, file, true);
    }

    /// <summary>Puts the last good configuration in the place of one that cannot be read. A failure here must not stop the plugin.</summary>
    private void KeepReadable()
    {
        try
        {
            if (!File.Exists(ConfigurationFilePath))
            {
                return;
            }

            if (IsReadable(ConfigurationFilePath))
            {
                if (!File.Exists(LastGood))
                {
                    Replace(LastGood, part => File.Copy(ConfigurationFilePath, part, true));
                }
            }
            else if (File.Exists(LastGood) && IsReadable(LastGood))
            {
                Replace(ConfigurationFilePath, part => File.Copy(LastGood, part, true));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // As without this care.
        }
    }

    /// <summary>False only for a file with the wrong content: one that cannot be opened now may be good.</summary>
    private bool IsReadable(string file)
    {
        try
        {
            return XmlSerializer.DeserializeFromFile(typeof(PluginConfiguration), file) is PluginConfiguration;
        }
        catch (Exception e) when (e is InvalidOperationException or System.Xml.XmlException)
        {
            return false;
        }
    }
}
