using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.NetworkPages.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.NetworkPages.Services;

/// <summary>
/// The Streaming Availability API (Movie of the Night): what a platform added, and its own top list.
/// Keys from its own site start answering at api.movieofthenight.com. Counts its requests, because plans have a monthly limit.
/// </summary>
public class StreamingApi
{
    private const string Name = "Streaming Availability";

    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger<StreamingApi> _logger;
    private readonly object _lock = new();
    private Usage? _usage;

    public StreamingApi(IHttpClientFactory httpFactory, ILogger<StreamingApi> logger)
    {
        _httpFactory = httpFactory;
        _logger = logger;
    }

    private sealed record Usage(string Month, int Count);

    private static string Address => Environment.GetEnvironmentVariable("NETWORKPAGES_TEST_STREAMING_URL") is { Length: > 0 } test ? test : "https://api.movieofthenight.com/v4";

    private static string UsageFile => Path.Combine(PageSource.Folder, "streaming-usage.json");

    private static string Month => DateTime.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static bool IsSet(PluginConfiguration config) => !string.IsNullOrWhiteSpace(config.StreamingApiKey);

    /// <summary>Requests made this calendar month.</summary>
    public int UsedThisMonth
    {
        get
        {
            lock (_lock)
            {
                return Current().Count;
            }
        }
    }

    /// <summary>Checks the key with one request, and says how many services the country has.</summary>
    public async Task<int> TestAsync(PluginConfiguration config, CancellationToken ct)
    {
        var country = await GetAsync(config, $"countries/{Country(config)}", ct).ConfigureAwait(false);
        return (country?["services"] as JsonArray)?.Count ?? 0;
    }

    /// <summary>What the platform added lately: new titles, and new seasons of shows it already had. Newest first.</summary>
    public async Task<List<Title>> NewAsync(PluginConfiguration config, string service, CancellationToken ct)
        => (await AddedAsync(config, service, null, 1, 1, ct).ConfigureAwait(false)).Titles;

    /// <summary>
    /// The same further back (the API knows 31 days), 25 changes per request. Not complete when it failed after the first answers.
    /// </summary>
    public async Task<(List<Title> Titles, bool Complete)> AddedAsync(PluginConfiguration config, string service, DateTimeOffset? since, int titlePages, int seasonPages, CancellationToken ct)
    {
        var found = new List<(long At, Title Title)>();
        var from = since is { } s ? $"&from={s.ToUnixTimeSeconds()}" : string.Empty;
        var complete = true;
        foreach (var (item, pages) in new[] { ("show", titlePages), ("season", seasonPages) })
        {
            string? cursor = null;
            for (var n = 0; n < pages; n++)
            {
                JsonNode? page;
                try
                {
                    page = await GetAsync(config, $"changes?country={Country(config)}&catalogs={service}&change_type=new&item_type={item}&order_direction=desc{from}{(cursor is null ? string.Empty : "&cursor=" + Uri.EscapeDataString(cursor))}", ct).ConfigureAwait(false);
                }
                catch (ReadableException) when (n > 0)
                {
                    complete = false;
                    break;
                }

                Read(page, item, found);
                cursor = page?["hasMore"] is JsonValue more && more.TryGetValue<bool>(out var yes) && yes ? Text(page["nextCursor"]) : null;
                if (string.IsNullOrEmpty(cursor))
                {
                    break;
                }
            }
        }

        // A new show also comes with its first season: one card for both.
        return (found.OrderByDescending(f => f.At).Select(f => f.Title).DistinctBy(t => (t.Type, t.Id)).ToList(), complete);
    }

    /// <summary>Whether so many extra requests still leave the rest of the month enough for the pages themselves.</summary>
    public bool CanSpare(PluginConfiguration config, int requests)
    {
        var now = DateTime.UtcNow;
        return config.StreamingMonthlyLimit <= 0
            || UsedThisMonth + requests <= (double)config.StreamingMonthlyLimit * now.Day / DateTime.DaysInMonth(now.Year, now.Month);
    }

    private static void Read(JsonNode? page, string item, List<(long At, Title Title)> found)
    {
        var shows = page?["shows"] as JsonObject;
        foreach (var change in page?["changes"] as JsonArray ?? new())
        {
            var id = Text(change?["showId"]);
            if (id is null || ReadTitle(shows?[id]) is not { } title)
            {
                continue;
            }

            var at = change!["timestamp"] is JsonValue v && v.TryGetValue<long>(out var t) ? t : 0;
            var season = change["season"] is JsonValue s && s.TryGetValue<int>(out var n) ? n : 0;
            found.Add((at, title with
            {
                Note = item == "season" && season > 1 ? $"Season {season}" : null,
                Date = at > 0 ? DateTimeOffset.FromUnixTimeSeconds(at).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null
            }));
        }
    }

    /// <summary>The platform's own top list, movies and shows in turn. Empty for services without one.</summary>
    public async Task<List<Title>> TopAsync(PluginConfiguration config, string service, CancellationToken ct)
    {
        var list = await GetAsync(config, $"shows/top?country={Country(config)}&service={service.Split('.')[0]}", ct).ConfigureAwait(false);
        var titles = (list as JsonArray ?? new()).Select(ReadTitle).OfType<Title>().DistinctBy(t => (t.Type, t.Id)).ToList();
        return PageSource.InTurn(titles.Where(t => t.Type == "tv"), titles.Where(t => t.Type == "movie"));
    }

    private static string Country(PluginConfiguration config) => PageSource.Country(config).ToLowerInvariant();

    private async Task<JsonNode?> GetAsync(PluginConfiguration config, string path, CancellationToken ct)
    {
        using var client = ApiClient.Create(_httpFactory, Name, Address, "X-API-Key", config.StreamingApiKey);
        lock (_lock)
        {
            var usage = Current();
            if (config.StreamingMonthlyLimit > 0 && usage.Count >= config.StreamingMonthlyLimit)
            {
                throw new ReadableException("This month's Streaming Availability requests are used up.", 429);
            }

            _usage = usage with { Count = usage.Count + 1 };
            try
            {
                PrivateFile.Write(UsageFile, JsonSerializer.Serialize(_usage));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "Couldn't save the request count");
            }
        }

        using var message = new HttpRequestMessage(HttpMethod.Get, path);
        using var response = await ApiClient.SendAsync(client, Name, message, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new ReadableException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Streaming Availability refused the key.",
                HttpStatusCode.TooManyRequests => "Streaming Availability's request limit is reached.",
                _ => $"Streaming Availability answered {(int)response.StatusCode}."
            });
        }

        return await ApiClient.ReadAsync(response, Name, ct).ConfigureAwait(false);
    }

    private Usage Current()
    {
        if (_usage is null)
        {
            try
            {
                Directory.CreateDirectory(PageSource.Folder);
                _usage = File.Exists(UsageFile) ? JsonSerializer.Deserialize<Usage>(File.ReadAllText(UsageFile)) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                _logger.LogDebug(ex, "Couldn't read the request count");
            }
        }

        if (_usage is null || _usage.Month != Month)
        {
            _usage = new Usage(Month, 0);
        }

        return _usage;
    }

    private static Title? ReadTitle(JsonNode? show)
    {
        // "tv/1396" or "movie/238"
        var parts = (Text(show?["tmdbId"]) ?? string.Empty).Split('/');
        var name = Text(show?["title"]);
        if (parts.Length != 2 || parts[0] is not ("tv" or "movie") || string.IsNullOrWhiteSpace(name)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
        {
            return null;
        }

        var images = show!["imageSet"];
        return new Title(
            parts[0],
            id,
            name,
            Number(show["releaseYear"]) ?? Number(show["firstAirYear"]),
            Text(show["overview"]) ?? string.Empty,
            Image(images?["verticalPoster"], "w360", "w240", "w480"),
            Image(images?["horizontalBackdrop"], "w1440", "w1080", "w720"),
            Number(show["rating"]) is > 0 and var rating ? rating / 10.0 : null,
            null,
            null)
        {
            Genres = (show["genres"] as JsonArray)?.Select(g => Text(g?["id"])).OfType<string>().ToArray()
        };
    }

    private static string? Image(JsonNode? sizes, params string[] wanted)
        => wanted.Select(w => Text(sizes?[w])).FirstOrDefault(u => u is not null && u.StartsWith("https://", StringComparison.Ordinal));

    private static int? Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
