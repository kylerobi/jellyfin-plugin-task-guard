using System.Diagnostics;
using Jellyfin.Plugin.ViewersOverTasks.Configuration;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ViewersOverTasks.Services;

/// <summary>Keeps tasks that can't pause halfway from starting while someone is watching.</summary>
/// <remarks>
/// Jellyfin announces a task on the task's own thread, right before running it, so not returning from the announcement holds it.
/// The task counts as running meanwhile, so it can be cancelled as usual. An exception from here would leave it stuck for good.
/// </remarks>
public sealed class TaskStartHolder(ITaskManager tasks, ViewerGate gate, InterruptedTasks running, IServiceProvider services, ILogger<TaskStartHolder> logger) : IHostedService
{
    // Jellyfin gives a task two seconds to end when the server stops.
    private static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(500);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Makes Jellyfin's own listener subscribe first. Otherwise the Dashboard would only hear of a task once it's let go.
        services.GetService<IWebSocketManager>();
        tasks.TaskExecuting += OnTaskExecuting;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        tasks.TaskExecuting -= OnTaskExecuting;
        return Task.CompletedTask;
    }

    private static (string Kind, Func<PluginConfiguration, bool> Wanted)? Find(IScheduledTask task) => task.Key switch
    {
        "RefreshLibrary" => ("Library scan", s => s.HoldLibraryScan),
        "RefreshGuide" => ("Live TV refresh", s => s.HoldLiveTv),

        // Channel plugins put their refresh tasks in the same category. Their quick clean-ups there needn't wait.
        _ when task.Category == "Live TV" && task.Key.Contains("Refresh", StringComparison.OrdinalIgnoreCase) => ("Live TV refresh", s => s.HoldLiveTv),
        _ => null,
    };

    private void OnTaskExecuting(object? sender, Jellyfin.Data.Events.GenericEventArgs<IScheduledTaskWorker> e)
    {
        try
        {
            if (Find(e.Argument.ScheduledTask) is var (kind, wanted))
            {
                HoldAsync(e.Argument, kind, wanted).GetAwaiter().GetResult();
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't make a task wait; it starts now");
        }

        try
        {
            // A task that was cancelled meanwhile has nothing left to do.
            if (e.Argument.State == TaskState.Running)
            {
                running.Working(e.Argument.ScheduledTask.Key);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't note that a task has started");
        }
    }

    private async Task HoldAsync(IScheduledTaskWorker worker, string kind, Func<PluginConfiguration, bool> wanted)
    {
        using var end = new CancellationTokenSource();
        var since = Stopwatch.StartNew();
        var wait = gate.WaitAsync(kind, worker.Name, wanted, end.Token);
        while (await Task.WhenAny(wait, Task.Delay(LookEvery)).ConfigureAwait(false) != wait)
        {
            if (worker.State != TaskState.Running)
            {
                break;
            }

            var hours = Plugin.Instance?.Configuration.StartAnywayAfterHours ?? 0;
            if (hours > 0 && since.Elapsed >= TimeSpan.FromHours(hours))
            {
                logger.LogInformation("{Name} has waited {Hours} hours and starts although someone is watching", worker.Name, hours);
                break;
            }
        }

        await end.CancelAsync().ConfigureAwait(false);
        await wait.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (wait.IsFaulted)
        {
            logger.LogError(wait.Exception, "Couldn't make {Name} wait; it starts now", worker.Name);
        }
    }
}
