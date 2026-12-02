using System.Collections.Concurrent;

namespace Namesake.App.Services;

/// <summary>Append-only debug log in temp — captures what the overlay pipeline actually did.</summary>
public static class DebugLog
{
    private static readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "namesake-debug.log");

    public static void Write(string message)
    {
        try
        {
            File.AppendAllText(Path, $"{DateTime.Now:HH:mm:ss.fff} {message}" + Environment.NewLine);
        }
        catch { }
    }

    public static void Clear()
    {
        try { File.Delete(Path); } catch { }
    }
}
