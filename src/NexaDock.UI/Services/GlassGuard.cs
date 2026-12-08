using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Diagnostics;
using NexaDock.UI.Localization;

namespace NexaDock.UI.Services;

/// <summary>
/// Keeps an eye on the background blur of every bar. Windows sometimes drops it (after a display
/// change, sleep, a driver hiccup); the guard puts it back. When that keeps happening, or the
/// graphics card stops rendering for WPF, it switches to the painted glass by itself and says so.
/// </summary>
public sealed class GlassGuard
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(4);

    private readonly IBackdropService _backdrop;
    private readonly ISettingsService _settings;
    private readonly IAppShell _shell;
    private readonly ILogger<GlassGuard> _logger;
    private readonly GlassHealth _health = new();
    private readonly Dictionary<IntPtr, (Window Window, Func<bool> Dark)> _bars = [];
    private readonly DispatcherTimer _timer;
    private bool _hooked;
    private bool _gaveUp;

    public GlassGuard(IBackdropService backdrop, ISettingsService settings, IAppShell shell, ILogger<GlassGuard> logger)
    {
        _backdrop = backdrop;
        _settings = settings;
        _shell = shell;
        _logger = logger;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = CheckEvery };
        _timer.Tick += (_, _) => Check();
    }

    /// <summary>Starts watching a bar whose blur was just applied.</summary>
    public void Watch(Window window, IntPtr hwnd, Func<bool> dark)
    {
        _bars[hwnd] = (window, dark);
        if (!_hooked)
        {
            _hooked = true;
            SystemEvents.DisplaySettingsChanged += OnSystemChanged;
            SystemEvents.PowerModeChanged += OnPowerChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            RenderCapability.TierChanged += OnTierChanged;
        }

        _timer.Start();
    }

    public void Forget(IntPtr hwnd)
    {
        _bars.Remove(hwnd);
        if (_bars.Count == 0)
        {
            _timer.Stop();
        }
    }

    private void Check()
    {
        if (_gaveUp)
        {
            return;
        }

        foreach (var (hwnd, bar) in _bars.ToList())
        {
            if (!bar.Window.IsVisible || _backdrop.IsBlurIntact(hwnd) != false)
            {
                continue;
            }

            _logger.LogWarning("Windows dropped the bar's background blur; putting it back.");
            _backdrop.TryApply(hwnd, new BackdropOptions(bar.Dark(), Steady: true));
            if (_health.RecordRepair(DateTimeOffset.UtcNow))
            {
                GiveUp($"blur dropped {_health.RecentRepairs} times in {GlassHealth.Window.TotalMinutes:0} minutes");
                return;
            }
        }
    }

    /// <summary>After display changes, sleep and unlock the blur is put back as a precaution.</summary>
    private void Refresh()
    {
        if (_gaveUp)
        {
            return;
        }

        foreach (var (hwnd, bar) in _bars.ToList())
        {
            _backdrop.TryApply(hwnd, new BackdropOptions(bar.Dark(), Steady: true));
        }
    }

    private void Later(Action action) =>
        Application.Current?.Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(1500);
            action();
        });

    private void OnSystemChanged(object? sender, EventArgs e) => Later(Refresh);

    private void OnPowerChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            Later(Refresh);
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)
        {
            Later(Refresh);
        }
    }

    private void OnTierChanged(object? sender, EventArgs e)
    {
        var tier = RenderCapability.Tier >> 16;
        _logger.LogInformation("Graphics rendering tier changed to {Tier}.", tier);
        if (tier < 2)
        {
            Application.Current?.Dispatcher.BeginInvoke(() => GiveUp("the graphics card stopped hardware rendering"));
        }
    }

    private void GiveUp(string reason)
    {
        if (_gaveUp || !_settings.Current.BackgroundBlur)
        {
            return;
        }

        _gaveUp = true;
        _timer.Stop();
        _logger.LogWarning("Background blur is unreliable on this PC ({Reason}); switching to painted glass.", reason);
        _settings.Update(s => s with { BackgroundBlur = false });
        _settings.Flush();
        _shell.Notify(Loc.T("glass.autoOff.title"), Loc.T("glass.autoOff.body"));
        _shell.Restart();
    }
}
