using System.Runtime.InteropServices;
using static Namesake.App.Native.NativeMethods;

namespace Namesake.App.Native;

/// <summary>
/// A hidden Win32 window that owns Namesake's message pump hooks: global hotkeys
/// arrive here as WM_HOTKEY, tray icon callbacks as app messages. WinUI windows
/// come and go; this one lives for the whole process, so registrations survive.
/// </summary>
public sealed class NativeWindow : IDisposable
{
    private const string ClassName = "NamesakeMessageWindow";

    private readonly WndProcDelegate _wndProc; // kept alive against GC for the window's lifetime
    private nint _hwnd;

    public nint Handle => _hwnd;

    /// <summary>Raised on the UI thread when a registered global hotkey fires. Args: the hotkey id.</summary>
    public event Action<int>? HotkeyPressed;

    /// <summary>Raised when the tray icon is right-clicked. Args: cursor x, y.</summary>
    public event Action<int, int>? TrayContextMenu;

    /// <summary>Raised when the tray icon is left-clicked.</summary>
    public event Action? TrayActivated;

    public const uint WM_TRAYICON = WM_USER + 101;

    public NativeWindow()
    {
        _wndProc = WndProc;
        var instance = GetModuleHandleW(0);

        var cls = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            style = 0,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            cbClsExtra = 0,
            cbWndExtra = 0,
            hInstance = instance,
            hIcon = 0,
            hCursor = 0,
            hbrBackground = 0,
            lpszMenuName = null,
            lpszClassName = ClassName,
            hIconSm = 0,
        };
        // Ignore failure when the class already exists (re-entrancy is harmless).
        RegisterClassExW(ref cls);

        _hwnd = CreateWindowExW(0, ClassName, "Namesake", 0, 0, 0, 0, 0, HWND_MESSAGE, 0, instance, 0);
        if (_hwnd == 0)
            throw new InvalidOperationException("Could not create Namesake's message window.");
    }

    private nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_HOTKEY:
                HotkeyPressed?.Invoke((int)wParam);
                return 0;

            case WM_TRAYICON:
                var mouse = (uint)(lParam.ToInt64() & 0xFFFF);
                if (mouse is WM_RBUTTONUP or WM_CONTEXTMENU)
                {
                    GetCursorPos(out var pt);
                    TrayContextMenu?.Invoke(pt.X, pt.Y);
                }
                else if (mouse == WM_LBUTTONUP)
                {
                    TrayActivated?.Invoke();
                }
                return 0;
        }
        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hwnd != 0)
        {
            DestroyWindow(_hwnd);
            _hwnd = 0;
        }
    }
}
