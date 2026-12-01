using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.PositionedSubtitles.Services;

/// <summary>
/// Lines that subtitle sites add to the files they distribute. Only known services, their fixed phrases
/// and ".:: site ::." banners count: web addresses and words such as "advert" also occur in dialogue.
/// Translators' names are kept.
/// </summary>
internal static class SubtitleAds
{
    // ASCII only, so that detection also works on files read without knowing their encoding.
    private static readonly Regex Advert = new(
        @"^\W*::.*\w\s?\.\s?[a-z]{2,4}\b.*::\W*$"
        + @"|\bnapisy24\b|\bnapi\s?projekt\b|\bqnapi\b|\bnapisy\.(?:info|org)\b|\bgrupa?\s?hatak\b|\bhatak\.\s?pl\b"
        + @"|\bopen-?subtitles\.(?:org|com)\b|\bosdb\.link\b|\bwith open-subtitles\b"
        + @"|\bsubscene\.com\b|\baddic7ed\.com\b|\bpodnapisi\.net\b|\bsubdl\.com\b|\btvsubtitles\.net\b|\byts\.(?:mx|am|lt|ag|bz)\b"
        + @"|\bexsite\.pl\b|\brelease24\.pl\b|\bseriale-asd\.pl\b|\btorrentleech\.pl\b|\bvodeon\.pl\b|\bplayships\.eu\b|\bkod joinnow\b"
        + @"|\bsubedit\s+b\.\d|\bsubedit\.prv\.pl\b|\bspecjalnie dopasowane do twojej wersji filmu\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline);

    // Dropped only together with an advert in the same cue.
    private static readonly Regex Companion = new(
        @"^\W*(?:pobrano(?: z)?|z|movie info:.*|\d+:\d+:\d+:movie info:.*|napisy pobrane.*|odwiedź(?: nas)?"
        + @"|wspomóż nas i zostań członkiem vip|zareklamuj swój produkt lub firmę|pomóż innym wybrać najlepsze napisy"
        + @"|downloaded from|official yify movies site|nowa wizja napisów"
        + @"|free browser extension.*|watch any video online.*|do you want subtitles for any video|support us and become vip member"
        + @"|advertise your product or brand here|please rate this subtitle.*|help other users to choose the best subtitles)\W*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex Markup = new(@"<[^>\n]*>|\{[^}\n]*\}", RegexOptions.Compiled);

    public static bool IsUsedIn(string text) => Advert.IsMatch(text);

    /// <summary>Removes adverts from the text of one cue; empty when nothing else was in it.</summary>
    public static string Apply(string cue)
    {
        var lines = cue.Split('\n');
        var bare = lines.Select(l => Markup.Replace(l, string.Empty).Trim()).ToArray();
        if (!bare.Any(l => Advert.IsMatch(l)))
        {
            return cue;
        }

        return string.Join('\n', lines.Where((_, i) => bare[i].Length > 0 && !Advert.IsMatch(bare[i]) && !Companion.IsMatch(bare[i])));
    }
}
