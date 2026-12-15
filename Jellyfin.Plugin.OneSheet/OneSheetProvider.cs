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

namespace Jellyfin.Plugin.OneSheet;

/// <summary>
/// Shows up under a library's "Image fetchers". Jellyfin calls it during metadata refresh, after the file has been
/// probed, so the real resolution / HDR / audio of the file end up on the poster.
/// </summary>
public class OneSheetProvider(
    IHttpClientFactory httpClientFactory,
    IMediaSourceManager mediaSourceManager,
    ILibraryManager libraryManager,
    ILogger<OneSheetProvider> logger) : IDynamicImageProvider, IHasOrder
{
    public string Name => "OneSheet";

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
            logger.LogWarning("OneSheet: no TMDB API key set in the plugin settings, skipping {Name}", item.Name);
            return none;
        }

        var tmdbId = item.GetProviderId(MetadataProvider.Tmdb);
        if (string.IsNullOrEmpty(tmdbId))
        {
            logger.LogDebug("OneSheet: {Name} has no TMDB id yet, skipping", item.Name);
            return none;
        }

        try
        {
            var tv = item is Series;
            var source = new PosterSource(httpClientFactory.CreateClient(NamedClient.Default), config.TmdbApiKey, config.MdbListApiKey);
            var data = await source.FetchAsync(tmdbId, tv, cancellationToken).ConfigureAwait(false);

            using var raw = Decode(await source.DownloadAsync(data.PosterUrl, cancellationToken).ConfigureAwait(false));
            using var cropped = raw is not null && data.PosterIsBackdrop ? PosterRenderer.CropToPoster(raw) : null;
            var poster = cropped ?? raw;
            if (poster is null) return none;
            using var logo = Decode(await source.DownloadAsync(data.LogoUrl, cancellationToken).ConfigureAwait(false));

            var quality = new QualityReader(libraryManager, mediaSourceManager).For(item);
            var info = new PosterInfo(
                item.Name, tv, Labels.Genre(item.Genres.FirstOrDefault() ?? data.Genre),
                data.Imdb, data.Letterboxd, data.Popcorn, quality.Res, quality.Hdr, quality.Audio);

            var jpeg = PosterRenderer.Render(info, poster, logo);
            // Shows: remember what we drew with, so SeriesPosterWatcher redraws once episodes are scanned.
            if (tv) PosterState.Set(item.Id, quality.Signature);
            return new DynamicImageResponse { HasImage = true, Format = ImageFormat.Jpg, Stream = new MemoryStream(jpeg) };
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
        {
            logger.LogWarning("OneSheet: could not build poster for {Name}: {Message}", item.Name, ex.Message);
            return none;
        }
    }

    private static SKBitmap? Decode(byte[]? bytes) => bytes is null ? null : SKBitmap.Decode(bytes);
}
