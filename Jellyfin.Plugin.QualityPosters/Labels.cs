using System.Globalization;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.QualityPosters;

/// <summary>Turns Jellyfin MediaStream values into short poster labels. Same rules as the web generator.</summary>
public static class Labels
{
    /// <summary>Width decides first: scope films (3840x1600) are still 4K.</summary>
    public static string Resolution(int width, int height) =>
        width >= 3800 || height >= 2100 ? "4K"
        : width >= 2500 || height >= 1400 ? "1440P"
        : width >= 1900 || height >= 1000 ? "1080P"
        : width >= 1200 || height >= 700 ? "720P"
        : "SD";

    /// <summary>Jellyfin VideoRangeType (DOVI, DOVIWithHDR10, HDR10Plus, HLG, SDR…). "DV" keeps the capsule readable on a card.</summary>
    public static string Hdr(string? rangeType)
    {
        var s = (rangeType ?? string.Empty).ToLowerInvariant();
        if (Regex.IsMatch(s, @"dovi|dolby\s*vision|^dv\b")) return "DV";
        if (Regex.IsMatch(s, @"hdr10\s*(\+|plus)")) return "HDR10+";
        if (s.Contains("hdr10", StringComparison.Ordinal)) return "HDR10";
        if (s.Contains("hlg", StringComparison.Ordinal)) return "HLG";
        if (s.Contains("hdr", StringComparison.Ordinal)) return "HDR";
        return string.Empty; // SDR / unknown: no badge
    }

    // Order matters: specific names before the generic ones they contain.
    private static readonly (Regex Re, string Label)[] Codecs =
    [
        (new(@"dts[:\-\s]?x"), "DTS:X"), (new(@"dts-?hd\s*ma|master\s*audio"), "DTS-HD MA"),
        (new(@"dts-?hd|hra|high\s*res"), "DTS-HD HRA"), (new(@"dts\s*express"), "DTS EXPRESS"), (new(@"\bdts\b|\bdca\b"), "DTS"),
        (new(@"truehd|\bmlp\b"), "TRUEHD"), (new(@"e-?ac-?3|dd\s*\+|\bddp\b|digital\s*plus"), "DD+"),
        (new(@"\bac-?3\b|dolby\s*digital|\bdd\b"), "DD"), (new(@"ac-?4"), "AC-4"), (new(@"mpeg-?h"), "MPEG-H"),
        (new(@"he-?aac"), "HE-AAC"), (new(@"aac"), "AAC"), (new(@"flac"), "FLAC"), (new(@"alac"), "ALAC"), (new(@"opus"), "OPUS"),
        (new(@"vorbis"), "VORBIS"), (new(@"mp3"), "MP3"), (new(@"mp2"), "MP2"), (new(@"pcm"), "LPCM"), (new(@"wma"), "WMA"),
    ];

    /// <summary>Codec + channels, e.g. TRUEHD 7.1. Atmos is only shown when nothing else is known.</summary>
    public static string Audio(string? codec, string? profile, int? channels)
    {
        var s = $"{codec} {profile}".ToLowerInvariant();
        var atmos = s.Contains("atmos", StringComparison.Ordinal);
        var hit = Codecs.FirstOrDefault(c => c.Re.IsMatch(s)).Label;
        var baseLabel = hit ?? (atmos ? "ATMOS" : (codec ?? string.Empty).ToUpperInvariant());
        var ch = channels switch
        {
            null or <= 0 => string.Empty,
            1 => "1.0", 2 => "2.0", 3 => "2.1", 6 => "5.1", 7 => "6.1", 8 => "7.1",
            _ => channels.Value.ToString(CultureInfo.InvariantCulture) + ".0",
        };
        return string.Join(' ', new[] { baseLabel, ch }.Where(x => x.Length > 0));
    }

    private static readonly Dictionary<string, string> ShortGenres = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Science Fiction"] = "Sci-Fi", ["Sci-Fi & Fantasy"] = "Sci-Fi", ["Action & Adventure"] = "Action", ["War & Politics"] = "War",
    };

    public static string Genre(string? genre) => genre is null ? string.Empty : ShortGenres.GetValueOrDefault(genre, genre);
}
