using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Wayline;

internal sealed record SavedSecret(string Value, DateTime WrittenUtc);

public static class Vault
{
    static readonly CredentialRepository repository = new(() => Store.DirectoryPath,
        CredentialManagerStore.ReadSnapshot, CredentialManagerStore.Set, CredentialManagerStore.Remove,
        WindowsDataProtection.Protect, WindowsDataProtection.Unprotect);
    public static string Get(string id) => repository.Get(id);
    public static void Set(string id, string value) => repository.Set(id, value);
    public static void Remove(string id) => repository.Remove(id);
    internal static bool SessionUnavailable(Exception e) => e is Win32Exception { NativeErrorCode: 1312 };
}

// Both copies remain protected by Windows for the current user. The DPAPI copy
// also works when an interactive scheduled task cannot access Credential Manager.
internal sealed class CredentialRepository(
    Func<string> directory, Func<string, SavedSecret?> readLegacy,
    Action<string, string> writeLegacy, Action<string> removeLegacy,
    Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect)
{
    string Folder => Path.Combine(directory(), "saved-credentials");
    string FileName(string id) => Path.Combine(Folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("Routeweave/" + id))).ToLowerInvariant() + ".bin");
    static bool StorageError(Exception e) => e is Win32Exception or IOException or UnauthorizedAccessException or CryptographicException;
    public string Get(string id)
    {
        string path = FileName(id);
        if (File.Exists(path + ".deleted"))
        {
            try { removeLegacy(id); File.Delete(path + ".deleted"); }
            catch (Exception e) when (StorageError(e)) { }
            return "";
        }
        SavedSecret? local = null, legacy = null;
        Exception? localError = null, legacyError = null;
        if (File.Exists(path))
        {
            try
            {
                byte[] plain = unprotect(File.ReadAllBytes(path));
                try { local = new SavedSecret(Encoding.Unicode.GetString(plain), File.GetLastWriteTimeUtc(path)); }
                finally { CryptographicOperations.ZeroMemory(plain); }
            }
            catch (Exception e) when (StorageError(e)) { localError = e; }
        }
        try { legacy = readLegacy(id); }
        catch (Exception e) when (StorageError(e)) { legacyError = e; }
        if (legacy != null && (local == null || legacy.WrittenUtc > local.WrittenUtc))
        {
            // Migrate existing installations without prompting for the password.
            if (local?.Value != legacy.Value) try { WriteProtected(path, legacy.Value); } catch (Exception e) when (StorageError(e)) { }
            return legacy.Value;
        }
        if (local != null) return local.Value;
        if (legacyError != null) throw legacyError;
        if (localError != null) throw localError;
        return "";
    }
    public void Set(string id, string value)
    {
        if (value.Length == 0) { Remove(id); return; }
        string path = FileName(id);
        bool written = false;
        Exception? failure = null;
        try { WriteProtected(path, value); written = true; }
        catch (Exception e) when (StorageError(e)) { failure = e; }
        try { writeLegacy(id, value); written = true; }
        catch (Exception e) when (StorageError(e)) { if (failure == null || Vault.SessionUnavailable(e)) failure = e; }
        if (!written) throw failure ?? new IOException("Windows secure password storage is unavailable.");
        if (File.Exists(path + ".deleted")) File.Delete(path + ".deleted");
    }
    void WriteProtected(string path, string value)
    {
        byte[] plain = Encoding.Unicode.GetBytes(value);
        byte[] encrypted;
        try { encrypted = protect(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
        Directory.CreateDirectory(Folder);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temp, encrypted); File.Move(temp, path, true); }
        finally { File.Delete(temp); }
    }
    public void Remove(string id)
    {
        string path = FileName(id);
        // Tombstones prevent a stale legacy copy from coming back after a deferred deletion.
        Directory.CreateDirectory(Folder); File.WriteAllBytes(path + ".deleted", []); File.Delete(path);
        try { removeLegacy(id); File.Delete(path + ".deleted"); }
        catch (Win32Exception e) when (e.NativeErrorCode == 1312) { }
    }
}

internal static class WindowsDataProtection
{
    [StructLayout(LayoutKind.Sequential)] struct Blob { public int Length; public IntPtr Data; }
    static readonly byte[] entropy = SHA256.HashData(Encoding.UTF8.GetBytes("Wayline desktop credential storage v1"));
    public static byte[] Protect(byte[] value) => Transform(value, true);
    public static byte[] Unprotect(byte[] value) => Transform(value, false);
    static byte[] Transform(byte[] value, bool encrypt)
    {
        var input = new Blob { Length = value.Length, Data = Marshal.AllocHGlobal(value.Length) };
        var purpose = new Blob { Length = entropy.Length, Data = Marshal.AllocHGlobal(entropy.Length) };
        Blob output = default;
        try
        {
            Marshal.Copy(value, 0, input.Data, value.Length); Marshal.Copy(entropy, 0, purpose.Data, entropy.Length);
            // No LOCAL_MACHINE flag: only this Windows user's profile can decrypt the file.
            bool ok = encrypt ? CryptProtectData(ref input, null, ref purpose, IntPtr.Zero, IntPtr.Zero, 1, out output)
                              : CryptUnprotectData(ref input, IntPtr.Zero, ref purpose, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
            byte[] result = new byte[output.Length]; Marshal.Copy(output.Data, result, 0, result.Length); return result;
        }
        finally
        {
            for (int i = 0; i < input.Length; i++) Marshal.WriteByte(input.Data, i, 0);
            Marshal.FreeHGlobal(input.Data); Marshal.FreeHGlobal(purpose.Data);
            if (output.Data != IntPtr.Zero) { for (int i = 0; i < output.Length; i++) Marshal.WriteByte(output.Data, i, 0); LocalFree(output.Data); }
        }
    }
    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CryptProtectData(ref Blob data, string? description, ref Blob entropy, IntPtr reserved, IntPtr prompt, uint flags, out Blob output);
    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CryptUnprotectData(ref Blob data, IntPtr description, ref Blob entropy, IntPtr reserved, IntPtr prompt, uint flags, out Blob output);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);
}
