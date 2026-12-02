using System.Globalization;
using System.Text;

namespace Namesake.Core;

/// <summary>
/// Turns free text into a tidy lowercase file-name slug:
/// "Pricing | Stripe" → "pricing-stripe", "Москва — Википедия" → "москва-википедия".
/// Unicode letters are kept (file systems handle them fine); punctuation and
/// symbols collapse into single dashes.
/// </summary>
public static class Slugger
{
    public const int MaxLength = 72;

    public static string Slugify(string? text, int maxLength = MaxLength)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;

        // Fold accents (é → e) but keep non-Latin scripts as they are.
        var normalized = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.ToLowerInvariant(c));
        }

        var result = new StringBuilder(sb.Length);
        var lastWasDash = false;
        foreach (var c in sb.ToString())
        {
            if (char.IsLetterOrDigit(c))
            {
                result.Append(c);
                lastWasDash = false;
            }
            else if (!lastWasDash && result.Length > 0)
            {
                result.Append('-');
                lastWasDash = true;
            }
        }

        var slug = result.ToString().Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal))
            slug = slug.Replace("--", "-", StringComparison.Ordinal);

        if (slug.Length > maxLength)
            slug = TrimAtWordBoundary(slug, maxLength);
        return slug;
    }

    /// <summary>Cut at the last dash before the limit so words are not halved.</summary>
    private static string TrimAtWordBoundary(string slug, int maxLength)
    {
        var cut = slug[..maxLength];
        var lastDash = cut.LastIndexOf('-');
        // Only trim back to a dash when it does not throw away most of the name.
        if (lastDash > maxLength / 2) cut = cut[..lastDash];
        return cut.Trim('-');
    }

    /// <summary>
    /// Picks the most meaningful words from a phrase, dropping filler.
    /// Used when a long title or OCR line has to shrink to a few words.
    /// </summary>
    public static string SignificantWords(string text, int maxWords)
    {
        // Redact before splitting: card numbers and keys span several words.
        var words = PiiFilter.Redact(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>();
        foreach (var word in words)
        {
            if (kept.Count >= maxWords) break;
            var clean = word.Trim();
            if (clean.Length == 0) continue;
            if (IsStopWord(clean) && kept.Count > 0) continue;
            if (PiiFilter.IsMostlySecret(clean)) continue;
            kept.Add(PiiFilter.Redact(clean));
        }
        return string.Join(' ', kept);
    }

    private static bool IsStopWord(string word) => word.ToLowerInvariant() switch
    {
        "the" or "a" or "an" or "and" or "or" or "of" or "to" or "in" or "on" or
        "for" or "with" or "at" or "by" or "is" or "it" or "as" or "be" => true,
        _ => false,
    };
}
