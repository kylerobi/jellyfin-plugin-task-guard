using System.Text.Json;
using Jellyfin.Data.Events;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.Activity;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ViewersOverTasks.Services;

/// <summary>
/// Remembers which tasks are running. Starts those again that a restart or crash of Jellyfin cut off, and keeps a task from
/// running that Jellyfin crashed under several times in a row.
/// </summary>
/// <remarks>
/// The list is kept in a file, as Jellyfin only records an interruption when it could stop in an orderly way.
/// A task that brings Jellyfin down must not do so over and over, see <see cref="WasInterrupted"/>.
/// </remarks>
public sealed class InterruptedTasks(ITaskManager tasks, ViewerGate gate, IApplicationPaths paths, IActivityManager activity, ILogger<InterruptedTasks> logger) : BackgroundService
{
    // Leaves tasks that run at startup, and plugins that carry on by themselves, time to do so.
    private static readonly TimeSpan SettleFor = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan TooSoon = TimeSpan.FromMinutes(2);

    private static readonly string[] StopsServer = ["restart", "reboot", "shutdown"];

    private readonly string _file = Path.Combine(paths.PluginConfigurationsPath, "ViewersOverTasks", "running.json");
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Run> _running = new(StringComparer.Ordinal);
    private readonly HashSet<string> _restarting = new(StringComparer.Ordinal);

    // How often in a row Jellyfin crashed while each task was running.
    private readonly Dictionary<string, int> _crashes = new(StringComparer.Ordinal);
    private bool _stopping;

    // Cut off earlier and not started again yet. Stays in the file, so a second restart doesn't lose them.
    private Dictionary<string, Run> _left = new(StringComparer.Ordinal);

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        // Before anything can start: a task that runs at startup could otherwise crash Jellyfin before it's counted.
        var last = Load();
        _left = last.Runs.Where(r => !string.IsNullOrEmpty(r?.Key)).DistinctBy(r => r.Key, StringComparer.Ordinal).ToDictionary(r => r.Key, StringComparer.Ordinal);
        foreach (var (key, count) in last.Crashes)
        {
            _crashes[key] = count;
        }

        // Not when Jellyfin was stopped in an orderly way, or the whole computer went down.
        if (!last.Stopping && last.Boot == Boot())
        {
            foreach (var run in _left.Values.Where(r => r is { Working: true, Waiting: false }))
            {
                _crashes[run.Key] = _crashes.GetValueOrDefault(run.Key) + 1;
                logger.LogWarning("Jellyfin crashed while {Key} was running ({Count} in a row)", run.Key, _crashes[run.Key]);
            }
        }

        // Counted now, so not again if Jellyfin crashes before the list is gone through.
        foreach (var key in _left.Keys.ToList())
        {
            _left[key] = _left[key] with { Working = false };
        }

        Save();
        tasks.TaskExecuting += OnTaskExecuting;
        tasks.TaskCompleted += OnTaskCompleted;
        return base.StartAsync(cancellationToken);
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        // Jellyfin cuts off running tasks after this, so they stay in the file.
        tasks.TaskExecuting -= OnTaskExecuting;
        tasks.TaskCompleted -= OnTaskCompleted;
        lock (_lock)
        {
            _stopping = true;
            Save();
        }

        return base.StopAsync(cancellationToken);
    }

    /// <summary>Notes that a task is done waiting and starts its work.</summary>
    public void Working(string key)
    {
        lock (_lock)
        {
            if (_running.TryGetValue(key, out var run))
            {
                _running[key] = run with { Started = DateTime.UtcNow, Working = true };
                Save();
            }
        }
    }

    /// <summary>Gets the tasks that are kept from running.</summary>
    public IReadOnlyList<BlockedTask> GetBlocked()
    {
        lock (_lock)
        {
            return tasks.ScheduledTasks.Where(w => IsBlocked(w.ScheduledTask.Key))
                .Select(w => new BlockedTask(w.ScheduledTask.Key, w.Name, _crashes[w.ScheduledTask.Key])).ToList();
        }
    }

    /// <summary>Lets a task run again.</summary>
    public void Allow(string key)
    {
        lock (_lock)
        {
            if (_crashes.Remove(key))
            {
                Save();
            }
        }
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

            await ReportAsync().ConfigureAwait(false);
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

    // Which start of the computer this is. Unknown outside Linux.
    private static string? Boot()
    {
        try
        {
            return File.Exists("/proc/sys/kernel/random/boot_id") ? File.ReadAllText("/proc/sys/kernel/random/boot_id").Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private bool IsBlocked(string key)
        => Plugin.Instance?.Configuration.BlockAfterCrashes is > 0 and var limit && _crashes.GetValueOrDefault(key) >= limit;

    // Shown under Alerts on the Dashboard, once per crash.
    private async Task ReportAsync()
    {
        foreach (var task in GetBlocked().Where(t => _left.ContainsKey(t.Key)))
        {
            try
            {
                await activity.CreateAsync(new ActivityLog($"Viewers Over Tasks stopped \"{task.Name}\" from running", "ViewersOverTasks", Guid.Empty)
                {
                    LogSeverity = LogLevel.Error,
                    ShortOverview = $"Jellyfin crashed {task.Crashes} times in a row while it was running. You can allow it again on the Viewers Over Tasks page.",
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Couldn't add to the activity log");
            }
        }
    }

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
        if (worker.ScheduledTask is IConfigurableScheduledTask { IsEnabled: false } || IsBlocked(run.Key))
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
                if (IsBlocked(key))
                {
                    _restarting.Remove(key);
                    Save();
                    logger.LogWarning("{Name} doesn't run, because Jellyfin kept crashing while it was running. Allow it again on this plugin's page", e.Argument.Name);

                    // A task can't be refused here, but it starts already cancelled.
                    tasks.Cancel(e.Argument);
                    return;
                }

                _running[key] = new Run(key, DateTime.UtcNow, _restarting.Remove(key), false, false);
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
                var key = e.Task.ScheduledTask.Key;
                if (_running.Remove(key))
                {
                    if (e.Result.Status == TaskCompletionStatus.Completed)
                    {
                        _crashes.Remove(key);
                    }

                    Save();
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't remember that a task has ended");
        }
    }

    private Saved Load()
    {
        try
        {
            if (File.Exists(_file))
            {
                var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(_file));
                return new Saved(saved?.Runs ?? [], saved?.Crashes ?? [], saved?.Stopping ?? true, saved?.Boot);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(ex, "Couldn't read which tasks were running");
        }

        return new Saved([], [], true, null);
    }

    // Written next to the old file and then moved, so a crash can't leave half a file.
    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file + ".new", JsonSerializer.Serialize(new Saved([.. _left.Values, .. _running.Values], _crashes, _stopping, Boot())));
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
    /// <param name="Working">Whether it was at work, and not held for a viewer.</param>
    private sealed record Run(string Key, DateTime Started, bool Restarted, bool Waiting, bool Working);

    private sealed record Saved(List<Run> Runs, Dictionary<string, int> Crashes, bool Stopping, string? Boot);
}

/// <summary>A task that is kept from running because Jellyfin kept crashing under it.</summary>
public sealed record BlockedTask(string Key, string Name, int Crashes);
