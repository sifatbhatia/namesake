using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using Namesake.App.Capture;

namespace Namesake.App.Services;

/// <summary>Puts captures and text on the clipboard. Must be called on the UI thread.</summary>
public static class ClipboardService
{
    public static async Task CopyImageAsync(ScreenImage image)
    {
        try
        {
            using var stream = await image.EncodePngAsync();
            var package = new DataPackage();
            package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
            package.RequestedOperation = DataPackageOperation.Copy;
            Clipboard.SetContent(package);
            Clipboard.Flush();
        }
        catch
        {
            // Clipboard is best-effort; the file on disk is the capture's home.
        }
    }

    public static void CopyText(string text)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            package.RequestedOperation = DataPackageOperation.Copy;
            Clipboard.SetContent(package);
            Clipboard.Flush();
        }
        catch
        {
        }
    }
}
