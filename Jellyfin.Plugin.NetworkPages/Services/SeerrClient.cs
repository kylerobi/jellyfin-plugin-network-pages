using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.NetworkPages.Configuration;

namespace Jellyfin.Plugin.NetworkPages.Services;

/// <summary>Talks to Seerr (or Jellyseerr, its older name) with its API key: what TMDB knows about networks, and requests.</summary>
public class SeerrClient
{
    private const string Images = "https://image.tmdb.org/t/p/";

    private readonly IHttpClientFactory _httpFactory;
    private readonly SeerrSource _source;
    private readonly ConcurrentDictionary<string, (int? Id, DateTimeOffset Until)> _users = new();
    private readonly ConcurrentDictionary<string, (List<(int Id, string Name, string? Icon)> List, DateTimeOffset Until)> _providers = new();
    private readonly SemaphoreSlim _requestsLock = new(1, 1);
    private (string Address, DateTimeOffset Until, Dictionary<string, string> States) _requests = (string.Empty, default, new());

    public SeerrClient(IHttpClientFactory httpFactory, SeerrSource source)
    {
        _httpFactory = httpFactory;
        _source = source;
    }

    public bool IsSet(PluginConfiguration config)
    {
        var (url, key) = _source.Resolve(config);
        return !string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(key);
    }

    /// <summary>Checks the address and key. Returns the Seerr version.</summary>
    public async Task<string> TestAsync(PluginConfiguration config, CancellationToken ct)
    {
        using var client = Create(config);
        await GetAsync(client, "api/v1/auth/me", ct).ConfigureAwait(false);
        return Text((await GetAsync(client, "api/v1/settings/about", ct).ConfigureAwait(false))?["version"]) ?? "unknown";
    }

    /// <summary>TMDB's id of a streaming service in a country, by name. Null when it isn't there.</summary>
    public async Task<int?> ProviderAsync(PluginConfiguration config, string country, IReadOnlyList<string> names, CancellationToken ct)
    {
        var list = await ProvidersAsync(config, country, ct).ConfigureAwait(false);

        // In the order of the names given: "Apple TV+" before the "Apple TV" shop.
        foreach (var name in names)
        {
            var match = list.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (match.Id > 0)
            {
                return match.Id;
            }
        }

        return null;
    }

    private async Task<List<(int Id, string Name, string? Icon)>> ProvidersAsync(PluginConfiguration config, string country, CancellationToken ct)
    {
        var (url, _) = _source.Resolve(config);
        var key = $"{url}|{country}";
        if (!_providers.TryGetValue(key, out var known) || known.Until < DateTimeOffset.UtcNow)
        {
            using var client = Create(config);
            var list = await GetAsync(client, $"api/v1/watchproviders/tv?watchRegion={Uri.EscapeDataString(country)}", ct).ConfigureAwait(false) as JsonArray;
            known = ((list ?? new()).Select(p => (Id: Number(p?["id"]) ?? 0, Name: Text(p?["name"]) ?? string.Empty, Icon: Path(p?["logoPath"]))).Where(p => p.Id > 0).ToList(), DateTimeOffset.UtcNow.AddHours(24));
            _providers[key] = known;
        }

        return known.List;
    }

    /// <summary>The app icon of a streaming service with one of these names, in its own colours. Channels sold inside another service count too.</summary>
    public async Task<string?> IconAsync(PluginConfiguration config, string country, IReadOnlyList<string> names, CancellationToken ct)
    {
        var list = (await ProvidersAsync(config, country, ct).ConfigureAwait(false)).Where(p => p.Icon is not null).ToList();
        foreach (var name in names)
        {
            var found = list.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (found.Icon is null)
            {
                found = list.FirstOrDefault(p => InsideAnother.Any(shop => p.Name.Equals($"{name} {shop}", StringComparison.OrdinalIgnoreCase)));
            }

            if (found.Icon is not null)
            {
                return Images + "w300" + found.Icon;
            }
        }

        return null;
    }

    /// <summary>What a channel's name ends with when it's sold inside another service.</summary>
    private static readonly string[] InsideAnother = { "Amazon Channel", "Apple TV Channel", "Apple TV channel", "Roku Premium Channel" };

    /// <summary>The logo of a company on TMDB with exactly one of these names and from this country (null = any), in white. Many channels are listed there too.</summary>
    public async Task<string?> CompanyLogoAsync(PluginConfiguration config, IReadOnlyList<string> names, string? country, CancellationToken ct)
    {
        using var client = Create(config);
        foreach (var name in names.Take(4))
        {
            // Seerr passes TMDB's own answer on.
            var found = await GetAsync(client, $"api/v1/search/company?query={Uri.EscapeDataString(name)}&page=1", ct).ConfigureAwait(false);
            foreach (var company in found?["results"] as JsonArray ?? new())
            {
                if (name.Equals(Text(company?["name"]), StringComparison.OrdinalIgnoreCase)
                    && (country is null || country.Equals(Text(company!["origin_country"]), StringComparison.OrdinalIgnoreCase))
                    && Logo(company!["logo_path"]) is { } logo)
                {
                    return logo;
                }
            }
        }

        return null;
    }

    /// <summary>A network's TMDB id and logo, read from one of its shows.</summary>
    public async Task<(int Id, string? Logo)?> NetworkOfShowAsync(PluginConfiguration config, int show, IReadOnlyList<string> names, CancellationToken ct)
    {
        using var client = Create(config);
        var details = await GetAsync(client, $"api/v1/tv/{show}", ct).ConfigureAwait(false);
        foreach (var n in details?["networks"] as JsonArray ?? new())
        {
            if (Text(n?["name"]) is { } name && names.Contains(name, StringComparer.OrdinalIgnoreCase) && Number(n!["id"]) is { } id)
            {
                return (id, Logo(n["logoPath"]));
            }
        }

        return null;
    }

    /// <summary>A network's logo on TMDB, in white.</summary>
    public async Task<string?> LogoAsync(PluginConfiguration config, int network, CancellationToken ct)
    {
        using var client = Create(config);
        return Logo((await GetAsync(client, $"api/v1/network/{network}", ct).ConfigureAwait(false))?["logoPath"]);
    }

    /// <summary>A page of movies or shows of a streaming service (in a country) or a TV network, and how many pages there are.</summary>
    /// <param name="sort">"popular", "new" or "rated".</param>
    /// <param name="genres">TMDB genre ids, "|" between alternatives.</param>
    public async Task<(List<Title> Titles, int Pages)> DiscoverAsync(PluginConfiguration config, string type, int? provider, int? network, string country, DateOnly? from, CancellationToken ct, string? genres = null, string sort = "popular", int number = 1)
    {
        var movies = type == "movie";
        var date = movies ? "primaryReleaseDate" : "firstAirDate";
        var order = sort switch
        {
            "new" => movies ? "primary_release_date.desc" : "first_air_date.desc",
            "rated" => "vote_average.desc",
            _ => "popularity.desc"
        };
        var query = new List<string> { $"page={number}", $"sortBy={order}" };
        if (provider is { } p)
        {
            query.Add($"watchProviders={p}");
            query.Add($"watchRegion={Uri.EscapeDataString(country)}");
        }
        else
        {
            query.Add($"network={network}");
        }

        if (genres is not null)
        {
            query.Add($"genre={Uri.EscapeDataString(genres)}");
        }

        if (sort == "rated")
        {
            // A handful of votes can put anything on top.
            query.Add("voteCountGte=100");
        }

        if (from is { } since)
        {
            query.Add($"{date}Gte={since:yyyy-MM-dd}");
        }

        if (from is not null || sort == "new")
        {
            query.Add($"{date}Lte={PageSource.Today:yyyy-MM-dd}");
        }

        using var client = Create(config);
        var page = await GetAsync(client, $"api/v1/discover/{(movies ? "movies" : "tv")}?{string.Join('&', query)}", ct).ConfigureAwait(false);
        return ((page?["results"] as JsonArray ?? new()).Select(r => ReadTitle(r, type)).OfType<Title>().ToList(), Number(page?["totalPages"]) ?? 1);
    }

    /// <summary>One movie or show, with its seasons and how far a request for it is.</summary>
    public async Task<JsonObject> DetailsAsync(PluginConfiguration config, Guid user, string type, int id, CancellationToken ct)
    {
        using var client = Create(config);
        var seerrUser = await FindUserAsync(client, user, ct).ConfigureAwait(false);
        var d = await GetAsync(client, $"api/v1/{type}/{id}", ct, seerrUser).ConfigureAwait(false);
        var title = ReadTitle(d, type) ?? throw new ReadableException("Seerr doesn't know this title.", 404);
        var media = d?["mediaInfo"];
        var result = JsonSerializer.SerializeToNode(title)!.AsObject();
        result["state"] = State(Number(media?["status"]));
        result["canRequest"] = seerrUser is not null;
        result["genres"] = new JsonArray((d?["genres"] as JsonArray ?? new()).Select(g => (JsonNode?)Text(g?["name"])).Where(g => g is not null).ToArray());
        result["runtime"] = Number(d?["runtime"]);
        if (type == "tv")
        {
            result["seasons"] = Seasons(d!, media);
        }

        return result;
    }

    /// <summary>
    /// Sends a request to Seerr in the person's own name, so Seerr applies their permissions, limits and approval rules.
    /// </summary>
    public async Task<string> RequestAsync(PluginConfiguration config, Guid user, string type, int id, IReadOnlyList<int> seasons, CancellationToken ct)
    {
        using var client = Create(config);
        // Never without a user: Seerr would then make the request as its owner.
        var seerrUser = await FindUserAsync(client, user, ct).ConfigureAwait(false)
            ?? throw new ReadableException("You don't have a Seerr account yet, so you can't request titles. Ask your administrator to add you.", 403);
        var body = new JsonObject { ["mediaType"] = type, ["mediaId"] = id };
        if (type == "tv")
        {
            body["seasons"] = new JsonArray(seasons.Select(s => (JsonNode)s).ToArray());
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, "api/v1/request") { Content = JsonContent.Create(body) };

        // Gives the body a length: some proxies in front of Seerr refuse one without.
        await message.Content.LoadIntoBufferAsync(ct).ConfigureAwait(false);
        message.Headers.Add("X-API-User", seerrUser.ToString(CultureInfo.InvariantCulture));
        using var response = await SendAsync(client, message, ct).ConfigureAwait(false);
        switch (response.StatusCode)
        {
            case HttpStatusCode.Created or HttpStatusCode.OK:
                break;
            case HttpStatusCode.Accepted:
                throw new ReadableException("Those seasons were already requested.", 409);
            case HttpStatusCode.Conflict:
                throw new ReadableException("This was already requested.", 409);
            case HttpStatusCode.Forbidden:
                var reason = await MessageAsync(response, ct).ConfigureAwait(false);
                throw new ReadableException(
                    reason.Contains("quota", StringComparison.OrdinalIgnoreCase) ? "You've used all your requests for now."
                    : reason.Contains("blocklist", StringComparison.OrdinalIgnoreCase) || reason.Contains("blacklist", StringComparison.OrdinalIgnoreCase) ? "This title can't be requested."
                    : "Your Seerr account isn't allowed to request this.",
                    403);
            default:
                throw new ReadableException($"Seerr couldn't take the request (it answered {(int)response.StatusCode}).");
        }

        var made = await ReadAsync(response, ct).ConfigureAwait(false);
        // 1 = waiting for approval, 2 = approved.
        var state = Number(made?["status"]) == 1 ? "pending" : "processing";
        await _requestsLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _requests = _requests with { Until = default };
        }
        finally
        {
            _requestsLock.Release();
        }

        return state;
    }

    /// <summary>Titles that are requested but not (fully) here yet, as "tv:123" and their state. Read at most once a minute.</summary>
    public async Task<IReadOnlyDictionary<string, string>> RequestedAsync(PluginConfiguration config, CancellationToken ct)
    {
        var (address, _) = _source.Resolve(config);
        await _requestsLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_requests.Address == address && _requests.Until > DateTimeOffset.UtcNow)
            {
                return _requests.States;
            }

            var states = new Dictionary<string, string>();
            try
            {
                using var client = Create(config);
                client.Timeout = TimeSpan.FromSeconds(8);
                const int Take = 100;
                for (var skip = 0; skip < 1000; skip += Take)
                {
                    var page = await GetAsync(client, $"api/v1/request?take={Take}&skip={skip}&filter=unavailable&sort=added", ct).ConfigureAwait(false);
                    var results = page?["results"] as JsonArray ?? new();
                    foreach (var r in results)
                    {
                        var media = r?["media"];
                        if (Number(media?["tmdbId"]) is { } id && State(Number(media?["status"])) is { } state)
                        {
                            states.TryAdd($"{Text(r!["type"])}:{id}", state);
                        }
                    }

                    if (results.Count < Take)
                    {
                        break;
                    }
                }
            }
            catch (ReadableException) when (_requests.Address == address)
            {
                // Keep showing what was known; tried again in a minute.
                states = _requests.States;
            }
            catch (ReadableException)
            {
            }

            _requests = (address, DateTimeOffset.UtcNow.AddMinutes(1), states);
            return states;
        }
        finally
        {
            _requestsLock.Release();
        }
    }

    private static JsonArray Seasons(JsonNode show, JsonNode? media)
    {
        var states = new Dictionary<int, string>();
        foreach (var s in media?["seasons"] as JsonArray ?? new())
        {
            if (Number(s?["seasonNumber"]) is { } n && State(Number(s!["status"])) is { } state)
            {
                states[n] = state;
            }
        }

        foreach (var request in media?["requests"] as JsonArray ?? new())
        {
            // 3 = declined, 5 = completed: these don't stand in the way of a new request.
            if (Number(request?["status"]) is 3 or 5 || request?["is4k"]?.ToString() == "true")
            {
                continue;
            }

            foreach (var s in request?["seasons"] as JsonArray ?? new())
            {
                if (Number(s?["seasonNumber"]) is { } n && Number(s!["status"]) is not 3)
                {
                    states.TryAdd(n, Number(request!["status"]) == 1 ? "pending" : "processing");
                }
            }
        }

        var seasons = new JsonArray();
        foreach (var s in show["seasons"] as JsonArray ?? new())
        {
            // Specials can't be requested by default, and a season without episodes hasn't been announced properly.
            if (Number(s?["seasonNumber"]) is not ({ } n and > 0) || Number(s!["episodeCount"]) is null or 0)
            {
                continue;
            }

            seasons.Add(new JsonObject
            {
                ["number"] = n,
                ["name"] = Text(s["name"]) ?? $"Season {n}",
                ["episodes"] = Number(s["episodeCount"]),
                ["year"] = Year(Text(s["airDate"])),
                ["state"] = states.GetValueOrDefault(n)
            });
        }

        return seasons;
    }

    private static string? State(int? status) => status switch
    {
        2 => "pending",
        3 => "processing",
        4 => "partial",
        5 => "available",
        6 => "blocked",
        _ => null
    };

    private static Title? ReadTitle(JsonNode? r, string type)
    {
        var id = Number(r?["id"]);
        var name = Text(r?["title"]) ?? Text(r?["name"]);
        if (id is not > 0 || string.IsNullOrWhiteSpace(name) || r!["adult"]?.ToString() == "true")
        {
            return null;
        }

        var date = Text(r["releaseDate"]) ?? Text(r["firstAirDate"]);
        return new Title(
            type,
            id.Value,
            name,
            Year(date),
            Text(r["overview"]) ?? string.Empty,
            Image(r["posterPath"], "w342"),
            Image(r["backdropPath"], "w1280"),
            r["voteAverage"] is JsonValue v && v.TryGetValue<double>(out var rating) && rating > 0 ? Math.Round(rating, 1) : null,
            null,
            string.IsNullOrEmpty(date) ? null : date)
        {
            Genres = (r["genreIds"] as JsonArray)?.Select(Number).OfType<int>().Select(g => g.ToString(CultureInfo.InvariantCulture)).ToArray()
        };
    }

    /// <summary>TMDB can recolour logos. This is the white Seerr itself uses, and the only one asked for: browsers make it dark where needed.</summary>
    private static string? Logo(JsonNode? path)
        => Path(path) is { } p
            ? Images + "w780_filter(duotone,ffffff,bababa)" + (p.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? p[..^4] + ".png" : p)
            : null;

    /// <summary>A picture's path on TMDB, if it looks like one.</summary>
    private static string? Path(JsonNode? path)
        => Text(path) is { Length: > 1 } p && p[0] == '/' && p.Skip(1).All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') ? p : null;

    private static string? Image(JsonNode? path, string size)
        => Text(path) is { Length: > 1 } p && p[0] == '/' ? Images + size + p : null;

    private static int? Year(string? date)
        => date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? y : null;

    private static int? Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private async Task<int?> FindUserAsync(HttpClient client, Guid jellyfinUser, CancellationToken ct)
    {
        var key = $"{client.BaseAddress}|{jellyfinUser:N}";
        if (_users.TryGetValue(key, out var known) && known.Until > DateTimeOffset.UtcNow)
        {
            return known.Id;
        }

        int? found = null;
        for (var skip = 0; skip < 5000 && found is null; skip += 100)
        {
            var results = (await GetAsync(client, $"api/v1/user?take=100&skip={skip}", ct).ConfigureAwait(false))?["results"] as JsonArray ?? new();
            foreach (var u in results)
            {
                if (Guid.TryParse(Text(u?["jellyfinUserId"]), out var id) && id == jellyfinUser)
                {
                    found = Number(u!["id"]);
                    break;
                }
            }

            if (results.Count < 100)
            {
                break;
            }
        }

        // Someone without a Seerr account is looked for again sooner, in case they get one.
        _users[key] = (found, DateTimeOffset.UtcNow.AddMinutes(found is null ? 1 : 10));
        return found;
    }

    private HttpClient Create(PluginConfiguration config)
    {
        var (url, key) = _source.Resolve(config);
        return ApiClient.Create(_httpFactory, "Seerr", url, "X-Api-Key", key);
    }

    private static async Task<JsonNode?> GetAsync(HttpClient client, string path, CancellationToken ct, int? asUser = null)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, path);
        if (asUser is { } user)
        {
            message.Headers.Add("X-API-User", user.ToString(CultureInfo.InvariantCulture));
        }

        using var response = await SendAsync(client, message, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new ReadableException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Seerr refused the API key.",
                HttpStatusCode.NotFound => "Seerr wasn't found at that address, or doesn't know this title.",
                _ => $"Seerr answered {(int)response.StatusCode}."
            }, answer: (int)response.StatusCode);
        }

        return await ReadAsync(response, ct).ConfigureAwait(false);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage message, CancellationToken ct)
        => ApiClient.SendAsync(client, "Seerr", message, ct);

    private static Task<JsonNode?> ReadAsync(HttpResponseMessage response, CancellationToken ct)
        => ApiClient.ReadAsync(response, "Seerr", ct);

    private static async Task<string> MessageAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return Text((await ReadAsync(response, ct).ConfigureAwait(false))?["message"]) ?? string.Empty;
        }
        catch (ReadableException)
        {
            return string.Empty;
        }
    }
}
