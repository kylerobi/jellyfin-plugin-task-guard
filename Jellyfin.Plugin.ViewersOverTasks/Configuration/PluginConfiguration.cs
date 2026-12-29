using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.ViewersOverTasks.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    public bool HoldTrickplay { get; set; } = true;

    public bool HoldSegments { get; set; } = true;

    public bool HoldIntroSkipper { get; set; } = true;

    public bool HoldChapterImages { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether refreshing the TV guide and channel lists waits to start.</summary>
    public bool HoldLiveTv { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether library scans wait to start. Off, as new videos can show up later because of it.</summary>
    public bool HoldLibraryScan { get; set; }

    /// <summary>Gets or sets after how many hours a task that waits to start does so anyway. 0 means never.</summary>
    public int StartAnywayAfterHours { get; set; } = 6;

    /// <summary>Gets or sets a value indicating whether tasks that were running when Jellyfin stopped are started again.</summary>
    public bool RestartInterrupted { get; set; }

    /// <summary>Gets or sets after how many crashes in a row while a task was running that task is kept from running. 0 means never.</summary>
    public int BlockAfterCrashes { get; set; } = 2;

    /// <summary>Gets or sets a value indicating whether a trickplay video still being worked on a minute after someone starts watching is stopped, and done again later.</summary>
    public bool StopRunning { get; set; } = true;

    /// <summary>Gets or sets how long nobody must have been watching before work carries on.</summary>
    public int ResumeAfterMinutes { get; set; } = 2;

    /// <summary>Gets or sets how long a paused video still counts as watching.</summary>
    public int PausedMinutes { get; set; } = 10;
}
