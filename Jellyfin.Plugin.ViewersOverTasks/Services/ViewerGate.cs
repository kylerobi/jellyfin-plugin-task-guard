using System.Collections.Concurrent;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.ViewersOverTasks.Configuration;
using MediaBrowser.Controller.Session;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ViewersOverTasks.Services;

/// <summary>Knows whether anyone is watching, and keeps background work waiting while they are.</summary>
/// <remarks>The session manager is fetched late: it depends, through other services, on the trickplay manager that waits here.</remarks>
public sealed class ViewerGate(IServiceProvider services, ILogger<ViewerGate> logger) : BackgroundService
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan FinishWithin = TimeSpan.FromMinutes(1);

    private readonly Lock _lock = new();
    private readonly ConcurrentDictionary<long, Waiting> _waiting = new();
    private long _nextId;

    // After a start, apps that were playing need a moment to report again, so begin as "just stopped".
    private DateTime _lastWatched = DateTime.UtcNow;
    private DateTime? _watchingSince;
    private bool _held = true;
    private bool _runAnyway;
    private TaskCompletionSource _released = NewSource();
    private CancellationTokenSource _stop = new();

    /// <summary>Gets or sets a value indicating whether Intro Skipper was found when Jellyfin started.</summary>
    public static bool IntroSkipperFound { get; set; }

    private static PluginConfiguration Settings => Plugin.Instance?.Configuration ?? new PluginConfiguration();

    /// <summary>Returns once the work may start.</summary>
    /// <param name="kind">The kind of work.</param>
    /// <param name="name">What is waiting, for the plugin's page.</param>
    /// <param name="wanted">Whether this kind of work should wait at all; asked again while waiting, as settings can change.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    public async Task WaitAsync(string kind, string? name, Func<PluginConfiguration, bool> wanted, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!wanted(Settings) || !Update(out var released))
        {
            return;
        }

        var id = Interlocked.Increment(ref _nextId);
        _waiting[id] = new Waiting(kind, name ?? string.Empty);
        try
        {
            do
            {
                // Looks again now and then, in case this kind of work was turned off in the settings.
                await Task.WhenAny(released, Task.Delay(TimeSpan.FromSeconds(10), cancellationToken)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
            }
            while (wanted(Settings) && Update(out released));
        }
        finally
        {
            _waiting.TryRemove(id, out _);
        }
    }

    /// <summary>Gets a token that is cancelled once someone has been watching for a minute. Ask for it after <see cref="WaitAsync"/>.</summary>
    public CancellationToken StopToken
    {
        get
        {
            lock (_lock)
            {
                return _stop.Token;
            }
        }
    }

    public GateStatus GetStatus()
    {
        var held = Update(out _);
        var waiting = _waiting.Values.GroupBy(w => w.Kind, StringComparer.Ordinal)
            .Select(g => new WaitingKind(g.Key, g.First().Name, g.Count())).OrderBy(w => w.Kind, StringComparer.Ordinal).ToList();
        lock (_lock)
        {
            return new GateStatus(held, CountWatching(), _runAnyway, IntroSkipperFound, waiting);
        }
    }

    /// <summary>Lets everything run although someone is watching, until the next time nobody is.</summary>
    public void SetRunAnyway(bool value)
    {
        lock (_lock)
        {
            _runAnyway = value;
        }

        Update(out _);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CheckEvery);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    Update(out _);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Checking who is watching failed");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The server is stopping.
        }
    }

    private static TaskCompletionSource NewSource() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int CountWatching()
    {
        var paused = TimeSpan.FromMinutes(Math.Clamp(Settings.PausedMinutes, 0, 1440));
        var now = DateTime.UtcNow;
        return services.GetRequiredService<ISessionManager>().Sessions.Count(s =>
            s.NowPlayingItem is { MediaType: MediaType.Video }
            && !(s.PlayState?.IsPaused == true && now - (s.LastPausedDate ?? now) >= paused));
    }

    /// <summary>Looks who is watching now. Returns whether work must wait.</summary>
    private bool Update(out Task released)
    {
        CancellationTokenSource? stop = null;
        TaskCompletionSource? release = null;
        bool held;
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            var watching = CountWatching();
            if (watching > 0)
            {
                _lastWatched = now;
                _watchingSince ??= now;
            }
            else
            {
                _watchingSince = null;
            }

            var busy = watching > 0 || now - _lastWatched < TimeSpan.FromMinutes(Math.Clamp(Settings.ResumeAfterMinutes, 0, 1440));
            if (!busy)
            {
                _runAnyway = false;
            }

            held = busy && !_runAnyway;
            if (held && !_held)
            {
                logger.LogInformation("Someone is watching: background work waits");
                _released = NewSource();
            }
            else if (!held && _held)
            {
                logger.LogInformation("{Reason}: background work carries on", _runAnyway ? "Allowed by an administrator" : "Nobody is watching");
                release = _released;
                if (_stop.IsCancellationRequested)
                {
                    _stop = new CancellationTokenSource();
                }
            }

            _held = held;
            released = _released.Task;
            if (held && Settings.StopRunning && now - _watchingSince >= FinishWithin && !_stop.IsCancellationRequested)
            {
                stop = _stop;
            }
        }

        // Outside the lock: both run other people's code.
        release?.TrySetResult();
        stop?.Cancel();
        return held;
    }

    private sealed record Waiting(string Kind, string Name);
}

/// <summary>What the plugin's page shows.</summary>
public sealed record GateStatus(bool Held, int Watching, bool RunAnyway, bool IntroSkipper, IReadOnlyList<WaitingKind> Waiting);

/// <summary>One kind of work that is waiting.</summary>
public sealed record WaitingKind(string Kind, string Next, int Count);
