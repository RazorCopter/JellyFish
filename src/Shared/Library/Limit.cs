using System;
using System.Threading;
using System.Threading.Tasks;
using Jellyfish.Contracts;

namespace Jellyfish.Engine;

/// <summary>For the engines' own checks of an external service, which wait up to 100 seconds for one that accepts and never answers.</summary>
internal static class Limit
{
    /// <summary>Gets or sets how long to wait: the checks have less patience.</summary>
    internal static TimeSpan Longest { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Who is in front of the page stops waiting; the question ends on its own.</summary>
    public static T Within<T>(Func<T> ask, string what)
    {
        var asking = Task.Run(ask);
        Observe(asking);
        return Task.WaitAny([asking], Longest) == 0
            ? asking.GetAwaiter().GetResult()
            : throw new JellyfishEngineException(JellyfishError.ExternalService, $"{what}: no answer");
    }

    /// <summary>For a task that nobody may be waiting for when it fails: otherwise its error comes up later as one that nobody handled.</summary>
    public static void Observe(Task task)
        => task.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
}
