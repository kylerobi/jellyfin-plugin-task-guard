using Jellyfin.Plugin.ViewersOverTasks.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller.Trickplay;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.ViewersOverTasks;

public class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<ViewerGate>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<ViewerGate>());
        Wrapping.Wrap(serviceCollection, typeof(ITrickplayManager), (inner, provider) => ActivatorUtilities.CreateInstance<HeldTrickplayManager>(provider, inner));
        Wrapping.Wrap(serviceCollection, typeof(IMediaSegmentManager), (inner, provider) => ActivatorUtilities.CreateInstance<HeldSegmentManager>(provider, inner));
        IntroSkipperProxy.Wrap(serviceCollection);
    }
}
