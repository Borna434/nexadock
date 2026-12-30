using System.Net;
using System.Net.Http;
using Microsoft.Extensions.Logging.Abstractions;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Network;
using NexaDock.Infrastructure.Network;
using NexaDock.UI.Services;
using NexaDock.UI.Widgets;

namespace NexaDock.Tests;

[Collection("QuietMode")]
public class SpeedTestTests
{
    private static readonly SpeedTestResult Good = new(36_500_000, 24_000_000, 348_000_000, DateTime.UtcNow);

    public sealed class FakeTest : ISpeedTest
    {
        public Func<CancellationToken, Task<SpeedTestResult>> Run { get; set; } = _ => Task.FromResult(Good);

        public int Runs { get; private set; }

        public Task<SpeedTestResult> RunAsync(IProgress<SpeedTestProgress> progress, CancellationToken cancellationToken)
        {
            Runs++;
            return Run(cancellationToken);
        }
    }

    private sealed class Store : IKeyValueStore
    {
        private readonly Dictionary<string, string> _values = [];

        public string? Get(string key) => _values.GetValueOrDefault(key);

        public void Set(string key, string? value) => _values[key] = value ?? string.Empty;

        public IReadOnlyDictionary<string, string> GetAll() => _values;
    }

    private sealed class Handler(Func<CancellationToken, Task<HttpResponseMessage>> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => reply(cancellationToken);
    }

    public static SpeedTestCenter Center(ISpeedTest test, IKeyValueStore? store = null) =>
        new(test, store ?? new Store(), NullLogger<SpeedTestCenter>.Instance);

    [Fact]
    public void Meter_leaves_out_the_slow_start_and_notices_a_standstill()
    {
        var m = new SpeedMeter(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
        m.Add(TimeSpan.FromSeconds(0.5), 100);
        m.Add(TimeSpan.FromSeconds(1), 1_000);
        m.Add(TimeSpan.FromSeconds(3), 21_000);
        Assert.Equal(10_000, m.BytesPerSecond);
        Assert.False(m.IsStalled);
        m.Add(TimeSpan.FromSeconds(6), 21_000);
        Assert.True(m.IsStalled);
    }

    [Fact]
    public async Task Result_is_shown_in_megabytes_and_survives_a_restart()
    {
        var store = new Store();
        var c = Center(new FakeTest(), store);
        Assert.Equal("–", c.DownText);
        await c.StartCommand.ExecuteAsync(null);
        Assert.Equal((NetworkWidget.Rate(Good.Download), NetworkWidget.Rate(Good.Upload), false), (c.DownText, c.UpText, c.IsRunning));
        Assert.EndsWith("MB/s", c.DownText);
        Assert.Equal((c.DownText, c.StatusText), (Center(new FakeTest(), store).DownText, Center(new FakeTest(), store).StatusText));
    }

    [Fact]
    public async Task A_failed_or_stopped_test_keeps_the_last_result()
    {
        var fake = new FakeTest();
        var c = Center(fake);
        await c.StartCommand.ExecuteAsync(null);
        var (down, tested) = (c.DownText, c.StatusText);

        fake.Run = _ => throw new SpeedTestException("offline");
        await c.StartCommand.ExecuteAsync(null);
        Assert.Equal((down, false), (c.DownText, c.IsRunning));
        Assert.NotEqual(tested, c.StatusText);

        fake.Run = async ct => { await Task.Delay(Timeout.Infinite, ct); return Good; };
        var running = c.StartCommand.ExecuteAsync(null);
        Assert.True(c.IsRunning);
        c.StopCommand.Execute(null);
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((down, tested, false), (c.DownText, c.StatusText, c.IsRunning));
    }

    [Fact]
    public async Task When_the_server_wants_a_break_it_is_not_asked_again_and_the_user_sees_how_long()
    {
        var reply = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        reply.Headers.Add("Retry-After", "3575");
        var requests = 0;
        var c = Center(new CloudflareSpeedTest(new Handler(_ => { Interlocked.Increment(ref requests); return Task.FromResult(reply); })));
        await c.StartCommand.ExecuteAsync(null);
        Assert.Contains("60 min", c.StatusText);

        var before = requests;
        await c.StartCommand.ExecuteAsync(null);
        Assert.Equal(before, requests);
        Assert.Contains("60 min", c.StatusText);
    }

    [Fact]
    public void Damaged_saved_result_counts_as_none()
    {
        var store = new Store();
        store.Set("network.speedTest", "{broken");
        Assert.Equal("–", Center(new FakeTest(), store).DownText);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(null)]
    public async Task Refused_or_offline_fails_quickly_instead_of_showing_a_number(HttpStatusCode? status)
    {
        var test = new CloudflareSpeedTest(new Handler(_ => status is { } s
            ? Task.FromResult(new HttpResponseMessage(s))
            : throw new HttpRequestException("No such host is known.")));
        await Assert.ThrowsAsync<SpeedTestException>(() => test.RunAsync(new Progress<SpeedTestProgress>(), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task A_server_that_never_answers_ends_the_test_and_stop_works_at_once()
    {
        var test = new CloudflareSpeedTest(new Handler(async ct => { await Task.Delay(Timeout.Infinite, ct); return new HttpResponseMessage(); }));
        await Assert.ThrowsAsync<SpeedTestException>(() => test.RunAsync(new Progress<SpeedTestProgress>(), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(6)));
        using var stop = new CancellationTokenSource(300);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test.RunAsync(new Progress<SpeedTestProgress>(), stop.Token).WaitAsync(TimeSpan.FromSeconds(2)));
    }
}
