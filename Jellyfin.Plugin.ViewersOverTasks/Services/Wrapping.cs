using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.ViewersOverTasks.Services;

public static class Wrapping
{
    /// <summary>Puts a stand-in in front of a registered service. Does nothing when the service isn't registered.</summary>
    public static bool Wrap(IServiceCollection services, Type service, Func<object, IServiceProvider, object> standIn)
    {
        var original = services.LastOrDefault(d => d.ServiceType == service && !d.IsKeyedService);
        if (original is null)
        {
            return false;
        }

        services.Remove(original);

        // Kept as a service of its own, so the provider still disposes it.
        var key = "ViewersOverTasks.Original";
        services.Add(new ServiceDescriptor(
            service,
            key,
            (provider, _) => original.ImplementationInstance
                ?? original.ImplementationFactory?.Invoke(provider)
                ?? ActivatorUtilities.CreateInstance(provider, original.ImplementationType!),
            original.Lifetime));
        services.Add(new ServiceDescriptor(service, provider => standIn(provider.GetRequiredKeyedService(service, key), provider), original.Lifetime));
        return true;
    }
}
