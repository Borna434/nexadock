namespace NexaDock.Core.Network;

/// <param name="BytesPerSecond">The speed measured so far in this half of the test.</param>
/// <param name="Percent">Progress of the whole test, 0..100.</param>
public sealed record SpeedTestProgress(bool Uploading, double BytesPerSecond, double Percent);

/// <param name="Download">Bytes per second.</param>
/// <param name="Upload">Bytes per second.</param>
/// <param name="BytesUsed">Everything the test transferred, the warm-up included.</param>
public sealed record SpeedTestResult(double Download, double Upload, long BytesUsed, DateTime AtUtc);

/// <summary>Measures how fast the connection can go by using all of it for a few seconds.</summary>
public interface ISpeedTest
{
    /// <exception cref="SpeedTestException">The server could not be reached, refused, or the connection was lost.</exception>
    Task<SpeedTestResult> RunAsync(IProgress<SpeedTestProgress> progress, CancellationToken cancellationToken);
}

public sealed class SpeedTestException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Set when the server wants no more tests from this connection for a while.</summary>
    public TimeSpan? RetryAfter { get; init; }
}

/// <summary>
/// Turns a running byte count into a speed. The first moments do not count, because every
/// connection starts slowly, and a transfer that stands still is reported instead of averaged in.
/// </summary>
public sealed class SpeedMeter(TimeSpan warmUp, TimeSpan stallAfter)
{
    private TimeSpan _startAt;
    private long _startBytes;
    private TimeSpan _lastMoved;
    private TimeSpan _now;
    private long _bytes;

    public bool IsStalled => _now - _lastMoved >= stallAfter;

    /// <summary>Time measured after the warm-up.</summary>
    public TimeSpan Measured => _startAt == default ? TimeSpan.Zero : _now - _startAt;

    public double BytesPerSecond =>
        Measured > TimeSpan.Zero ? (_bytes - _startBytes) / Measured.TotalSeconds
        : _now > TimeSpan.Zero ? _bytes / _now.TotalSeconds : 0;

    public void Add(TimeSpan elapsed, long totalBytes)
    {
        if (totalBytes > _bytes)
        {
            _lastMoved = elapsed;
        }

        _now = elapsed;
        _bytes = totalBytes;
        if (_startAt == default && elapsed >= warmUp && totalBytes > 0)
        {
            _startAt = elapsed;
            _startBytes = totalBytes;
        }
    }
}
