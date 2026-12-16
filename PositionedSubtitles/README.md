# Positioned Subtitles

<p align="center">
    <img src="Jellyfin.Plugin.PositionedSubtitles/PositionedSubtitles.png" width="800" />
</p>

Per-user subtitle styles and working SRT positioning for the Jellyfin web client and the TV apps built on it (Tizen, webOS). Nothing is written to the media folders: subtitles are styled while they are being served.

## Why

- The web player renders SRT as plain text tracks and strips `{\anN}` tags. Lines that the subtitle author moved to the top of the screen, for example so they do not cover on-screen text, still show at the bottom. Kodi honours these tags.
- Polish SRT files often mark italics with a slash at the start of a line (`/Tekst`), a habit from MicroDVD. No Jellyfin client understands it, so they show the slash.
- ASS tracks are rendered by libass with the style from the file, usually white. The client's subtitle appearance settings do not apply to them.
- The client's appearance settings are stored only in the device's `localStorage` and are never sent to the server, so the server cannot reuse them.

## What it does

For every user with an enabled style (Dashboard → Plugins → Positioned Subtitles):

| Track | What the client gets |
| --- | --- |
| SRT with `{\anN}` in a selected language, embedded or external | Announced as ASS and converted on the fly with the user's style; positioning works. The text is cleaned up first |
| SRT without positioning tags | Unchanged (except the clean-up below), so the client's own appearance settings still apply |
| ASS/SSA in a selected language | Rounding overlaps removed (see below); if enabled in the style, white styles recoloured to the user's text colour; fonts, sizes, positions and coloured signs are kept |
| Anything else, or users without a style | Jellyfin's normal response (except the clean-up below) |

The text clean-up below (`/` italics, MicroDVD codes, adverts) is separate: it applies to every SRT track for **all** users, clients and languages, also without a style. Unless the track is converted to ASS because of `{\anN}`, its format stays, so the client's appearance and position settings apply.

Only the clients listed in the settings get the changes in the table (default: `Jellyfin Web`, `Jellyfin for Tizen`, `Jellyfin for webOS`). Kodi and Android TV are left alone, apart from the clean-up.

### How it works

- An HTTP middleware rewrites `Items/{id}/PlaybackInfo`. For the requesting user, positioned SRT tracks get codec `ass` and a `Stream.ass` URL. The subtitle URLs of the selected languages also get a `PsUser=<user id>` tag, because the libass worker downloads them without auth headers.
- Every other subtitle response (JSON, VTT, SRT or ASS) that Jellyfin makes from an SRT track is cleaned up on its way out if the track needs it (`/` italics, MicroDVD codes, adverts).
- `Videos/.../Subtitles/{index}/Stream.ass` is served through Jellyfin's own `Stream.srt` response, so authorisation and stream-index handling stay Jellyfin's. The SRT is converted with Jellyfin's ffmpeg and the user's style. ASS responses are recoloured. If anything fails, the client gets Jellyfin's normal response.
- The user comes from the request token; the `PsUser` tag is only a fallback. Changing the tag can only select another user's subtitle style; it gives no access to anything else.

### Slash italics

A `/` at the start of a line makes that line italic, also after a dialogue dash or tags (`- /Tekst`, `{\an8}/Tekst`). A closing slash (`/Tekst/`) is removed. Slashes elsewhere (`24/7`, `km/h`) and `//` are left alone. A track needs at least two marked lines, so a single credit or OCR error does not count. External SRT files are read from disk to detect this; the files themselves are never changed.

### Clean-up of SRT text

Like slash italics, these apply to every SRT track for all users, clients and languages, only change what is sent, and can be switched off separately:

- **MicroDVD codes** left by converters and shown as text: `{y:i}` makes its line italic, `{Y:i}` the rest of the cue (also `b`, `u`, `s`); colours, fonts, sizes and positions are removed. Other text in braces is kept.
- **Adverts of subtitle sites:** lines of known services (NapiProjekt, Napisy24, OpenSubtitles, YTS and others) and `.:: site ::.` banners. Other web addresses and translators' names are kept. A cue left without text is removed.

### Line placement

- **Rounding overlaps:** ASS times have 10 ms steps, and converting SRT can make back-to-back lines overlap by 10 ms. libass then stacks the second line above the first for as long as it is shown, so it appears too high. Overlaps of up to 20 ms are removed, also in existing ASS tracks; longer ones are intentional and kept.
- **Films wider than 16:9:** the clients draw ASS only over the picture, never on the black bars. The vertical margin counts from the edge of a 16:9 screen, so the bar is subtracted from it and the text sits as low in the picture as possible. Putting it on the bar itself is not possible with ASS.
- **Keeping wide films' subtitles on the black bars (Tizen, webOS):** these apps draw ASS on a canvas the size of the picture, but draw text subtitles in their own element over the whole screen, and that element accepts HTML (`<span style>`, passed through DOMPurify). With **Keep subtitles on the black bars of wide films** on (default), a film wider than 1.9:1 keeps its SRT track as text on these apps; the plugin serves its `Stream.js` with every cue wrapped in a fixed-position span in the user's style. Dialogue then sits on the bottom bar, `{\an8}` lines on the top bar, measured from the screen edge like `MarginV`. The position comes from the `{\anN}` tag in Jellyfin's JSON or, if Jellyfin dropped it, from the SRT file by the cue's start time. It needs the app's subtitle styling set to Auto or Custom; with Native the tags are ignored and the text shows in the app's own style.

### Subtitle cache repair

Jellyfin caches extracted subtitles as `data/subtitles/xx/<id>/<stream index>.srt` and checks the cache only against the video's size and modification time. Stream indices are ordered [external subtitles][external audio][embedded streams]. Adding or removing an external subtitle file (downloaded or added by hand) therefore shifts every embedded index, and the cache then serves the wrong language.

The scheduled task **Positioned subtitles maintenance** (Library, daily at 05:00):

- records the offset in `.positioned-subs.offset` in each cache folder and renames the cache files when the offset changes;
- extracts subtitles of the selected languages that are missing from the cache, because positioning is detected from the cache;
- removes `.ass` files written by v1, which carry the plugin's marker. Files without the marker are never touched.

Leaving `Write .ass files next to videos` on keeps the v1 behaviour instead.

## Settings

- **Languages:** ISO 639-2 or 639-1 codes, for example `pol` or `pl, en`.
- **Only SRT tracks with positioning tags:** when unchecked, every SRT track in the selected languages gets the user's style.
- **Show lines starting with "/" in italics:** on by default; applies to everyone and does not depend on live styling.
- **Fix MicroDVD codes** and **Remove adverts of subtitle sites:** the same, see above.
- **User styles:** for each user, an enable switch, font, size, colours, outline, shadow, bold, optional background box, distance from the edge, and recolouring of ASS tracks. A live preview in a 16:9 frame shows the result; libass on the TV can differ slightly.
  - A new style starts from the subtitle look the user has in Jellyfin: the web app's subtitle settings saved in the browser you are using (`localStorage`, `<user id>-localplayersubtitleappearance3`), or Jellyfin's defaults when there are none. **Match the current Jellyfin look** copies them again. The conversion is approximate (desktop layout, 1080p).
  - The styles are stored in their own file, `plugins/configurations/Jellyfin.Plugin.PositionedSubtitles.UserStyles.json`, not in the plugin's XML configuration. Styles saved by v2.1 are moved there on the first start. The settings page reads and writes them through `GET`/`POST /PositionedSubtitles/UserStyles` (administrators only).

## Build and install

Install **Positioned Subtitles** from the plugin repository catalog (`manifest.json`), or build from source:

```bash
dotnet test Jellyfin.Plugin.PositionedSubtitles.Tests
./build.sh                # output/: dll, meta.json, zip
./build.sh install        # copy into the local "jellyfin" container, then: docker restart jellyfin
```

The tests that pipe SRT through ffmpeg run only when `POSUBS_FFMPEG` points to an ffmpeg binary or wrapper.

## Limitations

- It depends on the `PlaybackInfo` JSON shape and the subtitle URL format of Jellyfin 12; check it after major upgrades.
- Slash italics, MicroDVD codes and adverts can only be changed in subtitles the server sends. Clients that read the media files directly, embedded tracks played from the original file and burned-in subtitles are not fixed, and neither is MicroDVD text saved as `.srt`.
- Burned-in subtitles (transcoding) and clients outside the configured list are not styled.
