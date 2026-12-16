using System.IO.Compression;
using System.Text;
using Jellyfin.Plugin.HdrLabels.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.HdrLabels.Tests;

[TestClass]
public class DisplayTitleMiddlewareTests
{
    private const string ItemId = "f42826a1efb91d7ae0220d4d51194cfc";
    private const string UserId = "3f2d8a4b-1c2e-4f5a-9b8c-7d6e5f4a3b2c";

    private const string ItemJson = """
        {"Name":"Diuna","MediaStreams":[{"VideoRangeType":"DOVIWithHDR10Plus","DvProfile":8,"DvBlSignalCompatibilityId":1,"DisplayTitle":"4K HEVC Dolby Vision Profile 8.1 (HDR10)","Type":"Video"}]}
        """;

    private const string ExpectedTitle = "4K HEVC · Dolby Vision 8.1 · HDR10+ · HDR10";

    [TestMethod]
    [DataRow("GET", "/Items/" + ItemId)]
    [DataRow("GET", "/Users/" + UserId + "/Items/" + ItemId)]
    [DataRow("GET", "/Items")]
    [DataRow("GET", "/Users/" + UserId + "/Items")]
    [DataRow("GET", "/Items/Latest")]
    [DataRow("GET", "/Users/" + UserId + "/Items/Resume")]
    [DataRow("GET", "/UserItems/Resume")]
    [DataRow("GET", "/Shows/" + ItemId + "/Episodes")]
    [DataRow("GET", "/Shows/NextUp")]
    [DataRow("POST", "/Items/" + ItemId + "/PlaybackInfo")]
    [DataRow("GET", "/Items/" + ItemId + "/PlaybackInfo")]
    [DataRow("GET", "/jellyfin/Items/" + ItemId)] // under a BaseUrl
    [DataRow("GET", "/items/" + ItemId + "/")]
    public void IsItemRequest_ItemEndpoints_ReturnsTrue(string method, string path)
    {
        Assert.IsTrue(DisplayTitleMiddleware.IsItemRequest(method, path), path);
    }

    [TestMethod]
    [DataRow("GET", "/Items/" + ItemId + "/Images/Primary")]
    [DataRow("GET", "/Items/" + ItemId + "/Download")]
    [DataRow("GET", "/Videos/" + ItemId + "/stream.mkv")]
    [DataRow("GET", "/Items/Filters")]
    [DataRow("GET", "/web/index.html")]
    [DataRow("POST", "/Items/" + ItemId)] // metadata edit
    [DataRow("DELETE", "/Items/" + ItemId)]
    [DataRow("GET", "")]
    public void IsItemRequest_OtherEndpoints_ReturnsFalse(string method, string path)
    {
        Assert.IsFalse(DisplayTitleMiddleware.IsItemRequest(method, path), path);
    }

    [TestMethod]
    [DataRow("gzip, deflate, br", "br")]
    [DataRow("gzip, deflate", "gzip")]
    [DataRow("br;q=0, gzip;q=0.5", "gzip")]
    [DataRow("deflate", null)]
    [DataRow("identity", null)]
    [DataRow("", null)]
    [DataRow(null, null)]
    public void ChooseEncoding_PrefersBrotliThenGzip(string? acceptEncoding, string? expected)
    {
        Assert.AreEqual(expected, DisplayTitleMiddleware.ChooseEncoding(acceptEncoding));
    }

    [TestMethod]
    public async Task InvokeAsync_ItemResponse_IsRewritten()
    {
        var context = CreateContext("/Items/" + ItemId);

        await RunAsync(context, ItemJson, "application/json; charset=utf-8");

        var body = ReadBody(context);
        StringAssert.Contains(body, ExpectedTitle);
        Assert.AreEqual(Encoding.UTF8.GetByteCount(body), context.Response.ContentLength);
    }

    [TestMethod]
    public async Task InvokeAsync_ClientAcceptsGzip_RemovesHeaderForJellyfinAndCompressesItself()
    {
        var context = CreateContext("/Items/" + ItemId);
        context.Request.Headers.AcceptEncoding = "gzip";
        string? acceptEncodingSeenByJellyfin = "not called";

        await RunAsync(context, ItemJson, "application/json", ctx => acceptEncodingSeenByJellyfin = ctx.Request.Headers.AcceptEncoding.ToString());

        Assert.AreEqual(string.Empty, acceptEncodingSeenByJellyfin);
        Assert.AreEqual("gzip", context.Response.Headers.ContentEncoding.ToString());
        StringAssert.Contains(context.Response.Headers.Vary.ToString(), "Accept-Encoding");

        var compressed = ((MemoryStream)context.Response.Body).ToArray();
        Assert.AreEqual(compressed.Length, context.Response.ContentLength);
        using var gzip = new GZipStream(new MemoryStream(compressed), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        StringAssert.Contains(await reader.ReadToEndAsync(), ExpectedTitle);
    }

    [TestMethod]
    public async Task InvokeAsync_Https_IsNotCompressed()
    {
        var context = CreateContext("/Items/" + ItemId);
        context.Request.IsHttps = true;
        context.Request.Headers.AcceptEncoding = "br, gzip";

        await RunAsync(context, ItemJson, "application/json");

        Assert.AreEqual(string.Empty, context.Response.Headers.ContentEncoding.ToString());
        StringAssert.Contains(ReadBody(context), ExpectedTitle);
    }

    [TestMethod]
    public async Task InvokeAsync_OtherEndpoint_IsPassedThroughUntouched()
    {
        var context = CreateContext("/Items/" + ItemId + "/Images/Primary");
        context.Request.Headers.AcceptEncoding = "gzip";
        string? acceptEncodingSeenByJellyfin = null;

        await RunAsync(context, ItemJson, "application/json", ctx => acceptEncodingSeenByJellyfin = ctx.Request.Headers.AcceptEncoding.ToString());

        Assert.AreEqual("gzip", acceptEncodingSeenByJellyfin);
        Assert.AreEqual(ItemJson, ReadBody(context));
        Assert.IsNull(context.Response.ContentLength);
    }

    [TestMethod]
    [DataRow(404, "application/json")]
    [DataRow(200, "text/html")]
    public async Task InvokeAsync_NotSuccessfulJson_BodyIsUnchanged(int statusCode, string contentType)
    {
        var context = CreateContext("/Items/" + ItemId);

        await RunAsync(context, ItemJson, contentType, ctx => ctx.Response.StatusCode = statusCode);

        Assert.AreEqual(ItemJson, ReadBody(context));
    }

    [TestMethod]
    public async Task InvokeAsync_DownstreamThrows_RestoresBodyAndRethrows()
    {
        var context = CreateContext("/Items/" + ItemId);
        var originalBody = context.Response.Body;
        var middleware = new DisplayTitleMiddleware(_ => throw new InvalidOperationException("boom"), NullLogger<DisplayTitleMiddleware>.Instance);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => middleware.InvokeAsync(context));

        Assert.AreSame(originalBody, context.Response.Body);
    }

    private static DefaultHttpContext CreateContext(string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static Task RunAsync(DefaultHttpContext context, string body, string contentType, Action<HttpContext>? onRequest = null)
    {
        var middleware = new DisplayTitleMiddleware(
            async ctx =>
            {
                onRequest?.Invoke(ctx);
                ctx.Response.ContentType = contentType;
                await ctx.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(body));
            },
            NullLogger<DisplayTitleMiddleware>.Instance);
        return middleware.InvokeAsync(context);
    }

    private static string ReadBody(HttpContext context) => Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
}
