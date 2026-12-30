using System.Reflection;
using System.Text.Json;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.NetworkPages.Services;

/// <summary>
/// Offers the networks as a section in the Home Screen Sections plugin, which lists it with its own sections. Whether and where it shows is
/// set over there. In the web client, client.js draws the row of networks in its place; other apps that use that plugin get <see cref="GetResults"/>.
/// </summary>
public class NetworkSection
{
    /// <summary>Also the class of the section on the home screen, so it can't start with a digit. client.js and client.css know it.</summary>
    private const string Id = "NetworkPagesRow";

    private const int MaxNetworks = 20;

    private readonly NetworkList _networks;
    private readonly IUserManager _users;
    private readonly ILibraryManager _library;
    private readonly IDtoService _dto;

    public NetworkSection(NetworkList networks, IUserManager users, ILibraryManager library, IDtoService dto)
    {
        _networks = networks;
        _users = users;
        _library = library;
        _dto = dto;
    }

    /// <summary>What that plugin asks with. It fills this in by name.</summary>
    public class Request
    {
        public Guid UserId { get; set; }
    }

    public static bool IsAvailable => Register() is not null;

    /// <summary>Called by Home Screen Sections, by name.</summary>
    public QueryResult<BaseItemDto> GetResults(Request request)
    {
        var config = Plugin.Instance!.Configuration;
        if (!config.Enabled || _users.GetUserById(request.UserId) is not { } user)
        {
            return new QueryResult<BaseItemDto>();
        }

        var studios = _networks.ForUser(user, config)
            .Select(n => n.StudioIds.Count > 0 ? _library.GetItemById(n.StudioIds[0]) : null)
            .OfType<MediaBrowser.Controller.Entities.BaseItem>()
            .Take(MaxNetworks)
            .ToList();
        return new QueryResult<BaseItemDto>(_dto.GetBaseItemDtos(studios, new DtoOptions(false), user));
    }

    /// <summary>Adds the section to that plugin's list. It forgets it when Jellyfin stops. False when that plugin isn't there.</summary>
    internal static bool Add(string name)
    {
        if (Register() is not { } register)
        {
            return false;
        }

        var section = JsonSerializer.Serialize(new
        {
            id = Id,
            displayText = string.IsNullOrWhiteSpace(name) ? "Networks" : name.Trim(),
            limit = 1,
            resultsAssembly = typeof(NetworkSection).Assembly.FullName,
            resultsClass = typeof(NetworkSection).FullName,
            resultsMethod = nameof(GetResults)
        });

        // It takes a JObject, from the copy of Newtonsoft.Json that it uses itself.
        var json = register.GetParameters()[0].ParameterType;
        register.Invoke(null, new[] { json.GetMethod("Parse", new[] { typeof(string) })!.Invoke(null, new object[] { section }) });
        return true;
    }

    private static MethodInfo? Register() => AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => a.GetName().Name == "Jellyfin.Plugin.HomeScreenSections")
        .OrderByDescending(a => a.GetName().Version)
        .Where(a => a.GetType("Jellyfin.Plugin.HomeScreenSections.HomeScreenSectionsPlugin")?.GetProperty("Instance")?.GetValue(null) is not null)
        .Select(a => a.GetType("Jellyfin.Plugin.HomeScreenSections.PluginInterface")?.GetMethod("RegisterSection"))
        .FirstOrDefault(m => m?.GetParameters().Length == 1);
}

/// <summary>Adds the section when Jellyfin starts. By then every plugin is loaded.</summary>
public class NetworkSectionStartup : IHostedService
{
    private readonly ILogger<NetworkSectionStartup> _logger;

    public NetworkSectionStartup(ILogger<NetworkSectionStartup> logger)
    {
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            NetworkSection.Add(Plugin.Instance?.Configuration.MenuTitle ?? string.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Network Pages couldn't offer its row to Home Screen Sections");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
