using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NexaDock.Core.Usage;

namespace NexaDock.Infrastructure.Usage;

/// <summary>
/// Asks Claude for the plan limits, the same numbers Claude Code's /usage and the Claude app show.
/// Uses the sign-in Claude Code stores in <c>.credentials.json</c>, refreshing it when it has
/// expired (see <see cref="ClaudeCredentials"/>). Tokens are sent only to Anthropic.
/// </summary>
public sealed class ClaudeLimitsClient : IClaudeLimitsSource
{
    private const string Endpoint = "https://api.anthropic.com/api/oauth/usage";
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan DefaultBackoff = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan KeepStaleFor = TimeSpan.FromHours(6);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ClaudePlanLimits? _last;
    private DateTimeOffset _quietUntil;

    public ClaudeLimitsClient(ILogger<ClaudeLimitsClient>? logger = null)
    {
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public async Task<ClaudePlanLimits?> GetAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (_last is { } cached && now - cached.FetchedAt < CacheFor)
            {
                return cached;
            }

            if (now < _quietUntil)
            {
                // Backing off after a failure (e.g. HTTP 429): keep showing the last good numbers.
                return Stale(now);
            }

            var token = await ClaudeCredentials.GetAccessTokenAsync(Http, force: false, cancellationToken).ConfigureAwait(false);
            if (token is null)
            {
                return _last = null;
            }

            var response = await SendAsync(token, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                // Signed out or revoked elsewhere since the token was stored: refresh once and retry.
                response.Dispose();
                token = await ClaudeCredentials.GetAccessTokenAsync(Http, force: true, cancellationToken).ConfigureAwait(false);
                response = await SendAsync(token!, cancellationToken).ConfigureAwait(false);
            }

            using var _ = response;
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogInformation("Claude plan limits: HTTP {Status}", (int)response.StatusCode);
                _quietUntil = now + BackoffFor(response);
                return Stale(now);
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return _last = Parse(json, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException or UnauthorizedAccessException)
        {
            _logger.LogInformation(ex, "Claude plan limits unavailable");
            var now = DateTimeOffset.UtcNow;
            _quietUntil = now + TimeSpan.FromMinutes(1);
            return Stale(now);
        }
        finally
        {
            _gate.Release();
        }
    }

    private ClaudePlanLimits? Stale(DateTimeOffset now) =>
        _last is { } last && now - last.FetchedAt < KeepStaleFor ? last : null;

    /// <summary>How long to stay quiet after a failed request: the server's Retry-After, else five minutes.</summary>
    public static TimeSpan BackoffFor(HttpResponseMessage response)
    {
        var retry = response.Headers.RetryAfter;
        var wait = retry?.Delta
            ?? (retry?.Date is { } date ? date - DateTimeOffset.UtcNow : (TimeSpan?)null)
            ?? DefaultBackoff;
        return wait < TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30)
            : wait > TimeSpan.FromMinutes(30) ? TimeSpan.FromMinutes(30)
            : wait;
    }

    /// <summary>Parses the limits response: <c>{"five_hour":{"utilization":6,"resets_at":"…"},"seven_day":{…}}</c>.</summary>
    public static ClaudePlanLimits? Parse(string json, DateTimeOffset now)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var five = Limit(root, "five_hour");
        var week = Limit(root, "seven_day");
        return five is null && week is null ? null : new ClaudePlanLimits(five, week, now);
    }

    private static PlanLimit? Limit(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var e) || e.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!e.TryGetProperty("utilization", out var u) || u.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        DateTimeOffset? resets = null;
        if (e.TryGetProperty("resets_at", out var r) && r.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(r.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
        {
            resets = at;
        }

        return new PlanLimit(Math.Clamp(u.GetDouble(), 0, 100), resets);
    }

    private static Task<HttpResponseMessage> SendAsync(string token, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("anthropic-beta", "oauth-2025-04-20");
        request.Headers.UserAgent.ParseAdd("NexaDock");
        return Http.SendAsync(request, cancellationToken);
    }
}
