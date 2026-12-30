using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Network;
using NexaDock.UI.Localization;
using NexaDock.UI.Widgets;

namespace NexaDock.UI.Services;

/// <summary>
/// The internet speed test behind the Network Activity card. There is one for all bars, so two
/// displays cannot test at once and spoil each other's result. It runs only when the user asks,
/// and gives the connection back at once when a game starts.
/// </summary>
public sealed partial class SpeedTestCenter : ObservableObject
{
    private const string StoreKey = "network.speedTest";
    private readonly ISpeedTest _test;
    private readonly IKeyValueStore _store;
    private readonly ILogger<SpeedTestCenter> _logger;
    private CancellationTokenSource? _running;
    private SpeedTestResult? _last;
    private bool _failed;
    private DateTime _busyUntil;

    public SpeedTestCenter(ISpeedTest test, IKeyValueStore store, ILogger<SpeedTestCenter> logger)
    {
        _test = test;
        _store = store;
        _logger = logger;
        _last = Load();
        QuietMode.Changed += (_, _) =>
        {
            if (QuietMode.IsActive)
            {
                Stop();
            }
        };
        Refresh();
    }

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private double _percent;
    [ObservableProperty] private string _downText = "–";
    [ObservableProperty] private string _upText = "–";

    /// <summary>When the last test ran, what it does now, or why it failed.</summary>
    [ObservableProperty] private string _statusText = string.Empty;

    [RelayCommand]
    private void Stop() => _running?.Cancel();

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task StartAsync()
    {
        // While the server wants a break, asking again would only prolong it.
        if (_running is not null || DateTime.UtcNow < _busyUntil)
        {
            _failed = true;
            Refresh();
            return;
        }

        using var cancel = _running = new CancellationTokenSource();
        _failed = false;
        Percent = 0;
        DownText = UpText = "–";
        StatusText = Loc.T("speed.testingDown");
        IsRunning = true;
        try
        {
            _last = await _test.RunAsync(new Progress<SpeedTestProgress>(OnProgress), cancel.Token);
            Save(_last);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _failed = true;
            _busyUntil = ex is SpeedTestException { RetryAfter: { } wait } ? DateTime.UtcNow + wait : default;
            _logger.LogInformation("Speed test failed: {Reason}", (ex.InnerException ?? ex).Message);
        }
        finally
        {
            _running = null;
            IsRunning = false;
            Refresh();
        }
    }

    private void OnProgress(SpeedTestProgress p)
    {
        // Reports are posted, so the last ones can arrive after the end.
        if (!IsRunning)
        {
            return;
        }

        Percent = p.Percent;
        StatusText = Loc.T(p.Uploading ? "speed.testingUp" : "speed.testingDown");
        if (p.Uploading)
        {
            UpText = NetworkWidget.Rate(p.BytesPerSecond);
        }
        else
        {
            DownText = NetworkWidget.Rate(p.BytesPerSecond);
        }
    }

    /// <summary>Writes the last result again: "today" and the language can have changed.</summary>
    public void Refresh()
    {
        if (IsRunning)
        {
            return;
        }

        DownText = _last is null ? "–" : NetworkWidget.Rate(_last.Download);
        UpText = _last is null ? "–" : NetworkWidget.Rate(_last.Upload);
        var busy = _busyUntil - DateTime.UtcNow;
        if (_busyUntil != default && busy <= TimeSpan.Zero)
        {
            _busyUntil = default;
            _failed = false;
        }

        StatusText = _failed && busy > TimeSpan.Zero ? Loc.F("speed.busy", Math.Ceiling(busy.TotalMinutes))
            : _failed ? Loc.T("speed.failed")
            : _last is null ? Loc.T("speed.never") : Tested(_last);
    }

    private static string Tested(SpeedTestResult result)
    {
        var culture = Loc.Instance.Culture;
        var at = result.AtUtc.ToLocalTime();
        var time = at.ToString("t", culture);
        var used = (result.BytesUsed / 1e6).ToString("0", culture);
        return at.Date == DateTime.Today
            ? Loc.F("speed.testedToday", time, used)
            : Loc.F("speed.tested", at.ToString("d", culture), time, used);
    }

    private SpeedTestResult? Load()
    {
        try
        {
            return _store.Get(StoreKey) is { Length: > 0 } json ? JsonSerializer.Deserialize<SpeedTestResult>(json) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void Save(SpeedTestResult result) => _store.Set(StoreKey, JsonSerializer.Serialize(result));
}
