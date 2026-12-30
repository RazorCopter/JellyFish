using Jellyfish.Contracts;
using MediaBrowser.Common.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Jellyfish.Plugin;

/// <summary>Opens preferences.db when it is first needed. If it cannot be read, what depends on it is off and the rest works.</summary>
public sealed class Preferences : IDisposable
{
    public const string FileName = "preferences.db";
    private const string TelegramName = "telegram";
    private const string DiscoverName = "discover";

    private readonly string _path;
    private readonly StoreSlot<PreferenceStore> _store;
    private readonly Lock _saving = new();

    public Preferences(IApplicationPaths paths, ILogger<Preferences> logger)
    {
        _path = Path.Combine(paths.DataPath, "jellyfish", FileName);
        _store = new StoreSlot<PreferenceStore>(
            () => new PreferenceStore(_path),
            e => logger.LogError(e, "Notifications and Discover preferences switched off: their database cannot be opened"));
    }

    public PreferenceStore? TryStore => _store.Value;

    public EngineHealth Health => _store.Value is { } store ? new(EngineState.Running, store.Problem()) : new(EngineState.Failed, _store.Reason);

    public PreferenceStore Store => _store.Value ?? throw new JellyfishRequestException(StatusCodes.Status503ServiceUnavailable, "The module is off");

    public TelegramSettings Telegram => TryStore?.Find<TelegramSettings>(TelegramName) ?? TelegramSettings.Initial;

    public bool HasTelegram => Store.Find<TelegramSettings>(TelegramName) is not null;

    public void SaveTelegram(TelegramSettings settings)
    {
        lock (_saving)
        {
            if (settings.Enabled && !Telegram.Enabled)
            {
                // What happened while the notifications were off is past: the watcher starts again from how things are now.
                Store.StopFollowing();
            }

            Store.Save(TelegramName, settings);
        }
    }

    public JellyfishDiscoverSettings Discover => TryStore?.Find<JellyfishDiscoverSettings>(DiscoverName) ?? new(null, null, null);

    public bool HasDiscover => Store.Find<JellyfishDiscoverSettings>(DiscoverName) is not null;

    public void SaveDiscover(JellyfishDiscoverSettings settings) => Store.Save(DiscoverName, settings);

    public IReadOnlyList<DiscoverRow> Rows => TryStore?.Rows() is { Count: > 0 } rows ? rows : DiscoverRows.Initial;

    public void DeleteTelegram() => Store.Delete(TelegramName);

    /// <summary>Forgets a deleted user.</summary>
    public void Forget(Guid user)
    {
        if (File.Exists(_path))
        {
            TryStore?.DeleteUser(user);
        }
    }

    public void Dispose() => _store.Dispose();
}
