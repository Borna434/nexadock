using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Models;
using NexaDock.Windows.Interop;
using static NexaDock.Windows.Interop.NativeMethods;

namespace NexaDock.Windows.Services;

/// <summary>
/// Uses the documented DWM system backdrop (DWMWA_SYSTEMBACKDROP_TYPE, Windows 11 build 22621+).
/// Set NEXADOCK_BACKDROP=fallback to force the translucent fallback for testing.
/// </summary>
public sealed class DwmBackdropService : IBackdropService
{
    public const int MinimumBuild = 22621;
    public const string OverrideVariable = "NEXADOCK_BACKDROP";

    private readonly ILogger<DwmBackdropService> _logger;
    private readonly HashSet<IntPtr> _accentWindows = [];

    public DwmBackdropService(ILogger<DwmBackdropService> logger, ISettingsService? settings = null)
    {
        _logger = logger;
        var build = Environment.OSVersion.Version.Build;
        var supported = OperatingSystem.IsWindowsVersionAtLeast(10, 0, MinimumBuild);
        var forcedByVariable = string.Equals(Environment.GetEnvironmentVariable(OverrideVariable), "fallback", StringComparison.OrdinalIgnoreCase);
        var blurOff = settings?.Current.BackgroundBlur == false;
        var forcedFallback = forcedByVariable || blurOff;

        var description = forcedFallback
            ? blurOff ? "Translucent glass (background blur turned off in Settings)" : "Translucent fallback (forced via NEXADOCK_BACKDROP)"
            : supported
                ? $"Native acrylic backdrop (DWM, build {build})"
                : $"Translucent fallback — system backdrop needs build {MinimumBuild}+, found {build}";

        Capabilities = new BackdropCapabilities(supported && !forcedFallback, build, description);
        PreferredKind = Capabilities.SupportsSystemBackdrop ? BackdropKind.NativeAcrylic : BackdropKind.TranslucentFallback;
    }

    public BackdropCapabilities Capabilities { get; }

    public BackdropKind PreferredKind { get; }

    public void SetRoundedCorners(IntPtr hwnd, bool rounded)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var corner = rounded ? DWMWCP_ROUND : 1 /* DWMWCP_DONOTROUND */;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
    }

    public bool TryApply(IntPtr hwnd, BackdropOptions options)
    {
        if (!Capabilities.SupportsSystemBackdrop || hwnd == IntPtr.Zero)
        {
            return false;
        }

        // Extend the (invisible) frame over the whole client area so the backdrop shows through
        // wherever WPF renders transparent pixels.
        var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        var hrFrame = DwmExtendFrameIntoClientArea(hwnd, ref margins);

        SetDarkMode(hwnd, options.DarkMode);

        var corner = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

        // The dock paints its own highlight rim; hide the system accent border.
        var border = unchecked((int)DWMWA_COLOR_NONE);
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(int));

        if (options.Steady && hrFrame >= 0 && TryAccentBlur(hwnd))
        {
            lock (_accentWindows)
            {
                _accentWindows.Add(hwnd);
            }

            _logger.LogInformation("Applied steady blur (accent policy).");
            return true;
        }

        var backdrop = DWMSBT_TRANSIENTWINDOW;
        var hr = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));

        if (hr < 0 || hrFrame < 0)
        {
            _logger.LogWarning("DWM backdrop rejected (frame 0x{Frame:X8}, backdrop 0x{Backdrop:X8}).", hrFrame, hr);
            return false;
        }

        _logger.LogInformation("Applied DWM acrylic backdrop.");
        return true;
    }

    /// <summary>
    /// The blur tools like TranslucentTB put behind the taskbar: unlike the system backdrop it
    /// stays on whether or not the window is active. Plain blur-behind: the acrylic accent renders
    /// black under the bar's extended frame. The bar paints its own tint over it.
    /// </summary>
    private bool TryAccentBlur(IntPtr hwnd)
    {
        var none = DWMSBT_NONE;
        DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref none, sizeof(int));

        var accent = new AccentPolicy { AccentState = ACCENT_ENABLE_BLURBEHIND, AccentFlags = 0, GradientColor = 0 };
        var size = Marshal.SizeOf<AccentPolicy>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WindowCompositionAttributeData { Attribute = WCA_ACCENT_POLICY, Data = ptr, SizeOfData = size };
            if (SetWindowCompositionAttribute(hwnd, ref data))
            {
                return true;
            }
        }
        catch (EntryPointNotFoundException)
        {
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }

        _logger.LogWarning("Accent blur unavailable; using the system backdrop.");
        return false;
    }

    public bool? IsBlurIntact(IntPtr hwnd)
    {
        lock (_accentWindows)
        {
            if (hwnd == IntPtr.Zero || !_accentWindows.Contains(hwnd))
            {
                return null;
            }
        }

        if (!IsWindow(hwnd))
        {
            lock (_accentWindows)
            {
                _accentWindows.Remove(hwnd);
            }

            return null;
        }

        var size = Marshal.SizeOf<AccentPolicy>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(new AccentPolicy(), ptr, false);
            var data = new WindowCompositionAttributeData { Attribute = WCA_ACCENT_POLICY, Data = ptr, SizeOfData = size };
            if (!GetWindowCompositionAttribute(hwnd, ref data))
            {
                return null;
            }

            return Marshal.PtrToStructure<AccentPolicy>(ptr).AccentState == ACCENT_ENABLE_BLURBEHIND;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hwnd);

    private const int DWMSBT_NONE = 1;
    private const int WCA_ACCENT_POLICY = 19;
    private const int ACCENT_ENABLE_BLURBEHIND = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    public void SetDarkMode(IntPtr hwnd, bool dark)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var value = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, Marshal.SizeOf<int>());
    }
}
