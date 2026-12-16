namespace Jellyfin.Plugin.HdrLabels.Configuration;

/// <summary>
/// Minimum video bitrates, in Mb/s of HEVC at up to 30 fps, for each rating of one resolution
/// class. Below <see cref="Average"/> a video is rated Poor.
/// </summary>
public class QualityThresholds
{
    /// <summary>
    /// The resolution classes, best first.
    /// </summary>
    public static readonly IReadOnlyList<string> ResolutionClasses = ["4K", "1080p", "720p", "SD"];

    /// <summary>
    /// Gets or sets the minimum bitrate for Great.
    /// </summary>
    public double Great { get; set; }

    /// <summary>
    /// Gets or sets the minimum bitrate for Good.
    /// </summary>
    public double Good { get; set; }

    /// <summary>
    /// Gets or sets the minimum bitrate for Average.
    /// </summary>
    public double Average { get; set; }

    /// <summary>
    /// Gets a value indicating whether all thresholds are positive and Great ≥ Good ≥ Average.
    /// </summary>
    public bool IsValid => Average > 0 && Good >= Average && Great >= Good;

    /// <summary>
    /// The suggested thresholds for a resolution class. They follow what typical sources deliver
    /// (the Typical* texts in Localization/*.json): a UHD Blu-ray remux is Great, a 4K WEB-DL is Good.
    /// </summary>
    public static QualityThresholds Suggested(string resolutionClass) => resolutionClass switch
    {
        "4K" => new() { Great = 35, Good = 15, Average = 8 },
        "1080p" => new() { Great = 10, Good = 5, Average = 2 },
        "720p" => new() { Great = 5, Good = 2.5, Average = 1.2 },
        _ => new() { Great = 2.5, Good = 1.2, Average = 0.6 }
    };
}
