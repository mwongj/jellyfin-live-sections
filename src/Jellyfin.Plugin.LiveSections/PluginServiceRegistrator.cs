using Jellyfin.Plugin.LiveSections.Filters;
using Jellyfin.Plugin.LiveSections.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.LiveSections;

public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton(TimeProvider.System);
        serviceCollection.AddSingleton<ChannelGroupResolver>();
        serviceCollection.AddSingleton<EventMemory>();
        serviceCollection.AddSingleton<SectionQueryService>();
        serviceCollection.AddSingleton<SectionItemsFilter>();
        serviceCollection.AddSingleton<LiveBadgeFilter>();
        serviceCollection.AddHostedService<SectionCollectionManager>();
        serviceCollection.AddHostedService<EventWatcher>();
        serviceCollection.AddHostedService<GuideFreshener>();
        serviceCollection.Configure<MvcOptions>(options => 
        {
            options.Filters.AddService<SectionItemsFilter>();
            options.Filters.AddService<LiveBadgeFilter>();
        });
    }
}
