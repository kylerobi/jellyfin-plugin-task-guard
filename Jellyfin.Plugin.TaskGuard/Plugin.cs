using Jellyfin.Plugin.TaskGuard.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.TaskGuard;

/// <summary>Makes heavy background work wait while people are watching, and stops tasks that keep crashing Jellyfin.</summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        KeepOldSettings(applicationPaths.PluginConfigurationsPath);
    }

    public static Plugin? Instance { get; private set; }

    // Plugins register their services in name order. This name must stay after "Intro Skipper", or its service can't be wrapped.
    public override string Name => "Task Guard";

    public override string Description => "Makes heavy tasks wait while people are watching, and stops tasks that keep crashing Jellyfin.";

    public override Guid Id => Guid.Parse("d54f3616-b2e7-4bbb-bfb9-05654f477b0c");

    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new PluginPageInfo
        {
            Name = Name,
            DisplayName = Name,
            EmbeddedResourcePath = $"{GetType().Namespace}.Web.configPage.html",
            EnableInMainMenu = true,
            MenuIcon = "groups"
        }
    ];

    // Betas up to 0.1.0.106 were called Viewers Over Tasks, and kept their files under that name.
    private static void KeepOldSettings(string folder)
    {
        (string Old, string New)[] files =
        [
            ("Jellyfin.Plugin.ViewersOverTasks.xml", "Jellyfin.Plugin.TaskGuard.xml"),
            (Path.Combine("ViewersOverTasks", "running.json"), Path.Combine("TaskGuard", "running.json"))
        ];
        foreach (var (old, current) in files)
        {
            try
            {
                var target = Path.Combine(folder, current);
                if (File.Exists(Path.Combine(folder, old)) && !File.Exists(target))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(Path.Combine(folder, old), target);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Starts with the default settings instead.
            }
        }
    }
}
