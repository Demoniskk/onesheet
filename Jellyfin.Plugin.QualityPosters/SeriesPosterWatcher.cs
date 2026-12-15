using System.Collections.Concurrent;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.QualityPosters;

/// <summary>
/// A show's poster is usually made before its episodes are scanned, so it has no quality yet.
/// When an episode is added or updated (after probing), compare the show's quality with what its poster
/// was drawn with and, if it changed, queue a refresh of just the show's Primary image.
/// </summary>
public sealed class SeriesPosterWatcher(
    ILibraryManager libraryManager,
    IMediaSourceManager mediaSourceManager,
    IProviderManager providerManager,
    IFileSystem fileSystem,
    ILogger<SeriesPosterWatcher> logger) : IHostedService
{
    // One scan touches many episodes of the same show: check each show once, after things settle.
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(30);
    private readonly ConcurrentDictionary<Guid, byte> _pending = new();

    public Task StartAsync(CancellationToken cancellationToken)
    {
        libraryManager.ItemAdded += OnItemChanged;
        libraryManager.ItemUpdated += OnItemChanged;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        libraryManager.ItemAdded -= OnItemChanged;
        libraryManager.ItemUpdated -= OnItemChanged;
        return Task.CompletedTask;
    }

    private void OnItemChanged(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is not Episode { Series: { } series }) return;
        if (!PosterState.TryGet(series.Id, out _)) return; // not a poster we made
        if (_pending.TryAdd(series.Id, 0)) _ = CheckLaterAsync(series);
    }

    private async Task CheckLaterAsync(Series series)
    {
        try
        {
            await Task.Delay(Settle).ConfigureAwait(false);
            if (!PosterState.TryGet(series.Id, out var drawn)) return;
            var now = new QualityReader(libraryManager, mediaSourceManager).For(series).Signature;
            if (now == drawn) return;

            // Record it now so a library without this fetcher enabled can't loop on every episode event.
            PosterState.Set(series.Id, now);
            logger.LogInformation("Quality Posters: quality of {Name} changed ({Old} → {New}), redrawing its poster", series.Name, drawn, now);
            providerManager.QueueRefresh(
                series.Id,
                new MetadataRefreshOptions(new DirectoryService(fileSystem))
                {
                    MetadataRefreshMode = MetadataRefreshMode.ValidationOnly,
                    ImageRefreshMode = MetadataRefreshMode.FullRefresh,
                    ReplaceImages = [ImageType.Primary],
                },
                RefreshPriority.Normal);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Quality Posters: could not check {Name}", series.Name);
        }
        finally
        {
            _pending.TryRemove(series.Id, out _);
        }
    }
}
