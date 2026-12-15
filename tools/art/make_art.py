"""Draws docs/logo.png and docs/banner.png. Run from the repo root: python tools/art/make_art.py"""
from PIL import Image, ImageDraw, ImageFilter, ImageFont

FONTS = "Jellyfin.Plugin.OneSheet/Fonts/"
S = 4  # supersampling factor, downscaled at the end for smooth edges


def font(weight, size):
    return ImageFont.truetype(f"{FONTS}Inter-{weight}.ttf", size * S)


def lerp(a, b, t):
    return tuple(round(x + (y - x) * t) for x, y in zip(a, b))


def gradient(w, h, stops, diagonal=False):
    """Vertical (or diagonal) multi-stop gradient as an RGBA image."""
    img = Image.new("RGBA", (w, h))
    px = img.load()
    for y in range(h):
        for x in range(w if diagonal else 1):
            t = (x / w + y / h) / 2 if diagonal else y / (h - 1)
            for (p0, c0), (p1, c1) in zip(stops, stops[1:]):
                if p0 <= t <= p1:
                    col = lerp(c0, c1, (t - p0) / (p1 - p0))
                    break
            if diagonal:
                px[x, y] = col
            else:
                for xx in range(w):
                    px[xx, y] = col
    return img


def rounded_mask(w, h, r):
    m = Image.new("L", (w, h), 0)
    ImageDraw.Draw(m).rounded_rectangle((0, 0, w - 1, h - 1), r, fill=255)
    return m


def poster_mark(size):
    """The mark: a tiny OneSheet poster — warm artwork, quality pill on top, logo bar + rating line below."""
    w, h = round(size * .62), round(size * .93)
    art = gradient(w, h, [(0, (255, 176, 92, 255)), (.45, (244, 86, 104, 255)), (.75, (92, 58, 170, 255)), (1, (18, 14, 32, 255))])
    ov = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(ov)
    # quality pill
    pw, ph = w * .62, h * .11
    d.rounded_rectangle(((w - pw) / 2, h * .07, (w + pw) / 2, h * .07 + ph), ph / 2, fill=(20, 16, 30, 150), outline=(255, 255, 255, 90), width=max(1, round(size * .006)))
    seg = pw / 3
    for i, col in enumerate([(255, 255, 255, 240), (222, 196, 255, 240), (255, 255, 255, 240)]):
        cx = (w - pw) / 2 + seg * (i + .5)
        d.rounded_rectangle((cx - seg * .28, h * .07 + ph * .38, cx + seg * .28, h * .07 + ph * .62), ph * .12, fill=col)
    # logo bar + rating line
    d.rounded_rectangle((w * .16, h * .68, w * .84, h * .76), h * .02, fill=(255, 255, 255, 245))
    d.rounded_rectangle((w * .2, h * .83, w * .34, h * .88), h * .012, fill=(245, 197, 24, 255))
    d.rounded_rectangle((w * .38, h * .835, w * .52, h * .875), h * .012, fill=(255, 255, 255, 220))
    for i, col in enumerate([(255, 128, 0), (0, 224, 84), (64, 188, 244)]):
        r = h * .022
        cx = w * .58 + i * r * 1.5
        d.ellipse((cx - r, h * .855 - r, cx + r, h * .855 + r), fill=col + (255,))
    d.rounded_rectangle((w * .75, h * .835, w * .86, h * .875), h * .012, fill=(255, 255, 255, 220))
    art.alpha_composite(ov)
    out = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    out.paste(art, (0, 0), rounded_mask(w, h, round(size * .07)))
    return out


def with_shadow(canvas, img, xy, blur, alpha=150):
    sh = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    a = img.getchannel("A").point(lambda v: v * alpha // 255)
    sh.paste((0, 0, 0, 255), (xy[0], xy[1] + blur // 3), a)
    canvas.alpha_composite(sh.filter(ImageFilter.GaussianBlur(blur)))
    canvas.alpha_composite(img, xy)


def logo(px=512):
    n = px * S
    bg = gradient(n, n, [(0, (40, 30, 70, 255)), (1, (12, 12, 20, 255))], diagonal=True)
    tile = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    tile.paste(bg, (0, 0), rounded_mask(n, n, round(n * .22)))
    mark = poster_mark(n * .8)
    with_shadow(tile, mark, ((n - mark.width) // 2, (n - mark.height) // 2), round(n * .03))
    return tile.resize((px, px), Image.LANCZOS)


def banner(w=1280, h=720):
    W, H = w * S, h * S
    img = gradient(W, H, [(0, (34, 24, 60, 255)), (1, (10, 10, 16, 255))], diagonal=True)
    mark = poster_mark(H * .62)
    with_shadow(img, mark, (round(W * .1), (H - mark.height) // 2), round(H * .03))
    d = ImageDraw.Draw(img)
    x = round(W * .1) + mark.width + 70 * S
    d.text((x, H * .3), "OneSheet", font=font("Black", 128), fill=(255, 255, 255, 255))
    d.text((x, H * .3 + 160 * S), "Posters that show what you actually have.", font=font("Bold", 34), fill=(255, 255, 255, 190))
    # sample capsule
    f = font("ExtraBold", 34)
    segs = ["4K", "DV", "TRUEHD 7.1"]
    ws = [d.textlength(s, font=f) + 44 * S for s in segs]
    y, ch = H * .3 + 240 * S, 68 * S
    ov = Image.new("RGBA", img.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(ov)
    d.rounded_rectangle((x, y, x + sum(ws), y + ch), ch / 2, fill=(255, 255, 255, 22), outline=(255, 255, 255, 60), width=2 * S)
    cx = x
    for i, (s, sw) in enumerate(zip(segs, ws)):
        if i:
            d.rectangle((cx - S, y + 16 * S, cx + S, y + ch - 16 * S), fill=(255, 255, 255, 60))
        d.text((cx + sw / 2, y + ch / 2), s, font=f, anchor="mm", fill=(222, 196, 255, 255) if s == "DV" else (255, 255, 255, 245))
        cx += sw
    img.alpha_composite(ov)
    return img.resize((w, h), Image.LANCZOS)


if __name__ == "__main__":
    logo().save("docs/logo.png")
    banner().save("docs/banner.png")
    print("wrote docs/logo.png, docs/banner.png")
