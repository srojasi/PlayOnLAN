using System.IO;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;
using PlayOnLAN.Core;
using QRCoder;

namespace PlayOnLAN.Desktop;

public static class WifiQrCode
{
    // Wi-Fi Direct specifies WPA2-Personal for legacy clients. "WPA" is the
    // interoperable Wi-Fi QR token; this is not a runtime radio observation.
    public static string CreatePayload(string ssid, string password)
    {
        if (NetworkSettings.Validate(ssid, password) is not null) throw new ArgumentException("Invalid network credentials.");
        string payload = new PayloadGenerator.WiFi(ssid, password, PayloadGenerator.WiFi.Authentication.WPA).ToString();
        const string prefix = "WIFI:T:WPA;S:";
        if (!payload.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidOperationException("Unexpected Wi-Fi payload format.");
        int ssidEnd = FindUnescapedSemicolon(payload, prefix.Length);
        if (!payload.AsSpan(ssidEnd).StartsWith(";P:", StringComparison.Ordinal)) throw new InvalidOperationException("Unexpected Wi-Fi payload format.");
        int passwordStart = ssidEnd + 3;
        int passwordEnd = FindUnescapedSemicolon(payload, passwordStart);
        if (passwordEnd != payload.Length - 2 || payload[^1] != ';') throw new InvalidOperationException("Unexpected Wi-Fi payload format.");
        // QRCoder 1.9 escapes delimiters but not literal quotes. Only fix fields
        // containing quotes, leaving its quoted hexadecimal-field handling intact.
        string nameField = payload[prefix.Length..ssidEnd];
        string passwordField = payload[passwordStart..passwordEnd];
        if (ssid.Contains('"')) nameField = nameField.Replace("\"", "\\\"", StringComparison.Ordinal);
        if (password.Contains('"')) passwordField = passwordField.Replace("\"", "\\\"", StringComparison.Ordinal);
        return prefix + nameField + ";P:" + passwordField + ";;";
    }
    private static int FindUnescapedSemicolon(string value, int start)
    {
        for (int i = start; i < value.Length; i++)
        {
            if (value[i] == '\\') { i++; continue; }
            if (value[i] == ';') return i;
        }
        throw new InvalidOperationException("Unexpected Wi-Fi payload format.");
    }
    public static BitmapSource CreateImage(string ssid, string password)
    {
        string payload = CreatePayload(ssid, password);
        using var data = QRCodeGenerator.GenerateQrCode(payload, QRCodeGenerator.ECCLevel.M, forceUtf8: true, utf8BOM: false, eciMode: QRCodeGenerator.EciMode.Utf8);
        using var renderer = new PngByteQRCode(data);
        byte[] png = renderer.GetGraphic(8, drawQuietZones: true);
        try
        {
            using var stream = new MemoryStream(png, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.StreamSource = stream; bitmap.EndInit(); bitmap.Freeze();
            return bitmap;
        }
        finally { CryptographicOperations.ZeroMemory(png); }
    }
}
