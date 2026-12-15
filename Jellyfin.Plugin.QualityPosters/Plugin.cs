using System.Globalization;
using Jellyfin.Plugin.QualityPosters.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.QualityPosters;

/// <summary>Quality Posters: generates posters with logo, ratings and the file's real video/audio quality.</summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public override string Name => "Quality Posters";

    public override Guid Id => Guid.Parse("0592ef6d-90c1-4a84-a34d-1850740bcc45");

    public override string Description => "Clean posters with the movie's logo, IMDb/Letterboxd ratings and the file's resolution, HDR and audio.";

    public static Plugin? Instance { get; private set; }

    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new PluginPageInfo
        {
            Name = Name,
            EmbeddedResourcePath = string.Format(CultureInfo.InvariantCulture, "{0}.Configuration.configPage.html", GetType().Namespace),
        },
    ];
}
