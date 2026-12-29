using Jellyfin.Plugin.TaskGuard.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller.Trickplay;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.TaskGuard;

public class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddHostedService<OldNameRemover>();
        serviceCollection.AddSingleton<ViewerGate>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<ViewerGate>());

        // Before the holder, which keeps later listeners waiting as long as it holds a task.
        serviceCollection.AddSingleton<InterruptedTasks>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<InterruptedTasks>());
        serviceCollection.AddHostedService<TaskStartHolder>();
        Wrapping.Wrap(serviceCollection, typeof(ITrickplayManager), (inner, provider) => ActivatorUtilities.CreateInstance<HeldTrickplayManager>(provider, inner));
        Wrapping.Wrap(serviceCollection, typeof(IMediaSegmentManager), (inner, provider) => ActivatorUtilities.CreateInstance<HeldSegmentManager>(provider, inner));
        Wrapping.Wrap(serviceCollection, typeof(IChapterManager), (inner, provider) => ActivatorUtilities.CreateInstance<HeldChapterManager>(provider, inner));
        IntroSkipperProxy.Wrap(serviceCollection);
    }
}
