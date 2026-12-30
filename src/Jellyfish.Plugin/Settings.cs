namespace Jellyfish.Plugin;

/// <summary>
/// The live configuration of the plugin. It belongs to the <see cref="Plugin"/> that Jellyfin created at the last
/// restart: always read it from here, <see cref="Plugin.Instance"/> is empty in the resident copy.
/// </summary>
public sealed class Settings(Func<string, object?> read, Action<string, object?> write, Action save)
{
    public static Settings? Current { get; set; }

    public bool EnableMovies => read(nameof(PluginConfiguration.EnableMovies)) is true;

    public bool EnableSeries => read(nameof(PluginConfiguration.EnableSeries)) is true;

    public bool EnableTracker => read(nameof(PluginConfiguration.EnableTracker)) is true;

    public bool EnableRequests => read(nameof(PluginConfiguration.EnableRequests)) is true;

    public string? MoviesRootFolder
    {
        get => read(nameof(PluginConfiguration.MoviesRootFolder)) as string;
        set => write(nameof(PluginConfiguration.MoviesRootFolder), value);
    }

    public string? SeriesRootFolder
    {
        get => read(nameof(PluginConfiguration.SeriesRootFolder)) as string;
        set => write(nameof(PluginConfiguration.SeriesRootFolder), value);
    }

    /// <summary>Gets the file where Jellyfin keeps the configuration.</summary>
    public string? File => read(nameof(Plugin.ConfigurationFilePath)) as string;

    public void Save() => save();
}
