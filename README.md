# Jellyfin Plugins

[![CI](https://github.com/eagleeyetom/jellyfin-plugins/actions/workflows/ci.yml/badge.svg)](https://github.com/eagleeyetom/jellyfin-plugins/actions/workflows/ci.yml)
[![Jellyfin](https://img.shields.io/badge/Jellyfin-%E2%89%A512.0.0-00A4DC?logo=jellyfin&logoColor=white)](https://jellyfin.org/)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
[![GitHub Release](https://img.shields.io/github/v/release/eagleeyetom/jellyfin-plugins?logo=github&label=release)](https://github.com/eagleeyetom/jellyfin-plugins/releases)

A personal fork of [Atilil/jellyfin-plugins](https://github.com/Atilil/jellyfin-plugins), maintained for my own media server. This fork contains a small set of personal maintenance changes. It is not an official Jellyfin project and is not affiliated with or endorsed by Jellyfin or the original project.

## Installation

1. Open Jellyfin and go to **Administration → Dashboard → Plugins → Repositories**
2. Click **Add** and enter:
    - **Name:** `Personal Jellyfin Plugins`
    - **URL:** `https://raw.githubusercontent.com/eagleeyetom/jellyfin-plugins/refs/heads/main/manifest.json`
3. Click **Save**
4. Go to **Catalog** tab and install the plugins you want
5. Restart Jellyfin

## Available Plugins

### BadgeFin

[![BadgeFin Release](https://img.shields.io/github/v/release/eagleeyetom/jellyfin-plugins?filter=badgefin-*&label=release&color=00A4DC)](https://github.com/eagleeyetom/jellyfin-plugins/releases)

<p align="center">
    <img src="BadgeFin/Jellyfin.Plugin.BadgeFin/BadgeFin.png" width="800" />
</p>

Adds quality badges for resolution, HDR, video codec, audio, languages, and subtitles to media posters and thumbnails. Badges are applied server-side via HTTP middleware, visible on all Jellyfin clients without client-side configuration.

> **Formerly JellyTag.** BadgeFin is this fork's version of [JellyTag](https://github.com/Atilil/jellyfin-plugins) by Atilil, renamed in 2.8.0.0 (with a new plugin ID) so it no longer gets in the way of the original project. If you used JellyTag from this repository: install BadgeFin, which copies your settings and custom badges on first start, then uninstall JellyTag and restart Jellyfin. [Details](BadgeFin/README.md#moving-from-jellytag)

> [!WARNING]
> Do not run BadgeFin and JellyTag at the same time, whether the original JellyTag or this repository's old version. Both draw badges on the same images, so every badge appears twice. Pick one of them.

**Features:**
- Automatic quality detection from video metadata
- Samsung/Tizen TV detection with Dolby Vision filtering and HDR10+ preservation
- Configurable badge position, size, and margin per image type
- Support for posters and thumbnails
- Custom SVG, PNG, and JPEG badges
- File-based image caching for performance
- Works on all clients (web, mobile, TV, Kodi)

[More details](BadgeFin/README.md)

---

### Metadata Notifier

[![Metadata Notifier Release](https://img.shields.io/github/v/release/eagleeyetom/jellyfin-plugins?filter=metadatanotifier-*&label=release&color=00A4DC)](https://github.com/eagleeyetom/jellyfin-plugins/releases)

<p align="center">
    <img src="MetadataNotifier/Jellyfin.Plugin.MetadataNotifier/MetadataNotifier.png" width="800" />
</p>

Sends on-screen toast notifications when playback starts on any client, displaying HDR metadata systems (HDR10+, Dolby Vision, HDR10, HLG, SDR), audio codecs (TrueHD Atmos, DTS-HD MA), and transcoding status.

**Features:**
- Multi-client support (Samsung TVs, web, mobile, etc.)
- HDR, audio codec, and channel detection
- Transcoding status reporting
- Fully configurable display options and duration

[More details](MetadataNotifier/README.md)

---

### Positioned Subtitles

[![Positioned Subtitles Release](https://img.shields.io/github/v/release/eagleeyetom/jellyfin-plugins?filter=positionedsubtitles-*&label=release&color=00A4DC)](https://github.com/eagleeyetom/jellyfin-plugins/releases)

<p align="center">
    <img src="PositionedSubtitles/Jellyfin.Plugin.PositionedSubtitles/PositionedSubtitles.png" width="800" />
</p>

Gives each user a separate subtitle style in the web client and the Tizen and webOS apps, and makes `{\anN}` positioning in SRT work there. Subtitles are styled while they are served: positioned SRT tracks become styled ASS, and white ASS tracks are recoloured. Media files are never modified. A scheduled task also repairs Jellyfin's subtitle cache when external subtitle files shift the stream indices.

**Features:**
- Separate style per user, with a live preview on the settings page
- SRT `{\an8}` lines shown at the top in the web, Tizen and webOS players
- Recolouring of white ASS tracks, keeping fonts, positions and signs
- Repair of subtitle cache files that serve the wrong language after external files are added or removed

[More details](PositionedSubtitles/README.md)

---

### HDR Labels

[![HDR Labels Release](https://img.shields.io/github/v/release/eagleeyetom/jellyfin-plugins?filter=hdrlabels-*&label=release&color=00A4DC)](https://github.com/eagleeyetom/jellyfin-plugins/releases)

<p align="center">
    <img src="HdrLabels/Jellyfin.Plugin.HdrLabels/HdrLabels.png" width="800" />
</p>

Names every HDR format of a video in its stream title: `4K HEVC · Dolby Vision 8.1 · HDR10+ · HDR10` instead of `4K HEVC Dolby Vision Profile 8.1 (HDR10)`, and `HDR10` or `HDR10+` instead of the plain `HDR`. Only the title is rewritten, in the server's responses, so playback decisions do not change. The web client also gets a quality row with the video bitrate and its rating.

**Features:**
- Shows HDR10+ next to Dolby Vision, which Jellyfin's title leaves out
- Tells HDR10, HDR10+ and HLG apart on files without Dolby Vision
- Works on every client that shows the server's stream title, without client-side scripts
- Optionally hides the video stream's own title (encoder notes, release names)
- Quality row on the web details page: video bitrate and a Great/Good/Average/Poor rating, with thresholds set in the settings
- Translated into 12 languages

[More details](HdrLabels/README.md)

---

### Requirements

- Jellyfin 12.0.0 or higher
- .NET 10 SDK (for building)

## License

MIT License - see [LICENSE](LICENSE) file.

## Repository

- **Forked from:** [Atilil/jellyfin-plugins](https://github.com/Atilil/jellyfin-plugins)
- **Fork maintenance:** eagleeyetom

---

## Disclaimer

This project was developed with the assistance of AI (Claude by Anthropic). The code has been reviewed, tested, and validated before publication.
