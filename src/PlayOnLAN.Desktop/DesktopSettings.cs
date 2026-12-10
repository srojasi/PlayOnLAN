using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PlayOnLAN.Desktop;

public sealed class DesktopSettings
{
    public int Version { get; set; } = 1;
    public string NetworkName { get; set; } = "PlayOnLAN";
    public bool Dedicated { get; set; }
    public bool RememberPassword { get; set; }
    public bool MinimizeToTray { get; set; }
    public string CloseBehavior { get; set; } = "Ask";
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public double Width { get; set; } = 590;
    public double Height { get; set; } = 780;
}

public interface IPasswordProtector
{
    byte[] Protect(byte[] plaintext);
    byte[] Unprotect(byte[] ciphertext);
}

// DPAPI uses the current user's Windows credentials; no machine-wide scope or plaintext fallback.
public sealed class CurrentUserPasswordProtector : IPasswordProtector
{
    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);

    public byte[] Protect(byte[] plaintext) => Transform(plaintext, true);
    public byte[] Unprotect(byte[] ciphertext) => Transform(ciphertext, false);
    private static byte[] Transform(byte[] bytes, bool protect)
    {
        var input = new Blob { Size = bytes.Length, Data = Marshal.AllocHGlobal(bytes.Length) };
        Blob output = default;
        try
        {
            Marshal.Copy(bytes, 0, input.Data, bytes.Length);
            bool success = protect
                ? CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!success) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, result.Length);
            return result;
        }
        finally
        {
            if (input.Data != IntPtr.Zero) { Marshal.Copy(new byte[bytes.Length], 0, input.Data, bytes.Length); Marshal.FreeHGlobal(input.Data); }
            if (output.Data != IntPtr.Zero) { Marshal.Copy(new byte[output.Size], 0, output.Data, output.Size); LocalFree(output.Data); }
        }
    }
}

public sealed class DesktopSettingsStore(string directory, IPasswordProtector protector)
{
    private string SettingsPath => Path.Combine(directory, "settings.json");
    private string PasswordPath => Path.Combine(directory, "password.dat");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    public DesktopSettings Load()
    {
        try
        {
            var settings = JsonSerializer.Deserialize<DesktopSettings>(File.ReadAllText(SettingsPath), JsonOptions);
            return settings is { Version: 1 } ? settings : new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return new(); }
    }

    public string? LoadPassword(DesktopSettings settings)
    {
        if (!settings.RememberPassword) return null;
        byte[]? bytes = null;
        try { bytes = protector.Unprotect(File.ReadAllBytes(PasswordPath)); return Encoding.UTF8.GetString(bytes); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or System.ComponentModel.Win32Exception) { return null; }
        finally { if (bytes is not null) CryptographicOperations.ZeroMemory(bytes); }
    }

    public void Save(DesktopSettings settings, string password)
    {
        Directory.CreateDirectory(directory);
        if (settings.RememberPassword)
        {
            byte[] plaintext = Encoding.UTF8.GetBytes(password);
            try { AtomicWrite(PasswordPath, protector.Protect(plaintext)); }
            finally { CryptographicOperations.ZeroMemory(plaintext); }
        }
        else ForgetPassword();
        AtomicWrite(SettingsPath, JsonSerializer.SerializeToUtf8Bytes(settings, JsonOptions));
    }
    public void ForgetPassword() { if (File.Exists(PasswordPath)) File.Delete(PasswordPath); }
    private static void AtomicWrite(string path, byte[] content)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temporary, content); File.Move(temporary, path, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
