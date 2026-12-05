using System.Runtime.InteropServices;

namespace Cli;

/// <summary>Finds the window that should own any WAM dialog.</summary>
internal static partial class WindowHandle
{
    private const uint GetRootOwner = 3; // GA_ROOTOWNER

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    public static IntPtr ForConsole()
    {
        var console = GetConsoleWindow();
        if (console == IntPtr.Zero) return GetForegroundWindow();

        // Under Windows Terminal, GetConsoleWindow returns a hidden pseudo-window;
        // its root owner is the visible terminal window.
        var owner = GetAncestor(console, GetRootOwner);
        return owner != IntPtr.Zero ? owner : console;
    }
}
