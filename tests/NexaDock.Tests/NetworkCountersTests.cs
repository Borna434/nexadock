using NexaDock.Core.Devices;
using NexaDock.UI.Widgets;

namespace NexaDock.Tests;

public class NetworkCountersTests
{
    private static NetworkAdapter A(string name, long received, bool up = true, bool hardware = false, bool filter = false, bool loopback = false) =>
        new(name, up, hardware, filter, loopback, received, received / 10);

    [Fact]
    public void Filter_layers_and_vpns_do_not_count_the_same_traffic_again()
    {
        // As Windows lists one network cable, plus a VPN running over it.
        var t = NetworkCounters.Total(
        [
            A("Ethernet 2", 1000, hardware: true),
            A("Ethernet 2-WFP Native MAC Layer LightWeight Filter-0000", 1000, filter: true),
            A("Ethernet 2-QoS Packet Scheduler-0000", 1000, filter: true),
            A("Local Area Connection* 7", 5),
            A("My VPN", 900),
            A("Loopback", 700, loopback: true),
            A("Wi-Fi", 300, up: false, hardware: true),
        ]);
        Assert.Equal((1000, 100, "Ethernet 2"), (t.BytesReceived, t.BytesSent, t.AdapterNames));
    }

    [Fact]
    public void Two_cards_add_up_and_a_virtual_machine_still_shows_something()
    {
        Assert.Equal(1300, NetworkCounters.Total([A("Ethernet", 1000, hardware: true), A("Wi-Fi", 300, hardware: true)]).BytesReceived);
        Assert.Equal(1000, NetworkCounters.Total([A("Virtual", 1000), A("Virtual-QoS", 1000, filter: true)]).BytesReceived);
        Assert.Equal(0, NetworkCounters.Total([]).BytesReceived);
    }

    [Fact]
    public void Megabits_match_what_providers_and_speed_tests_write()
    {
        Assert.Equal("200 Mbps", NetworkWidget.Megabits(25_000_000));
        Assert.Equal(1.6.ToString("0.0") + " Mbps", NetworkWidget.Megabits(200_000));
    }
}
