using System.Text.Json.Nodes;
using Jellyfin.Plugin.PositionedSubtitles.Configuration;
using Jellyfin.Plugin.PositionedSubtitles.Services;

namespace Jellyfin.Plugin.PositionedSubtitles.Tests;

[TestClass]
public sealed class BarsHtmlTests
{
    private static readonly SubtitleStyle Yellow = new() { FontSize = 64, PrimaryColor = "#FFFF00", MarginV = 54, Outline = 3, Shadow = 0 };

    private static string[] Texts(string json) =>
        JsonNode.Parse(json)!["TrackEvents"]!.AsArray().Select(e => (string)e!["Text"]!).ToArray();

    [TestMethod]
    public void Apply_PutsAn8AtTheTopAndDialogueAtTheBottom()
    {
        const string json = """{"TrackEvents":[{"Id":"1","StartPositionTicks":10000000,"Text":"{\\an8}ARRAKIN\nSTOLICA"},{"Id":"2","StartPositionTicks":20000000,"Text":"<i>Dialog.</i>"}]}""";
        var texts = Texts(BarsHtml.Apply(json, Yellow));

        StringAssert.StartsWith(texts[0], "<span style=\"position:fixed;");
        StringAssert.Contains(texts[0], "top:5vh;");
        StringAssert.Contains(texts[0], ">ARRAKIN\nSTOLICA</span></span>");
        Assert.IsFalse(texts[0].Contains("{\\an8}"), "the tag is removed");
        StringAssert.Contains(texts[1], "bottom:5vh;");
        StringAssert.Contains(texts[1], "><i>Dialog.</i></span></span>");
        StringAssert.Contains(texts[1], "color:#ffff00;");
        StringAssert.Contains(texts[1], "font-size:5.153vh;", "64 / 1.15 CSS px at 1080p");
    }

    [TestMethod]
    public void Apply_TakesThePositionFromTheFileWhenJellyfinDroppedTheTag()
    {
        const string srt = "1\r\n00:00:01,000 --> 00:00:02,000\r\nZwykły.\r\n\r\n2\r\n00:12:00,887 --> 00:12:05,308\r\n{\\an8}ARRAKIN\r\nSTOLICA\r\n";
        var positions = BarsHtml.PositionsFromSrt(srt);
        Assert.AreEqual(1, positions.Count);
        Assert.AreEqual(8, positions[720887]);

        const string json = """{"TrackEvents":[{"StartPositionTicks":7208870000,"Text":"ARRAKIN\nSTOLICA"},{"StartPositionTicks":10000000,"Text":"Zwykły."}]}""";
        var texts = Texts(BarsHtml.Apply(json, Yellow, positions));
        StringAssert.Contains(texts[0], "top:5vh;");
        StringAssert.Contains(texts[1], "bottom:5vh;");
    }

    [TestMethod]
    public void Wrap_UsesABoxAndKeepsTheStyleAttributeSafe()
    {
        var boxed = new SubtitleStyle { FontName = "Evil\"; x:'y", Background = true, BackgroundColor = "#102030", BackgroundOpacity = 50, PrimaryColor = "red" };
        string html = BarsHtml.Wrap("Tekst", 9, boxed);

        StringAssert.Contains(html, "font-family:'Evil xy',Arial,sans-serif;");
        StringAssert.Contains(html, "background:rgba(16,32,48,0.5);");
        StringAssert.Contains(html, "color:#ffffff;", "invalid colours fall back");
        StringAssert.Contains(html, "text-align:right;");
        StringAssert.Contains(html, "top:");
        Assert.AreEqual(4, html.Split('"').Length - 1, "only the two style attributes use double quotes");
    }
}
