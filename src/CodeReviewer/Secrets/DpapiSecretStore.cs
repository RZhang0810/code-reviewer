using System.Security.Cryptography;
using System.Text;

namespace CodeReviewer.Secrets;

/// <summary>
/// Keeps each secret in its own file, encrypted with DPAPI for the current Windows account. The reference name is part
/// of the encryption input, so a file cannot stand in for another reference.
/// </summary>
internal sealed class DpapiSecretStore(AppPaths paths, KnownSecrets knownSecrets, ILogger<DpapiSecretStore> logger)
    : ISecretStore
{
    private const string FileExtension = ".dpapi";
    private const string Purpose = "CodeReviewer.SecretStore.v1";
    private const int MaxValueLength = 4096;
    private const int MaxFileBytes = 64 * 1024;

    public bool Exists(string reference) => SafeName.IsValid(reference) && File.Exists(GetPath(reference));

    public string? TryRead(string reference)
    {
        if (!SafeName.IsValid(reference))
        {
            return null;
        }

        try
        {
            string value = Decrypt(reference, PrivateStorage.ReadAllBytes(GetPath(reference), MaxFileBytes));
            knownSecrets.Add(value);
            return value;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception exception) when (exception is CryptographicException
            or IOException
            or InvalidDataException
            or UnauthorizedAccessException)
        {
            logger.LogWarning(
                "The secret {Reference} cannot be read by this Windows account ({Reason}).",
                reference,
                exception.GetType().Name);
            return null;
        }
    }

    /// <summary>Stores the value without surrounding white space, which is a common mistake when pasting a token.</summary>
    public void Write(string reference, string value)
    {
        string path = GetValidatedPath(reference);
        string secret = value.Trim();
        if (secret.Length is < KnownSecrets.MinimumLength or > MaxValueLength || secret.Any(char.IsControl))
        {
            throw new ArgumentException(
                $"A secret must have {KnownSecrets.MinimumLength} to {MaxValueLength} characters on one line.",
                nameof(value));
        }

        knownSecrets.Add(secret);
        byte[] encrypted = Encrypt(reference, secret);
        PrivateStorage.CreateDirectory(paths.DataDirectory);
        PrivateStorage.CreateDirectory(paths.SecretsDirectory);
        PrivateStorage.WriteAtomically(path, encrypted);
    }

    public bool Delete(string reference)
    {
        string path = GetValidatedPath(reference);
        if (!File.Exists(path))
        {
            return false;
        }

        File.Delete(path);
        return true;
    }

    private string GetValidatedPath(string reference) =>
        SafeName.IsValid(reference)
            ? GetPath(reference)
            : throw new ArgumentException($"The secret reference is not valid. {SafeName.Rule}", nameof(reference));

    private string GetPath(string reference) => Path.Combine(paths.SecretsDirectory, reference + FileExtension);

    private static byte[] Encrypt(string reference, string value)
    {
        byte[] plain = Encoding.UTF8.GetBytes(value);
        try
        {
            return ProtectedData.Protect(plain, CreateEntropy(reference), DataProtectionScope.CurrentUser);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    private static string Decrypt(string reference, byte[] encrypted)
    {
        byte[] plain = ProtectedData.Unprotect(encrypted, CreateEntropy(reference), DataProtectionScope.CurrentUser);
        try
        {
            return Encoding.UTF8.GetString(plain);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>File names ignore case on Windows, so the reference is lowered to give the same result for both spellings.</summary>
    private static byte[] CreateEntropy(string reference) =>
        SHA256.HashData(Encoding.UTF8.GetBytes($"{Purpose}\n{reference.ToLowerInvariant()}"));
}
