using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.NetworkPages.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>When off, the pages and menu links aren't added.</summary>
    public bool Enabled { get; set; } = true;

    // ---- Which networks ----

    /// <summary>What the administrator changed, one entry per network.</summary>
    public List<NetworkSetting> Networks { get; set; } = new();

    /// <summary>Use the order of <see cref="Networks"/>, with networks that aren't in it after that. Off: the most popular platforms, then most shows first.</summary>
    public bool OwnOrder { get; set; }

    /// <summary>A network that isn't a well-known one gets a page by itself once the library has this many shows from it.</summary>
    public int MinShows { get; set; } = 3;

    /// <summary>Also list the well-known networks the library has nothing from, when titles from outside can fill their pages.</summary>
    public bool ShowKnown { get; set; } = true;

    /// <summary>How many networks the left menu lists below "All Networks" (0 = only the link to all networks).</summary>
    public int MenuCount { get; set; } = 5;

    /// <summary>Put the networks under one item that opens and closes, instead of below a heading.</summary>
    public bool MenuNested { get; set; } = true;

    /// <summary>Show the section in the left menu.</summary>
    public bool ShowInMenu { get; set; } = true;

    /// <summary>Name of the item, or heading above the links, in the left menu.</summary>
    public string MenuTitle { get; set; } = "Networks";

    // ---- The home screen ----

    /// <summary>Put a row that opens the network pages where KefinTweaks has its row of TV networks.</summary>
    public bool ReplaceKefinTweaksRows { get; set; } = true;

    /// <summary>Put a row that opens the network pages where Jellyfin Enhanced's Recommendations have their row of networks.</summary>
    public bool ReplaceJellyfinEnhancedRows { get; set; } = true;

    // ---- How the pages look ----

    /// <summary>"network": each page is tinted in its network's colour. "theme": the page keeps the theme's colours.</summary>
    public string Look { get; set; } = "network";

    /// <summary>Show featured titles of all networks at the top of the page with all networks.</summary>
    public bool AllFeatured { get; set; } = true;

    /// <summary>Shape of the titles in the rows: "poster" or "wide".</summary>
    public string Cards { get; set; } = "poster";

    /// <summary>The rows, in order: featured, new, popular, library. A row that isn't listed is left out.</summary>
    public List<string> Rows { get; set; } = new();

    // ---- Where the titles come from ----

    /// <summary>Also show titles that aren't in the library.</summary>
    public bool ShowMissing { get; set; } = true;

    /// <summary>Let people request missing titles through Seerr, as themselves.</summary>
    public bool AllowRequests { get; set; } = true;

    /// <summary>Two-letter country whose catalogues are shown.</summary>
    public string Country { get; set; } = "US";

    /// <summary>Key for the Streaming Availability API (Movie of the Night). Stays on the server.</summary>
    public string StreamingApiKey { get; set; } = string.Empty;

    /// <summary>Requests a month the key's plan allows. The plugin refreshes less often to stay under it.</summary>
    public int StreamingMonthlyLimit { get; set; } = 1000;

    /// <summary>Id of another plugin to take Seerr's address and key from (empty = use the ones typed here).</summary>
    public string SeerrSourcePluginId { get; set; } = string.Empty;

    /// <summary>Address Seerr answers on, reachable from the Jellyfin server (e.g. http://seerr:5055).</summary>
    public string SeerrUrl { get; set; } = string.Empty;

    /// <summary>Seerr's API key (Seerr → Settings → General). Stays on the server.</summary>
    public string SeerrApiKey { get; set; } = string.Empty;
}

/// <summary>What the administrator changed about one network. Blank means the built-in value.</summary>
public class NetworkSetting
{
    /// <summary>The network's short name in addresses, such as "netflix".</summary>
    public string Key { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>"auto" (when the library has enough from it), "yes" or "no".</summary>
    public string Show { get; set; } = "auto";

    /// <summary>A colour such as #e50914.</summary>
    public string Colour { get; set; } = string.Empty;

    /// <summary>An uploaded logo (NetworkPages/Images/...) or a web address.</summary>
    public string Logo { get; set; } = string.Empty;

    /// <summary>Other names in the library that belong to this network, separated by commas.</summary>
    public string AlsoNamed { get; set; } = string.Empty;
}
