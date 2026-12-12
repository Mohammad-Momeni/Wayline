namespace Wayline;

internal static class StartupConnection
{
    internal static void PersistForConnection(bool automatic, Action persist, Action<Exception> warning)
    {
        if (automatic) return;
        try { persist(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or System.IO.IOException or
            System.Security.Cryptography.CryptographicException or UnauthorizedAccessException) { warning(e); }
    }
    // Retry only local credential availability, never rejected VPN credentials.
    internal static async Task<bool> WaitForCredentials(Func<Task<bool>> ready, CancellationToken cancellation,
        Func<TimeSpan, CancellationToken, Task>? delay = null, int checks = 31)
    {
        delay ??= Task.Delay;
        for (int attempt = 0; attempt < checks; attempt++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (await ready()) return true;
            if (attempt + 1 < checks) await delay(TimeSpan.FromSeconds(2), cancellation);
        }
        return false;
    }
    internal static bool StartHidden(IEnumerable<string> args, DesktopPreferences preferences) =>
        args.Contains("--minimized") || args.Contains("--startup") && preferences.StartMinimized;
}
