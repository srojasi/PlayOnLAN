using System.Security.Cryptography;

namespace PlayOnLAN.Core;

public static class Credentials
{
    private const string TestAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";

    public static string Generate(bool development)
    {
        if (!development) return Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        return new string(Enumerable.Range(0, 8).Select(_ => TestAlphabet[RandomNumberGenerator.GetInt32(TestAlphabet.Length)]).ToArray());
    }
}

public static class NetworkSettings
{
    private static readonly System.Text.UTF8Encoding StrictUtf8 = new(false, true);

    public static string? Validate(string ssid, string password)
    {
        if (ssid is null) return "Network name must be 1-32 UTF-8 bytes.";
        try
        {
            if (StrictUtf8.GetByteCount(ssid) is < 1 or > 32)
                return "Network name must be 1-32 UTF-8 bytes.";
        }
        catch (System.Text.EncoderFallbackException) { return "Network name must be valid UTF-8 and 1-32 bytes."; }
        if (password is null || password.Length is < 8 or > 63 || password.Any(c => c is < ' ' or > '~'))
            return "Password must be 8-63 printable ASCII characters.";
        return null;
    }
}
