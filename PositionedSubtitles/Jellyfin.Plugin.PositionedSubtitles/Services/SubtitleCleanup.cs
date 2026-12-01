using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.PositionedSubtitles.Configuration;

namespace Jellyfin.Plugin.PositionedSubtitles.Services;

[Flags]
public enum SubtitleFixes
{
    None = 0,
    SlashItalics = 1,
    MicroDvdCodes = 2,
    Ads = 4
}

/// <summary>
/// Fixes what no client understands in the text of SRT tracks. Works cue by cue on SRT itself and on
/// every format Jellyfin makes from it, and leaves everything that needs no fix exactly as it was.
/// </summary>
public static class SubtitleCleanup
{
    private static readonly Regex StyleTag = new(@"<(/?)([ibus])>", RegexOptions.Compiled);

    public static SubtitleFixes Enabled(PluginConfiguration config)
    {
        return (config.SlashItalics ? SubtitleFixes.SlashItalics : 0)
               | (config.MicroDvdCodes ? SubtitleFixes.MicroDvdCodes : 0)
               | (config.RemoveAds ? SubtitleFixes.Ads : 0);
    }

    /// <summary>The fixes a whole SRT file (or plain cue text) needs.</summary>
    public static SubtitleFixes Detect(string srt)
    {
        return (SlashItalics.IsUsedIn(srt) ? SubtitleFixes.SlashItalics : 0)
               | (MicroDvdCodes.IsUsedIn(srt) ? SubtitleFixes.MicroDvdCodes : 0)
               | (SubtitleAds.IsUsedIn(srt) ? SubtitleFixes.Ads : 0);
    }

    /// <summary>The fixes a response in the given format needs.</summary>
    public static SubtitleFixes Detect(string body, string format)
    {
        var text = new List<string>();
        Rewrite(body, format, cue =>
        {
            text.Add(cue);
            return cue;
        });
        return Detect(string.Join('\n', text));
    }

    /// <summary>Applies those of the allowed fixes that the SRT needs.</summary>
    public static string ApplyToSrt(string srt, SubtitleFixes allowed) => Apply(srt, "srt", Detect(srt) & allowed);

    /// <summary>Applies the fixes to a response. Returns the same instance if nothing changes.</summary>
    public static string Apply(string body, string format, SubtitleFixes fixes)
    {
        return fixes == SubtitleFixes.None ? body : Rewrite(body, format, cue => Fix(cue, fixes));
    }

    private static string Fix(string cue, SubtitleFixes fixes)
    {
        if (fixes.HasFlag(SubtitleFixes.Ads))
        {
            cue = SubtitleAds.Apply(cue);
        }

        if (fixes.HasFlag(SubtitleFixes.MicroDvdCodes))
        {
            cue = MicroDvdCodes.Apply(cue);
        }

        return fixes.HasFlag(SubtitleFixes.SlashItalics) ? SlashItalics.Replace(cue) : cue;
    }

    /// <summary>Passes the text of every cue through <paramref name="fix"/>; a cue left without text is removed.</summary>
    private static string Rewrite(string body, string format, Func<string, string> fix)
    {
        return format.ToLowerInvariant() switch
        {
            "js" or "json" => RewriteJson(body, fix),
            "ass" or "ssa" => RewriteAss(body, fix),
            _ => RewriteBlocks(body, fix)
        };
    }

    private static string RewriteJson(string body, Func<string, string> fix)
    {
        var root = JsonNode.Parse(body);
        bool changed = false;
        if (root?["TrackEvents"] is JsonArray events)
        {
            foreach (var e in events.ToArray())
            {
                if (e?["Text"] is JsonValue v && v.TryGetValue(out string? raw) && raw is not null)
                {
                    string text = raw.Replace("\r\n", "\n", StringComparison.Ordinal);
                    string after = fix(text);
                    if (!string.Equals(after, text, StringComparison.Ordinal))
                    {
                        changed = true;
                        if (after.Trim().Length == 0)
                        {
                            events.Remove(e);
                        }
                        else
                        {
                            e["Text"] = after;
                        }
                    }
                }
            }
        }

        return changed ? root!.ToJsonString() : body;
    }

    private static string RewriteAss(string body, Func<string, string> fix)
    {
        bool changed = false;
        var output = new List<string>();
        foreach (string line in body.Split('\n'))
        {
            // Dialogue has 9 fields before the text, which may itself contain commas.
            string[] f = line.StartsWith("Dialogue:", StringComparison.Ordinal) ? line.Split(',', 10) : Array.Empty<string>();
            if (f.Length < 10)
            {
                output.Add(line);
                continue;
            }

            string cr = f[9].EndsWith('\r') ? "\r" : string.Empty;
            string text = f[9].TrimEnd('\r').Replace("\\N", "\n", StringComparison.Ordinal);
            string after = fix(text);
            if (string.Equals(after, text, StringComparison.Ordinal))
            {
                output.Add(line);
                continue;
            }

            changed = true;
            if (after.Trim().Length > 0)
            {
                f[9] = StyleTag.Replace(after, m => "{\\" + m.Groups[2].Value + (m.Groups[1].Length > 0 ? "0}" : "1}"))
                    .Replace("\n", "\\N", StringComparison.Ordinal) + cr;
                output.Add(string.Join(',', f));
            }
        }

        return changed ? string.Join('\n', output) : body;
    }

    /// <summary>SRT and WebVTT.</summary>
    private static string RewriteBlocks(string body, Func<string, string> fix)
    {
        string[] lines = body.Split('\n');
        bool vtt = body.AsSpan().TrimStart('﻿').StartsWith("WEBVTT", StringComparison.Ordinal);
        int[] times = Enumerable.Range(0, lines.Length).Where(i => lines[i].Contains("-->", StringComparison.Ordinal)).ToArray();
        int BlockStart(int t) => t > 0 && !Blank(t - 1) && (vtt ? t == 1 || Blank(t - 2) : lines[t - 1].Trim().TrimStart('﻿').All(char.IsAsciiDigit)) ? t - 1 : t;
        bool Blank(int i) => string.IsNullOrWhiteSpace(lines[i]);

        bool changed = false;
        var output = new List<string>(lines.Length);
        int copied = 0;
        for (int k = 0; k < times.Length; k++)
        {
            int first = times[k] + 1;
            int next = k + 1 < times.Length ? Math.Max(BlockStart(times[k + 1]), first) : lines.Length;

            // A cue ends at the first blank line; in SRT, text after it still belongs to the cue.
            int end = first;
            while (end < next && !Blank(end))
            {
                end++;
            }

            int last = end;
            if (!vtt)
            {
                last = next;
                while (last > first && Blank(last - 1))
                {
                    last--;
                }
            }

            if (last == first)
            {
                continue;
            }

            bool crlf = lines[first].EndsWith('\r');
            string text = string.Join('\n', lines[first..last].Select(l => l.TrimEnd('\r')));
            string after = fix(text);
            if (string.Equals(after, text, StringComparison.Ordinal))
            {
                continue;
            }

            changed = true;
            bool remove = after.Trim().Length == 0;
            output.AddRange(lines[copied..(remove ? BlockStart(times[k]) : first)]);
            if (!remove)
            {
                output.AddRange(after.Split('\n').Select(l => crlf ? l + "\r" : l));
                copied = last;
                continue;
            }

            copied = last;
            while (copied < next && Blank(copied))
            {
                copied++;
            }
        }

        if (!changed)
        {
            return body;
        }

        output.AddRange(lines[copied..]);
        return string.Join('\n', output);
    }
}
