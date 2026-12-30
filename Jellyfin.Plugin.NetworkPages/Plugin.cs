using Jellyfin.Plugin.NetworkPages.Configuration;
using Jellyfin.Plugin.NetworkPages.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.NetworkPages;

/// <summary>
/// Adds a page for each TV network and streaming platform to the web client, with what's new, featured and popular there.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public const string PluginGuid = "c22e8b9d-6165-4acf-9e3e-a814915ccba3";

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        PrivateFile.Restrict(ConfigurationFilePath);
    }

    public static Plugin? Instance { get; private set; }

    /// <summary>The settings hold the Seerr key, so keep the file private however it was created.</summary>
    public override void SaveConfiguration(PluginConfiguration config)
    {
        base.SaveConfiguration(config);
        PrivateFile.Restrict(ConfigurationFilePath);
    }

    /// <summary>Saving the settings also deletes uploaded logos that no network uses any more.</summary>
    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        base.UpdateConfiguration(configuration);
        try
        {
            ImageStore.DeleteUnreferenced(Configuration.Networks.Select(n => n.Logo ?? string.Empty));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the next save.
        }
    }

    /// <summary>Without this plugin, its tab in the header would be empty.</summary>
    public override void OnUninstalling()
    {
        try
        {
            HeaderTab.Set(false, string.Empty);
        }
        catch (Exception)
        {
            // Uninstalling goes on. The tab can be deleted in Tabs and Menus.
        }

        base.OnUninstalling();
    }

    public override string Name => "Network Pages";

    public override string Description => "A page for each TV network and streaming platform, with what's new, featured and popular there, your own titles from it, and links in the left menu.";

    public override Guid Id => Guid.Parse(PluginGuid);

    public IEnumerable<PluginPageInfo> GetPages()
    {
        return new[]
        {
            new PluginPageInfo
            {
                Name = Name,
                DisplayName = "Network Pages",
                EmbeddedResourcePath = $"{GetType().Namespace}.Web.configPage.html",
                EnableInMainMenu = true,
                MenuIcon = "connected_tv"
            }
        };
    }
}
