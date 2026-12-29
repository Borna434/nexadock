using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Layout;
using NexaDock.Core.Models;
using static NexaDock.Windows.Interop.NativeMethods;

namespace NexaDock.Windows.Services;

/// <summary>
/// Tracks windows that would appear on the Windows taskbar, using WinEvent hooks (with a slow
/// safety poll) so the Apps widget updates as soon as windows open, close or gain focus.
/// </summary>
public sealed class Win32WindowTracker : IWindowTracker, IDisposable
{
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
        "XamlExplorerHostIslandWindow", "TopLevelWindowForOverflowXamlIsland",
    };

    private static PROPERTYKEY _aumidKey = new() { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
    private static Guid _propertyStoreIid = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");

    private readonly ILogger<Win32WindowTracker> _logger;
    private readonly int _ownProcessId = Environment.ProcessId;
    private readonly Dictionary<int, ProcessIdentity> _processCache = new();
    private readonly List<IntPtr> _hooks = new();
    private readonly WinEventDelegate _callback;
    private DispatcherTimer? _debounce;
    private DispatcherTimer? _poll;
    private IReadOnlyList<TrackedWindow> _windows = Array.Empty<TrackedWindow>();

    public Win32WindowTracker(ILogger<Win32WindowTracker> logger)
    {
        _logger = logger;
        _callback = OnWinEvent; // keep the delegate alive for the lifetime of the hooks
    }

    public IReadOnlyList<TrackedWindow> Windows => _windows;

    public IntPtr ForegroundWindow { get; private set; }

    public event EventHandler? Changed;

    public void Start()
    {
        if (_debounce is not null)
        {
            return;
        }

        _debounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(90) };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            Refresh();
        };

        _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
        _poll.Tick += (_, _) =>
        {
            Refresh();
            RaiseForegroundMoved(); // fallback if a location event was missed
        };
        _poll.Start();

        _moveDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _moveDebounce.Tick += (_, _) =>
        {
            _moveDebounce.Stop();
            RaiseForegroundMoved();
        };

        const uint flags = WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS;
        Hook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, flags);
        Hook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND, flags);
        Hook(EVENT_OBJECT_CREATE, EVENT_OBJECT_HIDE, flags);
        Hook(EVENT_OBJECT_NAMECHANGE, EVENT_OBJECT_NAMECHANGE, flags);
        Hook(EventSystemMoveSizeEnd, EventSystemMoveSizeEnd, flags); // a window dragged to another display
        Hook(EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED, flags);
        Hook(EventObjectLocationChange, EventObjectLocationChange, flags);

        Refresh();
        _logger.LogInformation("Window tracker started with {Count} hooks.", _hooks.Count);
    }

    private void Hook(uint min, uint max, uint flags)
    {
        var h = SetWinEventHook(min, max, IntPtr.Zero, _callback, 0, 0, flags);
        if (h != IntPtr.Zero)
        {
            _hooks.Add(h);
        }
    }

    private const uint EventObjectLocationChange = 0x800B;

    private DispatcherTimer? _moveDebounce;

    public event EventHandler? ForegroundMoved;

    private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (eventType == EventObjectLocationChange)
        {
            // Only the window in front matters (full screen on/off); other windows moving are noise.
            if (idObject == OBJID_WINDOW && idChild == 0 && hwnd == GetForegroundWindow())
            {
                _moveDebounce?.Stop();
                _moveDebounce?.Start();
            }

            return;
        }

        if (eventType != EVENT_SYSTEM_FOREGROUND && (idObject != OBJID_WINDOW || idChild != 0))
        {
            return;
        }

        // Debounce bursts (a window opening fires create/show/name events back to back).
        _debounce?.Stop();
        _debounce?.Start();
    }

    public void Refresh()
    {
        var foreground = GetForegroundWindow();
        var list = new List<TrackedWindow>();
        var livePids = new HashSet<int>();

        EnumWindows((hwnd, _) =>
        {
            if (TryDescribe(hwnd, foreground, out var window))
            {
                list.Add(window);
                livePids.Add(window.ProcessId);
            }

            return true;
        }, IntPtr.Zero);

        foreach (var pid in _processCache.Keys.Where(p => !livePids.Contains(p)).ToList())
        {
            _processCache.Remove(pid);
        }

        var changed = foreground != ForegroundWindow || !list.SequenceEqual(_windows);
        ForegroundWindow = foreground;
        _windows = list;
        if (changed)
        {
            RememberFullscreenFront();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void RaiseForegroundMoved()
    {
        RememberFullscreenFront();
        ForegroundMoved?.Invoke(this, EventArgs.Empty);
    }

    private bool TryDescribe(IntPtr hwnd, IntPtr foreground, out TrackedWindow window)
    {
        window = null!;
        if (!IsWindowVisible(hwnd) || IsCloaked(hwnd))
        {
            return false;
        }

        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        var appWindow = (ex & WS_EX_APPWINDOW) != 0;
        if (!appWindow && ((ex & WS_EX_TOOLWINDOW) != 0 || (ex & WS_EX_NOACTIVATE) != 0 || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero))
        {
            return false;
        }

        var length = GetWindowTextLength(hwnd);
        if (length == 0)
        {
            return false;
        }

        var className = GetClass(hwnd);
        if (IgnoredClasses.Contains(className))
        {
            return false;
        }

        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == _ownProcessId)
        {
            return false;
        }

        var title = new StringBuilder(length + 1);
        GetWindowText(hwnd, title, title.Capacity);

        var identity = GetProcessIdentity(pid);
        var aumid = className == "ApplicationFrameWindow" ? GetWindowAumid(hwnd) : identity.PackageAumid;
        if (className == "ApplicationFrameWindow" && aumid is null)
        {
            return false; // empty UWP frame (app still starting or suspended)
        }

        window = new TrackedWindow(hwnd, title.ToString(), pid, identity.ExecutablePath, aumid, IsIconic(hwnd), hwnd == foreground);
        return true;
    }

    private static bool IsCloaked(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static string GetClass(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private ProcessIdentity GetProcessIdentity(int pid)
    {
        if (_processCache.TryGetValue(pid, out var cached))
        {
            return cached;
        }

        string? path = null;
        string? aumid = null;
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle != IntPtr.Zero)
        {
            try
            {
                var size = 1024;
                var sb = new StringBuilder(size);
                if (QueryFullProcessImageName(handle, 0, sb, ref size))
                {
                    path = sb.ToString();
                }

                var len = 256u;
                var id = new StringBuilder((int)len);
                if (GetApplicationUserModelId(handle, ref len, id) == 0)
                {
                    aumid = id.ToString();
                }
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        var identity = new ProcessIdentity(path, aumid);
        _processCache[pid] = identity;
        return identity;
    }

    private static string? GetWindowAumid(IntPtr hwnd)
    {
        if (SHGetPropertyStoreForWindow(hwnd, ref _propertyStoreIid, out var store) != 0 || store is null)
        {
            return null;
        }

        try
        {
            if (store.GetValue(ref _aumidKey, out var pv) != 0)
            {
                return null;
            }

            try
            {
                return pv.vt == VT_LPWSTR ? Marshal.PtrToStringUni(pv.pointerValue) : null;
            }
            finally
            {
                PropVariantClear(ref pv);
            }
        }
        finally
        {
            NexaDock.Windows.Interop.ComRelease.Release(store);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(IntPtr hProcess, ref uint applicationUserModelIdLength, StringBuilder applicationUserModelId);

    public void Activate(IntPtr hwnd)
    {
        if (!IsWindow(hwnd))
        {
            return;
        }

        ShellOverlay.DismissIfOpen();

        if (IsIconic(hwnd))
        {
            ShowWindow(hwnd, SW_RESTORE);
        }

        if (!SetForegroundWindow(hwnd))
        {
            // Foreground lock: a synthetic Alt press grants this process the right to switch.
            var inputs = new[] { Key(VK_MENU, false), Key(VK_MENU, true) };
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
            SetForegroundWindow(hwnd);
        }

        Refresh();
    }

    public void Minimize(IntPtr hwnd)
    {
        if (IsWindow(hwnd))
        {
            ShowWindow(hwnd, SW_MINIMIZE);
        }
    }

    public void Close(IntPtr hwnd)
    {
        if (IsWindow(hwnd))
        {
            PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <summary>Windows that were full screen while in front; they still cover their display after focus moves on.</summary>
    private readonly HashSet<IntPtr> _wasFullscreen = new();

    public bool IsCoveredByFullscreen(MonitorInfo monitor)
    {
        RememberFullscreenFront();
        return FullscreenRule.IsCovered(monitor.Bounds, Describe(GetForegroundWindow()), WindowStack(), IsSystemBusy());
    }

    public bool IsFullscreenAppFocused { get; private set; }

    /// <summary>Notes whether the window in front is full screen on its own display.</summary>
    private void RememberFullscreenFront()
    {
        var fg = GetForegroundWindow();
        var front = Describe(fg);
        if (front.Role == ScreenWindowRole.Passing)
        {
            return; // switching windows: the last answer still holds
        }

        IsFullscreenAppFocused = front.Role == ScreenWindowRole.App
            && DisplayOf(fg) is { } display
            && FullscreenRule.IsFullscreen(front, display, IsSystemBusy());

        if (IsFullscreenAppFocused)
        {
            _wasFullscreen.RemoveWhere(h => !IsWindow(h));
            _wasFullscreen.Add(fg);
        }
    }

    /// <summary>Visible top-level windows, topmost first, without overlays and helper windows.</summary>
    private List<ScreenWindow> WindowStack()
    {
        const long overlay = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WsExTransparent;
        var stack = new List<ScreenWindow>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || IsCloaked(hwnd))
            {
                return true;
            }

            var window = Describe(hwnd);
            if (window.Role == ScreenWindowRole.Desktop)
            {
                stack.Add(window);
                return false; // nothing below the desktop shows
            }

            if (window.Role == ScreenWindowRole.App && (GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & overlay) == 0)
            {
                stack.Add(window);
            }

            return true;
        }, IntPtr.Zero);
        return stack;
    }

    private ScreenWindow Describe(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r))
        {
            return new ScreenWindow(ScreenWindowRole.Passing, default);
        }

        GetWindowThreadProcessId(hwnd, out var pid);
        var role = pid == _ownProcessId ? ScreenWindowRole.Desk : RoleOf(hwnd);
        var style = GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
        return new ScreenWindow(
            role,
            new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top),
            IsBorderless: (style & WsCaption) != WsCaption,
            IsMaximized: IsZoomed(hwnd),
            WasFullscreen: _wasFullscreen.Contains(hwnd));
    }

    private static ScreenWindowRole RoleOf(IntPtr hwnd)
    {
        if (hwnd == GetShellWindow() || hwnd == GetDesktopWindow())
        {
            return ScreenWindowRole.Desktop;
        }

        return GetClass(hwnd) switch
        {
            "Progman" or "WorkerW" => ScreenWindowRole.Desktop,
            "Windows.UI.Core.CoreWindow" => ScreenWindowRole.Desk,

            // Alt+Tab and Task View (Windows 11, Windows 10), and what holds the focus between two windows.
            "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "TaskSwitcherWnd" or "ForegroundStaging"
                or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" => ScreenWindowRole.Passing,
            _ => ScreenWindowRole.App,
        };
    }

    private static PixelRect? DisplayOf(IntPtr hwnd)
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>(), szDevice = string.Empty };
        return GetMonitorInfo(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), ref info)
            ? new PixelRect(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right - info.rcMonitor.Left, info.rcMonitor.Bottom - info.rcMonitor.Top)
            : null;
    }

    private static bool IsSystemBusy() =>
        SHQueryUserNotificationState(out var state) == 0
        && state is QunsBusy or QunsRunningD3DFullScreen or QunsPresentationMode;

    private const long WsExTransparent = 0x00000020L;
    private const int GwlStyle = -16;
    private const long WsCaption = 0x00C00000;
    private const int QunsBusy = 2;
    private const int QunsRunningD3DFullScreen = 3;
    private const int QunsPresentationMode = 4;

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    internal static INPUT Key(ushort vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        u = new INPUTUNION { ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? KEYEVENTF_KEYUP : 0 } },
    };

    public void Dispose()
    {
        foreach (var h in _hooks)
        {
            UnhookWinEvent(h);
        }

        _hooks.Clear();
        _poll?.Stop();
        _debounce?.Stop();
    }

    private sealed record ProcessIdentity(string? ExecutablePath, string? PackageAumid);

    private const uint EventSystemMoveSizeEnd = 0x000B;

    public string? GetMonitorDeviceName(IntPtr hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
        if (monitor == IntPtr.Zero)
        {
            return null;
        }

        var info = new MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>(), szDevice = string.Empty };
        return GetMonitorInfo(monitor, ref info) ? info.szDevice : null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
}
