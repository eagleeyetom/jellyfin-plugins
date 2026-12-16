using Jellyfin.Plugin.HdrLabels.Configuration;

namespace Jellyfin.Plugin.HdrLabels.Services;

/// <summary>
/// How good a video stream's bitrate is for its resolution and codec.
/// </summary>
public enum QualityRating
{
    /// <summary>Below the "Average" threshold: visible compression artefacts are likely.</summary>
    Poor,

    /// <summary>Typical of low-bitrate streaming and small encodes.</summary>
    Average,

    /// <summary>Typical of good streaming services (WEB-DL) and decent encodes.</summary>
    Good,

    /// <summary>Close to the disc: Blu-ray and UHD Blu-ray remuxes and high-bitrate encodes.</summary>
    Great
}

/// <summary>
/// Rates a video stream by its bitrate. The thresholds (<see cref="QualityThresholds"/>, set on the
/// settings page) are for HEVC at up to 30 fps and are scaled
/// for codecs that need more (H.264, MPEG-2) or fewer (AV1) bits for the same picture, and for
/// high frame rates.
/// </summary>
internal static class QualityRater
{
    /// <summary>
    /// Returns the rating, or null when the bitrate or the size is unknown.
    /// </summary>
    /// <param name="bitrate">Video bitrate in bits per second.</param>
    /// <param name="width">Frame width.</param>
    /// <param name="height">Frame height.</param>
    /// <param name="codec">Codec name as Jellyfin reports it ("hevc", "h264", ...).</param>
    /// <param name="frameRate">Frame rate.</param>
    /// <param name="config">Settings with the thresholds; the suggested ones when null.</param>
    internal static QualityRating? Rate(long? bitrate, int? width, int? height, string? codec, float? frameRate, PluginConfiguration? config = null)
    {
        if (bitrate is not > 0 || (width is not > 0 && height is not > 0))
        {
            return null;
        }

        var thresholds = (config ?? new PluginConfiguration()).GetThresholds(GetResolutionClass(width, height));
        var (great, good, average) = (thresholds.Great, thresholds.Good, thresholds.Average);
        var factor = GetCodecFactor(codec) * (frameRate > 35 ? 1.3 : 1.0);
        var mbps = bitrate.Value / 1_000_000d;

        return mbps >= great * factor ? QualityRating.Great
            : mbps >= good * factor ? QualityRating.Good
            : mbps >= average * factor ? QualityRating.Average
            : QualityRating.Poor;
    }

    /// <summary>
    /// The resolution class, decided by width or height so that letterboxed films count by their
    /// width: 3840×1600 is 4K, 1920×800 is 1080p.
    /// </summary>
    internal static string GetResolutionClass(int? width, int? height)
    {
        var w = width ?? 0;
        var h = height ?? 0;
        return w >= 3200 || h >= 1800 ? "4K"
            : w >= 1700 || h >= 1000 ? "1080p"
            : w >= 1200 || h >= 700 ? "720p"
            : "SD";
    }

    /// <summary>
    /// The bitrate a codec needs for the same picture, relative to HEVC. Listed on the settings
    /// page (ThresholdsHelp in the translations); keep the two in step.
    /// </summary>
    internal static double GetCodecFactor(string? codec)
    {
        return codec?.ToLowerInvariant() switch
        {
            "hevc" or "h265" or "vp9" => 1.0,
            "av1" => 0.75,
            "h264" or "avc" => 1.5,
            "mpeg2video" or "mpeg1video" => 2.5,
            "mpeg4" or "msmpeg4v3" or "msmpeg4v2" or "vc1" or "wmv3" or "vp8" => 2.0,
            _ => 1.5
        };
    }
}
