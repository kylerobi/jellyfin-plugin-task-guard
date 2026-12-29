using System.Text.Json;
using Jellyfin.Data.Events;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ViewersOverTasks.Services;

/// <summary>Remembers which tasks are running, and starts those again that a restart or crash of Jellyfin cut off.</summary>
/// <remarks>
/// The list is kept in a file, as Jellyfin only records an interruption when it could stop in an orderly way.
/// A task that brings Jellyfin down must not do so over and over, see <see cref="WasInterrupted"/>.
/// </remarks>
public sealed class InterruptedTasks(ITaskManager tasks, ViewerGate gate, IApplicationPaths paths, ILogger<InterruptedTasks> logger) : BackgroundService
{
    // Leaves tasks that run at startup, and plugins that carry on by themselves, time to do so.
    private static readonly TimeSpan SettleFor = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan TooSoon = TimeSpan.FromMinutes(2);

    private static readonly string[] StopsServer = ["restart", "reboot", "shutdown"];

    private readonly string _file = Path.Combine(paths.PluginConfigurationsPath, "ViewersOverTasks", "running.json");
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Run> _running = new(StringComparer.Ordinal);
    private readonly HashSet<string> _restarting = new(StringComparer.Ordinal);

    // Cut off earlier and not started again yet. Stays in the file, so a second restart doesn't lose them.
    private Dictionary<string, Run> _left = new(StringComparer.Ordinal);

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _left = Load();
        tasks.TaskExecuting += OnTaskExecuting;
        tasks.TaskCompleted += OnTaskCompleted;
        return base.StartAsync(cancellationToken);
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        // Jellyfin cuts off running tasks after this, so they stay in the file.
        tasks.TaskExecuting -= OnTaskExecuting;
        tasks.TaskCompleted -= OnTaskCompleted;
        return base.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Jellyfin adds its tasks after this service has started.
            while (tasks.ScheduledTasks.Count == 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken).ConfigureAwait(false);
            }

            var workers = Choose();
            if (workers.Count == 0)
            {
                return;
            }

            await Task.Delay(SettleFor, stoppingToken).ConfigureAwait(false);
            await Task.WhenAll(workers.Select(w => RestartAsync(w, stoppingToken))).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Jellyfin is stopping.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't start interrupted tasks again");
        }
    }

    private static bool IsOn() => Plugin.Instance?.Configuration.RestartInterrupted == true;

    /// <summary>Keeps only the tasks that should start again.</summary>
    private List<IScheduledTaskWorker> Choose()
    {
        lock (_lock)
        {
            var chosen = IsOn()
                ? tasks.ScheduledTasks.Where(w => _left.TryGetValue(w.ScheduledTask.Key, out var run) && WasInterrupted(w, run)).ToList()
                : [];
            _left = chosen.DistinctBy(w => w.ScheduledTask.Key, StringComparer.Ordinal)
                .ToDictionary(w => w.ScheduledTask.Key, w => _left[w.ScheduledTask.Key] with { Waiting = true }, StringComparer.Ordinal);
            Save();
            return chosen;
        }
    }

    private bool WasInterrupted(IScheduledTaskWorker worker, Run run)
    {
        if (worker.ScheduledTask is IConfigurableScheduledTask { IsEnabled: false })
        {
            return false;
        }

        if (run.Waiting)
        {
            return true;
        }

        var last = worker.LastExecutionResult;
        var recorded = last is not null && last.EndTimeUtc >= run.Started;
        if (recorded && last!.Status != TaskCompletionStatus.Aborted)
        {
            return false;
        }

        // Jellyfin crashed, or went down right away, while running a task that was started again. The task may be the cause.
        if (run.Restarted && (!recorded || last!.EndTimeUtc - run.Started < TooSoon))
        {
            logger.LogWarning("{Name} was interrupted again after it was started again, so it's left alone until its next run", worker.Name);
            return false;
        }

        return true;
    }

    private async Task RestartAsync(IScheduledTaskWorker worker, CancellationToken stoppingToken)
    {
        var key = worker.ScheduledTask.Key;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        if (Plugin.Instance?.Configuration.StartAnywayAfterHours is > 0 and var hours)
        {
            limit.CancelAfter(TimeSpan.FromHours(hours));
        }

        try
        {
            await gate.WaitAsync("Interrupted by a restart", worker.Name, _ => IsOn() && IsLeft(key), limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            // Waited long enough.
        }

        lock (_lock)
        {
            // Not left means it has run on its own in the meantime.
            if (!_left.Remove(key))
            {
                return;
            }

            Save();
            if (!IsOn() || worker.State != TaskState.Idle)
            {
                return;
            }

            _restarting.Add(key);
        }

        logger.LogInformation("Starting {Name} again, as Jellyfin stopped while it was running", worker.Name);
        var longest = worker.Triggers.Select(t => t.MaxRuntimeTicks).FirstOrDefault(t => t is not null);
        tasks.QueueScheduledTask(worker.ScheduledTask, new TaskOptions { MaxRuntimeTicks = longest });
    }

    private bool IsLeft(string key)
    {
        lock (_lock)
        {
            return _left.ContainsKey(key);
        }
    }

    // Runs on the task's own thread. An exception from here would leave the task stuck.
    private void OnTaskExecuting(object? sender, GenericEventArgs<IScheduledTaskWorker> e)
    {
        try
        {
            var key = e.Argument.ScheduledTask.Key;
            if (StopsServer.Any(word => key.Contains(word, StringComparison.OrdinalIgnoreCase) || e.Argument.Name.Contains(word, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            lock (_lock)
            {
                _left.Remove(key);
                _running[key] = new Run(key, DateTime.UtcNow, _restarting.Remove(key), false);
                Save();
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't remember a running task");
        }
    }

    private void OnTaskCompleted(object? sender, TaskCompletionEventArgs e)
    {
        try
        {
            lock (_lock)
            {
                if (_running.Remove(e.Task.ScheduledTask.Key))
                {
                    Save();
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't remember that a task has ended");
        }
    }

    private Dictionary<string, Run> Load()
    {
        try
        {
            if (File.Exists(_file))
            {
                return (JsonSerializer.Deserialize<List<Run>>(File.ReadAllText(_file)) ?? [])
                    .Where(r => !string.IsNullOrEmpty(r?.Key))
                    .DistinctBy(r => r.Key, StringComparer.Ordinal)
                    .ToDictionary(r => r.Key, StringComparer.Ordinal);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(ex, "Couldn't read which tasks were running");
        }

        return new(StringComparer.Ordinal);
    }

    // Written next to the old file and then moved, so a crash can't leave half a file.
    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file + ".new", JsonSerializer.Serialize(_left.Values.Concat(_running.Values)));
            File.Move(_file + ".new", _file, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Couldn't save which tasks are running");
        }
    }

    /// <param name="Key">The task's key.</param>
    /// <param name="Started">When it started.</param>
    /// <param name="Restarted">Whether this plugin started it, after an interruption.</param>
    /// <param name="Waiting">Whether it was already found to be interrupted, and still has to start again.</param>
    private sealed record Run(string Key, DateTime Started, bool Restarted, bool Waiting);
}
