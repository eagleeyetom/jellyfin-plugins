using System.Collections.Frozen;
using System.Reflection;
using System.Text.Json;

namespace Jellyfin.Plugin.HdrLabels.Services;

/// <summary>
/// The plugin's texts in every language it has, read from the embedded Localization/*.json files.
/// Each file has the same keys as en.json; a missing key falls back to English.
/// </summary>
internal static class Translations
{
    /// <summary>
    /// The language used for keys and languages that have no translation.
    /// </summary>
    internal const string FallbackLanguage = "en";

    /// <summary>
    /// The keys the web client's quality row needs; only these go into the page script.
    /// </summary>
    internal static readonly IReadOnlyList<string> QualityRowKeys =
        ["QualityRowLabel", "RatingGreat", "RatingGood", "RatingAverage", "RatingPoor", "UnitMbps"];

    private static readonly Lazy<FrozenDictionary<string, FrozenDictionary<string, string>>> All = new(Load);

    /// <summary>
    /// Gets the languages there are translations for.
    /// </summary>
    internal static IEnumerable<string> Languages => All.Value.Keys;

    /// <summary>
    /// Returns every text in <paramref name="language"/> ("pl", "pl-PL", "pt-BR", ...), with English
    /// for anything not translated.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> For(string? language)
    {
        var all = All.Value;
        var english = all[FallbackLanguage];
        if (ResolveLanguage(language) is not { } resolved || resolved == FallbackLanguage)
        {
            return english;
        }

        var translated = all[resolved];
        return english.ToDictionary(kv => kv.Key, kv => translated.GetValueOrDefault(kv.Key, kv.Value));
    }

    /// <summary>
    /// The quality row texts of every language, keyed by language: the page script picks one
    /// itself, because it runs before anyone has logged in.
    /// </summary>
    internal static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> QualityRowTexts()
    {
        return All.Value.Keys.ToDictionary(
            language => language,
            language =>
            {
                var texts = For(language);
                return (IReadOnlyDictionary<string, string>)QualityRowKeys.ToDictionary(key => key, key => texts[key]);
            });
    }

    /// <summary>
    /// The translated language for a code such as "pl-PL": the exact code, then its first part.
    /// Null when there is none.
    /// </summary>
    internal static string? ResolveLanguage(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return null;
        }

        var code = language.Trim().ToLowerInvariant().Replace('_', '-');
        var all = All.Value;
        if (all.ContainsKey(code))
        {
            return code;
        }

        var dash = code.IndexOf('-', StringComparison.Ordinal);
        return dash > 0 && all.ContainsKey(code[..dash]) ? code[..dash] : null;
    }

    private static FrozenDictionary<string, FrozenDictionary<string, string>> Load()
    {
        var assembly = typeof(Translations).Assembly;
        const string Prefix = "Jellyfin.Plugin.HdrLabels.Localization.";
        var result = new Dictionary<string, FrozenDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.Ordinal))
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(name)!;
            var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
            var language = name[Prefix.Length..^".json".Length].ToLowerInvariant();
            result[language] = texts.ToFrozenDictionary(StringComparer.Ordinal);
        }

        return result.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
