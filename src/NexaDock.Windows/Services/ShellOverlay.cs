using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using static NexaDock.Windows.Interop.NativeMethods;

namespace NexaDock.Windows.Services;

/// <summary>
/// Start, Search and the other shell flyouts keep the foreground while open. The bar never takes
/// focus on a click (WS_EX_NOACTIVATE), so they do not close on their own when an icon is clicked,
/// and an app launched or activated meanwhile ends up behind them. Close them first.
/// </summary>
internal static class ShellOverlay
{
    private static readonly string[] OverlayHosts =
    {
        "StartMenuExperienceHost", "SearchHost", "SearchApp", "ShellExperienceHost", "ShellHost",
    };

    /// <summary>Closes Start/Search if it has the foreground, waiting briefly until it is gone.</summary>
    public static void DismissIfOpen()
    {
        var fg = GetForegroundWindow();
        if (!IsOverlay(fg))
        {
            return;
        }

        var inputs = new[] { Win32WindowTracker.Key(VK_ESCAPE, false), Win32WindowTracker.Key(VK_ESCAPE, true) };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());

        // Start hands the foreground back to the window that had it before; wait for that, so our
        // own SetForegroundWindow comes after it and wins.
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 500 && IsOverlay(GetForegroundWindow()))
        {
            Thread.Sleep(15);
        }
    }

    private static bool IsOverlay(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var cls = new StringBuilder(64);
        GetClassName(hwnd, cls, cls.Capacity);
        if (cls.ToString() != "Windows.UI.Core.CoreWindow")
        {
            return false;
        }

        GetWindowThreadProcessId(hwnd, out var pid);
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return Array.IndexOf(OverlayHosts, p.ProcessName) >= 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
