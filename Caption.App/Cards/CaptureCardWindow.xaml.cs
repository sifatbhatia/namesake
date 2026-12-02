using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Caption.App.Capture;
using Caption.App.Services;
using static Caption.App.Native.NativeMethods;

namespace Caption.App.Cards;

/// <summary>
/// The small card that appears after a capture: the shot, its name, and the
/// things you usually want next. Editing the name renames the file in place.
/// It fades itself away after a few undisturbed seconds.
/// </summary>
public sealed partial class CaptureCardWindow : Window
{
    private const int CardWidthDips = 368;

    private CaptureOrchestrator.CaptureOutcome _outcome;
    private readonly DispatcherTimer _dismissTimer;
    private bool _dirty; // user touched the name — the card stays until they are done

    public static void Show(CaptureOrchestrator.CaptureOutcome outcome)
    {
        var card = new CaptureCardWindow(outcome);
        card.Activate();
    }

    private CaptureCardWindow(CaptureOrchestrator.CaptureOutcome outcome)
    {
        _outcome = outcome;
        InitializeComponent();

        var presenter = Microsoft.UI.Windowing.OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsAlwaysOnTop = true;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsResizable = false;
        AppWindow.SetPresenter(presenter);

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var exStyle = GetWindowLongW(hwnd, GWL_EXSTYLE);
        Native.NativeWindowExStyle.Set(hwnd, exStyle | WS_EX_TOOLWINDOW);

        NameBox.Text = outcome.BaseName;
        CopyTextButton.IsEnabled = !string.IsNullOrWhiteSpace(outcome.OcrText);

        // Thumbnail from the capture's own pixels.
        var bitmap = new WriteableBitmap(outcome.Image.Width, outcome.Image.Height);
        using (var stream = bitmap.PixelBuffer.AsStream())
            stream.Write(outcome.Image.Pixels, 0, outcome.Image.Pixels.Length);
        bitmap.Invalidate();
        Thumb.Source = bitmap;

        RootGrid().SizeChanged += (_, _) => PositionCard();

        _dismissTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };
        _dismissTimer.Tick += (_, _) =>
        {
            if (!_dirty) TryClose();
        };
        _dismissTimer.Start();

        // Any interaction means the user is working with the card — hold the dismiss.
        Card.PointerEntered += (_, _) => _dismissTimer.Stop();
    }

    private FrameworkElement RootGrid() => Card;

    private void PositionCard()
    {
        // Bottom-right of the work area of the monitor the cursor is on.
        GetCursorPos(out var pos);
        var hMonitor = MonitorFromPoint(pos, 2 /*MONITOR_DEFAULTTONEAREST*/);
        var info = new MONITORINFOEX { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
        RECT work = default;
        if (GetMonitorInfoW(hMonitor, ref info)) work = info.rcWork;
        else work = new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };

        var scale = RootGrid().XamlRoot?.RasterizationScale ?? 1.0;
        var widthPx = (int)(Card.ActualWidth * scale);
        var heightPx = (int)(Card.ActualHeight * scale);
        if (widthPx <= 0) widthPx = (int)(CardWidthDips * scale);

        const int margin = 14;
        var x = work.Right - widthPx - margin;
        var y = work.Bottom - heightPx - margin;
        AppWindow.MoveAndResize(new RectInt32(x, y, widthPx + 2, heightPx + 2));
    }

    private void CommitRename()
    {
        var typed = NameBox.Text.Trim();
        if (typed.Length == 0 || typed == _outcome.BaseName) return;
        var newPath = StorageService.Rename(_outcome.Path, typed);
        if (!string.Equals(newPath, _outcome.Path, StringComparison.OrdinalIgnoreCase))
        {
            _outcome.Path = newPath;
            _outcome.BaseName = System.IO.Path.GetFileNameWithoutExtension(newPath);
            NameBox.Text = _outcome.BaseName;
        }
    }

    private void NameBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        _dirty = true;
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            CommitRename();
            CopyImage_Click(sender, e);
            TryClose();
            e.Handled = true;
        }
        else if (e.Key == Windows.System.VirtualKey.Escape)
        {
            TryClose();
            e.Handled = true;
        }
    }

    private void NameBox_LostFocus(object sender, RoutedEventArgs e) => CommitRename();

    private async void CopyImage_Click(object sender, RoutedEventArgs e)
    {
        CommitRename();
        await ClipboardService.CopyImageAsync(_outcome.Image);
    }

    private void CopyText_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_outcome.OcrText))
            ClipboardService.CopyText(_outcome.OcrText);
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CommitRename();
            // Open the folder with the file selected, not just the image.
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{_outcome.Path}\"");
        }
        catch { }
        await Task.CompletedTask;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => TryClose();

    private void TryClose()
    {
        try { Close(); } catch { }
    }
}
