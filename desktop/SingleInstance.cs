using System.Diagnostics;
using System.Security.Principal;
using System.Threading;

namespace Wayline;

// Per-user, per-session ownership also covers manual launches while the window is hidden.
public sealed class SingleInstance : IDisposable
{
    readonly Mutex mutex;
    readonly EventWaitHandle restore;
    RegisteredWaitHandle? waiter;
    bool owned;
    public SingleInstance(string? testScope=null)
    {
        string suffix = WindowsIdentity.GetCurrent().User!.Value + "-" + Process.GetCurrentProcess().SessionId+(testScope==null?"":"-test-"+testScope);
        mutex = new Mutex(false, @"Local\Wayline-" + suffix);
        restore = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Wayline-Show-" + suffix);
    }
    public bool Acquire(bool handoff)
    {
        try { owned = mutex.WaitOne(handoff ? TimeSpan.FromSeconds(20) : TimeSpan.Zero); }
        catch (AbandonedMutexException) { owned = true; }
        return owned;
    }
    public void RequestRestore() => restore.Set();
    public void Listen(System.Action action) => waiter = ThreadPool.RegisterWaitForSingleObject(restore, (_, _) => action(), null, Timeout.Infinite, false);
    public void Dispose() { waiter?.Unregister(null); restore.Dispose(); if (owned) mutex.ReleaseMutex(); mutex.Dispose(); }
}
