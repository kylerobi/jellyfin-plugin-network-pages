using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.NetworkPages.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.NetworkPages.Services;

/// <summary>
/// The new, featured and popular titles of each network, the same for everyone. Kept on disk, so a page opens at once: an old
/// answer is shown while a newer one is fetched, and stays when a service can't be reached.
/// </summary>
public class PageSource
{
    /// <summary>How far a category can be browsed, in pages of up to 40 titles.</summary>
    public const int MaxPages = 50;

    private const int RowLength = 24;

    private const int BrowsedPages = 1000;

    /// <summary>Requests one network costs each time it is refreshed from the Streaming Availability API.</summary>
    private const int RequestsPerRefresh = 3;

    /// <summary>How many titles the page of a section gets at a time.</summary>
    private const int SectionPage = 40;

    /// <summary>Requests for a month of new titles: pages of titles and of new seasons.</summary>
    private const int AddedTitlePages = 4, AddedSeasonPages = 2;

    private static readonly TimeSpan Retry = TimeSpan.FromMinutes(10);

    /// <summary>Longer when the Streaming Availability API answered and only something else failed, to spare its monthly requests.</summary>
    private static readonly TimeSpan RetryAfterStreaming = TimeSpan.FromHours(6);

    private readonly SeerrClient _seerr;
    private readonly StreamingApi _streaming;
    private readonly NetworkList _networks;
    private readonly ILogger<PageSource> _logger;
    private readonly ConcurrentDictionary<string, Lazy<Task<PageRows>>> _running = new();
    private readonly ConcurrentDictionary<string, PageRows> _pages = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _retryAt = new();
    private readonly ConcurrentDictionary<string, (int? Provider, int? Tmdb, DateTimeOffset Until)> _sources = new();
    private readonly ConcurrentDictionary<string, (Lazy<Task<(List<Title> Titles, bool More)>> Page, DateTimeOffset Until)> _browsed = new();

    private readonly ConcurrentDictionary<string, AddedTitles> _added = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<AddedTitles?>>> _adding = new();

    /// <summary>1 while the titles of all networks are being fetched.</summary>
    private int _gathering;

    public PageSource(SeerrClient seerr, StreamingApi streaming, NetworkList networks, ILogger<PageSource> logger)
    {
        _seerr = seerr;
        _streaming = streaming;
        _networks = networks;
        _logger = logger;
    }

    public static string Folder => Path.Combine(Path.GetDirectoryName(Plugin.Instance!.ConfigurationFilePath)!, "NetworkPages");

    private static string CacheFolder => Path.Combine(Folder, "cache");

    public static string Country(PluginConfiguration config)
        => config.Country?.Trim() is { Length: 2 } c && c.All(char.IsAsciiLetter) ? c.ToUpperInvariant() : "US";

    /// <summary>The date where the server is. In UTC, tomorrow's titles would already count as out in the evening in America.</summary>
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    /// <summary>
    /// Whether a title for the New row is out. The services are asked for that, but also list announced titles; one without a date
    /// isn't known to be out.
    /// </summary>
    internal static bool IsOut(Title title)
        => DateOnly.TryParseExact(title.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            && date <= Today && !(title.Year > Today.Year);

    /// <summary>First of one, first of the other, second of one, and so on.</summary>
    public static List<Title> InTurn(IEnumerable<Title> one, IEnumerable<Title> other)
    {
        var a = one.ToList();
        var b = other.ToList();
        var mixed = new List<Title>();
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            if (i < a.Count)
            {
                mixed.Add(a[i]);
            }

            if (i < b.Count)
            {
                mixed.Add(b[i]);
            }
        }

        return mixed;
    }

    /// <summary>
    /// How long rows from the Streaming Availability API are kept: a day, or longer when that many networks would use up the plan.
    /// </summary>
    public static TimeSpan StreamingLifetime(PluginConfiguration config, int streamingNetworks)
    {
        var limit = config.StreamingMonthlyLimit;
        return TimeSpan.FromDays(limit <= 0 ? 1 : Math.Max(1, Math.Ceiling(streamingNetworks * RequestsPerRefresh * 31 / (limit * 0.95))));
    }

    /// <summary>A network's rows. Waits only when there is nothing to show yet.</summary>
    public async Task<PageRows> GetAsync(Network network, int streamingNetworks, PluginConfiguration config, CancellationToken ct)
    {
        var (known, fetch) = Look(network, streamingNetworks, config);
        if (fetch is null)
        {
            return known ?? new PageRows();
        }

        var running = fetch();
        return known ?? await running.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>What there is of a network, and how to get it anew when that is due.</summary>
    private (PageRows? Known, Func<Task<PageRows>>? Fetch) Look(Network network, int streamingNetworks, PluginConfiguration config)
    {
        var streaming = network.Service is not null && StreamingApi.IsSet(config);
        var seerr = _seerr.IsSet(config);
        if (!streaming && !seerr)
        {
            return (null, null);
        }

        var key = $"{network.Key}|{Country(config)}|{(streaming ? "s" : string.Empty)}{(seerr ? "t" : string.Empty)}|genres";
        var known = _pages.GetValueOrDefault(key) ?? Load<PageRows>(key);
        var lifetime = streaming ? StreamingLifetime(config, streamingNetworks) : TimeSpan.FromHours(12);
        var failedLately = _retryAt.TryGetValue(key, out var at) && DateTimeOffset.UtcNow < at;
        if (known is not null && (failedLately || DateTimeOffset.UtcNow - known.At < lifetime))
        {
            _pages.TryAdd(key, known);
            return (known, null);
        }

        if (failedLately)
        {
            return (null, null);
        }

        // One fetch per network at a time, however many people open the page. It isn't tied to any one of them.
        return (known, () => _running.GetOrAdd(key, _ => new Lazy<Task<PageRows>>(() => Task.Run(() => FetchAsync(key, network, streaming, seerr, known, config)))).Value);
    }

    /// <summary>
    /// The rows of many networks, for the top of the page with all of them. Networks that weren't opened lately are fetched in the
    /// background, a few at a time. Waits a moment for that only while there are fewer than "enough" networks to show.
    /// </summary>
    /// <returns>The rows there are, by network, and whether more are on their way.</returns>
    public async Task<(Dictionary<string, PageRows> Rows, bool More)> AllAsync(IReadOnlyList<Network> networks, int enough, PluginConfiguration config, CancellationToken ct)
    {
        var streamingNetworks = networks.Count(n => n.Service is not null);
        Dictionary<string, PageRows> Known() => networks.Select(n => (n.Key, Look(n, streamingNetworks, config).Known))
            .Where(n => n.Known?.Featured.Count > 0).ToDictionary(n => n.Key, n => n.Known!);

        var due = networks.Any(n => Look(n, streamingNetworks, config).Fetch is not null);
        if (due && Interlocked.CompareExchange(ref _gathering, 1, 0) == 0)
        {
            _ = Task.Run(() => GatherAsync(networks, streamingNetworks, config), CancellationToken.None);
        }

        var rows = Known();
        for (var waited = 0; rows.Count < enough && Volatile.Read(ref _gathering) == 1 && waited < 16 && !ct.IsCancellationRequested; waited++)
        {
            // Leaving the page in the meantime is nothing to report.
            await Task.Delay(250, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            rows = Known();
        }

        return (rows, Volatile.Read(ref _gathering) == 1);
    }

    private async Task GatherAsync(IReadOnlyList<Network> networks, int streamingNetworks, PluginConfiguration config)
    {
        try
        {
            await Parallel.ForEachAsync(networks, new ParallelOptions { MaxDegreeOfParallelism = 3 }, async (network, _) =>
            {
                // Someone who opens a network's own page comes first when the month's requests are getting few.
                if (network.Service is not null && StreamingApi.IsSet(config) && !_streaming.CanSpare(config, RequestsPerRefresh))
                {
                    return;
                }

                if (Look(network, streamingNetworks, config).Fetch is { } fetch)
                {
                    await fetch().ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Network Pages couldn't get the titles of all networks");
        }
        finally
        {
            Volatile.Write(ref _gathering, 0);
        }
    }

    /// <summary>
    /// Titles from many networks, one of each: in turn one of the first ten networks and one of the others. Every day it's the turn of
    /// other networks and other titles, so that all of them come by.
    /// </summary>
    /// <param name="usable">Whether someone may see a title.</param>
    public static List<(string Network, Title Title)> Mix(IReadOnlyList<string> networks, IReadOnlyDictionary<string, List<Title>> featured, Func<Title, bool> usable, int day, int count = 10)
    {
        const int First = 10;
        var there = networks.Where(n => featured.TryGetValue(n, out var titles) && titles.Any(usable)).ToList();
        // With every round of the networks, the next title of each.
        IEnumerable<(string Network, int Round)> Turned(List<string> list, int step) => list.Select((_, i) =>
        {
            var place = ((long)day * Math.Min(step, list.Count)) + i;
            return (list[(int)(place % list.Count)], (int)(place / list.Count));
        });
        var order = new Queue<(string Network, int Round)>[] { new(Turned(there.Take(First).ToList(), count / 2)), new(Turned(there.Skip(First).ToList(), count / 2)) };
        var seen = new HashSet<(string, int)>();
        var chosen = new List<(string, Title)>();
        for (var turn = 0; chosen.Count < count && order.Any(q => q.Count > 0); turn++)
        {
            if (!order[turn % 2].TryDequeue(out var next))
            {
                continue;
            }

            var (network, round) = next;
            var titles = featured[network].Where(usable).ToList();
            if (Enumerable.Range(0, titles.Count).Select(i => titles[(round + i) % titles.Count]).FirstOrDefault(t => seen.Add((t.Type, t.Id))) is { } title)
            {
                chosen.Add((network, title));
            }
        }

        return chosen;
    }

    /// <summary>Forgets every stored page, so each is fetched again when it is next opened.</summary>
    public void Clear()
    {
        _pages.Clear();
        _retryAt.Clear();
        _sources.Clear();
        _browsed.Clear();
        _added.Clear();
        if (Directory.Exists(CacheFolder))
        {
            foreach (var file in Directory.EnumerateFiles(CacheFolder, "*.json"))
            {
                File.Delete(file);
            }
        }
    }

    private async Task<PageRows> FetchAsync(string key, Network network, bool streaming, bool seerr, PageRows? known, PluginConfiguration config)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            var rows = new PageRows { At = DateTimeOffset.UtcNow };
            var problems = new List<string>();
            if (streaming)
            {
                await Try(async () => (rows.New, rows.NewSource) = (await _streaming.NewAsync(config, network.Service!, limit.Token).ConfigureAwait(false), "streaming")).ConfigureAwait(false);
                await Try(async () => (rows.Popular, rows.PopularSource) = (await _streaming.TopAsync(config, network.Service!, limit.Token).ConfigureAwait(false), "streaming")).ConfigureAwait(false);
            }

            if (seerr && (rows.New.Count == 0 || rows.Popular.Count == 0))
            {
                await Try(() => AddFromSeerrAsync(rows, network, config, limit.Token)).ConfigureAwait(false);
            }

            if (problems.Count > 0)
            {
                var usedStreaming = rows.NewSource == "streaming" || rows.PopularSource == "streaming";
                _retryAt[key] = DateTimeOffset.UtcNow + (usedStreaming ? RetryAfterStreaming : Retry);
                // Not a finished page: fetched again once the wait is over.
                rows.At = default;
                _logger.LogWarning("Network Pages couldn't read everything for {Network}: {Problems}", network.Name, string.Join(" ", problems.Distinct()));
                if (known is not null)
                {
                    // Yesterday's rows are better than a half-empty page.
                    rows.New = rows.New.Count > 0 ? rows.New : known.New;
                    rows.Popular = rows.Popular.Count > 0 ? rows.Popular : known.Popular;
                    (rows.NewSource, rows.PopularSource) = (rows.NewSource == "none" ? known.NewSource : rows.NewSource, rows.PopularSource == "none" ? known.PopularSource : rows.PopularSource);
                }
            }

            rows.New = rows.New.Where(t => t.Poster is not null && IsOut(t)).Take(RowLength).ToList();
            rows.Popular = rows.Popular.Where(t => t.Poster is not null).Take(RowLength).ToList();
            rows.Featured = Featured(rows);
            _pages[key] = rows;
            if (problems.Count == 0)
            {
                _retryAt.TryRemove(key, out _);
                Save(key, rows);
            }

            return rows;

            async Task Try(Func<Task> step)
            {
                try
                {
                    await step().ConfigureAwait(false);
                }
                catch (ReadableException ex)
                {
                    problems.Add(ex.Message);
                }
                catch (OperationCanceledException)
                {
                    problems.Add("It took too long.");
                }
            }
        }
        catch (Exception ex)
        {
            _retryAt[key] = DateTimeOffset.UtcNow + Retry;
            _logger.LogError(ex, "Network Pages couldn't put the page of {Network} together", network.Name);
            return known ?? new PageRows();
        }
        finally
        {
            _running.TryRemove(key, out _);
        }
    }

    /// <summary>
    /// How Seerr finds a network's titles: as a streaming service in the country, or as a TV network on TMDB. Both null when it can't.
    /// </summary>
    public async Task<(int? Provider, int? Tmdb)> SourceAsync(Network network, PluginConfiguration config, CancellationToken ct)
    {
        var country = Country(config);
        var key = $"{network.Key}|{country}|{string.Join('|', network.Names)}";
        if (_sources.TryGetValue(key, out var known) && known.Until > DateTimeOffset.UtcNow)
        {
            return (known.Provider, known.Tmdb);
        }

        var provider = await _seerr.ProviderAsync(config, country, network.Names, ct).ConfigureAwait(false);
        var tmdb = network.TmdbNetwork;
        if (provider is null && tmdb is null)
        {
            foreach (var show in _networks.SampleShows(network))
            {
                tmdb = (await _seerr.NetworkOfShowAsync(config, show, network.Names, ct).ConfigureAwait(false))?.Id;
                if (tmdb is not null)
                {
                    break;
                }
            }
        }

        _sources[key] = (provider, tmdb, DateTimeOffset.UtcNow.AddHours(12));
        return (provider, tmdb);
    }

    /// <summary>
    /// What a platform added in about the last month, newest first, whether or not it's on the page of the network. The month is
    /// fetched when someone first asks, and after that only what is newer.
    /// </summary>
    public async Task<List<Title>> AddedAsync(Network network, int streamingNetworks, PluginConfiguration config, CancellationToken ct)
    {
        // The row is refreshed more often, so it may have newer ones.
        var row = await GetAsync(network, streamingNetworks, config, ct).ConfigureAwait(false);
        var newest = row.NewSource == "streaming" ? row.New : new List<Title>();
        if (network.Service is null || !StreamingApi.IsSet(config))
        {
            return newest;
        }

        var key = $"{network.Key}|{Country(config)}|added";
        var known = _added.GetValueOrDefault(key) ?? Load<AddedTitles>(key);
        if (known is not null)
        {
            _added.TryAdd(key, known);
        }

        var failedLately = _retryAt.TryGetValue(key, out var at) && DateTimeOffset.UtcNow < at;
        if (!failedLately && (known is null || DateTimeOffset.UtcNow - known.At >= StreamingLifetime(config, streamingNetworks)))
        {
            var fetch = _adding.GetOrAdd(key, _ => new Lazy<Task<AddedTitles?>>(() => Task.Run(() => FetchAddedAsync(key, network, known, config)))).Value;
            known ??= await fetch.WaitAsync(ct).ConfigureAwait(false);
        }

        return newest.Concat(known?.Titles ?? new())
            .Where(t => t.Poster is not null && IsOut(t))
            .OrderByDescending(t => t.Date, StringComparer.Ordinal)
            .DistinctBy(t => (t.Type, t.Id))
            .ToList();
    }

    private async Task<AddedTitles?> FetchAddedAsync(string key, Network network, AddedTitles? known, PluginConfiguration config)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            if (!_streaming.CanSpare(config, known is null ? AddedTitlePages + AddedSeasonPages : 2))
            {
                _retryAt[key] = DateTimeOffset.UtcNow + RetryAfterStreaming;
                return known;
            }

            // A day of overlap, because the API lists some titles a little late.
            var month = DateTimeOffset.UtcNow.AddDays(-30);
            var since = known?.At.AddDays(-1);
            var (titles, complete) = await _streaming.AddedAsync(config, network.Service!, since > month ? since : null, AddedTitlePages, AddedSeasonPages, limit.Token).ConfigureAwait(false);
            var oldest = Today.AddDays(-31).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var added = new AddedTitles
            {
                At = DateTimeOffset.UtcNow,
                Titles = titles.Concat(known?.Titles ?? new()).DistinctBy(t => (t.Type, t.Id)).Where(t => string.CompareOrdinal(t.Date, oldest) >= 0).ToList()
            };
            _added[key] = added;
            Save(key, added);
            if (!complete)
            {
                _logger.LogInformation("Network Pages got only part of what {Network} added", network.Name);
            }

            return added;
        }
        catch (Exception ex)
        {
            _retryAt[key] = DateTimeOffset.UtcNow + RetryAfterStreaming;
            _logger.LogWarning("Network Pages couldn't read what {Network} added: {Problem}", network.Name, ex is ReadableException ? ex.Message : ex is OperationCanceledException ? "It took too long." : ex.ToString());
            return known;
        }
        finally
        {
            _adding.TryRemove(key, out _);
        }
    }

    /// <summary>The ones someone asked for. By rating only when asked: otherwise they stay in the list's own order.</summary>
    public static List<Title> Filter(IEnumerable<Title> titles, SectionFilter filter)
    {
        var since = filter.Since?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var left = titles.Where(t => (filter.Type is null || t.Type == filter.Type)
            && (since is null || string.CompareOrdinal(t.Date, since) >= 0)
            && (filter.Category is null || filter.Category.Has(t)));
        return (filter.Sort == "rated" ? left.OrderByDescending(t => t.Rating ?? 0) : left).ToList();
    }

    /// <summary>One of the pages a list is cut into, and whether there are more.</summary>
    public static (List<Title> Titles, bool More) Cut(List<Title> all, int number)
        => (all.Skip((number - 1) * SectionPage).Take(SectionPage).ToList(), all.Count > number * SectionPage);

    /// <summary>One page of a network's titles in a category, and whether there are more. The same for everyone, so kept for a while.</summary>
    public Task<(List<Title> Titles, bool More)> BrowseAsync(Network network, Category category, string sort, int number, PluginConfiguration config, CancellationToken ct)
        => BrowseAsync(network, new SectionFilter(null, category, 0, sort), number, config, ct);

    /// <summary>The same for any choice of titles. The number of days counts from their release.</summary>
    public async Task<(List<Title> Titles, bool More)> BrowseAsync(Network network, SectionFilter filter, int number, PluginConfiguration config, CancellationToken ct)
    {
        var key = $"{network.Key}|{Country(config)}|{filter.Type}|{filter.Category?.Key}|{filter.Days}|{filter.Sort}|{number}";
        if (_browsed.TryGetValue(key, out var known) && known.Until > DateTimeOffset.UtcNow)
        {
            return await known.Page.Value.WaitAsync(ct).ConfigureAwait(false);
        }

        if (_browsed.Count >= BrowsedPages)
        {
            foreach (var old in _browsed.OrderBy(b => b.Value.Until).Take(BrowsedPages / 4).ToList())
            {
                _browsed.TryRemove(old.Key, out _);
            }
        }

        // One fetch however many people ask, not tied to any one of them.
        var made = (Page: new Lazy<Task<(List<Title> Titles, bool More)>>(() => Task.Run(() => FetchTitlesAsync(network, filter, number, config))), Until: DateTimeOffset.UtcNow.AddHours(6));
        var entry = _browsed.AddOrUpdate(key, made, (_, there) => there.Until > DateTimeOffset.UtcNow ? there : made);
        try
        {
            return await entry.Page.Value.WaitAsync(ct).ConfigureAwait(false);
        }
        catch when (entry.Page.Value.IsFaulted || entry.Page.Value.IsCanceled)
        {
            _browsed.TryRemove(new(key, entry));
            throw;
        }
    }

    private async Task<(List<Title> Titles, bool More)> FetchTitlesAsync(Network network, SectionFilter filter, int number, PluginConfiguration config)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        try
        {
            var (provider, tmdb) = await SourceAsync(network, config, limit.Token).ConfigureAwait(false);
            async Task<(List<Title> Titles, int Pages)> Of(string type, string? genres)
                => (filter.Type is not null && filter.Type != type) || (filter.Category is not null && genres is null) || (provider is null && (tmdb is null || type == "movie"))
                    ? (new List<Title>(), 0)
                    : await _seerr.DiscoverAsync(config, type, provider, tmdb, Country(config), filter.Since, limit.Token, genres, filter.Sort, number).ConfigureAwait(false);

            var shows = Of("tv", filter.Category?.Shows);
            var movies = Of("movie", filter.Category?.Movies);
            await Task.WhenAll(shows, movies).ConfigureAwait(false);
            var (s, m) = (shows.Result, movies.Result);
            var titles = filter.Sort switch
            {
                "new" => s.Titles.Concat(m.Titles).Where(IsOut).OrderByDescending(t => t.Date, StringComparer.Ordinal).ToList(),
                "rated" => s.Titles.Concat(m.Titles).OrderByDescending(t => t.Rating).ToList(),
                _ => InTurn(s.Titles, m.Titles).Where(t => filter.Days == 0 || IsOut(t)).ToList()
            };
            return (titles.Where(t => t.Poster is not null).ToList(), number < MaxPages && (number < s.Pages || number < m.Pages));
        }
        catch (OperationCanceledException)
        {
            throw new ReadableException("Seerr took too long to answer.");
        }
    }

    /// <summary>Fills the rows that are still empty with TMDB's release dates and popularity.</summary>
    private async Task AddFromSeerrAsync(PageRows rows, Network network, PluginConfiguration config, CancellationToken ct)
    {
        var country = Country(config);
        var (provider, tmdb) = await SourceAsync(network, config, ct).ConfigureAwait(false);
        if (provider is null && tmdb is null)
        {
            return;
        }

        // A TV network only has shows; a streaming service has both.
        async Task<List<Title>> Both(DateOnly? from)
        {
            var (shows, _) = await _seerr.DiscoverAsync(config, "tv", provider, tmdb, country, from, ct).ConfigureAwait(false);
            var movies = provider is null ? new List<Title>() : (await _seerr.DiscoverAsync(config, "movie", provider, null, country, from, ct).ConfigureAwait(false)).Titles;
            return InTurn(shows, movies);
        }

        if (rows.Popular.Count == 0)
        {
            rows.Popular = await Both(null).ConfigureAwait(false);
            rows.PopularSource = "tmdb";
        }

        if (rows.New.Count == 0)
        {
            var today = Today;
            var recent = await Both(today.AddDays(-90)).ConfigureAwait(false);
            if (recent.Count < 10)
            {
                recent = await Both(today.AddDays(-540)).ConfigureAwait(false);
            }

            // The best known of the recent ones, then the newest of those first.
            rows.New = recent.Take(RowLength).OrderByDescending(t => t.Date, StringComparer.Ordinal).ToList();
            rows.NewSource = "tmdb";
        }
    }

    /// <summary>
    /// No platform publishes what it puts on its front page, so these are its biggest current titles: popular ones from the
    /// last two years first, then the rest.
    /// </summary>
    public static List<Title> Featured(PageRows rows, int count = 6)
    {
        var recent = DateTime.UtcNow.Year - 1;
        var withPicture = rows.Popular.Concat(rows.New).Where(t => t.Backdrop is not null).DistinctBy(t => (t.Type, t.Id)).ToList();
        return withPicture.Where(t => t.Year >= recent).Concat(withPicture.Where(t => !(t.Year >= recent))).Take(count).ToList();
    }

    private static string FileFor(string key)
        => Path.Combine(CacheFolder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24] + ".json");

    private T? Load<T>(string key)
        where T : class
    {
        try
        {
            var file = FileFor(key);
            return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogDebug(ex, "Couldn't read a stored network page");
        }

        return null;
    }

    private void Save<T>(string key, T rows)
    {
        try
        {
            Directory.CreateDirectory(CacheFolder);
            PrivateFile.Write(FileFor(key), JsonSerializer.Serialize(rows));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Couldn't store a network page");
        }
    }
}
