using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.MediaSegments;

namespace Jellyfin.Plugin.ViewersOverTasks.Services;

/// <summary>Stands in for Jellyfin's media segment manager. Looking for segments waits for viewers; everything else is passed on unchanged.</summary>
public sealed class HeldSegmentManager(IMediaSegmentManager jellyfin, ViewerGate gate) : IMediaSegmentManager
{
    public async Task RunSegmentPluginProviders(BaseItem baseItem, LibraryOptions libraryOptions, bool forceOverwrite, CancellationToken cancellationToken)
    {
        await gate.WaitAsync("Media segment scan", baseItem.Name, s => s.HoldSegments, cancellationToken).ConfigureAwait(false);
        await jellyfin.RunSegmentPluginProviders(baseItem, libraryOptions, forceOverwrite, cancellationToken).ConfigureAwait(false);
    }

    public bool IsTypeSupported(BaseItem baseItem) => jellyfin.IsTypeSupported(baseItem);

    public Task<MediaSegmentDto> CreateSegmentAsync(MediaSegmentDto mediaSegment, string segmentProviderId) => jellyfin.CreateSegmentAsync(mediaSegment, segmentProviderId);

    public Task DeleteSegmentAsync(Guid segmentId) => jellyfin.DeleteSegmentAsync(segmentId);

    public Task DeleteSegmentsAsync(Guid itemId, CancellationToken cancellationToken) => jellyfin.DeleteSegmentsAsync(itemId, cancellationToken);

    public Task<IEnumerable<MediaSegmentDto>> GetSegmentsAsync(BaseItem item, IEnumerable<MediaSegmentType>? typeFilter, LibraryOptions libraryOptions, bool filterByProvider = true)
        => jellyfin.GetSegmentsAsync(item, typeFilter, libraryOptions, filterByProvider);

    public bool HasSegments(Guid itemId) => jellyfin.HasSegments(itemId);

    public IEnumerable<(string Name, string Id)> GetSupportedProviders(BaseItem item) => jellyfin.GetSupportedProviders(item);
}
