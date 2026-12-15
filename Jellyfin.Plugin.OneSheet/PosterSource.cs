using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Jellyfin.Plugin.OneSheet;

/// <summary>What TMDB + MDBList give us for one title.</summary>
public sealed record SourceData(string? PosterUrl, bool PosterIsBackdrop, string? LogoUrl, string? Genre, string? Imdb, string? Letterboxd, string? Popcorn);

/// <summary>Fetches the textless poster, the logo and the ratings. No Jellyfin types, so the test tool can use it too.</summary>
public sealed class PosterSource(HttpClient http, string tmdbKey, string? mdbListKey)
{
    private const string Img = "https://image.tmdb.org/t/p/";

    public async Task<SourceData> FetchAsync(string tmdbId, bool tv, CancellationToken ct)
    {
        var kind = tv ? "tv" : "movie";
        using var d = await GetJsonAsync(TmdbRequest($"/{kind}/{tmdbId}", "append_to_response=images&include_image_language=en,null"), ct).ConfigureAwait(false);
        var root = d.RootElement;
        var images = root.GetProperty("images");

        // TMDB returns images in its own rating order. Textless = no language tag.
        // Textless poster, else a textless backdrop (cropped to poster shape later), else the main poster with its text.
        static string? Textless(JsonElement list) => list.EnumerateArray()
            .Where(p => p.GetProperty("iso_639_1").ValueKind == JsonValueKind.Null)
            .Select(p => p.GetProperty("file_path").GetString()).FirstOrDefault();
        var posterPath = Textless(images.GetProperty("posters"));
        var isBackdrop = false;
        if (posterPath is null && Textless(images.GetProperty("backdrops")) is { } backdrop)
        {
            posterPath = backdrop;
            isBackdrop = true;
        }

        posterPath ??= Str(root, "poster_path");

        // Highest-rated English logo, skipping ultra-wide ones (thin strip on a card) when a better shape exists.
        var logos = images.GetProperty("logos").EnumerateArray().ToList();
        var en = logos.Where(l => l.GetProperty("iso_639_1").GetString() == "en").ToList();
        var logo = en.FirstOrDefault(l => l.GetProperty("aspect_ratio").GetDouble() <= 8);
        if (logo.ValueKind != JsonValueKind.Object) logo = en.Concat(logos).FirstOrDefault();
        string? logoUrl = null;
        if (logo.ValueKind == JsonValueKind.Object)
        {
            var path = logo.GetProperty("file_path").GetString()!;
            // TMDB serves a PNG render of SVG logos only at sized paths.
            logoUrl = path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? Img + "w500" + path[..^4] + ".png" : Img + "original" + path;
        }

        var genre = root.TryGetProperty("genres", out var g) && g.GetArrayLength() > 0 ? g[0].GetProperty("name").GetString() : null;

        string? imdb = null, lb = null, pop = null;
        if (!string.IsNullOrWhiteSpace(mdbListKey))
        {
            var url = $"https://api.mdblist.com/tmdb/{(tv ? "show" : "movie")}/{tmdbId}?apikey={Uri.EscapeDataString(mdbListKey)}";
            using var m = await GetJsonAsync(new HttpRequestMessage(HttpMethod.Get, url), ct).ConfigureAwait(false);
            if (m.RootElement.TryGetProperty("ratings", out var ratings))
            {
                foreach (var r in ratings.EnumerateArray())
                {
                    if (!r.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.Number) continue;
                    var n = v.GetDouble();
                    switch (Str(r, "source"))
                    {
                        case "imdb": imdb = n.ToString("0.0", CultureInfo.InvariantCulture); break;
                        case "letterboxd": lb = n.ToString("0.0", CultureInfo.InvariantCulture); break;
                        case "popcorn": pop = Math.Round(n).ToString(CultureInfo.InvariantCulture); break;
                    }
                }
            }
        }

        return new SourceData(posterPath is null ? null : Img + "original" + posterPath, isBackdrop, logoUrl, genre, imdb, lb, pop);
    }

    /// <summary>Best-rated textless backdrop (w1280), or null.</summary>
    public async Task<string?> BackdropUrlAsync(string tmdbId, bool tv, CancellationToken ct)
    {
        using var d = await GetJsonAsync(TmdbRequest($"/{(tv ? "tv" : "movie")}/{tmdbId}/images", "include_image_language=null"), ct).ConfigureAwait(false);
        var path = d.RootElement.GetProperty("backdrops").EnumerateArray()
            .Where(b => b.GetProperty("iso_639_1").ValueKind == JsonValueKind.Null)
            .Select(b => b.GetProperty("file_path").GetString()).FirstOrDefault();
        return path is null ? null : Img + "w1280" + path;
    }

    public async Task<byte[]?> DownloadAsync(string? url, CancellationToken ct)
    {
        if (url is null) return null;
        using var res = await http.GetAsync(url, ct).ConfigureAwait(false);
        return res.IsSuccessStatusCode ? await res.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false) : null;
    }

    private HttpRequestMessage TmdbRequest(string path, string query)
    {
        var bearer = tmdbKey.Length > 40; // v4 read access token (long JWT) vs v3 api key
        var url = $"https://api.themoviedb.org/3{path}?{(bearer ? string.Empty : "api_key=" + Uri.EscapeDataString(tmdbKey) + "&")}{query}";
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (bearer) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tmdbKey);
        return req;
    }

    private async Task<JsonDocument> GetJsonAsync(HttpRequestMessage req, CancellationToken ct)
    {
        using (req)
        {
            using var res = await http.SendAsync(req, ct).ConfigureAwait(false);
            // Don't echo the URL: it can contain an API key.
            if (!res.IsSuccessStatusCode) throw new HttpRequestException($"{req.RequestUri?.Host} returned {(int)res.StatusCode}");
            await using var s = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            return await JsonDocument.ParseAsync(s, cancellationToken: ct).ConfigureAwait(false);
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
