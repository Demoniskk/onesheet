using System.Text.Json;

namespace Jellyfin.Plugin.QualityPosters;

/// <summary>
/// Remembers which quality each show's poster was drawn with (series id → <see cref="Quality.Signature"/>),
/// in the plugin's data folder, so new episodes can trigger a redraw when it changes.
/// </summary>
internal static class PosterState
{
    private static readonly Lock Gate = new();
    private static Dictionary<Guid, string>? _map;

    private static string? FilePath => Plugin.Instance is { } p ? Path.Combine(p.DataFolderPath, "series-quality.json") : null;

    public static bool TryGet(Guid seriesId, out string signature)
    {
        lock (Gate)
        {
            return Load().TryGetValue(seriesId, out signature!);
        }
    }

    public static void Set(Guid seriesId, string signature)
    {
        lock (Gate)
        {
            var map = Load();
            if (map.TryGetValue(seriesId, out var old) && old == signature) return;
            map[seriesId] = signature;
            if (FilePath is not { } path) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(map));
        }
    }

    private static Dictionary<Guid, string> Load()
    {
        if (_map is not null) return _map;
        try
        {
            _map = FilePath is { } path && File.Exists(path)
                ? JsonSerializer.Deserialize<Dictionary<Guid, string>>(File.ReadAllText(path)) ?? []
                : [];
        }
        catch (JsonException)
        {
            _map = []; // corrupt file: start over, the next redraw rewrites it
        }

        return _map;
    }
}
