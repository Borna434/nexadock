using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NexaDock.Core.Usage;

namespace NexaDock.Infrastructure.Usage;

/// <summary>
/// ChatGPT, through Codex (its app, command line or editor add-on), which is part of the ChatGPT plans.
/// The limits come from OpenAI with the sign-in Codex keeps in <c>auth.json</c>. That sign-in is only
/// read, never renewed: Codex renews it itself, and doing it here could sign the user out there. While
/// it has run out, the limits Codex last wrote into its own logs are used. Messages in the ordinary
/// ChatGPT chat have separate limits that OpenAI does not make readable.
/// </summary>
public sealed class ChatGptService : IAiService, ITokenUsageSource
{
    private const string Endpoint = "https://chatgpt.com/backend-api/wham/usage";

    /// <summary>Limits in logs older than this say nothing any more.</summary>
    private static readonly TimeSpan LoggedLimitsFor = TimeSpan.FromDays(7);

    private static readonly byte[][] Markers = [Encoding.UTF8.GetBytes("\"token_count\""), Encoding.UTF8.GetBytes("\"turn_context\"")];

    private readonly IReadOnlyList<string> _homes;
    private readonly TimeProvider _time;
    private readonly LogFollower _logs;
    private readonly LimitsFetcher _fetcher;
    private readonly object _gate = new();
    private readonly Dictionary<string, TokenUsageEntry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FileState> _files = new(StringComparer.OrdinalIgnoreCase);
    private AiLimits? _logged;

    private sealed class FileState
    {
        public string Model = string.Empty;
        public long Total = -1;
    }

    public ChatGptService(ILogger<ChatGptService>? logger = null)
        : this(DefaultHomes(), logger, TimeProvider.System, null)
    {
    }

    internal ChatGptService(IReadOnlyList<string> homes, ILogger? logger, TimeProvider time, HttpMessageHandler? handler)
    {
        _homes = homes;
        _time = time;
        logger ??= NullLogger.Instance;
        _logs = new LogFollower(homes.SelectMany(h => new[] { Path.Combine(h, "sessions"), Path.Combine(h, "archived_sessions") }).ToList(), logger);
        _fetcher = new LimitsFetcher("ChatGPT", logger, _ => Task.FromResult(Request()), Parse, handler);
    }

    public string Id => "chatgpt";

    public string Name => "ChatGPT";

    public bool IsFound => _logs.Found || _homes.Any(h => File.Exists(Path.Combine(h, "auth.json")));

    public ITokenUsageSource History => this;

    public bool LogsFound => _logs.Found;

    private static IReadOnlyList<string> DefaultHomes()
    {
        var homes = new List<string>();
        if (Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } custom)
        {
            homes.Add(custom);
        }

        homes.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"));
        return homes.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<AiLimits?> GetLimitsAsync(CancellationToken cancellationToken = default)
    {
        if (await _fetcher.GetAsync(cancellationToken).ConfigureAwait(false) is { } live)
        {
            return live;
        }

        await Task.Run(ReadLogs, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            return _logged is { } l && now - l.AsOf < LoggedLimitsFor ? l with { Limits = l.Limits.Select(x => x.At(now)).ToList() } : null;
        }
    }

    private HttpRequestMessage? Request()
    {
        foreach (var home in _homes)
        {
            // An API key instead of a ChatGPT sign-in has no plan limits.
            if (JsonRead.File(Path.Combine(home, "auth.json")) is { } auth && auth.Text("tokens", "access_token") is { } token
                && JsonRead.IsAlive(token, _time.GetUtcNow()))
            {
                var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.UserAgent.ParseAdd("NexaDock");
                if (auth.Text("tokens", "account_id") is { } account)
                {
                    request.Headers.TryAddWithoutValidation("ChatGPT-Account-Id", account);
                }

                return request;
            }
        }

        return null;
    }

    /// <summary><c>{"plan_type":"plus","rate_limit":{"primary_window":{"used_percent":6,"limit_window_seconds":18000,"reset_at":1738300000},"secondary_window":{…}}}</c></summary>
    internal static AiLimits? Parse(JsonElement root, DateTimeOffset now) =>
        AiLimits.From(new[] { "primary_window", "secondary_window" }.Select(name =>
            root.Get("rate_limit", name) is { } w ? Limit(w, w.Number("limit_window_seconds"), w.UnixTime("reset_at")) : null),
            root.Text("plan_type"), now);

    private static AiLimit? Limit(JsonElement window, double? seconds, DateTimeOffset? resets) =>
        window.Number("used_percent") is { } used
            ? new AiLimit(seconds is > 0 and < 1e9 ? TimeSpan.FromSeconds(seconds.Value) : null, new PlanLimit(Math.Clamp(used, 0, 100), resets))
            : null;

    // ---- Logs --------------------------------------------------------------------------------

    public IReadOnlyList<TokenUsageEntry> ReadRecent()
    {
        ReadLogs();
        lock (_gate)
        {
            return _entries.Values.OrderBy(e => e.Timestamp).ToList();
        }
    }

    private void ReadLogs()
    {
        lock (_gate)
        {
            var cutoff = _time.GetUtcNow() - ClaudeLogReader.Retention;
            _logs.Read(cutoff, Markers, (file, line) => ReadLine(file, line, cutoff));
            foreach (var stale in _entries.Where(kv => kv.Value.Timestamp < cutoff).Select(kv => kv.Key).ToList())
            {
                _entries.Remove(stale);
            }
        }
    }

    /// <summary>
    /// A <c>turn_context</c> line names the model; each <c>token_count</c> line after it has the tokens of
    /// the last response, the running total and the limits. Only these fields are read, never any text.
    /// </summary>
    private void ReadLine(string file, string line, DateTimeOffset cutoff)
    {
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(line);
            root = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return;
        }

        if (!_files.TryGetValue(file, out var state))
        {
            _files[file] = state = new FileState();
        }

        if (root.Text("type") == "turn_context")
        {
            state.Model = root.Text("payload", "model") ?? state.Model;
            return;
        }

        if (root.Text("payload", "type") != "token_count" || root.Date("timestamp") is not { } at || at < cutoff)
        {
            return;
        }

        if (root.Get("payload", "rate_limits") is { } limits && (_logged is null || at > _logged.AsOf))
        {
            _logged = AiLimits.From(new[] { "primary", "secondary" }.Select(name =>
                limits.Get(name) is { } w ? Limit(w, w.Number("window_minutes") * 60, w.UnixTime("resets_at")) : null),
                limits.Text("plan_type"), at, isLive: false) ?? _logged;
        }

        if (root.Get("payload", "info") is not { } info || info.Get("last_token_usage") is not { } last)
        {
            return;
        }

        var total = (long)(info.Number("total_token_usage", "total_tokens") ?? 0);
        if (total == 0 || total == state.Total)
        {
            return; // nothing used yet, or the same response reported again with newer limits
        }

        state.Total = total;
        long Tokens(string name) => (long)Math.Max(0, last.Number(name) ?? 0);
        var cached = Tokens("cached_input_tokens");

        // A continued or copied session repeats earlier lines in another file: same time, same total.
        var key = string.Create(CultureInfo.InvariantCulture, $"{at.UtcTicks}:{total}");
        _entries[key] = new TokenUsageEntry(at, state.Model, Math.Max(0, Tokens("input_tokens") - cached), Tokens("output_tokens"), 0, cached, key);
    }
}
