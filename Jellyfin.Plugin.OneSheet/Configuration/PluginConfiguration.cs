using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.OneSheet.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>TMDB v3 API key or v4 read access token (textless posters, logos).</summary>
    public string TmdbApiKey { get; set; } = string.Empty;

    /// <summary>Optional MDBList API key (IMDb, Letterboxd and Popcorn ratings).</summary>
    public string MdbListApiKey { get; set; } = string.Empty;

    /// <summary>Library ids (ItemId of the library) that get a OneSheet tile. Empty = off everywhere.</summary>
    public string[] LibraryImageIds { get; set; } = [];
}
