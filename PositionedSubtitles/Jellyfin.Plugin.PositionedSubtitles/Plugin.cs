using System;
using System.Collections.Generic;
using System.IO;
using Jellyfin.Plugin.PositionedSubtitles.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.PositionedSubtitles;

/// <summary>
/// Styles subtitles per user while they are served: positioned SRT tracks become styled ASS,
/// white ASS tracks are recoloured, and the subtitle cache indices are kept consistent.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        UserStyles = new UserStyleStore(Path.Combine(applicationPaths.PluginConfigurationsPath, UserStyleStore.FileName));
        if (Configuration.UserStyles.Count > 0)
        {
            // v2.1 kept the styles in the XML configuration; an existing styles file wins.
            if (!UserStyles.Exists)
            {
                UserStyles.Save(Configuration.UserStyles);
            }

            Configuration.UserStyles.Clear();
            SaveConfiguration();
        }
    }

    public static Plugin? Instance { get; private set; }

    /// <summary>Per-user styles, stored in their own file.</summary>
    public UserStyleStore UserStyles { get; }

    public override string Name => "Positioned Subtitles";

    public override Guid Id => Guid.Parse("2f8a634e-fa86-4c06-bfa1-a50c1c53908a");

    public override string Description =>
        "Per-user subtitle styles and SRT positioning for web and TV clients, styled on the fly without writing files.";

    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        // A settings page cached from v2.1 still sends the styles inside the configuration.
        if (configuration is PluginConfiguration config && config.UserStyles.Count > 0)
        {
            UserStyles.Save(config.UserStyles);
            config.UserStyles.Clear();
        }

        base.UpdateConfiguration(configuration);
    }

    public IEnumerable<PluginPageInfo> GetPages()
    {
        return new[]
        {
            new PluginPageInfo
            {
                Name = Name,
                EmbeddedResourcePath = GetType().Namespace + ".Configuration.configPage.html"
            }
        };
    }
}
