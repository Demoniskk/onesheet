<p align="center">
  <img src="docs/banner.png" alt="OneSheet — posters that show what you actually have" width="720">
</p>

**OneSheet** gives every movie and show in Jellyfin a clean, minimal poster: TMDB's textless artwork with the
title logo, the ratings you care about, and the **real quality of the file on your server**, not what some
release is supposed to have.

<p align="center">
  <img src="docs/examples.jpg" alt="Example posters for Dune: Part Two, The Odyssey, Inception and Game of Thrones" width="860">
</p>

- **Your actual files.** `4K │ DV │ TRUEHD 7.1` comes from the media streams Jellyfin probed, so a 1080p copy
  says 1080p. Covers 4K/1440p/1080p/720p/SD, Dolby Vision, HDR10+, HDR10, HLG, and TrueHD, DTS:X, DTS-HD (MA / HR),
  DD+, DD, AC-4, LPCM, FLAC, AAC, Opus and more, with channels.
- **Ratings that matter.** IMDb + Letterboxd for movies, IMDb + Rotten Tomatoes Popcorn score for shows.
- **Made for the grid.** Everything is sized to stay readable on Jellyfin's small poster cards.
- **Automatic.** New movies and shows get their poster during the normal library scan. When a show's episodes
  arrive later, or you upgrade a release, its poster is redrawn by itself.
- **Library tiles too (optional).** Tick libraries under *Library tiles* in the plugin settings and their home-screen
  tile becomes a textless backdrop of one of their titles with the library name on top; a new title is picked every
  day. Off by default.
- **Picky about artwork.** Highest-rated textless poster and logo from TMDB. No textless poster? It crops one out of
  the best textless backdrop, framed on the people rather than empty wall or sky. Logos are centred on their
  letters (lens flares and glows don't push them off-centre), and ultra-wide logos are skipped for better-shaped ones.

## Install

1. In Jellyfin, open **Dashboard → Plugins → Repositories** and add the OneSheet repository:
   ```
   https://raw.githubusercontent.com/Demoniskk/onesheet/main/manifest.json
   ```
2. Install **OneSheet** from **Dashboard → Plugins → Catalog**.
3. Restart Jellyfin.

Requires **Jellyfin 12.4** or newer.

## Set up

1. **Dashboard → Plugins → OneSheet**: paste your API keys.
   | Key | Needed for | Get one |
   |---|---|---|
   | TMDB API key | posters and logos (required) | free at [themoviedb.org](https://www.themoviedb.org/settings/api) |
   | MDBList API key | IMDb, Letterboxd and Popcorn ratings | free at [mdblist.com](https://mdblist.com/preferences/) |
2. For each **Movies** and **Shows** library: **Manage library → Image fetchers → Primary**, tick **OneSheet**
   and drag it to the top.
3. To redo the posters you already have: library **⋯ → Refresh metadata → Replace existing images**.

From then on it runs by itself.

## Troubleshooting

- **A poster didn't change.** Check that OneSheet is ticked and first in the library's *Image fetchers*, and
  that the item has a TMDB id (*Edit metadata → External IDs*).
- **No ratings.** Add an MDBList key. Brand-new releases sometimes have no ratings yet.
- **A show has no quality capsule.** Its episodes weren't scanned when the poster was made. It's redrawn
  automatically about 30 seconds after the episodes are scanned.
- Anything else: look for lines starting with `OneSheet:` in **Dashboard → Logs**.

## What comes from where

| On the poster | Source |
|---|---|
| Resolution, HDR, audio codec + channels | the file's media streams in Jellyfin (shows: S01E01) |
| Poster artwork, logo | TMDB |
| IMDb, Letterboxd, Popcorn | MDBList |
| Genre | Jellyfin metadata |

Your API keys are stored only in the plugin settings on your own server.

## Building from source

```sh
dotnet build Jellyfin.Plugin.OneSheet -c Release
```

Copy `Jellyfin.Plugin.OneSheet/bin/Release/net10.0/Jellyfin.Plugin.OneSheet.dll` into `plugins/OneSheet/` in your
Jellyfin data folder and restart.

`tools/RenderTest` renders posters without Jellyfin and runs the self-checks:

```sh
TMDB_KEY=... MDBLIST_KEY=... dotnet run --project tools/RenderTest -- renders movie:693134 tv:1399
```

Releases: push a tag like `v1.0.1`. The release workflow builds the plugin, attaches the zip to a GitHub release
and adds the version to `manifest.json`.

## License

GPL-3.0, see [LICENSE](LICENSE). Uses the [Inter](https://rsms.me/inter/) font (SIL Open Font License,
`Jellyfin.Plugin.OneSheet/Fonts/Inter-OFL.txt`). Poster artwork and logos come from TMDB and belong to their
owners. This product uses the TMDB API but is not endorsed or certified by TMDB.
