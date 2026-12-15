using System.Globalization;
using System.Text.Json;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace Jellyfin.Plugin.OneSheet;

/// <summary>
/// Gives Movies and Shows libraries a OneSheet tile. The image is kept in the plugin's data folder, outside the
/// library's metadata folder, so Jellyfin's own collage generator leaves it alone.
/// </summary>
public class LibraryImageTask(ILibraryManager libraryManager, IHttpClientFactory httpClientFactory, ILogger<LibraryImageTask> logger) : IScheduledTask
{
    public string Name => "Library images";

    public string Key => "OneSheetLibraryImages";

    public string Description => "Gives your Movies and Shows libraries a tile made from a textless backdrop of one of their titles. A new title is picked each run.";

    public string Category => "OneSheet";

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
        new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger },
        new TaskTriggerInfo { Type = TaskTriggerInfoType.DailyTrigger, TimeOfDayTicks = TimeSpan.FromHours(4).Ticks },
    ];

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var plugin = Plugin.Instance;
        if (plugin is null || string.IsNullOrWhiteSpace(plugin.Configuration.TmdbApiKey))
        {
            logger.LogWarning("OneSheet: no TMDB API key set in the plugin settings, skipping library images");
            return;
        }

        var source = new PosterSource(httpClientFactory.CreateClient(NamedClient.Default), plugin.Configuration.TmdbApiKey, null);
        var dir = Directory.CreateDirectory(Path.Combine(plugin.DataFolderPath, "libraries")).FullName;
        var enabled = plugin.Configuration.LibraryImageIds ?? [];
        var folders = libraryManager.GetVirtualFolders()
            .Where(v => v.CollectionType is CollectionTypeOptions.movies or CollectionTypeOptions.tvshows)
            .Select(v => Guid.TryParse(v.ItemId, out var id) ? libraryManager.GetItemById(id) as CollectionFolder : null)
            .OfType<CollectionFolder>()
            .ToList();
        logger.LogInformation("OneSheet: library tiles on for {On} of {All} movie/show libraries", folders.Count(f => IsOn(f, enabled)), folders.Count);

        for (var i = 0; i < folders.Count; i++)
        {
            var folder = folders[i];
            try
            {
                if (IsOn(folder, enabled)) await RenderAsync(folder, source, dir, cancellationToken).ConfigureAwait(false);
                else await RemoveOursAsync(folder, dir).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException)
            {
                logger.LogWarning("OneSheet: could not build the library image for {Name}: {Message}", folder.Name, ex.Message);
            }

            progress.Report(100.0 * (i + 1) / folders.Count);
        }
    }

    private static bool IsOn(CollectionFolder f, string[] enabled) =>
        enabled.Any(id => Guid.TryParse(id, out var g) && g == f.Id);

    /// <summary>Up to 24 random local thumbnails (episodes for shows, primary images for movies), downscaled.</summary>
    private static List<SKBitmap> LocalThumbs(CollectionFolder folder, bool tv)
    {
        var items = folder.GetItemList(new InternalItemsQuery
        {
            Recursive = true,
            IncludeItemTypes = [tv ? BaseItemKind.Episode : BaseItemKind.Movie],
            ImageTypes = [ImageType.Primary],
            OrderBy = [(ItemSortBy.Random, SortOrder.Ascending)],
            Limit = 24,
        });
        var thumbs = new List<SKBitmap>();
        foreach (var item in items)
        {
            var info = item.GetImageInfo(ImageType.Primary, 0);
            if (info is null || !info.IsLocalFile || !File.Exists(info.Path)) continue;
            using var full = SKBitmap.Decode(info.Path);
            if (full is null) continue;
            var w = Math.Min(full.Width, 480);
            var small = full.Resize(new SKImageInfo(w, Math.Max(1, (int)Math.Round((double)full.Height * w / full.Width))), new SKSamplingOptions(SKFilterMode.Linear));
            if (small is not null) thumbs.Add(small);
        }

        return thumbs;
    }

    /// <summary>Turned off: drop our tile so Jellyfin's own collage comes back at the next scan.</summary>
    private async Task RemoveOursAsync(CollectionFolder folder, string dir)
    {
        var image = folder.GetImageInfo(ImageType.Primary, 0);
        if (image?.Path is null || !image.Path.StartsWith(dir, StringComparison.Ordinal)) return;
        await folder.DeleteImageAsync(ImageType.Primary, 0).ConfigureAwait(false);
        logger.LogInformation("OneSheet: library image for {Name} removed", folder.Name);
    }

    private async Task RenderAsync(CollectionFolder folder, PosterSource source, string dir, CancellationToken ct)
    {
        var tv = folder.CollectionType == CollectionType.tvshows;
        var query = new InternalItemsQuery
        {
            Recursive = true,
            IncludeItemTypes = [tv ? BaseItemKind.Series : BaseItemKind.Movie],
            DtoOptions = new DtoOptions(false),
        };
        var count = folder.GetItemList(query).Count;
        if (count == 0) return;

        // A few random titles: the first one with a textless backdrop wins.
        // Full DtoOptions: the minimal ones don't load provider ids, so every title looked id-less.
        query.OrderBy = [(ItemSortBy.Random, SortOrder.Ascending)];
        query.Limit = 10;
        query.DtoOptions = new DtoOptions();
        SKBitmap? backdrop = null;
        foreach (var item in folder.GetItemList(query))
        {
            var tmdbId = item.GetProviderId(MetadataProvider.Tmdb);
            if (string.IsNullOrEmpty(tmdbId)) continue;
            var bytes = await source.DownloadAsync(await source.BackdropUrlAsync(tmdbId, tv, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
            backdrop = bytes is null ? null : SKBitmap.Decode(bytes);
            if (backdrop is null) continue;
            logger.LogInformation("OneSheet: library tile for {Library} uses the backdrop of {Title}", folder.Name, item.Name);
            break;
        }

        // No TMDB art (e.g. a YouTube library run from NFOs): use the library's own thumbnails as a wall.
        var wall = backdrop is null ? LocalThumbs(folder, tv) : [];
        if (backdrop is null)
        {
            logger.LogInformation("OneSheet: no TMDB backdrop for {Library}, using {Count} of its own thumbnails", folder.Name, wall.Count);
        }

        var noun = tv ? (count == 1 ? "SHOW" : "SHOWS") : (count == 1 ? "MOVIE" : "MOVIES");
        byte[] jpeg;
        try
        {
            jpeg = PosterRenderer.RenderLibrary(backdrop, folder.Name, count.ToString("N0", CultureInfo.InvariantCulture) + " " + noun, wall);
        }
        finally
        {
            backdrop?.Dispose();
            foreach (var t in wall) t.Dispose();
        }

        var path = Path.Combine(dir, folder.Id.ToString("N", CultureInfo.InvariantCulture) + ".jpg");
        await File.WriteAllBytesAsync(path, jpeg, ct).ConfigureAwait(false);
        var file = new FileInfo(path);
        folder.SetImagePath(ImageType.Primary, 0, new FileSystemMetadata
        {
            FullName = file.FullName,
            Name = file.Name,
            Exists = true,
            Length = file.Length,
            LastWriteTimeUtc = file.LastWriteTimeUtc,
        });
        await folder.UpdateToRepositoryAsync(ItemUpdateType.ImageUpdate, ct).ConfigureAwait(false);
        logger.LogInformation("OneSheet: library image for {Name} updated", folder.Name);
    }
}
