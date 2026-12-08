namespace NexaDock.Core.Diagnostics;

/// <summary>
/// Decides when the background blur is too unreliable on this PC: every time Windows drops the
/// blur and NexaDock has to put it back counts as a repair; three repairs within ten minutes
/// mean the painted glass is the better choice.
/// </summary>
public sealed class GlassHealth
{
    public const int RepairLimit = 3;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private readonly Queue<DateTimeOffset> _repairs = new();

    public int RecentRepairs => _repairs.Count;

    /// <summary>Records a repair; returns true when the blur should be given up.</summary>
    public bool RecordRepair(DateTimeOffset now)
    {
        _repairs.Enqueue(now);
        while (_repairs.Count > 0 && now - _repairs.Peek() > Window)
        {
            _repairs.Dequeue();
        }

        return _repairs.Count >= RepairLimit;
    }
}
