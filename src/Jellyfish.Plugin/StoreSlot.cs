namespace Jellyfish.Plugin;

/// <summary>
/// Opens a database when it is first needed. While it cannot be opened what depends on it is off, and it is tried again from
/// time to time: a full disk, a folder without rights or a file in use may be put right without closing the server.
/// </summary>
/// <param name="failed">Told once for each different reason.</param>
internal sealed class StoreSlot<T>(Func<T> open, Action<Exception> failed, TimeSpan? retry = null) : IDisposable
    where T : class, IDisposable
{
    private readonly TimeSpan _retry = retry ?? TimeSpan.FromSeconds(60);
    private readonly Lock _opening = new();
    private volatile T? _store;
    private volatile string? _reason;
    private long _next = long.MinValue;
    private bool _isClosed;

    /// <summary>Gets why it could not be opened the last time; null when it is open.</summary>
    public string? Reason => _store is null ? _reason : null;

    public T? Value
    {
        get
        {
            if (_store is { } known)
            {
                return known;
            }

            lock (_opening)
            {
                if (_store is null && !_isClosed && Environment.TickCount64 >= _next)
                {
                    try
                    {
                        _store = open();
                    }
                    catch (Exception e)
                    {
                        _next = Environment.TickCount64 + (long)_retry.TotalMilliseconds;
                        if (_reason != e.Message)
                        {
                            _reason = e.Message;
                            failed(e);
                        }
                    }
                }

                return _store;
            }
        }
    }

    public void Dispose()
    {
        lock (_opening)
        {
            _isClosed = true;

            // Who comes now finds nothing, as when it cannot be opened, and not a closed connection.
            var last = _store;
            _store = null;
            last?.Dispose();
        }
    }
}
