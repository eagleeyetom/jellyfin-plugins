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

    private static (int Changed, JsonArray Streams) RunRewrite(PluginConfiguration config, string? srtPath = null, bool external = false)
    {
        var root = JsonNode.Parse(PlaybackInfo);
        root!["MediaSources"]![0]!["MediaStreams"]![1]!["IsExternal"] = external;
        var localization = DispatchProxy.Create<ILocalizationManager, NullProxy>();
        int changed = SubtitleStyleMiddleware.Rewrite(root, config, User, (_, _, _) => srtPath, localization);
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
    public void FindUserStyle_MatchesEnabledUsersOnly()
    {
        var config = new PluginConfiguration();
        config.UserStyles.Add(new UserStyle { UserId = "11111111222233334444555555555555", UserName = "A" });
        config.UserStyles.Add(new UserStyle { UserId = "aaaaaaaa222233334444555555555555", UserName = "B", Enabled = false });

        Assert.AreEqual("A", config.FindUserStyle(Guid.Parse("11111111-2222-3333-4444-555555555555"))?.UserName);
        Assert.IsNull(config.FindUserStyle(Guid.Parse("aaaaaaaa222233334444555555555555")));
        Assert.IsNull(config.FindUserStyle(Guid.NewGuid()));
        Assert.IsNull(config.FindUserStyle(Guid.Empty));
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
        Assert.AreEqual(2, back.UserStyles.Count);
        Assert.AreEqual("#00FF00", back.UserStyles[0].PrimaryColor);
        Assert.IsFalse(back.UserStyles[1].Enabled);

        const string v1 = "<?xml version=\"1.0\"?><PluginConfiguration xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\"><Languages>pol</Languages><FontName>Arial</FontName><PrimaryColor>#FFFF00</PrimaryColor><DryRun>false</DryRun></PluginConfiguration>";
        var legacy = (PluginConfiguration)serializer.Deserialize(new StringReader(v1))!;
        Assert.AreEqual("pol", legacy.Languages);
        Assert.IsTrue(legacy.SlashItalics, "existing installs get slash italics");
        Assert.AreEqual(0, legacy.UserStyles.Count);
        Assert.AreEqual("#FFFFFF", legacy.Style.PrimaryColor, "v1 flat style fields are ignored");
    }
}

/// <summary>Interface stub whose members all return null/default.</summary>
public class NullProxy : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => null;
}
