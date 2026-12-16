# HDR Labels

<p align="center">
    <img src="Jellyfin.Plugin.HdrLabels/HdrLabels.png" width="800" />
</p>

Names every HDR format of a video in the title Jellyfin shows for its video stream, on every client, and adds a quality row with the video bitrate and its rating to the web client's details page. Media files are never changed.

## Why

Jellyfin builds a video stream's title from the resolution, the codec and one range item. That item is either a Dolby Vision description or the plain word `HDR`:

- A Dolby Vision file with HDR10+ metadata shows as `4K HEVC Dolby Vision Profile 8.1 (HDR10)`. HDR10+ is not mentioned.
- HDR10 and HDR10+ files without Dolby Vision both show as `4K HEVC HDR`.

Jellyfin does know the difference. Its probe stores the HDR10+ flag, and the stream's `VideoRangeType` (for example `DOVIWithHDR10Plus`) is right; only the title leaves it out.

## What it does

| Video range type | Jellyfin's title | With HDR Labels |
| --- | --- | --- |
| `DOVIWithHDR10Plus` | 4K HEVC Dolby Vision Profile 8.1 (HDR10) | 4K HEVC · Dolby Vision 8.1 · HDR10+ · HDR10 |
| `DOVIWithHDR10` | 4K HEVC Dolby Vision Profile 8.1 (HDR10) | 4K HEVC · Dolby Vision 8.1 · HDR10 |
| `DOVIWithHLG` | 4K HEVC Dolby Vision Profile 8.4 (HLG) | 4K HEVC · Dolby Vision 8.4 · HLG |
| `DOVIWithEL` (profile 7) | 4K HEVC Dolby Vision Profile 7.6 (HDR10) | 4K HEVC · Dolby Vision 7.6 · HDR10 |
| `DOVI` (profile 5) | 4K HEVC Dolby Vision Profile 5 | 4K HEVC · Dolby Vision 5 |
| `HDR10Plus` | 4K HEVC HDR | 4K HEVC · HDR10+ · HDR10 |
| `HDR10` | 4K HEVC HDR | 4K HEVC · HDR10 |
| `HLG` | 4K HEVC HDR | 4K HEVC · HLG |
| `SDR`, `DOVIInvalid` | unchanged | unchanged |

The formats are listed best first, so the label also shows what a player that lacks Dolby Vision or HDR10+ falls back to.

## The video stream's own title

Some files carry a title tag in the video stream, such as an encoder note or the release name. Jellyfin puts it first and joins the other items with ` - `.

By default it stays, and only the range item at the end is replaced: `Encoded by r00t - 4K - HEVC - HDR10+ · HDR10`. If the title tag already contains the range (so Jellyfin did not add it), the title is left alone.

Turn off **Show the video stream's own title** (Dashboard → Plugins → HDR Labels) to drop the tag: `4K HEVC · HDR10+ · HDR10`. SDR streams lose it too (`Breaking Bad - S01E01 - Pilot - 4K - HEVC - SDR` becomes `4K HEVC SDR`). The title without the tag is built by Jellyfin's own code, so resolution and codec read as they do for streams that have no title. The tag itself stays in the file and in the stream's `Title` field.

## Quality row

Below Video, Audio and Subtitles on the item details page, a row shows the video bitrate and how good it is for the video's resolution and codec:

```
Quality    22.8 Mb/s · Good
```

The rating is Great, Good, Average or Poor. It compares the video stream's bitrate with thresholds for its resolution class (4K, 1080p, 720p, SD; letterboxed films count by width, so 3840×1600 is 4K). The thresholds are for HEVC at up to 30 fps and are scaled for other videos:

| Codec or frame rate | Factor |
| --- | --- |
| HEVC, VP9 | ×1 |
| AV1 | ×0.75 |
| H.264 | ×1.5 |
| MPEG-4 (XviD, DivX), VC-1 | ×2 |
| MPEG-2 | ×2.5 |
| above 35 fps | ×1.3 |

Suggested thresholds (Mb/s of HEVC; set your own on the settings page, which shows the suggestions and typical bitrates of common sources next to each field):

| Resolution | Great | Good | Average |
| --- | --- | --- | --- |
| 4K | 35 | 15 | 8 |
| 1080p | 10 | 5 | 2 |
| 720p | 5 | 2.5 | 1.2 |
| SD | 2.5 | 1.2 | 0.6 |

With these, a UHD Blu-ray remux is Great and a 4K WEB-DL (12–25 Mb/s) is Good. Thresholds that are not above zero or not descending are ignored, and the suggested ones are used for that resolution.

The row is added by a script that the plugin puts into the server's `index.html`, so it shows only where the web client is loaded from the server: browsers and apps such as webOS and Jellyfin Media Player. The Tizen app carries its own copy of the web client and never loads the server's `index.html`, so it does not show the row; neither do native apps such as Android TV. It reads the bitrate from `HdrLabels/Quality/{itemId}`, which only answers for items the signed-in user can see. It can be turned off in the settings.

## Languages

The quality row and the settings page are translated into English, Polish, German, French, Spanish, Italian, Dutch, Portuguese (Brazil), Czech, Swedish, Russian and Ukrainian; other languages get English. The language is the one set in Jellyfin's display settings. The translations are in `Jellyfin.Plugin.HdrLabels/Localization/<language>.json`, one file per language with the keys of `en.json`.

## How it works

- An HTTP middleware reads the JSON of the responses that carry media streams: item details, item lists, episodes, resume, latest, next up and `PlaybackInfo`. In each video stream it rewrites `DisplayTitle` from the stream's `VideoRangeType` and Dolby Vision profile. All other fields go out as Jellyfin wrote them.
- `VideoRangeType`, `VideoRange` and the HDR10+ flag are not changed. Jellyfin and clients use them to decide between direct play and transcoding, so playback is not affected.
- Jellyfin compresses responses after the middleware has run. To read them, the middleware asks Jellyfin for uncompressed JSON, then compresses the result itself with Brotli or gzip, as Jellyfin would. Like Jellyfin, it does not compress over HTTPS.
- If a response cannot be read, it is sent unchanged.
- For the quality row, a second middleware adds a script to the web client's `index.html`.

The label is built from what Jellyfin's probe found. A file probed by an older Jellyfin version may lack the HDR10+ flag; refreshing its metadata fixes that.

## Clients

Clients that show the server's stream title (`DisplayTitle`) get the new label: the web client and the apps built on it, such as Tizen (which carries its own copy of it), webOS and Jellyfin Media Player. Clients that build their own description from the raw fields do not show it.

## Building

```bash
./build.sh            # output/: DLL, logo, meta.json and the zip
./build.sh install    # also copies it into the local "jellyfin" container
```
