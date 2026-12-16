using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.HdrLabels.Services;

namespace Jellyfin.Plugin.HdrLabels.Tests;

[TestClass]
public class ItemJsonRewriterTests
{
    // Shaped like the Dune item on the test server: DV profile 8.1 with HDR10+ that Jellyfin probed.
    private const string DuneVideoStream = """
        {"Codec":"hevc","ColorTransfer":"smpte2084","VideoRange":"HDR","VideoRangeType":"DOVIWithHDR10Plus",
         "DvProfile":8,"DvBlSignalCompatibilityId":1,"RpuPresentFlag":1,"BlPresentFlag":1,"Hdr10PlusPresentFlag":true,
         "DisplayTitle":"4K HEVC Dolby Vision Profile 8.1 (HDR10)","AverageFrameRate":23.976025,"Type":"Video","Index":0}
        """;

    private const string AudioStream = """
        {"Codec":"truehd","Profile":"Dolby TrueHD + Dolby Atmos","DisplayTitle":"Angielski - Dolby TrueHD + Dolby Atmos - 7.1 - Domyślny","Type":"Audio","Index":1}
        """;

    private static string Rewrite(string json)
    {
        var result = ItemJsonRewriter.Rewrite(Encoding.UTF8.GetBytes(json));
        return result == null ? json : Encoding.UTF8.GetString(result);
    }

    private static IEnumerable<string> VideoDisplayTitles(string json)
    {
        using var document = JsonDocument.Parse(json);
        var titles = new List<string>();
        Collect(document.RootElement, titles);
        return titles;

        static void Collect(JsonElement element, List<string> titles)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                if (element.TryGetProperty("Type", out var type) && type.GetString() == "Video")
                {
                    titles.Add(element.GetProperty("DisplayTitle").GetString()!);
                }

                foreach (var property in element.EnumerateObject())
                {
                    Collect(property.Value, titles);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    Collect(item, titles);
                }
            }
        }
    }

    [TestMethod]
    public void Rewrite_ItemDetails_RewritesStreamsInMediaStreamsAndMediaSources()
    {
        var json = $$"""
            {"Name":"Diuna","Id":"f42826a1efb91d7ae0220d4d51194cfc",
             "MediaSources":[{"Id":"f42826a1efb91d7ae0220d4d51194cfc","MediaStreams":[{{DuneVideoStream}},{{AudioStream}}]}],
             "MediaStreams":[{{DuneVideoStream}},{{AudioStream}}]}
            """;

        var result = Rewrite(json);

        CollectionAssert.AreEqual(
            new[] { "4K HEVC · Dolby Vision 8.1 · HDR10+ · HDR10", "4K HEVC · Dolby Vision 8.1 · HDR10+ · HDR10" },
            VideoDisplayTitles(result).ToArray());
    }

    [TestMethod]
    public void Rewrite_LeavesEverythingElseAsItWas()
    {
        var json = $$"""{"Items":[{"Name":"Diuna","MediaStreams":[{{DuneVideoStream}},{{AudioStream}}]}],"TotalRecordCount":1}""";

        var result = Rewrite(json);

        // Numbers keep their text, Polish letters are not escaped, and only the title differs.
        StringAssert.Contains(result, "\"AverageFrameRate\":23.976025");
        StringAssert.Contains(result, "Angielski - Dolby TrueHD + Dolby Atmos - 7.1 - Domyślny");
        StringAssert.Contains(result, "\"VideoRangeType\":\"DOVIWithHDR10Plus\"");
        var expected = JsonDocument.Parse(json.Replace("4K HEVC Dolby Vision Profile 8.1 (HDR10)", "4K HEVC · Dolby Vision 8.1 · HDR10+ · HDR10"));
        Assert.AreEqual(Normalize(expected.RootElement), Normalize(JsonDocument.Parse(result).RootElement));
    }

    [TestMethod]
    public void Rewrite_CamelCaseJson_IsRewrittenToo()
    {
        var json = """
            {"mediaStreams":[{"codec":"hevc","videoRangeType":"HDR10Plus","displayTitle":"4K HEVC HDR","type":"Video"}]}
            """;

        var result = Rewrite(json);

        StringAssert.Contains(result, "\"displayTitle\":\"4K HEVC · HDR10+ · HDR10\"");
    }

    [TestMethod]
    public void Rewrite_PlainHdr10_NamesHdr10InsteadOfHdr()
    {
        var json = """{"MediaStreams":[{"VideoRangeType":"HDR10","VideoRange":"HDR","DisplayTitle":"4K HEVC HDR","Type":"Video"}]}""";

        StringAssert.Contains(Rewrite(json), "\"DisplayTitle\":\"4K HEVC · HDR10\"");
    }

    [TestMethod]
    [DataRow("""{"MediaStreams":[{"VideoRangeType":"SDR","VideoRange":"SDR","DisplayTitle":"1080p H264 SDR","Type":"Video"}]}""")]
    [DataRow("""{"MediaStreams":[{"VideoRangeType":"DOVIInvalid","DisplayTitle":"4K HEVC HDR","Type":"Video"}]}""")]
    [DataRow("""{"MediaStreams":[{"VideoRangeType":"HDR10","DisplayTitle":"4K HEVC HDR","Type":"Subtitle"}]}""")]
    [DataRow("""{"Items":[{"Name":"No streams"}]}""")]
    [DataRow("""{"VideoRangeType":"HDR10", broken""")]
    [DataRow("not json, but mentions VideoRangeType")]
    public void Rewrite_NothingToChange_ReturnsNull(string json)
    {
        Assert.IsNull(ItemJsonRewriter.Rewrite(Encoding.UTF8.GetBytes(json)));
    }

    private static string Normalize(JsonElement element) => JsonSerializer.Serialize(element, new JsonSerializerOptions
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    });
}
