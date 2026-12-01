using Jellyfin.Plugin.PositionedSubtitles.Api;
using Jellyfin.Plugin.PositionedSubtitles.Configuration;
using Jellyfin.Plugin.PositionedSubtitles.Services;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.PositionedSubtitles.Tests;

[TestClass]
public sealed class PlacementTests
{
    private static string Line(string start, string end, string text = "x", int layer = 0) =>
        $"Dialogue: {layer},0:00:{start},0:00:{end},Default,,0,0,0,,{text}";

    private static string Fix(params string[] lines) => AssBuilder.FixRoundingOverlaps(string.Join('\n', lines), out _);

    [TestMethod]
    [DataRow("03.01", "03.00")]
    [DataRow("03.02", "03.00")]
    [DataRow("03.03", "03.03")]
    [DataRow("03.00", "03.00")]
    [DataRow("02.90", "02.90")]
    public void FixRoundingOverlaps_TrimsOnlyRoundingErrors(string end, string expected)
    {
        Assert.AreEqual(
            Line("01.00", expected) + "\n" + Line("03.00", "05.00", "a, b, c"),
            Fix(Line("01.00", end), Line("03.00", "05.00", "a, b, c")));
    }

    [TestMethod]
    public void FixRoundingOverlaps_WorksOnUnsortedLinesAndCrLf()
    {
        Assert.AreEqual(
            Line("03.00", "05.00") + "\r\n" + Line("01.00", "03.00") + "\r\n",
            AssBuilder.FixRoundingOverlaps(Line("03.00", "05.00") + "\r\n" + Line("01.00", "03.01") + "\r\n", out int changed));
        Assert.AreEqual(1, changed);
    }

    [TestMethod]
    public void FixRoundingOverlaps_KeepsSimultaneousShortLayeredAndPlacedLines()
    {
        foreach (var lines in new[]
        {
            new[] { Line("01.00", "02.00"), Line("01.00", "02.00") },
            new[] { Line("01.00", "01.02"), Line("01.00", "01.02") },
            new[] { Line("01.00", "02.01"), Line("02.00", "03.00", layer: 1) },
            new[] { Line("01.00", "02.01", @"{\pos(1,2)}sign"), Line("02.00", "03.00") },
            new[] { Line("01.00", "02.01"), Line("02.00", "03.00", @"{\move(1,2,3,4)}sign") },
        })
        {
            Assert.AreEqual(string.Join('\n', lines), Fix(lines));
        }
    }

    [TestMethod]
    public void FixRoundingOverlaps_NeverEmptiesALine()
    {
        Assert.AreEqual(Line("01.00", "01.01") + "\n" + Line("01.01", "02.00"), Fix(Line("01.00", "01.02"), Line("01.01", "02.00")));
    }

    [TestMethod]
    [DataRow(1920.0 / 1080, 55)]
    [DataRow(1920.0 / 1078, 55)]
    [DataRow(4.0 / 3, 55)]
    [DataRow(1920.0 / 1038, 35)]
    [DataRow(1920.0 / 800, 11)]
    [DataRow(double.NaN, 55)]
    [DataRow(0.0, 55)]
    public void FitMargin_SubtractsTheBlackBar(double aspect, int expected)
    {
        Assert.AreEqual(expected, AssBuilder.FitMargin(55, aspect));
    }

    [TestMethod]
    public void FitMargin_KeepsSmallAndLargeMargins()
    {
        Assert.AreEqual(0, AssBuilder.FitMargin(0, 2.4));
        Assert.AreEqual(81, AssBuilder.FitMargin(200, 2.4), "60 px left of 200 after the 140 px bar");
        StringAssert.EndsWith(AssBuilder.BuildStyleLine(new SubtitleStyle(), 2.4), ",80,80,11,1");
        StringAssert.EndsWith(AssBuilder.BuildStyleLine(new SubtitleStyle()), ",80,80,55,1");
    }

    [TestMethod]
    public void DisplayAspect_FallsBackTo16By9()
    {
        static double Of(MediaStream s) => SubtitleStyleMiddleware.DisplayAspect(new[] { new MediaStream { Type = MediaStreamType.Audio }, s });

        Assert.AreEqual(2.4, Of(new MediaStream { Type = MediaStreamType.Video, Width = 1920, Height = 800 }), 0.001);
        Assert.AreEqual(1.778, Of(new MediaStream { Type = MediaStreamType.Video, Width = 720, Height = 300, IsAnamorphic = true }), 0.001);
        Assert.AreEqual(1.778, Of(new MediaStream { Type = MediaStreamType.Video, Width = 1920, Height = 800, Rotation = 90 }), 0.001);
        Assert.AreEqual(1.778, Of(new MediaStream { Type = MediaStreamType.Video }), 0.001);
        Assert.AreEqual(1.778, SubtitleStyleMiddleware.DisplayAspect(Array.Empty<MediaStream>()), 0.001);
    }
}
