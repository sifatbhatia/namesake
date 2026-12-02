using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;

namespace Namesake.App.Capture;

/// <summary>
/// A BGRA8 pixel buffer in screen coordinates — the frozen frame the overlay is
/// drawn from, and the source every crop is cut out of. Pixels are top-down,
/// tightly packed, 4 bytes per pixel in BGRA order (what both GDI and WinUI expect).
/// </summary>
public sealed class ScreenImage
{
    public required byte[] Pixels { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    /// <summary>X of the buffer's top-left pixel in virtual screen coordinates.</summary>
    public required int OriginX { get; init; }
    /// <summary>Y of the buffer's top-left pixel in virtual screen coordinates.</summary>
    public required int OriginY { get; init; }

    public int Stride => Width * 4;

    /// <summary>Cut a rectangle (in virtual screen coordinates) out of the buffer.</summary>
    public ScreenImage Crop(int x, int y, int width, int height)
    {
        // Clamp to what the buffer actually covers.
        var left = Math.Max(x, OriginX);
        var top = Math.Max(y, OriginY);
        var right = Math.Min(x + width, OriginX + Width);
        var bottom = Math.Min(y + height, OriginY + Height);
        if (right <= left || bottom <= top)
            throw new ArgumentException("Crop rectangle falls outside the captured frame.");

        var w = right - left;
        var h = bottom - top;
        var result = new byte[w * h * 4];
        var srcLeft = left - OriginX;
        var srcTop = top - OriginY;
        for (var row = 0; row < h; row++)
        {
            var srcOffset = ((srcTop + row) * Width + srcLeft) * 4;
            Array.Copy(Pixels, srcOffset, result, row * w * 4, w * 4);
        }

        return new ScreenImage
        {
            Pixels = result,
            Width = w,
            Height = h,
            OriginX = left,
            OriginY = top,
        };
    }

    /// <summary>Wrap the pixels in a WinRT SoftwareBitmap (copy — the buffer stays owned here).</summary>
    public SoftwareBitmap ToSoftwareBitmap()
    {
        var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, Width, Height, BitmapAlphaMode.Premultiplied);
        bitmap.CopyFromBuffer(Pixels.AsBuffer());
        return bitmap;
    }

    /// <summary>Scale down so neither side exceeds <paramref name="maxDimension"/>; used for OCR and AI naming.</summary>
    public async Task<SoftwareBitmap> ToScaledSoftwareBitmapAsync(int maxDimension)
    {
        var bitmap = ToSoftwareBitmap();
        if (Width <= maxDimension && Height <= maxDimension) return bitmap;

        var scale = maxDimension / (double)Math.Max(Width, Height);
        var w = Math.Max(1, (int)Math.Round(Width * scale));
        var h = Math.Max(1, (int)Math.Round(Height * scale));

        using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetSoftwareBitmap(bitmap);
        encoder.BitmapTransform.ScaledWidth = (uint)w;
        encoder.BitmapTransform.ScaledHeight = (uint)h;
        encoder.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
        await encoder.FlushAsync();

        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
    }

    /// <summary>Encode the pixels as a PNG into a memory stream.</summary>
    public async Task<Windows.Storage.Streams.InMemoryRandomAccessStream> EncodePngAsync()
    {
        var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetSoftwareBitmap(ToSoftwareBitmap());
        await encoder.FlushAsync();
        stream.Seek(0);
        return stream;
    }

    /// <summary>Encode as JPEG at the given quality, for AI naming payloads.</summary>
    public async Task<Windows.Storage.Streams.InMemoryRandomAccessStream> EncodeJpegAsync(int maxDimension, uint qualityPercent = 70)
    {
        var scaled = await ToScaledSoftwareBitmapAsync(maxDimension);
        var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, stream);
        encoder.SetSoftwareBitmap(scaled);
        encoder.IsThumbnailGenerated = false;
        await encoder.FlushAsync();
        stream.Seek(0);
        return stream;
    }
}
