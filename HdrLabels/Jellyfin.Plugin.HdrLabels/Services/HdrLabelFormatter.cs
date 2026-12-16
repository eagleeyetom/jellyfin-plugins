using System.Globalization;
using System.Text.RegularExpressions;
using Jellyfin.Data.Enums;

namespace Jellyfin.Plugin.HdrLabels.Services;

/// <summary>
/// Builds the HDR part of a video stream's title and puts it in place of the one Jellyfin wrote.
///
/// <para>
/// Jellyfin (checked against 12.4) builds a video stream's <c>DisplayTitle</c> from the resolution,
/// the codec and, last, one range part: "Dolby Vision Profile 8.1 (HDR10)" when the stream has
/// Dolby Vision, otherwise the coarse <c>VideoRange</c> ("HDR" or "SDR"). HDR10+ never appears in
/// it, although <c>VideoRangeType</c>, computed from the same probe data, does know about it. The
/// label made here comes from <c>VideoRangeType</c> and names every format a player can use, best
/// first: "Dolby Vision 8.1 · HDR10+ · HDR10".
/// </para>
/// </summary>
internal static partial class HdrLabelFormatter
{
    /// <summary>
    /// Separates the formats inside the label, and the label from the resolution and codec.
    /// </summary>
    internal const string Separator = " · ";

    // The range part Jellyfin ends a video DisplayTitle with. It is always the last item, preceded
    // by a space (no stream title) or by " - " (stream title present).
    [GeneratedRegex(
        @"(?<=^|\s)(?:Dolby Vision Profile \d+(?:\.\d+)?(?: \((?:HDR10|SDR|HLG)\))?|HDR|SDR)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex JellyfinRangePartRegex();

    /// <summary>
    /// Returns the label for a video stream, or null when there is nothing to improve on (SDR,
    /// unknown or invalid Dolby Vision): the title Jellyfin made is then left as it is.
    /// </summary>
    internal static string? GetLabel(VideoRangeType rangeType, int? dvProfile, int? dvBlSignalCompatibilityId)
    {
        var dolbyVision = GetDolbyVisionName(dvProfile, dvBlSignalCompatibilityId);
        return rangeType switch
        {
            VideoRangeType.HDR10 => "HDR10",
            VideoRangeType.HDR10Plus => Join("HDR10+", "HDR10"),
            VideoRangeType.HLG => "HLG",
            VideoRangeType.DOVI => dolbyVision,

            // Profile 7 (DOVIWithEL) always has an HDR10 base layer.
            VideoRangeType.DOVIWithHDR10 or VideoRangeType.DOVIWithEL => Join(dolbyVision, "HDR10"),
            VideoRangeType.DOVIWithHLG => Join(dolbyVision, "HLG"),
            VideoRangeType.DOVIWithSDR => Join(dolbyVision, "SDR"),
            VideoRangeType.DOVIWithHDR10Plus or VideoRangeType.DOVIWithELHDR10Plus => Join(dolbyVision, "HDR10+", "HDR10"),
            _ => null
        };
    }

    /// <summary>
    /// Parses a <c>VideoRangeType</c> value as it appears in Jellyfin's JSON.
    /// </summary>
    internal static bool TryParseRangeType(string? value, out VideoRangeType rangeType)
    {
        rangeType = VideoRangeType.Unknown;
        return !string.IsNullOrEmpty(value)
            && !char.IsDigit(value[0])
            && Enum.TryParse(value, ignoreCase: true, out rangeType);
    }

    /// <summary>
    /// "Dolby Vision 8.1" from profile 8 and base layer compatibility 1; just "Dolby Vision" when
    /// the profile is unknown.
    /// </summary>
    internal static string GetDolbyVisionName(int? profile, int? compatibilityId)
    {
        if (profile is not > 0)
        {
            return "Dolby Vision";
        }

        var name = "Dolby Vision " + profile.Value.ToString(CultureInfo.InvariantCulture);
        return compatibilityId > 0
            ? name + "." + compatibilityId.Value.ToString(CultureInfo.InvariantCulture)
            : name;
    }

    /// <summary>
    /// Puts <paramref name="label"/> in place of the range part at the end of a Jellyfin video
    /// <c>DisplayTitle</c>. Returns null, meaning "leave it alone", when the title has no such part
    /// (Jellyfin leaves it out when the stream's own title already contains it) or already
    /// carries the label.
    /// </summary>
    /// <param name="displayTitle">The <c>DisplayTitle</c> Jellyfin sent.</param>
    /// <param name="streamTitle">The stream's <c>Title</c> tag, which Jellyfin puts first.</param>
    /// <param name="label">The label from <see cref="GetLabel"/>.</param>
    internal static string? ReplaceRangePart(string displayTitle, string? streamTitle, string label)
    {
        if (string.IsNullOrEmpty(displayTitle) || displayTitle.EndsWith(label, StringComparison.Ordinal))
        {
            return null;
        }

        var hasStreamTitle = !string.IsNullOrEmpty(streamTitle);
        if (hasStreamTitle && !displayTitle.StartsWith(streamTitle!, StringComparison.Ordinal))
        {
            return null;
        }

        var match = JellyfinRangePartRegex().Match(displayTitle);
        if (!match.Success)
        {
            return null;
        }

        if (hasStreamTitle)
        {
            // "Title - 4K - HEVC - HDR": only the items Jellyfin added after the title are ours to change.
            var addedPart = match.Index >= streamTitle!.Length + 3
                && string.CompareOrdinal(displayTitle, match.Index - 3, " - ", 0, 3) == 0;
            return addedPart ? displayTitle[..match.Index] + label : null;
        }

        var prefix = displayTitle[..match.Index].TrimEnd();
        return prefix.Length == 0 ? label : prefix + Separator + label;
    }

    private static string Join(params string[] parts) => string.Join(Separator, parts);
}
