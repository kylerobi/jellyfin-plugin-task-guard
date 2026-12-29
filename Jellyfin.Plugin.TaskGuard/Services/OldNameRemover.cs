using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TaskGuard.Services;

/// <summary>Deletes the version from when this plugin was called Viewers Over Tasks.</summary>
/// <remarks>Jellyfin only clears out old versions with the same name, and otherwise loads the old one again beside this one after a later restart.</remarks>
public sealed class OldNameRemover(IPluginManager plugins, ILogger<OldNameRemover> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var old in plugins.Plugins.Where(p => p.Id == Plugin.Instance?.Id && p.Name == "Viewers Over Tasks" && !string.IsNullOrEmpty(p.Path)).ToList())
        {
            try
            {
                // Removing an active version makes Jellyfin turn off the other one, which is this one. So then only its files go.
                if (old.Manifest.Status == PluginStatus.Active)
                {
                    Directory.Delete(old.Path, true);
                }
                else
                {
                    plugins.RemovePlugin(old);
                }

                logger.LogInformation("Removed {Name} {Version}, the old name of this plugin", old.Name, old.Version);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Couldn't remove {Name} {Version}. It's tried again at the next start", old.Name, old.Version);
            }
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
