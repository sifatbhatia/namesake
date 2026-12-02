using Namesake.App.Cards;
using Namesake.App.Naming;
using Namesake.App.Services;
using Namesake.Core;
using static Namesake.App.Native.NativeMethods;

namespace Namesake.App.Capture;

/// <summary>
/// Runs a capture end to end: freeze the screen, let the user pick, crop,
/// read the text, pick the name, save, copy, show the card. One capture at a
/// time — a second hotkey while selecting is ignored.
/// </summary>
public sealed class CaptureOrchestrator
{
    public static CaptureOrchestrator Instance { get; } = new();

    private readonly object _gate = new();
    private List<Win32Overlay>? _activeOverlays;
    private ScreenImage? _frame;

    /// <summary>Raised when a capture finished saving — args: path, base name. For the card and AI rename.</summary>
    public event Action<CaptureOutcome>? CaptureFinished;

    public sealed class CaptureOutcome
    {
        public required string Path { get; set; }
        public required string BaseName { get; set; }
        public required ScreenImage Image { get; init; }
        public required IReadOnlyList<string> OcrLines { get; init; }
        public required string OcrText { get; init; }
    }

    /// <summary>Ctrl+Shift+2: freeze everything, drag an area or click a window.</summary>
    public void StartAreaCapture()
    {
        DebugLog.Write("area-capture: start");
        lock (_gate)
        {
            if (_activeOverlays != null) { DebugLog.Write("area-capture: already active"); return; }
        }

        var frame = FreezeFrame.CaptureVirtualScreen();
        if (frame == null) { DebugLog.Write("area-capture: freeze failed"); return; }
        DebugLog.Write($"area-capture: frame {frame.Width}x{frame.Height} origin {frame.OriginX},{frame.OriginY}");

        var windows = WindowPicker.GetVisibleWindows(Environment.ProcessId);
        var monitors = FreezeFrame.GetMonitors();
        if (monitors.Count == 0) return;

        // The foreground window is only honest before our overlays exist — capture
        // it now, because once the overlay is up, WE are the foreground window.
        var fg = WindowPicker.ForegroundInfo();

        var overlays = Win32Overlay.Show(frame, monitors, windows);
        foreach (var overlay in overlays)
        {
            overlay.Picked += result => OnPicked(result, frame, fg);
            overlay.Cancelled += CloseOverlays;
        }
        lock (_gate)
        {
            _activeOverlays = overlays;
            _frame = frame;
        }
        DebugLog.Write($"area-capture: {overlays.Count} win32 overlay(s) up");

        // Keyboard focus goes to the overlay under the cursor, so Esc and Enter
        // land somewhere sensible even on multi-monitor setups.
        GetCursorPos(out var pos);
        var focused = overlays.FirstOrDefault(o =>
            pos.X >= o.MonitorBounds.Left && pos.X < o.MonitorBounds.Right &&
            pos.Y >= o.MonitorBounds.Top && pos.Y < o.MonitorBounds.Bottom) ?? overlays[0];
        if (focused.Hwnd != 0)
            SetForegroundWindow(focused.Hwnd);
    }

    /// <summary>Ctrl+Shift+1: the whole screen under the cursor, no questions.</summary>
    public async void StartFullscreenCapture()
    {
        lock (_gate)
        {
            if (_activeOverlays != null) return;
        }

        var frame = FreezeFrame.CaptureVirtualScreen();
        if (frame == null) return;

        GetCursorPos(out var pos);
        var monitor = FreezeFrame.GetMonitors()
            .FirstOrDefault(m => pos.X >= m.Bounds.Left && pos.X < m.Bounds.Right && pos.Y >= m.Bounds.Top && pos.Y < m.Bounds.Bottom)
            ?? FreezeFrame.GetMonitors().FirstOrDefault(m => m.IsPrimary)
            ?? FreezeFrame.GetMonitors().First();

        var (title, process) = WindowPicker.ForegroundInfo();
        await FinishCaptureAsync(frame, monitor.Bounds, title, process);
    }

    private void OnPicked(Win32Overlay.Result result, ScreenImage frame, (string? Title, string? ProcessName) foreground)
    {
        // The overlay reports the window the capture started on; desktop drags
        // and fullscreen grabs fall back to whatever had focus before we appeared.
        var title = result.Window?.Title;
        var process = result.Window?.ProcessName;
        if (string.IsNullOrEmpty(title) || title == "Namesake overlay")
        {
            title = foreground.Title;
            process ??= foreground.ProcessName;
        }

        CloseOverlays();
        _ = FinishCaptureAsync(frame, result.Rect, title, process);
    }

    private void CloseOverlays()
    {
        List<Win32Overlay>? overlays;
        lock (_gate)
        {
            overlays = _activeOverlays;
            _activeOverlays = null;
            _frame = null;
        }
        if (overlays == null) return;
        foreach (var overlay in overlays)
        {
            try { overlay.Close(); } catch { }
        }
    }

    private async Task FinishCaptureAsync(ScreenImage frame, Native.NativeMethods.RECT rect, string? windowTitle, string? processName)
    {
        DebugLog.Write($"finish: crop {rect.Width}x{rect.Height} at {rect.Left},{rect.Top} title={windowTitle}");
        try
        {
            var crop = frame.Crop(rect.Left, rect.Top, rect.Width, rect.Height);

            // Read the text before naming — it is the namer's best signal after the title.
            var settings = SettingsService.Instance.Current;
            var ocrLines = settings.OcrNaming
                ? await OcrService.ReadLinesAsync(crop)
                : (IReadOnlyList<string>)[];
            var ocrText = settings.OcrNaming
                ? await OcrService.ReadAllTextAsync(crop)
                : string.Empty;

            var context = new CaptureContext
            {
                WindowTitle = windowTitle,
                ProcessName = processName,
                OcrLines = ocrLines,
                TakenAt = DateTimeOffset.Now,
                Style = settings.NamingStyle,
            };
            var baseName = HeuristicNamer.Name(context);

            var saved = await StorageService.SaveAsync(crop, baseName);
            DebugLog.Write($"finish: saved {saved.Path}");

            if (settings.AutoCopy)
                await ClipboardService.CopyImageAsync(crop);

            var outcome = new CaptureOutcome
            {
                Path = saved.Path,
                BaseName = saved.BaseName,
                Image = crop,
                OcrLines = ocrLines,
                OcrText = ocrText,
            };

            if (settings.ShowCard)
                CaptureCardWindow.Show(outcome);

            CaptureFinished?.Invoke(outcome);
        }
        catch (Exception ex)
        {
            // A capture should never crash the app. Worst case the pixels are gone
            // and the user retakes it — loud failures here would be worse.
            DebugLog.Write($"finish: ERROR {ex.GetType().Name}: {ex.Message}");
        }
    }
}
