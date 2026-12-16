using System.Collections.Generic;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.PositionedSubtitles.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Comma separated subtitle languages (ISO 639-2 like "pol" or ISO 639-1 like "pl").</summary>
    public string Languages { get; set; } = "pol";

    /// <summary>
    /// Style subtitles on the fly (no files): for users with an enabled style, SRT tracks are
    /// announced as ASS and served converted with that style; ASS tracks are served recoloured.
    /// </summary>
    public bool LiveStyling { get; set; } = true;

    /// <summary>Client names (Authorization "Client=") for which SRT tracks are announced as ASS.</summary>
    public string LiveClients { get; set; } = "Jellyfin Web, Jellyfin for Tizen, Jellyfin for webOS";

    /// <summary>
    /// Per-user styles of v2.1. They now live in their own file (<see cref="UserStyleStore"/>);
    /// this list is only read to move them there and is empty afterwards.
    /// </summary>
    public List<UserStyle> UserStyles { get; set; } = new();

    /// <summary>Keeps the empty legacy element out of the XML file.</summary>
    public bool ShouldSerializeUserStyles() => UserStyles.Count > 0;

    /// <summary>
    /// Old behaviour: write .ass files next to the videos with <see cref="Style"/>. When false, the
    /// scheduled task removes files it wrote earlier (only those carrying its marker).
    /// </summary>
    public bool WriteSidecarFiles { get; set; }

    /// <summary>Style for sidecar files (old mode).</summary>
    public SubtitleStyle Style { get; set; } = new();

    /// <summary>
    /// For films wider than 16:9 on Tizen and webOS, keep SRT tracks as text styled with HTML instead of
    /// converting them to ASS, which those clients draw only over the picture. Dialogue then stays on the
    /// black bar and {\anN} lines are still positioned.
    /// </summary>
    public bool WideFilmsOnBars { get; set; } = true;

    /// <summary>Only convert tracks that contain {\anN} tags. When false every matching SRT track is converted.</summary>
    public bool OnlyPositioned { get; set; } = true;

    /// <summary>
    /// Show lines starting with "/" in italics (common in Polish SRT), for every user, client and language.
    /// Tracks without {\anN} keep their format, so the client's own subtitle settings still apply to them.
    /// </summary>
    public bool SlashItalics { get; set; } = true;

    /// <summary>Turn MicroDVD codes left in SRT ({y:i}, {C:$aaccff}) into tags or remove them, for everyone.</summary>
    public bool MicroDvdCodes { get; set; } = true;

    /// <summary>Remove lines added by subtitle sites from SRT, for everyone. Translators' names are kept.</summary>
    public bool RemoveAds { get; set; } = true;

    /// <summary>Sidecar mode only: also write recoloured copies of embedded ASS/SSA tracks.</summary>
    public bool RestyleEmbeddedAss { get; set; } = true;

    /// <summary>
    /// Detect and fix subtitle cache files whose stream indices were shifted by external
    /// subtitle/audio files added after extraction (Jellyfin names the cache by stream index).
    /// </summary>
    public bool RepairShiftedCache { get; set; } = true;

    /// <summary>Extract embedded subtitles when the cache for a selected track is missing (reads the whole video file).</summary>
    public bool ExtractMissing { get; set; } = true;

    /// <summary>Log what would be done without touching any file.</summary>
    public bool DryRun { get; set; }
}
