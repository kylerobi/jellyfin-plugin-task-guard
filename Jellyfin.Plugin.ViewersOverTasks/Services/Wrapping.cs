using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.ViewersOverTasks.Services;

public static class Wrapping
{
    /// <summary>The key each original service is kept under.</summary>
    public const string OriginalKey = "ViewersOverTasks.Original";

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
        services.Add(new ServiceDescriptor(
            service,
            OriginalKey,
            (provider, _) => original.ImplementationInstance
                ?? original.ImplementationFactory?.Invoke(provider)
                ?? ActivatorUtilities.CreateInstance(provider, original.ImplementationType!),
            original.Lifetime));
        services.Add(new ServiceDescriptor(service, provider => standIn(provider.GetRequiredKeyedService(service, OriginalKey), provider), original.Lifetime));
        return true;
    }
}
