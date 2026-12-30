using System.Net.Http;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Usage;

namespace NexaDock.Infrastructure.Usage;

/// <summary>
/// Asks a service for its plan limits now and then: at most every few minutes, quiet for a while
/// after a failure, and keeping the last good numbers meanwhile.
/// </summary>
/// <param name="request">Builds the request; null when there is no usable sign-in.</param>
internal sealed class LimitsFetcher(
    string service,
    ILogger logger,
    Func<CancellationToken, Task<HttpRequestMessage?>> request,
    Func<JsonElement, DateTimeOffset, AiLimits?> parse,
    HttpMessageHandler? handler = null)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan KeepStaleFor = TimeSpan.FromHours(6);

    // No redirects: a sign-in must not follow one to another host. No cookie jar: nothing is kept.
    private static readonly HttpClient Shared = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(15) };

    private readonly HttpClient _http = handler is null ? Shared : new HttpClient(handler);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AiLimits? _last;
    private DateTimeOffset _quietUntil;

    public async Task<AiLimits?> GetAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (_last is { } cached && now - cached.AsOf < CacheFor)
            {
                return cached;
            }

            if (now < _quietUntil)
            {
                return Stale(now);
            }

            using var message = await request(cancellationToken).ConfigureAwait(false);
            if (message is null)
            {
                _quietUntil = now + TimeSpan.FromMinutes(2);
                return Stale(now);
            }

            using var response = await _http.SendAsync(message, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogInformation("{Service} limits: HTTP {Status}", service, (int)response.StatusCode);
                _quietUntil = now + ClaudeLimitsClient.BackoffFor(response);
                return Stale(now);
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            _last = parse(doc.RootElement, now);
            if (_last is null)
            {
                logger.LogInformation("{Service} limits: the answer holds no limit.", service);
                _quietUntil = now + TimeSpan.FromMinutes(5);
            }

            return _last;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException
            or UnauthorizedAccessException or InvalidOperationException or FormatException)
        {
            logger.LogInformation("{Service} limits unavailable: {Problem}", service, ex.GetType().Name);
            var now = DateTimeOffset.UtcNow;
            _quietUntil = now + TimeSpan.FromMinutes(1);
            return Stale(now);
        }
        finally
        {
            _gate.Release();
        }
    }

    private AiLimits? Stale(DateTimeOffset now) => _last is { } last && now - last.AsOf < KeepStaleFor ? last : null;
}

/// <summary>Reads answers and sign-in files that are not under our control: anything unexpected is "not there".</summary>
internal static class JsonRead
{
    public static JsonElement? Get(this JsonElement e, params string[] path)
    {
        foreach (var name in path)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out e))
            {
                return null;
            }
        }

        return e.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : e;
    }

    public static string? Text(this JsonElement e, params string[] path) =>
        e.Get(path) is { ValueKind: JsonValueKind.String } s && s.GetString() is { Length: > 0 } text ? text : null;

    public static double? Number(this JsonElement e, params string[] path) =>
        e.Get(path) is { ValueKind: JsonValueKind.Number } n && n.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;

    public static bool IsTrue(this JsonElement e, params string[] path) => e.Get(path) is { ValueKind: JsonValueKind.True };

    public static DateTimeOffset? Date(this JsonElement e, params string[] path) =>
        DateTimeOffset.TryParse(e.Text(path), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at)
            ? at.ToUniversalTime()
            : null;

    public static DateTimeOffset? UnixTime(this JsonElement e, params string[] path) =>
        e.Number(path) is > 0 and < 253402300799 and var s ? DateTimeOffset.FromUnixTimeSeconds((long)s) : null;

    /// <summary>Reads a JSON file; null when it is missing, locked or not JSON.</summary>
    public static JsonElement? File(string path)
    {
        try
        {
            if (!System.IO.File.Exists(path))
            {
                return null;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(stream);
            return doc.RootElement.Clone();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>One value from the middle part of a JWT (not verified: only used to know when it ends and whose it is).</summary>
    public static JsonElement? Claims(string jwt)
    {
        var parts = jwt.Split('.');
        if (parts.Length != 3)
        {
            return null;
        }

        try
        {
            var body = parts[1].Replace('-', '+').Replace('_', '/');
            using var doc = JsonDocument.Parse(Convert.FromBase64String(body.PadRight(body.Length + (4 - body.Length % 4) % 4, '=')));
            return doc.RootElement.Clone();
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }

    /// <summary>False when the token says it has ended (or ends within a minute).</summary>
    public static bool IsAlive(string jwt, DateTimeOffset now) =>
        Claims(jwt)?.UnixTime("exp") is not { } ends || ends > now + TimeSpan.FromMinutes(1);
}
