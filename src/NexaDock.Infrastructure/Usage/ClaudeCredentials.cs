using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NexaDock.Infrastructure.Usage;

/// <summary>
/// The Claude sign-in Claude Code keeps in <c>.credentials.json</c> (<c>claudeAiOauth</c>). When the
/// access token has expired it is refreshed the way Claude Code does it, and the new tokens are
/// written back into the same file, so Claude Code keeps working with them too. Every other entry
/// in the file is left exactly as it was. Tokens are only ever sent to Anthropic.
/// </summary>
public static class ClaudeCredentials
{
    public const string TokenUrl = "https://platform.claude.com/v1/oauth/token";
    public const string ClientId = "9d1c250a-e61b-44d9-88ed-5944d1962f5e";

    /// <summary>Refresh a little before the token runs out, so a request never carries a dead one.</summary>
    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(5);

    /// <summary>The file holding a Claude sign-in, or null when no config folder has one.</summary>
    public static string? FindFile()
    {
        foreach (var dir in ClaudeLogReader.DefaultRoots().Select(p => Path.GetDirectoryName(p)!).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var path = Path.Combine(dir, ".credentials.json");
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject root && root["claudeAiOauth"] is JsonObject)
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>A usable access token: the stored one, or a refreshed one when it has expired (or <paramref name="force"/>).</summary>
    public static async Task<string?> GetAccessTokenAsync(HttpClient http, bool force, CancellationToken cancellationToken)
    {
        var path = FindFile();
        if (path is null)
        {
            return null;
        }

        var root = JsonNode.Parse(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false))!.AsObject();
        var oauth = root["claudeAiOauth"]!.AsObject();
        var access = (string?)oauth["accessToken"];
        var expires = oauth["expiresAt"] is JsonValue e && e.TryGetValue<long>(out var ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : (DateTimeOffset?)null;

        if (!force && !string.IsNullOrWhiteSpace(access) && (expires is null || expires - DateTimeOffset.UtcNow > Margin))
        {
            return access;
        }

        var refresh = (string?)oauth["refreshToken"];
        if (string.IsNullOrWhiteSpace(refresh))
        {
            return null;
        }

        var scopes = oauth["scopes"] is JsonArray a ? string.Join(' ', a.Select(s => (string?)s).Where(s => !string.IsNullOrEmpty(s))) : null;
        var body = new JsonObject
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refresh,
            ["client_id"] = ClientId,
        };
        if (!string.IsNullOrEmpty(scopes))
        {
            body["scope"] = scopes;
        }

        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(TokenUrl, content, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Claude sign-in refresh failed: HTTP {(int)response.StatusCode}");
        }

        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false))!.AsObject();
        return await StoreAsync(path, root, refresh, json, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Puts a token response into the file as it is now, not as it was before the request: Claude Code
    /// may have written it in between. Returns the access token to use.
    /// </summary>
    /// <param name="before">The content read before the request, used only when the file stays unreadable.</param>
    internal static async Task<string?> StoreAsync(
        string path, JsonObject before, string usedRefreshToken, JsonObject response, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var root = await ReadAgainAsync(path, cancellationToken).ConfigureAwait(false) ?? before;
        if (root["claudeAiOauth"] is not JsonObject oauth)
        {
            return (string?)response["access_token"]; // signed out meanwhile: do not sign in again behind the user's back
        }

        if ((string?)oauth["refreshToken"] != usedRefreshToken)
        {
            return (string?)oauth["accessToken"]; // Claude Code signed in or refreshed meanwhile: its tokens are the newer ones
        }

        Apply(oauth, response, now);
        await WriteAsync(path, root, cancellationToken).ConfigureAwait(false);
        return (string?)oauth["accessToken"];
    }

    /// <summary>The file's content; an empty object when it is gone, null when it cannot be read even after a few tries.</summary>
    private static async Task<JsonObject?> ReadAgainAsync(string path, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (JsonNode.Parse(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)) is JsonObject root)
                {
                    return root;
                }
            }
            catch (FileNotFoundException)
            {
                return [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Being written right now: try again in a moment.
            }

            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>Copies a token response into the stored sign-in (pure, for tests).</summary>
    public static void Apply(JsonObject oauth, JsonObject response, DateTimeOffset now)
    {
        oauth["accessToken"] = (string?)response["access_token"] ?? throw new JsonException("No access_token in refresh response.");
        if ((string?)response["refresh_token"] is { Length: > 0 } newRefresh)
        {
            oauth["refreshToken"] = newRefresh;
        }

        if (response["expires_in"] is JsonValue ei && ei.TryGetValue<double>(out var seconds))
        {
            oauth["expiresAt"] = (now + TimeSpan.FromSeconds(seconds)).ToUnixTimeMilliseconds();
        }

        if (response["refresh_token_expires_in"] is JsonValue ri && ri.TryGetValue<double>(out var refreshSeconds))
        {
            oauth["refreshTokenExpiresAt"] = (now + TimeSpan.FromSeconds(refreshSeconds)).ToUnixTimeMilliseconds();
        }

        if ((string?)response["scope"] is { Length: > 0 } scope)
        {
            oauth["scopes"] = new JsonArray(scope.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => (JsonNode?)s).ToArray());
        }
    }

    /// <summary>Writes through a temporary file, so the sign-in is never left half-written.</summary>
    private static async Task WriteAsync(string path, JsonObject root, CancellationToken cancellationToken)
    {
        var temp = path + ".nexadock.tmp";
        await File.WriteAllTextAsync(temp, root.ToJsonString(), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        File.Move(temp, path, overwrite: true);
    }
}
