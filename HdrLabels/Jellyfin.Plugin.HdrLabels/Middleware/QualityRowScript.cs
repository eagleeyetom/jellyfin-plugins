using System.Text.Json;
using Jellyfin.Plugin.HdrLabels.Services;

namespace Jellyfin.Plugin.HdrLabels.Middleware;

/// <summary>
/// The script that adds the quality row ("Quality: 22.8 Mb/s · Good") below the Video, Audio and
/// Subtitles rows of the web client's item details page. <see cref="WebScriptMiddleware"/> inlines
/// it into <c>index.html</c>, so it runs wherever the web client is loaded from the server
/// (browsers, webOS, Jellyfin Media Player). The Tizen app has its own copy of the web client and
/// never loads it.
/// </summary>
internal static class QualityRowScript
{
    /// <summary>
    /// Marks the script in <c>index.html</c>, so it is never inserted twice.
    /// </summary>
    internal const string Marker = "data-hdrlabels-quality";

    private const string TranslationsPlaceholder = "__HDRLABELS_TRANSLATIONS__";

    private static readonly Lazy<string> BuiltHtml = new(() => Template.Replace(
        TranslationsPlaceholder,
        JsonSerializer.Serialize(Translations.QualityRowTexts()),
        StringComparison.Ordinal));

    /// <summary>
    /// Gets the script element, with the quality row texts of every language inlined. The default
    /// JSON encoder escapes '&lt;' and non-ASCII characters, so the texts cannot end the script.
    /// </summary>
    internal static string Html => BuiltHtml.Value;

    private const string Template = """
        <script data-hdrlabels-quality>
        (function () {
            'use strict';

            var COLORS = { Great: '#4caf50', Good: '#9ccc65', Average: '#ffb300', Poor: '#ef5350' };
            var TEXTS = __HDRLABELS_TRANSLATIONS__;
            var CACHE_MS = 5 * 60 * 1000;
            var cache = {};
            var timer = null;

            function language() {
                return (document.documentElement.getAttribute('lang') || navigator.language || 'en').toLowerCase();
            }

            function texts() {
                var code = language();
                return TEXTS[code] || TEXTS[code.split('-')[0]] || TEXTS.en;
            }

            function itemIdFromUrl() {
                var match = /[?&]id=([0-9a-f]{32}|[0-9a-f-]{36})/i.exec(window.location.hash + '&' + window.location.search);
                return match ? match[1].replace(/-/g, '').toLowerCase() : null;
            }

            function fetchQuality(itemId) {
                var entry = cache[itemId];
                if (entry && Date.now() - entry.time < CACHE_MS) {
                    return entry.promise;
                }

                var promise = window.ApiClient.getJSON(window.ApiClient.getUrl('HdrLabels/Quality/' + itemId))
                    .catch(function () { return []; });
                cache[itemId] = { time: Date.now(), promise: promise };
                return promise;
            }

            function formatMbps(bitrate) {
                var value = bitrate / 1000000;
                try {
                    return value.toLocaleString(language(), { minimumFractionDigits: 1, maximumFractionDigits: 1 }) + ' ' + texts().UnitMbps;
                } catch (e) {
                    return value.toFixed(1) + ' ' + texts().UnitMbps;
                }
            }

            function removeRow(form) {
                var row = form && form.querySelector('.hdrLabelsQuality');
                if (row) {
                    row.parentNode.removeChild(row);
                }
            }

            function render(form, key, quality) {
                var row = form.querySelector('.hdrLabelsQuality');
                if (!quality || !quality.VideoBitrate) {
                    removeRow(form);
                    return;
                }

                if (!row) {
                    row = document.createElement('div');
                    row.className = 'selectContainer trackSelectionFieldContainer flex-shrink-zero hdrLabelsQuality';
                    var label = document.createElement('label');
                    label.className = 'selectLabel';
                    var value = document.createElement('div');
                    value.className = 'hdrLabelsQualityValue';
                    value.style.lineHeight = '1.75';
                    row.appendChild(label);
                    row.appendChild(value);
                    form.appendChild(row);
                }

                row.setAttribute('data-key', key);
                row.querySelector('.selectLabel').textContent = texts().QualityRowLabel;
                var valueElement = row.querySelector('.hdrLabelsQualityValue');
                valueElement.textContent = formatMbps(quality.VideoBitrate);
                if (quality.Rating) {
                    var rating = document.createElement('span');
                    rating.textContent = texts()['Rating' + quality.Rating] || quality.Rating;
                    rating.style.color = COLORS[quality.Rating] || 'inherit';
                    rating.style.fontWeight = '600';
                    valueElement.appendChild(document.createTextNode(' · '));
                    valueElement.appendChild(rating);
                }
            }

            function update() {
                timer = null;
                if (!window.ApiClient) {
                    return;
                }

                var page = document.querySelector('.itemDetailPage:not(.hide)');
                var form = page && page.querySelector('form.trackSelections');
                if (!form) {
                    return;
                }

                var videoContainer = form.querySelector('.selectVideoContainer');
                var itemId = itemIdFromUrl();
                if (!itemId || form.classList.contains('hide') || !videoContainer || videoContainer.classList.contains('hide')) {
                    removeRow(form);
                    return;
                }

                var sourceSelect = form.querySelector('.selectSource');
                var sourceId = sourceSelect && sourceSelect.value ? sourceSelect.value : '';
                var key = itemId + '|' + sourceId;
                var row = form.querySelector('.hdrLabelsQuality');
                if (row && row.getAttribute('data-key') === key) {
                    return;
                }

                fetchQuality(itemId).then(function (sources) {
                    // The page may have moved on while the request ran.
                    if (itemIdFromUrl() !== itemId || !document.body.contains(form)) {
                        return;
                    }

                    var currentSource = sourceSelect && sourceSelect.value ? sourceSelect.value : '';
                    if (currentSource !== sourceId) {
                        schedule();
                        return;
                    }

                    var list = sources || [];
                    var quality = list.filter(function (s) { return s.MediaSourceId === sourceId; })[0] || list[0];
                    render(form, key, quality);
                });
            }

            function schedule() {
                if (!timer) {
                    timer = setTimeout(update, 150);
                }
            }

            function start() {
                new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['class'] });
                document.addEventListener('change', schedule, true);
                window.addEventListener('hashchange', schedule);
                schedule();
            }

            if (document.body) {
                start();
            } else {
                document.addEventListener('DOMContentLoaded', start);
            }
        })();
        </script>
        """;
}
