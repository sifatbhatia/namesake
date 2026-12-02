using System.Runtime.InteropServices;
using static Namesake.App.Native.NativeMethods;

namespace Namesake.App.Native;

/// <summary>Extended window style surgery the Win32 interop file cannot do alone on 64-bit.</summary>
internal static class NativeWindowExStyle
{
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr64(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(nint hWnd, int nIndex, int dwNewLong);

    public static void Set(nint hwnd, int style)
    {
        if (Environment.Is64BitProcess)
            SetWindowLongPtr64(hwnd, GWL_EXSTYLE, style);
        else
            SetWindowLong32(hwnd, GWL_EXSTYLE, style);
    }
}
