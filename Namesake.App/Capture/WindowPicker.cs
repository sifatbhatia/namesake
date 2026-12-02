using Namesake.App.Native;
using static Namesake.App.Native.NativeMethods;

namespace Namesake.App.Capture;

/// <summary>
/// Hit-tests real windows under the cursor so a click in the overlay can mean
/// "this window, please". Reads the DWM extended frame bounds — the visible
/// frame including rounded corners, not the larger invisible resize borders.
/// </summary>
public static class WindowPicker
{
    public sealed class Hit
    {
        public required nint Hwnd { get; init; }
        public required RECT Bounds { get; init; }
        public required string Title { get; init; }
        public required string? ProcessName { get; init; }
    }

    /// <summary>
    /// Visible top-level windows in z-order (topmost first), minus the empty
    /// shells, minimized windows, cloaked UWP frames and Namesake's own windows.
    /// </summary>
    public static List<Hit> GetVisibleWindows(nint excludeProcessWindowsOwnedByPid)
    {
        var results = new List<Hit>();
        var ownPid = Environment.ProcessId;

        EnumWindowsProc callback = (nint hwnd, nint lparam) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;

            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == ownPid) return true; // never pick our own overlays or cards

            var title = GetWindowText(hwnd);
            var exStyle = GetWindowLongW(hwnd, GWL_EXSTYLE);
            if ((exStyle & WS_EX_TOOLWINDOW) != 0) return true;
            if ((exStyle & WS_EX_TRANSPARENT) != 0 && string.IsNullOrEmpty(title)) return true;

            // The extended frame bounds are what a person thinks of as "the window".
            RECT rect;
            var hr = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, (uint)System.Runtime.InteropServices.Marshal.SizeOf<RECT>());
            if (hr != 0 || rect.Width <= 8 || rect.Height <= 8)
            {
                if (!GetWindowRect(hwnd, out rect) || rect.Width <= 8 || rect.Height <= 8) return true;
            }

            results.Add(new Hit
            {
                Hwnd = hwnd,
                Bounds = rect,
                Title = title,
                ProcessName = GetProcessName(hwnd),
            });
            return true;
        };

        EnumWindows(callback, 0);
        GC.KeepAlive(callback);
        return results;
    }

    /// <summary>The topmost window whose bounds contain the point (virtual screen coordinates).</summary>
    public static Hit? HitTest(List<Hit> windows, int x, int y)
    {
        foreach (var hit in windows)
        {
            var r = hit.Bounds;
            if (x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom)
                return hit;
        }
        return null;
    }

    /// <summary>Title and process of the window that had focus before the overlay appeared.</summary>
    public static (string? Title, string? ProcessName) ForegroundInfo()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == 0) return (null, null);
        var title = GetWindowText(hwnd);
        return (string.IsNullOrEmpty(title) ? null : title, GetProcessName(hwnd));
    }
}
