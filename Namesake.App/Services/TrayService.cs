using Namesake.App.Capture;
using Namesake.App.Native;
using Namesake.App.Views;
using static Namesake.App.Native.NativeMethods;

namespace Namesake.App.Services;

/// <summary>
/// Namesake lives here: a quiet icon in the notification area. Left-click picks
/// an area; right-click offers capture, settings and exit. Uses the hidden
/// message window for callbacks so it survives every other window closing.
/// </summary>
public sealed class TrayService : IDisposable
{
    private const uint TrayIconId = 1;

    private const int CmdArea = 1001;
    private const int CmdFullscreen = 1002;
    private const int CmdSettings = 1003;
    private const int CmdExit = 1004;

    private readonly NativeWindow _window;
    private nint _icon;
    private bool _added;

    public TrayService(NativeWindow window)
    {
        _window = window;
        _window.TrayContextMenu += OnContextMenu;
        _window.TrayActivated += OnActivated;
        AddIcon();
    }

    private void AddIcon()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "TrayIcon.ico");
        if (File.Exists(iconPath))
            _icon = LoadImageW(0, iconPath, IMAGE_ICON, 0, 0, LR_LOADFROMFILE);

        var data = new NOTIFYICONDATA
        {
            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _window.Handle,
            uID = TrayIconId,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP,
            uCallbackMessage = NativeWindow.WM_TRAYICON,
            hIcon = _icon,
            szTip = "Namesake — screenshots that name themselves",
        };
        _added = Shell_NotifyIconW(NIM_ADD, ref data);
    }

    private void OnActivated()
    {
        CaptureOrchestrator.Instance.StartAreaCapture();
    }

    private void OnContextMenu(int x, int y)
    {
        var menu = CreatePopupMenu();
        if (menu == 0) return;
        try
        {
            AppendMenuW(menu, MF_STRING, CmdArea, "Capture an area\tCtrl+Shift+2");
            AppendMenuW(menu, MF_STRING, CmdFullscreen, "Capture the screen\tCtrl+Shift+1");
            AppendMenuW(menu, MF_SEPARATOR, 0, null);
            AppendMenuW(menu, MF_STRING, CmdSettings, "Settings");
            AppendMenuW(menu, MF_STRING, CmdExit, "Quit Namesake");

            // Required for the menu to dismiss properly when clicking away.
            SetForegroundWindow(_window.Handle);
            var cmd = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_NONOTIFY | TPM_BOTTOMALIGN | TPM_LEFTALIGN, x, y, 0, _window.Handle, 0);

            switch (cmd)
            {
                case CmdArea:
                    CaptureOrchestrator.Instance.StartAreaCapture();
                    break;
                case CmdFullscreen:
                    CaptureOrchestrator.Instance.StartFullscreenCapture();
                    break;
                case CmdSettings:
                    SettingsWindow.ShowOrActivate();
                    break;
                case CmdExit:
                    Microsoft.UI.Xaml.Application.Current.Exit();
                    break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        if (_added)
        {
            var data = new NOTIFYICONDATA
            {
                cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NOTIFYICONDATA>(),
                hWnd = _window.Handle,
                uID = TrayIconId,
            };
            Shell_NotifyIconW(NIM_DELETE, ref data);
        }
        if (_icon != 0) DestroyIcon(_icon);
    }
}
