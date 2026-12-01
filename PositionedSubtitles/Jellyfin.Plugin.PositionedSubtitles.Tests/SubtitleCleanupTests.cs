using System.Text.Json.Nodes;
using Jellyfin.Plugin.PositionedSubtitles.Configuration;
using Jellyfin.Plugin.PositionedSubtitles.Services;

namespace Jellyfin.Plugin.PositionedSubtitles.Tests;

[TestClass]
public sealed class SubtitleCleanupTests
{
    private const SubtitleFixes All = SubtitleFixes.SlashItalics | SubtitleFixes.MicroDvdCodes | SubtitleFixes.Ads;

    private static string Cue(int n, string text) => $"{n}\n00:00:0{n},000 --> 00:00:0{n},900\n{text}\n\n";

    [TestMethod]
    [DataRow("{y:i}Wszystko sam...", "<i>Wszystko sam...</i>")]
    [DataRow("{y:i}Jedna\ndruga", "<i>Jedna</i>\ndruga")]
    [DataRow("Jedna\n{y:i}druga", "Jedna\n<i>druga</i>")]
    [DataRow("{Y:i}Dziś wieczorem,\nJames rysuje", "<i>Dziś wieczorem,</i>\n<i>James rysuje</i>")]
    [DataRow("Jedna\n{Y:i}druga\ntrzecia", "Jedna\n<i>druga</i>\n<i>trzecia</i>")]
    [DataRow("{C: $aaccff}Jericho [1x05]", "Jericho [1x05]")]
    [DataRow("{C:$aaccff}{y:b}Wersja:\n1.0P", "<b>Wersja:</b>\n1.0P")]
    [DataRow("{y:b,i}Razem", "<i><b>Razem</b></i>")]
    [DataRow("{y:u}<font color=\"#fefae\">Tekst:</font>\nIgloo666", "<u><font color=\"#fefae\">Tekst:</font></u>\nIgloo666")]
    [DataRow("<font color=\"red\">{y:i}Tekst</font>", "<font color=\"red\"><i>Tekst</i></font>")]
    [DataRow("{\\an8}{y:i}Góra", "{\\an8}<i>Góra</i>")]
    [DataRow("- {y:i}Dialog", "- <i>Dialog</i>")]
    [DataRow("{f:Arial}{s:24}{P:1}{o:10,20}{H:ISO8859}Tekst", "Tekst")]
    public void Codes_AreConvertedOrRemoved(string cue, string expected)
    {
        Assert.AreEqual(Cue(1, expected), SubtitleCleanup.ApplyToSrt(Cue(1, cue), All));
    }

    [TestMethod]
    [DataRow("{EPISODE 1}")]
    [DataRow("{gasps}")]
    [DataRow("{\\an8}Góra")]
    [DataRow("{c: tekst w nawiasie}")]
    [DataRow("{y: tak}")]
    [DataRow("::cue(.a) { text-combine-upright:all }")]
    public void Codes_OtherBracesAreKept(string cue)
    {
        string srt = Cue(1, cue);
        Assert.AreSame(srt, SubtitleCleanup.ApplyToSrt(srt, All));
    }

    [TestMethod]
    [DataRow("www.NapiProjekt.pl - nowa jakość napisów.\nNapisy zostały specjalnie dopasowane do Twojej wersji filmu.")]
    [DataRow("Napisy zostały specjalnie dopasowane do Twojej wersji filmu.")]
    [DataRow(".:: Napisy24 - Nowy Wymiar Napisów ::.\nwwww.Napisy24.pl")]
    [DataRow(".:: GrupaHatak.pl ::.\n>> Release24.pl <<")]
    [DataRow("{C: $aaccff}.:: Grupa Hatak - Hatak. pl::.")]
    [DataRow(":::::: www.hiqve.com ::::::")]
    [DataRow("pobrano\nz\ntorrentleech.pl")]
    [DataRow("Downloaded from\nYTS.MX")]
    [DataRow("Official YIFY movies site:\nYTS.MX")]
    [DataRow("Proszę, oceń te napisy na www.osdb.link/6hzq2\nPomóż innym wybrać najlepsze napisy!")]
    [DataRow("movie info: XVID  592x336 23.976fps 698.6 MB\n/SubEdit b.4040 (http://subedit.prv.pl)/")]
    [DataRow("Wspomóż nas i zostań członkiem VIP,\nby pozbyć się reklam z www.OpenSubtitles.org")]
    [DataRow("<font color=\"#ffff00\">Napisy pobrane i przetworzone programem QNapi\nhttp://qnapi.github.io</font>")]
    public void Ads_AreRemovedWithTheirCue(string cue)
    {
        Assert.AreEqual(Cue(1, "Pierwsza.") + Cue(3, "Ostatnia."), SubtitleCleanup.ApplyToSrt(Cue(1, "Pierwsza.") + Cue(2, cue) + Cue(3, "Ostatnia."), All));
    }

    [TestMethod]
    [DataRow("Redhot.com.pl.")]
    [DataRow("SaveWalterWhite.com.")]
    [DataRow("To zamówcie coina\nna SouthParkSięStoczył.com!")]
    [DataRow("/która jest dostępna w internecie pod adresem\n/www.wolnonatolać.com")]
    [DataRow("Więcej informacji na www.tourette.org.")]
    [DataRow("Zajmuję się sprzedażą reklam cyfrowych.")]
    [DataRow("Pobrano z")]
    [DataRow("Tłumaczenie: Igloo666\nKorekta: oster")]
    [DataRow("Tekster: Neel Rocco www.sdimedia.com")]
    [DataRow("C++: std::string ::")]
    [DataRow("Wejdź na moja.strona.pl ::")]
    [DataRow(":: Rozdział pierwszy ::")]
    public void Ads_DialogueAndTranslatorsAreKept(string cue)
    {
        string srt = Cue(1, cue);
        Assert.AreSame(srt, SubtitleCleanup.ApplyToSrt(srt, SubtitleFixes.Ads));
    }

    [TestMethod]
    public void Ads_KeepTheRestOfTheCue()
    {
        Assert.AreEqual(Cue(1, "Tłumaczenie: radical"), SubtitleCleanup.ApplyToSrt(Cue(1, "Tłumaczenie: radical\nwww.napisy24.pl"), All));
    }

    [TestMethod]
    public void Fixes_CombineAndCanBeSwitchedOff()
    {
        string srt = Cue(1, "/Raz\n/dwa") + Cue(2, "{y:i}Trzy") + Cue(3, "www.napiprojekt.pl");
        Assert.AreEqual(All, SubtitleCleanup.Detect(srt));
        Assert.AreEqual((Cue(1, "<i>Raz</i>\n<i>dwa</i>") + Cue(2, "<i>Trzy</i>")).TrimEnd(), SubtitleCleanup.ApplyToSrt(srt, All).TrimEnd());
        Assert.AreEqual(Cue(1, "/Raz\n/dwa") + Cue(2, "<i>Trzy</i>") + Cue(3, "www.napiprojekt.pl"), SubtitleCleanup.ApplyToSrt(srt, SubtitleFixes.MicroDvdCodes));
        Assert.AreSame(srt, SubtitleCleanup.ApplyToSrt(srt, SubtitleFixes.None));

        Assert.AreEqual(All, SubtitleCleanup.Enabled(new PluginConfiguration()));
        Assert.AreEqual(SubtitleFixes.Ads, SubtitleCleanup.Enabled(new PluginConfiguration { SlashItalics = false, MicroDvdCodes = false }));
    }

    [TestMethod]
    public void Srt_KeepsLineEndingsBlankLinesAndNumbersInText()
    {
        string srt = ("﻿" + Cue(1, "www.napiprojekt.pl") + Cue(2, "1984") + "3\n00:00:03,000 --> 00:00:03,900\n{y:i}Przed\n\nPo przerwie\n\n4\n00:00:04,000 --> 00:00:05,000\n\n5\n00:00:05,000 --> 00:00:06,000\nKoniec").ReplaceLineEndings("\r\n");
        string expected = (Cue(2, "1984") + "3\n00:00:03,000 --> 00:00:03,900\n<i>Przed</i>\n\nPo przerwie\n\n4\n00:00:04,000 --> 00:00:05,000\n\n5\n00:00:05,000 --> 00:00:06,000\nKoniec").ReplaceLineEndings("\r\n");
        Assert.AreEqual(expected, SubtitleCleanup.ApplyToSrt(srt, All));
    }

    [TestMethod]
    public void Srt_RemovesTheLastCue()
    {
        Assert.AreEqual(Cue(1, "a").TrimEnd(), SubtitleCleanup.ApplyToSrt(Cue(1, "a") + "2\n00:00:02,000 --> 00:00:03,000\n.:: GrupaHatak.pl ::.", All).TrimEnd());
    }

    [TestMethod]
    public void Vtt_KeepsHeaderNotesAndCueIds()
    {
        const string vtt = "WEBVTT\nX-TIMESTAMP-MAP=MPEGTS:900000,LOCAL:00:00:00.000\n\nSTYLE\n::cue(.a) { color:red }\n\nid 1\n00:01.000 --> 00:02.000\nwww.napisy24.pl\n\nNOTE www.napisy24.pl\n\n00:03.000 --> 00:04.000 line:0\n{Y:i}a\nb\n";
        const string expected = "WEBVTT\nX-TIMESTAMP-MAP=MPEGTS:900000,LOCAL:00:00:00.000\n\nSTYLE\n::cue(.a) { color:red }\n\nNOTE www.napisy24.pl\n\n00:03.000 --> 00:04.000 line:0\n<i>a</i>\n<i>b</i>\n";
        Assert.AreEqual(expected, SubtitleCleanup.Apply(vtt, "vtt", All));
    }

    [TestMethod]
    public void Json_RemovesAdEvents()
    {
        const string json = """{"TrackEvents":[{"Id":"1","Text":"www.NapiProjekt.pl"},{"Id":"2","Text":"{y:i}a\r\nb"},{"Id":"3","Text":"c"}]}""";
        var events = JsonNode.Parse(SubtitleCleanup.Apply(json, "js", All))!["TrackEvents"]!.AsArray();
        CollectionAssert.AreEqual(new[] { "2", "3" }, events.Select(e => (string?)e!["Id"]).ToArray());
        Assert.AreEqual("<i>a</i>\nb", (string?)events[0]!["Text"]);
    }

    [TestMethod]
    public void Ass_RemovesAdDialogueAndUsesOverrideTags()
    {
        const string head = "[Events]\r\nFormat: Layer, Start\r\n";
        const string line = "Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,";
        Assert.AreEqual(
            head + line + "{\\b1}a, b{\\b0}\\Nc\r\n",
            SubtitleCleanup.Apply(head + line + "www.napisy24.pl\r\n" + line + "{y:b}a, b\\Nc\r\n", "ass", All));
    }

    [TestMethod]
    [DataRow("js", """{"TrackEvents":[{"Text":"Jazda 24/7"}]}""")]
    [DataRow("vtt", "WEBVTT\n\n00:01.000 --> 00:02.000\nJazda 24/7\n")]
    [DataRow("srt", "1\n00:00:01,000 --> 00:00:02,000\nJazda 24/7\n")]
    [DataRow("ass", "[Events]\nDialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,Jazda 24/7")]
    public void NothingToFix_ReturnsTheSameInstance(string format, string body)
    {
        Assert.AreEqual(SubtitleFixes.None, SubtitleCleanup.Detect(body, format));
        Assert.AreSame(body, SubtitleCleanup.Apply(body, format, All));
    }
}
