using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using NexaDock.Core.Usage;
using NexaDock.Infrastructure.Usage;

namespace NexaDock.Tests;

/// <summary>Made-up sign-ins in a temp folder; nothing here reaches the internet.</summary>
public sealed class AiServicesTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nexadock-tests", Guid.NewGuid().ToString("N"))).FullName;
    private readonly FakeTime _time = new(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class Web(string answer, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(answer) });
        }
    }

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    private static string Jwt(DateTimeOffset ends, string subject = "auth0|user_1")
    {
        static string Part(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{Part("{}")}.{Part($$$"""{"exp":{{{ends.ToUnixTimeSeconds()}}},"sub":"{{{subject}}}"}""")}.sig";
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    // ---- ChatGPT -----------------------------------------------------------------------------

    private static string Codex(string time, int total, int input, int cached, int output, double used, long resets) =>
        $$$$$"""{"timestamp":"{{{{{time}}}}}","type":"event_msg","payload":{"type":"token_count","info":{"total_token_usage":{"total_tokens":{{{{{total}}}}}},"last_token_usage":{"input_tokens":{{{{{input}}}}},"cached_input_tokens":{{{{{cached}}}}},"output_tokens":{{{{{output}}}}},"total_tokens":{{{{{input + output}}}}}}},"rate_limits":{"primary":{"used_percent":{{{{{used.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}}},"window_minutes":300,"resets_at":{{{{{resets}}}}}},"secondary":{"used_percent":43.0,"window_minutes":10080,"resets_at":{{{{{resets + 300000}}}}}},"plan_type":"plus"}}}""" + "\n";

    private const string Context = """{"timestamp":"2026-12-30T09:59:00Z","type":"turn_context","payload":{"model":"gpt-6","cwd":"C:\\secret"}}""" + "\n";

    [Fact]
    public async Task ChatGpt_reads_tokens_and_the_last_limits_from_Codex_logs()
    {
        var soon = _time.GetUtcNow().AddHours(2).ToUnixTimeSeconds();
        var first = Codex("2026-12-30T10:00:00Z", 1100, 1000, 800, 100, 12, soon);
        Write("sessions/2026/12/30/a.jsonl", Context + first
            + Codex("2026-12-30T10:00:05Z", 1100, 1000, 800, 100, 13, soon) // the same response again
            + Codex("2026-12-30T10:05:00Z", 1700, 500, 0, 100, 20, soon) + "not json \"token_count\"\n");
        Write("archived_sessions/b.jsonl", Context + first); // a copy of the session
        var service = new ChatGptService([_dir], null, _time, new Web("{}"));

        var entries = service.ReadRecent();
        Assert.Equal([300L, 600L], entries.Select(e => e.Tokens)); // cached input is counted apart
        Assert.Equal(800, entries[0].CacheReadTokens);
        Assert.All(entries, e => Assert.Equal("gpt-6", e.Model));

        var limits = await service.GetLimitsAsync();
        Assert.False(limits!.IsLive);
        Assert.Equal("plus", limits.Plan);
        Assert.Equal([20d, 43d], limits.Limits.Select(l => l.Limit.Percent));
        Assert.Equal([AiLimit.Session, AiLimit.Week], limits.Limits.Select(l => l.Window!.Value));
    }

    [Fact]
    public async Task Logged_limits_start_again_after_their_reset_and_are_dropped_when_old()
    {
        Write("sessions/a.jsonl", Context + Codex("2026-12-30T10:00:00Z", 10, 5, 0, 5, 88, _time.GetUtcNow().AddMinutes(-1).ToUnixTimeSeconds()));
        var limits = await new ChatGptService([_dir], null, _time, new Web("{}")).GetLimitsAsync();
        Assert.Equal(0, limits!.Limits[0].Limit.Percent);
        Assert.Null(limits.Limits[0].Limit.ResetsAt);
        Assert.Equal(43, limits.Limits[1].Limit.Percent);

        var later = new FakeTime(_time.GetUtcNow().AddDays(9));
        Assert.Null(await new ChatGptService([_dir], null, later, new Web("{}")).GetLimitsAsync());
    }

    [Fact]
    public async Task ChatGpt_asks_only_OpenAI_and_only_with_a_live_sign_in()
    {
        const string answer = """{"plan_type":"pro","rate_limit":{"primary_window":{"used_percent":6,"limit_window_seconds":18000,"reset_at":1798640000},"secondary_window":{"used_percent":51.5,"limit_window_seconds":604800,"reset_at":1799000000}}}""";
        var auth = $$$"""{"OPENAI_API_KEY":null,"tokens":{"access_token":"{{{Jwt(_time.GetUtcNow().AddHours(1))}}}","refresh_token":"never-sent","account_id":"acc"}}""";
        var file = Write("auth.json", auth);
        var web = new Web(answer);

        var limits = await new ChatGptService([_dir], null, _time, web).GetLimitsAsync();

        Assert.True(limits!.IsLive);
        Assert.Equal([6d, 51.5], limits.Limits.Select(l => l.Limit.Percent));
        var request = Assert.Single(web.Requests);
        Assert.Equal("chatgpt.com", request.RequestUri!.Host);
        Assert.Equal("acc", request.Headers.GetValues("ChatGPT-Account-Id").Single());
        Assert.DoesNotContain("never-sent", request.ToString());
        Assert.Equal(auth, File.ReadAllText(file)); // only read

        var expired = new Web(answer);
        Assert.Null(await new ChatGptService([_dir], null, new FakeTime(_time.GetUtcNow().AddHours(3)), expired).GetLimitsAsync());
        Assert.Empty(expired.Requests);

        Write("auth.json", """{"OPENAI_API_KEY":"sk-x","tokens":null}""");
        Assert.Null(await new ChatGptService([_dir], null, _time, expired).GetLimitsAsync());
        Assert.Empty(expired.Requests);
    }

    // ---- The others --------------------------------------------------------------------------

    [Fact]
    public async Task Copilot_uses_only_the_sign_in_for_github_com()
    {
        Write("apps.json", """{"ghe.company.com:Iv1.x":{"oauth_token":"company"},"github.com:Iv1.y":{"user":"u","oauth_token":"mine"}}""");
        var web = new Web("""{"copilot_plan":"individual","quota_reset_date":"2027-01-01","quota_snapshots":{"chat":{"unlimited":true,"percent_remaining":100},"premium_interactions":{"entitlement":300,"remaining":75,"percent_remaining":25.0,"unlimited":false}}}""");
        var service = new CopilotService(_dir, _dir, _ => throw new InvalidOperationException("not needed"), null, web);

        var limit = Assert.Single((await service.GetLimitsAsync())!.Limits);
        Assert.Equal(75, limit.Limit.Percent);
        Assert.Equal(AiLimit.Month, limit.Window);
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), limit.Limit.ResetsAt);
        var request = Assert.Single(web.Requests);
        Assert.Equal("api.github.com", request.RequestUri!.Host);
        Assert.Equal("mine", request.Headers.Authorization!.Parameter);
    }

    [Fact]
    public void Copilot_without_premium_requests_counts_chat() =>
        Assert.Equal(40, CopilotService.Parse(Json("""{"limited_user_reset_date":"2027-01-05","quota_snapshots":{"premium_interactions":{"entitlement":0,"percent_remaining":0},"chat":{"entitlement":50,"remaining":30}}}"""), _time.GetUtcNow())!.Limits[0].Limit.Percent, 3);

    [Fact]
    public async Task Cursor_reads_its_database_without_changing_it()
    {
        var token = Jwt(DateTimeOffset.UtcNow.AddDays(1));
        var path = Path.Combine(_dir, "state.vscdb");
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var c = db.CreateCommand();
            c.CommandText = "CREATE TABLE ItemTable (key TEXT UNIQUE ON CONFLICT REPLACE, value BLOB); INSERT INTO ItemTable VALUES ('cursorAuth/accessToken', $t)";
            c.Parameters.AddWithValue("$t", token);
            c.ExecuteNonQuery();
        }

        var before = File.ReadAllBytes(path);
        var web = new Web("""{"billingCycleEnd":"2027-01-14T00:00:00.000Z","membershipType":"pro","individualUsage":{"plan":{"used":840,"limit":2000,"totalPercentUsed":42.5}}}""");
        var limits = await new CursorService(path, null, web).GetLimitsAsync();

        Assert.Equal(42.5, limits!.Limits[0].Limit.Percent);
        Assert.Equal("pro", limits.Plan);
        var request = Assert.Single(web.Requests);
        Assert.Equal("cursor.com", request.RequestUri!.Host);
        Assert.Equal($"WorkosCursorSessionToken=user_1%3A%3A{token}", request.Headers.GetValues("Cookie").Single());
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Grok_prefers_the_plan_sign_in_and_skips_an_expired_one()
    {
        Write("auth.json", """{"https://accounts.x.ai/sign-in":{"key":"session"},"https://auth.x.ai::abc":{"key":"plan","expires_at":"2099-01-01T00:00:00Z"}}""");
        var web = new Web("""{"config":{"creditUsagePercent":12.5,"currentPeriod":{"start":"2026-12-28T00:00:00Z","end":"2027-01-04T00:00:00Z"},"subscriptionTier":"SuperGrok"}}""");
        var limits = await new GrokService(_dir, null, web).GetLimitsAsync();

        Assert.Equal((12.5, AiLimit.Week), (limits!.Limits[0].Limit.Percent, limits.Limits[0].Window!.Value));
        Assert.Equal("plan", Assert.Single(web.Requests).Headers.Authorization!.Parameter);

        Write("auth.json", """{"https://auth.x.ai::abc":{"key":"plan","expires_at":"2020-01-01T00:00:00Z"}}""");
        Assert.Null(await new GrokService(_dir, null, web).GetLimitsAsync());
        Assert.Single(web.Requests);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"rate_limit":7,"quota_snapshots":[],"individualUsage":{"plan":"x"},"config":{"creditUsagePercent":"12"}}""")]
    public void Unexpected_answers_mean_no_limits(string answer)
    {
        Assert.Null(ChatGptService.Parse(Json(answer), _time.GetUtcNow()));
        Assert.Null(CopilotService.Parse(Json(answer), _time.GetUtcNow()));
        Assert.Null(CursorService.Parse(Json(answer), _time.GetUtcNow()));
        Assert.Null(GrokService.Parse(Json(answer), _time.GetUtcNow()));
    }

    [Fact]
    public async Task Broken_files_and_a_refusing_server_are_not_errors()
    {
        Write("auth.json", "{ not json");
        Write("apps.json", "[]");
        var cursor = Write("state.vscdb", "not a database");
        Assert.Null(await new ChatGptService([_dir], null, _time, new Web("{}")).GetLimitsAsync());
        Assert.Null(await new GrokService(_dir, null, new Web("{}")).GetLimitsAsync());
        Assert.Null(await new CopilotService(_dir, _dir, _ => Task.FromResult<string?>(null), null, new Web("{}")).GetLimitsAsync());
        Assert.Null(await new CursorService(cursor, null, new Web("{}")).GetLimitsAsync());

        var refusing = new Web("no", HttpStatusCode.Forbidden);
        var copilot = new CopilotService(_dir, _dir, _ => Task.FromResult<string?>("t"), null, refusing);
        Assert.Null(await copilot.GetLimitsAsync());
        Assert.Null(await copilot.GetLimitsAsync());
        Assert.Single(refusing.Requests); // quiet for a while after a refusal
    }

    private sealed record Fake(string Id, bool IsFound) : IAiService
    {
        public string Name => Id;

        public ITokenUsageSource? History => null;

        public Task<AiLimits?> GetLimitsAsync(CancellationToken cancellationToken = default) => Task.FromResult<AiLimits?>(null);
    }

    [Theory]
    [InlineData(null, "b")]
    [InlineData("c", "c")]
    [InlineData("a", "b")] // picked once, but no longer on this PC
    public void The_picked_service_is_shown_while_it_is_there(string? picked, string shown) =>
        Assert.Equal(shown, AiServices.Choose([new Fake("a", false), new Fake("b", true), new Fake("c", true)], picked)!.Id);

    [Fact]
    public void Nothing_found_is_fine() => Assert.Null(AiServices.Choose([new Fake("a", false)], "a"));
}
