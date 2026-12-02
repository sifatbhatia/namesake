using System.Runtime.InteropServices;
using Namesake.App.Services;
using static Namesake.App.Native.NativeMethods;

namespace Namesake.App.Capture;

/// <summary>
/// The capture overlay as a raw Win32 window: a fullscreen topmost surface per
/// monitor that shows the frozen frame dimmed, tracks the drag with nothing
/// but GDI, and never fights the XAML compositor for z-order or input.
/// This is how every serious screenshot tool on Windows does it — the overlay
/// is a system surface, not app UI.
/// </summary>
public sealed class Win32Overlay
{
    public sealed class Result
    {
        public required RECT Rect { get; init; }        // virtual screen coordinates, physical pixels
        public WindowPicker.Hit? Window { get; init; }  // set when a window was clicked rather than dragged
    }

    private static ushort _classAtom;
    private static readonly Dictionary<nint, Win32Overlay> _byHwnd = new();
    private static WndProcDelegate? _sharedWndProc; // keeps the delegate rooted

    private readonly RECT _monitorBounds;
    private readonly List<WindowPicker.Hit> _windows;
    private readonly byte[] _brightPixels;
    private readonly int _sliceW, _sliceH;

    private nint _hwnd;
    private nint _dimmedBitmap, _brightBitmap;
    private nint _memDc;
    private nint _compositeDc, _compositeBitmap; // everything renders offscreen, then presents in one blit

    private bool _dragging;
    private POINT _dragStart;
    private RECT _selection;
    private bool _hasSelection;
    private WindowPicker.Hit? _hovered;
    private WindowPicker.Hit? _pressedHit; // what the press started on — a click means "this window"
    private bool _finished;

    public event Action<Result>? Picked;
    public event Action? Cancelled;

    private const string ClassName = "NamesakeOverlayWindow";

    public nint Hwnd => _hwnd;
    public RECT MonitorBounds => _monitorBounds;

    // COLORREF is 0x00BBGGRR
    private const uint ColBorder = 0x00E8B88D;   // #8DB8E8 accent
    private const uint ColChipBg = 0x00202223;   // #232220 raised
    private const uint ColInk = 0x00C8D3D6;      // #D6D3C8 ink
    private const uint ColInkDim = 0x008D979A;   // #9A978D dim ink

    private Win32Overlay(RECT monitorBounds, ScreenImage slice, List<WindowPicker.Hit> windows)
    {
        _monitorBounds = monitorBounds;
        _windows = windows;
        _sliceW = slice.Width;
        _sliceH = slice.Height;
        _brightPixels = slice.Pixels;
    }

    /// <summary>Create and show one overlay per monitor, in monitor order.</summary>
    public static List<Win32Overlay> Show(ScreenImage frame, List<FreezeFrame.Monitor> monitors, List<WindowPicker.Hit> windows)
    {
        EnsureClass();
        var overlays = new List<Win32Overlay>();

        foreach (var monitor in monitors)
        {
            var slice = frame.Crop(monitor.Bounds.Left, monitor.Bounds.Top, monitor.Bounds.Width, monitor.Bounds.Height);
            var overlay = new Win32Overlay(monitor.Bounds, slice, windows);
            overlay.CreateAndShow();
            overlays.Add(overlay);
        }
        return overlays;
    }

    private static void EnsureClass()
    {
        if (_classAtom != 0) return;
        _sharedWndProc = WndProcRouter;
        var cls = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            style = 0,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_sharedWndProc),
            hInstance = GetModuleHandleW(0),
            hCursor = LoadCursorW(0, IDC_CROSS),
            hbrBackground = 0,
            lpszMenuName = null,
            lpszClassName = ClassName,
        };
        _classAtom = RegisterClassExW(ref cls);
        if (_classAtom == 0)
            DebugLog.Write("win32overlay: RegisterClassEx FAILED");
    }

    private void CreateAndShow()
    {
        _hwnd = CreateWindowExW(
            (uint)(WS_EX_TOPMOST | WS_EX_TOOLWINDOW),
            ClassName, "Namesake overlay",
            unchecked((uint)WS_POPUP) | (uint)WS_VISIBLE,
            _monitorBounds.Left, _monitorBounds.Top, _monitorBounds.Width, _monitorBounds.Height,
            0, 0, GetModuleHandleW(0), 0);

        if (_hwnd == 0)
        {
            DebugLog.Write("win32overlay: CreateWindowEx failed");
            return;
        }

        lock (_byHwnd) _byHwnd[_hwnd] = this;

        // Two DIB sections: the pristine frame slice and its pre-dimmed twin.
        _memDc = CreateCompatibleDC(0);
        _brightBitmap = CreateBitmapFromPixels(_brightPixels, _sliceW, _sliceH);
        _dimmedBitmap = CreateBitmapFromPixels(DimCopy(_brightPixels), _sliceW, _sliceH);

        // The composite buffer every frame is staged into — the only way to keep
        // a layered drawing (dim, cutout, border, text) from flickering is to
        // never let the screen see the layers.
        var screenDc = GetDC(0);
        _compositeDc = CreateCompatibleDC(screenDc);
        _compositeBitmap = CreateCompatibleBitmap(screenDc, _sliceW, _sliceH);
        ReleaseDC(0, screenDc);
        if (_compositeDc != 0 && _compositeBitmap != 0)
            SelectObject(_compositeDc, _compositeBitmap);

        // Band membership only sticks when asserted after the window exists.
        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        Redraw();
    }

    private static byte[] DimCopy(byte[] pixels)
    {
        var copy = new byte[pixels.Length];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            copy[i] = (byte)(pixels[i] * 55 / 100);
            copy[i + 1] = (byte)(pixels[i + 1] * 55 / 100);
            copy[i + 2] = (byte)(pixels[i + 2] * 55 / 100);
            copy[i + 3] = pixels[i + 3];
        }
        return copy;
    }

    private static nint CreateBitmapFromPixels(byte[] pixels, int width, int height)
    {
        var info = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height, // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BI_RGB,
            },
        };
        var bmp = CreateDIBSection(0, ref info, DIB_RGB_COLORS, out var bits, 0, 0);
        if (bmp != 0)
            Marshal.Copy(pixels, 0, bits, pixels.Length);
        return bmp;
    }

    private static nint WndProcRouter(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        Win32Overlay? self;
        lock (_byHwnd) _byHwnd.TryGetValue(hwnd, out self);
        if (self != null)
            return self.WndProc(msg, wParam, lParam);
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private nint WndProc(uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_ERASEBKGND:
                return 1;

            case WM_PAINT:
            {
                var ps = new PAINTSTRUCT();
                var hdc = BeginPaint(_hwnd, out ps);
                if (hdc != 0)
                {
                    Render(hdc);
                    EndPaint(_hwnd, ref ps);
                }
                return 0;
            }

            case WM_LBUTTONDOWN:
            {
                if (_finished) return 0;
                var (cx, cy) = UnpackMouse(lParam);
                _dragging = true;
                _pressedHit = _hovered;
                _hovered = null;
                _dragStart = new POINT { X = cx + _monitorBounds.Left, Y = cy + _monitorBounds.Top };
                SetCapture(_hwnd);
                _hasSelection = false;
                Redraw();
                return 0;
            }

            case WM_MOUSEMOVE:
            {
                if (_finished) return 0;
                var (cx, cy) = UnpackMouse(lParam);
                var pos = new POINT { X = cx + _monitorBounds.Left, Y = cy + _monitorBounds.Top };
                if (_dragging)
                {
                    ClampToMonitor(ref pos);
                    var rect = NormalizeRect(_dragStart, pos);
                    if (!_hasSelection || !RectEquals(rect, _selection))
                    {
                        _selection = rect;
                        _hasSelection = true;
                        Redraw();
                    }
                }
                else
                {
                    var hit = WindowPicker.HitTest(_windows, pos.X, pos.Y);
                    if (!ReferenceEquals(hit, _hovered))
                    {
                        _hovered = hit;
                        Redraw();
                    }
                }
                return 0;
            }

            case WM_LBUTTONUP:
            {
                if (!_dragging || _finished) return 0;
                _dragging = false;
                ReleaseCapture();
                var (cx, cy) = UnpackMouse(lParam);
                var up = new POINT { X = cx + _monitorBounds.Left, Y = cy + _monitorBounds.Top };
                ClampToMonitor(ref up);
                var final = NormalizeRect(_dragStart, up);

                if (final.Width >= 4 && final.Height >= 4)
                {
                    // A drag over a window is a capture OF that window: the drag's
                    // starting point decides which app lends the capture its name.
                    var origin = WindowPicker.HitTest(_windows, _dragStart.X, _dragStart.Y);
                    Finish(new Result { Rect = final, Window = origin });
                }
                else if (_pressedHit != null)
                {
                    Finish(new Result { Rect = _pressedHit.Bounds, Window = _pressedHit });
                }
                else
                {
                    _hasSelection = false;
                    Redraw();
                }
                return 0;
            }

            case WM_KEYDOWN:
            {
                if (_finished) return 0;
                if ((int)wParam == unchecked((int)VK_ESCAPE))
                {
                    _finished = true;
                    DebugLog.Write("win32overlay: escape");
                    Cancelled?.Invoke();
                    return 0;
                }
                if ((int)wParam == unchecked((int)VK_RETURN))
                {
                    Finish(new Result { Rect = _monitorBounds });
                    return 0;
                }
                return 0;
            }

            case WM_CLOSE:
                return 0;
        }
        return DefWindowProcW(_hwnd, msg, wParam, lParam);
    }

    private void Finish(Result result)
    {
        if (_finished) return;
        _finished = true;
        DebugLog.Write($"win32overlay: picked {result.Rect.Width}x{result.Rect.Height} window={result.Window?.Title ?? "none"}");
        Picked?.Invoke(result);
    }

    // ---- rendering ----

    private void Redraw()
    {
        if (_hwnd == 0) return;
        InvalidateRect(_hwnd, 0, false);
        UpdateWindow(_hwnd); // synchronous: the frame must not lag behind the mouse
    }

    private void Render(nint hdc)
    {
        if (_memDc == 0 || _dimmedBitmap == 0 || _brightBitmap == 0) return;
        var w = _sliceW;
        var h = _sliceH;

        // Everything is staged into the composite buffer; the window itself only
        // ever sees the finished frame. Drawing the layers straight onto the
        // window is what made the drag flicker.
        var target = _compositeDc != 0 ? _compositeDc : hdc;

        // 1. dimmed base
        var oldObj = SelectObject(_memDc, _dimmedBitmap);
        BitBlt(target, 0, 0, w, h, _memDc, 0, 0, SRCCOPY);

        // 2. bright cutout: the drag selection, or the hovered window
        RECT? bright = null;
        if (_hasSelection) bright = ToLocal(_selection);
        else if (_hovered != null) bright = ToLocal(_hovered.Bounds);

        if (bright is RECT br && br.Width > 0 && br.Height > 0)
        {
            SelectObject(_memDc, _brightBitmap);
            BitBlt(target, br.Left, br.Top, br.Width, br.Height, _memDc, br.Left, br.Top, SRCCOPY);
            SelectObject(_memDc, _dimmedBitmap);
            DrawBorderRect(target, br, ColBorder, 2);

            // 3. size chip hanging off the selection's bottom-right corner
            if (_hasSelection)
            {
                var label = $"{_selection.Width} × {_selection.Height}";
                var lx = Math.Clamp(br.Right + 8, 4, Math.Max(4, w - 150));
                var ly = Math.Clamp(br.Bottom + 8, 4, Math.Max(4, h - 44));
                DrawChip(target, label, lx, ly);
            }
        }

        // 4. hints bar, bottom-center, hidden mid-drag
        if (!_dragging)
            DrawHints(target, w, h);

        SelectObject(_memDc, oldObj);

        // 5. the single present
        if (target != hdc)
            BitBlt(hdc, 0, 0, w, h, target, 0, 0, SRCCOPY);
    }

    private static void DrawBorderRect(nint hdc, RECT rect, uint bgrColor, int thickness)
    {
        // Nested single-pixel frames: crisper than a thick pen, no rounded joins.
        for (var i = 0; i < thickness; i++)
        {
            var r = new RECT
            {
                Left = rect.Left - i - 1,
                Top = rect.Top - i - 1,
                Right = rect.Right + i + 1,
                Bottom = rect.Bottom + i + 1,
            };
            var brush = CreateSolidBrush(bgrColor);
            FrameRect(hdc, ref r, brush);
            DeleteObject(brush);
        }
    }

    private static void DrawChip(nint hdc, string text, int x, int y)
    {
        var font = CreateFontW(22, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 0, 0, "Cascadia Mono");
        if (font == 0) return;
        var oldFont = SelectObject(hdc, font);
        SetBkMode(hdc, TRANSPARENT_BK);

        var measure = new RECT();
        DrawTextW(hdc, text, text.Length, ref measure, DT_CALCRECT);
        var tw = measure.Width + 22;
        var th = measure.Height + 14;

        var bg = new RECT { Left = x, Top = y, Right = x + tw, Bottom = y + th };
        var brush = CreateSolidBrush(ColChipBg);
        FillRect(hdc, ref bg, brush);
        DeleteObject(brush);

        SetTextColor(hdc, ColInk);
        var textRect = new RECT { Left = x + 11, Top = y + 6, Right = x + tw, Bottom = y + th };
        DrawTextW(hdc, text, text.Length, ref textRect, 0);

        SelectObject(hdc, oldFont);
        DeleteObject(font);
    }

    private static void DrawHints(nint hdc, int w, int h)
    {
        const string text = "drag an area    click a window    Enter full screen    Esc cancel";
        var font = CreateFontW(22, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 0, 0, "Cascadia Mono");
        if (font == 0) return;
        var oldFont = SelectObject(hdc, font);
        SetBkMode(hdc, TRANSPARENT_BK);

        var measure = new RECT();
        DrawTextW(hdc, text, text.Length, ref measure, DT_CALCRECT);
        var tw = measure.Width + 44;
        var th = measure.Height + 20;
        var x = Math.Max(0, (w - tw) / 2);
        var y = Math.Max(0, h - th - 48);

        var bg = new RECT { Left = x, Top = y, Right = x + tw, Bottom = y + th };
        var brush = CreateSolidBrush(ColChipBg);
        FillRect(hdc, ref bg, brush);
        DeleteObject(brush);

        SetTextColor(hdc, ColInkDim);
        var textRect = new RECT { Left = x + 22, Top = y + 9, Right = x + tw, Bottom = y + th };
        DrawTextW(hdc, text, text.Length, ref textRect, 0);

        SelectObject(hdc, oldFont);
        DeleteObject(font);
    }

    // ---- helpers ----

    private RECT ToLocal(RECT virtualRect)
    {
        var left = Math.Max(virtualRect.Left, _monitorBounds.Left) - _monitorBounds.Left;
        var top = Math.Max(virtualRect.Top, _monitorBounds.Top) - _monitorBounds.Top;
        var right = Math.Min(virtualRect.Right, _monitorBounds.Right) - _monitorBounds.Left;
        var bottom = Math.Min(virtualRect.Bottom, _monitorBounds.Bottom) - _monitorBounds.Top;
        if (right <= left || bottom <= top) return new RECT();
        return new RECT { Left = left, Top = top, Right = right, Bottom = bottom };
    }

    private void ClampToMonitor(ref POINT pos)
    {
        pos.X = Math.Clamp(pos.X, _monitorBounds.Left, _monitorBounds.Right - 1);
        pos.Y = Math.Clamp(pos.Y, _monitorBounds.Top, _monitorBounds.Bottom - 1);
    }

    private static RECT NormalizeRect(POINT a, POINT b) => new()
    {
        Left = Math.Min(a.X, b.X),
        Top = Math.Min(a.Y, b.Y),
        Right = Math.Max(a.X, b.X),
        Bottom = Math.Max(a.Y, b.Y),
    };

    private static bool RectEquals(RECT a, RECT b) =>
        a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    /// <summary>Tear down the window and its GDI objects. Idempotent.</summary>
    public void Close()
    {
        if (_hwnd != 0)
        {
            lock (_byHwnd) _byHwnd.Remove(_hwnd);
            DestroyWindow(_hwnd);
            _hwnd = 0;
        }
        if (_compositeBitmap != 0) { DeleteObject(_compositeBitmap); _compositeBitmap = 0; }
        if (_compositeDc != 0) { DeleteDC(_compositeDc); _compositeDc = 0; }
        if (_dimmedBitmap != 0) { DeleteObject(_dimmedBitmap); _dimmedBitmap = 0; }
        if (_brightBitmap != 0) { DeleteObject(_brightBitmap); _brightBitmap = 0; }
        if (_memDc != 0) { DeleteDC(_memDc); _memDc = 0; }
    }
}
