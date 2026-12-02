using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using Caption.App.Cards;
using Caption.App.Naming;
using Caption.App.Services;
using Caption.Core;
using static Caption.App.Native.NativeMethods;

namespace Caption.App.Capture;

/// <summary>
/// Runs a capture end to end: freeze the screen, let the user pick, crop,
/// read the text, pick the name, save, copy, show the card. One capture at a
/// time — a second hotkey while selecting is ignored.
/// </summary>
public sealed class CaptureOrchestrator
{
    public static CaptureOrchestrator Instance { get; } = new();

    private readonly object _gate = new();
    private List<OverlayWindow>? _activeOverlays;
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
        lock (_gate)
        {
            if (_activeOverlays != null) return;
        }

        var frame = FreezeFrame.CaptureVirtualScreen();
        if (frame == null) return; // locked workstation or secure desktop — fail quietly

        var windows = WindowPicker.GetVisibleWindows(Environment.ProcessId);
        var monitors = FreezeFrame.GetMonitors();
        if (monitors.Count == 0) return;

        var overlays = new List<OverlayWindow>();
        lock (_gate)
        {
            _activeOverlays = overlays;
            _frame = frame;
        }

        foreach (var monitor in monitors)
        {
            // Give each overlay exactly its monitor's slice of the frozen frame.
            var slice = frame.Crop(monitor.Bounds.Left, monitor.Bounds.Top, monitor.Bounds.Width, monitor.Bounds.Height);
            var bitmap = new WriteableBitmap(slice.Width, slice.Height);
            using (var stream = bitmap.PixelBuffer.AsStream())
                stream.Write(slice.Pixels, 0, slice.Pixels.Length);
            bitmap.Invalidate();

            var overlay = new OverlayWindow(monitor, windows, bitmap);
            overlay.Picked += result => OnPicked(result, frame);
            overlay.Cancelled += CloseOverlays;
            overlays.Add(overlay);
            overlay.Activate();
        }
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

    private void OnPicked(OverlayWindow.Result result, ScreenImage frame)
    {
        var title = result.Window?.Title;
        var process = result.Window?.ProcessName;

        // Area drags still deserve the window's context: use whatever the drag started on,
        // falling back to the window that had focus before the overlay appeared.
        if (title == null)
        {
            var fg = WindowPicker.ForegroundInfo();
            title = fg.Title;
            process ??= fg.ProcessName;
        }

        CloseOverlays();
        _ = FinishCaptureAsync(frame, result.Rect, title, process);
    }

    private void CloseOverlays()
    {
        List<OverlayWindow>? overlays;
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
        catch
        {
            // A capture should never crash the app. Worst case the pixels are gone
            // and the user retakes it — loud failures here would be worse.
        }
    }
}
