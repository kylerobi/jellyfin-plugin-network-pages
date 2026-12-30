using System.Collections.Concurrent;
using System.Text.Json;
using Jellyfin.Plugin.NetworkPages.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.NetworkPages.Services;

/// <summary>
/// The networks' logos from TMDB, looked up once through Seerr in the background and remembered. Only their addresses are kept:
/// the browser loads the pictures from TMDB, as it does posters.
/// </summary>
public class LogoSource
{
    private static readonly TimeSpan Fresh = TimeSpan.FromDays(30);
    private static readonly TimeSpan FreshWithout = TimeSpan.FromDays(2);
    /// <summary>Goes up when more places are searched, so that networks without a logo are looked up again.</summary>
    private const int Round = 1;

    private static readonly TimeSpan Retry = TimeSpan.FromMinutes(10);

    private readonly SeerrClient _seerr;
    private readonly NetworkList _networks;
    private readonly ILogger<LogoSource> _logger;
    private readonly Lazy<ConcurrentDictionary<string, Logo>> _logos;
    private DateTimeOffset _retryAt;
    private int _running;

    public LogoSource(SeerrClient seerr, NetworkList networks, ILogger<LogoSource> logger)
    {
        _seerr = seerr;
        _networks = networks;
        _logger = logger;
        _logos = new(Load);
    }

    private sealed record Logo(string? Url, DateTimeOffset At, bool Icon = false, int Round = 0);

    private static string StoreFile => Path.Combine(PageSource.Folder, "logos.json");

    /// <summary>A white version of the logo, or null.</summary>
    public string? Find(Network network) => _logos.Value.GetValueOrDefault(network.Key) is { Icon: false } logo ? logo.Url : null;

    /// <summary>The app icon in its own colours, for a network without a logo on TMDB, or null.</summary>
    public string? Icon(Network network) => _logos.Value.GetValueOrDefault(network.Key) is { Icon: true } logo ? logo.Url : null;

    /// <summary>Starts looking up what is missing or old. True while someone would see more logos by asking again shortly.</summary>
    public bool Update(IReadOnlyList<Network> networks, PluginConfiguration config)
    {
        if (!_seerr.IsSet(config))
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        var wanted = networks.Where(n => !(_logos.Value.TryGetValue(n.Key, out var known) && (known.Url is null ? known.Round == Round && now - known.At < FreshWithout : now - known.At < Fresh))).ToList();
        if (wanted.Count == 0 || now < _retryAt)
        {
            return false;
        }

        if (Interlocked.CompareExchange(ref _running, 1, 0) == 0)
        {
            _ = Task.Run(() => LookUpAsync(wanted, config));
        }

        return true;
    }

    private async Task LookUpAsync(List<Network> wanted, PluginConfiguration config)
    {
        var without = new ConcurrentBag<string>();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await Parallel.ForEachAsync(wanted, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = limit.Token }, async (network, ct) =>
            {
                var (url, icon, unsure) = await FindAsync(network, config, ct).ConfigureAwait(false);
                // When something went wrong on the way, there may be a logo after all: it is tried again after an hour.
                var at = url is null && unsure ? DateTimeOffset.UtcNow - FreshWithout + TimeSpan.FromHours(1) : DateTimeOffset.UtcNow;
                _logos.Value[network.Key] = new Logo(url, at, icon, Round);
                if (url is null && !unsure)
                {
                    without.Add(network.Name);
                }
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The names are shown meanwhile.
            _retryAt = DateTimeOffset.UtcNow + Retry;
            if (ex is ReadableException or OperationCanceledException)
            {
                _logger.LogWarning("Network Pages couldn't look up every logo: {Problem}", ex is ReadableException ? ex.Message : "It took too long.");
            }
            else
            {
                _logger.LogError(ex, "Network Pages couldn't look up the logos");
            }
        }
        finally
        {
            if (!without.IsEmpty)
            {
                _logger.LogInformation("Network Pages found no logo for {Networks}. You can upload one on the settings page.", string.Join(", ", without.Order(StringComparer.OrdinalIgnoreCase)));
            }

            Save();
            Volatile.Write(ref _running, 0);
        }
    }

    /// <summary>Looks in one place after the other: the network on TMDB, its shows, the streaming services' icons, and companies on TMDB.</summary>
    private async Task<(string? Url, bool Icon, bool Unsure)> FindAsync(Network network, PluginConfiguration config, CancellationToken ct)
    {
        var unsure = false;
        async Task<string?> Try(Func<Task<string?>> look)
        {
            try
            {
                return await look().ConfigureAwait(false);
            }
            catch (ReadableException ex) when (ex.Answer is 404 or 500)
            {
                // Seerr's answer for something TMDB doesn't have, and also for any trouble with TMDB.
                unsure = true;
                return null;
            }
        }

        foreach (var id in network.LogoIds)
        {
            if (await Try(() => _seerr.LogoAsync(config, id, ct)).ConfigureAwait(false) is { } logo)
            {
                return (logo, false, false);
            }
        }

        foreach (var show in _networks.SampleShows(network))
        {
            if (await Try(async () => (await _seerr.NetworkOfShowAsync(config, show, network.Names, ct).ConfigureAwait(false))?.Logo).ConfigureAwait(false) is { } logo)
            {
                return (logo, false, false);
            }
        }

        var known = KnownNetwork.ByKey(network.Key);
        foreach (var country in new[] { known?.Country ?? PageSource.Country(config), "US" }.Distinct())
        {
            if (await Try(() => _seerr.IconAsync(config, country, network.Names, ct)).ConfigureAwait(false) is { } icon)
            {
                return (icon, true, false);
            }
        }

        // The same name can be another company elsewhere.
        var company = await Try(() => _seerr.CompanyLogoAsync(config, network.Names, known is null ? null : known.Country ?? "US", ct)).ConfigureAwait(false);
        return (company, false, unsure);
    }

    private ConcurrentDictionary<string, Logo> Load()
    {
        try
        {
            if (File.Exists(StoreFile) && JsonSerializer.Deserialize<Dictionary<string, Logo>>(File.ReadAllText(StoreFile)) is { } known)
            {
                return new(known, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogDebug(ex, "Couldn't read the stored logos");
        }

        return new(StringComparer.OrdinalIgnoreCase);
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(PageSource.Folder);
            PrivateFile.Write(StoreFile, JsonSerializer.Serialize(_logos.Value));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Couldn't store the logos");
        }
    }
}
