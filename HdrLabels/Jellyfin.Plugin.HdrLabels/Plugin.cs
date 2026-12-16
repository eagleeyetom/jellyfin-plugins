using Jellyfin.Plugin.HdrLabels.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.HdrLabels;

/// <summary>
/// HDR Labels plugin. The work is done by <see cref="Middleware.DisplayTitleMiddleware"/>,
/// registered in <see cref="PluginServiceRegistrator"/>.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>
    /// Unique plugin identifier.
    /// </summary>
    public static readonly Guid PluginId = new("991424e1-9333-49c2-9eae-afb1a96e4287");

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">Application paths.</param>
    /// <param name="xmlSerializer">XML serializer.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>
    /// Gets the running plugin instance, or null before Jellyfin has created it.
    /// </summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => "HDR Labels";

    /// <inheritdoc />
    public override string Description =>
        "Names every HDR format of a video in its stream title (for example \"4K HEVC · Dolby Vision 8.1 · HDR10+ · HDR10\"), on all clients.";

    /// <inheritdoc />
    public override Guid Id => PluginId;

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        return
        [
            new PluginPageInfo
            {
                Name = "HdrLabels",
                DisplayName = "HDR Labels",
                EmbeddedResourcePath = GetType().Namespace + ".Configuration.configPage.html"
            }
        ];
    }
}
