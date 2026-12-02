using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.PositionedSubtitles.Api;
using Jellyfin.Plugin.PositionedSubtitles.Configuration;
using Jellyfin.Plugin.PositionedSubtitles.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.IO;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.PositionedSubtitles.Tests;

[TestClass]
[DoNotParallelize]
public sealed class TextItalicsTests
{
    private const string Json = """{"TrackEvents":[{"Id":"1","Text":"/Na wysokości\n/między","StartPositionTicks":41710000,"EndPositionTicks":83420000},{"Id":"2","Text":"24/7","StartPositionTicks":1,"EndPositionTicks":2}]}""";
    private const string Vtt = "WEBVTT\n\n00:00:01.000 --> 00:00:02.000\n- Tak?\n/- Nie.\n";

    private const string Ass = "[Events]\r\nDialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,/Raz, dwa\\N/trzy\r\nDialogue: 0,0:00:02.00,0:00:03.00,Default,,0,0,0,,24/7\r\n";
    private const string Slashes = "1\n00:00:01,000 --> 00:00:02,000\n/Zażółć\n/dwa\n";
    private const string Plain = "1\n00:00:01,000 --> 00:00:02,000\nJazda 24/7\n";
    private static readonly Guid Item = Guid.Parse("1fc41f59fbbda350aa4176acd828bfef");

    [TestMethod]
    public void Json_RewritesTextAndKeepsEverythingElse()
    {
        var events = JsonNode.Parse(SubtitleCleanup.Apply(Json, "js", SubtitleCleanup.Detect(Json, "js")))!["TrackEvents"]!.AsArray();
        Assert.HasCount(2, events);
        Assert.AreEqual("<i>Na wysokości</i>\n<i>między</i>", (string?)events[0]!["Text"]);
        Assert.AreEqual(41710000L, (long)events[0]!["StartPositionTicks"]!);
        Assert.AreEqual(83420000L, (long)events[0]!["EndPositionTicks"]!);
        Assert.AreEqual("1", (string?)events[0]!["Id"]);
        Assert.AreEqual("24/7", (string?)events[1]!["Text"]);
    }

    [TestMethod]
    public void Ass_RewritesDialogueOnly()
    {
        Assert.AreEqual(
            Ass.Replace(@"/Raz, dwa\N/trzy", @"{\i1}Raz, dwa{\i0}\N{\i1}trzy{\i0}", StringComparison.Ordinal),
            SubtitleCleanup.Apply(Ass, "ass", SubtitleCleanup.Detect(Ass, "ass")));
    }

    [TestMethod]
    [DataRow("js", """{"TrackEvents":[{"Text":"/Raz"},{"Text":"dwa"}]}""")]
    [DataRow("vtt", Vtt)]
    [DataRow("ass", "Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,/Raz")]
    public void SingleMarkedLine_IsRewrittenOnlyWhenTheTrackIsKnown(string format, string body)
    {
        Assert.AreSame(body, SubtitleCleanup.Apply(body, format, SubtitleCleanup.Detect(body, format)));
        string known = SubtitleCleanup.Apply(body, format, SubtitleFixes.SlashItalics);
        Assert.AreNotEqual(body, known);
        Assert.DoesNotContain("/Raz", known);
        Assert.DoesNotContain("/- Nie", known);
    }

    [TestMethod]
    [DataRow("js", Json)]
    [DataRow("vtt", Vtt)]
    [DataRow("srt", Slashes)]
    [DataRow("ass", Ass)]
    public async Task Middleware_RewritesEveryFormatForEveryone(string format, string body)
    {
        // No user style, no token, no language, with and without live styling.
        foreach (bool live in new[] { true, false })
        {
            foreach (bool external in new[] { true, false })
            {
                var r = await Request(format, body, new() { Live = live, External = external, Language = null });
                Assert.AreEqual(200, r.Status);
                Assert.AreEqual(SubtitleCleanup.Apply(body, format, SubtitleFixes.SlashItalics), r.Body);
                Assert.AreNotEqual(body, r.Body);
                Assert.AreEqual(Encoding.UTF8.GetByteCount(r.Body), r.Length);
            }
        }
    }

    [TestMethod]
    [DataRow("utf-8")]
    [DataRow("utf-16")]
    [DataRow("windows-1250")]
    public async Task Middleware_RecognisesFilesInAnyEncoding(string encoding)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var r = await Request("vtt", Vtt, new() { Encoding = Encoding.GetEncoding(encoding) });
        StringAssert.Contains(r.Body, "<i>- Nie.</i>");
    }

    [TestMethod]
    public async Task Middleware_LeavesOtherResponsesAlone()
    {
        foreach (var (why, format, options) in new[]
        {
            ("disabled", "vtt", new Options { Enabled = false }),
            ("disabled together with live styling", "vtt", new Options { Enabled = false, Live = false }),
            ("error status", "vtt", new Options { Status = 401 }),
            ("track without slashes", "vtt", new Options { File = Plain }),
            ("not SRT", "vtt", new Options { Codec = "ass" }),
            ("unknown track", "vtt", new Options { Index = 7 }),
            ("unknown item", "vtt", new Options { Known = false }),
            ("unknown format", "ttml", new Options()),
            ("not extracted, response has one marked line", "vtt", new Options { External = false, File = null }),
        })
        {
            var r = await Request(format, Vtt, options);
            Assert.AreEqual(Vtt, r.Body, why);
            Assert.AreEqual(options.Status, r.Status, why);
        }
    }

    [TestMethod]
    public async Task Middleware_JudgesUnextractedTracksByTheResponse()
    {
        var r = await Request("srt", Slashes, new() { External = false, File = null });
        Assert.AreEqual(SlashItalics.Apply(Slashes), r.Body);
    }

    [TestMethod]
    public async Task Middleware_RespectsEachSwitch()
    {
        const string body = "1\n00:00:01,000 --> 00:00:02,000\n/Raz\n/dwa\n\n2\n00:00:03,000 --> 00:00:04,000\n{y:i}Trzy\n\n3\n00:00:05,000 --> 00:00:06,000\nwww.napiprojekt.pl\n";
        foreach (var fixes in new[] { SubtitleFixes.SlashItalics, SubtitleFixes.MicroDvdCodes, SubtitleFixes.Ads, SubtitleFixes.MicroDvdCodes | SubtitleFixes.Ads })
        {
            // Judged by the file, and by the response when the track has not been extracted yet.
            foreach (string? file in new[] { body, null })
            {
                var r = await Request("srt", body, new() { File = file, External = file is not null, Only = fixes });
                Assert.AreEqual(SubtitleCleanup.Apply(body, "srt", fixes), r.Body, $"{fixes}, extracted: {file is not null}");
                Assert.AreNotEqual(body, r.Body);
            }
        }
    }

    [TestMethod]
    public async Task Middleware_PassesUnexpectedBodyThrough()
    {
        var r = await Request("js", "not json", new());
        Assert.AreEqual(200, r.Status);
        Assert.AreEqual("not json", r.Body);
    }

    private sealed record Options
    {
        public bool Enabled { get; init; } = true;
        public bool Live { get; init; } = true;
        public SubtitleFixes? Only { get; init; }
        public bool External { get; init; } = true;
        public bool Known { get; init; } = true;
        public string? Language { get; init; } = "pol";
        public string Codec { get; init; } = "subrip";
        public int Index { get; init; }
        public int Status { get; init; } = 200;
        public string? File { get; init; } = Slashes;
        public Encoding Encoding { get; init; } = new UTF8Encoding(false);
    }

    private static async Task<(int Status, string Body, long? Length)> Request(string format, string body, Options o)
    {
        string root = Directory.CreateTempSubdirectory().FullName;
        var instance = typeof(Plugin).GetProperty(nameof(Plugin.Instance))!;
        object? previous = instance.GetValue(null);
        var previousSources = BaseItem.MediaSourceManager;
        try
        {
            var plugin = new Plugin(PathsProxy.Create(root), XmlProxy.Create());
            plugin.Configuration.SlashItalics = o.Only?.HasFlag(SubtitleFixes.SlashItalics) ?? o.Enabled;
            plugin.Configuration.MicroDvdCodes = o.Only?.HasFlag(SubtitleFixes.MicroDvdCodes) ?? o.Enabled;
            plugin.Configuration.RemoveAds = o.Only?.HasFlag(SubtitleFixes.Ads) ?? o.Enabled;
            plugin.Configuration.LiveStyling = o.Live;

            string file = Path.Combine(root, "track.srt");
            if (o.File is not null)
            {
                File.WriteAllText(file, o.File, o.Encoding);
            }

            var stream = new MediaStream { Type = MediaStreamType.Subtitle, Index = 0, Codec = o.Codec, Language = o.Language, IsExternal = o.External, Path = o.External ? file : null };
            BaseItem.MediaSourceManager = StubProxy.Create<IMediaSourceManager>(nameof(IMediaSourceManager.GetMediaStreams), new List<MediaStream> { stream });

            var middleware = new SubtitleStyleMiddleware(async c =>
            {
                c.Response.StatusCode = o.Status;
                c.Response.ContentType = "text/plain";
                await c.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(body));
            });
            var context = new DefaultHttpContext();
            context.Request.Method = "GET";
            context.Request.Path = $"/Videos/{Item:N}/{Item:N}/Subtitles/{o.Index}/0/Stream.{format}";
            var output = new MemoryStream();
            context.Response.Body = output;
            await middleware.InvokeAsync(
                context,
                StubProxy.Create<ILibraryManager>(nameof(ILibraryManager.GetItemById), o.Known ? new Movie { Id = Item } : null),
                DispatchProxy.Create<IMediaEncoder, NullProxy>(),
                StubProxy.Create<IPathManager>(nameof(IPathManager.GetSubtitlePath), file),
                DispatchProxy.Create<ILocalizationManager, NullProxy>(),
                DispatchProxy.Create<IAuthorizationContext, NullProxy>(),
                NullLogger<SubtitleStyleMiddleware>.Instance);
            return (context.Response.StatusCode, Encoding.UTF8.GetString(output.ToArray()), context.Response.ContentLength);
        }
        finally
        {
            instance.SetValue(null, previous);
            BaseItem.MediaSourceManager = previousSources;
            Directory.Delete(root, true);
        }
    }
}

/// <summary>Interface stub that returns a fixed value from one method and null from the others.</summary>
public class StubProxy : DispatchProxy
{
    private string _method = string.Empty;
    private object? _value;

    public static T Create<T>(string method, object? value)
        where T : class
    {
        var proxy = Create<T, StubProxy>();
        ((StubProxy)(object)proxy)._method = method;
        ((StubProxy)(object)proxy)._value = value;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod!.Name == _method ? _value : null;
}

/// <summary>Application paths that all point into one folder.</summary>
public class PathsProxy : DispatchProxy
{
    private string _root = string.Empty;

    public static IApplicationPaths Create(string root)
    {
        var proxy = Create<IApplicationPaths, PathsProxy>();
        ((PathsProxy)(object)proxy)._root = root;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.ReturnType == typeof(string) ? _root : null;
}

/// <summary>Serializer that finds no saved configuration, so the plugin starts with defaults.</summary>
public class XmlProxy : DispatchProxy
{
    private object? _stored;

    /// <summary>Serializer that "loads" <paramref name="stored"/> (or finds no file) and ignores writes.</summary>
    public static IXmlSerializer Create(object? stored = null)
    {
        var proxy = Create<IXmlSerializer, XmlProxy>();
        ((XmlProxy)(object)proxy)._stored = stored;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        targetMethod!.Name.StartsWith("Deserialize", StringComparison.Ordinal) ? _stored ?? throw new FileNotFoundException() : null;
}
