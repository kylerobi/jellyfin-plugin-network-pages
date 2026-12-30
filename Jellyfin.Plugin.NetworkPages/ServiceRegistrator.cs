using Jellyfin.Plugin.NetworkPages.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.NetworkPages;

public class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddTransient<SameHostRedirects>();
        serviceCollection.AddHttpClient(SameHostRedirects.ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .AddHttpMessageHandler<SameHostRedirects>();
        serviceCollection.AddSingleton<SeerrSource>();
        serviceCollection.AddSingleton<SeerrClient>();
        serviceCollection.AddSingleton<StreamingApi>();
        serviceCollection.AddSingleton<NetworkList>();
        serviceCollection.AddSingleton<PageSource>();
        serviceCollection.AddSingleton<LogoSource>();
        serviceCollection.AddSingleton<LibraryMatcher>();
        serviceCollection.AddSingleton<WebHooks>();
        serviceCollection.AddTransient<IStartupFilter, WebHooksStartupFilter>();
        serviceCollection.AddHostedService<NetworkSectionStartup>();
    }
}
