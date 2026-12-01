using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.PositionedSubtitles.Services;

/// <summary>
/// Polish subtitle authors often mark italics with a slash at the start of a line ("/Tekst"), a habit
/// carried over from MicroDVD. ffmpeg understands it there but not in SRT, so the SRT is rewritten to
/// use &lt;i&gt;, both for conversion to ASS and for clients that render SRT themselves. As in MicroDVD, a slash applies only to its own line.
/// </summary>
public static class SlashItalics
{
    /// <summary>
    /// A track needs at least this many marked lines. A single one is more likely a credit or an OCR
    /// error ("/ am" for "I am").
    /// </summary>
    public const int MinimumLines = 2;

    private const string Tags = @"(?:(?:\{\\[^}\n]*\}|<[^>\n]*>)[ \t]*)*";

    // [BOM] [tags] [dialogue dash] [tags] "/" text ["/"] [closing tags]; not "//" and not a lone slash.
    private static readonly Regex MarkedLine = new(
        @"^(?<lead>[ \t﻿]*" + Tags + @"(?:[-–—][ \t]*)?" + Tags + @")/(?!/)[ \t]*(?<text>[^\r\n]*?[^\s/<>][^\r\n]*?)(?:[ \t]*/)?(?<close>(?:</[^>\r\n]*>)*)(?<end>[ \t]*\r?)$",
        RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>Whether the SRT uses leading slashes as italics.</summary>
    public static bool IsUsedIn(string srt)
    {
        int count = 0;
        for (var m = MarkedLine.Match(srt); m.Success; m = m.NextMatch())
        {
            if (++count >= MinimumLines)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Replaces slash italics with &lt;i&gt; tags. SRT that does not use them is returned unchanged.</summary>
    public static string Apply(string srt)
    {
        return IsUsedIn(srt) ? Replace(srt) : srt;
    }

    /// <summary>
    /// Rewrites a subtitle response made by Jellyfin from an SRT track: its JSON ("js"/"json", what the
    /// web client requests), ASS or a text format (srt, vtt). With <paramref name="onlyIfUsed"/> the
    /// response itself must contain enough marked lines. Returns the same instance if nothing changes.
    /// </summary>
    public static string ApplyToResponse(string body, string format, bool onlyIfUsed)
    {
        if (format.Equals("ass", StringComparison.OrdinalIgnoreCase) || format.Equals("ssa", StringComparison.OrdinalIgnoreCase))
        {
            return ApplyToAss(body, onlyIfUsed);
        }

        if (!format.Equals("js", StringComparison.OrdinalIgnoreCase) && !format.Equals("json", StringComparison.OrdinalIgnoreCase))
        {
            return onlyIfUsed && !IsUsedIn(body) ? body : Replace(body);
        }

        var root = JsonNode.Parse(body);
        if (root?["TrackEvents"] is JsonArray events)
        {
            if (onlyIfUsed && !IsUsedIn(string.Join('\n', events.Select(e => e?["Text"]?.ToString()))))
            {
                return body;
            }

            foreach (var e in events)
            {
                if (e?["Text"] is JsonValue v && v.TryGetValue(out string? text) && text is not null)
                {
                    e["Text"] = Replace(text);
                }
            }
        }

        return root?.ToJsonString() ?? body;
    }

    private static string ApplyToAss(string ass, bool onlyIfUsed)
    {
        // Dialogue has 9 fields before the text, which may itself contain commas.
        string[] lines = ass.Split('\n');
        var texts = lines.Select(l => l.StartsWith("Dialogue:", StringComparison.Ordinal) && l.Split(',', 10) is { Length: 10 } f
            ? f[9].Replace("\\N", "\n", StringComparison.Ordinal)
            : null).ToArray();
        if (onlyIfUsed && !IsUsedIn(string.Join('\n', texts.Where(t => t is not null))))
        {
            return ass;
        }

        for (int i = 0; i < lines.Length; i++)
        {
            if (texts[i] is string text && MarkedLine.IsMatch(text))
            {
                string italic = Replace(text)
                    .Replace("<i>", "{\\i1}", StringComparison.Ordinal)
                    .Replace("</i>", "{\\i0}", StringComparison.Ordinal)
                    .Replace("\n", "\\N", StringComparison.Ordinal);
                lines[i] = string.Concat(lines[i].AsSpan(0, lines[i].Length - lines[i].Split(',', 10)[9].Length), italic);
            }
        }

        return string.Join('\n', lines);
    }

    private static string Replace(string text) => MarkedLine.Replace(text, ToItalicTag);

    private static string ToItalicTag(Match m)
    {
        string lead = m.Groups["lead"].Value, text = m.Groups["text"].Value, close = m.Groups["close"].Value, end = m.Groups["end"].Value;

        // Closing tags belong outside only when their opening tags came before the slash.
        return lead.Contains('<', StringComparison.Ordinal)
            ? lead + "<i>" + text + "</i>" + close + end
            : lead + "<i>" + text + close + "</i>" + end;
    }
}
