using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.QualityPosters;

public sealed record Quality(string? Res, string? Hdr, string? Audio)
{
    /// <summary>Compact form stored per show, to notice when its episodes' quality changes.</summary>
    public string Signature => $"{Res}|{Hdr}|{Audio}";
}

/// <summary>Reads the poster labels from the item's media streams (shows: their first regular episode).</summary>
public sealed class QualityReader(ILibraryManager libraryManager, IMediaSourceManager mediaSourceManager)
{
    public Quality For(BaseItem item)
    {
        var source = item is Series ? FirstEpisode(item) : item;
        if (source is null) return new Quality(null, null, null);

        var streams = mediaSourceManager.GetMediaStreams(source.Id);
        var video = streams.FirstOrDefault(s => s.Type == MediaStreamType.Video);
        // Default track first (usually the best mix), then the one with the most channels.
        var audio = streams.Where(s => s.Type == MediaStreamType.Audio)
            .OrderByDescending(s => s.IsDefault).ThenByDescending(s => s.Channels ?? 0).FirstOrDefault();

        return new Quality(
            video is { Width: > 0, Height: > 0 } ? Labels.Resolution(video.Width.Value, video.Height.Value) : null,
            video is null ? null : Labels.Hdr(video.VideoRangeType.ToString()),
            audio is null ? null : Labels.Audio(audio.Codec, audio.Profile, audio.Channels));
    }

    /// <summary>S01E01 (or the earliest scanned episode), skipping specials when there is anything else.</summary>
    private BaseItem? FirstEpisode(BaseItem series)
    {
        var episodes = libraryManager.GetItemList(new InternalItemsQuery
        {
            AncestorIds = [series.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            OrderBy = [(ItemSortBy.ParentIndexNumber, SortOrder.Ascending), (ItemSortBy.IndexNumber, SortOrder.Ascending)],
            Limit = 200,
        });
        return episodes.FirstOrDefault(e => e.ParentIndexNumber is not 0) ?? episodes.FirstOrDefault();
    }
}
