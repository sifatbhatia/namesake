namespace Namesake.Core;

/// <summary>How a capture's file name is assembled.</summary>
public enum NamingStyle
{
    /// <summary>stripe-pricing.png — just the subject.</summary>
    Clean,
    /// <summary>2026-12-01-stripe-pricing.png — date first, then the subject.</summary>
    Dated,
}

/// <summary>Everything the namer knows about a capture.</summary>
public sealed record CaptureContext
{
    /// <summary>Title of the captured window, when one could be picked out.</summary>
    public string? WindowTitle { get; init; }
    /// <summary>Process that owns the window, e.g. "msedge", "Code", "WINWORD".</summary>
    public string? ProcessName { get; init; }
    /// <summary>Text read off the image, in reading order, biggest lines first.</summary>
    public IReadOnlyList<string> OcrLines { get; init; } = [];
    public DateTimeOffset TakenAt { get; init; } = DateTimeOffset.Now;
    public NamingStyle Style { get; init; } = NamingStyle.Clean;
}

/// <summary>
/// Names a screenshot from what is in it — the window it came from first,
/// the words on screen when there is no window, a timestamp when there is nothing.
/// Never produces a name with private information in it.
/// </summary>
public static class HeuristicNamer
{
    private const int MaxSubjectWords = 6;

    public static string Name(CaptureContext context)
    {
        var subject = SubjectFromTitle(context.WindowTitle)
                   ?? SubjectFromOcr(context.OcrLines)
                   ?? SubjectFromProcess(context.ProcessName);

        var datePrefix = context.TakenAt.ToString("yyyy-MM-dd");

        if (subject is null)
            return $"screenshot-{context.TakenAt:yyyy-MM-dd-HHmmss}";

        var slug = Slugger.Slugify(subject);
        if (slug.Length == 0)
            return $"screenshot-{context.TakenAt:yyyy-MM-dd-HHmmss}";

        return context.Style switch
        {
            NamingStyle.Dated => $"{datePrefix}-{slug}",
            _ => slug,
        };
    }

    /// <summary>Brand-first segments of a window title, compressed to a few words.</summary>
    private static string? SubjectFromTitle(string? title)
    {
        var parsed = WindowTitleParser.Parse(title);
        if (!parsed.HasContent) return null;

        var parts = new List<string>();
        var wordsLeft = MaxSubjectWords;
        foreach (var segment in parsed.Segments)
        {
            if (wordsLeft <= 0) break;
            var words = Slugger.SignificantWords(segment, wordsLeft);
            if (words.Length == 0) continue;
            wordsLeft -= words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            parts.Add(words);
        }

        return parts.Count > 0 ? string.Join(' ', parts) : null;
    }

    /// <summary>The biggest lines on screen, compressed — used when no window title helps.</summary>
    private static string? SubjectFromOcr(IReadOnlyList<string> lines)
    {
        if (lines.Count == 0) return null;
        var joined = string.Join(' ', lines.Take(4));
        var words = Slugger.SignificantWords(joined, MaxSubjectWords);
        return words.Length > 0 ? words : null;
    }

    /// <summary>Last resort before a bare timestamp: the app that was captured.</summary>
    private static string? SubjectFromProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return null;
        var clean = processName.Trim();
        // Process names like "msedge" or "WINWORD" are noise on their own;
        // they only help when nothing else exists, lowercased for the slug.
        return clean.Length >= 3 ? clean : null;
    }
}
