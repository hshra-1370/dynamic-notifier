using System.Security.Cryptography;
using System.Text;
using NotchIsland.Core.Models;

namespace NotchIsland.Core.Services;

/// <summary>
/// Provides DPAPI-backed per-Windows-user encryption for local clipboard history persistence.
/// </summary>
public interface IClipboardCrypto
{
    byte[] Protect(byte[] plaintext);
    byte[] Unprotect(byte[] ciphertext);
}

public sealed class DpapiClipboardCrypto : IClipboardCrypto
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("NotchIsland.ClipboardHistory.v1");

    public byte[] Protect(byte[] plaintext) =>
        ProtectedData.Protect(plaintext, Entropy, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] ciphertext) =>
        ProtectedData.Unprotect(ciphertext, Entropy, DataProtectionScope.CurrentUser);
}

public static class ClipboardFilter
{
    private static readonly HashSet<string> BlockedPasswordManagerProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "1password",
        "1password-browser-helper",
        "bitwarden",
        "keepass",
        "keepassxc",
        "dashlane",
        "lastpass",
        "enpass",
        "protonpass",
        "proton pass",
        "roboform",
        "nordpass",
        "keeper",
        "passbolt"
    };

    public static bool IsBlockedPasswordManagerProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        var normalized = Path.GetFileNameWithoutExtension(processName.Trim());
        return BlockedPasswordManagerProcesses.Contains(normalized);
    }

    public static ClipboardItemKind ClassifyText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return ClipboardItemKind.Text;
        }

        var trimmed = text.Trim();
        if (!trimmed.Contains(' ', StringComparison.Ordinal) &&
            !trimmed.Contains('\n', StringComparison.Ordinal) &&
            Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
             uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            return ClipboardItemKind.Link;
        }

        return ClipboardItemKind.Text;
    }

    public static string BuildPreviewText(string? rawText, int maxLength = 140)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return string.Empty;
        }

        var compact = string.Join(
            ' ',
            rawText.Trim().Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries));

        return compact.Length <= maxLength
            ? compact
            : $"{compact[..(maxLength - 1)]}…";
    }

    public static string ComputeTextHash(ClipboardItemKind kind, string text) =>
        ComputeHash(Encoding.UTF8.GetBytes($"{(int)kind}:{text}"));

    public static string ComputeFilesHash(IEnumerable<string> paths)
    {
        var joined = string.Join('|', paths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
        return ComputeHash(Encoding.UTF8.GetBytes($"files:{joined}"));
    }

    public static string ComputeHash(ReadOnlySpan<byte> bytes)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(bytes, hash);
        return Convert.ToHexString(hash);
    }
}
