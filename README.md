# Quality Posters for Jellyfin

Generates clean posters for movies and shows:

- TMDB's textless poster with the title logo on top (highest rated, ultra-wide logos skipped)
- a frosted capsule with the **real** quality of the file on your server: `4K │ DV │ TRUEHD 7.1`
- one line with the genre and ratings: IMDb + Letterboxd for movies, IMDb + Popcorn for shows

Everything is sized to stay readable on Jellyfin's small poster cards.

Requires **Jellyfin 12.4**.

## Install

1. Build: `dotnet build Jellyfin.Plugin.QualityPosters -c Release`
2. Copy `Jellyfin.Plugin.QualityPosters/bin/Release/net10.0/Jellyfin.Plugin.QualityPosters.dll`
   into a new folder `plugins/QualityPosters/` inside your Jellyfin config/data directory, then restart Jellyfin.
3. Dashboard → Plugins → **Quality Posters**: enter your TMDB API key (required) and MDBList API key (for ratings).
4. For each Movies / Shows library: Library settings → **Image fetchers** → enable **Quality Posters** for
   *Primary* and drag it to the top.

New items get their poster automatically while they are scanned. For items you already have:
library ⋯ → **Refresh metadata** → *Replace existing images*.

Shows are often added before their episodes are scanned. The plugin remembers the quality each show's poster
was drawn with and redraws just that poster (about 30 s after a scan settles) once the episodes' quality differs.

## What comes from where

| On the poster | Source |
|---|---|
| Resolution, HDR (DV / HDR10+ / HDR10 / HLG), audio codec + channels | the file's media streams in Jellyfin (shows: first regular episode) |
| Poster artwork, logo | TMDB |
| IMDb, Letterboxd, Popcorn | MDBList |
| Genre | Jellyfin metadata |

## Development

`tools/RenderTest` renders posters locally without Jellyfin and runs the label/logo self-checks:

```sh
TMDB_KEY=... MDBLIST_KEY=... dotnet run --project tools/RenderTest -- renders movie:693134 tv:1399
```

## License

GPL-3.0, see `LICENSE`.

Fonts: [Inter](https://rsms.me/inter/) (SIL Open Font License, see `Jellyfin.Plugin.QualityPosters/Fonts/Inter-OFL.txt`).
