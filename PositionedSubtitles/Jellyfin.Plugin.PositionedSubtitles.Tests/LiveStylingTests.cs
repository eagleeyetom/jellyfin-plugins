using System.Reflection;
using System.Text.Json.Nodes;
using System.Xml.Serialization;
using Jellyfin.Plugin.PositionedSubtitles.Api;
using Jellyfin.Plugin.PositionedSubtitles.Configuration;
using MediaBrowser.Model.Globalization;

namespace Jellyfin.Plugin.PositionedSubtitles.Tests;

[TestClass]
public sealed class LiveStylingTests
{
    private static readonly Guid User = Guid.Parse("11111111222233334444555555555555");

    private const string PlaybackInfo = """
        {"MediaSources":[{"Id":"1fc41f59fbbda350aa4176acd828bfef","MediaStreams":[
         {"Type":"Video","Codec":"hevc","Index":0},
         {"Type":"Subtitle","Codec":"subrip","Language":"pol","Index":24,"IsExternal":false,"DeliveryMethod":"External","DeliveryUrl":"/Videos/a/b/Subtitles/24/0/Stream.js?ApiKey=x"},
         {"Type":"Subtitle","Codec":"subrip","Language":"eng","Index":2,"IsExternal":false,"DeliveryMethod":"External","DeliveryUrl":"/Videos/a/b/Subtitles/2/0/Stream.js"},
         {"Type":"Subtitle","Codec":"subrip","Language":"pol","Index":25,"IsExternal":false,"DeliveryMethod":"Encode"},
         {"Type":"Subtitle","Codec":"ass","Language":"pol","Index":26,"IsExternal":false,"DeliveryMethod":"External","DeliveryUrl":"/Videos/a/b/Subtitles/26/0/Stream.ass"}
        ]}],"PlaySessionId":"z"}
        """;

    private static (int Changed, JsonArray Streams) RunRewrite(PluginConfiguration config, string? srtPath = null, bool external = false, int width = 0, int height = 0, bool tv = false)
    {
        var root = JsonNode.Parse(PlaybackInfo);
        root!["MediaSources"]![0]!["MediaStreams"]![1]!["IsExternal"] = external;
        if (width > 0)
        {
            root["MediaSources"]![0]!["MediaStreams"]![0]!["Width"] = width;
            root["MediaSources"]![0]!["MediaStreams"]![0]!["Height"] = height;
        }

        var localization = DispatchProxy.Create<ILocalizationManager, NullProxy>();
        int changed = SubtitleStyleMiddleware.Rewrite(root, config, User, (_, _, _) => srtPath, localization, tv);
        return (changed, root!["MediaSources"]![0]!["MediaStreams"]!.AsArray());
    }

    [TestMethod]
    public void Rewrite_AnnouncesSrtAsAssAndTagsUser()
    {
        var (changed, streams) = RunRewrite(new PluginConfiguration { OnlyPositioned = false });

        Assert.AreEqual(2, changed);
        Assert.AreEqual("ass", (string?)streams[1]!["Codec"]);
        Assert.AreEqual("/Videos/a/b/Subtitles/24/0/Stream.ass?ApiKey=x&PsUser=11111111222233334444555555555555", (string?)streams[1]!["DeliveryUrl"]);
        Assert.AreEqual("subrip", (string?)streams[2]!["Codec"], "other languages stay untouched");
        Assert.AreEqual("subrip", (string?)streams[3]!["Codec"], "burned-in tracks stay untouched");
        Assert.AreEqual("/Videos/a/b/Subtitles/26/0/Stream.ass?PsUser=11111111222233334444555555555555", (string?)streams[4]!["DeliveryUrl"]);
    }

    [TestMethod]
    public void Rewrite_OnlyPositioned_WithoutCache_OnlyTagsAss()
    {
        var (changed, streams) = RunRewrite(new PluginConfiguration { OnlyPositioned = true });
        Assert.AreEqual(1, changed);
        Assert.AreEqual("subrip", (string?)streams[1]!["Codec"]);
    }

    private const string Slashes = "1\n00:00:01,000 --> 00:00:02,000\n/Poprzednio w Jericho:\n\n2\n00:00:03,000 --> 00:00:04,000\n/Za\u017c\u00f3\u0142\u0107.\n";
    private const string Positioned = "1\n00:00:01,000 --> 00:00:02,000\n{\\an8}Napis.\n";
    private const string Plain = "1\n00:00:01,000 --> 00:00:02,000\nJazda 24/7, 100 km/h.\n";

    [TestMethod]
    [DataRow(Slashes, "subrip")]
    [DataRow(Plain, "subrip")]
    [DataRow(Positioned, "ass")]
    [DataRow(Positioned + Slashes, "ass")]
    public void Rewrite_OnlyPositioned_ConvertsPositionedTracksOnly(string srt, string codec)
    {
        foreach (bool external in new[] { true, false })
        {
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, srt);
                var (_, streams) = RunRewrite(new PluginConfiguration(), path, external);
                Assert.AreEqual(codec, (string?)streams[1]!["Codec"], $"external: {external}");
            }
            finally
            {
                File.Delete(path);
            }
        }
    }

    [TestMethod]
    public void Rewrite_MissingExternalFile_IsLeftAlone()
    {
        var (_, streams) = RunRewrite(new PluginConfiguration(), "/nonexistent/x.srt", external: true);
        Assert.AreEqual("subrip", (string?)streams[1]!["Codec"]);
    }

    [TestMethod]
    [DataRow(3840, 1606, true, true, DisplayName = "2.39:1 on a TV stays text for the bars")]
    [DataRow(3840, 1606, false, false, DisplayName = "2.39:1 in a browser becomes ASS")]
    [DataRow(3840, 2160, true, false, DisplayName = "16:9 on a TV becomes ASS")]
    [DataRow(1998, 1080, true, false, DisplayName = "1.85:1 on a TV becomes ASS")]
    public void Rewrite_WideFilmsOnTvsKeepTheTextTrack(int width, int height, bool tv, bool onBars)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, Positioned);
            var (changed, streams) = RunRewrite(new PluginConfiguration(), path, width: width, height: height, tv: tv);
            Assert.AreEqual(2, changed);
            Assert.AreEqual(onBars ? "subrip" : "ass", (string?)streams[1]!["Codec"]);
            Assert.AreEqual(
                onBars ? "/Videos/a/b/Subtitles/24/0/Stream.js?ApiKey=x&PsUser=11111111222233334444555555555555&PsBars=1"
                       : "/Videos/a/b/Subtitles/24/0/Stream.ass?ApiKey=x&PsUser=11111111222233334444555555555555",
                (string?)streams[1]!["DeliveryUrl"]);

            var (_, off) = RunRewrite(new PluginConfiguration { WideFilmsOnBars = false }, path, width: width, height: height, tv: tv);
            Assert.AreEqual("ass", (string?)off[1]!["Codec"], "the option switches it off");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void DrawsTextOverWholeScreen_OnlyTizenAndWebOs()
    {
        Assert.IsTrue(SubtitleStyleMiddleware.DrawsTextOverWholeScreen("Jellyfin for Tizen"));
        Assert.IsTrue(SubtitleStyleMiddleware.DrawsTextOverWholeScreen("Jellyfin for webOS"));
        Assert.IsFalse(SubtitleStyleMiddleware.DrawsTextOverWholeScreen("Jellyfin Web"));
        Assert.IsFalse(SubtitleStyleMiddleware.DrawsTextOverWholeScreen(null));
    }

    [TestMethod]
    public void UserStyleStore_FindsEnabledUsersOnly_AndKeepsThemInItsOwnFile()
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory().FullName, UserStyleStore.FileName);
        var store = new UserStyleStore(path);
        Assert.AreEqual(0, store.GetAll().Count);

        store.Save(new[]
        {
            new UserStyle { UserId = "11111111-2222-3333-4444-555555555555", UserName = "A", PrimaryColor = "#00FF00" },
            new UserStyle { UserId = "aaaaaaaa222233334444555555555555", UserName = "B", Enabled = false },
            new UserStyle { UserId = "not a guid", UserName = "C" },
        });

        Assert.AreEqual("A", store.Find(Guid.Parse("11111111-2222-3333-4444-555555555555"))?.UserName);
        Assert.IsNull(store.Find(Guid.Parse("aaaaaaaa222233334444555555555555")));
        Assert.IsNull(store.Find(Guid.NewGuid()));
        Assert.IsNull(store.Find(Guid.Empty));

        var reloaded = new UserStyleStore(path).GetAll();
        Assert.AreEqual(2, reloaded.Count);
        Assert.AreEqual("11111111222233334444555555555555", reloaded[0].UserId, "ids are stored without dashes");
        Assert.AreEqual("#00FF00", reloaded[0].PrimaryColor);
        Assert.IsFalse(reloaded[1].Enabled);
    }

    [TestMethod]
    public void UserStyleStore_KeepsACopyOfABrokenFile()
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory().FullName, UserStyleStore.FileName);
        File.WriteAllText(path, "{ not json");

        Assert.AreEqual(0, new UserStyleStore(path).GetAll().Count);
        Assert.AreEqual("{ not json", File.ReadAllText(path + ".broken"));
    }

    [TestMethod]
    public void Plugin_MovesV21StylesOutOfTheXmlConfiguration()
    {
        string root = Directory.CreateTempSubdirectory().FullName;
        var config = new PluginConfiguration();
        config.UserStyles.Add(new UserStyle { UserId = "11111111222233334444555555555555", UserName = "A" });
        var instance = typeof(Plugin).GetProperty(nameof(Plugin.Instance))!;
        object? previous = instance.GetValue(null);
        try
        {
            var plugin = new Plugin(PathsProxy.Create(root), XmlProxy.Create(config));
            Assert.AreEqual(0, plugin.Configuration.UserStyles.Count);
            Assert.AreEqual("A", new UserStyleStore(Path.Combine(root, UserStyleStore.FileName)).Find(User)?.UserName);

            var posted = new PluginConfiguration();
            posted.UserStyles.Add(new UserStyle { UserId = "11111111222233334444555555555555", UserName = "A2" });
            plugin.UpdateConfiguration(posted);
            Assert.AreEqual(0, plugin.Configuration.UserStyles.Count);
            Assert.AreEqual("A2", plugin.UserStyles.Find(User)?.UserName);
        }
        finally
        {
            instance.SetValue(null, previous);
        }
    }

    [TestMethod]
    public void Configuration_RoundTripsThroughXml_AndLoadsV1Files()
    {
        var serializer = new XmlSerializer(typeof(PluginConfiguration));
        var config = new PluginConfiguration();
        config.UserStyles.Add(new UserStyle { UserId = "11111111222233334444555555555555", UserName = "A", PrimaryColor = "#00FF00" });
        config.UserStyles.Add(new UserStyle { UserId = "aaaaaaaa222233334444555555555555", UserName = "B", Enabled = false });

        var writer = new StringWriter();
        serializer.Serialize(writer, config);
        var back = (PluginConfiguration)serializer.Deserialize(new StringReader(writer.ToString()))!;
        Assert.AreEqual(2, back.UserStyles.Count, "v2.1 files still load, so the styles can be moved out");
        Assert.AreEqual("#00FF00", back.UserStyles[0].PrimaryColor);
        Assert.IsFalse(back.UserStyles[1].Enabled);

        const string v1 = "<?xml version=\"1.0\"?><PluginConfiguration xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\"><Languages>pol</Languages><FontName>Arial</FontName><PrimaryColor>#FFFF00</PrimaryColor><DryRun>false</DryRun></PluginConfiguration>";
        var legacy = (PluginConfiguration)serializer.Deserialize(new StringReader(v1))!;
        Assert.AreEqual("pol", legacy.Languages);
        Assert.IsTrue(legacy.SlashItalics, "existing installs get slash italics");
        Assert.AreEqual(0, legacy.UserStyles.Count);
        Assert.AreEqual("#FFFFFF", legacy.Style.PrimaryColor, "v1 flat style fields are ignored");

        var empty = new StringWriter();
        serializer.Serialize(empty, new PluginConfiguration());
        Assert.DoesNotContain("UserStyles", empty.ToString(), "moved styles leave no empty element behind");
    }
}

/// <summary>Interface stub whose members all return null/default.</summary>
public class NullProxy : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => null;
}
