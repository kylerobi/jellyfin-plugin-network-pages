using System.Reflection;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.NetworkPages.Configuration;
using Jellyfin.Plugin.NetworkPages.Services;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.NetworkPages.Api;

[ApiController]
[Route("NetworkPages")]
public class NetworkPagesController : ControllerBase
{
    private static readonly string[] AllRows = { "featured", "new", "popular", "library" };

    /// <summary>Featured titles are from the last two years.</summary>
    private const int FeaturedDays = 730;

    /// <summary>The periods to choose from on the page of a section. 0 is everything.</summary>
    private static readonly int[] Periods = { 0, 7, 14, 30, 90, 365, FeaturedDays };

    private readonly NetworkList _networks;
    private readonly PageSource _pages;
    private readonly LibraryMatcher _matcher;
    private readonly SeerrClient _seerr;
    private readonly SeerrSource _source;
    private readonly StreamingApi _streaming;
    private readonly IUserManager _users;
    private readonly LogoSource _logos;

    public NetworkPagesController(NetworkList networks, PageSource pages, LibraryMatcher matcher, SeerrClient seerr, SeerrSource source, StreamingApi streaming, IUserManager users, LogoSource logos)
    {
        _networks = networks;
        _pages = pages;
        _matcher = matcher;
        _seerr = seerr;
        _source = source;
        _streaming = streaming;
        _users = users;
        _logos = logos;
    }

    public class RequestBody
    {
        public string Type { get; set; } = string.Empty;

        public int Id { get; set; }

        public List<int> Seasons { get; set; } = new();
    }

    private static PluginConfiguration Config => Plugin.Instance!.Configuration;

    /// <summary>The signed-in person. API keys have none.</summary>
    private User? Me => Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var id) && id != Guid.Empty ? _users.GetUserById(id) : null;

    [HttpGet("Assets/client.js")]
    [AllowAnonymous]
    public IActionResult Script() => Asset("client.js", "text/javascript; charset=utf-8");

    [HttpGet("Assets/client.css")]
    [AllowAnonymous]
    public IActionResult Style() => Asset("client.css", "text/css; charset=utf-8");

    /// <summary>The networks this person has pages for, and how to show them.</summary>
    [HttpGet("Networks")]
    [Authorize]
    public IActionResult Networks()
    {
        Response.Headers.CacheControl = "no-store";
        var config = Config;
        if (!config.Enabled || Me is not { } me)
        {
            return Ok(new { enabled = false });
        }

        var networks = _networks.ForUser(me, config);
        return Ok(new
        {
            enabled = true,
            showInMenu = config.ShowInMenu,
            menuTitle = string.IsNullOrWhiteSpace(config.MenuTitle) ? "Networks" : config.MenuTitle.Trim(),
            menuNested = config.MenuNested,
            menuInLibraries = HeaderTab.IsTabsAndMenus,
            replaceKefinTweaks = config.ReplaceKefinTweaksRows,
            replaceJellyfinEnhanced = config.ReplaceJellyfinEnhancedRows,
            menuCount = Math.Clamp(config.MenuCount, 0, 50),
            look = config.Look == "theme" ? "theme" : "network",
            cards = config.Cards == "wide" ? "wide" : "poster",
            allFeatured = config.AllFeatured,
            moreLogos = _logos.Update(networks, config),
            networks = networks.Select(n => new { key = n.Key, name = n.Name, colour = n.Colour, logo = OwnLogo(n) ? n.Logo : null, art = OwnLogo(n) ? null : _logos.Find(n), icon = OwnLogo(n) ? null : _logos.Icon(n), thumb = OwnLogo(n) ? null : n.Logo, shows = n.Shows, movies = n.Movies, studioIds = n.StudioIds.Select(i => i.ToString("N")) })
        });
    }

    /// <summary>Titles from all networks, for the top of the page with all of them.</summary>
    [HttpGet("Featured")]
    [Authorize]
    public async Task<IActionResult> AllFeatured(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var config = Config;
        if (!config.Enabled || !config.AllFeatured || Me is not { } me)
        {
            return NotFound();
        }

        var networks = _networks.ForUser(me, config);
        var (rows, more) = await _pages.AllAsync(networks, 5, config, ct).ConfigureAwait(false);
        if (ct.IsCancellationRequested)
        {
            return new EmptyResult();
        }

        var showMissing = config.ShowMissing && !LibraryMatcher.IsRestricted(me);
        var featured = rows.ToDictionary(r => r.Key, r => r.Value.Featured);
        var shown = await MatchAsync(me, featured.Values.SelectMany(t => t).DistinctBy(t => (t.Type, t.Id)).ToList(), showMissing, config, ct).ConfigureAwait(false);
        var chosen = PageSource.Mix(networks.Select(n => n.Key).ToList(), featured, t => shown(t) is not null, PageSource.Today.DayNumber);
        var from = chosen.Select(c => rows[c.Network]).ToList();
        return Ok(new
        {
            titles = chosen.Select(c => new { network = c.Network, title = shown(c.Title) }),
            more,
            // For the credits below the page.
            newSource = from.Any(r => r.NewSource == "streaming" || r.PopularSource == "streaming") ? "streaming" : "none",
            popularSource = from.Any(r => r.NewSource == "tmdb" || r.PopularSource == "tmdb") ? "tmdb" : "none",
            canRequest = config.AllowRequests && showMissing && _seerr.IsSet(config)
        });
    }

    /// <summary>One network's rows, each title matched with this person's library.</summary>
    [HttpGet("Networks/{key}")]
    [Authorize]
    public async Task<IActionResult> Page([FromRoute] string key, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var config = Config;
        if (!config.Enabled || Me is not { } me)
        {
            return NotFound();
        }

        var networks = _networks.ForUser(me, config);
        var network = networks.FirstOrDefault(n => n.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (network is null)
        {
            return NotFound();
        }

        var rows = await _pages.GetAsync(network, networks.Count(n => n.Service is not null), config, ct).ConfigureAwait(false);
        var showMissing = config.ShowMissing && !LibraryMatcher.IsRestricted(me);
        var shown = await MatchAsync(me, rows.Featured.Concat(rows.New).Concat(rows.Popular).ToList(), showMissing, config, ct).ConfigureAwait(false);
        var have = _matcher.Categories(me, network);
        var (provider, tmdb) = (default(int?), default(int?));
        if (showMissing && _seerr.IsSet(config))
        {
            try
            {
                (provider, tmdb) = await _pages.SourceAsync(network, config, ct).ConfigureAwait(false);
            }
            catch (ReadableException)
            {
                // Seerr can't be reached: only the library's categories.
            }
        }

        var order = (config.Rows ?? new()).Where(r => AllRows.Contains(r)).Distinct().ToArray();
        return Ok(new
        {
            key = network.Key,
            order = order.Length > 0 ? order : AllRows,
            featured = rows.Featured.Select(shown).OfType<object>(),
            @new = rows.New.Select(shown).OfType<object>(),
            popular = rows.Popular.Select(shown).OfType<object>(),
            newSource = rows.NewSource,
            popularSource = rows.PopularSource,
            // What the page of a section can choose from.
            showsMissing = showMissing,
            canSearch = (provider ?? tmdb) is not null,
            hasMovies = rows.NewSource == "streaming" || provider is not null,
            canRequest = config.AllowRequests && showMissing && _seerr.IsSet(config),
            categories = Category.All
                .Select(c => new { key = c.Key, name = c.Name, genres = c.Genres, have = have.GetValueOrDefault(c.Key), browse = provider is not null || (tmdb is not null && c.Shows is not null) })
                .Where(c => c.have > 0 || c.browse)
        });
    }

    /// <summary>A network's titles in one category, page by page.</summary>
    [HttpGet("Networks/{key}/Categories/{category}")]
    [Authorize]
    public async Task<IActionResult> Browse([FromRoute] string key, [FromRoute] string category, [FromQuery] int page = 1, [FromQuery] string sort = "popular", CancellationToken ct = default)
    {
        Response.Headers.CacheControl = "no-store";
        var config = Config;
        if (!config.Enabled || Me is not { } me || Category.ByKey(category) is not { } wanted
            || _networks.ForUser(me, config).FirstOrDefault(n => n.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) is not { } network)
        {
            return NotFound();
        }

        if (page is < 1 or > PageSource.MaxPages || sort is not ("popular" or "new" or "rated"))
        {
            return BadRequest();
        }

        // Library titles in a category come from Jellyfin itself.
        if (!config.ShowMissing || LibraryMatcher.IsRestricted(me) || !_seerr.IsSet(config))
        {
            return Ok(new { titles = Array.Empty<object>(), more = false });
        }

        return await Readable(async () =>
        {
            var (titles, more) = await _pages.BrowseAsync(network, wanted, sort, page, config, ct).ConfigureAwait(false);
            var shown = await MatchAsync(me, titles, true, config, ct).ConfigureAwait(false);
            return Ok(new { titles = titles.Select(shown).OfType<object>(), more });
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// One of a network's sections with more titles, and only the ones someone asked for. New titles are by when the platform added
    /// them, or by release date. Popular and featured ones start with the platform's own list and go on with TMDB's popularity.
    /// </summary>
    /// <param name="have">"yes" for titles in the library, "no" for the others.</param>
    [HttpGet("Networks/{key}/Sections/{section}")]
    [Authorize]
    public async Task<IActionResult> Section([FromRoute] string key, [FromRoute] string section, [FromQuery] string? by = null, [FromQuery] string? type = null, [FromQuery] string? category = null, [FromQuery] int days = 0, [FromQuery] string? sort = null, [FromQuery] string? have = null, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        Response.Headers.CacheControl = "no-store";
        var config = Config;
        if (!config.Enabled || Me is not { } me || section is not ("new" or "popular" or "featured"))
        {
            return NotFound();
        }

        var networks = _networks.ForUser(me, config);
        if (networks.FirstOrDefault(n => n.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) is not { } network)
        {
            return NotFound();
        }

        var wanted = string.IsNullOrEmpty(category) ? null : Category.ByKey(category);
        if (page is < 1 or > PageSource.MaxPages || by is not (null or "" or "added" or "released") || sort is not (null or "" or "new" or "popular" or "rated") || !Periods.Contains(days)
            || type is not (null or "" or "tv" or "movie") || have is not (null or "" or "yes" or "no") || (wanted is null && !string.IsNullOrEmpty(category)))
        {
            return BadRequest();
        }

        var usual = section == "new" ? "new" : "popular";
        var filter = new SectionFilter(string.IsNullOrEmpty(type) ? null : type, wanted, days, string.IsNullOrEmpty(sort) ? usual : sort);
        var showMissing = config.ShowMissing && !LibraryMatcher.IsRestricted(me);
        var streaming = networks.Count(n => n.Service is not null);
        List<Title> Choose(List<Title> titles)
        {
            if (string.IsNullOrEmpty(have) && showMissing)
            {
                return titles;
            }

            var owned = _matcher.Find(me, titles);
            return titles.Where(t => owned.ContainsKey($"{t.Type}:{t.Id}") == (have != "no")).ToList();
        }

        async Task<IActionResult> Answer(List<Title> titles, int? next)
            => Ok(new { titles = titles.Select(await MatchAsync(me, titles, showMissing, config, ct).ConfigureAwait(false)).OfType<object>(), next });

        return await Readable(async () =>
        {
            if (section == "new" && by != "released")
            {
                var added = await _pages.AddedAsync(network, streaming, config, ct).ConfigureAwait(false);
                var (part, rest) = PageSource.Cut(Choose(PageSource.Filter(added, filter)), page);
                return await Answer(part, rest ? page + 1 : null).ConfigureAwait(false);
            }

            var search = showMissing && _seerr.IsSet(config);
            var found = new List<Title>();
            var number = page;
            if (section != "new")
            {
                // The platform's own list has no release dates and only its own order, so it's left out when those matter.
                var rows = await _pages.GetAsync(network, streaming, config, ct).ConfigureAwait(false);
                var own = section == "featured" ? PageSource.Featured(rows, int.MaxValue) : rows.Popular;
                own = search && (days > 0 || filter.Sort != "popular") ? new() : PageSource.Filter(own, filter with { Days = 0 });
                if (section == "featured" && days == 0)
                {
                    filter = filter with { Days = FeaturedDays };
                }

                // Page 1 is that list with the first of the others, which leave out what is in the list.
                found = page == 1 ? Choose(own) : found;
                if (!search)
                {
                    return await Answer(found, null).ConfigureAwait(false);
                }
            }
            else if (!search)
            {
                return await Answer(found, null).ConfigureAwait(false);
            }

            // Few titles may be left of a page after looking at the library, so a few more pages are read then.
            var (more, wantedCount) = (true, found.Count + 12);
            for (var tries = 0; more && tries < 5 && found.Count < wantedCount; tries++)
            {
                try
                {
                    (var titles, more) = await _pages.BrowseAsync(network, filter, number, config, ct).ConfigureAwait(false);
                    found = found.Concat(Choose(titles)).DistinctBy(t => (t.Type, t.Id)).ToList();
                    number++;
                }
                catch (ReadableException) when (found.Count > 0)
                {
                    // What is there already is shown, and asking for more tries this page again.
                    break;
                }
            }

            return await Answer(found, more ? number : null).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>What to send for each title: with its place in this person's library, or how far a request for it is. Null for ones they shouldn't see.</summary>
    private async Task<Func<Title, object?>> MatchAsync(User me, List<Title> all, bool showMissing, PluginConfiguration config, CancellationToken ct)
    {
        var owned = _matcher.Find(me, all);
        IReadOnlyDictionary<string, string> requested = showMissing && _seerr.IsSet(config) && all.Count > owned.Count
            ? await _seerr.RequestedAsync(config, ct).ConfigureAwait(false)
            : new Dictionary<string, string>();
        return t =>
        {
            var id = $"{t.Type}:{t.Id}";
            var have = owned.TryGetValue(id, out var item);
            return !have && !showMissing ? null : new
            {
                type = t.Type,
                id = t.Id,
                name = t.Name,
                year = t.Year,
                overview = t.Overview,
                poster = t.Poster,
                backdrop = t.Backdrop,
                rating = t.Rating,
                note = t.Note,
                date = t.Date,
                itemId = have ? item.ToString("N") : null,
                state = have ? null : requested.GetValueOrDefault(id)
            };
        };
    }

    /// <summary>A logo the administrator chose, rather than the library's picture.</summary>
    private static bool OwnLogo(Network network) => network.Logo is not null && !network.Logo.StartsWith("Items/", StringComparison.Ordinal);

    /// <summary>A title that isn't in the library: its description, seasons and request state.</summary>
    [HttpGet("Titles/{type}/{id:int}")]
    [Authorize]
    public Task<IActionResult> Details([FromRoute] string type, [FromRoute] int id, CancellationToken ct)
        => ForRequests(type, id, async me => Ok(await _seerr.DetailsAsync(Config, me.Id, type, id, ct).ConfigureAwait(false)));

    /// <summary>Requests a title in the signed-in person's own name.</summary>
    [HttpPost("Requests")]
    [Authorize]
    public Task<IActionResult> MakeRequest([FromBody] RequestBody body, CancellationToken ct)
        => ForRequests(body.Type, body.Id, async me =>
        {
            var seasons = body.Seasons.Where(s => s is > 0 and < 1000).Distinct().Order().ToList();
            if (body.Type == "tv" && seasons.Count == 0)
            {
                return BadRequest(new { message = "Choose at least one season." });
            }

            return Ok(new { state = await _seerr.RequestAsync(Config, me.Id, body.Type, body.Id, seasons, ct).ConfigureAwait(false) });
        });

    /// <summary>Browsers fetch images without Jellyfin's sign-in, so this is open. File names are random.</summary>
    [AllowAnonymous]
    [HttpGet("Images/{fileName}")]
    public ActionResult GetImage([FromRoute] string fileName)
    {
        if (!ImageStore.IsValidFileName(fileName) || Path.Combine(ImageStore.Folder, fileName) is not { } path || !System.IO.File.Exists(path))
        {
            return NotFound();
        }

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        // Opening an SVG's address directly could run scripts in it. This blocks them.
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; img-src data:; sandbox";
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return PhysicalFile(path, ImageStore.GetContentType(fileName));
    }

    // ---- Settings page ----

    /// <summary>Every network for the settings page, and what the settings add up to.</summary>
    [Authorize(Policy = "RequiresElevation")]
    [HttpGet("Admin/State")]
    public IActionResult State()
    {
        Response.Headers.CacheControl = "no-store";
        if (Me is not { } me)
        {
            return BadRequest();
        }

        var all = _networks.All(me, Config);
        var streaming = all.Count(n => n.Visible && n.Service is not null);
        return Ok(new
        {
            networks = all.Select(n => new { key = n.Key, name = n.Name, colour = n.Colour, logo = n.Logo, art = OwnLogo(n) ? null : _logos.Find(n), icon = OwnLogo(n) ? null : _logos.Icon(n), show = n.Show, shows = n.Shows, movies = n.Movies, visible = n.Visible, names = n.Names, streaming = n.Service is not null }),
            usualOrder = NetworkList.UsualOrder(all, PageSource.Country(Config)).Select(n => n.Key),
            seerrSources = _source.Available(),
            streamingUsed = _streaming.UsedThisMonth,
            streamingNetworks = streaming,
            streamingDays = PageSource.StreamingLifetime(Config, streaming).TotalDays
        });
    }

    [Authorize(Policy = "RequiresElevation")]
    [HttpPost("Admin/TestSeerr")]
    public Task<IActionResult> TestSeerr([FromBody] PluginConfiguration config, CancellationToken ct)
        => Readable(async () => Ok(new { message = $"Connected to Seerr {await _seerr.TestAsync(config, ct).ConfigureAwait(false)}." }));

    [Authorize(Policy = "RequiresElevation")]
    [HttpPost("Admin/TestStreaming")]
    public Task<IActionResult> TestStreaming([FromBody] PluginConfiguration config, CancellationToken ct)
        => Readable(async () => Ok(new { message = $"The key works. {await _streaming.TestAsync(config, ct).ConfigureAwait(false)} services in {PageSource.Country(config)}." }));

    /// <summary>Whether all networks have a tab in the header, which plugin shows it, and whether the row can be a home screen section.</summary>
    [Authorize(Policy = "RequiresElevation")]
    [HttpGet("Admin/HeaderTab")]
    public IActionResult GetHeaderTab()
    {
        Response.Headers.CacheControl = "no-store";
        var (state, plugin) = HeaderTab.Get();
        return Ok(new { state, plugin = plugin ?? string.Empty, homeSections = NetworkSection.IsAvailable });
    }

    [Authorize(Policy = "RequiresElevation")]
    [HttpPost("Admin/HeaderTab")]
    public IActionResult SetHeaderTab([FromQuery] bool on)
        => HeaderTab.Set(on, Config.MenuTitle) ? GetHeaderTab() : BadRequest(new { message = "The tab needs the Tabs and Menus plugin." });

    [Authorize(Policy = "RequiresElevation")]
    [HttpPost("Admin/Refresh")]
    public IActionResult Refresh()
    {
        _pages.Clear();
        return NoContent();
    }

    /// <summary>The raw image bytes are the request body.</summary>
    [Authorize(Policy = "RequiresElevation")]
    [HttpPost("Images")]
    [RequestSizeLimit(ImageStore.MaxBytes)]
    public async Task<ActionResult> UploadImage()
    {
        using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer, HttpContext.RequestAborted).ConfigureAwait(false);
        var data = buffer.ToArray();
        var extension = ImageStore.DetectExtension(data);
        if (extension is null)
        {
            return BadRequest(new { message = "Only PNG, JPEG, GIF, WebP, SVG and ICO images are supported." });
        }

        if (extension == "png" && !ImageStore.IsCompletePng(data))
        {
            return BadRequest(new { message = "This PNG file is incomplete or damaged." });
        }

        return Ok(new { url = ImageStore.UrlPrefix + ImageStore.Save(data, extension) });
    }

    private Task<IActionResult> ForRequests(string type, int id, Func<User, Task<IActionResult>> answer)
    {
        Response.Headers.CacheControl = "no-store";
        var config = Config;
        if (Me is not { } me || type is not ("tv" or "movie") || id <= 0)
        {
            return Task.FromResult<IActionResult>(BadRequest());
        }

        // The same people who can't see missing titles can't ask for them here either.
        return config.Enabled && config.AllowRequests && config.ShowMissing && !LibraryMatcher.IsRestricted(me)
            ? Readable(() => answer(me))
            : Task.FromResult<IActionResult>(StatusCode(StatusCodes.Status403Forbidden, new { message = "Requests are turned off here." }));
    }

    private async Task<IActionResult> Readable(Func<Task<IActionResult>> answer)
    {
        try
        {
            return await answer().ConfigureAwait(false);
        }
        catch (ReadableException ex)
        {
            return StatusCode(ex.Status, new { message = ex.Message });
        }
    }

    private IActionResult Asset(string name, string type)
    {
        Response.Headers.CacheControl = "no-cache";
        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Jellyfin.Plugin.NetworkPages.Web." + name);
        return stream is null ? NotFound() : File(stream, type);
    }
}
