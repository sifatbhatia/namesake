using Namesake.App.Capture;
using Namesake.App.Native;
using static Namesake.App.Native.NativeMethods;

namespace Namesake.App.Services;

/// <summary>
/// Namesake's ears: global hotkeys registered on the hidden message window.
/// Ctrl+Shift+2 picks an area or a window, Ctrl+Shift+1 takes the screen.
/// Both are configurable in settings; failures to register (another app owns
/// the combination) are quiet — the tray menu always works.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int IdArea = 1;
    private const int IdFullscreen = 2;

    private readonly NativeWindow _window;

    public HotkeyService(NativeWindow window)
    {
        _window = window;
        _window.HotkeyPressed += OnHotkey;
        Register();
    }

    public void Register()
    {
        var s = SettingsService.Instance.Current;
        // Re-register everything: un-register first so changed bindings take effect.
        UnregisterHotKey(_window.Handle, IdArea);
        UnregisterHotKey(_window.Handle, IdFullscreen);
        RegisterHotKey(_window.Handle, IdArea, s.AreaHotkeyModifiers | MOD_NOREPEAT, s.AreaHotkeyKey);
        RegisterHotKey(_window.Handle, IdFullscreen, s.FullHotkeyModifiers | MOD_NOREPEAT, s.FullHotkeyKey);
    }

    private void OnHotkey(int id)
    {
        switch (id)
        {
            case IdArea:
                CaptureOrchestrator.Instance.StartAreaCapture();
                break;
            case IdFullscreen:
                CaptureOrchestrator.Instance.StartFullscreenCapture();
                break;
        }
    }

    public void Dispose()
    {
        UnregisterHotKey(_window.Handle, IdArea);
        UnregisterHotKey(_window.Handle, IdFullscreen);
    }
}
