using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.HdrLabels.Configuration;

/// <summary>
/// HDR Labels settings.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets a value indicating whether a video stream's own title tag (for example
    /// "Encoded by …" or a release name) stays at the start of its title, as Jellyfin shows it.
    /// When false the title is left out: "4K HEVC · HDR10" instead of "Encoded by … - 4K - HEVC - HDR10".
    /// </summary>
    public bool ShowStreamTitle { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the web client's item details page gets a quality
    /// row with the video bitrate and its rating.
    /// </summary>
    public bool ShowQualityRow { get; set; } = true;

    /// <summary>
    /// Gets or sets the rating thresholds for 4K video (HEVC Mb/s).
    /// </summary>
    public QualityThresholds Thresholds4K { get; set; } = QualityThresholds.Suggested("4K");

    /// <summary>
    /// Gets or sets the rating thresholds for 1080p video (HEVC Mb/s).
    /// </summary>
    public QualityThresholds Thresholds1080p { get; set; } = QualityThresholds.Suggested("1080p");

    /// <summary>
    /// Gets or sets the rating thresholds for 720p video (HEVC Mb/s).
    /// </summary>
    public QualityThresholds Thresholds720p { get; set; } = QualityThresholds.Suggested("720p");

    /// <summary>
    /// Gets or sets the rating thresholds for SD video (HEVC Mb/s).
    /// </summary>
    public QualityThresholds ThresholdsSd { get; set; } = QualityThresholds.Suggested("SD");

    /// <summary>
    /// Returns the thresholds for a resolution class ("4K", "1080p", "720p" or "SD"). Thresholds
    /// that are not positive and descending are replaced by the suggested ones, so a bad value on
    /// the settings page cannot make every video Great or Poor.
    /// </summary>
    public QualityThresholds GetThresholds(string resolutionClass)
    {
        var configured = resolutionClass switch
        {
            "4K" => Thresholds4K,
            "1080p" => Thresholds1080p,
            "720p" => Thresholds720p,
            _ => ThresholdsSd
        };

        return configured?.IsValid == true ? configured : QualityThresholds.Suggested(resolutionClass);
    }
}
