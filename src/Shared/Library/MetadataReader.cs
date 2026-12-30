using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using Jellyfish.Contracts;
using NLog;

namespace Jellyfish.Engine;

/// <summary>
/// Every user can search: few requests at a time reach the metadata service. The engine's calls are
/// synchronous and have no token: they run aside, and the caller waits a limited time.
/// </summary>
internal sealed class MetadataReader
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly SemaphoreSlim _slots = new(4, 4);
    private readonly string _unavailable;

    public MetadataReader(string unavailable) => _unavailable = unavailable;

    public JellyfishEngineException Unavailable() => new(JellyfishError.ExternalService, _unavailable);

    public Task<T> Read<T>(Func<T> read, CancellationToken cancellationToken) => Run(read, Timeout, cancellationToken);

    /// <summary>
    /// For what also writes, e.g. adds a title: it cannot be interrupted, so giving up would report as failed something that
    /// then happens. The engine's own limits, for a service that does not answer, are the only ones.
    /// </summary>
    public Task<T> Write<T>(Func<T> write, CancellationToken cancellationToken) => Run(write, System.Threading.Timeout.InfiniteTimeSpan, cancellationToken);

    private async Task<T> Run<T>(Func<T> read, TimeSpan patience, CancellationToken cancellationToken)
    {
        if (!await _slots.WaitAsync(Timeout, cancellationToken).ConfigureAwait(false))
        {
            throw Unavailable();
        }

        var reading = Task.Run(
            () =>
            {
                try
                {
                    return read();
                }
                finally
                {
                    _slots.Release();
                }
            },
            CancellationToken.None);
        Limit.Observe(reading);

        try
        {
            return await reading.WaitAsync(patience, cancellationToken).ConfigureAwait(false);
        }
        catch (ValidationException e)
        {
            throw new JellyfishEngineException(JellyfishError.InvalidRequest, "The title cannot be added: " + string.Join("; ", e.Errors.Select(f => f.ErrorMessage)));
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            // The caller only learns that the service failed: the reason goes to the log, without keys (see ForwardTarget).
            LogManager.GetLogger(nameof(MetadataReader)).Warn(e, "Metadata request failed");
            throw Unavailable();
        }
    }
}
