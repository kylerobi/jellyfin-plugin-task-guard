using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Trickplay;
using MediaBrowser.Model.Configuration;
using Jellyfin.Database.Implementations.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ViewersOverTasks.Services;

/// <summary>Stands in for Jellyfin's trickplay manager. Making images waits for viewers; everything else is passed on unchanged.</summary>
public sealed class HeldTrickplayManager(
    ITrickplayManager jellyfin,
    ViewerGate gate,
    IServerConfigurationManager config,
    ILibraryManager library,
    ILogger<HeldTrickplayManager> logger) : ITrickplayManager
{
    private const string Kind = "Trickplay images";
    private const string Marker = ".jellyfin-trickplay";

    // Jellyfin makes images for one video at a time and keeps the rest in a queue of its own. A library scan can put
    // hundreds in there, where they would no longer look whether someone is watching. So they queue here instead.
    private readonly SemaphoreSlim _turn = new(1, 1);

    public async Task RefreshTrickplayDataAsync(Video video, bool replace, LibraryOptions libraryOptions, CancellationToken cancellationToken)
    {
        // In "blocking" mode a library scan waits for the images. New videos must not stay out of the library for that.
        if (config.Configuration.TrickplayOptions.ScanBehavior == TrickplayScanBehavior.Blocking && library.IsScanRunning)
        {
            await jellyfin.RefreshTrickplayDataAsync(video, replace, libraryOptions, cancellationToken).ConfigureAwait(false);
            return;
        }

        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            while (true)
            {
                await gate.WaitAsync(Kind, video.Name, s => s.HoldTrickplay, cancellationToken).ConfigureAwait(false);
                var stop = Plugin.Instance?.Configuration.HoldTrickplay == false ? CancellationToken.None : gate.StopToken;
                using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stop);
                try
                {
                    await jellyfin.RefreshTrickplayDataAsync(video, replace, libraryOptions, either.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    // Stopped for a viewer.
                }

                // Jellyfin logs a stopped video as an error and returns as if all went well.
                cancellationToken.ThrowIfCancellationRequested();
                if (!stop.IsCancellationRequested)
                {
                    return;
                }

                logger.LogInformation("Trickplay images for {Name} were stopped because someone is watching; they are made later", video.Name);
                RemoveLeftovers(video, libraryOptions);
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    public TrickplayInfo CreateTiles(IReadOnlyList<string> images, int width, TrickplayOptions options, string outputDir)
        => jellyfin.CreateTiles(images, width, options, outputDir);

    public Task<Dictionary<int, TrickplayInfo>> GetTrickplayResolutions(Guid itemId) => jellyfin.GetTrickplayResolutions(itemId);

    public Task<IReadOnlyList<TrickplayInfo>> GetTrickplayItemsAsync(int limit, int offset) => jellyfin.GetTrickplayItemsAsync(limit, offset);

    public Task SaveTrickplayInfo(TrickplayInfo info) => jellyfin.SaveTrickplayInfo(info);

    public Task DeleteTrickplayDataAsync(Guid itemId, CancellationToken cancellationToken) => jellyfin.DeleteTrickplayDataAsync(itemId, cancellationToken);

    public Task<Dictionary<string, Dictionary<int, TrickplayInfo>>> GetTrickplayManifest(BaseItem item) => jellyfin.GetTrickplayManifest(item);

    public Task<string> GetTrickplayTilePathAsync(BaseItem item, int width, int index, bool saveWithMedia)
        => jellyfin.GetTrickplayTilePathAsync(item, width, index, saveWithMedia);

    public string GetTrickplayDirectory(BaseItem item, int tileWidth, int tileHeight, int width, bool saveWithMedia = false)
        => jellyfin.GetTrickplayDirectory(item, tileWidth, tileHeight, width, saveWithMedia);

    public Task MoveGeneratedTrickplayDataAsync(Video video, LibraryOptions libraryOptions, CancellationToken cancellationToken)
        => jellyfin.MoveGeneratedTrickplayDataAsync(video, libraryOptions, cancellationToken);

    public Task<string?> GetHlsPlaylist(Guid itemId, int width, string? apiKey) => jellyfin.GetHlsPlaylist(itemId, width, apiKey);

    // When images are saved next to the media, Jellyfin first writes an empty marker file. If that stays behind alone,
    // the next try takes the folder for finished images and never makes them.
    private void RemoveLeftovers(Video video, LibraryOptions libraryOptions)
    {
        if (libraryOptions?.SaveTrickplayWithMedia != true)
        {
            return;
        }

        try
        {
            var root = Path.GetDirectoryName(jellyfin.GetTrickplayDirectory(video, 10, 10, 320, true));
            if (!Directory.Exists(root))
            {
                return;
            }

            foreach (var folder in Directory.GetDirectories(root))
            {
                if (Directory.GetFileSystemEntries(folder) is [var only] && Path.GetFileName(only) == Marker)
                {
                    File.Delete(only);
                    Directory.Delete(folder);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Couldn't clear the unfinished trickplay folder of {Name}", video.Name);
        }
    }
}
