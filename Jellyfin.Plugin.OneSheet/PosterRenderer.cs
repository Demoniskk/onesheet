using System.Globalization;
using System.Reflection;
using SkiaSharp;

namespace Jellyfin.Plugin.OneSheet;

/// <summary>Everything drawn on one poster. Empty/null fields are simply left out.</summary>
public sealed record PosterInfo(
    string Title, bool IsTv, string? Genre,
    string? Imdb, string? Letterboxd, string? Popcorn,
    string? Resolution, string? Hdr, string? Audio);

/// <summary>
/// SkiaSharp port of poster-generator/index.html. Layout is sized for Jellyfin's ~180px-wide cards,
/// where 1px of poster becomes ~0.18px: quality capsule on top, logo + one rating line at the bottom.
/// </summary>
public static class PosterRenderer
{
    private const int W = 1000, H = 1500;
    private const float MaxW = W - 100;

    private static readonly SKColor White = new(255, 255, 255, 245), Muted = new(255, 255, 255, 204), Faint = new(255, 255, 255, 128);
    private static readonly SKSamplingOptions Sampling = new(SKCubicResampler.Mitchell);

    private static readonly Lazy<Dictionary<string, SKTypeface>> Fonts = new(() =>
    {
        var asm = Assembly.GetExecutingAssembly();
        return new[] { "Bold", "ExtraBold", "Black" }.ToDictionary(
            w => w,
            w => SKTypeface.FromStream(asm.GetManifestResourceStream($"Jellyfin.Plugin.OneSheet.Fonts.Inter-{w}.ttf")!));
    });

    private static SKFont Font(string weight, float size) => new(Fonts.Value[weight], size) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };

    /// <summary>Renders the poster and returns JPEG bytes.</summary>
    public static byte[] Render(PosterInfo info, SKBitmap? poster, SKBitmap? logo)
    {
        using var posterImg = poster is null ? null : SKImage.FromBitmap(poster);
        var (tint, accent) = SampleColours(poster);

        using var surface = SKSurface.Create(new SKImageInfo(W, H, SKColorType.Rgba8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        c.Clear(SKColors.Black);
        Cover(c, posterImg, 0, null);

        // Progressive blur: a blurred copy faded in towards the bottom.
        c.SaveLayer();
        using (var blur = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(26, 26) }) Cover(c, posterImg, 70, blur);
        using (var mask = new SKPaint { Shader = Ease(H * .6f, H * .84f, SKColors.Black, 1), BlendMode = SKBlendMode.DstIn })
            c.DrawRect(0, 0, W, H, mask);
        c.Restore();

        // Fade tinted with the poster's own colour.
        using (var fade = new SKPaint { Shader = Ease(H * .5f, H, tint, .9f) }) c.DrawRect(0, H * .5f, W, H * .5f, fade);

        // Top: quality capsule over a soft fade.
        var segs = new[] { info.Resolution, info.Hdr, info.Audio }.Where(s => !string.IsNullOrEmpty(s)).ToList();
        if (segs.Count > 0)
        {
            using (var top = new SKPaint { Shader = Ease(320, 0, SKColors.Black, .5f) }) c.DrawRect(0, 0, W, 320, top);
            DrawCapsule(c, posterImg, tint, segs!, info.Hdr, 110);
        }

        // Bottom: one line (genre • IMDb • Letterboxd/Popcorn), logo or title above it.
        float y = H - 112, f = 66;
        var items = LineItems(info, f);
        if (RowWidth(items, f * .34f) > MaxW) { f = MathF.Floor(f * MaxW / RowWidth(items, f * .34f)); items = LineItems(info, f); }
        if (items.Count > 0)
        {
            WithShadow(c, 10, new SKColor(0, 0, 0, 153), () => Row(c, items, y - f / 2, f * .34f));
            y -= f + 72;
        }

        if (logo is not null && IsCutOut(logo)) WithShadow(c, 15, new SKColor(0, 0, 0, 140), () => DrawLogo(c, logo, y));
        else WithShadow(c, 12, new SKColor(0, 0, 0, 128), () => DrawTitle(c, info.Title, accent, y));

        using var snap = surface.Snapshot();
        using var data = snap.Encode(SKEncodedImageFormat.Jpeg, 92);
        return data.ToArray();
    }

    // ---------- library tile ----------

    /// <summary>16:9 library tile: a title's textless backdrop, darkened, with the library name and item count.</summary>
    /// <remarks>No backdrop? <paramref name="wall"/> (the library's own thumbnails) becomes a tilted, dimmed thumbnail wall.</remarks>
    public static byte[] RenderLibrary(SKBitmap? backdrop, string name, string countLine, IReadOnlyList<SKBitmap>? wall = null)
    {
        const int tw = 1280, th = 720;
        using var surface = SKSurface.Create(new SKImageInfo(tw, th, SKColorType.Rgba8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        if (backdrop is null && wall is { Count: > 0 })
        {
            DrawWall(c, wall, tw, th);
        }
        else if (backdrop is null)
        {
            using var g = new SKPaint { Shader = SKShader.CreateLinearGradient(new(0, 0), new(tw, th), [new SKColor(0x2b, 0x3a, 0x55), new SKColor(0x0b, 0x0d, 0x12)], SKShaderTileMode.Clamp) };
            c.DrawRect(0, 0, tw, th, g);
        }
        else
        {
            using var img = SKImage.FromBitmap(backdrop);
            var sc = Math.Max((float)tw / img.Width, (float)th / img.Height);
            float w = img.Width * sc, h = img.Height * sc;
            c.DrawImage(img, SKRect.Create((tw - w) / 2, (th - h) / 2, w, h), Sampling);
        }

        // Even darkening plus a soft vignette so the name reads on any image (a busy thumbnail wall needs more).
        using (var dim = new SKPaint { Color = new SKColor(0, 0, 0, backdrop is null && wall is { Count: > 0 } ? (byte)150 : (byte)90) }) c.DrawRect(0, 0, tw, th, dim);
        using (var vig = new SKPaint { Shader = SKShader.CreateRadialGradient(new(tw / 2f, th / 2f), tw * .62f, [SKColors.Transparent, new SKColor(0, 0, 0, 170)], [.35f, 1f], SKShaderTileMode.Clamp) })
            c.DrawRect(0, 0, tw, th, vig);

        var title = name.ToUpperInvariant();
        float f = 170;
        while (f > 60) { using var probe = Font("Black", f); if (Measure(title, probe, 4) <= tw - 160) break; f -= 6; }
        using var nameFont = Font("Black", f);
        using var countFont = Font("Bold", 38);
        using var white = new SKPaint { Color = White, IsAntialias = true };
        using var muted = new SKPaint { Color = Muted, IsAntialias = true };
        var cy = th / 2f - 18;
        WithShadow(c, 18, new SKColor(0, 0, 0, 160), () =>
        {
            Text(c, title, tw / 2f, cy, nameFont, white, SKTextAlign.Center, 4);
            Text(c, countLine, tw / 2f, cy + f * .5f + 52, countFont, muted, SKTextAlign.Center, 10);
        });

        using var snap = surface.Snapshot();
        using var data = snap.Encode(SKEncodedImageFormat.Jpeg, 92);
        return data.ToArray();
    }

    /// <summary>Rows of 16:9 thumbnails, rotated a little and overscanned so no edge shows; rows are offset like bricks.</summary>
    private static void DrawWall(SKCanvas c, IReadOnlyList<SKBitmap> thumbs, int tw, int th)
    {
        const float cw = 300, ch = 169, gap = 10;
        c.Clear(new SKColor(0x0b, 0x0d, 0x12));
        c.Save();
        c.Translate(tw / 2f, th / 2f);
        c.RotateDegrees(-8);
        using var blur = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(1.2f, 1.2f) };
        var n = 0;
        for (var row = -4; row <= 4; row++)
        {
            var y = row * (ch + gap) - ch / 2;
            var shift = row % 2 == 0 ? 0 : (cw + gap) / 2;
            for (var col = -4; col <= 4; col++)
            {
                var img = thumbs[n++ % thumbs.Count];
                var x = col * (cw + gap) - cw / 2 + shift;
                // Cover-crop each thumbnail into its cell.
                var sc = Math.Max(cw / img.Width, ch / img.Height);
                float sw = cw / sc, sh = ch / sc;
                var src = SKRect.Create((img.Width - sw) / 2, (img.Height - sh) / 2, sw, sh);
                using var rr = new SKRoundRect(SKRect.Create(x, y, cw, ch), 10);
                c.Save();
                c.ClipRoundRect(rr, antialias: true);
                c.DrawBitmap(img, src, SKRect.Create(x, y, cw, ch), blur);
                c.Restore();
            }
        }

        c.Restore();
    }

    // ---------- backdrop framing ----------

    /// <summary>Cuts a full-height 2:3 slice out of a wide backdrop, framed on the most detailed part (people, objects) rather than flat wall or sky.</summary>
    public static SKBitmap CropToPoster(SKBitmap backdrop)
    {
        var cw = (int)Math.Round(backdrop.Height * 2 / 3.0);
        if (cw >= backdrop.Width) return backdrop.Copy();

        // Detail map on a small greyscale copy: column sums of gradient strength.
        const int sw = 192;
        var sh = Math.Max(2, (int)Math.Round(sw * (double)backdrop.Height / backdrop.Width));
        using var small = backdrop.Resize(new SKImageInfo(sw, sh, SKColorType.Gray8), new SKSamplingOptions(SKFilterMode.Linear));
        var px = small.GetPixelSpan();
        var energy = new float[sw];
        for (var y = 1; y < sh; y++)
            for (var x = 1; x < sw; x++)
            {
                int i = y * small.RowBytes + x;
                energy[x] += Math.Abs(px[i] - px[i - 1]) + Math.Abs(px[i] - px[i - small.RowBytes]);
            }

        var win = Math.Max(1, (int)Math.Round(sw * (double)cw / backdrop.Width));
        var x0 = (int)Math.Round(BestWindow(energy, win) * (double)backdrop.Width / sw);
        x0 = Math.Clamp(x0, 0, backdrop.Width - cw);

        var crop = new SKBitmap(cw, backdrop.Height);
        using var c = new SKCanvas(crop);
        c.DrawBitmap(backdrop, SKRect.Create(x0, 0, cw, backdrop.Height), SKRect.Create(0, 0, cw, backdrop.Height));
        return crop;
    }

    /// <summary>Start of the window of width <paramref name="win"/> with the most energy, nudged towards the centre on near-ties.</summary>
    public static int BestWindow(ReadOnlySpan<float> energy, int win)
    {
        var n = energy.Length;
        if (win >= n) return 0;
        float sum = 0, total = 0;
        for (var i = 0; i < n; i++) total += energy[i];
        for (var i = 0; i < win; i++) sum += energy[i];
        var mid = (n - win) / 2f;
        int best = 0;
        var bestScore = float.MinValue;
        for (var x = 0; ; x++)
        {
            // Up to 10% of the frame's average window energy as a pull towards the centre.
            var score = sum - ((total * win / n * 0.1f) + 1e-3f) * Math.Abs(x - mid) / Math.Max(mid, 1);
            if (score > bestScore) { bestScore = score; best = x; }
            if (x + win >= n) break;
            sum += energy[x + win] - energy[x];
        }

        return best;
    }

    // ---------- background ----------

    private static void Cover(SKCanvas c, SKImage? img, float bleed, SKPaint? paint)
    {
        if (img is null)
        {
            using var p = new SKPaint { Shader = SKShader.CreateLinearGradient(new(0, 0), new(W, H), [new SKColor(0x2b, 0x3a, 0x55), new SKColor(0x0b, 0x0d, 0x12)], SKShaderTileMode.Clamp) };
            c.DrawRect(0, 0, W, H, p);
            return;
        }

        float bw = W + bleed * 2, bh = H + bleed * 2;
        var s = Math.Max(bw / img.Width, bh / img.Height);
        float w = img.Width * s, h = img.Height * s;
        c.DrawImage(img, SKRect.Create((W - w) / 2, (H - h) / 2, w, h), Sampling, paint);
    }

    /// <summary>Smoothstep alpha ramp from y0 (transparent) to y1 (maxA), so fades have no visible start line.</summary>
    private static SKShader Ease(float y0, float y1, SKColor rgb, float maxA)
    {
        var colors = new SKColor[11];
        var pos = new float[11];
        for (var i = 0; i <= 10; i++)
        {
            var t = i / 10f;
            pos[i] = t;
            colors[i] = rgb.WithAlpha((byte)Math.Round(255 * maxA * t * t * (3 - 2 * t)));
        }

        return SKShader.CreateLinearGradient(new(0, y0), new(0, y1), colors, pos, SKShaderTileMode.Clamp);
    }

    /// <summary>Average colour of the poster's bottom 30%: darkened for the fade, lightened for a text title.</summary>
    private static (SKColor Tint, SKColor Accent) SampleColours(SKBitmap? poster)
    {
        if (poster is null) return (SKColors.Black, SKColors.White);
        double r = 0, g = 0, b = 0;
        var n = 0;
        for (var yi = 0; yi < 16; yi++)
        for (var xi = 0; xi < 16; xi++)
        {
            var px = poster.GetPixel(xi * poster.Width / 16, (int)(poster.Height * (.7 + .3 * yi / 16)));
            r += px.Red; g += px.Green; b += px.Blue; n++;
        }

        r /= n; g /= n; b /= n;
        SKColor Mix(double k, double add) => new((byte)(r * k + add), (byte)(g * k + add), (byte)(b * k + add));
        return (Mix(.18, 0), Mix(.4, 255 * .6));
    }

    private static void WithShadow(SKCanvas c, float sigma, SKColor color, Action draw)
    {
        using var p = new SKPaint { ImageFilter = SKImageFilter.CreateDropShadow(0, 2, sigma, sigma, color) };
        c.SaveLayer(p);
        draw();
        c.Restore();
    }

    // ---------- text ----------

    /// <summary>Draws text vertically centred on cy (cap-height centre), with optional letter spacing.</summary>
    private static void Text(SKCanvas c, string t, float x, float cy, SKFont font, SKPaint paint, SKTextAlign align = SKTextAlign.Left, float spacing = 0)
    {
        var baseline = cy + font.Metrics.CapHeight / 2;
        var w = Measure(t, font, spacing);
        var x0 = align == SKTextAlign.Center ? x - w / 2 : align == SKTextAlign.Right ? x - w : x;
        if (spacing == 0) { c.DrawText(t, x0, baseline, SKTextAlign.Left, font, paint); return; }
        foreach (var ch in Elements(t))
        {
            c.DrawText(ch, x0, baseline, SKTextAlign.Left, font, paint);
            x0 += font.MeasureText(ch) + spacing;
        }
    }

    private static float Measure(string t, SKFont font, float spacing = 0) =>
        spacing == 0 ? font.MeasureText(t) : Elements(t).Sum(e => font.MeasureText(e)) + spacing * Math.Max(0, Elements(t).Count() - 1);

    private static IEnumerable<string> Elements(string t)
    {
        var e = StringInfo.GetTextElementEnumerator(t);
        while (e.MoveNext()) yield return e.GetTextElement();
    }

    // ---------- quality capsule ----------

    private static void DrawCapsule(SKCanvas c, SKImage? posterImg, SKColor tint, List<string> segs, string? hdr, float cy)
    {
        const float h = 100, padX = 30, spacing = 1;
        float size = 52;
        float[] ws;
        do
        {
            using var f = Font("ExtraBold", size);
            ws = segs.Select(t => Measure(t, f, spacing) + padX * 2).ToArray();
        }
        while (ws.Sum() > MaxW && --size > 24);

        float w = ws.Sum(), x0 = (W - w) / 2, y = cy - h / 2;
        var rect = new SKRoundRect(SKRect.Create(x0, y, w, h), h / 2);

        // Frosted glass: the blurred poster inside the pill.
        c.Save();
        c.ClipRoundRect(rect, antialias: true);
        using (var blur = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(18, 18) }) Cover(c, posterImg, 40, blur);
        using (var t = new SKPaint { Color = tint.WithAlpha(153) }) c.DrawRect(rect.Rect, t);
        c.Restore();
        using (var border = new SKPaint { Color = new SKColor(255, 255, 255, 51), Style = SKPaintStyle.Stroke, StrokeWidth = 2, IsAntialias = true })
            c.DrawRoundRect(new SKRoundRect(SKRect.Create(x0 + 1, y + 1, w - 2, h - 2), h / 2 - 1), border);

        using var font = Font("ExtraBold", size);
        var x = x0;
        for (var i = 0; i < segs.Count; i++)
        {
            if (i > 0)
            {
                using var div = new SKPaint { Color = new SKColor(255, 255, 255, 56) };
                c.DrawRect(x - 1, y + 22, 2, h - 44, div);
            }

            using var p = new SKPaint { Color = White, IsAntialias = true };
            if (segs[i] == hdr)
            {
                var (a, b) = hdr == "DV" ? (new SKColor(0xdc, 0xc2, 0xff), new SKColor(0xff, 0x94, 0xd0)) : (new SKColor(0xff, 0xe3, 0x9a), new SKColor(0xff, 0xb0, 0x66));
                p.Shader = SKShader.CreateLinearGradient(new(x, 0), new(x + ws[i], 0), [a, b], SKShaderTileMode.Clamp);
            }

            Text(c, segs[i], x + ws[i] / 2, cy, font, p, SKTextAlign.Center, spacing);
            x += ws[i];
        }
    }

    // ---------- bottom line ----------

    private sealed record Item(float W, Action<SKCanvas, float, float> Draw);

    private static List<Item> LineItems(PosterInfo info, float f)
    {
        var parts = new List<Item>();
        var font = Font("Bold", f);
        var gap = f * .22f;
        if (!string.IsNullOrEmpty(info.Genre))
            parts.Add(new Item(Measure(info.Genre, font), (cv, x, cy) => { using var p = new SKPaint { Color = Muted, IsAntialias = true }; Text(cv, info.Genre, x, cy, font, p); }));

        // Letterboxd has no TV; Popcorn (RT audience score) only on TV.
        var ratings = new List<(string Kind, string? Value)> { ("imdb", info.Imdb), (info.IsTv ? "pop" : "lb", info.IsTv ? info.Popcorn : info.Letterboxd) };
        foreach (var (kind, value) in ratings)
        {
            if (string.IsNullOrEmpty(value)) continue;
            var t = kind == "pop" ? value + "%" : value;
            var lh = f * .62f;
            var lw = LogoWidth(kind, lh);
            parts.Add(new Item(lw + gap + Measure(t, font), (cv, x, cy) =>
            {
                DrawRatingLogo(cv, kind, lh, x, cy);
                using var p = new SKPaint { Color = White, IsAntialias = true };
                Text(cv, t, x + lw + gap, cy, font, p);
            }));
        }

        var r = f * .07f;
        var outItems = new List<Item>();
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0) outItems.Add(new Item(r * 2, (cv, x, cy) => { using var p = new SKPaint { Color = Faint, IsAntialias = true }; cv.DrawCircle(x + r, cy, r, p); }));
            outItems.Add(parts[i]);
        }

        return outItems;
    }

    private static float RowWidth(List<Item> items, float gap) => items.Sum(i => i.W) + gap * Math.Max(0, items.Count - 1);

    private static void Row(SKCanvas canvas, List<Item> items, float cy, float gap)
    {
        var x = (W - RowWidth(items, gap)) / 2;
        foreach (var it in items) { it.Draw(canvas, x, cy); x += it.W + gap; }
    }

    private static float LogoWidth(string kind, float h) => kind switch
    {
        "imdb" => h * 1.9f,
        "lb" => h * .3f * 2 + h * .3f * 1.5f * 2,
        _ => h * .82f,
    };

    private static void DrawRatingLogo(SKCanvas c, string kind, float h, float x, float cy)
    {
        using var p = new SKPaint { IsAntialias = true };
        switch (kind)
        {
            case "imdb":
            {
                var w = h * 1.9f;
                p.Color = new SKColor(0xf5, 0xc5, 0x18);
                c.DrawRoundRect(SKRect.Create(x, cy - h / 2, w, h), h * .16f, h * .16f, p);
                using var f = Font("Black", h * .56f);
                p.Color = SKColors.Black;
                Text(c, "IMDb", x + w / 2, cy - h * .03f, f, p, SKTextAlign.Center);
                break;
            }

            case "lb":
            {
                float r = h * .3f, step = r * 1.5f;
                var cols = new[] { new SKColor(0xff, 0x80, 0x00), new SKColor(0x00, 0xe0, 0x54), new SKColor(0x40, 0xbc, 0xf4) };
                for (var i = 0; i < 3; i++) { p.Color = cols[i]; c.DrawCircle(x + r + i * step, cy, r, p); }
                break;
            }

            default:
            {
                // shortcut: hand-drawn popcorn bucket (red/white stripes, kernels on top); swap for the real icon if licensing allows
                float w = h * .82f, top = cy - h * .12f, bot = cy + h * .5f, inset = w * .16f;
                p.Color = new SKColor(0xff, 0xe7, 0xa3);
                foreach (var (dx, dy, rr) in new[] { (.24f, .02f, .2f), (.5f, -.08f, .23f), (.76f, .02f, .2f) })
                    c.DrawCircle(x + w * dx, top + h * dy, h * rr, p);
                using var bucket = new SKPath();
                bucket.MoveTo(x, top); bucket.LineTo(x + w, top); bucket.LineTo(x + w - inset, bot); bucket.LineTo(x + inset, bot); bucket.Close();
                p.Color = new SKColor(0xfa, 0x32, 0x0a);
                c.DrawPath(bucket, p);
                c.Save();
                c.ClipPath(bucket, antialias: true);
                p.Color = SKColors.White;
                foreach (var s in new[] { .27f, .6f }) c.DrawRect(x + w * s, top, w * .14f, bot - top, p);
                c.Restore();
                break;
            }
        }
    }

    // ---------- logo / title ----------

    /// <summary>
    /// True for a real logo: letters cut out on a transparent background. TMDB sometimes has a whole
    /// picture uploaded as the "logo" (an opaque box); those fall back to the text title.
    /// </summary>
    public static bool IsCutOut(SKBitmap logo)
    {
        const int n = 48;
        var clear = 0;
        for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++)
                if (logo.GetPixel((int)((i + .5) * logo.Width / n), (int)((j + .5) * logo.Height / n)).Alpha < 16) clear++;
        return clear >= n * n / 10; // real logos are mostly empty space; boxed pictures have none
    }

    /// <summary>
    /// Visible bounds of a logo (alpha &gt; 16) plus the centre of its "body": columns with a real amount of solid ink.
    /// Thin lines poking out the sides (Dune's lens flare after the E) are drawn but don't count for centring.
    /// </summary>
    public static (int X, int Y, int W, int H, float Cx) LogoBox(ReadOnlySpan<byte> rgba, int w, int h, int rowBytes)
    {
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        var ink = new int[w];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var a = rgba[y * rowBytes + x * 4 + 3];
            if (a > 16) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            if (a > 128) ink[x]++;
        }

        if (x1 < 0) return (0, 0, w, h, w / 2f);
        var min = ink.Max() * .08; // a 2–4px flare line is under 8% of the tallest column
        var c0 = Array.FindIndex(ink, n => n > min);
        var c1 = Array.FindLastIndex(ink, n => n > min);
        if (c0 < 0) { c0 = x0; c1 = x1; }
        return (x0, y0, x1 - x0 + 1, y1 - y0 + 1, (c0 + c1 + 1) / 2f);
    }

    private static void DrawLogo(SKCanvas c, SKBitmap logo, float bottom)
    {
        using var rgba = logo.ColorType == SKColorType.Rgba8888 || logo.ColorType == SKColorType.Bgra8888 ? null : logo.Copy(SKColorType.Rgba8888);
        var src = rgba ?? logo;
        var b = LogoBox(src.GetPixelSpan(), src.Width, src.Height, src.RowBytes);

        // Body centred exactly; scale capped so the longer side (body + flare) still ends 20px inside the edge.
        float left = b.Cx - b.X, right = b.X + b.W - b.Cx;
        var s = new[] { 880f / b.W, 280f / b.H, MathF.Sqrt(170000f / (b.W * b.H)), (W / 2f - 20) / Math.Max(left, right) }.Min();
        float w = b.W * s, h = b.H * s, x = W / 2f - left * s;
        using var img = SKImage.FromBitmap(src);
        using var p = new SKPaint { IsAntialias = true };
        c.DrawImage(img, SKRect.Create(b.X, b.Y, b.W, b.H), SKRect.Create(x, bottom - h, w, h), Sampling, p);
    }

    /// <summary>Text title fallback: big spaced capitals tinted from the poster; two big lines beat one small one.</summary>
    private static void DrawTitle(SKCanvas c, string title, SKColor accent, float bottom)
    {
        var t = title.ToUpperInvariant();
        if (t.Length == 0) return;
        const float spacing = 6;
        float f = 130;
        var lines = new[] { t };
        bool Fit(string s) { using var font = Font("Bold", f); return Measure(s, font, spacing) <= MaxW; }

        while (!Fit(t) && f > 104) f -= 4;
        if (!Fit(t))
        {
            f = 130;
            var spaces = Enumerable.Range(0, t.Length).Where(i => t[i] == ' ').ToList();
            if (spaces.Count > 0)
            {
                var i = spaces.MinBy(s => Math.Abs(s - t.Length / 2f));
                lines = [t[..i], t[(i + 1)..]];
            }

            while (!lines.All(Fit) && f > 40) f -= 4;
        }

        using var fnt = Font("Bold", f);
        using var p = new SKPaint { Color = accent, IsAntialias = true };
        var lh = f * 1.02f;
        for (var i = 0; i < lines.Length; i++)
            Text(c, lines[i], W / 2f, bottom - (lines.Length - 1 - i) * lh - f / 2, fnt, p, SKTextAlign.Center, spacing);
    }
}
