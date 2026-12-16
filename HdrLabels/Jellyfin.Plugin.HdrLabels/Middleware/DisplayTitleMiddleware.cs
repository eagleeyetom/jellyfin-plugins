using System.IO.Compression;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.HdrLabels.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace Jellyfin.Plugin.HdrLabels.Middleware;

/// <summary>
/// Rewrites video stream titles in the JSON of the endpoints that return items with media
/// streams (item details, item lists, episodes, PlaybackInfo, ...), so every client shows the full
/// HDR label. Only <c>DisplayTitle</c> changes: <c>VideoRangeType</c> and the other fields that
/// clients and the server use for playback decisions are left as they are.
/// </summary>
public partial class DisplayTitleMiddleware
{
    // Larger responses are sent on without being parsed; item JSON is far smaller.
    private const int MaxRewrittenBytes = 32 * 1024 * 1024;

    private readonly RequestDelegate _next;
    private readonly ILogger<DisplayTitleMiddleware> _logger;

    // Not anchored at the start, so it also matches when Jellyfin runs under a BaseUrl (this
    // middleware runs before UsePathBase). Anchored at the end, so image, download and stream
    // endpoints below an item are never buffered.
    [GeneratedRegex(
        @"(?:/Items(?:/[0-9a-f-]{32,36}(?:/PlaybackInfo)?|/Latest|/Resume)?|/UserItems/Resume|/Shows/(?:[0-9a-f-]{32,36}/Episodes|NextUp))/?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ItemEndpointRegex();

    /// <summary>
    /// Initializes a new instance of the <see cref="DisplayTitleMiddleware"/> class.
    /// </summary>
    public DisplayTitleMiddleware(RequestDelegate next, ILogger<DisplayTitleMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    /// <summary>
    /// Buffers item responses, rewrites their video stream titles and sends them on.
    /// </summary>
    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (!IsItemRequest(request.Method, request.Path.Value))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        // Jellyfin's response compression runs after this middleware; without this header it
        // leaves the JSON readable. The response is compressed again below, as it would have been.
        var acceptEncoding = request.Headers.AcceptEncoding.ToString();
        request.Headers.Remove(HeaderNames.AcceptEncoding);

        var response = context.Response;
        var originalBody = response.Body;
        using var buffer = new MemoryStream();
        response.Body = buffer;
        try
        {
            await _next(context).ConfigureAwait(false);
        }
        finally
        {
            response.Body = originalBody;
        }

        if (buffer.Length == 0)
        {
            return;
        }

        var body = new ReadOnlyMemory<byte>(buffer.GetBuffer(), 0, (int)buffer.Length);
        var isJson = response.StatusCode == StatusCodes.Status200OK
            && (response.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) ?? false)
            && string.IsNullOrEmpty(response.Headers.ContentEncoding);

        if (isJson && body.Length <= MaxRewrittenBytes)
        {
            try
            {
                var showStreamTitle = Plugin.Instance?.Configuration.ShowStreamTitle ?? true;
                var rewritten = ItemJsonRewriter.Rewrite(body.Span, showStreamTitle);
                if (rewritten != null)
                {
                    body = rewritten;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Could not rewrite video titles in the response for {Path}; it is sent unchanged.", request.Path);
            }
        }

        var encoding = isJson && !request.IsHttps ? ChooseEncoding(acceptEncoding) : null;
        if (encoding != null)
        {
            body = Compress(body, encoding);
            response.Headers.ContentEncoding = encoding;
            response.Headers.Append(HeaderNames.Vary, HeaderNames.AcceptEncoding);
        }

        response.ContentLength = body.Length;
        await originalBody.WriteAsync(body, context.RequestAborted).ConfigureAwait(false);
    }

    /// <summary>
    /// Whether the request is for one of the endpoints whose responses carry media streams.
    /// PlaybackInfo is a POST in current clients and a GET in older ones.
    /// </summary>
    internal static bool IsItemRequest(string method, string? path)
    {
        return (HttpMethods.IsGet(method) || HttpMethods.IsPost(method))
            && !string.IsNullOrEmpty(path)
            && ItemEndpointRegex().IsMatch(path)
            && (HttpMethods.IsGet(method) || path.TrimEnd('/').EndsWith("/PlaybackInfo", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Picks the encoding Jellyfin's response compression would have used: Brotli, then gzip.
    /// Encodings refused with <c>q=0</c> are skipped.
    /// </summary>
    internal static string? ChooseEncoding(string? acceptEncoding)
    {
        if (string.IsNullOrWhiteSpace(acceptEncoding))
        {
            return null;
        }

        var accepted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in acceptEncoding.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = entry.Split(';', StringSplitOptions.TrimEntries);
            var refused = parts.Skip(1).Any(p =>
                p.StartsWith("q=", StringComparison.OrdinalIgnoreCase)
                && double.TryParse(p[2..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var q)
                && q <= 0);
            if (!refused)
            {
                accepted.Add(parts[0]);
            }
        }

        return accepted.Contains("br") ? "br"
            : accepted.Contains("gzip") ? "gzip"
            : null;
    }

    internal static byte[] Compress(ReadOnlyMemory<byte> body, string encoding)
    {
        using var output = new MemoryStream();
        using (Stream compressor = encoding == "br"
            ? new BrotliStream(output, CompressionLevel.Fastest, leaveOpen: true)
            : new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            compressor.Write(body.Span);
        }

        return output.ToArray();
    }
}
