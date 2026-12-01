using Jellyfin.Plugin.PositionedSubtitles.Services;

namespace Jellyfin.Plugin.PositionedSubtitles.Tests;

[TestClass]
public sealed class SlashItalicsTests
{
    private const string Time = "00:00:01,000 --> 00:00:02,000\n";

    /// <summary>A marked cue that makes the track qualify, so the line under test is the only variable.</summary>
    private const string Other = "1\n" + Time + "/a\n\n2\n" + Time + "/b\n\n3\n" + Time;
    private const string OtherItalic = "1\n" + Time + "<i>a</i>\n\n2\n" + Time + "<i>b</i>\n\n3\n" + Time;

    [TestMethod]
    [DataRow("/Dawno, dawno temu,", "<i>Dawno, dawno temu,</i>")]
    [DataRow("/ w odległej galaktyce", "<i>w odległej galaktyce</i>")]
    [DataRow("/Jedna\n/druga", "<i>Jedna</i>\n<i>druga</i>")]
    [DataRow("/Tylko pierwsza\nzwykła", "<i>Tylko pierwsza</i>\nzwykła")]
    [DataRow("- Kto to, Rob?\n/- Houston.", "- Kto to, Rob?\n<i>- Houston.</i>")]
    [DataRow("- /Brak autoryzacji.", "- <i>Brak autoryzacji.</i>")]
    [DataRow("/Otoczone./", "<i>Otoczone.</i>")]
    [DataRow("{\\an8}/U góry", "{\\an8}<i>U góry</i>")]
    [DataRow("{\\an8}/U góry/", "{\\an8}<i>U góry</i>")]
    [DataRow("/{\\an8}U góry", "<i>{\\an8}U góry</i>")]
    [DataRow("<font color=\"red\">/Kolor</font>", "<font color=\"red\"><i>Kolor</i></font>")]
    [DataRow("/Zwykły <b>gruby</b>", "<i>Zwykły <b>gruby</b></i>")]
    [DataRow("/24/7 i 100 km/h", "<i>24/7 i 100 km/h</i>")]
    public void Apply_TurnsMarkedLinesIntoItalics(string line, string expected)
    {
        Assert.AreEqual(OtherItalic + expected + "\n", SlashItalics.Apply(Other + line + "\n"));
        Assert.AreEqual(
            (OtherItalic + expected + "\n").ReplaceLineEndings("\r\n"),
            SlashItalics.Apply((Other + line + "\n").ReplaceLineEndings("\r\n")),
            "CRLF");
    }

    [TestMethod]
    [DataRow("24/7")]
    [DataRow("100 km/h")]
    [DataRow("aktorka/\nmatematyczka")]
    [DataRow("</i>tekst")]
    [DataRow("<i>tekst</i>")]
    [DataRow("//komentarz")]
    [DataRow("/")]
    [DataRow("http://example.com/")]
    public void Apply_LeavesOtherSlashesAlone(string line)
    {
        Assert.AreEqual(OtherItalic + line + "\n", SlashItalics.Apply(Other + line + "\n"));
    }

    [TestMethod]
    public void Apply_IgnoresTracksWithASingleMarkedLine()
    {
        const string srt = "1\n" + Time + "/SubEdit b.4040 (http://subedit.prv.pl)/\n\n2\n" + Time + "Tekst.\n";
        Assert.IsFalse(SlashItalics.IsUsedIn(srt));
        Assert.AreEqual(srt, SlashItalics.Apply(srt));
    }

    [TestMethod]
    public void Apply_IsIdempotentAndKeepsCues()
    {
        string once = SlashItalics.Apply(Other + "{\\an8}/U góry\n");
        Assert.AreEqual(once, SlashItalics.Apply(once));
        Assert.AreEqual(3, AssBuilder.CountSrtCues(once));
    }

    [TestMethod]
    public void Apply_HandlesMarkedFirstLineAfterBom()
    {
        Assert.IsTrue(SlashItalics.IsUsedIn("﻿/a\n/b\n"));
    }

    [TestMethod]
    public void Ffmpeg_RendersSlashItalics()
    {
        string? ffmpeg = Environment.GetEnvironmentVariable("POSUBS_FFMPEG");
        if (string.IsNullOrEmpty(ffmpeg))
        {
            Assert.Inconclusive("POSUBS_FFMPEG not set");
        }

        string ass = AssBuilder.ConvertTextAsync(ffmpeg, SlashItalics.Apply(Other + "{\\an8}/Góra/\nzwykła\n"), CancellationToken.None).GetAwaiter().GetResult();
        StringAssert.Contains(ass, "{\\i1}a{\\i0}");
        StringAssert.Contains(ass, "{\\an8}{\\i1}Góra{\\i0}\\Nzwykła");
    }

    [TestMethod]
    [DataRow("{\\an8}/Góra")]
    [DataRow("/{\\an8}Góra")]
    [DataRow("{\\an8}<i>Góra</i>")]
    public void Ffmpeg_KeepsBothPositionAndItalics(string line)
    {
        string? ffmpeg = Environment.GetEnvironmentVariable("POSUBS_FFMPEG");
        if (string.IsNullOrEmpty(ffmpeg))
        {
            Assert.Inconclusive("POSUBS_FFMPEG not set");
        }

        string ass = AssBuilder.ConvertTextAsync(ffmpeg, SlashItalics.Apply(Other + line + "\n"), CancellationToken.None).GetAwaiter().GetResult();
        string dialogue = ass.Split('\n').Single(l => l.Contains("Góra", StringComparison.Ordinal));
        StringAssert.Contains(dialogue, "{\\an8}");
        StringAssert.Contains(dialogue, "{\\i1}");
        Assert.DoesNotContain("/", dialogue);
    }
}
