using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Caption.App.Native;
using static Caption.App.Native.NativeMethods;

namespace Caption.App.Capture;

/// <summary>
/// One fullscreen overlay per monitor: the frozen frame dimmed, a dragged
/// selection cut clear of the dim, hovered windows outlined for click-capture.
/// All coordinates are tracked in physical pixels straight from the cursor, so
/// mixed-DPI monitor setups stay exact.
/// </summary>
public sealed partial class OverlayWindow : Window
{
    public sealed class Result
    {
        public required RECT Rect { get; init; }           // virtual screen coordinates, physical pixels
        public WindowPicker.Hit? Window { get; init; }     // the picked window when one was clicked
    }

    private readonly FreezeFrame.Monitor _monitor;
    private readonly List<WindowPicker.Hit> _windows;
    private double _scale = 1.0; // physical pixels per DIP, measured once laid out

    private bool _dragging;
    private POINT _dragStart;
    private RECT _currentRect;
    private WindowPicker.Hit? _hovered;

    /// <summary>Fired on the UI thread with the selection. The orchestrator finishes the capture.</summary>
    public event Action<Result>? Picked;
    public event Action? Cancelled;

    public OverlayWindow(FreezeFrame.Monitor monitor, List<WindowPicker.Hit> windows, WriteableBitmap frameBitmap)
    {
        _monitor = monitor;
        _windows = windows;

        InitializeComponent();

        Frame.Source = frameBitmap;

        // Borderless, always on top, exactly over the monitor (physical pixels).
        var presenter = Microsoft.UI.Windowing.OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsAlwaysOnTop = true;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsResizable = false;
        AppWindow.SetPresenter(presenter);

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var exStyle = GetWindowLongW(hwnd, GWL_EXSTYLE);
        NativeWindowExStyle.Set(hwnd, exStyle | WS_EX_TOOLWINDOW);

        AppWindow.MoveAndResize(new RectInt32(
            monitor.Bounds.Left, monitor.Bounds.Top,
            monitor.Bounds.Width, monitor.Bounds.Height));

        Root.SizeChanged += (_, _) =>
        {
            if (Root.ActualWidth > 0)
                _scale = monitor.Bounds.Width / Root.ActualWidth;
        };

        Root.PointerPressed += OnPointerPressed;
        Root.PointerMoved += OnPointerMoved;
        Root.PointerReleased += OnPointerReleased;
        Root.KeyDown += OnKeyDown;

        Activated += (_, _) =>
        {
            // Keyboard input needs real focus inside the window, not just activation.
            Root.Focus(FocusState.Programmatic);
        };

        ShowFullDim();
    }

    // ---- input ----

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(Root);
        if (!point.Properties.IsLeftButtonPressed) return;

        GetCursorPos(out _dragStart);
        ClampToMonitor(ref _dragStart);
        _dragging = true;
        _hovered = null;
        WindowOutline.Visibility = Visibility.Collapsed;
        HintsBar.Visibility = Visibility.Collapsed;
        Root.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        GetCursorPos(out var pos);
        ClampToMonitor(ref pos);

        if (_dragging)
        {
            UpdateSelection(pos);
        }
        else
        {
            UpdateHover(pos);
        }
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        Root.ReleasePointerCapture(e.Pointer);

        GetCursorPos(out var pos);
        ClampToMonitor(ref pos);
        var rect = NormalizeRect(_dragStart, pos);

        if (rect.Width >= 4 && rect.Height >= 4)
        {
            // A real drag: capture the area.
            Picked?.Invoke(new Result { Rect = rect });
        }
        else if (_hovered != null)
        {
            // A click with no drag on a window: capture the window.
            Picked?.Invoke(new Result { Rect = _hovered.Bounds, Window = _hovered });
        }
        else
        {
            // A click on empty space: nothing meant by it, stay in selection mode.
            ShowFullDim();
        }
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            Cancelled?.Invoke();
            e.Handled = true;
        }
        else if (e.Key == Windows.System.VirtualKey.Enter)
        {
            // Enter captures this whole monitor.
            Picked?.Invoke(new Result { Rect = _monitor.Bounds });
            e.Handled = true;
        }
    }

    // ---- visuals ----

    private void UpdateHover(POINT pos)
    {
        var hit = WindowPicker.HitTest(_windows, pos.X, pos.Y);
        if (hit == _hovered) return;
        _hovered = hit;

        if (hit == null)
        {
            WindowOutline.Visibility = Visibility.Collapsed;
            return;
        }

        var local = ToMonitorLocal(hit.Bounds);
        if (local == null) { WindowOutline.Visibility = Visibility.Collapsed; return; }

        var (x, y, w, h) = local.Value;
        Canvas.SetLeft(WindowOutline, ToDip(x));
        Canvas.SetTop(WindowOutline, ToDip(y));
        WindowOutline.Width = ToDip(w);
        WindowOutline.Height = ToDip(h);
        WindowOutline.Visibility = Visibility.Visible;
    }

    private void UpdateSelection(POINT pos)
    {
        _currentRect = NormalizeRect(_dragStart, pos);
        var local = ToMonitorLocal(_currentRect);
        if (local == null) return;
        var (x, y, w, h) = local.Value;

        // Cut the selection out of the dim: four dim rectangles around it.
        var monW = _monitor.Bounds.Width;
        var monH = _monitor.Bounds.Height;
        SetRect(DimTop, 0, 0, monW, y);
        SetRect(DimLeft, 0, y, x, h);
        SetRect(DimRight, x + w, y, monW - x - w, h);
        SetRect(DimBottom, 0, y + h, monW, monH - y - h);

        Canvas.SetLeft(SelectionOutline, ToDip(x));
        Canvas.SetTop(SelectionOutline, ToDip(y));
        SelectionOutline.Width = ToDip(w);
        SelectionOutline.Height = ToDip(h);
        SelectionOutline.Visibility = Visibility.Visible;

        SizeText.Text = $"{w} × {h}";
        var chipX = x + w + 10;
        var chipY = y + h + 10;
        if (chipX + 120 > monW) chipX = x + w - 120;
        if (chipY + 40 > monH) chipY = y - 40;
        Canvas.SetLeft(SizeChip, ToDip(Math.Max(0, chipX)));
        Canvas.SetTop(SizeChip, ToDip(Math.Max(0, chipY)));
        SizeChip.Visibility = Visibility.Visible;
    }

    private void ShowFullDim()
    {
        var monW = _monitor.Bounds.Width;
        var monH = _monitor.Bounds.Height;
        SetRect(DimTop, 0, 0, monW, monH);
        SetRect(DimLeft, 0, 0, 0, 0);
        SetRect(DimRight, 0, 0, 0, 0);
        SetRect(DimBottom, 0, 0, 0, 0);
        SelectionOutline.Visibility = Visibility.Collapsed;
        SizeChip.Visibility = Visibility.Collapsed;
    }

    private void SetRect(Microsoft.UI.Xaml.Shapes.Rectangle rect, int x, int y, int w, int h)
    {
        Canvas.SetLeft(rect, ToDip(x));
        Canvas.SetTop(rect, ToDip(y));
        rect.Width = ToDip(Math.Max(0, w));
        rect.Height = ToDip(Math.Max(0, h));
    }

    // ---- coordinate helpers ----

    private double ToDip(int physical) => physical / _scale;

    private void ClampToMonitor(ref POINT pos)
    {
        pos.X = Math.Clamp(pos.X, _monitor.Bounds.Left, _monitor.Bounds.Right - 1);
        pos.Y = Math.Clamp(pos.Y, _monitor.Bounds.Top, _monitor.Bounds.Bottom - 1);
    }

    /// <summary>Translate a virtual-screen rect into this monitor's local space; null when fully outside.</summary>
    private (int x, int y, int w, int h)? ToMonitorLocal(RECT rect)
    {
        var left = Math.Max(rect.Left, _monitor.Bounds.Left) - _monitor.Bounds.Left;
        var top = Math.Max(rect.Top, _monitor.Bounds.Top) - _monitor.Bounds.Top;
        var right = Math.Min(rect.Right, _monitor.Bounds.Right) - _monitor.Bounds.Left;
        var bottom = Math.Min(rect.Bottom, _monitor.Bounds.Bottom) - _monitor.Bounds.Top;
        if (right <= left || bottom <= top) return null;
        return (left, top, right - left, bottom - top);
    }

    private static RECT NormalizeRect(POINT a, POINT b)
    {
        var left = Math.Min(a.X, b.X);
        var top = Math.Min(a.Y, b.Y);
        return new RECT
        {
            Left = left,
            Top = top,
            Right = Math.Max(a.X, b.X),
            Bottom = Math.Max(a.Y, b.Y),
        };
    }
}
