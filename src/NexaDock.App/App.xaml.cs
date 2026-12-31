using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Network;
using NexaDock.Infrastructure.Network;
using NexaDock.Core;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Layout;
using NexaDock.Core.Settings;
using NexaDock.Core.Tray;
using NexaDock.Infrastructure;
using NexaDock.Infrastructure.Diagnostics;
using NexaDock.Infrastructure.Logging;
using NexaDock.Infrastructure.Storage;
using NexaDock.Core.Widgets;
using NexaDock.UI.Localization;
using NexaDock.UI.Services;
using NexaDock.UI.ViewModels;
using NexaDock.UI.Views;
using NexaDock.UI.Widgets;
using NexaDock.Windows.Services;

namespace NexaDock.App;

/// <summary>Composition root and process lifetime.</summary>
public partial class App : Application
{
    private const string CenteredLayoutKey = "layout.centered.v1";
    private const string TrayAddedKey = "layout.tray.v1";
    private const string ClipboardAddedKey = "layout.clipboard.v1";
    private const string PowerAddedKey = "layout.power.v1";

    private IHost? _host;
    private Mutex? _singleInstance;
    private EventWaitHandle? _showSignal;
    private RegisteredWaitHandle? _showSignalRegistration;
    private EventWaitHandle? _settingsSignal;
    private RegisteredWaitHandle? _settingsSignalRegistration;
    private EventWaitHandle? _exitSignal;
    private RegisteredWaitHandle? _exitSignalRegistration;
    private ILogger<App>? _logger;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Draw on the processor, not the graphics card. A game keeps the card busy even from the
        // background, and every WPF frame then waits seconds for its turn: the bar froze. The bar is
        // small and draws nothing while idle. Must be set before the first window.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        // Restart (after a restore or an update): wait until the previous instance has gone.
        var waitIndex = Array.FindIndex(e.Args, a => string.Equals(a, "--wait-for", StringComparison.OrdinalIgnoreCase));
        if (waitIndex >= 0 && waitIndex + 1 < e.Args.Length && int.TryParse(e.Args[waitIndex + 1], out var previousPid))
        {
            try
            {
                using var previous = System.Diagnostics.Process.GetProcessById(previousPid);
                previous.WaitForExit(20_000);
            }
            catch (ArgumentException)
            {
                // Already gone.
            }
        }

        if (e.Args.Contains("--uninstall", StringComparer.OrdinalIgnoreCase))
        {
            // From Settings › Apps: this process never shows a bar.
            Loc.Apply(Core.Models.AppLanguage.System);
            Uninstaller.Run(quiet: e.Args.Contains("--quiet", StringComparer.OrdinalIgnoreCase));
            Shutdown(0);
            return;
        }

        _singleInstance = new Mutex(initiallyOwned: true, ProductInfo.SingleInstanceMutexName, out var isFirst);
        if (isFirst && e.Args.Contains("--exit", StringComparer.OrdinalIgnoreCase))
        {
            // Nothing is running; "--exit" must not start the bar.
            _singleInstance.ReleaseMutex();
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown(0);
            return;
        }

        if (!isFirst)
        {
            // Another instance is running: ask it to show its bar (or Settings), then leave quietly.
            var eventName = e.Args.Contains("--settings", StringComparer.OrdinalIgnoreCase)
                ? ProductInfo.ShowSettingsEventName
                : ProductInfo.ShowDockEventName;
            if (e.Args.Contains("--exit", StringComparer.OrdinalIgnoreCase))
            {
                ExitRequest.Send($"--exit started by {ExitRequest.ParentProcessName()}");
            }
            else if (EventWaitHandle.TryOpenExisting(eventName, out var existing))
            {
                existing.Set();
                existing.Dispose();
            }

            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown(0);
            return;
        }

        // An unzipped download offers to install itself, before it creates any settings.
        if (Installer.Offer(e.Args))
        {
            Shutdown(0);
            return;
        }

        var builder = Host.CreateApplicationBuilder(e.Args);
        builder.Logging.ClearProviders();
        builder.Logging.AddDebug();
        var logLevel = string.Equals(Environment.GetEnvironmentVariable("NEXADOCK_LOG"), "debug", StringComparison.OrdinalIgnoreCase) ? LogLevel.Debug : LogLevel.Information;
        builder.Logging.AddProvider(new FileLoggerProvider(AppPaths.LogPath, logLevel));
        builder.Logging.SetMinimumLevel(logLevel);

        var services = builder.Services;
        services.AddSingleton(new AppDataLocation(AppPaths.DataDirectory));
        services.AddSingleton(sp => new SqliteSettingsStore(AppPaths.DatabasePath, sp.GetRequiredService<ILogger<SqliteSettingsStore>>()));
        services.AddSingleton<ISettingsStore>(sp => sp.GetRequiredService<SqliteSettingsStore>());
        services.AddSingleton<IKeyValueStore>(sp => sp.GetRequiredService<SqliteSettingsStore>());
        services.AddSingleton<IAudioService, CoreAudioService>();
        services.AddSingleton<IStorageNetworkMonitor, StorageNetworkMonitor>();
        services.AddSingleton<IKeyboardLayoutService, KeyboardLayoutService>();
        services.AddSingleton<IRadioService, WinRtRadioService>();
        services.AddSingleton<IWifiService, WifiService>();
        services.AddSingleton<IPowerService, PowerService>();
        services.AddSingleton<IBrightnessService, BrightnessService>();
        services.AddSingleton<LogitechBatteryService>();
        services.AddSingleton<SteelSeriesBatteryService>();
        services.AddSingleton<AirPodsBatteryService>();
        services.AddSingleton<HeadsetBatteryService>();
        services.AddSingleton<RazerBatteryService>();
        services.AddSingleton<BluetoothBatteryService>();
        services.AddSingleton<ControllerBatteryService>();
        services.AddSingleton<NexaDock.Core.Devices.IPeripheralBatteryService, PeripheralBatteries>();
        services.AddSingleton<PulseCenter>();
        services.AddSingleton<WallpaperAccent>();
        services.AddSingleton<NexaDock.Core.Calendar.ICalendarSource, NexaDock.Infrastructure.Calendar.IcsCalendarSource>();
        services.AddSingleton<NexaDock.Core.Calendar.IGoogleCalendarService, NexaDock.Infrastructure.Calendar.GoogleCalendarClient>();
        services.AddSingleton<NexaDock.Core.Calendar.IOutlookCalendarService, NexaDock.Infrastructure.Calendar.OutlookCalendarClient>();
        services.AddSingleton<CalendarFeed>();
        services.AddSingleton<NexaDock.Core.Launcher.IAppIndex, ShellAppIndex>();
        services.AddSingleton<NexaDock.Core.Launcher.IFileSearch, WindowsFileSearch>();
        services.AddSingleton<IGlobalHotkey, GlobalHotkeyService>();
        services.AddSingleton<IClipboardMonitor, ClipboardMonitor>();
        services.AddSingleton<ClipboardService>();
        services.AddSingleton<LauncherViewModel>();
        services.AddSingleton<LauncherWindow>();
        services.AddSingleton<NexaDock.Core.Updates.IUpdateSource, NexaDock.Infrastructure.Updates.GitHubUpdateSource>();
        services.AddSingleton<UpdateService>();
        services.AddSingleton<ITrayMenuReader, TrayMenuReader>();
        services.AddSingleton<TrayIconHost>();
        services.AddSingleton<NexaDock.UI.Widgets.NoteBookModel>();
        services.AddSingleton<NexaDock.Core.Usage.ITokenUsageSource, NexaDock.Infrastructure.Usage.ClaudeLogReader>();
        services.AddSingleton<NexaDock.Core.Usage.IClaudeLimitsSource, NexaDock.Infrastructure.Usage.ClaudeLimitsClient>();
        services.AddSingleton<NexaDock.Core.Usage.IAiService, NexaDock.Infrastructure.Usage.ClaudeService>(); // the order the card shows
        services.AddSingleton<NexaDock.Core.Usage.IAiService>(sp => new NexaDock.Infrastructure.Usage.ChatGptService(sp.GetService<ILogger<NexaDock.Infrastructure.Usage.ChatGptService>>()));
        services.AddSingleton<NexaDock.Core.Usage.IAiService>(sp => new NexaDock.Infrastructure.Usage.CopilotService(sp.GetService<ILogger<NexaDock.Infrastructure.Usage.CopilotService>>()));
        services.AddSingleton<NexaDock.Core.Usage.IAiService>(sp => new NexaDock.Infrastructure.Usage.CursorService(sp.GetService<ILogger<NexaDock.Infrastructure.Usage.CursorService>>()));
        services.AddSingleton<NexaDock.Core.Usage.IAiService>(sp => new NexaDock.Infrastructure.Usage.GrokService(sp.GetService<ILogger<NexaDock.Infrastructure.Usage.GrokService>>()));
        services.AddSingleton<ProfileCoordinator>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<ISettingsService>(sp => sp.GetRequiredService<SettingsService>());
        services.AddSingleton<IDockPositioner, DockPositionCalculator>();
        services.AddSingleton<IMonitorProvider, Win32MonitorProvider>();
        services.AddSingleton<IBackdropService, DwmBackdropService>();
        services.AddSingleton<GlassGuard>();
        services.AddSingleton<IDiagnostics, Diagnostics>();
        services.AddSingleton<ResourceWatch>();
        services.AddSingleton<IDockWindowHost, Win32DockWindowHost>();
        services.AddTransient<IScreenStripCapture, ScreenStripCapture>();
        services.AddSingleton<IDesktopCapture, DesktopCapture>();
        services.AddSingleton<IIconProvider, ShellIconProvider>();
        services.AddSingleton<IAppLauncher, ShellAppLauncher>();
        services.AddSingleton<IShortcutCatalog, ShortcutCatalog>();
        services.AddSingleton<IWindowTracker, Win32WindowTracker>();
        services.AddSingleton<IShellCommands, ShellCommands>();
        services.AddSingleton<ISystemMonitor, SystemMonitor>();
        services.AddSingleton<IGpuMonitor, GpuMonitor>();
        services.AddSingleton<IWeatherService, OpenMeteoWeatherService>();
        services.AddSingleton<ISpeedTest>(_ => new CloudflareSpeedTest());
        services.AddSingleton<SpeedTestCenter>();
        services.AddSingleton<IMediaService, WinRtMediaService>();
        services.AddSingleton<IThumbnailService, DwmThumbnailService>();
        services.AddSingleton<ITaskbarController, TaskbarController>();
        services.AddSingleton<IStartupRegistration, RegistryStartupRegistration>();
        services.AddSingleton<TaskbarCoordinator>();
        services.AddSingleton<AppShell>();
        services.AddSingleton<IAppShell>(sp => sp.GetRequiredService<AppShell>());
        services.AddSingleton<TrayIconService>();
        services.AddSingleton<WidgetFactory>();
        services.AddSingleton(BarTarget.Main);
        services.AddSingleton<BarManager>();
        services.AddSingleton<DockViewModel>();
        services.AddSingleton<DockWindow>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<SettingsWindow>();
        services.AddTransient<WelcomeWindow>();
        services.AddTransient<WidgetPickerViewModel>();
        services.AddTransient<WidgetPickerWindow>();

        _host = builder.Build();
        _logger = _host.Services.GetRequiredService<ILogger<App>>();
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            _logger?.LogCritical(args.ExceptionObject as Exception, "Unhandled exception.");
            if (args.ExceptionObject is Exception fatal)
            {
                CrashStore.Write(fatal, "fatal");
            }

            RestoreTaskbar(); // never leave the user without a taskbar
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            _logger?.LogError(args.Exception, "Unobserved task exception.");
            args.SetObserved();
        };

        if (CrashStore.MarkRunning())
        {
            _logger.LogWarning("The previous run did not exit cleanly (crash, forced close or power loss).");
        }

        _host.Start();
        _logger.LogInformation("{Product} starting on Windows build {Build}.", ProductInfo.DisplayTitle, Environment.OSVersion.Version.Build);

        InitializeSettings(_host.Services);
        var settingsService = _host.Services.GetRequiredService<SettingsService>();
        Loc.Apply(settingsService.Current.Language);
        settingsService.Changed += (_, args) =>
        {
            if (args.Previous.Language != args.Current.Language && Loc.Apply(args.Current.Language))
            {
                ApplyTrayTexts();
                Dispatcher.BeginInvoke(() => LocalizeDefaultProfile(settingsService));
            }
        };

        var wallpaper = _host.Services.GetRequiredService<WallpaperAccent>();
        wallpaper.SetEnabled(settingsService.Current.AccentFromWallpaper);
        settingsService.Changed += (_, a) => wallpaper.SetEnabled(a.Current.AccentFromWallpaper);

        _host.Services.GetRequiredService<TaskbarCoordinator>().Start();
        _host.Services.GetRequiredService<PulseCenter>().Start();

        var shell = _host.Services.GetRequiredService<AppShell>();

        // Listen for --exit, --settings and "show" first: even if something below fails, the
        // installer can still close this instance cleanly (and restore the taskbar).
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ProductInfo.ShowDockEventName);
        _showSignalRegistration = ThreadPool.RegisterWaitForSingleObject(
            _showSignal,
            (_, _) => Dispatcher.BeginInvoke(shell.ShowDock),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        _settingsSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ProductInfo.ShowSettingsEventName);
        _settingsSignalRegistration = ThreadPool.RegisterWaitForSingleObject(
            _settingsSignal,
            (_, _) => Dispatcher.BeginInvoke(() => shell.ShowSettings()),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        // `NexaDock.exe --exit` (used by the installer) closes this instance cleanly.
        _exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ProductInfo.ExitEventName);
        _exitSignalRegistration = ThreadPool.RegisterWaitForSingleObject(
            _exitSignal,
            (_, _) => Dispatcher.BeginInvoke(() => shell.Exit(ExitSource.OtherProcess)),
            null,
            Timeout.Infinite,
            executeOnlyOnce: true);

        shell.ShowDock();
        _host.Services.GetRequiredService<BarManager>().Start();
        _host.Services.GetRequiredService<UpdateService>().Start();
        StartLauncherShortcut(settingsService, shell);
        _host.Services.GetRequiredService<TrayIconService>().Show();
        ApplyTrayTexts();
        _host.Services.GetRequiredService<ProfileCoordinator>().Start();
        _host.Services.GetRequiredService<ResourceWatch>().Start();
        Task.Run(Uninstaller.Register); // the entry in Settings › Apps, kept current after updates
        ReportNewCrash(shell);

        if (e.Args.Contains("--settings", StringComparer.OrdinalIgnoreCase))
        {
            shell.ShowSettings();
        }
        else if (_firstRun)
        {
            Dispatcher.BeginInvoke(shell.ShowWelcome, DispatcherPriority.ApplicationIdle);
        }
    }

    /// <summary>True on the very first start: the welcome is shown once the bar is up.</summary>
    private bool _firstRun;

    private void InitializeSettings(IServiceProvider services)
    {
        var settings = services.GetRequiredService<SettingsService>();
        settings.Load();
        _firstRun = !settings.Current.WidgetsInitialized;
        Loc.Apply(settings.Current.Language);
        LocalizeDefaultProfile(settings);
        settings.SaveFailed += (_, ex) => _logger?.LogError(ex, "Saving settings failed.");
        _logger?.LogInformation("Settings load status: {Status}.", settings.LoadStatus);

        if (!settings.Current.ShortcutsInitialized)
        {
            var defaults = services.GetRequiredService<IShortcutCatalog>().GetDefaultShortcuts();
            settings.Update(s => s with
            {
                Shortcuts = defaults,
                ShortcutsInitialized = true,
                ReducedMotion = s.ReducedMotion || !SystemParameters.ClientAreaAnimation,
            });
            settings.Flush();
            _logger?.LogInformation("Seeded {Count} default shortcuts.", defaults.Count);
        }

        if (!settings.Current.WidgetsInitialized)
        {
            var uses24 = !System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('t');
            settings.Update(s => s with
            {
                Widgets = WidgetCatalog.DefaultLayout(),
                WidgetsInitialized = true,
                Use24HourClock = uses24,
            });
            settings.Flush();
            _logger?.LogInformation("Seeded the default widget layout.");
        }

        // One-time move to the centred layout (Phase 4): every profile gets the logical order.
        var store = services.GetRequiredService<IKeyValueStore>();
        if (store.Get(CenteredLayoutKey) is null)
        {
            settings.Update(s => s with
            {
                Widgets = WidgetArranger.Arrange(s.Widgets),
                Profiles = s.Profiles.Select(p => p with { Widgets = WidgetArranger.Arrange(p.Widgets) }).ToList(),
            });
            settings.Flush();
            store.Set(CenteredLayoutKey, "1");
            _logger?.LogInformation("Arranged widgets around the centred apps.");
        }

        // One-time: put the new notification icons widget on bars that have the apps (Phase 4).
        if (store.Get(TrayAddedKey) is null)
        {
            static IReadOnlyList<Core.Models.WidgetPlacement> WithTray(IReadOnlyList<Core.Models.WidgetPlacement> widgets)
            {
                if (widgets.Any(w => w.TypeId == WidgetTypes.Tray) || !widgets.Any(w => w.TypeId == WidgetTypes.Apps))
                {
                    return widgets;
                }

                var list = widgets.ToList();
                list.Insert(WidgetArranger.InsertIndex(list, WidgetTypes.Tray), Core.Models.WidgetPlacement.Create(WidgetTypes.Tray));
                return list;
            }

            settings.Update(s => s with
            {
                Widgets = WithTray(s.Widgets),
                Profiles = s.Profiles.Select(p => p with { Widgets = WithTray(p.Widgets) }).ToList(),
            });
            settings.Flush();
            store.Set(TrayAddedKey, "1");
            _logger?.LogInformation("Added the notification icons widget.");
        }

        if (store.Get(ClipboardAddedKey) is null)
        {
            static IReadOnlyList<Core.Models.WidgetPlacement> WithClipboard(IReadOnlyList<Core.Models.WidgetPlacement> widgets)
            {
                if (widgets.Any(w => w.TypeId == WidgetTypes.Clipboard) || !widgets.Any(w => w.TypeId == WidgetTypes.Apps))
                {
                    return widgets;
                }

                var list = widgets.ToList();
                list.Insert(WidgetArranger.InsertIndex(list, WidgetTypes.Clipboard), Core.Models.WidgetPlacement.Create(WidgetTypes.Clipboard));
                return list;
            }

            settings.Update(s => s with
            {
                Widgets = WithClipboard(s.Widgets),
                Profiles = s.Profiles.Select(p => p with { Widgets = WithClipboard(p.Widgets) }).ToList(),
            });
            settings.Flush();
            store.Set(ClipboardAddedKey, "1");
        }

        // One-time: put the shut-down button at the left end of the main bar.
        if (store.Get(PowerAddedKey) is null)
        {
            static IReadOnlyList<Core.Models.WidgetPlacement> WithPower(IReadOnlyList<Core.Models.WidgetPlacement> widgets)
            {
                if (widgets.Any(w => w.TypeId == WidgetTypes.Power))
                {
                    return widgets;
                }

                var list = widgets.ToList();
                list.Insert(WidgetArranger.InsertIndex(list, WidgetTypes.Power), Core.Models.WidgetPlacement.Create(WidgetTypes.Power));
                return list;
            }

            settings.Update(s => s with
            {
                Widgets = WithPower(s.Widgets),
                Profiles = s.Profiles.Select(p => p with { Widgets = WithPower(p.Widgets) }).ToList(),
            });
            settings.Flush();
            store.Set(PowerAddedKey, "1");
        }

        // The Run key is the source of truth (the user may disable startup in Task Manager).
        var startup = services.GetRequiredService<IStartupRegistration>().IsEnabled;
        if (startup != settings.Current.LaunchAtStartup)
        {
            settings.Update(s => s with { LaunchAtStartup = startup });
        }

        if (settings.LoadStatus == SettingsLoadStatus.Recovered)
        {
            services.GetRequiredService<AppShell>().NotifyError(
                Loc.F("notify.reset.title", ProductInfo.Name),
                Loc.T("notify.reset.body"));
        }
    }

    /// <summary>The built-in default profile carries a placeholder name; show it in the UI language.</summary>
    private static void LocalizeDefaultProfile(ISettingsService settings)
    {
        var builtInNames = new[] { "Everyday", "Svakodnevno" };
        var wanted = Loc.T("profiles.default");
        settings.Update(s => s with
        {
            Profiles = s.Profiles
                .Select(p => p.Id == SettingsNormalizer.DefaultProfileId && builtInNames.Contains(p.Name) ? p with { Name = wanted } : p)
                .ToList(),
        });
    }

    private void ApplyTrayTexts() =>
        _host?.Services.GetRequiredService<TrayIconService>().SetTexts(
            Loc.T("tray.show"), Loc.T("menu.settings"), Loc.T("menu.widgets"), Loc.T("menu.exit"),
            $"{ProductInfo.Name} — {Loc.T("tray.tagline")}");

    private void RestoreTaskbar()
    {
        try
        {
            _host?.Services.GetRequiredService<TaskbarCoordinator>().RestoreIfNeeded();
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Restoring the Windows taskbar failed.");
        }
    }

    private int _uiErrors;

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.LogError(e.Exception, "Unhandled UI exception.");
        if (++_uiErrors <= 3)
        {
            CrashStore.Write(e.Exception, "UI error (NexaDock kept running)");
        }

        e.Handled = true; // keep the dock alive; the error is logged
    }

    /// <summary>Says once that NexaDock crashed since the last start, and where the report is.</summary>
    private void ReportNewCrash(AppShell shell)
    {
        const string SeenKey = "diagnostics.lastCrashSeen";
        var store = _host!.Services.GetRequiredService<IKeyValueStore>();
        if (CrashStore.Latest() is not { } latest || store.Get(SeenKey) == latest.Name)
        {
            return;
        }

        var firstRun = store.Get(SeenKey) is null && DateTime.Now - latest.LastWriteTime > TimeSpan.FromDays(1);
        store.Set(SeenKey, latest.Name);
        if (!firstRun)
        {
            shell.Notify(Loc.T("crash.title"), Loc.T("crash.body"));
        }
    }

    /// <summary>The global shortcut opens the launcher; it follows the setting live.</summary>
    private void StartLauncherShortcut(ISettingsService settings, AppShell shell)
    {
        var hotkey = _host!.Services.GetRequiredService<IGlobalHotkey>();
        hotkey.Pressed += (_, _) => shell.ToggleLauncher();
        hotkey.Register(settings.Current.LauncherHotkey);

        // Clipboard history and its shortcut follow their settings too.
        var clipboard = _host.Services.GetRequiredService<ClipboardService>();
        hotkey.ClipboardPressed += (_, _) => shell.ToggleClipboard();
        clipboard.SetEnabled(settings.Current.ClipboardHistory);
        hotkey.RegisterClipboard(settings.Current.ClipboardHotkey);

        // The tracker also hides the bar in games and switches profiles, so it runs whether or not
        // the Apps widget is on a bar.
        var tracker = _host.Services.GetRequiredService<IWindowTracker>();
        tracker.Changed += (_, _) => hotkey.SetPaused(tracker.IsFullscreenAppFocused);
        tracker.ForegroundMoved += (_, _) => hotkey.SetPaused(tracker.IsFullscreenAppFocused);
        tracker.Start();
        hotkey.SetPaused(tracker.IsFullscreenAppFocused);
        settings.Changed += (_, args) =>
        {
            if (args.Previous.LauncherHotkey != args.Current.LauncherHotkey)
            {
                hotkey.Register(args.Current.LauncherHotkey);
            }

            if (args.Previous.ClipboardHistory != args.Current.ClipboardHistory)
            {
                clipboard.SetEnabled(args.Current.ClipboardHistory);
            }

            if (args.Previous.ClipboardHotkey != args.Current.ClipboardHotkey)
            {
                hotkey.RegisterClipboard(args.Current.ClipboardHotkey);
            }
        };
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _host?.Services.GetRequiredService<AppShell>().OnWindowsEnding(e.ReasonSessionEnding);
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _showSignalRegistration?.Unregister(null);
            _showSignal?.Dispose();
            _settingsSignalRegistration?.Unregister(null);
            _settingsSignal?.Dispose();
            _exitSignalRegistration?.Unregister(null);
            _exitSignal?.Dispose();

            if (_host is not null)
            {
                _host.Services.GetRequiredService<TrayIconService>().Dispose();
                _host.Services.GetRequiredService<BarManager>().Dispose(); // extra bars first
                RestoreTaskbar();
                _host.Services.GetRequiredService<DockWindow>().Close(); // removes the app bar reservation
                _host.Services.GetRequiredService<SettingsService>().Flush();
                _host.StopAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
                _host.Dispose(); // disposes singletons: settings (final flush), window host, view model
                _logger?.LogInformation("{Product} exited cleanly.", ProductInfo.Name);
            }
        }
        finally
        {
            CrashStore.MarkClean();
            _singleInstance?.ReleaseMutex();
            _singleInstance?.Dispose();
            base.OnExit(e);
        }
    }
}
