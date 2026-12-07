using System.Security.Cryptography;
using System.Text;

namespace LlmFitWindows.Core.Settings;

/// <summary>Encrypts and decrypts secret setting values bound to the current Windows user on this PC.</summary>
public interface ISecretProtector
{
    /// <summary>Returns an encrypted base64 representation of <paramref name="plainText"/>.</summary>
    string Protect(string plainText);

    /// <summary>Decrypts <paramref name="protectedBase64"/>. Returns false (never throws) if the value is corrupt
    /// or was protected on another PC or Windows user account.</summary>
    bool TryUnprotect(string protectedBase64, out string? plainText);
}

/// <summary>Windows DPAPI protector using <see cref="ProtectedData"/> with <see cref="DataProtectionScope.CurrentUser"/>.</summary>
public sealed class DpapiSecretProtector : ISecretProtector
{
    public static DpapiSecretProtector Instance { get; } = new();

    private static readonly byte[] Entropy = "LlmFitWindows.Core.Settings.LmStudioApiKey.v1"u8.ToArray();

    public string Protect(string plainText)
    {
        ArgumentNullException.ThrowIfNull(plainText);
        var bytes = Encoding.UTF8.GetBytes(plainText);
        var protectedBytes = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(protectedBytes);
    }

    public bool TryUnprotect(string protectedBase64, out string? plainText)
    {
        plainText = null;
        if (string.IsNullOrWhiteSpace(protectedBase64)) return false;
        try
        {
            var protectedBytes = Convert.FromBase64String(protectedBase64.Trim());
            var plainBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
            var decoded = Encoding.UTF8.GetString(plainBytes);
            if (string.IsNullOrWhiteSpace(decoded)) return false;
            plainText = decoded;
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or PlatformNotSupportedException or ArgumentException)
        {
            return false;
        }
    }
}
