using Jellyfin.Data.Enums;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace Jellyfin.Plugin.QualityPosters;

/// <summary>
/// Shows up under a library's "Image fetchers". Jellyfin calls it during metadata refresh, after the file has been
/// probed, so the real resolution / HDR / audio of the file end up on the poster.
/// </summary>
public class QualityPosterProvider(
    IHttpClientFactory httpClientFactory,
    IMediaSourceManager mediaSourceManager,
    ILibraryManager libraryManager,
    ILogger<QualityPosterProvider> logger) : IDynamicImageProvider, IHasOrder
{
    public string Name => "Quality Posters";

    // Before the TMDb fetcher by default; users can still reorder it per library.
    public int Order => -1;

    public bool Supports(BaseItem item) => item is Movie or Series;

    public IEnumerable<ImageType> GetSupportedImages(BaseItem item) => [ImageType.Primary];

    public async Task<DynamicImageResponse> GetImage(BaseItem item, ImageType type, CancellationToken cancellationToken)
    {
        var none = new DynamicImageResponse { HasImage = false };
        var config = Plugin.Instance?.Configuration;
        if (string.IsNullOrWhiteSpace(config?.TmdbApiKey))
        {
            logger.LogWarning("Quality Posters: no TMDB API key set in the plugin settings, skipping {Name}", item.Name);
            return none;
        }

        var tmdbId = item.GetProviderId(MetadataProvider.Tmdb);
        if (string.IsNullOrEmpty(tmdbId))
        {
            logger.LogDebug("Quality Posters: {Name} has no TMDB id yet, skipping", item.Name);
            return none;
        }

        try
        {
            var tv = item is Series;
            var source = new PosterSource(httpClientFactory.CreateClient(NamedClient.Default), config.TmdbApiKey, config.MdbListApiKey);
            var data = await source.FetchAsync(tmdbId, tv, cancellationToken).ConfigureAwait(false);

            using var poster = Decode(await source.DownloadAsync(data.PosterUrl, cancellationToken).ConfigureAwait(false));
            if (poster is null) return none;
            using var logo = Decode(await source.DownloadAsync(data.LogoUrl, cancellationToken).ConfigureAwait(false));

            var (res, hdr, audio) = Quality(tv ? FirstEpisode(item) : item);
            var info = new PosterInfo(
                item.Name, tv, Labels.Genre(item.Genres.FirstOrDefault() ?? data.Genre),
                data.Imdb, data.Letterboxd, data.Popcorn, res, hdr, audio);

            var jpeg = PosterRenderer.Render(info, poster, logo);
            return new DynamicImageResponse { HasImage = true, Format = ImageFormat.Jpg, Stream = new MemoryStream(jpeg) };
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
        {
            logger.LogWarning("Quality Posters: could not build poster for {Name}: {Message}", item.Name, ex.Message);
            return none;
        }
    }

    private static SKBitmap? Decode(byte[]? bytes) => bytes is null ? null : SKBitmap.Decode(bytes);

    /// <summary>Shows have no file of their own: use their first episode's streams (none yet on a brand-new show).</summary>
    private BaseItem? FirstEpisode(BaseItem series) =>
        libraryManager.GetItemList(new InternalItemsQuery
        {
            AncestorIds = [series.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            Limit = 1,
        }).FirstOrDefault();

    private (string? Res, string? Hdr, string? Audio) Quality(BaseItem? item)
    {
        if (item is null) return (null, null, null);
        var streams = mediaSourceManager.GetMediaStreams(item.Id);
        var video = streams.FirstOrDefault(s => s.Type == MediaStreamType.Video);
        // Default track first (usually the best mix), then the one with the most channels.
        var audio = streams.Where(s => s.Type == MediaStreamType.Audio)
            .OrderByDescending(s => s.IsDefault).ThenByDescending(s => s.Channels ?? 0).FirstOrDefault();

        return (
            video is { Width: > 0, Height: > 0 } ? Labels.Resolution(video.Width.Value, video.Height.Value) : null,
            video is null ? null : Labels.Hdr(video.VideoRangeType.ToString()),
            audio is null ? null : Labels.Audio(audio.Codec, audio.Profile, audio.Channels));
    }
}
