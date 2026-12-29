using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.ViewersOverTasks.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    public bool HoldTrickplay { get; set; } = true;

    public bool HoldSegments { get; set; } = true;

    public bool HoldIntroSkipper { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether a trickplay video still being worked on a minute after someone starts watching is stopped, and done again later.</summary>
    public bool StopRunning { get; set; } = true;

    /// <summary>Gets or sets how long nobody must have been watching before work carries on.</summary>
    public int ResumeAfterMinutes { get; set; } = 2;

    /// <summary>Gets or sets how long a paused video still counts as watching.</summary>
    public int PausedMinutes { get; set; } = 10;
}
