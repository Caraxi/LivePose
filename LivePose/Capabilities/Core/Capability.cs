using LivePose.Entities.Core;
using System;
using System.Threading;

namespace LivePose.Capabilities.Core;

public abstract class Capability(Entity parent) : IDisposable
{
    public Entity Entity { get; } = parent;
    protected CancellationTokenSource CapabilityLifetime { get; } = new();

    public virtual void OnEntitySelected()
    {
    }

    public virtual void OnEntityDeselected()
    {
    }

    public virtual void Dispose()
    {
        CapabilityLifetime.Cancel();
        OnEntityDeselected();

        GC.SuppressFinalize(this);
    }
}
