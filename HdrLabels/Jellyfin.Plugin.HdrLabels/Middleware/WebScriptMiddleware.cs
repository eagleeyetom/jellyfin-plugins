using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace Jellyfin.Plugin.HdrLabels.Middleware;

/// <summary>
/// Adds <see cref="QualityRowScript"/> to the web client's <c>index.html</c> when the quality row
/// is enabled in the settings.
/// </summary>
public class WebScriptMiddleware
{
    private const string InjectionMarker = "</body>";

    private readonly RequestDelegate _next;
    private readonly ILogger<WebScriptMiddleware> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="WebScriptMiddleware"/> class.
    /// </summary>
    public WebScriptMiddleware(RequestDelegate next, ILogger<WebScriptMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    /// <summary>
    /// Passes every request on; for <c>index.html</c>, inserts the script into the response.
    /// </summary>
    public async Task InvokeAsync(HttpContext context)
    {
        var enabled = Plugin.Instance?.Configuration.ShowQualityRow ?? false;
        if (!enabled || !HttpMethods.IsGet(context.Request.Method) || !IsIndexHtmlPath(context.Request.Path.Value))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        // Ask for the page uncompressed and fresh, so the script can be inserted.
        context.Request.Headers.Remove(HeaderNames.AcceptEncoding);
        context.Request.Headers.Remove(HeaderNames.IfNoneMatch);
        context.Request.Headers.Remove(HeaderNames.IfModifiedSince);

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

        var body = new ReadOnlyMemory<byte>(buffer.GetBuffer(), 0, (int)buffer.Length);
        var isHtml = response.StatusCode == StatusCodes.Status200OK
            && (response.ContentType?.Contains("text/html", StringComparison.OrdinalIgnoreCase) ?? false)
            && string.IsNullOrEmpty(response.Headers.ContentEncoding);

        if (isHtml && InsertScript(Encoding.UTF8.GetString(body.Span)) is { } patched)
        {
            body = Encoding.UTF8.GetBytes(patched);
            response.Headers.Remove(HeaderNames.ETag);
            response.Headers.Remove(HeaderNames.LastModified);
            response.Headers.CacheControl = "no-cache";
        }
        else if (isHtml)
        {
            _logger.LogWarning("Could not find </body> in index.html; the quality row script was not added.");
        }

        if (body.Length > 0)
        {
            response.ContentLength = body.Length;
            await originalBody.WriteAsync(body, context.RequestAborted).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Returns the page with the script before <c>&lt;/body&gt;</c>, the page itself if it already
    /// has the script, or null if there is no <c>&lt;/body&gt;</c>.
    /// </summary>
    internal static string? InsertScript(string html)
    {
        if (html.Contains(QualityRowScript.Marker, StringComparison.Ordinal))
        {
            return html;
        }

        var index = html.LastIndexOf(InjectionMarker, StringComparison.OrdinalIgnoreCase);
        return index < 0 ? null : string.Concat(html.AsSpan(0, index), QualityRowScript.Html, html.AsSpan(index));
    }

    /// <summary>
    /// Whether the path is the web client's <c>index.html</c>. This middleware runs before
    /// Jellyfin's <c>UsePathBase</c>, so the path may still carry a BaseUrl: match the end.
    /// </summary>
    internal static bool IsIndexHtmlPath(string? path)
    {
        return !string.IsNullOrEmpty(path)
            && (path.EndsWith("/web/", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase)
                || string.Equals(path, "/web", StringComparison.OrdinalIgnoreCase));
    }
}
