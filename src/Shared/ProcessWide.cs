using System;
using System.Threading;

namespace Jellyfish;

/// <summary>
/// What must be one in the whole process. A static field is not enough: an update in a new folder of version, and
/// EngineLoader.Forget, load another copy of this code, with static fields of its own. The copies share only the types
/// of .NET, so nothing else may be kept here. Compiled into the plugin and into every engine.
/// </summary>
internal static class ProcessWide
{
    /// <summary>Gets the gate with this name, the same for everyone. It is never disposed: who holds it may outlive the server that is closing.</summary>
    public static SemaphoreSlim Gate(string name)
    {
        // The same object in every copy, unlike a lock of this class.
        lock (AppDomain.CurrentDomain)
        {
            if (AppDomain.CurrentDomain.GetData(name) is not SemaphoreSlim gate)
            {
                gate = new SemaphoreSlim(1, 1);
                AppDomain.CurrentDomain.SetData(name, gate);
            }

            return gate;
        }
    }
}
