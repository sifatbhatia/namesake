using System.Text.RegularExpressions;

namespace Namesake.Core;

/// <summary>
/// Reads a window title the way a person would. "Pricing | Stripe - Google Chrome"
/// becomes the segments [stripe, pricing] — brand first, noise gone — ready to slug.
/// </summary>
public static class WindowTitleParser
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);

    // Separators sites and apps use between the subject and the brand.
    private static readonly Regex Separator = new(
        @"\s(?:\-|—|–|\||·|::|«|»|›)\s",
        RegexOptions.Compiled, Timeout);

    // Leading noise: notification counts "(3) ", unread dots "● ", unsaved markers "* ".
    private static readonly Regex LeadingNoise = new(
        @"^[\s*●•·]*(?:\(\d+\)\s*)?",
        RegexOptions.Compiled, Timeout);

    private static readonly Regex UrlScheme = new(
        @"^https?://(?:www\.)?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, Timeout);

    private static readonly Regex KnownExtension = new(
        @"\.(png|jpe?g|gif|bmp|webp|svg|txt|md|docx?|xlsx?|pptx?|pdf|csv|zip|cs|csproj|slnx?|ts|tsx|js|jsx|py|rs|go|java|cpp|h|html?|css|json|ya?ml|xml|sql|log)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, Timeout);

    // Segments that name the container, never the content: browsers and app
    // suffixes that add nothing to a file name. Matching is exact (the whole
    // segment), case-insensitive.
    private static readonly HashSet<string> NoiseSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "google chrome", "mozilla firefox", "microsoft edge", "brave", "opera",
        "vivaldi", "arc", "chromium", "internet explorer", "firefox", "chrome", "edge",
        "visual studio code", "visual studio", "notepad", "word", "excel", "powerpoint",
        "outlook", "paint", "notepad++", "windows powershell", "command prompt", "terminal",
        "incognito", "inprivate", "private browsing", "private",
    };

    // Private-mode markers browsers fold into the title.
    private static readonly Regex PrivateMode = new(
        @"\s*[\(\[](?:incognito|inprivate|private(?: browsing)?)[\)\]]\s*",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, Timeout);

    public sealed class ParsedTitle
    {
        /// <summary>Segments in naming order — brand first when one was found, then subject.</summary>
        public required IReadOnlyList<string> Segments { get; init; }
        public required bool HasContent { get; init; }
    }

    public static ParsedTitle Parse(string? rawTitle)
    {
        if (string.IsNullOrWhiteSpace(rawTitle))
            return new ParsedTitle { Segments = [], HasContent = false };

        var title = LeadingNoise.Replace(rawTitle.Trim(), "");
        title = PrivateMode.Replace(title, " ");

        var segments = Separator.Split(title)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Where(s => !NoiseSegments.Contains(s))
            .Select(s => UrlScheme.Replace(s, ""))
            .Select(s => KnownExtension.Replace(s, ""))
            .Select(s => s.Trim().Trim('.', '-', ' '))
            .Where(s => s.Length > 1)
            .Where(s => !PiiFilter.IsMostlySecret(s))
            .Select(PiiFilter.Redact)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();

        if (segments.Count == 0)
            return new ParsedTitle { Segments = [], HasContent = false };

        // Brand-first ordering: when the last segment is short it is usually the
        // site or the workspace ("Pricing | Stripe", "general | MyTeam"), and names
        // read better as stripe-pricing than pricing-stripe.
        if (segments.Count > 1)
        {
            var last = segments[^1];
            var wordCount = last.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            if (wordCount <= 3 && last.Length <= 28)
            {
                segments.RemoveAt(segments.Count - 1);
                segments.Insert(0, last);
            }
        }

        return new ParsedTitle { Segments = segments, HasContent = true };
    }
}
