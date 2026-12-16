using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Jellyfin.Plugin.HdrLabels.Middleware;

/// <summary>
/// Puts the plugin's middleware in front of Jellyfin's own, so it sees finished responses:
/// <see cref="DisplayTitleMiddleware"/> the item JSON, <see cref="WebScriptMiddleware"/> the web
/// client's index.html.
/// </summary>
public class HdrLabelsStartupFilter : IStartupFilter
{
    /// <inheritdoc />
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.UseMiddleware<DisplayTitleMiddleware>();
            app.UseMiddleware<WebScriptMiddleware>();
            next(app);
        };
    }
}
