using Windows.Security.Credentials;

namespace Caption.App.Services;

/// <summary>
/// BYOK keys live in the Windows Credential Vault, never in settings.json,
/// never in logs. One entry per provider: "caption-openai" and friends.
/// </summary>
public static class VaultService
{
    private static string ResourceFor(string provider) => $"caption-{provider}-key";

    public static void SetKey(string provider, string key)
    {
        var vault = new PasswordVault();
        RemoveKey(provider);
        vault.Add(new PasswordCredential(ResourceFor(provider), provider, key));
    }

    public static string? GetKey(string provider)
    {
        try
        {
            var vault = new PasswordVault();
            var credential = vault.Retrieve(ResourceFor(provider), provider);
            credential.RetrievePassword();
            return string.IsNullOrEmpty(credential.Password) ? null : credential.Password;
        }
        catch
        {
            return null;
        }
    }

    public static bool HasKey(string provider) => GetKey(provider) != null;

    public static void RemoveKey(string provider)
    {
        try
        {
            var vault = new PasswordVault();
            var credential = vault.Retrieve(ResourceFor(provider), provider);
            vault.Remove(credential);
        }
        catch
        {
            // Nothing stored — nothing to remove.
        }
    }
}
