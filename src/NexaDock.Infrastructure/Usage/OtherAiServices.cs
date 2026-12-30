using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NexaDock.Core.Usage;

namespace NexaDock.Infrastructure.Usage;

/// <summary>
/// GitHub Copilot's monthly allowance, from GitHub. Uses the sign-in the Copilot add-ons keep in
/// <c>%LOCALAPPDATA%\github-copilot</c>, or asks the GitHub command line for its own (VS Code keeps its
/// sign-in to itself). Nothing is stored or renewed here.
/// </summary>
public sealed class CopilotService : IAiService
{
    private readonly string _folder;
    private readonly string _profile;
    private readonly Func<CancellationToken, Task<string?>> _askGitHubCli;
    private readonly LimitsFetcher _fetcher;

    public CopilotService(ILogger<CopilotService>? logger = null)
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "github-copilot"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), AskGitHubCliAsync, logger, null)
    {
    }

    internal CopilotService(string folder, string profile, Func<CancellationToken, Task<string?>> askGitHubCli, ILogger? logger, HttpMessageHandler? handler)
    {
        _folder = folder;
        _profile = profile;
        _askGitHubCli = askGitHubCli;
        _fetcher = new LimitsFetcher("GitHub Copilot", logger ?? NullLogger.Instance, RequestAsync, Parse, handler);
    }

    public string Id => "copilot";

    public string Name => "GitHub Copilot";

    /// <summary>Only signs of Copilot itself: many people have the GitHub command line without it.</summary>
    public bool IsFound => Directory.Exists(_folder) || Directory.Exists(Path.Combine(_profile, ".copilot")) || HasVsCodeAddOn();

    public ITokenUsageSource? History => null;

    public Task<AiLimits?> GetLimitsAsync(CancellationToken cancellationToken = default) => _fetcher.GetAsync(cancellationToken);

    private bool HasVsCodeAddOn()
    {
        try
        {
            var folder = Path.Combine(_profile, ".vscode", "extensions");
            return Directory.Exists(folder) && Directory.EnumerateDirectories(folder, "github.copilot*").Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task<HttpRequestMessage?> RequestAsync(CancellationToken cancellationToken)
    {
        if ((StoredToken() ?? await _askGitHubCli(cancellationToken).ConfigureAwait(false)) is not { } token)
        {
            return null;
        }

        var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/copilot_internal/user");
        request.Headers.Authorization = new AuthenticationHeaderValue("token", token);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("NexaDock");
        return request;
    }

    /// <summary><c>{"github.com:Iv1.abc":{"user":"…","oauth_token":"…"}}</c>; sign-ins to a company's own GitHub are left alone.</summary>
    private string? StoredToken()
    {
        foreach (var name in new[] { "apps.json", "hosts.json" })
        {
            if (JsonRead.File(Path.Combine(_folder, name)) is not { ValueKind: JsonValueKind.Object } root)
            {
                continue;
            }

            foreach (var host in root.EnumerateObject())
            {
                if ((host.Name == "github.com" || host.Name.StartsWith("github.com:", StringComparison.Ordinal)) && host.Value.Text("oauth_token") is { } token)
                {
                    return token;
                }
            }
        }

        return null;
    }

    private static async Task<string?> AskGitHubCliAsync(CancellationToken cancellationToken)
    {
        // Its full path, so a gh.exe in the current folder is never run by mistake.
        var exe = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathFullyQualified)
            .Select(d => Path.Combine(d, "gh.exe"))
            .FirstOrDefault(File.Exists);
        if (exe is null)
        {
            return null;
        }

        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, "auth token --hostname github.com")
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            });
            if (p is null)
            {
                return null;
            }

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            var text = (await p.StandardOutput.ReadToEndAsync(limit.Token).ConfigureAwait(false)).Trim();
            await p.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            return p.ExitCode == 0 && text.Length > 0 && !text.Any(char.IsWhiteSpace) ? text : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// <c>{"copilot_plan":"individual","quota_reset_date":"2026-02-01","quota_snapshots":{"premium_interactions":{"percent_remaining":66.7,"unlimited":false},"chat":{…}}}</c>.
    /// Premium requests are the allowance that runs out; the free plan counts chat instead.
    /// </summary>
    internal static AiLimits? Parse(JsonElement root, DateTimeOffset now)
    {
        var resets = root.Date("quota_reset_date") ?? root.Date("limited_user_reset_date");
        foreach (var name in new[] { "premium_interactions", "chat" })
        {
            if (root.Get("quota_snapshots", name) is not { } quota || quota.IsTrue("unlimited") || quota.Number("entitlement") is 0)
            {
                continue;
            }

            var left = quota.Number("percent_remaining")
                ?? (quota.Number("entitlement") is > 0 and var all && quota.Number("remaining") is { } remaining ? 100 * remaining / all : null);
            if (left is { } percent)
            {
                return AiLimits.From([new AiLimit(AiLimit.Month, new PlanLimit(Math.Clamp(100 - percent, 0, 100), resets))], root.Text("copilot_plan"), now);
            }
        }

        return null;
    }
}

/// <summary>Cursor's monthly plan use, from cursor.com with the sign-in the Cursor editor keeps in its local database (only read).</summary>
public sealed class CursorService : IAiService
{
    private readonly string _database;
    private readonly LimitsFetcher _fetcher;

    public CursorService(ILogger<CursorService>? logger = null)
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cursor", "User", "globalStorage", "state.vscdb"), logger, null)
    {
    }

    internal CursorService(string database, ILogger? logger, HttpMessageHandler? handler)
    {
        _database = database;
        _fetcher = new LimitsFetcher("Cursor", logger ?? NullLogger.Instance, ct => Task.Run(Request, ct), Parse, handler);
    }

    public string Id => "cursor";

    public string Name => "Cursor";

    public bool IsFound => File.Exists(_database);

    public ITokenUsageSource? History => null;

    public Task<AiLimits?> GetLimitsAsync(CancellationToken cancellationToken = default) => _fetcher.GetAsync(cancellationToken);

    private HttpRequestMessage? Request()
    {
        if (Token() is not { } token || !JsonRead.IsAlive(token, DateTimeOffset.UtcNow)
            || JsonRead.Claims(token)?.Text("sub") is not { } subject)
        {
            return null;
        }

        var user = subject[(subject.LastIndexOf('|') + 1)..];
        var request = new HttpRequestMessage(HttpMethod.Get, "https://cursor.com/api/usage-summary");
        request.Headers.TryAddWithoutValidation("Cookie", $"WorkosCursorSessionToken={Uri.EscapeDataString(user)}%3A%3A{token}");
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("NexaDock");
        return request;
    }

    private string? Token()
    {
        if (!File.Exists(_database))
        {
            return null;
        }

        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = _database, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 2,
            }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT value FROM ItemTable WHERE key = 'cursorAuth/accessToken'";
            var value = command.ExecuteScalar() switch
            {
                string s => s,
                byte[] b => System.Text.Encoding.UTF8.GetString(b),
                _ => null,
            };
            value = value?.Trim().Trim('"');
            return value is not null && value.Split('.').Length == 3 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') ? value : null;
        }
        catch (SqliteException)
        {
            return null; // busy, or another format
        }
    }

    /// <summary><c>{"billingCycleEnd":"…","membershipType":"pro","individualUsage":{"plan":{"used":840,"limit":2000,"totalPercentUsed":42}}}</c></summary>
    internal static AiLimits? Parse(JsonElement root, DateTimeOffset now)
    {
        double? Share(params string[] path) =>
            root.Get(path) is { } e && e.Number("limit") is > 0 and var limit && e.Number("used") is { } used ? 100 * used / limit : null;

        var percent = root.Number("individualUsage", "plan", "totalPercentUsed")
            ?? Share("individualUsage", "plan") ?? Share("individualUsage", "overall") ?? Share("teamUsage", "pooled");
        return percent is { } p
            ? AiLimits.From([new AiLimit(AiLimit.Month, new PlanLimit(Math.Clamp(p, 0, 100), root.Date("billingCycleEnd")))], root.Text("membershipType"), now)
            : null;
    }
}

/// <summary>Grok's plan use, from xAI with the sign-in its command line keeps in <c>~/.grok/auth.json</c> (only read).</summary>
public sealed class GrokService : IAiService
{
    private readonly string _home;
    private readonly LimitsFetcher _fetcher;

    public GrokService(ILogger<GrokService>? logger = null)
        : this(Environment.GetEnvironmentVariable("GROK_HOME") is { Length: > 0 } custom
            ? custom : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".grok"), logger, null)
    {
    }

    internal GrokService(string home, ILogger? logger, HttpMessageHandler? handler)
    {
        _home = home;
        _fetcher = new LimitsFetcher("Grok", logger ?? NullLogger.Instance, _ => Task.FromResult(Request()), Parse, handler);
    }

    public string Id => "grok";

    public string Name => "Grok";

    public bool IsFound => File.Exists(Path.Combine(_home, "auth.json"));

    public ITokenUsageSource? History => null;

    public Task<AiLimits?> GetLimitsAsync(CancellationToken cancellationToken = default) => _fetcher.GetAsync(cancellationToken);

    private HttpRequestMessage? Request()
    {
        if (JsonRead.File(Path.Combine(_home, "auth.json")) is not { ValueKind: JsonValueKind.Object } root)
        {
            return null;
        }

        // One entry per way of signing in, named after the xAI address it belongs to.
        var token = root.EnumerateObject()
            .Where(e => e.Name.StartsWith("https://auth.x.ai", StringComparison.Ordinal) || e.Name.StartsWith("https://accounts.x.ai", StringComparison.Ordinal))
            .OrderByDescending(e => e.Name.StartsWith("https://auth.x.ai", StringComparison.Ordinal))
            .Where(e => e.Value.Date("expires_at") is not { } ends || ends > DateTimeOffset.UtcNow.AddMinutes(1))
            .Select(e => e.Value.Text("key"))
            .FirstOrDefault(k => k is not null);
        if (token is null)
        {
            return null;
        }

        var request = new HttpRequestMessage(HttpMethod.Get, "https://cli-chat-proxy.grok.com/v1/billing?format=credits");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.TryAddWithoutValidation("x-xai-token-auth", "xai-grok-cli"); // which kind of sign-in this is
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("NexaDock");
        return request;
    }

    /// <summary><c>{"config":{"creditUsagePercent":12.5,"currentPeriod":{"start":"…","end":"…"},"subscriptionTier":"…"}}</c></summary>
    internal static AiLimits? Parse(JsonElement root, DateTimeOffset now)
    {
        var percent = root.Number("config", "creditUsagePercent")
            ?? (root.Number("config", "onDemandCap", "val") is > 0 and var cap && root.Number("config", "onDemandUsed", "val") is { } used ? 100 * used / cap : null);
        if (percent is not { } p)
        {
            return null;
        }

        var ends = root.Date("config", "currentPeriod", "end");
        var starts = ends is null ? root.Date("config", "billingPeriodStart") : root.Date("config", "currentPeriod", "start");
        ends ??= root.Date("config", "billingPeriodEnd");
        TimeSpan? window = starts < ends ? ends - starts : null;
        return AiLimits.From([new AiLimit(window, new PlanLimit(Math.Clamp(p, 0, 100), ends))],
            root.Text("config", "subscriptionTier") ?? root.Text("subscriptionTier"), now);
    }
}
