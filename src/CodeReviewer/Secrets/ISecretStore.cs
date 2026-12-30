namespace CodeReviewer.Secrets;

/// <summary>Secrets encrypted for the current Windows account with DPAPI, addressed by reference name.</summary>
public interface ISecretStore
{
    bool Exists(string reference);

    /// <summary>Returns the value, or null when it is missing or cannot be decrypted by this account.</summary>
    string? TryRead(string reference);

    void Write(string reference, string value);

    bool Delete(string reference);
}
