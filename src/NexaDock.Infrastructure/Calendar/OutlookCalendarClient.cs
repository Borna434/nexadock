using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Calendar;
using static NexaDock.Infrastructure.Calendar.GoogleCalendarClient;

namespace NexaDock.Infrastructure.Calendar;

/// <summary>
/// Outlook calendars through Microsoft Graph, with the user's own app registration (a public
/// client: no secret). Sign-in is OAuth 2.0 with PKCE and a loopback redirect to
/// <c>http://localhost</c>, which Microsoft accepts on any port for desktop apps. Read-only:
/// <c>Calendars.Read</c>. The refresh token is kept encrypted for this Windows user.
/// </summary>
public sealed class OutlookCalendarClient : IOutlookCalendarService
{
    private const string Authority = "https://login.microsoftonline.com/common/oauth2/v2.0";
    private const string Scope = "offline_access User.Read Calendars.Read";
    private const string Graph = "https://graph.microsoft.com/v1.0";

    private const string ClientIdKey = "outlook.clientId";
    private const string RefreshTokenKey = "outlook.refreshToken";
    private const string EmailKey = "outlook.email";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    private readonly IKeyValueStore _store;
    private readonly ILogger<OutlookCalendarClient> _logger;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _accessToken;
    private DateTimeOffset _accessTokenExpires;

    public OutlookCalendarClient(IKeyValueStore store, ILogger<OutlookCalendarClient> logger)
    {
        _store = store;
        _logger = logger;
    }

    public bool HasClient => !string.IsNullOrEmpty(ClientId);

    public string? ClientId => _store.Get(ClientIdKey);

    private string? RefreshToken => Unprotect(_store.Get(RefreshTokenKey));

    public bool IsSignedIn => !string.IsNullOrEmpty(RefreshToken);

    public string? AccountEmail => _store.Get(EmailKey);

    /// <summary>An app registration's client ID is a GUID.</summary>
    public static bool IsValidClientId(string? text) => Guid.TryParse(text?.Trim(), out _);

    public void SetClient(string clientId) => _store.Set(ClientIdKey, clientId.Trim());

    public void ClearClient() => _store.Set(ClientIdKey, null);

    public async Task SignInAsync(Action<string> openBrowser, CancellationToken cancellationToken)
    {
        var clientId = ClientId ?? throw new InvalidOperationException("No app registration.");
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));

        // "localhost" may resolve to IPv4 or IPv6: listen on both loopbacks, same port.
        using var v4 = new TcpListener(IPAddress.Loopback, 0);
        v4.Start();
        var port = ((IPEndPoint)v4.LocalEndpoint).Port;
        var listeners = new List<TcpListener> { v4 };
        TcpListener? v6 = null;
        try
        {
            v6 = new TcpListener(IPAddress.IPv6Loopback, port);
            v6.Start();
            listeners.Add(v6);
        }
        catch (SocketException)
        {
            v6 = null; // no IPv6 here: the browser will use 127.0.0.1
        }

        try
        {
            var redirect = $"http://localhost:{port}/";
            var url = Authority + "/authorize"
                + "?client_id=" + Uri.EscapeDataString(clientId)
                + "&response_type=code"
                + "&redirect_uri=" + Uri.EscapeDataString(redirect)
                + "&response_mode=query"
                + "&scope=" + Uri.EscapeDataString(Scope)
                + "&code_challenge=" + challenge
                + "&code_challenge_method=S256"
                + "&prompt=select_account"
                + "&state=" + state;
            openBrowser(url);

            var query = await ReceiveRedirectAsync(listeners, "Outlook", cancellationToken).ConfigureAwait(false);
            if (query.TryGetValue("error", out var error))
            {
                throw new InvalidOperationException(error == "access_denied" ? "denied"
                    : query.TryGetValue("error_description", out var d) ? $"{error}: {d}" : error);
            }

            if (!query.TryGetValue("state", out var returned) || returned != state || !query.TryGetValue("code", out var code))
            {
                throw new InvalidOperationException("invalid response");
            }

            using var response = await Http.PostAsync(Authority + "/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["scope"] = Scope,
                ["code"] = code,
                ["code_verifier"] = verifier,
                ["redirect_uri"] = redirect,
                ["grant_type"] = "authorization_code",
            }), cancellationToken).ConfigureAwait(false);

            var json = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || Str(json, "refresh_token") is not { } refresh)
            {
                throw new InvalidOperationException(ErrorOf(json) ?? $"HTTP {(int)response.StatusCode}");
            }

            _store.Set(RefreshTokenKey, Protect(refresh));
            StoreAccessToken(json);
            _logger.LogInformation("Signed in to Outlook calendars.");

            try
            {
                var me = await GetJsonAsync(Graph + "/me?$select=mail,userPrincipalName", cancellationToken).ConfigureAwait(false);
                _store.Set(EmailKey, Str(me, "mail") ?? Str(me, "userPrincipalName"));
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning("Could not read the Microsoft account after sign-in: {Error}", ex.Message);
            }
        }
        finally
        {
            v6?.Stop();
        }
    }

    public Task SignOutAsync()
    {
        // Microsoft has no token revocation endpoint for this flow; forgetting the token ends access
        // from this PC, and the user can remove the app at account.microsoft.com/privacy/app-access.
        _store.Set(RefreshTokenKey, null);
        _store.Set(EmailKey, null);
        _accessToken = null;
        _logger.LogInformation("Signed out of Outlook calendars.");
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<GoogleCalendarInfo>> GetCalendarsAsync(CancellationToken cancellationToken)
    {
        var result = new List<GoogleCalendarInfo>();
        string? url = Graph + "/me/calendars?$select=id,name,hexColor,color,isDefaultCalendar&$top=100";
        var pages = 0;
        while (url is not null && pages++ < 5)
        {
            var json = await GetJsonAsync(url, cancellationToken).ConfigureAwait(false);
            foreach (var item in Values(json))
            {
                if (Str(item, "id") is not { } id)
                {
                    continue;
                }

                var primary = Bool(item, "isDefaultCalendar");
                result.Add(new GoogleCalendarInfo(id, Str(item, "name") ?? "Outlook", ColorOf(item), ShownInGoogle: primary, primary));
            }

            url = Str(json, "@odata.nextLink");
        }

        return result.OrderByDescending(c => c.IsPrimary).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<IReadOnlyList<CalendarEvent>> GetEventsAsync(GoogleCalendarInfo calendar, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var result = new List<CalendarEvent>();
        string? url = Graph + "/me/calendars/" + Uri.EscapeDataString(calendar.Id) + "/calendarView"
            + "?startDateTime=" + Uri.EscapeDataString(from.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))
            + "&endDateTime=" + Uri.EscapeDataString(to.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))
            + "&$select=id,subject,start,end,isAllDay,isCancelled,location&$top=250";
        var pages = 0;
        while (url is not null && pages++ < 8)
        {
            var json = await GetJsonAsync(url, cancellationToken).ConfigureAwait(false);
            foreach (var item in Values(json))
            {
                if (ToEvent(item, calendar) is { } e)
                {
                    result.Add(e);
                }
            }

            url = Str(json, "@odata.nextLink");
        }

        return result;
    }

    /// <summary>
    /// Maps one Graph event. Times come in UTC (the "outlook.timezone" preference); all-day events
    /// are moved to local midnight like the other calendars.
    /// </summary>
    public static CalendarEvent? ToEvent(JsonElement item, GoogleCalendarInfo calendar)
    {
        if (Bool(item, "isCancelled")
            || !item.TryGetProperty("start", out var start)
            || !item.TryGetProperty("end", out var end)
            || !TryTime(start, out var s)
            || !TryTime(end, out var e))
        {
            return null;
        }

        var allDay = Bool(item, "isAllDay");
        if (allDay)
        {
            s = LocalMidnightOf(s);
            e = LocalMidnightOf(e);
        }

        var title = Str(item, "subject");
        var location = item.TryGetProperty("location", out var loc) ? Str(loc, "displayName") : null;
        return new CalendarEvent(
            "o:" + calendar.Id + "|" + (Str(item, "id") ?? title) + "|" + s.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            string.IsNullOrWhiteSpace(title) ? "(no title)" : title.Trim(),
            s.ToLocalTime(),
            e < s ? s.ToLocalTime() : e.ToLocalTime(),
            allDay,
            string.IsNullOrWhiteSpace(location) ? null : location.Trim(),
            calendar.Name,
            calendar.ColorHex);
    }

    /// <summary>Graph sends <c>{"dateTime":"2026-12-08T09:00:00.0000000","timeZone":"UTC"}</c>.</summary>
    private static bool TryTime(JsonElement e, out DateTimeOffset value)
    {
        value = default;
        if (Str(e, "dateTime") is not { } text
            || !DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt))
        {
            return false;
        }

        value = new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc));
        return true;
    }

    /// <summary>An all-day event's date (it arrives as midnight UTC) at local midnight.</summary>
    private static DateTimeOffset LocalMidnightOf(DateTimeOffset utcMidnight)
    {
        var local = DateOnly.FromDateTime(utcMidnight.UtcDateTime).ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }

    /// <summary>The calendar's own colour, or Outlook's preset colour name mapped to its hue.</summary>
    private static string ColorOf(JsonElement item)
    {
        if (Str(item, "hexColor") is { Length: 7 } hex && hex[0] == '#')
        {
            return hex;
        }

        return Str(item, "color") switch
        {
            "lightBlue" => "#4F9FE8",
            "lightGreen" => "#5EB85E",
            "lightOrange" => "#F0913A",
            "lightGray" => "#9AA0A6",
            "lightYellow" => "#E8C33A",
            "lightTeal" => "#3BB3B0",
            "lightPink" => "#E86FA6",
            "lightBrown" => "#B08560",
            "lightRed" => "#E5534B",
            _ => "#0F6CBD",
        };
    }

    private static IEnumerable<JsonElement> Values(JsonElement json) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray()
            : [];

    private async Task<JsonElement> GetJsonAsync(string url, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var token = await GetAccessTokenAsync(forceRefresh: attempt > 0, cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("Prefer", "outlook.timezone=\"UTC\"");
            using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                continue;
            }

            var json = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(ErrorOf(json) ?? $"HTTP {(int)response.StatusCode}");
            }

            return json;
        }

        throw new HttpRequestException("HTTP 401");
    }

    private async Task<string> GetAccessTokenAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        await _tokenLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!forceRefresh && _accessToken is not null && DateTimeOffset.UtcNow < _accessTokenExpires)
            {
                return _accessToken;
            }

            var refresh = RefreshToken ?? throw new GoogleSignInExpiredException("not signed in");
            using var response = await Http.PostAsync(Authority + "/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = ClientId ?? string.Empty,
                ["scope"] = Scope,
                ["refresh_token"] = refresh,
                ["grant_type"] = "refresh_token",
            }), cancellationToken).ConfigureAwait(false);
            var json = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var error = ErrorOf(json) ?? $"HTTP {(int)response.StatusCode}";
                if (Str(json, "error") is "invalid_grant" or "unauthorized_client" or "invalid_client")
                {
                    _store.Set(RefreshTokenKey, null);
                    _accessToken = null;
                    throw new GoogleSignInExpiredException(error);
                }

                throw new HttpRequestException(error);
            }

            // Microsoft rotates refresh tokens: keep the newest one.
            if (Str(json, "refresh_token") is { } rotated)
            {
                _store.Set(RefreshTokenKey, Protect(rotated));
            }

            StoreAccessToken(json);
            return _accessToken!;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private void StoreAccessToken(JsonElement json)
    {
        _accessToken = Str(json, "access_token");
        var seconds = json.TryGetProperty("expires_in", out var exp) && exp.TryGetInt32(out var v) ? v : 3600;
        _accessTokenExpires = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, seconds - 60));
    }
}
