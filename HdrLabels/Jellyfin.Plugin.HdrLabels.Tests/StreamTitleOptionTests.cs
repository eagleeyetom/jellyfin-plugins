using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.HdrLabels.Services;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.HdrLabels.Tests;

/// <summary>
/// The "show the video stream's own title" option, run on JSON serialized from Jellyfin's own
/// <see cref="MediaStream"/>, so DisplayTitle is exactly what the server sends.
/// </summary>
[TestClass]
public class StreamTitleOptionTests
{
    private static readonly JsonSerializerOptions JellyfinLike = new()
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly JsonSerializerOptions CamelCaseJellyfinLike = new(JellyfinLike)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static MediaStream Hdr10PlusStream(string? title) => new()
    {
        Type = MediaStreamType.Video,
        Codec = "hevc",
        Width = 3840,
        Height = 1600,
        ColorTransfer = "smpte2084",
        ColorPrimaries = "bt2020",
        ColorSpace = "bt2020nc",
        Hdr10PlusPresentFlag = true,
        Title = title
    };

    private static MediaStream SdrStream(string? title) => new()
    {
        Type = MediaStreamType.Video,
        Codec = "h264",
        Width = 1920,
        Height = 1080,
        Title = title
    };

    private static MediaStream DolbyVisionStream(string? title) => new()
    {
        Type = MediaStreamType.Video,
        Codec = "hevc",
        Width = 3840,
        Height = 2160,
        ColorTransfer = "smpte2084",
        ColorPrimaries = "bt2020",
        ColorSpace = "bt2020nc",
        DvProfile = 8,
        DvLevel = 6,
        DvBlSignalCompatibilityId = 1,
        RpuPresentFlag = 1,
        BlPresentFlag = 1,
        ElPresentFlag = 0,
        Hdr10PlusPresentFlag = true,
        Title = title
    };

    private static string RewriteTitle(MediaStream stream, bool showStreamTitle, JsonSerializerOptions? options = null)
    {
        options ??= JellyfinLike;
        var json = JsonSerializer.Serialize(new { MediaStreams = new[] { stream } }, options);
        var rewritten = ItemJsonRewriter.Rewrite(Encoding.UTF8.GetBytes(json), showStreamTitle);
        var root = JsonNode.Parse(rewritten ?? Encoding.UTF8.GetBytes(json))!;
        var first = root.AsObject().First().Value!.AsArray()[0]!.AsObject();
        return first.First(p => string.Equals(p.Key, "DisplayTitle", StringComparison.OrdinalIgnoreCase)).Value!.GetValue<string>();
    }

    [TestMethod]
    public void Hdr10Plus_WithStreamTitle_ShownByDefault()
    {
        Assert.AreEqual("Encoded by r00t - 4K - HEVC - HDR10+ · HDR10", RewriteTitle(Hdr10PlusStream("Encoded by r00t"), showStreamTitle: true));
    }

    [TestMethod]
    public void Hdr10Plus_WithStreamTitle_HiddenWhenOff()
    {
        Assert.AreEqual("4K HEVC · HDR10+ · HDR10", RewriteTitle(Hdr10PlusStream("Encoded by r00t"), showStreamTitle: false));
    }

    [TestMethod]
    public void DolbyVision_WithStreamTitle_HiddenWhenOff()
    {
        Assert.AreEqual("4K HEVC · Dolby Vision 8.1 · HDR10+ · HDR10", RewriteTitle(DolbyVisionStream("CR78~BiTOR"), showStreamTitle: false));
    }

    [TestMethod]
    public void Sdr_WithStreamTitle_HiddenWhenOff()
    {
        Assert.AreEqual("1080p H264 SDR", RewriteTitle(SdrStream("Breaking Bad - S01E01 - Pilot"), showStreamTitle: false));
    }

    [TestMethod]
    public void TitleContainingEverything_HiddenWhenOff_StillGetsResolutionAndCodec()
    {
        // Jellyfin adds nothing after "4K HEVC HDR" because the title already contains it all.
        Assert.AreEqual("4K HEVC · HDR10+ · HDR10", RewriteTitle(Hdr10PlusStream("4K HEVC HDR"), showStreamTitle: false));
    }

    [TestMethod]
    public void CamelCase_WithStreamTitle_HiddenWhenOff()
    {
        Assert.AreEqual("4K HEVC · HDR10+ · HDR10", RewriteTitle(Hdr10PlusStream("Encoded by r00t"), showStreamTitle: false, CamelCaseJellyfinLike));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Sdr_WithoutStreamTitle_IsUnchanged(bool showStreamTitle)
    {
        var json = JsonSerializer.Serialize(new { MediaStreams = new[] { SdrStream(null) } }, JellyfinLike);

        Assert.IsNull(ItemJsonRewriter.Rewrite(Encoding.UTF8.GetBytes(json), showStreamTitle));
    }
}
