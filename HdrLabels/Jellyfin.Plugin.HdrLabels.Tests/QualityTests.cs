using System.Text.Json;
using Jellyfin.Plugin.HdrLabels.Configuration;
using Jellyfin.Plugin.HdrLabels.Controllers;
using Jellyfin.Plugin.HdrLabels.Middleware;
using Jellyfin.Plugin.HdrLabels.Services;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.HdrLabels.Tests;

[TestClass]
public class QualityRaterTests
{
    [TestMethod]
    [DataRow(3840, 2160, "4K")]
    [DataRow(3840, 1600, "4K")] // letterboxed film counts by its width
    [DataRow(1920, 800, "1080p")]
    [DataRow(1920, 1080, "1080p")]
    [DataRow(1280, 720, "720p")]
    [DataRow(720, 576, "SD")]
    public void GetResolutionClass_UsesWidthOrHeight(int width, int height, string expected)
    {
        Assert.AreEqual(expected, QualityRater.GetResolutionClass(width, height));
    }

    [TestMethod]
    // Bitrates and codecs taken from the test server's library.
    [DataRow(22_800_000L, 3840, 1604, "hevc", 23.976f, QualityRating.Good)] // Dune, 4K WEB-DL
    [DataRow(60_000_000L, 3840, 2160, "hevc", 23.976f, QualityRating.Great)] // UHD Blu-ray remux
    [DataRow(10_200_000L, 3840, 2160, "hevc", 23.976f, QualityRating.Average)] // small UHD encode
    [DataRow(1_800_000L, 3840, 2160, "av1", 23.976f, QualityRating.Poor)]
    [DataRow(4_000_000L, 1920, 1080, "hevc", 23.976f, QualityRating.Average)]
    [DataRow(30_000_000L, 1920, 1080, "h264", 23.976f, QualityRating.Great)] // Blu-ray remux
    [DataRow(7_000_000L, 1920, 1080, "h264", 23.976f, QualityRating.Average)] // needs 7.5 for Good in H.264
    [DataRow(7_000_000L, 1920, 1080, "hevc", 23.976f, QualityRating.Good)]
    [DataRow(36_700_000L, 3840, 2160, "hevc", 50f, QualityRating.Good)] // 50 fps needs 45.5 for Great
    [DataRow(6_000_000L, 720, 576, "mpeg2video", 25f, QualityRating.Good)] // DVD: Good from 3, Great from 6.25 in MPEG-2
    public void Rate_SuggestedThresholds(long bitrate, int width, int height, string codec, float fps, QualityRating expected)
    {
        Assert.AreEqual(expected, QualityRater.Rate(bitrate, width, height, codec, fps));
    }

    [TestMethod]
    public void Rate_UsesConfiguredThresholds()
    {
        var config = new PluginConfiguration { Thresholds4K = new QualityThresholds { Great = 20, Good = 10, Average = 5 } };

        Assert.AreEqual(QualityRating.Great, QualityRater.Rate(22_800_000, 3840, 1604, "hevc", 24, config));
    }

    [TestMethod]
    [DataRow(0, 0, 0)]
    [DataRow(10, 20, 5)] // Great below Good
    [DataRow(30, 10, 15)] // Good below Average
    [DataRow(30, 10, -1)]
    public void GetThresholds_InvalidValues_FallBackToSuggested(double great, double good, double average)
    {
        var config = new PluginConfiguration { Thresholds1080p = new QualityThresholds { Great = great, Good = good, Average = average } };

        var thresholds = config.GetThresholds("1080p");

        Assert.AreEqual(QualityThresholds.Suggested("1080p").Great, thresholds.Great);
        Assert.AreEqual(QualityThresholds.Suggested("1080p").Average, thresholds.Average);
    }

    [TestMethod]
    [DataRow(null, 3840, 2160)]
    [DataRow(0L, 3840, 2160)]
    [DataRow(20_000_000L, null, null)]
    public void Rate_UnknownBitrateOrSize_ReturnsNull(long? bitrate, int? width, int? height)
    {
        Assert.IsNull(QualityRater.Rate(bitrate, width, height, "hevc", 24));
    }

    [TestMethod]
    public void Describe_UsesFirstVideoStream()
    {
        var source = new MediaSourceInfo
        {
            Id = "f42826a1efb91d7ae0220d4d51194cfc",
            Bitrate = 30_000_000,
            MediaStreams =
            [
                new MediaStream { Type = MediaStreamType.Audio, BitRate = 3_000_000 },
                new MediaStream { Type = MediaStreamType.Video, BitRate = 22_800_000, Width = 3840, Height = 1604, Codec = "hevc", RealFrameRate = 23.976f }
            ]
        };

        var quality = QualityController.Describe(source);

        Assert.AreEqual("f42826a1efb91d7ae0220d4d51194cfc", quality.MediaSourceId);
        Assert.AreEqual(22_800_000L, quality.VideoBitrate);
        Assert.AreEqual("Good", quality.Rating);
    }

    [TestMethod]
    public void Describe_NoVideoBitrate_HasNoRating()
    {
        var quality = QualityController.Describe(new MediaSourceInfo { Id = "x", MediaStreams = [new MediaStream { Type = MediaStreamType.Video, Width = 1920, Height = 1080 }] });

        Assert.IsNull(quality.VideoBitrate);
        Assert.IsNull(quality.Rating);
    }
}

[TestClass]
public class TranslationsTests
{
    [TestMethod]
    public void EveryLanguage_HasEveryEnglishKey_WithTheSamePlaceholders()
    {
        var english = Translations.For("en");
        Assert.IsGreaterThanOrEqualTo(12, Translations.Languages.Count());
        foreach (var language in Translations.Languages)
        {
            var texts = Translations.For(language);
            foreach (var (key, value) in english)
            {
                Assert.IsTrue(texts.ContainsKey(key), $"{language}: {key}");
                Assert.IsFalse(string.IsNullOrWhiteSpace(texts[key]), $"{language}: {key}");
                foreach (var placeholder in new[] { "{example}", "{withTitle}", "{withoutTitle}", "{value}", "{resolution}" })
                {
                    Assert.AreEqual(value.Contains(placeholder), texts[key].Contains(placeholder), $"{language}: {key} {placeholder}");
                }
            }
        }
    }

    [TestMethod]
    [DataRow("pl", "pl")]
    [DataRow("pl-PL", "pl")]
    [DataRow("PT_br", "pt")]
    [DataRow("de-AT", "de")]
    [DataRow("ja", null)]
    [DataRow("", null)]
    [DataRow(null, null)]
    public void ResolveLanguage_MatchesExactCodeThenItsFirstPart(string? code, string? expected)
    {
        Assert.AreEqual(expected, Translations.ResolveLanguage(code));
    }

    [TestMethod]
    public void For_UnknownLanguage_IsEnglish()
    {
        Assert.AreEqual("Quality", Translations.For("ja")["QualityRowLabel"]);
        Assert.AreEqual("Jakość", Translations.For("pl-PL")["QualityRowLabel"]);
        Assert.AreEqual("Przeciętna", Translations.For("pl")["RatingAverage"]);
    }

    [TestMethod]
    public void QualityRowScript_InlinesTheRowTextsOfEveryLanguage()
    {
        var html = QualityRowScript.Html;

        Assert.DoesNotContain("__HDRLABELS_TRANSLATIONS__", html);
        StringAssert.Contains(html, QualityRowScript.Marker);
        var json = html[(html.IndexOf("var TEXTS = ", StringComparison.Ordinal) + "var TEXTS = ".Length)..];
        json = json[..json.IndexOf(";\n", StringComparison.Ordinal)];
        var texts = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(json)!;
        Assert.AreEqual("Jakość", texts["pl"]["QualityRowLabel"]);
        Assert.AreEqual("Мбит/с", texts["ru"]["UnitMbps"]);
        Assert.DoesNotContain("ThresholdsHelp", texts["en"].Keys, "only the row texts go into every page");
    }
}

[TestClass]
public class WebScriptMiddlewareTests
{
    [TestMethod]
    [DataRow("/web/", true)]
    [DataRow("/web/index.html", true)]
    [DataRow("/jellyfin/web/index.html", true)]
    [DataRow("/web/main.jellyfin.bundle.js", false)]
    [DataRow("/Items", false)]
    [DataRow(null, false)]
    public void IsIndexHtmlPath(string? path, bool expected)
    {
        Assert.AreEqual(expected, WebScriptMiddleware.IsIndexHtmlPath(path));
    }

    [TestMethod]
    public void InsertScript_BeforeBodyEnd_Once()
    {
        var once = WebScriptMiddleware.InsertScript("<html><body><div></div></body></html>")!;
        var twice = WebScriptMiddleware.InsertScript(once)!;

        StringAssert.EndsWith(once, "</script></body></html>");
        Assert.AreEqual(once, twice);
    }

    [TestMethod]
    public void InsertScript_NoBody_ReturnsNull()
    {
        Assert.IsNull(WebScriptMiddleware.InsertScript("<html>"));
    }
}
