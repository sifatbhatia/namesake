using Namesake.Core;
using Xunit;

namespace Namesake.Core.Tests;

public class SluggerTests
{
    [Theory]
    [InlineData("Pricing | Stripe", "pricing-stripe")]
    [InlineData("Москва — Википедия", "москва-википедия")]
    [InlineData("Hello, World!", "hello-world")]
    [InlineData("  multiple   spaces  ", "multiple-spaces")]
    [InlineData("café résumé", "cafe-resume")]
    [InlineData("C# rocks (mostly)", "c-rocks-mostly")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("---", "")]
    public void Slugifies(string? input, string expected)
    {
        Assert.Equal(expected, Slugger.Slugify(input));
    }

    [Fact]
    public void TrimsAtWordBoundary()
    {
        var trimmed = Slugger.Slugify("this is a very long title that goes on and on and should be trimmed neatly", 30);
        Assert.True(trimmed.Length <= 30);
        Assert.False(trimmed.EndsWith('-'));
    }

    [Fact]
    public void SignificantWordsDropsStopwordsAfterFirst()
    {
        Assert.Equal("report annual results", Slugger.SignificantWords("report the annual results", 5));
    }

    [Fact]
    public void SignificantWordsKeepsLeadingStopword()
    {
        // "The" is kept when it starts the phrase — otherwise titles like
        // "The Rust Programming Language" lose their first word.
        Assert.Equal("the rust", Slugger.SignificantWords("the rust", 2));
    }
}

public class PiiFilterTests
{
    [Theory]
    [InlineData("contact me at jane.doe@example.com please")]
    [InlineData("card 4242 4242 4242 4242")]
    [InlineData("call +1 (415) 555-0132 now")]
    [InlineData("sk-proj-abc123def456ghi789")]
    [InlineData("AKIAIOSFODNN7EXAMPLE")]
    [InlineData("password: hunter2")]
    [InlineData("ghp_16C2e42d8f9a0b1c2d3e4f5a6b7c8d9e0f1a")]
    public void DetectsPii(string text)
    {
        Assert.True(PiiFilter.ContainsPii(text));
    }

    [Theory]
    [InlineData("Meeting notes 2026-12-01")]
    [InlineData("Invoice #1024 total 1.299,99")]
    [InlineData("Stripe pricing page")]
    [InlineData("Flight departs 14:30 gate B7")]
    public void LeavesOrdinaryTextAlone(string text)
    {
        Assert.False(PiiFilter.ContainsPii(text));
    }

    [Fact]
    public void RedactionRemovesEmailKeepsRest()
    {
        var result = PiiFilter.Redact("write to jane@acme.com about the invoice");
        Assert.DoesNotContain("jane@acme.com", result);
        Assert.Contains("invoice", result);
    }

    [Fact]
    public void DatesSurviveRedaction()
    {
        Assert.Contains("2026-12-01", PiiFilter.Redact("notes 2026-12-01"));
    }

    [Fact]
    public void MostlySecretFlagsLoneEmail()
    {
        Assert.True(PiiFilter.IsMostlySecret("jane.doe@example.com"));
        Assert.False(PiiFilter.IsMostlySecret("email jane.doe@example.com about pricing tomorrow"));
    }
}

public class WindowTitleParserTests
{
    [Fact]
    public void BrowserSuffixIsStripped()
    {
        var parsed = WindowTitleParser.Parse("Pricing | Stripe - Google Chrome");
        Assert.True(parsed.HasContent);
        Assert.Equal("stripe", Slugger.Slugify(parsed.Segments[0]));
    }

    [Fact]
    public void BrandComesFirst()
    {
        var parsed = WindowTitleParser.Parse("Pricing | Stripe - Google Chrome");
        Assert.Equal(["Stripe", "Pricing"], parsed.Segments);
    }

    [Fact]
    public void FirefoxEmDashStripped()
    {
        var parsed = WindowTitleParser.Parse("Ownership - The Rust Programming Language — Mozilla Firefox");
        Assert.DoesNotContain(parsed.Segments, s => s.Contains("Firefox", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void NotificationCountStripped()
    {
        var parsed = WindowTitleParser.Parse("(3) Inbox - Gmail - Google Chrome");
        Assert.False(parsed.Segments[0].StartsWith('('));
    }

    [Fact]
    public void VsCodeKeepsProjectAndFile()
    {
        var parsed = WindowTitleParser.Parse("HeuristicNamer.cs - namesake - Visual Studio Code");
        Assert.Contains("namesake", parsed.Segments);
        Assert.Contains("HeuristicNamer", parsed.Segments);
    }

    [Fact]
    public void DocumentExtensionDropped()
    {
        var parsed = WindowTitleParser.Parse("quarterly-report.docx - Word");
        Assert.Contains(parsed.Segments, s => s == "quarterly-report");
    }

    [Fact]
    public void EmptyWhenNothingUseful()
    {
        Assert.False(WindowTitleParser.Parse("").HasContent);
        Assert.False(WindowTitleParser.Parse(null).HasContent);
        Assert.False(WindowTitleParser.Parse("Google Chrome").HasContent);
    }

    [Fact]
    public void UrlSegmentsLoseScheme()
    {
        var parsed = WindowTitleParser.Parse("https://example.com/docs/getting-started");
        Assert.True(parsed.HasContent);
        Assert.DoesNotContain(parsed.Segments, s => s.StartsWith("http", StringComparison.OrdinalIgnoreCase));
    }
}

public class HeuristicNamerTests
{
    private static CaptureContext Ctx(string? title = null, string? proc = null, string[]? ocr = null, NamingStyle style = NamingStyle.Clean) =>
        new()
        {
            WindowTitle = title,
            ProcessName = proc,
            OcrLines = ocr ?? [],
            TakenAt = new DateTimeOffset(2026, 12, 1, 14, 30, 22, TimeSpan.Zero),
            Style = style,
        };

    [Fact]
    public void StripePricingExample()
    {
        Assert.Equal("stripe-pricing", HeuristicNamer.Name(Ctx(title: "Pricing | Stripe - Google Chrome")));
    }

    [Fact]
    public void WikipediaExampleKeepsUnicode()
    {
        var name = HeuristicNamer.Name(Ctx(title: "Москва — Википедия — Mozilla Firefox"));
        Assert.Equal("википедия-москва", name);
    }

    [Fact]
    public void LongTitlesAreCompressed()
    {
        var name = HeuristicNamer.Name(Ctx(title: "Ownership - The Rust Programming Language - Google Chrome"));
        Assert.True(name.Length <= Slugger.MaxLength);
        Assert.Contains("ownership", name);
    }

    [Fact]
    public void FallsBackToOcrWhenNoTitle()
    {
        var name = HeuristicNamer.Name(Ctx(ocr: ["Invoice from Acme Corp", "Total due 1.299,99"]));
        Assert.StartsWith("invoice", name);
    }

    [Fact]
    public void FallsBackToTimestampWhenNothingKnown()
    {
        var name = HeuristicNamer.Name(Ctx());
        Assert.Equal("screenshot-2026-12-01-143022", name);
    }

    [Fact]
    public void DatedStylePrefixesDate()
    {
        var name = HeuristicNamer.Name(Ctx(title: "Pricing | Stripe - Google Chrome", style: NamingStyle.Dated));
        Assert.Equal("2026-12-01-stripe-pricing", name);
    }

    [Fact]
    public void PiiNeverLandsInName()
    {
        var name = HeuristicNamer.Name(Ctx(title: "message to jane.doe@acme-corp.com - Outlook"));
        Assert.DoesNotContain("jane", name);
        Assert.DoesNotContain("acme-corp.com", name);
    }

    [Fact]
    public void CardNumbersNeverLandInName()
    {
        var name = HeuristicNamer.Name(Ctx(ocr: ["payment 4242 4242 4242 4242 confirmed"]));
        Assert.DoesNotContain("4242", name);
    }

    [Fact]
    public void ProcessNameIsLastResort()
    {
        var name = HeuristicNamer.Name(Ctx(proc: "Teams"));
        Assert.Contains("teams", name);
    }
}

public class UniqueNameTests
{
    [Fact]
    public void FirstNameIsFree()
    {
        Assert.Equal("a.png", UniqueName.EnsureUnique("a", ".png", _ => false));
    }

    [Fact]
    public void CollisionsIncrement()
    {
        var taken = new HashSet<string> { "a.png", "a-2.png" };
        Assert.Equal("a-3.png", UniqueName.EnsureUnique("a", ".png", taken.Contains));
    }
}
