using System.Reflection;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Models;
using NexaDock.Core.Settings;
using NexaDock.Core.Widgets;
using NexaDock.UI.Widgets;

namespace NexaDock.Tests;

public class SystemWidgetTests
{
    private sealed class FakeGpu(GpuSnapshot answer) : IGpuMonitor
    {
        public int Samples;
        public TaskCompletionSource Sampled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public GpuSnapshot Sample()
        {
            Interlocked.Increment(ref Samples);
            Sampled.TrySetResult();
            return answer;
        }

        public int Stops;
        public Queue<IReadOnlyList<ProcessUsage>> Apps { get; } = new();

        public IReadOnlyList<ProcessUsage> TopProcesses(int count) => Apps.TryDequeue(out var apps) ? apps : [];

        public void StopProcesses() => Interlocked.Increment(ref Stops);
    }

    public class Ignore : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method!.ReturnType == typeof(SystemSnapshot) ? new SystemSnapshot(10, 20, 1, 2, TimeSpan.Zero)
            : method.ReturnType == typeof(IReadOnlyList<ProcessUsage>) ? Array.Empty<ProcessUsage>() : null;
    }

    private static SystemWidget Create(IGpuMonitor gpu) => new(WidgetPlacement.Create(WidgetTypes.System),
        DispatchProxy.Create<ISystemMonitor, Ignore>(), gpu, DispatchProxy.Create<IShellCommands, Ignore>(), DispatchProxy.Create<IAppShell, Ignore>());

    [Fact]
    public void The_bar_shows_what_the_user_chose()
    {
        var w = Create(new FakeGpu(GpuSnapshot.None));
        w.ApplySettings(new DockSettings());
        Assert.Equal((true, true, false, false), (w.ShowCpu, w.ShowMemory, w.ShowGpu, w.ShowGpuTemperature));

        w.ApplySettings(new DockSettings { SystemShowCpu = false, SystemShowMemory = false, SystemShowGpuTemperature = true });
        Assert.Equal((false, false, false, true), (w.ShowCpu, w.ShowMemory, w.ShowGpu, w.ShowGpuTemperature));
        Assert.False(w.ShowsNothing);

        w.ApplySettings(new DockSettings { SystemShowCpu = false, SystemShowMemory = false });
        Assert.True(w.ShowsNothing); // an icon stays, so the card can be opened
        Assert.True(w.HasCard);
    }

    [Fact]
    public async Task The_graphics_card_is_read_only_while_something_shows_it()
    {
        var gpu = new FakeGpu(new GpuSnapshot(true, 88.4, 57.6));
        using var w = Create(gpu);
        w.ApplySettings(new DockSettings());
        w.Start();
        await Task.Delay(100);
        Assert.Equal(0, gpu.Samples);

        w.IsCardOpen = true; // the card shows everything, whatever the bar shows
        w.OnCardOpened();
        await gpu.Sampled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        for (var i = 0; i < 100 && w.GpuText == "–"; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal("88%", w.GpuText);
        Assert.Equal("58°", w.GpuTemperature);
        Assert.Contains("58 °C", w.GpuDetail);
        Assert.True(w.HasGpu);
    }

    [Fact]
    public async Task Apps_on_the_graphics_card_are_read_only_while_the_card_is_open()
    {
        var gpu = new FakeGpu(new GpuSnapshot(true, 50, 50));
        gpu.Apps.Enqueue([]);
        gpu.Apps.Enqueue([new ProcessUsage("Game", 48.2, "48.2%")]);
        using var w = Create(gpu);
        w.IsCardOpen = true;
        w.OnCardOpened();
        await Until(() => gpu.Apps.Count == 1);
        Assert.Empty(w.TopGpu);
        await Until(() =>
        {
            if (gpu.Apps.Count == 1)
            {
                w.OnCardOpened(); // opened again: the next reading has numbers
            }

            return w.TopGpu.Count == 1;
        });
        Assert.Equal("Game", w.TopGpu[0].Name);

        w.IsCardOpen = false;
        w.OnCardClosed();
        await Until(() => gpu.Stops > 0);
        Assert.True(gpu.Stops > 0);
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 300 && !done(); i++)
        {
            await Task.Delay(10);
        }
    }

    [Fact]
    public void Graphics_card_use_adds_up_per_app_like_in_Task_Manager()
    {
        const string card = "0x00000000_0x0000D1B3";
        static string C(int pid, string luid, int engine, string type) => $"pid_{pid}_luid_{luid}_phys_0_eng_{engine}_engtype_{type}";
        var top = NexaDock.Core.Devices.GpuEngines.Top(
        [
            (C(10, card, 0, "3D"), 60),
            (C(10, card, 3, "VideoDecode"), 20), // another engine at the same time: not added
            (C(20, card, 0, "3D"), 5),
            (C(21, card, 0, "3D"), 7), // same app, second process, same engine: added
            (C(30, "0x00000000_0x0000AAAA", 0, "3D"), 99), // another card
            (C(40, card, 0, "3D"), 90), // ended meanwhile
            (C(50, card, 0, "3D"), 0.01), // noise
            ("something else", 80),
            (C(60, card, 0, "3D"), double.NaN),
        ], card, pid => pid switch { 10 => "Game", 20 => "Chrome", 21 => "chrome", 40 => null, _ => "Other" }, 5);

        Assert.Equal([("Game", 60d), ("Chrome", 12d)], top);
        Assert.Equal(card, NexaDock.Core.Devices.GpuEngines.Card(0, 0xD1B3));
    }

    [Fact]
    public void Choices_are_saved_and_older_settings_keep_the_old_look()
    {
        var old = SettingsSerializer.Deserialize("{\"SchemaVersion\":3}")!;
        Assert.Equal((true, true, false, false), (old.SystemShowCpu, old.SystemShowMemory, old.SystemShowGpu, old.SystemShowGpuTemperature));

        var changed = new DockSettings { SystemShowCpu = false, SystemShowMemory = false, SystemShowGpu = true, SystemShowGpuTemperature = true };
        var read = SettingsSerializer.Deserialize(SettingsSerializer.Serialize(changed))!;
        Assert.Equal((false, false, true, true), (read.SystemShowCpu, read.SystemShowMemory, read.SystemShowGpu, read.SystemShowGpuTemperature));
        foreach (var one in new[] { new DockSettings { SystemShowCpu = false }, new() { SystemShowMemory = false }, new() { SystemShowGpu = true }, new() { SystemShowGpuTemperature = true } })
        {
            Assert.NotEqual(new DockSettings(), one); // or the change would not be saved
        }
    }

    [Fact]
    public void Graphics_load_and_temperature_stay_believable()
    {
        Assert.Equal(50, GpuSnapshot.Load([0, 100], [10_000_000, 100], 2000), 3); // busiest engine, 1 s of 2 s
        Assert.Equal(100, GpuSnapshot.Load([0], [90_000_000], 2000));
        Assert.Equal(0, GpuSnapshot.Load([500], [0], 2000)); // counters restarted
        Assert.Equal(57.6, GpuSnapshot.Celsius(576));
        Assert.Null(GpuSnapshot.Celsius(0));
        Assert.Null(GpuSnapshot.Celsius(60_000));
    }
}
