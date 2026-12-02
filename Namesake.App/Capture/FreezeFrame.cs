using Namesake.App.Native;
using static Namesake.App.Native.NativeMethods;

namespace Namesake.App.Capture;

/// <summary>
/// Photographs the whole virtual screen in one BitBlt, in physical pixels.
/// This is the freeze-frame: the overlay is drawn from it, so whatever the
/// user selects is exactly what gets saved, even if the screen keeps moving.
/// </summary>
public static class FreezeFrame
{
    public sealed class Monitor
    {
        public required RECT Bounds { get; init; }
        public required bool IsPrimary { get; init; }
    }

    /// <summary>Every connected display with its bounds in virtual screen coordinates.</summary>
    public static List<Monitor> GetMonitors()
    {
        var monitors = new List<Monitor>();
        MonitorEnumProc callback = (nint hMonitor, nint hdc, ref RECT rc, nint data) =>
        {
            var info = new MONITORINFOEX { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfoW(hMonitor, ref info))
            {
                monitors.Add(new Monitor { Bounds = info.rcMonitor, IsPrimary = (info.dwFlags & 1) != 0 });
            }
            return true;
        };
        EnumDisplayMonitors(0, 0, callback, 0);
        GC.KeepAlive(callback);
        return monitors;
    }

    /// <summary>
    /// Capture the virtual screen. Returns null when the capture fails
    /// (locked workstation, secure desktop — the caller reports it quietly).
    /// </summary>
    public static ScreenImage? CaptureVirtualScreen()
    {
        var x = GetSystemMetrics(SM_XVIRTUALSCREEN);
        var y = GetSystemMetrics(SM_YVIRTUALSCREEN);
        var width = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        var height = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (width <= 0 || height <= 0) return null;

        var screenDc = GetDC(0);
        if (screenDc == 0) return null;
        var memDc = CreateCompatibleDC(screenDc);
        var bitmap = CreateCompatibleBitmap(screenDc, width, height);
        if (memDc == 0 || bitmap == 0)
        {
            if (bitmap != 0) DeleteObject(bitmap);
            if (memDc != 0) DeleteDC(memDc);
            ReleaseDC(0, screenDc);
            return null;
        }

        try
        {
            var old = SelectObject(memDc, bitmap);
            // CAPTUREBLT so layered (transparent) windows come along too.
            if (!BitBlt(memDc, 0, 0, width, height, screenDc, x, y, SRCCOPY | CAPTUREBLT))
                return null;
            SelectObject(memDc, old);

            // Negative height asks for top-down rows, matching ScreenImage's layout.
            var pixels = new byte[(long)width * height * 4];
            var info = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = BI_RGB,
                },
            };
            var lines = GetDIBits(memDc, bitmap, 0, (uint)height, pixels, ref info, DIB_RGB_COLORS);
            if (lines != height) return null;

            return new ScreenImage
            {
                Pixels = pixels,
                Width = width,
                Height = height,
                OriginX = x,
                OriginY = y,
            };
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(memDc);
            ReleaseDC(0, screenDc);
        }
    }
}
