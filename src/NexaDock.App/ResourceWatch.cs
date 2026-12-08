using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Diagnostics;

namespace NexaDock.App;

/// <summary>
/// Writes what NexaDock uses (memory, handles, window objects) to the log every 15 minutes and
/// warns once when something keeps growing, so a leak shows up in a diagnostic report.
/// </summary>
public sealed class ResourceWatch
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(15);

    private readonly IDiagnostics _diagnostics;
    private readonly ILogger<ResourceWatch> _logger;
    private readonly DispatcherTimer _timer;
    private readonly ResourceTrend _trend = new();

    public ResourceWatch(IDiagnostics diagnostics, ILogger<ResourceWatch> logger)
    {
        _diagnostics = diagnostics;
        _logger = logger;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = Every };
        _timer.Tick += (_, _) => Sample();
    }

    public void Start()
    {
        _timer.Start();

        // Startup reads logs, icons and calendars once; give that memory back to Windows when
        // things have settled instead of keeping it for the whole day.
        var settle = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(90) };
        settle.Tick += (_, _) =>
        {
            settle.Stop();
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        };
        settle.Start();
    }

    private void Sample()
    {
        var usage = _diagnostics.Resources();
        _logger.LogInformation(
            "Resources after {Uptime:%d}d {Uptime:hh\\:mm}: working set {Ws} MB, private {Pb} MB, managed {Mb} MB, handles {H}, GDI {Gdi}, USER {User}, threads {T}.",
            usage.Uptime, usage.Uptime, usage.WorkingSetBytes >> 20, usage.PrivateBytes >> 20, usage.ManagedBytes >> 20,
            usage.Handles, usage.GdiObjects, usage.UserObjects, usage.Threads);

        foreach (var warning in _trend.Add(usage))
        {
            _logger.LogWarning("Possible leak: {Warning}.", warning);
        }
    }
}
