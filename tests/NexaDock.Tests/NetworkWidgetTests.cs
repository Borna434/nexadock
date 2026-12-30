using System.Reflection;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Models;
using NexaDock.Core.Widgets;
using NexaDock.UI.Widgets;

namespace NexaDock.Tests;

public class NetworkWidgetTests
{
    public class Counters : DispatchProxy
    {
        public Queue<NetworkTotals> Next { get; } = new();

        protected override object? Invoke(MethodInfo? method, object?[]? args) => Next.Dequeue();
    }

    [Fact]
    public void Connecting_another_card_is_not_shown_as_a_download()
    {
        var monitor = DispatchProxy.Create<IStorageNetworkMonitor, Counters>();
        var next = ((Counters)(object)monitor).Next;
        next.Enqueue(new(1_000, 0, "Ethernet"));
        next.Enqueue(new(9_000_000_000, 0, "Ethernet, Wi-Fi"));
        next.Enqueue(new(9_000_000_000, 0, "Ethernet, Wi-Fi"));
        using var w = new NetworkWidget(WidgetPlacement.Create(WidgetTypes.Network), monitor, SpeedTestTests.Center(new SpeedTestTests.FakeTest()));
        var sample = typeof(NetworkWidget).GetMethod("Sample", BindingFlags.Instance | BindingFlags.NonPublic)!;
        for (var i = 0; i < 3; i++)
        {
            sample.Invoke(w, null);
        }

        Assert.Equal("0 B/s", w.DownText);
        Assert.Equal("Ethernet, Wi-Fi", w.Adapters);
    }
}
