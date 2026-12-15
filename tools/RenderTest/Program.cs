// Usage: TMDB_KEY=... [MDBLIST_KEY=...] dotnet run -- <outDir> movie:693134 tv:1399 ...
// Without TMDB_KEY it only runs the self-checks.
using Jellyfin.Plugin.OneSheet;
using SkiaSharp;

static void Check(bool ok, string what)
{
    if (!ok) { Console.Error.WriteLine("FAIL: " + what); Environment.Exit(1); }
}

// ---- self-checks (same cases as the web generator) ----
Check(Labels.Resolution(3840, 1600) == "4K" && Labels.Resolution(1920, 800) == "1080P" && Labels.Resolution(1440, 1080) == "1080P"
      && Labels.Resolution(1280, 536) == "720P" && Labels.Resolution(720, 480) == "SD", "Resolution");
Check(Labels.Hdr("DOVIWithHDR10") == "DV" && Labels.Hdr("HDR10Plus") == "HDR10+" && Labels.Hdr("HDR10") == "HDR10"
      && Labels.Hdr("HLG") == "HLG" && Labels.Hdr("SDR") == "", "Hdr");
Check(Labels.Audio("truehd", "Dolby TrueHD + Dolby Atmos", 8) == "TRUEHD 7.1" && Labels.Audio("eac3", null, 6) == "DD+ 5.1"
      && Labels.Audio("ac3", null, null) == "DD" && Labels.Audio("dts", "DTS-HD MA", 8) == "DTS-HD 7.1" && Labels.Audio("dts", "DTS-HD HRA", 6) == "DTS-HD HR 5.1"
      && Labels.Audio("dts", "DTS:X", null) == "DTS:X" && Labels.Audio("dca", null, null) == "DTS"
      && Labels.Audio("pcm_s24le", null, 2) == "LPCM 2.0" && Labels.Audio("Atmos", null, null) == "ATMOS"
      && Labels.Audio("aac", "HE-AAC", null) == "HE-AAC" && Labels.Audio("weird", null, null) == "WEIRD", "Audio");
{
    // 10×20 logo: solid letters in columns 1–4, a 1px flare across columns 5–9 → body centre 3.
    const int w = 10, h = 20;
    var px = new byte[w * h * 4];
    for (var y = 0; y < h; y++) for (var x = 1; x <= 4; x++) px[(y * w + x) * 4 + 3] = 255;
    for (var x = 5; x <= 9; x++) px[(10 * w + x) * 4 + 3] = 255;
    var b = PosterRenderer.LogoBox(px, w, h, w * 4);
    Check(b.X == 1 && b.W == 9 && b.Cx == 3, "LogoBox");
}
{
    // Detail on the right → window starts at the right edge; flat energy → centred.
    var e = new float[20]; for (var i = 14; i < 20; i++) e[i] = 10;
    Check(PosterRenderer.BestWindow(e, 6) == 14, "BestWindow right");
    Check(PosterRenderer.BestWindow(new float[20], 6) == 7, "BestWindow centre");
}
{
    using var boxed = new SKBitmap(20, 10); boxed.Erase(SKColors.Black);
    using var cut = new SKBitmap(20, 10); cut.Erase(SKColors.Transparent);
    for (var x = 2; x < 18; x++) cut.SetPixel(x, 5, SKColors.White);
    Check(!PosterRenderer.IsCutOut(boxed) && PosterRenderer.IsCutOut(cut), "IsCutOut");
}
Console.WriteLine("self-checks passed");

var key = Environment.GetEnvironmentVariable("TMDB_KEY");
if (string.IsNullOrEmpty(key) || args.Length < 2) return;

var outDir = Directory.CreateDirectory(args[0]).FullName;
using var http = new HttpClient();
var source = new PosterSource(http, key, Environment.GetEnvironmentVariable("MDBLIST_KEY"));
// Sample file quality + ratings per poster, varied so the examples show different badges.
// In Jellyfin quality comes from the file's media streams and ratings from MDBList (MDBLIST_KEY overrides these).
(string Res, string Hdr, string Audio, string Imdb, string Second)[] samples =
[
    (Labels.Resolution(3840, 1600), Labels.Hdr("DOVIWithHDR10"), Labels.Audio("truehd", "Dolby TrueHD + Dolby Atmos", 8), "8.5", "4.4"),
    (Labels.Resolution(3840, 2160), Labels.Hdr("HDR10Plus"), Labels.Audio("dts", "DTS:X", 8), "8.1", "4.1"),
    (Labels.Resolution(1920, 800), Labels.Hdr("SDR"), Labels.Audio("dts", "DTS-HD MA", 6), "8.8", "4.2"),
    (Labels.Resolution(3840, 2160), Labels.Hdr("HDR10"), Labels.Audio("eac3", null, 6), "9.2", "85"),
];
var n = 0;
foreach (var arg in args.Skip(1))
{
    var q = samples[n++ % samples.Length];
    var tv = arg.StartsWith("tv:", StringComparison.Ordinal);
    var id = arg[(arg.IndexOf(':') + 1)..];
    var d = await source.FetchAsync(id, tv, CancellationToken.None);
    using var raw = SKBitmap.Decode(await source.DownloadAsync(d.PosterUrl, CancellationToken.None));
    using var cropped = raw is not null && d.PosterIsBackdrop ? PosterRenderer.CropToPoster(raw) : null;
    var poster = cropped ?? raw;
    var logoBytes = await source.DownloadAsync(d.LogoUrl, CancellationToken.None);
    using var logo = logoBytes is null ? null : SKBitmap.Decode(logoBytes);
    var info = new PosterInfo(id, tv, Labels.Genre(d.Genre), d.Imdb ?? q.Imdb, d.Letterboxd ?? q.Second, d.Popcorn ?? q.Second,
        q.Res, q.Hdr, q.Audio);
    var path = Path.Combine(outDir, $"{(tv ? "tv" : "movie")}-{id}.jpg");
    await File.WriteAllBytesAsync(path, PosterRenderer.Render(info, poster, logo));
    Console.WriteLine($"{path}  logo={(d.LogoUrl is null ? "none" : Path.GetFileName(d.LogoUrl))} art={(d.PosterIsBackdrop ? "backdrop" : "poster")}");
}
