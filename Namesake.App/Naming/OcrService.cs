using Windows.Media.Ocr;
using Namesake.App.Capture;

namespace Namesake.App.Naming;

/// <summary>
/// Reads the text out of a capture with the OCR engine built into Windows —
/// no download, no key, nothing leaves the machine. The lines come back in
/// reading order, biggest first, which is exactly the prominence signal the
/// namer wants.
/// </summary>
public static class OcrService
{
    /// <summary>
    /// Extract text lines ordered by visual prominence. Returns an empty list when
    /// OCR is unavailable (no language pack) or nothing readable is on screen.
    /// </summary>
    public static async Task<IReadOnlyList<string>> ReadLinesAsync(ScreenImage image, int maxLines = 12)
    {
        try
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages()
                      ?? OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en"));
            if (engine == null) return [];

            // The engine refuses very large bitmaps; naming only needs the gist.
            var bitmap = await image.ToScaledSoftwareBitmapAsync((int)Math.Min(3000, OcrEngine.MaxImageDimension));
            var result = await engine.RecognizeAsync(bitmap);

            return result.Lines
                .OrderByDescending(l => l.Words.Count == 0 ? 0 : l.Words.Max(w => w.BoundingRect.Height))
                .Take(maxLines)
                .Select(l => l.Text)
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .ToList();
        }
        catch
        {
            // OCR is a bonus signal, never a reason to lose a capture.
            return [];
        }
    }

    /// <summary>All recognized text flattened — used for copy-text and AI naming payloads.</summary>
    public static async Task<string> ReadAllTextAsync(ScreenImage image)
    {
        try
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages()
                      ?? OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en"));
            if (engine == null) return string.Empty;

            var bitmap = await image.ToScaledSoftwareBitmapAsync((int)Math.Min(3000, OcrEngine.MaxImageDimension));
            var result = await engine.RecognizeAsync(bitmap);
            return result.Text ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
