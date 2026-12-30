using System.Security.Cryptography;
using System.Text.Json;

namespace CodeReviewer.Diagnostics;

/// <summary>One raw MSBuild message. The path is repository-relative, or null when no file is known.</summary>
internal sealed record BuildDiagnostic(string? Path, int? Line, bool IsError, string Code, string Message)
{
    // Match across renames and line shifts without storing source paths or raw compiler messages in the cache.
    public string Fingerprint(string? basePath)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(new { basePath, IsError, Code, Message });
        return Convert.ToHexStringLower(SHA256.HashData(data));
    }
}
