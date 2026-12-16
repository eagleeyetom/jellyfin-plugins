using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.PositionedSubtitles.Configuration;

namespace Jellyfin.Plugin.PositionedSubtitles.Services;

/// <summary>
/// Styles and positions SRT cues with HTML for clients that draw text subtitles in their own element
/// (jellyfin-web on Tizen 5+ and webOS). Unlike ASS, which those clients draw only over the picture,
/// this element covers the whole screen, so for films wider than 16:9 dialogue stays on the black bar
/// and {\an8} lines go to the top of the screen. jellyfin-web passes the cue text through DOMPurify,
/// which keeps &lt;span style&gt;; clients that use native text tracks just ignore the tags.
/// </summary>
public static class BarsHtml
{
    private static readonly Regex Position = new(@"\{\\an([1-9])\}", RegexOptions.Compiled);
    private static readonly Regex AssTag = new(@"\{\\[^}]*\}", RegexOptions.Compiled);
    private static readonly Regex SrtTime = new(@"^\s*(\d{1,2}):(\d{2}):(\d{2})[,.](\d{3})\s*-->", RegexOptions.Compiled);
    private static readonly Regex HexColor = new("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);
    private static readonly Regex UnsafeFontChars = new(@"[^\p{L}\p{N} \-]", RegexOptions.Compiled);

    /// <summary>Same ratio as the settings page: an ASS font size is about 1.15 CSS em.</summary>
    private const double AssToCss = 1.15;

    /// <summary>Side margin of the ASS style (80 of 1920 px).</summary>
    private const string SideMargin = "4.17vw";

    /// <summary>
    /// Rewrites the TrackEvents of a Stream.js response. The position comes from the {\anN} tag in the
    /// text or, when Jellyfin dropped it, from <paramref name="filePositions"/> (cue start in ms -> N).
    /// </summary>
    public static string Apply(string json, SubtitleStyle style, IReadOnlyDictionary<long, int>? filePositions = null)
    {
        var root = JsonNode.Parse(json);
        if (root?["TrackEvents"] is not JsonArray events)
        {
            return json;
        }

        foreach (var e in events.OfType<JsonObject>())
        {
            if (e["Text"] is not JsonValue v || !v.TryGetValue(out string? raw) || raw is null)
            {
                continue;
            }

            var m = Position.Match(raw);
            int an = m.Success ? m.Groups[1].Value[0] - '0' : FromFile(e, filePositions) ?? 2;
            string text = AssTag.Replace(raw.Replace("\r\n", "\n", StringComparison.Ordinal), string.Empty);
            e["Text"] = Wrap(text, an, style);
        }

        return root.ToJsonString();
    }

    /// <summary>Start time (ms) -> N of every cue in an SRT file that carries {\anN}.</summary>
    public static Dictionary<long, int> PositionsFromSrt(string srt)
    {
        var result = new Dictionary<long, int>();
        long? start = null;
        foreach (string line in srt.Split('\n'))
        {
            var t = SrtTime.Match(line);
            if (t.Success)
            {
                var g = t.Groups;
                start = (((long.Parse(g[1].Value, CultureInfo.InvariantCulture) * 60) + long.Parse(g[2].Value, CultureInfo.InvariantCulture)) * 60
                         + long.Parse(g[3].Value, CultureInfo.InvariantCulture)) * 1000 + long.Parse(g[4].Value, CultureInfo.InvariantCulture);
                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                start = null;
                continue;
            }

            var p = Position.Match(line);
            if (start is long s && p.Success)
            {
                result.TryAdd(s, p.Groups[1].Value[0] - '0');
            }
        }

        return result;
    }

    internal static string Wrap(string text, int an, SubtitleStyle s)
    {
        var inv = CultureInfo.InvariantCulture;
        double cssPx = Math.Clamp(s.FontSize, 8, 400) / AssToCss; // CSS px on a 1080 px high screen
        string Vh(double px) => (px / 10.8).ToString("0.###", inv) + "vh";
        string Em(double px) => (px / cssPx).ToString("0.###", inv) + "em";

        int row = (an - 1) / 3; // 0 bottom, 1 middle, 2 top
        int col = (an - 1) % 3; // 0 left, 1 centre, 2 right
        double margin = Math.Clamp(s.MarginV, 0, 500);
        var outer = new StringBuilder("position:fixed;left:").Append(SideMargin).Append(";right:").Append(SideMargin).Append(";margin:0;line-height:1.2;");
        outer.Append(row switch
        {
            0 => "bottom:" + Vh(margin) + ";",
            2 => "top:" + Vh(margin) + ";",
            _ => "top:50%;transform:translateY(-50%);"
        });
        outer.Append("text-align:").Append(col == 0 ? "left" : col == 2 ? "right" : "center").Append(';');

        string font = UnsafeFontChars.Replace(s.FontName ?? string.Empty, string.Empty).Trim();
        var inner = new StringBuilder();
        inner.Append("font-family:").Append(font.Length > 0 ? "'" + font + "'," : string.Empty).Append("Arial,sans-serif;");
        inner.Append("font-size:").Append(Vh(cssPx)).Append(';');
        inner.Append("font-weight:").Append(s.Bold ? "bold" : "normal").Append(';');
        inner.Append("color:").Append(Color(s.PrimaryColor, "#ffffff")).Append(';');
        if (s.Background)
        {
            inner.Append("text-shadow:none;background:").Append(Rgba(s.BackgroundColor, Math.Clamp(s.BackgroundOpacity, 0, 100) / 100.0))
                .Append(";padding:0 .25em;-webkit-box-decoration-break:clone;box-decoration-break:clone;");
        }
        else
        {
            var shadows = new List<string>();
            double o = Math.Clamp(s.Outline, 0, 20);
            if (o > 0)
            {
                string oc = Color(s.OutlineColor, "#000000");
                for (int a = 0; a < 16; a++)
                {
                    double x = Math.Cos(a * Math.PI / 8) * o;
                    double y = Math.Sin(a * Math.PI / 8) * o;
                    shadows.Add(Em(x) + " " + Em(y) + " 0 " + oc);
                }
            }

            double d = Math.Clamp(s.Shadow, 0, 20);
            if (d > 0)
            {
                shadows.Add(Em(d) + " " + Em(d) + " 0 " + Rgba(s.ShadowColor, 0.5));
            }

            inner.Append("background:transparent;text-shadow:").Append(shadows.Count > 0 ? string.Join(',', shadows) : "none").Append(';');
        }

        return "<span style=\"" + outer + "\"><span style=\"" + inner + "\">" + text + "</span></span>";
    }

    private static int? FromFile(JsonObject e, IReadOnlyDictionary<long, int>? positions)
    {
        if (positions is null || positions.Count == 0 || e["StartPositionTicks"] is not JsonValue v || !v.TryGetValue(out long ticks))
        {
            return null;
        }

        long ms = (long)Math.Round(ticks / 10000.0);
        for (long d = 0; d <= 1; d++)
        {
            if (positions.TryGetValue(ms - d, out int an) || positions.TryGetValue(ms + d, out an))
            {
                return an;
            }
        }

        return null;
    }

    private static string Color(string? hex, string fallback) => hex is not null && HexColor.IsMatch(hex) ? hex.ToLowerInvariant() : fallback;

    private static string Rgba(string? hex, double alpha)
    {
        string c = Color(hex, "#000000");
        int r = Convert.ToInt32(c.Substring(1, 2), 16), g = Convert.ToInt32(c.Substring(3, 2), 16), b = Convert.ToInt32(c.Substring(5, 2), 16);
        return string.Create(CultureInfo.InvariantCulture, $"rgba({r},{g},{b},{alpha:0.##})");
    }
}
