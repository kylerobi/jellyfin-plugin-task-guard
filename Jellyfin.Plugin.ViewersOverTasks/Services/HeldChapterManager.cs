using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.ViewersOverTasks.Services;

/// <summary>Stands in for Jellyfin's chapter manager. The chapter image task waits for viewers; everything else is passed on unchanged.</summary>
public sealed class HeldChapterManager(IChapterManager jellyfin, ViewerGate gate) : IChapterManager
{
    public async Task<bool> RefreshChapterImages(Video video, IDirectoryService directoryService, IReadOnlyList<ChapterInfo> chapters, bool extractImages, bool saveChapters, CancellationToken cancellationToken)
    {
        // Reading a new video's details comes through here too, but leaves saving the chapters to itself. That must not wait,
        // or the video would stay out of the library.
        if (extractImages && saveChapters && chapters.Count > 0)
        {
            await gate.WaitAsync("Chapter images", video.Name, s => s.HoldChapterImages, cancellationToken).ConfigureAwait(false);
        }

        return await jellyfin.RefreshChapterImages(video, directoryService, chapters, extractImages, saveChapters, cancellationToken).ConfigureAwait(false);
    }

    public bool Supports(BaseItem item) => jellyfin.Supports(item);

    public void SaveChapters(BaseItem item, IReadOnlyList<ChapterInfo> chapters) => jellyfin.SaveChapters(item, chapters);

    public ChapterInfo? GetChapter(Guid baseItemId, int index) => jellyfin.GetChapter(baseItemId, index);

    public IReadOnlyList<ChapterInfo> GetChapters(Guid baseItemId) => jellyfin.GetChapters(baseItemId);

    public Task DeleteChapterDataAsync(Guid itemId, CancellationToken cancellationToken) => jellyfin.DeleteChapterDataAsync(itemId, cancellationToken);
}
