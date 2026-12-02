using System.Text.RegularExpressions;

namespace Namesake.Core;

/// <summary>
/// Finds private information — emails, phone and card numbers, keys, tokens,
/// passwords — in text that is about to become a file name or leave the machine.
/// Matches are removed before a name is chosen, so a file name never leaks them.
/// </summary>
public static class PiiFilter
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);

    // Emails: user@host.tld
    private static readonly Regex Email = new(
        @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}",
        RegexOptions.Compiled, Timeout);

    // Payment cards: 13-19 digits, optionally grouped by spaces or dashes.
    private static readonly Regex CardCandidate = new(
        @"\b(?:\d[ \-]?){13,19}\b",
        RegexOptions.Compiled, Timeout);

    // Phone candidates: digit-ish runs with separators; validated by digit count
    // below so plain dates (2026-12-01) and amounts survive.
    private static readonly Regex PhoneCandidate = new(
        @"(?<!\w)\+?\(?\d[\d\s().\-]{6,}\d(?!\w)",
        RegexOptions.Compiled, Timeout);

    // Dates and times are never private: 2026-12-01, 12/01/2026, 14:30.
    private static readonly Regex DateLike = new(
        @"^\d{1,4}[\-/.:]\d{1,2}([\-/.:]\d{1,4})?$",
        RegexOptions.Compiled, Timeout);

    // API keys and tokens: well-known prefixes and long secret-looking runs.
    private static readonly Regex KeyOrToken = new(
        @"\b(?:sk|pk|api|key|token|secret|ghp|gho|ghu|ghs|ghr|github_pat|glpat|xox[baprs]|AKIA|ASIA|ya29|AIza|hf_|npm_|pypi_|dop_v1)[\-_][A-Za-z0-9_\-]{8,}\b" +
        @"|\b(?:AKIA|ASIA)[A-Z0-9]{16}\b" +
        @"|\b[A-Za-z0-9_\-]{32,}\b" +
        @"|\beyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{5,}\b",
        RegexOptions.Compiled, Timeout);

    // "password: hunter2" style assignments — the value is dropped with the label.
    private static readonly Regex SecretAssignment = new(
        @"\b(?:password|passwd|pwd|passphrase|api[\-_]?key|secret|token)\s*[:=]\s*\S+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, Timeout);

    private static bool IsPhone(Match match)
    {
        var text = match.Value.Trim();
        if (DateLike.IsMatch(text)) return false;
        var digits = text.Count(char.IsDigit);
        if (digits is < 9 or > 15) return false;
        // A bare run of digits with no phone-ish decoration is more likely an
        // id or an amount; require a +, parentheses or separators when short.
        var decorated = text.Contains('+') || text.Contains('(') || text.Contains(' ') || text.Contains('-');
        return digits >= 10 || decorated;
    }

    private static bool IsCard(Match match)
    {
        var digits = match.Value.Count(char.IsDigit);
        return digits is >= 13 and <= 19;
    }

    private static string ReplaceWhere(Regex regex, string input, Func<Match, bool> predicate)
    {
        return regex.Replace(input, m => predicate(m) ? " " : m.Value);
    }

    /// <summary>True when the text contains anything that looks private.</summary>
    public static bool ContainsPii(string text)
    {
        if (Email.IsMatch(text) || KeyOrToken.IsMatch(text) || SecretAssignment.IsMatch(text)) return true;
        if (CardCandidate.Matches(text).Any(IsCard)) return true;
        if (PhoneCandidate.Matches(text).Any(IsPhone)) return true;
        return false;
    }

    /// <summary>
    /// Returns the text with every private-looking span removed. Remaining
    /// whitespace is collapsed by the caller (the slugger does it anyway).
    /// </summary>
    public static string Redact(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        text = SecretAssignment.Replace(text, " ");
        text = Email.Replace(text, " ");
        text = KeyOrToken.Replace(text, " ");
        text = ReplaceWhere(CardCandidate, text, IsCard);
        text = ReplaceWhere(PhoneCandidate, text, IsPhone);
        return text;
    }

    /// <summary>
    /// A whole candidate phrase is unusable when it is mostly a secret
    /// (e.g. a single email address or a lone long number). Phrases that merely
    /// mention private data survive with the private span redacted.
    /// </summary>
    public static bool IsMostlySecret(string phrase)
    {
        var redacted = Redact(phrase);
        var letters = redacted.Count(char.IsLetterOrDigit);
        return letters < 3;
    }
}
