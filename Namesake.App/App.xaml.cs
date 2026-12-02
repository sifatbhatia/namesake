using Microsoft.UI.Xaml;
using Namesake.App.Capture;
using Namesake.App.Native;
using Namesake.App.Services;

namespace Namesake.App;

/// <summary>
/// Namesake is a tray resident: launching it opens no window, it just starts
/// listening. The capture hotkeys, the tray menu and the card are the interface.
/// </summary>
public partial class App : Application
{
    public static Microsoft.UI.Dispatching.DispatcherQueue DispatcherQueue { get; private set; } = null!;

    private static Mutex? _instanceMutex;
    private Window? _anchor;
    private NativeWindow? _nativeWindow;
    private HotkeyService? _hotkeys;
    private TrayService? _tray;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // One Namesake per machine: a second launch simply exits.
        _instanceMutex = new Mutex(true, "Namesake.App.SingleInstance", out var created);
        if (!created)
        {
            Exit();
            return;
        }

        DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();

        // WinUI 3 ends the process when the last XAML window closes — fine for a
        // windowed app, fatal for a tray resident whose windows come and go. The
        // anchor window never shows and never closes, so the runtime stays alive
        // no matter how many cards open and shut.
        _anchor = new Window { Title = "Namesake anchor" };
        _anchor.Activate();
        var anchorHwnd = WinRT.Interop.WindowNative.GetWindowHandle(_anchor);
        ShowWindow(anchorHwnd, 0 /*SW_HIDE*/);
        Native.NativeWindowExStyle.Set(anchorHwnd,
            NativeMethods.GetWindowLongW(anchorHwnd, NativeMethods.GWL_EXSTYLE) | NativeMethods.WS_EX_TOOLWINDOW);

        SettingsService.Instance.Load();

        _nativeWindow = new NativeWindow();
        _hotkeys = new HotkeyService(_nativeWindow);
        _tray = new TrayService(_nativeWindow);

        // Hidden verification path: namesake.exe --selftest <folder> captures the
        // screen, names it and saves — no UI, no card. Used by the smoke test.
        var cmdline = Environment.GetCommandLineArgs();
        if (Array.IndexOf(cmdline, "--capture-area") >= 0)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High,
                () => CaptureOrchestrator.Instance.StartAreaCapture());
        }
        var idx = Array.IndexOf(cmdline, "--selftest");
        if (idx >= 0)
        {
            var folder = idx + 1 < cmdline.Length ? cmdline[idx + 1] : null;
            _ = RunSelfTestAsync(folder);
        }
    }

    private async Task RunSelfTestAsync(string? folderOverride)
    {
        try
        {
            if (!string.IsNullOrEmpty(folderOverride))
            {
                SettingsService.Instance.Current.SaveFolder = folderOverride;
            }

            var frame = FreezeFrame.CaptureVirtualScreen();
            if (frame == null)
            {
                WriteSelfTestResult("capture-failed");
                return;
            }

            var (title, process) = WindowPicker.ForegroundInfo();
            var ocrLines = await Namesake.App.Naming.OcrService.ReadLinesAsync(frame);
            var context = new Namesake.Core.CaptureContext
            {
                WindowTitle = title,
                ProcessName = process,
                OcrLines = ocrLines,
                TakenAt = DateTimeOffset.Now,
            };
            var name = Namesake.Core.HeuristicNamer.Name(context);
            var saved = await StorageService.SaveAsync(frame, name);
            WriteSelfTestResult($"ok|{saved.BaseName}|{saved.Path}|title={title ?? ""}|proc={process ?? ""}|lines={ocrLines.Count}");
        }
        catch (Exception ex)
        {
            WriteSelfTestResult($"error|{ex.GetType().Name}|{ex.Message}");
        }

        // The selftest is a verification harness, not a residency: leave once done.
        DispatcherQueue.TryEnqueue(() => Exit());
        Environment.Exit(0);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    private static void WriteSelfTestResult(string text)
    {
        try
        {
            var path = Path.Combine(Path.GetTempPath(), "namesake-selftest.txt");
            File.WriteAllText(path, text);
        }
        catch
        {
        }
    }
}
