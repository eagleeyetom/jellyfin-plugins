using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.HdrLabels.Services;

/// <summary>
/// Rewrites the <c>DisplayTitle</c> of every video stream in a Jellyfin JSON response, wherever it
/// sits: an item, a list of items, media sources, PlaybackInfo. Everything else is written back
/// as it came; numbers keep their original text.
/// </summary>
internal static class ItemJsonRewriter
{
    // Present in every serialized video stream, in PascalCase ("VideoRangeType") and camelCase
    // ("videoRangeType") alike. Responses without it are not parsed at all.
    private static readonly byte[] Marker = "ideoRangeType"u8.ToArray();

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        // Keep non-ASCII text (titles, languages) as UTF-8 instead of \uXXXX escapes.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        SkipValidation = true
    };

    // Reads a serialized stream back into Jellyfin's own MediaStream, so its DisplayTitle can be
    // computed again without the title tag. Clients may ask for camelCase, hence case-insensitive.
    private static readonly JsonSerializerOptions StreamReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>
    /// Whether the response could contain a video stream. A cheap check before parsing.
    /// </summary>
    internal static bool MightContainVideoStreams(ReadOnlySpan<byte> json) => json.IndexOf(Marker) >= 0;

    /// <summary>
    /// Returns the rewritten JSON, or null when nothing was changed (or the body is not JSON).
    /// </summary>
    /// <param name="json">The response body.</param>
    /// <param name="showStreamTitle">Whether a video stream's own title tag stays in front of its title.</param>
    internal static byte[]? Rewrite(ReadOnlySpan<byte> json, bool showStreamTitle = true)
    {
        if (!MightContainVideoStreams(json))
        {
            return null;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }

        if (root == null || !Visit(root, showStreamTitle))
        {
            return null;
        }

        var buffer = new ArrayBufferWriter<byte>(json.Length + 256);
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            root.WriteTo(writer);
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Walks the whole tree and rewrites each video stream found. Returns whether anything changed.
    /// </summary>
    private static bool Visit(JsonNode node, bool showStreamTitle)
    {
        var changed = false;
        switch (node)
        {
            case JsonObject obj:
                changed = TryRewriteStream(obj, showStreamTitle);
                foreach (var property in obj)
                {
                    if (property.Value is JsonObject or JsonArray)
                    {
                        changed |= Visit(property.Value, showStreamTitle);
                    }
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    if (item is JsonObject or JsonArray)
                    {
                        changed |= Visit(item, showStreamTitle);
                    }
                }

                break;
        }

        return changed;
    }

    /// <summary>
    /// Rewrites <paramref name="obj"/> if it is a serialized video <c>MediaStream</c>. Property names
    /// are matched case-insensitively, since clients can ask Jellyfin for camelCase JSON.
    /// </summary>
    internal static bool TryRewriteStream(JsonObject obj, bool showStreamTitle = true)
    {
        string? type = null, displayTitle = null, title = null, rangeType = null, displayTitleKey = null;
        int? dvProfile = null, dvCompatibilityId = null;

        foreach (var (key, value) in obj)
        {
            if (value is not JsonValue jsonValue)
            {
                continue;
            }

            if (Is(key, "Type"))
            {
                type = GetString(jsonValue);
            }
            else if (Is(key, "DisplayTitle"))
            {
                displayTitle = GetString(jsonValue);
                displayTitleKey = key;
            }
            else if (Is(key, "Title"))
            {
                title = GetString(jsonValue);
            }
            else if (Is(key, "VideoRangeType"))
            {
                rangeType = GetString(jsonValue);
            }
            else if (Is(key, "DvProfile"))
            {
                dvProfile = GetInt(jsonValue);
            }
            else if (Is(key, "DvBlSignalCompatibilityId"))
            {
                dvCompatibilityId = GetInt(jsonValue);
            }
        }

        if (displayTitleKey == null || displayTitle == null || !Is(type, "Video"))
        {
            return false;
        }

        var result = displayTitle;
        if (!showStreamTitle && !string.IsNullOrEmpty(title) && GetUntitledDisplayTitle(obj) is { Length: > 0 } untitled)
        {
            result = untitled;
            title = null;
        }

        if (HdrLabelFormatter.TryParseRangeType(rangeType, out var parsedRange)
            && HdrLabelFormatter.GetLabel(parsedRange, dvProfile, dvCompatibilityId) is { } label)
        {
            result = HdrLabelFormatter.ReplaceRangePart(result, title, label) ?? result;
        }

        if (string.Equals(result, displayTitle, StringComparison.Ordinal))
        {
            return false;
        }

        obj[displayTitleKey] = result;
        return true;
    }

    /// <summary>
    /// The <c>DisplayTitle</c> Jellyfin would have made for the stream without its title tag:
    /// "4K HEVC HDR". Built by Jellyfin's own <see cref="MediaStream"/>, so resolution and codec
    /// read exactly as they do for streams that have no title. Null if the stream cannot be read.
    /// </summary>
    internal static string? GetUntitledDisplayTitle(JsonObject stream)
    {
        try
        {
            var mediaStream = stream.Deserialize<MediaStream>(StreamReadOptions);
            if (mediaStream == null)
            {
                return null;
            }

            mediaStream.Title = null;
            return mediaStream.DisplayTitle;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static bool Is(string? value, string expected) => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);

    private static string? GetString(JsonValue value) => value.TryGetValue<string>(out var text) ? text : null;

    private static int? GetInt(JsonValue value) => value.TryGetValue<int>(out var number) ? number : null;
}
