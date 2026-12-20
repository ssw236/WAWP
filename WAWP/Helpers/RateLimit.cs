using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using RestSharp;

namespace WAWP.Helpers;

// Whether Riot has said WAWP is asking too often (HTTP 429), and until when. Riot limits each
// kind of request on its own: it can refuse RR history while ranks and match history still
// load. So only the kind it refused waits, the match view says which, and it loads after.
public static class RateLimit
{
    // Until when each kind of request waits, by Kind.
    private static readonly ConcurrentDictionary<string, DateTime> Paused = new();

    // The kind of a request to Riot's servers. For player data: its path, with player and match
    // IDs left out, e.g. "mmr/v1/players/*/competitiveupdates". For agent select and the match
    // being played: the whole service, "pregame" or "core-game", which is watched every few
    // seconds. Null for any other request; those are never held.
    public static string Kind(string url)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return null;
        var path = uri.AbsolutePath.Trim('/');
        if (uri.Host.StartsWith("pd.", StringComparison.OrdinalIgnoreCase))
            return Ids.Replace(path, "*").ToLowerInvariant();
        if (uri.Host.StartsWith("glz-", StringComparison.OrdinalIgnoreCase))
        {
            var service = path.Split('/')[0].ToLowerInvariant();
            return service is "pregame" or "core-game" ? service : null;
        }
        return null;
    }

    private static readonly Regex Ids =
        new("[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", RegexOptions.IgnoreCase);

    private static bool Waits(DateTime until) => DateTime.UtcNow < until;

    public static bool Active => Paused.Values.Any(Waits);

    // When the last kind that waits can be asked for again.
    public static DateTime Until => Paused.Values.DefaultIfEmpty(DateTime.MinValue).Max();

    public static int SecondsLeft =>
        Active ? (int)Math.Ceiling((Until - DateTime.UtcNow).TotalSeconds) : 0;

    // What waits, as the match view says it: "RR history", "ranks"... or, if several kinds
    // wait, null.
    public static string Waiting
    {
        get
        {
            var kinds = Paused.Where(p => Waits(p.Value)).Select(p => Describe(p.Key)).Distinct().ToList();
            return kinds.Count == 1 ? kinds[0] : null;
        }
    }

    public static string Describe(string kind) =>
        kind switch
        {
            null => "requests",
            "pregame" => "agent select",
            "core-game" => "the match",
            _ when kind.EndsWith("/competitiveupdates") => "RR history",
            _ when kind.StartsWith("mmr/v1/players") => "ranks",
            _ when kind.StartsWith("mmr/v1/leaderboards") => "leaderboards",
            _ when kind.StartsWith("match-history") => "match history",
            _ when kind.StartsWith("match-details") => "match details",
            _ when kind.StartsWith("name-service") => "names",
            _ => "requests"
        };

    // While Riot limits a kind of request, WAWP doesn't send more of it: asking anyway gets
    // refused, and can keep Riot limiting WAWP for longer.
    public static bool Holds(string url) =>
        Kind(url) is { } kind && Paused.TryGetValue(kind, out var until) && Waits(until);

    // What a held request gets instead of Riot's answer: the same refusal, without asking.
    public static RestResponse Held(RestRequest request) =>
        new(request)
        {
            StatusCode = HttpStatusCode.TooManyRequests,
            ResponseStatus = ResponseStatus.Completed,
            IsSuccessStatusCode = false,
            ErrorMessage = "Not sent: Riot is limiting requests"
        };

    // Takes note of the response to a request to url: if Riot refused it for asking too often,
    // that kind of request waits as long as Riot asks (Retry-After, at most 5 minutes) or a
    // minute. Returns whether Riot refused it.
    public static bool Note(RestResponse response, string url)
    {
        if (response?.StatusCode != HttpStatusCode.TooManyRequests)
            return false;
        var header = response.Headers?.FirstOrDefault(
            h => string.Equals(h.Name, "Retry-After", StringComparison.OrdinalIgnoreCase)
        );
        var wait =
            int.TryParse(header?.Value?.ToString(), out var seconds) && seconds > 0
                ? TimeSpan.FromSeconds(Math.Min(seconds, 300))
                : TimeSpan.FromSeconds(60);
        var kind = Kind(url) ?? "other";
        var until = DateTime.UtcNow + wait;
        var waitedAlready = Paused.TryGetValue(kind, out var before) && Waits(before);
        Paused.AddOrUpdate(kind, until, (_, old) => until > old ? until : old);
        // Requests already on their way are refused too; the first refusal says it.
        if (!waitedAlready)
            Constants.Log?.Warning(
                "Riot is limiting {Kind} requests; waiting {Seconds}s",
                Describe(kind),
                wait.TotalSeconds
            );
        return true;
    }
}
