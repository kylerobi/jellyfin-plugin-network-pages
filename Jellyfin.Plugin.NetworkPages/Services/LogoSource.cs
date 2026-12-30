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

    private sealed record Logo(string? Url, DateTimeOffset At);

    private static string StoreFile => Path.Combine(PageSource.Folder, "logos.json");

    /// <summary>A white version of the logo, or null.</summary>
    public string? Find(Network network) => _logos.Value.GetValueOrDefault(network.Key)?.Url;

    /// <summary>Starts looking up what is missing or old. True while someone would see more logos by asking again shortly.</summary>
    public bool Update(IReadOnlyList<Network> networks, PluginConfiguration config)
    {
        if (!_seerr.IsSet(config))
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        var wanted = networks.Where(n => !(_logos.Value.TryGetValue(n.Key, out var known) && now - known.At < (known.Url is null ? FreshWithout : Fresh))).ToList();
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
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await Parallel.ForEachAsync(wanted, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = limit.Token }, async (network, ct) =>
            {
                var logo = network.TmdbNetwork is { } id
                    ? await _seerr.LogoAsync(config, id, ct).ConfigureAwait(false)
                    : await FromShowsAsync(network, config, ct).ConfigureAwait(false);
                _logos.Value[network.Key] = new Logo(logo, DateTimeOffset.UtcNow);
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
            Save();
            Volatile.Write(ref _running, 0);
        }
    }

    private async Task<string?> FromShowsAsync(Network network, PluginConfiguration config, CancellationToken ct)
    {
        foreach (var show in _networks.SampleShows(network))
        {
            if (await _seerr.NetworkOfShowAsync(config, show, network.Names, ct).ConfigureAwait(false) is { } found)
            {
                return found.Logo;
            }
        }

        return null;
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
