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

    private readonly NetworkList _networks;
    private readonly PageSource _pages;
    private readonly LibraryMatcher _matcher;
    private readonly SeerrClient _seerr;
    private readonly SeerrSource _source;
    private readonly StreamingApi _streaming;
    private readonly IUserManager _users;

    public NetworkPagesController(NetworkList networks, PageSource pages, LibraryMatcher matcher, SeerrClient seerr, SeerrSource source, StreamingApi streaming, IUserManager users)
    {
        _networks = networks;
        _pages = pages;
        _matcher = matcher;
        _seerr = seerr;
        _source = source;
        _streaming = streaming;
        _users = users;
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
            menuCount = Math.Clamp(config.MenuCount, 0, 50),
            look = config.Look == "theme" ? "theme" : "network",
            cards = config.Cards == "wide" ? "wide" : "poster",
            networks = networks.Select(n => new { key = n.Key, name = n.Name, colour = n.Colour, logo = n.Logo, shows = n.Shows, movies = n.Movies, studioIds = n.StudioIds.Select(i => i.ToString("N")) })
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
        var all = rows.Featured.Concat(rows.New).Concat(rows.Popular).ToList();
        var owned = _matcher.Find(me, all);
        var showMissing = config.ShowMissing && !LibraryMatcher.IsRestricted(me);
        IReadOnlyDictionary<string, string> requested = showMissing && _seerr.IsSet(config) && all.Count > owned.Count
            ? await _seerr.RequestedAsync(config, ct).ConfigureAwait(false)
            : new Dictionary<string, string>();

        IEnumerable<object> Shown(IEnumerable<Title> titles) => titles
            .Select(t => (Title: t, Id: $"{t.Type}:{t.Id}"))
            .Where(t => showMissing || owned.ContainsKey(t.Id))
            .Select(t => new
            {
                type = t.Title.Type,
                id = t.Title.Id,
                name = t.Title.Name,
                year = t.Title.Year,
                overview = t.Title.Overview,
                poster = t.Title.Poster,
                backdrop = t.Title.Backdrop,
                rating = t.Title.Rating,
                note = t.Title.Note,
                date = t.Title.Date,
                itemId = owned.TryGetValue(t.Id, out var item) ? item.ToString("N") : null,
                state = owned.ContainsKey(t.Id) ? null : requested.GetValueOrDefault(t.Id)
            });

        var order = (config.Rows ?? new()).Where(r => AllRows.Contains(r)).Distinct().ToArray();
        return Ok(new
        {
            key = network.Key,
            order = order.Length > 0 ? order : AllRows,
            featured = Shown(rows.Featured),
            @new = Shown(rows.New),
            popular = Shown(rows.Popular),
            newSource = rows.NewSource,
            popularSource = rows.PopularSource,
            canRequest = config.AllowRequests && showMissing && _seerr.IsSet(config)
        });
    }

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
            networks = all.Select(n => new { key = n.Key, name = n.Name, colour = n.Colour, logo = n.Logo, show = n.Show, shows = n.Shows, movies = n.Movies, visible = n.Visible, names = n.Names, streaming = n.Service is not null }),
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
