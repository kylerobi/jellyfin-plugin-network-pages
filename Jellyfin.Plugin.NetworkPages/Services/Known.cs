namespace Jellyfin.Plugin.NetworkPages.Services;

/// <summary>What the plugin knows about a network without asking anyone.</summary>
/// <param name="Key">Short name used in addresses.</param>
/// <param name="Name">Shown name.</param>
/// <param name="Colour">The network's own colour.</param>
/// <param name="Names">Names the library, Seerr's streaming services and TMDB use for it.</param>
/// <param name="Service">Its catalogue in the Streaming Availability API, if it has one.</param>
/// <param name="TmdbNetwork">Its network id on TMDB, if known. Others are looked up from a show in the library.</param>
public record KnownNetwork(string Key, string Name, string Colour, string[] Names, string? Service = null, int? TmdbNetwork = null)
{
    public static readonly KnownNetwork[] All =
    {
        new("netflix", "Netflix", "#e50914", new[] { "Netflix" }, "netflix", 213),
        new("prime-video", "Prime Video", "#1a98ff", new[] { "Prime Video", "Amazon Prime Video", "Amazon Prime", "Amazon", "Amazon Video" }, "prime.subscription", 1024),
        new("disney-plus", "Disney+", "#1b6bff", new[] { "Disney+", "Disney Plus" }, "disney", 2739),
        new("hbo", "HBO Max", "#7b3ff2", new[] { "HBO", "HBO Max", "Max" }, "hbo", 49),
        new("hulu", "Hulu", "#1ce783", new[] { "Hulu" }, "hulu.subscription", 453),
        new("apple-tv", "Apple TV+", "#8e8e93", new[] { "Apple TV+", "Apple TV Plus", "Apple TV" }, "apple.subscription", 2552),
        new("paramount-plus", "Paramount+", "#0064ff", new[] { "Paramount+", "Paramount Plus", "Paramount+ with Showtime", "Paramount Plus Essential", "CBS All Access" }, "paramount", 4330),
        new("peacock", "Peacock", "#f7b500", new[] { "Peacock", "Peacock Premium" }, "peacock", 3353),
        new("crunchyroll", "Crunchyroll", "#f47521", new[] { "Crunchyroll" }, "crunchyroll"),
        new("starz", "STARZ", "#00a5b5", new[] { "Starz", "STARZ" }, "starz", 318),
        new("discovery-plus", "discovery+", "#2175d9", new[] { "discovery+", "Discovery+", "Discovery Plus" }, null, 4353),
        new("amc", "AMC", "#c8102e", new[] { "AMC" }, null, 174),
        new("amc-plus", "AMC+", "#00b2a9", new[] { "AMC+", "AMC Plus" }),
        new("showtime", "Showtime", "#d6001c", new[] { "Showtime", "SHOWTIME" }, null, 67),
        new("fx", "FX", "#d8a100", new[] { "FX", "FXX", "FX on Hulu" }),
        new("abc", "ABC", "#5b6b7a", new[] { "ABC", "ABC (US)", "American Broadcasting Company" }, null, 2),
        new("cbs", "CBS", "#1f5fbf", new[] { "CBS" }, null, 16),
        new("nbc", "NBC", "#6e55dc", new[] { "NBC", "National Broadcasting Company" }, null, 6),
        new("fox", "FOX", "#2f7fd1", new[] { "FOX", "Fox Broadcasting Company" }, null, 19),
        new("the-cw", "The CW", "#ff4500", new[] { "The CW", "CW" }, null, 71),
        new("cinemax", "Cinemax", "#d4a017", new[] { "Cinemax" }, null, 359),
        new("bbc-one", "BBC One", "#e4002b", new[] { "BBC One", "BBC 1", "BBC" }, null, 4),
        new("bbc-two", "BBC Two", "#00a88f", new[] { "BBC Two", "BBC 2" }),
        new("itv", "ITV", "#d4b400", new[] { "ITV", "ITV1" }),
        new("channel-4", "Channel 4", "#8aa600", new[] { "Channel 4" }),
        new("adult-swim", "Adult Swim", "#6f7782", new[] { "Adult Swim", "[adult swim]" }, null, 80),
        new("cartoon-network", "Cartoon Network", "#00aeef", new[] { "Cartoon Network" }, null, 56),
        new("nickelodeon", "Nickelodeon", "#ff6700", new[] { "Nickelodeon" }, null, 13),
        new("disney-channel", "Disney Channel", "#2a6fdb", new[] { "Disney Channel" }),
        new("comedy-central", "Comedy Central", "#d9a800", new[] { "Comedy Central" }),
        new("syfy", "Syfy", "#7d3cff", new[] { "Syfy", "SYFY", "Sci-Fi Channel" }),
        new("tnt", "TNT", "#c43c2e", new[] { "TNT" }),
        new("usa-network", "USA Network", "#1b75bc", new[] { "USA Network", "USA" }),
        new("history", "History", "#b8892b", new[] { "History", "The History Channel" }),
        new("discovery", "Discovery", "#1f77c9", new[] { "Discovery", "Discovery Channel" }),
        new("national-geographic", "National Geographic", "#e0b400", new[] { "National Geographic", "Nat Geo" }),
    };

    public static KnownNetwork? ByName(string name)
        => All.FirstOrDefault(k => k.Names.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase));

    public static KnownNetwork? ByKey(string key)
        => All.FirstOrDefault(k => k.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
}
