using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Models;
using NexaDock.Core.Widgets;

using NexaDock.UI.Localization;

using NexaDock.UI.Services;

namespace NexaDock.UI.Widgets;

/// <summary>
/// CPU, graphics card and memory rings. The user picks what the tile shows (Settings › Widgets);
/// the card always shows everything, with the busiest apps. The graphics card is only read while
/// something shows it.
/// </summary>
public sealed partial class SystemWidget : WidgetViewModel
{
    private readonly ISystemMonitor _monitor;
    private readonly IGpuMonitor _gpuMonitor;
    private readonly IShellCommands _shell;
    private readonly IAppShell _app;
    private readonly DispatcherTimer _timer;
    private bool _gpuBusy;

    public SystemWidget(WidgetPlacement placement, ISystemMonitor monitor, IGpuMonitor gpuMonitor, IShellCommands shell, IAppShell app)
        : base(placement)
    {
        _monitor = monitor;
        _gpuMonitor = gpuMonitor;
        _app = app;
        _shell = shell;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => { if (!QuietMode.IsActive) Update(); };
    }

    public override bool HasCard => true;

    [ObservableProperty] private double _cpu;
    [ObservableProperty] private double _memory;
    [ObservableProperty] private string _cpuText = "–";
    [ObservableProperty] private string _memoryText = "–";
    [ObservableProperty] private string _memoryDetail = string.Empty;
    [ObservableProperty] private string _uptime = string.Empty;
    [ObservableProperty] private double _gpu;
    [ObservableProperty] private string _gpuText = "–";
    [ObservableProperty] private string _gpuTemperature = "–";
    [ObservableProperty] private string _gpuDetail = Loc.T("system.gpu");

    /// <summary>False when the PC has no graphics card that can be read: the card leaves its ring out.</summary>
    [ObservableProperty] private bool _hasGpu = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNothing))]
    private bool _showCpu = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNothing))]
    private bool _showMemory = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNothing))]
    private bool _showGpu;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNothing))]
    private bool _showGpuTemperature;

    /// <summary>Everything is switched off: the tile keeps an icon, so the card can still be opened.</summary>
    public bool ShowsNothing => !ShowCpu && !ShowMemory && !ShowGpu && !ShowGpuTemperature;

    public string EmptyGlyph { get; } = WidgetCatalog.Glyph(0xE9D9);

    public string GearGlyph { get; } = WidgetCatalog.Glyph(0xE713);

    public ObservableCollection<ProcessUsage> TopCpu { get; } = [];

    public ObservableCollection<ProcessUsage> TopMemory { get; } = [];

    public ObservableCollection<ProcessUsage> TopGpu { get; } = [];

    /// <summary>What the graphics card list says while it is empty: still measuring, or nothing uses the card.</summary>
    [ObservableProperty] private string _gpuListStatus = string.Empty;

    public override void Start()
    {
        _monitor.Sample(); // prime the CPU delta
        _timer.Start();
        _ = UpdateGpuAsync();
    }

    public override void ApplySettings(DockSettings settings)
    {
        ShowCpu = settings.SystemShowCpu;
        ShowMemory = settings.SystemShowMemory;
        ShowGpu = settings.SystemShowGpu;
        ShowGpuTemperature = settings.SystemShowGpuTemperature;
    }

    /// <summary>A few milliseconds in the graphics driver, so never on the UI thread.</summary>
    private async Task UpdateGpuAsync()
    {
        if (_gpuBusy || !(IsCardOpen || ShowGpu || ShowGpuTemperature))
        {
            return;
        }

        _gpuBusy = true;
        try
        {
            var s = await Task.Run(_gpuMonitor.Sample);
            HasGpu = s.IsAvailable;
            Gpu = s.LoadPercent ?? 0;
            GpuText = s.LoadPercent is { } load ? $"{load:0}%" : "–";
            GpuTemperature = s.Temperature is { } t ? $"{t:0}°" : "–";
            GpuDetail = s.Temperature is { } c ? $"{Loc.T("system.gpu")} · {c:0} °C" : Loc.T("system.gpu");
        }
        finally
        {
            _gpuBusy = false;
        }
    }

    private bool _gpuAppsBusy;
    private bool _gpuAppsMeasured; // the first reading after opening is only the starting point

    /// <summary>The apps that use the graphics card, read only while the card is open.</summary>
    private async Task UpdateGpuAppsAsync()
    {
        if (_gpuAppsBusy)
        {
            return;
        }

        _gpuAppsBusy = true;
        try
        {
            var top = await Task.Run(() => _gpuMonitor.TopProcesses(5));
            if (!IsCardOpen)
            {
                await Task.Run(_gpuMonitor.StopProcesses); // closed while reading
                return;
            }

            Replace(TopGpu, top);
            GpuListStatus = Loc.T(_gpuAppsMeasured ? "system.gpuIdle" : "system.collecting");
            _gpuAppsMeasured = true;
        }
        finally
        {
            _gpuAppsBusy = false;
        }
    }

    private void Update()
    {
        var s = _monitor.Sample();
        Cpu = s.CpuPercent;
        Memory = s.MemoryPercent;
        CpuText = $"{s.CpuPercent:0}%";
        MemoryText = $"{s.MemoryPercent:0}%";
        MemoryDetail = Loc.F("system.memoryOf", s.MemoryUsedBytes / 1073741824.0, s.MemoryTotalBytes / 1073741824.0);
        Uptime = s.Uptime.TotalDays >= 1 ? Loc.F("system.uptimeDays", (int)s.Uptime.TotalDays, s.Uptime.Hours) : Loc.F("system.uptimeHours", s.Uptime.Hours, s.Uptime.Minutes);

        _ = UpdateGpuAsync();
        if (IsCardOpen)
        {
            Replace(TopCpu, _monitor.TopByCpu(5));
            Replace(TopMemory, _monitor.TopByMemory(5));
            _ = UpdateGpuAppsAsync();
        }
    }

    public override void OnCardOpened()
    {
        _monitor.TopByCpu(5); // establish a baseline so the first refresh shows real numbers
        Replace(TopMemory, _monitor.TopByMemory(5));
        TopGpu.Clear();
        GpuListStatus = Loc.T("system.collecting");
        _gpuAppsMeasured = false;
        _ = UpdateGpuAsync();
        _ = UpdateGpuAppsAsync();
    }

    public override void OnCardClosed()
    {
        if (!_gpuAppsBusy)
        {
            _ = Task.Run(_gpuMonitor.StopProcesses);
        }
    }

    private static void Replace(ObservableCollection<ProcessUsage> target, IReadOnlyList<ProcessUsage> items)
    {
        target.Clear();
        foreach (var i in items)
        {
            target.Add(i);
        }
    }

    [RelayCommand]
    private void OpenTaskManager() => _shell.OpenTaskManager();

    [RelayCommand]
    private void Choose()
    {
        RequestCloseCard();
        _app.ShowSettings("widgets");
    }

    public override void Dispose()
    {
        _timer.Stop();
        base.Dispose();
    }
}

public sealed class ShowDesktopWidget(WidgetPlacement placement, IShellCommands shell) : WidgetViewModel(placement)
{
    public string Glyph { get; } = WidgetCatalog.Glyph(0xE7F4);

    public override void OnClick() => shell.ToggleDesktop();
}

/// <summary>A faint power glyph without a plate; shuts the computer down, by default after asking in a card.</summary>
public sealed partial class PowerWidget(WidgetPlacement placement, IShellCommands shell) : WidgetViewModel(placement)
{
    public string Glyph { get; } = WidgetCatalog.Glyph(0xE7E8);

    public override bool HasPlate => false;

    private bool _asks = true;

    public override bool HasCard => _asks;

    public override void ApplySettings(DockSettings settings) => _asks = settings.ConfirmShutDown;

    public override void OnClick() => shell.ShutDown();

    [RelayCommand]
    private void Confirm()
    {
        RequestCloseCard();
        shell.ShutDown();
    }

    [RelayCommand]
    private void Cancel() => RequestCloseCard();
}

public sealed class SpacerWidget(WidgetPlacement placement) : WidgetViewModel(placement)
{
    public override bool IsFlexible => true;

    public override bool HasPlate => false;
}
