using System.Diagnostics;
using static RbiDictate.App.Native.NativeMethods;

namespace RbiDictate.App.Output;

internal static class ForegroundApp
{
    /// <summary>Process name of the window the user is typing into (e.g. "outlook", "ms-teams"), or null.</summary>
    public static string? ProcessName()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                return null;
            }
            GetWindowThreadProcessId(hwnd, out var pid);
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName.ToLowerInvariant();
        }
        catch (Exception)
        {
            return null; // process exited, or access denied
        }
    }
}
