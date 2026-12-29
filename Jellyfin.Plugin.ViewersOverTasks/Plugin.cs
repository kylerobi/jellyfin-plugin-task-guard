using Jellyfin.Plugin.ViewersOverTasks.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.ViewersOverTasks;

/// <summary>Makes heavy background work wait while people are watching.</summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    // Plugins register their services in name order. This name must stay after "Intro Skipper", or its service can't be wrapped.
    public override string Name => "Viewers Over Tasks";

    public override string Description => "Pauses trickplay images and media segment scans while people are watching.";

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
}
