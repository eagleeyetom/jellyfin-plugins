using System;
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

    /// <summary>Replaces marked lines in text from a track known to use them.</summary>
    internal static string Replace(string text) => MarkedLine.Replace(text, ToItalicTag);

    private static string ToItalicTag(Match m)
    {
        string lead = m.Groups["lead"].Value, text = m.Groups["text"].Value, close = m.Groups["close"].Value, end = m.Groups["end"].Value;

        // Closing tags belong outside only when their opening tags came before the slash.
        return lead.Contains('<', StringComparison.Ordinal)
            ? lead + "<i>" + text + "</i>" + close + end
            : lead + "<i>" + text + close + "</i>" + end;
    }
}
