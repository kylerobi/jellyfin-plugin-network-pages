namespace Jellyfin.Plugin.NetworkPages.Services;

/// <summary>What the plugin knows about a network without asking anyone.</summary>
/// <param name="Key">Short name used in addresses.</param>
/// <param name="Name">Shown name.</param>
/// <param name="Colour">The network's own colour.</param>
/// <param name="Names">Names the library, Seerr's streaming services and TMDB use for it.</param>
/// <param name="Service">Its catalogue in the Streaming Availability API, if it has one.</param>
/// <param name="TmdbNetwork">Its network id on TMDB, if known. Others are looked up from a show in the library.</param>
/// <param name="LogoIds">Other ids on TMDB that may have its logo. Only used for that: they can be the same channel in another country.</param>
/// <param name="Country">Where it broadcasts, for channels outside the United States. Null for the rest.</param>
public record KnownNetwork(string Key, string Name, string Colour, string[] Names, string? Service = null, int? TmdbNetwork = null, string? Country = null, int[]? LogoIds = null)
{
    /// <summary>Best known first: that is also their order when the library has equally much from them (after <see cref="Popular"/>).</summary>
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
        new("crunchyroll", "Crunchyroll", "#f47521", new[] { "Crunchyroll" }, "crunchyroll", LogoIds: new[] { 1112 }),
        new("starz", "STARZ", "#00a5b5", new[] { "Starz", "STARZ" }, "starz", 318),
        new("discovery-plus", "discovery+", "#2175d9", new[] { "discovery+", "Discovery+", "Discovery Plus" }, null, 4353, LogoIds: new[] { 4440, 4462, 4741, 4784 }),
        new("amc", "AMC", "#c8102e", new[] { "AMC" }, null, 174),
        new("amc-plus", "AMC+", "#00b2a9", new[] { "AMC+", "AMC Plus" }, LogoIds: new[] { 4661 }),
        new("showtime", "Showtime", "#d6001c", new[] { "Showtime", "SHOWTIME" }, null, 67),
        new("fx", "FX", "#d8a100", new[] { "FX", "FXX", "FX on Hulu" }, null, 88),
        new("abc", "ABC", "#5b6b7a", new[] { "ABC", "ABC (US)", "American Broadcasting Company" }, null, 2),
        new("cbs", "CBS", "#1f5fbf", new[] { "CBS" }, null, 16),
        new("nbc", "NBC", "#6e55dc", new[] { "NBC", "National Broadcasting Company" }, null, 6),
        new("fox", "FOX", "#2f7fd1", new[] { "FOX", "Fox Broadcasting Company" }, null, 19),
        new("the-cw", "The CW", "#ff4500", new[] { "The CW", "CW" }, null, 71),
        new("cinemax", "Cinemax", "#d4a017", new[] { "Cinemax" }, null, 359),
        new("bbc-one", "BBC One", "#e4002b", new[] { "BBC One", "BBC 1", "BBC" }, null, 4, "GB"),
        new("bbc-two", "BBC Two", "#00a88f", new[] { "BBC Two", "BBC 2" }, null, 332, "GB"),
        new("itv", "ITV", "#d4b400", new[] { "ITV", "ITV1" }, null, 9, "GB"),
        new("channel-4", "Channel 4", "#8aa600", new[] { "Channel 4" }, null, 26, "GB"),
        new("adult-swim", "Adult Swim", "#6f7782", new[] { "Adult Swim", "[adult swim]" }, null, 80),
        new("cartoon-network", "Cartoon Network", "#00aeef", new[] { "Cartoon Network" }, null, 56),
        new("nickelodeon", "Nickelodeon", "#ff6700", new[] { "Nickelodeon" }, null, 13),
        new("disney-channel", "Disney Channel", "#2a6fdb", new[] { "Disney Channel" }, null, 54),
        new("comedy-central", "Comedy Central", "#d9a800", new[] { "Comedy Central" }, null, 47),
        new("syfy", "Syfy", "#7d3cff", new[] { "Syfy", "SYFY", "Sci-Fi Channel" }, null, 77, LogoIds: new[] { 3701, 6914 }),
        new("tnt", "TNT", "#c43c2e", new[] { "TNT" }, null, 41),
        new("usa-network", "USA Network", "#1b75bc", new[] { "USA Network", "USA" }, null, 30),
        new("history", "History", "#b8892b", new[] { "History", "The History Channel" }, null, 65),
        new("discovery", "Discovery", "#1f77c9", new[] { "Discovery", "Discovery Channel" }, null, 64),
        new("national-geographic", "National Geographic", "#e0b400", new[] { "National Geographic", "Nat Geo" }, null, 43),
        new("freeform", "Freeform", "#d6336c", new[] { "Freeform", "ABC Family" }, null, 1267),
        new("tbs", "TBS", "#5a4fcf", new[] { "TBS" }, null, 68),
        new("mtv", "MTV", "#c9a400", new[] { "MTV" }, null, 33),
        new("a-and-e", "A&E", "#4a5a6a", new[] { "A&E", "A&E Network" }, null, 129),
        new("pbs", "PBS", "#2638c4", new[] { "PBS" }, null, 14),
        new("bravo", "Bravo", "#1787c9", new[] { "Bravo" }, null, 74),
        new("lifetime", "Lifetime", "#c2185b", new[] { "Lifetime" }, null, 34),
        new("hallmark", "Hallmark Channel", "#7a3fa0", new[] { "Hallmark Channel", "Hallmark" }, null, 384),
        new("tlc", "TLC", "#e0457b", new[] { "TLC" }, null, 84),
        new("hgtv", "HGTV", "#2e9e4f", new[] { "HGTV" }, null, 210),
        new("food-network", "Food Network", "#d62828", new[] { "Food Network" }, LogoIds: new[] { 143, 2793, 4638, 5452, 5545 }),
        new("animal-planet", "Animal Planet", "#0b74c4", new[] { "Animal Planet" }, null, 91),
        new("investigation-discovery", "Investigation Discovery", "#a3262a", new[] { "Investigation Discovery", "ID" }, null, 244),
        new("paramount-network", "Paramount Network", "#2456b8", new[] { "Paramount Network", "Spike", "Spike TV" }, null, 2076),
        new("e", "E!", "#5b6770", new[] { "E!", "E! Entertainment", "E! Entertainment Television" }, null, 76),
        new("bet", "BET", "#a8322d", new[] { "BET" }, null, 24),
        new("vh1", "VH1", "#7b2fbf", new[] { "VH1", "VH-1" }, null, 158),
        new("trutv", "truTV", "#0a8f8f", new[] { "truTV" }, null, 364),
        new("disney-xd", "Disney XD", "#3b9c2f", new[] { "Disney XD" }, null, 44),
        new("disney-junior", "Disney Junior", "#1f8fd6", new[] { "Disney Junior", "Disney Jr.", "Playhouse Disney" }, null, 281, LogoIds: new[] { 2325, 2771, 5526, 5611, 7293 }),
        new("nick-jr", "Nick Jr.", "#f0801a", new[] { "Nick Jr.", "Nick Jr", "Nick Junior" }, null, 35, LogoIds: new[] { 594, 2315, 8532 }),
        new("bbc-america", "BBC America", "#b5121b", new[] { "BBC America" }, null, 493),
        new("sundance", "SundanceTV", "#3f4e5a", new[] { "SundanceTV", "Sundance TV", "Sundance Channel" }, null, 270),
        new("acorn-tv", "Acorn TV", "#3f8f4f", new[] { "Acorn TV", "AcornTV" }, null, 2697, LogoIds: new[] { 9759, 9760, 9761, 9764 }),
        new("shudder", "Shudder", "#c0141c", new[] { "Shudder" }, LogoIds: new[] { 2949, 9278 }),
        new("mgm-plus", "MGM+", "#b08d2e", new[] { "MGM+", "MGM Plus", "EPIX", "Epix" }, LogoIds: new[] { 6219, 8522, 922 }),
        new("britbox", "BritBox", "#2a5caa", new[] { "BritBox" }, LogoIds: new[] { 4025 }),
        new("mubi", "MUBI", "#3c4fe0", new[] { "MUBI" }, LogoIds: new[] { 8303 }),
        new("tubi", "Tubi", "#7408ff", new[] { "Tubi", "Tubi TV" }, LogoIds: new[] { 5187 }),
        new("bbc-three", "BBC Three", "#d1335b", new[] { "BBC Three", "BBC 3" }, null, 3, "GB"),
        new("bbc-four", "BBC Four", "#3a7f9f", new[] { "BBC Four", "BBC 4" }, null, 100, "GB"),
        new("channel-5", "Channel 5", "#c0392b", new[] { "Channel 5", "5" }, null, 99, "GB"),
        new("e4", "E4", "#7d3fb2", new[] { "E4" }, null, 136, "GB"),
        new("sky-atlantic", "Sky Atlantic", "#27508f", new[] { "Sky Atlantic" }, null, 1063, "GB"),
        new("sky-one", "Sky One", "#cf2e2e", new[] { "Sky One", "Sky1", "Sky 1" }, null, 214, "GB", new[] { 1431, 5059 }),
        new("cbc", "CBC", "#d3222a", new[] { "CBC", "CBC Television" }, null, 23, "CA"),
        new("ctv", "CTV", "#1c6fb8", new[] { "CTV" }, null, 110, "CA"),
    };

    public static KnownNetwork? ByName(string name)
        => All.FirstOrDefault(k => k.Names.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase));

    public static KnownNetwork? ByKey(string key)
        => All.FirstOrDefault(k => k.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The biggest streaming platforms, most subscribers in the United States first (Parks Associates, November 2026). They come before all other networks.</summary>
    private static readonly string[] Popular = { "netflix", "prime-video", "hulu", "disney-plus", "peacock", "hbo", "paramount-plus", "apple-tv" };

    /// <summary>Its place among the most popular platforms, or a number after all of them. Hulu and Peacock only exist in the United States.</summary>
    public static int Popularity(string key, string country)
        => Array.IndexOf(Popular, key.ToLowerInvariant()) is >= 0 and var i && (country == "US" || key is not ("hulu" or "peacock")) ? i : Popular.Length;

    /// <summary>Its place in the list above; last when it isn't there.</summary>
    public static int Position(string key)
        => Array.FindIndex(All, k => k.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) is >= 0 and var i ? i : int.MaxValue;
}
