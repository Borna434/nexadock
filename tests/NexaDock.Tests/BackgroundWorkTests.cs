using System.Reflection;
using System.Windows.Threading;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Models;
using NexaDock.Core.Settings;
using NexaDock.Core.Widgets;
using NexaDock.UI.Services;
using NexaDock.UI.Widgets;

namespace NexaDock.Tests;

/// <summary>Games run on the same PC: nothing keeps ticking without a reason, slow reads leave the UI thread.</summary>
[Collection("QuietMode")] // that state is shared by the whole app
public class BackgroundWorkTests
{
    private sealed class MemorySettings : ISettingsStore
    {
        public SettingsLoadResult Load() => new(DockSettings.Default, SettingsLoadStatus.NotFound);

        public void Save(DockSettings settings)
        {
        }
    }

    private sealed class FakeSystem : ISystemMonitor
    {
        public SystemSnapshot Sample() => new(1, 1, 1, 1, TimeSpan.Zero);

        public IReadOnlyList<ProcessUsage> TopByMemory(int count) => [];

        public IReadOnlyList<ProcessUsage> TopByCpu(int count) => [];

        public PowerStatus GetPower() => new(false, 100, false);

        public bool IsNetworkAvailable() => true;
    }

    private sealed class FakeStorage : IStorageNetworkMonitor
    {
        public TaskCompletionSource<int> ReadOnThread { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public NetworkTotals GetNetworkTotals() => new(0, 0, string.Empty);

        public IReadOnlyList<DriveUsage> GetDrives()
        {
            ReadOnThread.TrySetResult(Environment.CurrentManagedThreadId);
            return [];
        }

        public RecycleBinState GetRecycleBin() => new(0, 0);

        public void OpenRecycleBin()
        {
        }

        public void EmptyRecycleBin()
        {
        }

        public void OpenThisPc()
        {
        }
    }

    private sealed class SlowRadios : IRadioService
    {
        public TaskCompletionSource<IReadOnlyList<RadioInfo>> Answer { get; } = new();

        public Task<IReadOnlyList<RadioInfo>> GetRadiosAsync() => Answer.Task;

        public Task<bool> SetAsync(RadioKind kind, bool on) => Task.FromResult(true);
    }

    private static SettingsService Settings(bool pulse = true)
    {
        var settings = new SettingsService(new MemorySettings());
        settings.Update(s => s with { PulseEnabled = pulse });
        return settings;
    }

    private static bool Ticks(WidgetViewModel widget) =>
        ((DispatcherTimer)widget.GetType().GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(widget)!).IsEnabled;

    [Fact]
    public void The_countdown_ticks_only_while_it_runs()
    {
        using var settings = Settings();
        using var timer = new TimerWidget(WidgetPlacement.Create(WidgetTypes.Timer), new PulseCenter(settings, new FakeSystem(), new FakeStorage()), null!);
        timer.Start();
        Assert.False(Ticks(timer));

        timer.StartPresetCommand.Execute(5);
        Assert.True(Ticks(timer));

        timer.ToggleCommand.Execute(null); // pause
        Assert.False(Ticks(timer));
    }

    [Fact]
    public void The_focus_timer_ticks_only_while_it_runs()
    {
        using var settings = Settings();
        using var focus = new FocusWidget(WidgetPlacement.Create(WidgetTypes.Focus), new PulseCenter(settings, new FakeSystem(), new FakeStorage()), null!, settings);
        focus.ApplySettings(settings.Current);
        focus.Start();
        Assert.False(Ticks(focus));

        focus.ToggleCommand.Execute(null);
        Assert.True(Ticks(focus));

        focus.ResetCommand.Execute(null);
        Assert.False(Ticks(focus));
    }

    [Fact]
    public void A_widget_removed_while_it_loads_does_not_start_ticking_afterwards()
    {
        var radios = new SlowRadios();
        var toggles = new QuickTogglesWidget(WidgetPlacement.Create(WidgetTypes.QuickToggles), radios, null!);
        toggles.Start();
        toggles.Dispose();

        radios.Answer.SetResult([]); // the rest of Start runs right here

        Assert.False(Ticks(toggles));
    }

    [Fact]
    public void The_clock_wakes_about_once_a_second()
    {
        var ticks = 0;
        var wakes = 0;
        var thread = new Thread(() =>
        {
            var frame = new DispatcherFrame();
            void OnTick(object? sender, EventArgs e) => ticks++;
            ClockTicker.Subscribe(OnTick);
            Dispatcher.CurrentDispatcher.Hooks.OperationCompleted += (_, e) => wakes += e.Operation.Priority == DispatcherPriority.Background ? 1 : 0;
            var stop = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromSeconds(3.5) };
            stop.Tick += (_, _) => frame.Continue = false;
            stop.Start();
            Dispatcher.PushFrame(frame);
            stop.Stop();
            ClockTicker.Unsubscribe(OnTick);
        });
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)));

        Assert.InRange(ticks, 2, 4);
        Assert.InRange(wakes, 2, 6); // it used to be 14: four times a second
    }

    [Fact]
    public void Widgets_stay_live_while_a_bar_is_visible_on_another_display()
    {
        object main = new(), second = new();
        var changes = 0;
        void OnChanged(object? sender, EventArgs e) => changes++;
        QuietMode.Changed += OnChanged;
        try
        {
            QuietMode.Report(second, hidden: false);
            QuietMode.Report(main, hidden: true);
            Assert.False(QuietMode.IsActive); // the second bar's clock used to stop here

            QuietMode.Forget(second); // that display is unplugged
            Assert.True(QuietMode.IsActive);

            QuietMode.Report(main, hidden: false);
            Assert.False(QuietMode.IsActive);
            Assert.Equal(2, changes);
        }
        finally
        {
            QuietMode.Forget(main);
            QuietMode.Forget(second);
            QuietMode.Changed -= OnChanged;
        }

        Assert.False(QuietMode.IsActive); // no bars at all is not a game
    }

    [Fact]
    public void The_clock_is_right_as_soon_as_the_game_ends()
    {
        object bar = new();
        var ticks = 0;
        void OnTick(object? sender, EventArgs e) => ticks++;
        QuietMode.Report(bar, hidden: true);
        ClockTicker.Subscribe(OnTick);
        try
        {
            QuietMode.Report(bar, hidden: false); // no dispatcher runs here: only the event can tick
            Assert.Equal(1, ticks);
        }
        finally
        {
            ClockTicker.Unsubscribe(OnTick);
            QuietMode.Forget(bar);
        }
    }

    [Fact]
    public async Task A_game_stops_a_running_speed_test()
    {
        var center = SpeedTestTests.Center(new SpeedTestTests.FakeTest { Run = async ct => { await Task.Delay(Timeout.Infinite, ct); return null!; } });
        var bar = new object();
        var running = center.StartCommand.ExecuteAsync(null);
        Assert.True(center.IsRunning);
        QuietMode.Report(bar, hidden: true);
        try
        {
            await running.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(center.IsRunning);
        }
        finally
        {
            QuietMode.Forget(bar);
        }
    }

    private sealed class WeatherAtStartup : IWeatherService
    {
        public bool Online { get; set; }

        public Task<WeatherReport> GetAsync(string city, CancellationToken cancellationToken) => Online
            ? Task.FromResult(new WeatherReport(city, 5, 3, 0, 10, 60, true, [], DateTimeOffset.Now))
            : Task.FromException<WeatherReport>(new WeatherException("Weather is unavailable right now."));
    }

    [Fact]
    public void Weather_retries_soon_when_the_network_was_not_ready()
    {
        var service = new WeatherAtStartup();
        using var weather = new WeatherWidget(WidgetPlacement.Create(WidgetTypes.Weather), service, null!);
        var timer = (DispatcherTimer)typeof(WeatherWidget).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(weather)!;

        weather.ApplySettings(DockSettings.Default with { WeatherCity = "Test" });
        Assert.False(weather.HasData);
        Assert.Equal(TimeSpan.FromMinutes(1), timer.Interval);

        service.Online = true;
        weather.RefreshCommand.Execute(null);
        Assert.True(weather.HasData);
        Assert.Equal(TimeSpan.FromMinutes(15), timer.Interval);
    }

    [Fact]
    public async Task Drives_are_read_off_the_calling_thread()
    {
        using var settings = Settings();
        var storage = new FakeStorage();
        var caller = 0;
        var thread = new Thread(() =>
        {
            caller = Environment.CurrentManagedThreadId;
            new PulseCenter(settings, new FakeSystem(), storage).Start();
        });
        thread.Start();
        thread.Join();

        Assert.NotEqual(caller, await storage.ReadOnThread.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Nothing_is_checked_while_alerts_are_off()
    {
        using var settings = Settings(pulse: false);
        var storage = new FakeStorage();
        new PulseCenter(settings, new FakeSystem(), storage).Start();

        await Task.Delay(200);

        Assert.False(storage.ReadOnThread.Task.IsCompleted);
    }
}
