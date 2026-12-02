using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Namesake.App.Capture;

/// <summary>A Grid that shows the crosshair cursor — the whole overlay is one big target.</summary>
public sealed class CursorGrid : Grid
{
    public CursorGrid()
    {
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Cross);
    }
}
