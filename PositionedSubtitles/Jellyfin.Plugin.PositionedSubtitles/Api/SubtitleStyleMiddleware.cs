using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Jellyfin.Plugin.PositionedSubtitles.Configuration;
using Jellyfin.Plugin.PositionedSubtitles.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.IO;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.PositionedSubtitles.Api;

/// <summary>
/// Forces the subtitle style at delivery time, without touching any file:
///  - PlaybackInfo: for selected clients, SRT tracks (optionally only those with {\anN}) are
///    announced as "ass" with a Stream.ass URL, so the web/Tizen player renders them with libass
///    and honours positioning (its text renderer strips {\anN}).
///  - Stream.ass: SRT tracks are converted on the fly with the configured style; ASS tracks are
///    served with their white styles recoloured.
///  - Any other subtitle response made from an SRT track is cleaned up (<see cref="SubtitleCleanup"/>)
///    for every user, client and language, since it fixes what no client understands. The format is
///    kept, so the client's own appearance settings and position still apply.
/// Any failure falls back to Jellyfin's normal response.
/// </summary>
public sealed class SubtitleStyleMiddleware
{
    private static readonly Regex PlaybackInfoPath = new(@"/Items/(?<id>[0-9a-fA-F-]{32,36})/PlaybackInfo$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SubtitlePath = new(@"/Videos/(?<item>[0-9a-fA-F-]{32,36})/(?<ms>[^/]+)/Subtitles/(?<idx>\d+)(?:/(?<ticks>\d+))?/Stream\.(?<fmt>[A-Za-z]+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex StreamExt = new(@"/Stream\.[A-Za-z]+(?=\?|$)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ClientField = new(@"Client=""(?<c>[^""]*)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly string[] TextFormats = { "js", "json", "vtt", "srt", "subrip", "ass", "ssa" };
    private static readonly string[] SrtCodecs = { "subrip", "srt" };
    private static readonly string[] AssCodecs = { "ass", "ssa" };
    private static readonly string[] JsonFormats = { "js", "json" };

    /// <summary>Query flag on subtitle URLs whose SRT is styled with HTML so it can stay on the black bars.</summary>
    internal const string BarsQuery = "PsBars";

    /// <summary>A film counts as wider than 16:9 above this aspect ratio (1.85:1 still fills a 16:9 screen almost entirely).</summary>
    private const double WideAspect = 1.9;
    private static readonly ConcurrentDictionary<string, (DateTime Mtime, SrtInfo Info)> InfoCache = new(StringComparer.Ordinal);

    private readonly RequestDelegate _next;

    public SubtitleStyleMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        ILibraryManager libraryManager,
        IMediaEncoder mediaEncoder,
        IPathManager pathManager,
        ILocalizationManager localization,
        IAuthorizationContext authContext,
        ILogger<SubtitleStyleMiddleware> logger)
    {
        var config = Plugin.Instance?.Configuration;
        string path = context.Request.Path.Value ?? string.Empty;
        if (config is null || (!config.LiveStyling && SubtitleCleanup.Enabled(config) == SubtitleFixes.None) || path.Length == 0)
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        bool get = HttpMethods.IsGet(context.Request.Method);
        if (config.LiveStyling && (get || HttpMethods.IsPost(context.Request.Method)) && PlaybackInfoPath.IsMatch(path))
        {
            await HandlePlaybackInfo(context, config, libraryManager, pathManager, localization, authContext, logger).ConfigureAwait(false);
            return;
        }

        var sub = get ? SubtitlePath.Match(path) : Match.Empty;
        if (config.LiveStyling && sub.Success && JsonFormats.Contains(sub.Groups["fmt"].Value, StringComparer.OrdinalIgnoreCase)
            && context.Request.Query.ContainsKey(BarsQuery))
        {
            await HandleBarsJson(context, sub, config, libraryManager, pathManager, authContext, logger).ConfigureAwait(false);
            return;
        }

        if (config.LiveStyling && sub.Success && AssCodecs.Contains(sub.Groups["fmt"].Value, StringComparer.OrdinalIgnoreCase))
        {
            await HandleAssStream(context, sub, config, libraryManager, pathManager, mediaEncoder, localization, authContext, logger).ConfigureAwait(false);
            return;
        }

        await ServeCleaned(context, sub, config, libraryManager, pathManager, logger).ConfigureAwait(false);
    }

    /// <summary>Lets Jellyfin answer and fixes the text if it comes from an SRT track that needs it.</summary>
    private async Task ServeCleaned(HttpContext context, Match sub, PluginConfiguration config, ILibraryManager libraryManager, IPathManager pathManager, ILogger logger)
    {
        string format = sub.Success ? sub.Groups["fmt"].Value : string.Empty;
        var enabled = SubtitleCleanup.Enabled(config);
        SubtitleFixes? needed = enabled != SubtitleFixes.None && TextFormats.Contains(format, StringComparer.OrdinalIgnoreCase)
            ? FindNeededFixes(sub, libraryManager, pathManager, logger)
            : SubtitleFixes.None;
        if (needed is SubtitleFixes known && (known & enabled) == SubtitleFixes.None)
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        var (status, body, contentType) = await CaptureAsync(context).ConfigureAwait(false);
        byte[] output = body;
        if (status == StatusCodes.Status200OK)
        {
            try
            {
                string text = Encoding.UTF8.GetString(body).TrimStart('\uFEFF');
                string cleaned = SubtitleCleanup.Apply(text, format, (needed ?? SubtitleCleanup.Detect(text, format)) & enabled);
                if (!ReferenceEquals(cleaned, text))
                {
                    output = Encoding.UTF8.GetBytes(cleaned);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Positioned subtitles: could not clean up {Path}", context.Request.Path);
            }
        }

        await WriteAsync(context, output, contentType).ConfigureAwait(false);
    }

    /// <summary>
    /// Decided from the whole file rather than the response, which may be a short segment (HLS). Null for
    /// an embedded track that has not been extracted yet: it can only be judged by the response.
    /// </summary>
    private static SubtitleFixes? FindNeededFixes(Match sub, ILibraryManager libraryManager, IPathManager pathManager, ILogger logger)
    {
        try
        {
            string sourceId = sub.Groups["ms"].Value;
            int index = int.Parse(sub.Groups["idx"].Value, System.Globalization.CultureInfo.InvariantCulture);
            var stream = FindItem(libraryManager, sub)?.GetMediaStreams().FirstOrDefault(s => s.Type == MediaStreamType.Subtitle && s.Index == index);
            if (stream is null || !SrtCodecs.Contains(stream.Codec ?? string.Empty, StringComparer.OrdinalIgnoreCase))
            {
                return SubtitleFixes.None;
            }

            string? file = stream.IsExternal ? stream.Path : pathManager.GetSubtitlePath(sourceId, index, ".srt");
            return file is null || !File.Exists(file) ? null : Inspect(file).Fixes;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Positioned subtitles: could not check a subtitle track");
            return SubtitleFixes.None;
        }
    }

    private static BaseItem? FindItem(ILibraryManager libraryManager, Match sub)
    {
        return (Guid.TryParse(sub.Groups["ms"].Value, out var sourceId) ? libraryManager.GetItemById(sourceId) : null)
               ?? (Guid.TryParse(sub.Groups["item"].Value, out var itemId) ? libraryManager.GetItemById(itemId) : null);
    }

    private async Task HandlePlaybackInfo(HttpContext context, PluginConfiguration config, ILibraryManager libraryManager, IPathManager pathManager, ILocalizationManager localization, IAuthorizationContext authContext, ILogger logger)
    {
        string? client = GetClient(context.Request);
        var clients = config.LiveClients.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Guid userId = await ResolveUserAsync(context, authContext).ConfigureAwait(false);
        var style = Plugin.Instance?.UserStyles.Find(userId);
        if (style is null || client is null || !clients.Contains(client, StringComparer.OrdinalIgnoreCase))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        var (status, body, contentType) = await CaptureAsync(context).ConfigureAwait(false);
        byte[] output = body;
        if (status == StatusCodes.Status200OK && contentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true)
        {
            try
            {
                var root = JsonNode.Parse(body);
                int changed = Rewrite(root, config, userId, (sourceId, index, external) => FindSrt(libraryManager, pathManager, sourceId, index, external), localization, DrawsTextOverWholeScreen(client));
                if (changed > 0)
                {
                    output = Encoding.UTF8.GetBytes(root!.ToJsonString());
                    logger.LogInformation("Positioned subtitles: styled {Count} subtitle track(s) for {User} on {Client}", changed, style.UserName, client);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Positioned subtitles: could not rewrite PlaybackInfo, passing it through");
                output = body;
            }
        }

        await WriteAsync(context, output, contentType).ConfigureAwait(false);
    }

    /// <summary>
    /// Flips positioned SRT tracks to ASS and tags the subtitle URLs of the selected languages with the
    /// user id, so the Stream.ass request (made by the libass worker) can pick the user's style even
    /// if it carries no token.
    /// </summary>
    internal static int Rewrite(JsonNode? root, PluginConfiguration config, Guid userId, Func<string, int, bool, string?> findSrt, ILocalizationManager localization, bool textOverWholeScreen = false)
    {
        string tag = "PsUser=" + userId.ToString("N");
        var languages = LanguageMatcher.Parse(config.Languages);
        int changed = 0;
        if (root?["MediaSources"] is not JsonArray sources)
        {
            return 0;
        }

        foreach (var source in sources.OfType<JsonObject>())
        {
            string? sourceId = source["Id"]?.GetValue<string>();
            if (sourceId is null || source["MediaStreams"] is not JsonArray streams)
            {
                continue;
            }

            // ASS is drawn only over the picture; for a wide film these clients keep the text track and get
            // it styled with HTML, so it can use the black bars.
            bool onBars = textOverWholeScreen && config.WideFilmsOnBars && JsonAspect(streams) > WideAspect;

            foreach (var s in streams.OfType<JsonObject>())
            {
                string codec = Str(s, "Codec") ?? string.Empty;
                if (!string.Equals(Str(s, "Type"), "Subtitle", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(Str(s, "DeliveryMethod"), "External", StringComparison.OrdinalIgnoreCase)
                    || Str(s, "DeliveryUrl") is not string url
                    || !LanguageMatcher.Matches(localization, Str(s, "Language"), languages))
                {
                    continue;
                }

                if (AssCodecs.Contains(codec, StringComparer.OrdinalIgnoreCase))
                {
                    s["DeliveryUrl"] = AddQuery(url, tag);
                    changed++;
                    continue;
                }

                if (!SrtCodecs.Contains(codec, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                bool isExternal = s["IsExternal"]?.GetValue<bool>() == true;
                int index = s["Index"]?.GetValue<int>() ?? -1;
                // {\an} needs ASS (the text is cleaned up before that conversion); anything else stays SRT.
                if (config.OnlyPositioned && !Inspect(findSrt(sourceId, index, isExternal)).Positioned)
                {
                    continue;
                }

                if (onBars)
                {
                    s["DeliveryUrl"] = AddQuery(url, tag + "&" + BarsQuery + "=1");
                    changed++;
                    continue;
                }

                s["Codec"] = "ass";
                s["DeliveryUrl"] = AddQuery(StreamExt.Replace(url, "/Stream.ass", 1), tag);
                changed++;
            }
        }

        return changed;
    }

    private async Task HandleAssStream(HttpContext context, Match m, PluginConfiguration config, ILibraryManager libraryManager, IPathManager pathManager, IMediaEncoder mediaEncoder, ILocalizationManager localization, IAuthorizationContext authContext, ILogger logger)
    {
        Guid userId = await ResolveUserAsync(context, authContext).ConfigureAwait(false);
        if (userId == Guid.Empty && context.Request.Query.TryGetValue("PsUser", out var tagged) && Guid.TryParse(tagged.ToString(), out var taggedId))
        {
            userId = taggedId;
        }

        var style = Plugin.Instance?.UserStyles.Find(userId);
        if (style is null)
        {
            await ServeCleaned(context, m, config, libraryManager, pathManager, logger).ConfigureAwait(false);
            return;
        }

        long ticks = 0;
        if (m.Groups["ticks"].Success)
        {
            long.TryParse(m.Groups["ticks"].Value, out ticks);
        }

        if (context.Request.Query.TryGetValue("startPositionTicks", out var q) && long.TryParse(q.ToString(), out long qt))
        {
            ticks = Math.Max(ticks, qt);
        }

        int index = int.Parse(m.Groups["idx"].Value, System.Globalization.CultureInfo.InvariantCulture);
        var item = FindItem(libraryManager, m);
        var stream = item?.GetMediaStreams().FirstOrDefault(s => s.Type == MediaStreamType.Subtitle && s.Index == index);
        var languages = LanguageMatcher.Parse(config.Languages);
        if (item is null || stream is null || ticks != 0 || !LanguageMatcher.Matches(localization, stream.Language, languages))
        {
            await ServeCleaned(context, m, config, libraryManager, pathManager, logger).ConfigureAwait(false);
            return;
        }

        string styleLine = AssBuilder.BuildStyleLine(style, DisplayAspect(item.GetMediaStreams()));
        string hash = AssBuilder.StyleHash(styleLine);
        string codec = stream.Codec ?? string.Empty;
        string mime = MimeTypes.GetMimeType("file.ass") ?? "text/x-ssa";

        if (SrtCodecs.Contains(codec, StringComparer.OrdinalIgnoreCase))
        {
            // Let Jellyfin itself serve the SRT (this keeps its authentication, authorisation and
            // stream-index handling), then convert the authorised response.
            string originalPath = context.Request.Path.Value!;
            context.Request.Path = new PathString(StreamExt.Replace(originalPath, "/Stream.srt", 1));
            var (srtStatus, srtBody, srtType) = await CaptureAsync(context).ConfigureAwait(false);
            if (srtStatus != StatusCodes.Status200OK)
            {
                await WriteAsync(context, srtBody, srtType).ConfigureAwait(false);
                return;
            }

            try
            {
                string srt = SubtitleCleanup.ApplyToSrt(Encoding.UTF8.GetString(srtBody), SubtitleCleanup.Enabled(config));
                string ass = AssBuilder.Patch(await AssBuilder.ConvertTextAsync(mediaEncoder.EncoderPath, srt, context.RequestAborted).ConfigureAwait(false), styleLine, hash);
                ass = AssBuilder.FixRoundingOverlaps(ass, out _);
                if (AssBuilder.CountDialogues(ass) == 0 && AssBuilder.CountSrtCues(srt) > 0)
                {
                    throw new InvalidOperationException("conversion produced no dialogue");
                }

                logger.LogDebug("Positioned subtitles: served {Path} stream {Index} as styled ASS", item.Path, index);
                await WriteAsync(context, Encoding.UTF8.GetBytes(ass), mime, StatusCodes.Status200OK).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // The client expects ASS; an SRT body would fail in libass, so return an error it can show.
                logger.LogWarning(ex, "Positioned subtitles: on-the-fly conversion failed for {Path} stream {Index}", item.Path, index);
                if (!context.Response.HasStarted)
                {
                    context.Response.Clear();
                    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                }

                return;
            }
        }

        if (!AssCodecs.Contains(codec, StringComparer.OrdinalIgnoreCase))
        {
            await ServeCleaned(context, m, config, libraryManager, pathManager, logger).ConfigureAwait(false);
            return;
        }

        var (status, body, contentType) = await CaptureAsync(context).ConfigureAwait(false);
        byte[] output = body;
        if (status == StatusCodes.Status200OK)
        {
            try
            {
                string text = Encoding.UTF8.GetString(body);
                int changedStyles = 0;
                string restyled = style.RecolorAss ? AssBuilder.Restyle(text, style.PrimaryColor, hash, out changedStyles) : text;
                restyled = AssBuilder.FixRoundingOverlaps(changedStyles > 0 ? restyled : text, out int fixedOverlaps);
                if (changedStyles + fixedOverlaps > 0 && AssBuilder.CountDialogues(restyled) == AssBuilder.CountDialogues(text))
                {
                    output = Encoding.UTF8.GetBytes(restyled);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Positioned subtitles: could not restyle {Path} stream {Index}", item.Path, index);
            }
        }

        await WriteAsync(context, output, contentType).ConfigureAwait(false);
    }

    /// <summary>
    /// Stream.js of an SRT track the PlaybackInfo kept as text for a wide film: Jellyfin's JSON, cleaned up,
    /// with every cue styled and positioned with HTML (<see cref="BarsHtml"/>).
    /// </summary>
    private async Task HandleBarsJson(HttpContext context, Match m, PluginConfiguration config, ILibraryManager libraryManager, IPathManager pathManager, IAuthorizationContext authContext, ILogger logger)
    {
        Guid userId = await ResolveUserAsync(context, authContext).ConfigureAwait(false);
        if (userId == Guid.Empty && context.Request.Query.TryGetValue("PsUser", out var tagged) && Guid.TryParse(tagged.ToString(), out var taggedId))
        {
            userId = taggedId;
        }

        var style = Plugin.Instance?.UserStyles.Find(userId);
        if (style is null)
        {
            await ServeCleaned(context, m, config, libraryManager, pathManager, logger).ConfigureAwait(false);
            return;
        }

        var enabled = SubtitleCleanup.Enabled(config);
        SubtitleFixes? needed = enabled == SubtitleFixes.None ? SubtitleFixes.None : FindNeededFixes(m, libraryManager, pathManager, logger);
        string? source = FindSourceSrt(m, libraryManager, pathManager);
        var (status, body, contentType) = await CaptureAsync(context).ConfigureAwait(false);
        byte[] output = body;
        if (status == StatusCodes.Status200OK)
        {
            try
            {
                string text = Encoding.UTF8.GetString(body).TrimStart('\uFEFF');
                text = SubtitleCleanup.Apply(text, "js", (needed ?? SubtitleCleanup.Detect(text, "js")) & enabled);
                // Everything looked for is ASCII, so any single-byte decoding of the file finds it.
                var positions = source is not null && File.Exists(source) ? BarsHtml.PositionsFromSrt(File.ReadAllText(source, Encoding.Latin1)) : null;
                output = Encoding.UTF8.GetBytes(BarsHtml.Apply(text, style, positions));
                logger.LogDebug("Positioned subtitles: served {Path} as HTML-styled text for the black bars", context.Request.Path);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Positioned subtitles: could not style {Path} for the black bars", context.Request.Path);
                output = body;
            }
        }

        await WriteAsync(context, output, contentType).ConfigureAwait(false);
    }

    private static string? FindSourceSrt(Match sub, ILibraryManager libraryManager, IPathManager pathManager)
    {
        try
        {
            int index = int.Parse(sub.Groups["idx"].Value, System.Globalization.CultureInfo.InvariantCulture);
            var stream = FindItem(libraryManager, sub)?.GetMediaStreams().FirstOrDefault(s => s.Type == MediaStreamType.Subtitle && s.Index == index);
            return stream is null ? null : stream.IsExternal ? stream.Path : pathManager.GetSubtitlePath(sub.Groups["ms"].Value, index, ".srt");
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Clients built on jellyfin-web that draw text subtitles in their own full-screen element
    /// (Tizen 5+ and webOS; jellyfin-web in a desktop browser mostly uses native text tracks).
    /// </summary>
    internal static bool DrawsTextOverWholeScreen(string? client)
    {
        return client is not null
               && (client.Contains("Tizen", StringComparison.OrdinalIgnoreCase) || client.Contains("webOS", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Aspect ratio of the first video stream of a PlaybackInfo media source; 16:9 when unknown.</summary>
    internal static double JsonAspect(JsonArray streams)
    {
        foreach (var s in streams.OfType<JsonObject>())
        {
            if (!string.Equals(Str(s, "Type"), "Video", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int w = s["Width"] is JsonValue wv && wv.TryGetValue(out int wi) ? wi : 0;
            int h = s["Height"] is JsonValue hv && hv.TryGetValue(out int hi) ? hi : 0;
            bool anamorphic = s["IsAnamorphic"] is JsonValue av && av.TryGetValue(out bool a) && a;
            return w > 0 && h > 0 && !anamorphic ? (double)w / h : 16.0 / 9.0;
        }

        return 16.0 / 9.0;
    }

    /// <summary>Aspect ratio of the picture on screen; 16:9 when it cannot be told from the pixel size.</summary>
    internal static double DisplayAspect(IEnumerable<MediaStream> streams)
    {
        var video = streams.FirstOrDefault(s => s.Type == MediaStreamType.Video);
        return video is { Width: > 0, Height: > 0 } && video.IsAnamorphic != true && (video.Rotation ?? 0) % 180 == 0
            ? (double)video.Width.Value / video.Height.Value
            : 16.0 / 9.0;
    }

    private static string? FindSrt(ILibraryManager libraryManager, IPathManager pathManager, string sourceId, int index, bool isExternal)
    {
        if (!isExternal)
        {
            return pathManager.GetSubtitlePath(sourceId, index, ".srt");
        }

        // Taken from the library rather than the response, whose paths may be substituted for the client.
        return Guid.TryParse(sourceId, out var id)
            ? libraryManager.GetItemById(id)?.GetMediaStreams().FirstOrDefault(s => s.Type == MediaStreamType.Subtitle && s.IsExternal && s.Index == index)?.Path
            : null;
    }

    private static SrtInfo Inspect(string? path)
    {
        if (path is null || !File.Exists(path))
        {
            return default;
        }

        try
        {
            DateTime mtime = File.GetLastWriteTimeUtc(path);
            if (InfoCache.TryGetValue(path, out var cached) && cached.Mtime == mtime)
            {
                return cached.Info;
            }

            // Everything looked for is ASCII, so without a BOM any single-byte decoding finds it, whatever
            // the encoding of the file (UTF-8, windows-1250, ...).
            string text = File.ReadAllText(path, Encoding.Latin1);
            var info = new SrtInfo(AssBuilder.PositionTag.IsMatch(text), SubtitleCleanup.Detect(text));
            if (InfoCache.Count > 20000)
            {
                InfoCache.Clear();
            }

            InfoCache[path] = (mtime, info);
            return info;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // One unreadable file must not cost the other tracks their styling.
            return default;
        }
    }

    private readonly record struct SrtInfo(bool Positioned, SubtitleFixes Fixes);

    /// <summary>Runs the rest of the pipeline uncompressed and without validators, capturing the body.</summary>
    private async Task<(int Status, byte[] Body, string? ContentType)> CaptureAsync(HttpContext context)
    {
        context.Request.Headers.Remove("Accept-Encoding");
        context.Request.Headers.Remove("If-None-Match");
        context.Request.Headers.Remove("If-Modified-Since");
        context.Request.Headers.Remove("Range");

        Stream original = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await _next(context).ConfigureAwait(false);
        }
        finally
        {
            context.Response.Body = original;
        }

        return (context.Response.StatusCode, buffer.ToArray(), context.Response.ContentType);
    }

    private static async Task WriteAsync(HttpContext context, byte[] body, string? contentType, int? status = null)
    {
        if (status is int s)
        {
            context.Response.StatusCode = s;
        }

        if (contentType is not null)
        {
            context.Response.ContentType = contentType;
        }

        context.Response.Headers.Remove("ETag");
        context.Response.Headers.Remove("Last-Modified");
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.ContentLength = body.Length;
        await context.Response.Body.WriteAsync(body, context.RequestAborted).ConfigureAwait(false);
    }

    private static async Task<Guid> ResolveUserAsync(HttpContext context, IAuthorizationContext authContext)
    {
        try
        {
            var info = await authContext.GetAuthorizationInfo(context).ConfigureAwait(false);
            return info.IsAuthenticated ? info.UserId : Guid.Empty;
        }
        catch (Exception)
        {
            return Guid.Empty;
        }
    }

    private static string AddQuery(string url, string pair)
    {
        if (url.Contains("PsUser=", StringComparison.Ordinal))
        {
            return url;
        }

        return url + (url.Contains('?', StringComparison.Ordinal) ? "&" : "?") + pair;
    }

    private static string? GetClient(HttpRequest request)
    {
        foreach (string header in new[] { "Authorization", "X-Emby-Authorization" })
        {
            if (request.Headers.TryGetValue(header, out var value))
            {
                var m = ClientField.Match(value.ToString());
                if (m.Success)
                {
                    return Uri.UnescapeDataString(m.Groups["c"].Value);
                }
            }
        }

        return request.Query.TryGetValue("client", out var c) ? c.ToString() : null;
    }

    private static string? Str(JsonObject o, string key)
    {
        return o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    }
}
