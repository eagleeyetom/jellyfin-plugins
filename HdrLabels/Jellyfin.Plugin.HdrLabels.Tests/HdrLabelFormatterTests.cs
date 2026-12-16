using Jellyfin.Data.Enums;
using Jellyfin.Plugin.HdrLabels.Services;

namespace Jellyfin.Plugin.HdrLabels.Tests;

[TestClass]
public class HdrLabelFormatterTests
{
    [TestMethod]
    [DataRow(VideoRangeType.HDR10, null, null, "HDR10")]
    [DataRow(VideoRangeType.HDR10Plus, null, null, "HDR10+ · HDR10")]
    [DataRow(VideoRangeType.HLG, null, null, "HLG")]
    [DataRow(VideoRangeType.DOVI, 5, 0, "Dolby Vision 5")]
    [DataRow(VideoRangeType.DOVIWithHDR10, 8, 1, "Dolby Vision 8.1 · HDR10")]
    [DataRow(VideoRangeType.DOVIWithHDR10Plus, 8, 1, "Dolby Vision 8.1 · HDR10+ · HDR10")]
    [DataRow(VideoRangeType.DOVIWithHLG, 8, 4, "Dolby Vision 8.4 · HLG")]
    [DataRow(VideoRangeType.DOVIWithSDR, 8, 2, "Dolby Vision 8.2 · SDR")]
    [DataRow(VideoRangeType.DOVIWithEL, 7, 6, "Dolby Vision 7.6 · HDR10")]
    [DataRow(VideoRangeType.DOVIWithELHDR10Plus, 7, 6, "Dolby Vision 7.6 · HDR10+ · HDR10")]
    [DataRow(VideoRangeType.DOVIWithHDR10, null, null, "Dolby Vision · HDR10")]
    public void GetLabel_NamesEveryFormatBestFirst(VideoRangeType rangeType, int? profile, int? compatibilityId, string expected)
    {
        Assert.AreEqual(expected, HdrLabelFormatter.GetLabel(rangeType, profile, compatibilityId));
    }

    [TestMethod]
    [DataRow(VideoRangeType.SDR)]
    [DataRow(VideoRangeType.Unknown)]
    [DataRow(VideoRangeType.DOVIInvalid)]
    public void GetLabel_NothingToImprove_ReturnsNull(VideoRangeType rangeType)
    {
        Assert.IsNull(HdrLabelFormatter.GetLabel(rangeType, 8, 1));
    }

    [TestMethod]
    [DataRow("DOVIWithHDR10Plus", VideoRangeType.DOVIWithHDR10Plus)]
    [DataRow("doviWithHdr10Plus", VideoRangeType.DOVIWithHDR10Plus)]
    [DataRow("HDR10", VideoRangeType.HDR10)]
    public void TryParseRangeType_ParsesJellyfinNames(string value, VideoRangeType expected)
    {
        Assert.IsTrue(HdrLabelFormatter.TryParseRangeType(value, out var parsed));
        Assert.AreEqual(expected, parsed);
    }

    [TestMethod]
    [DataRow("9")]
    [DataRow("")]
    [DataRow(null)]
    [DataRow("HDR11")]
    public void TryParseRangeType_RejectsNumbersAndUnknownNames(string? value)
    {
        Assert.IsFalse(HdrLabelFormatter.TryParseRangeType(value, out _));
    }

    [TestMethod]
    [DataRow("4K HEVC Dolby Vision Profile 8.1 (HDR10)", "4K HEVC · Dolby Vision 8.1 · HDR10+ · HDR10")]
    [DataRow("4K HEVC Dolby Vision Profile 5", "4K HEVC · Dolby Vision 8.1 · HDR10+ · HDR10")]
    [DataRow("4K HEVC HDR", "4K HEVC · Dolby Vision 8.1 · HDR10+ · HDR10")]
    [DataRow("1080p AV1 SDR", "1080p AV1 · Dolby Vision 8.1 · HDR10+ · HDR10")]
    [DataRow("HDR", "Dolby Vision 8.1 · HDR10+ · HDR10")]
    public void ReplaceRangePart_NoStreamTitle_ReplacesTheLastItem(string displayTitle, string expected)
    {
        Assert.AreEqual(expected, HdrLabelFormatter.ReplaceRangePart(displayTitle, null, "Dolby Vision 8.1 · HDR10+ · HDR10"));
    }

    [TestMethod]
    public void ReplaceRangePart_StreamTitle_ReplacesOnlyTheAddedItem()
    {
        var result = HdrLabelFormatter.ReplaceRangePart("Main feature - 4K - HEVC - Dolby Vision Profile 8.1 (HDR10)", "Main feature", "Dolby Vision 8.1 · HDR10");

        Assert.AreEqual("Main feature - 4K - HEVC - Dolby Vision 8.1 · HDR10", result);
    }

    [TestMethod]
    [DataRow("Movie HDR - 4K - HEVC", "Movie HDR")] // Jellyfin did not add the range: the title has it
    [DataRow("4K HEVC HDR", "4K HEVC HDR")] // everything is in the title
    [DataRow("Other - 4K - HEVC - HDR", "Something else")] // display title does not start with the stream title
    public void ReplaceRangePart_RangeNotAddedByJellyfin_ReturnsNull(string displayTitle, string streamTitle)
    {
        Assert.IsNull(HdrLabelFormatter.ReplaceRangePart(displayTitle, streamTitle, "HDR10"));
    }

    [TestMethod]
    [DataRow("4K HEVC")] // no range part (unknown range)
    [DataRow("4K HEVC · HDR10")] // already rewritten
    [DataRow("4K HEVC HDR10")]
    [DataRow("")]
    public void ReplaceRangePart_NoRangePart_ReturnsNull(string displayTitle)
    {
        Assert.IsNull(HdrLabelFormatter.ReplaceRangePart(displayTitle, null, "HDR10"));
    }
}
