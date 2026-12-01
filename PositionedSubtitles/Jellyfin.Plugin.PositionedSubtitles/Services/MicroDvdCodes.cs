using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.PositionedSubtitles.Services;

/// <summary>
/// MicroDVD control codes left in SRT files by converters. As in MicroDVD, a lower-case code applies to
/// its line and an upper-case one to the rest of the cue. Styles become tags; colours, fonts, sizes and
/// positions are dropped. Other text in braces ("{EPISODE 1}") is left alone.
/// </summary>
internal static class MicroDvdCodes
{
    private static readonly Regex Code = new(
        @"\{(?:(?<y>[yY]):\s*(?<styles>[ibusIBUS](?:\s*,?\s*[ibusIBUS])*)|[cC]:\s*\$[0-9a-fA-F]{6}|[sS]:\s*\d{1,3}|[pP]:\s*\d|[oO]:\s*\d+\s*,\s*\d+|[fFH]:\s*[\w][\w ]{0,39})\s*\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ClosingTags = new(@"(?:</[^>]*>)+\s*$", RegexOptions.Compiled);

    public static bool IsUsedIn(string text) => Code.IsMatch(text);

    /// <summary>Rewrites the text of one cue.</summary>
    public static string Apply(string cue)
    {
        if (!Code.IsMatch(cue))
        {
            return cue;
        }

        string inherited = string.Empty;
        return string.Join('\n', cue.Split('\n').Select(line =>
        {
            string styles = inherited;
            int from = inherited.Length > 0 ? 0 : -1;
            foreach (Match m in Code.Matches(line))
            {
                string found = m.Groups["styles"].Value.ToLowerInvariant();
                if (found.Length > 0)
                {
                    from = from < 0 ? m.Index : from;
                    styles += found;
                    inherited += m.Groups["y"].Value == "Y" ? found : string.Empty;
                }
            }

            string head = from < 0 ? line : line[..from], text = from < 0 ? string.Empty : line[from..];
            return Code.Replace(head, string.Empty) + Wrap(Code.Replace(text, string.Empty), styles, head.Contains('<', StringComparison.Ordinal));
        }));
    }

    private static string Wrap(string text, string styles, bool openedBefore)
    {
        // Closing tags whose opening tags came before the code stay outside.
        var closing = openedBefore ? ClosingTags.Match(text) : Match.Empty;
        string end = closing.Success ? closing.Value : text[text.TrimEnd().Length..];
        text = text[..^end.Length];
        if (text.Trim().Length == 0)
        {
            return text + end;
        }

        foreach (char s in styles.Where("ibus".Contains).Distinct())
        {
            text = $"<{s}>{text}</{s}>";
        }

        return text + end;
    }
}
