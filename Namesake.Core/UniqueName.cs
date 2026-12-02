namespace Namesake.Core;

/// <summary>
/// Keeps file names unique inside a folder: "stripe-pricing.png",
/// then "stripe-pricing-2.png", "stripe-pricing-3.png" — never an overwrite.
/// </summary>
public static class UniqueName
{
    public static string EnsureUnique(string baseName, string extension, Func<string, bool> exists)
    {
        var candidate = $"{baseName}{extension}";
        if (!exists(candidate)) return candidate;

        for (var i = 2; i < 1000; i++)
        {
            candidate = $"{baseName}-{i}{extension}";
            if (!exists(candidate)) return candidate;
        }

        // Practically unreachable: fall back to a timestamp so nothing is ever lost.
        return $"{baseName}-{DateTimeOffset.Now:HHmmss}{extension}";
    }
}
