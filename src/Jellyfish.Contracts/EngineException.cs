namespace Jellyfish.Contracts;

/// <summary>An expected failure of an engine operation. The message is safe to show: it holds no secret.</summary>
public sealed class JellyfishEngineException : Exception
{
    public JellyfishEngineException(JellyfishError kind, string message, Exception? inner = null)
        : base(message, inner)
    {
        Kind = kind;
    }

    public JellyfishError Kind { get; }
}

public enum JellyfishError
{
    InvalidRequest,
    NotFound,
    ExternalService
}
