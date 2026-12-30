using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.NetworkPages.Configuration;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;

namespace Jellyfin.Plugin.NetworkPages.Services;

/// <summary>A network as someone sees it: built-in facts, the administrator's changes, and what their library has.</summary>
public record Network(
    string Key,
    string Name,
    string Colour,
    string? Logo,
    string Show,
    int Shows,
    int Movies,
    IReadOnlyList<Guid> StudioIds,
    IReadOnlyList<string> Names,
    string? Service,
    int? TmdbNetwork,
    bool Visible)
{
    /// <summary>Ids on TMDB that may have its logo, best first.</summary>
    public IEnumerable<int> LogoIds => (TmdbNetwork is { } id ? new[] { id } : Array.Empty<int>()).Concat(KnownNetwork.ByKey(Key)?.LogoIds ?? Array.Empty<int>());
}

/// <summary>Puts the list of networks together.</summary>
public partial class NetworkList
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(2);

    private readonly ILibraryManager _library;
    private readonly SeerrClient _seerr;
    private readonly ConcurrentDictionary<Guid, (DateTimeOffset At, List<Studio> Studios)> _studios = new();

    public NetworkList(ILibraryManager library, SeerrClient seerr)
    {
        _library = library;
        _seerr = seerr;
    }

    private sealed record Studio(Guid Id, string Name, int Shows, int Movies, string? Logo);

    /// <summary>Networks with a page, in order. Counts only what this person may see.</summary>
    public List<Network> ForUser(User user, PluginConfiguration config) => All(user, config).Where(n => n.Visible).ToList();

    /// <summary>Every network the library or the plugin knows, in the administrator's order.</summary>
    public List<Network> All(User user, PluginConfiguration config)
    {
        var settings = new Dictionary<string, NetworkSetting>(StringComparer.OrdinalIgnoreCase);
        var owner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in config.Networks ?? new())
        {
            if (string.IsNullOrWhiteSpace(s.Key) || !settings.TryAdd(s.Key.Trim(), s))
            {
                continue;
            }

            foreach (var other in SplitNames(s.AlsoNamed))
            {
                owner.TryAdd(other, s.Key.Trim());
            }
        }

        // Every library name belongs to one network: where the administrator put it, else the built-in one, else its own.
        var groups = new Dictionary<string, List<Studio>>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in KnownNetwork.All)
        {
            groups[k.Key] = new();
        }

        foreach (var studio in Studios(user))
        {
            var key = owner.GetValueOrDefault(studio.Name) ?? KnownNetwork.ByName(studio.Name)?.Key ?? Slug(studio.Name);
            if (key.Length == 0)
            {
                continue;
            }

            if (!groups.TryGetValue(key, out var list))
            {
                groups[key] = list = new();
            }

            list.Add(studio);
        }

        var position = settings.Keys.Select((key, i) => (key, i)).ToDictionary(x => x.key, x => x.i, StringComparer.OrdinalIgnoreCase);
        // Pages of networks this person has nothing from only make sense with titles from outside.
        var outside = config.ShowKnown && config.ShowMissing && !LibraryMatcher.IsRestricted(user);
        var fromSeerr = outside && _seerr.IsSet(config);
        var fromStreaming = outside && StreamingApi.IsSet(config);
        var country = PageSource.Country(config);
        var networks = new List<Network>();
        foreach (var (key, studios) in groups)
        {
            var known = KnownNetwork.ByKey(key);
            var set = settings.GetValueOrDefault(key);
            var shows = studios.Sum(s => s.Shows);
            var movies = studios.Sum(s => s.Movies);
            if (studios.Count > 1 && shows > 0)
            {
                // A title can carry two of the names (HBO and Max), and should count once.
                shows = Count(user, studios, BaseItemKind.Series);
                movies = Count(user, studios, BaseItemKind.Movie);
            }

            var biggest = studios.OrderByDescending(s => s.Shows).FirstOrDefault();
            if (known is null && shows == 0 && set is null)
            {
                // A film company rather than a network.
                continue;
            }

            var name = First(set?.Name, known?.Name, biggest?.Name, key);
            var show = set?.Show is "yes" or "no" ? set.Show : "auto";
            var visible = show == "yes" || (show == "auto" && (known is null
                ? shows >= Math.Max(1, config.MinShows)
                : shows > 0 || (!known.Names.Any(n => owner.TryGetValue(n, out var o) && !o.Equals(key, StringComparison.OrdinalIgnoreCase)) // merged into another
                    && (known.Country is null || known.Country == country)
                    && ((fromStreaming && known.Service is not null) || (fromSeerr && known.TmdbNetwork is not null)))));
            networks.Add(new Network(
                key,
                name,
                IsColour(set?.Colour) ? set!.Colour.Trim() : known?.Colour ?? ColourFor(key),
                IsSafeLogo(set?.Logo) ? set!.Logo.Trim() : studios.OrderByDescending(s => s.Shows).Select(s => s.Logo).FirstOrDefault(l => l is not null),
                show,
                shows,
                movies,
                studios.Select(s => s.Id).ToList(),
                (known?.Names ?? Array.Empty<string>()).Concat(studios.Select(s => s.Name)).Append(name).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                known?.Service,
                known?.TmdbNetwork,
                visible));
        }

        var usual = UsualOrder(networks, country);
        return config.OwnOrder ? usual.OrderBy(n => position.GetValueOrDefault(n.Key, int.MaxValue)).ToList() : usual;
    }

    /// <summary>The most popular platforms, then the networks with the most shows in the library.</summary>
    public static List<Network> UsualOrder(IEnumerable<Network> networks, string country)
        => networks
            .OrderBy(n => KnownNetwork.Popularity(n.Key, country))
            .ThenByDescending(n => n.Shows)
            .ThenBy(n => KnownNetwork.Position(n.Key))
            .ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>TMDB ids of a few shows from the network, to find out which network it is on TMDB.</summary>
    public IEnumerable<int> SampleShows(Network network)
    {
        if (network.StudioIds.Count == 0)
        {
            return Array.Empty<int>();
        }

        return _library.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = new[] { BaseItemKind.Series },
                StudioIds = network.StudioIds.ToArray(),
                Recursive = true,
                Limit = 10,
                DtoOptions = new DtoOptions(false) { Fields = new[] { ItemFields.ProviderIds } }
            })
            .Select(i => i.GetProviderId(MetadataProvider.Tmdb))
            .Select(id => int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .Where(n => n > 0)
            .Take(3)
            .ToList();
    }

    private List<Studio> Studios(User user)
    {
        if (_studios.TryGetValue(user.Id, out var known) && DateTimeOffset.UtcNow - known.At < Fresh)
        {
            return known.Studios;
        }

        var result = _library.GetStudios(new InternalItemsQuery(user)
        {
            IncludeItemTypes = new[] { BaseItemKind.Series },
            Recursive = true,
            DtoOptions = new DtoOptions(false) { Fields = new[] { ItemFields.ItemCounts }, EnableImages = true, ImageTypes = new[] { ImageType.Thumb } }
        });
        var found = result.Items
            .Where(i => !string.IsNullOrWhiteSpace(i.Item1.Name))
            .Select(i => new Studio(i.Item1.Id, i.Item1.Name.Trim(), i.Item2?.SeriesCount ?? 0, i.Item2?.MovieCount ?? 0, i.Item1.HasImage(ImageType.Thumb) ? $"Items/{i.Item1.Id:N}/Images/Thumb?maxWidth=480" : null))
            .ToList();
        _studios[user.Id] = (DateTimeOffset.UtcNow, found);
        return found;
    }

    private int Count(User user, List<Studio> studios, BaseItemKind kind) => _library.GetCount(new InternalItemsQuery(user)
    {
        IncludeItemTypes = new[] { kind },
        StudioIds = studios.Select(s => s.Id).ToArray(),
        Recursive = true,
        DtoOptions = new DtoOptions(false)
    });

    private static string First(params string?[] values) => values.First(v => !string.IsNullOrWhiteSpace(v))!.Trim();

    private static IEnumerable<string> SplitNames(string? names)
        => (names ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>"Sky Atlantic" becomes "sky-atlantic". Letters of any alphabet are kept.</summary>
    internal static string Slug(string name)
    {
        var text = new StringBuilder();
        foreach (var c in name.Trim().Normalize(NormalizationForm.FormC).ToLowerInvariant().Replace("+", " plus", StringComparison.Ordinal))
        {
            if (char.IsLetterOrDigit(c))
            {
                text.Append(c);
            }
            else if (text.Length > 0 && text[^1] != '-')
            {
                text.Append('-');
            }
        }

        return text.ToString().TrimEnd('-');
    }

    /// <summary>A steady colour for a network without one, dark enough for white text.</summary>
    private static string ColourFor(string key)
    {
        string[] colours = { "#3f6fb5", "#8a4fb0", "#b0503f", "#2f8a78", "#a8741f", "#5563c1", "#b03f74", "#4b8a3a" };
        return colours[key.Aggregate(7, (sum, c) => ((sum * 31) + c) & 0xffff) % colours.Length];
    }

    internal static bool IsColour(string? value) => value is not null && ColourPattern().IsMatch(value.Trim());

    /// <summary>An uploaded logo, or an http(s) address.</summary>
    internal static bool IsSafeLogo(string? value)
    {
        var url = value?.Trim() ?? string.Empty;
        if (url.StartsWith(ImageStore.UrlPrefix, StringComparison.Ordinal))
        {
            return ImageStore.IsValidFileName(url[ImageStore.UrlPrefix.Length..]);
        }

        return url.Length > 0 && !url.Any(char.IsControl) && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex ColourPattern();
}
