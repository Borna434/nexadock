namespace NexaDock.Core.Usage;

/// <summary>One limit of an AI plan: how much of it is used, and how long its window is.</summary>
/// <param name="Window">Five hours, a week, a month…; null when the service does not say.</param>
public sealed record AiLimit(TimeSpan? Window, PlanLimit Limit)
{
    public static readonly TimeSpan Session = TimeSpan.FromHours(5);
    public static readonly TimeSpan Week = TimeSpan.FromDays(7);
    public static readonly TimeSpan Month = TimeSpan.FromDays(30);

    /// <summary>A window that ended in the meantime is empty again; when it ends next is not known.</summary>
    public AiLimit At(DateTimeOffset now) =>
        Limit.ResetsAt is { } at && at <= now ? this with { Limit = new PlanLimit(0, null) } : this;
}

/// <param name="Limits">Shortest window first.</param>
/// <param name="IsLive">False when the numbers come from the last use on this PC, not from the service just now.</param>
public sealed record AiLimits(IReadOnlyList<AiLimit> Limits, string? Plan, DateTimeOffset AsOf, bool IsLive = true)
{
    public static AiLimits? From(IEnumerable<AiLimit?> limits, string? plan, DateTimeOffset asOf, bool isLive = true)
    {
        var known = limits.OfType<AiLimit>().OrderBy(l => l.Window ?? TimeSpan.MaxValue).ToList();
        return known.Count == 0 ? null : new AiLimits(known, string.IsNullOrWhiteSpace(plan) ? null : plan, asOf, isLive);
    }
}

/// <summary>
/// An AI service whose use can be shown. Each one is read with the sign-in or logs that the service's
/// own app keeps on this PC, and a sign-in is only ever sent to the service it belongs to.
/// </summary>
public interface IAiService
{
    string Id { get; }

    string Name { get; }

    /// <summary>Whether this PC has the service's app with a sign-in or logs. Looks at files only.</summary>
    bool IsFound { get; }

    /// <summary>Token history from local logs; null when the service keeps none.</summary>
    ITokenUsageSource? History { get; }

    /// <summary>The plan's limits, or null when they cannot be read.</summary>
    Task<AiLimits?> GetLimitsAsync(CancellationToken cancellationToken = default);
}

public static class AiServices
{
    /// <summary>The service to show: the one the user picked while it is there, else the first one found.</summary>
    public static IAiService? Choose(IEnumerable<IAiService> services, string? picked)
    {
        var found = services.Where(s => s.IsFound).ToList();
        return found.FirstOrDefault(s => s.Id == picked) ?? found.FirstOrDefault();
    }
}
