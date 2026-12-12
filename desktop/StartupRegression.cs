using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Wayline;

internal static class StartupRegression
{
    internal static void Run(List<string> report)
    {
        var preferences = new DesktopPreferences { StartMinimized = true };
        if (!StartupConnection.StartHidden(["--startup"], preferences) || StartupConnection.StartHidden([], preferences) ||
            !StartupConnection.StartHidden(["--minimized"], new()) || StartupConnection.StartHidden(["--startup"], new()))
            throw new Exception("Startup visibility ignores launch flags or the minimized preference.");
        int writes = 0, warnings = 0;
        StartupConnection.PersistForConnection(true, () => writes++, _ => warnings++);
        if (writes != 0) throw new Exception("Auto-connect rewrote stored credentials.");
        StartupConnection.PersistForConnection(false, () => { writes++; throw new Win32Exception(1312); }, _ => warnings++);
        if (writes != 1 || warnings != 1) throw new Exception("An unavailable credential store blocks a manual connection.");
        int reads = 0, delays = 0;
        var ready = StartupConnection.WaitForCredentials(() => Task.FromResult(++reads == 3), CancellationToken.None,
            (_, _) => { delays++; return Task.CompletedTask; }).GetAwaiter().GetResult();
        if (!ready || reads != 3 || delays != 2) throw new Exception("Startup did not wait for local credential availability.");
        using var stop = new CancellationTokenSource();
        try
        {
            StartupConnection.WaitForCredentials(() => Task.FromResult(false), stop.Token,
                (_, _) => { stop.Cancel(); return Task.CompletedTask; }).GetAwaiter().GetResult();
            throw new Exception("Disconnect did not cancel pending startup retries.");
        }
        catch (OperationCanceledException) { }
        var bounded = StartupConnection.WaitForCredentials(() => Task.FromResult(false), CancellationToken.None,
            (_, _) => Task.CompletedTask, checks: 2).GetAwaiter().GetResult();
        if (bounded) throw new Exception("Unavailable secure storage unexpectedly passed startup checks.");
        report.Add("PASS: login-only minimization, read-only auto-connect, nonfatal manual persistence, bounded local retries and cancellation.");

        string task = WindowsStartup.TaskXml(WindowsStartup.Executable, WindowsStartup.UserSid);
        if (!WindowsStartup.TaskMatchesExecutable(task, WindowsStartup.Executable, WindowsStartup.UserSid) ||
            WindowsStartup.TaskMatchesExecutable(task.Replace("InteractiveToken", "S4U"), WindowsStartup.Executable, WindowsStartup.UserSid) ||
            WindowsStartup.TaskMatchesExecutable(task.Replace("HighestAvailable", "LeastPrivilege"), WindowsStartup.Executable, WindowsStartup.UserSid))
            throw new Exception("Startup registration accepted a noninteractive logon or missing elevation.");
        report.Add("PASS: saving startup settings detects noninteractive or unelevated task definitions.");

        string root = Path.Combine(Path.GetTempPath(), "Wayline-secure-store-test-" + Guid.NewGuid().ToString("N"));
        byte[] key = RandomNumberGenerator.GetBytes(32);
        byte[] Protect(byte[] plain)
        {
            byte[] nonce = RandomNumberGenerator.GetBytes(12), tag = new byte[16], encrypted = new byte[plain.Length];
            using var cipher = new AesGcm(key, 16); cipher.Encrypt(nonce, plain, encrypted, tag);
            return nonce.Concat(tag).Concat(encrypted).ToArray();
        }
        byte[] Unprotect(byte[] encrypted)
        {
            byte[] plain = new byte[encrypted.Length - 28];
            using var cipher = new AesGcm(key, 16); cipher.Decrypt(encrypted.AsSpan(0, 12), encrypted.AsSpan(28), encrypted.AsSpan(12, 16), plain); return plain;
        }
        try
        {
            // Substitute only the OS crypto/credential transport; exercise real atomic files and repository selection.
            var unavailable = new CredentialRepository(() => root, _ => throw new Win32Exception(1312),
                (_, _) => throw new Win32Exception(1312), _ => throw new Win32Exception(1312), Protect, Unprotect);
            string id = "test/../../identifier", secret = "test-only-secret-✓";
            unavailable.Set(id, secret);
            if (unavailable.Get(id) != secret) throw new Exception("Protected fallback did not survive Credential Manager error 1312.");
            string file = Directory.GetFiles(Path.Combine(root, "saved-credentials"), "*.bin").Single();
            var bytes = File.ReadAllBytes(file);
            if (Encoding.Unicode.GetString(bytes).Contains(secret) || Encoding.UTF8.GetString(bytes).Contains(secret)) throw new Exception("Password appeared unencrypted on disk.");
            unavailable.Remove(id);
            if (File.Exists(file) || unavailable.Get(id) != "") throw new Exception("Deletion resurrected a legacy credential.");
            unavailable.Set(id, "replacement");
            if (unavailable.Get(id) != "replacement") throw new Exception("A deferred-deletion marker prevented saving a new password.");
            SavedSecret? legacy = new("legacy-migration", DateTime.UtcNow.AddMinutes(1));
            var migrated = new CredentialRepository(() => root, _ => legacy, (_, value) => legacy = new(value, DateTime.UtcNow),
                _ => legacy = null, Protect, Unprotect);
            if (migrated.Get("legacy") != "legacy-migration") throw new Exception("Legacy credentials did not load.");
            legacy = null;
            if (migrated.Get("legacy") != "legacy-migration") throw new Exception("Legacy migration did not create the protected copy.");
            report.Add("PASS: encrypted file persistence, Credential Manager 1312 fallback, legacy migration, safe filenames and deferred deletion using isolated OS transports.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            if (Directory.Exists(root)) { foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) File.Delete(file); Directory.Delete(Path.Combine(root, "saved-credentials")); Directory.Delete(root); }
        }
    }
}
