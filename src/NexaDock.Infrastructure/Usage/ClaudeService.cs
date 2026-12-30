using NexaDock.Core.Usage;

namespace NexaDock.Infrastructure.Usage;

/// <summary>Claude, through Claude Code: its logs, and its sign-in for the plan limits.</summary>
public sealed class ClaudeService(ITokenUsageSource logs, IClaudeLimitsSource limits) : IAiService
{
    public string Id => "claude";

    public string Name => "Claude";

    public bool IsFound => logs.LogsFound || HasSignIn();

    public ITokenUsageSource History => logs;

    public async Task<AiLimits?> GetLimitsAsync(CancellationToken cancellationToken = default) =>
        await limits.GetAsync(cancellationToken).ConfigureAwait(false) is { } l
            ? AiLimits.From(
                [l.FiveHour is { } five ? new AiLimit(AiLimit.Session, five) : null, l.Weekly is { } week ? new AiLimit(AiLimit.Week, week) : null],
                plan: null, l.FetchedAt)
            : null;

    private static bool HasSignIn()
    {
        try
        {
            return ClaudeCredentials.FindFile() is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return false;
        }
    }
}
