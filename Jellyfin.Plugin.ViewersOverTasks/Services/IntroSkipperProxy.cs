using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.ViewersOverTasks.Services;

/// <summary>
/// Stands in for the part of Intro Skipper that starts ffmpeg, so its analysis waits for viewers between two ffmpeg runs.
/// Found by name, as this plugin can't refer to Intro Skipper. Without it, or if it changes, Intro Skipper just runs as usual.
/// </summary>
public class IntroSkipperProxy : DispatchProxy
{
    private static readonly MethodInfo _runTyped = typeof(IntroSkipperProxy).GetMethod(nameof(RunTyped), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private object _inner = null!;
    private ViewerGate _gate = null!;

    public static void Wrap(IServiceCollection services)
    {
        var service = services.LastOrDefault(d => d.ServiceType.Name == "IFFmpegService" && d.ServiceType.Assembly.GetName().Name == "IntroSkipper")?.ServiceType;
        if (service is not { IsInterface: true, IsVisible: true })
        {
            return;
        }

        ViewerGate.IntroSkipperFound = Wrapping.Wrap(services, service, (inner, provider) =>
        {
            var proxy = (IntroSkipperProxy)Create(service, typeof(IntroSkipperProxy));
            proxy._inner = inner;
            proxy._gate = provider.GetRequiredService<ViewerGate>();
            return proxy;
        });
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        var type = targetMethod.ReturnType;

        // The version check answers its settings page and does next to nothing.
        if (!typeof(Task).IsAssignableFrom(type) || targetMethod.Name.StartsWith("Check", StringComparison.Ordinal))
        {
            return Call(targetMethod, args);
        }

        return type.IsGenericType
            ? _runTyped.MakeGenericMethod(type.GetGenericArguments()[0]).Invoke(this, [targetMethod, args])
            : RunAsync(targetMethod, args);
    }

    private object? Call(MethodInfo method, object?[]? args) => method.Invoke(_inner, BindingFlags.DoNotWrapExceptions, null, args, null);

    private Task WaitAsync(object?[]? args)
        => _gate.WaitAsync("Intro Skipper analysis", null, s => s.HoldIntroSkipper, args?.OfType<CancellationToken>().FirstOrDefault() ?? CancellationToken.None);

    private async Task RunAsync(MethodInfo method, object?[]? args)
    {
        await WaitAsync(args).ConfigureAwait(false);
        await ((Task)Call(method, args)!).ConfigureAwait(false);
    }

    private async Task<T> RunTyped<T>(MethodInfo method, object?[]? args)
    {
        await WaitAsync(args).ConfigureAwait(false);
        return await ((Task<T>)Call(method, args)!).ConfigureAwait(false);
    }
}
