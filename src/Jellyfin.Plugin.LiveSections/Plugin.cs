using Jellyfin.Plugin.LiveSections.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.LiveSections;

public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "Live Sections";

    public override string Description => "Live TV home rows built from channel groups, shown only when they have something on.";

    public override Guid Id => new("4b0d5b57-0b7c-4c56-9d0e-6f7f2f0c9a31");

    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        var incoming = (PluginConfiguration)configuration;
        ConfigurationRules.Validate(incoming);
        ConfigurationRules.CarryOverServerFields(Configuration, incoming);
        base.UpdateConfiguration(incoming);
    }

    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new PluginPageInfo
        {
            Name = "LiveSections",
            DisplayName = "Live Sections",
            EmbeddedResourcePath = $"{GetType().Namespace}.Configuration.configPage.html",
            EnableInMainMenu = true,
            MenuIcon = "live_tv"
        }
    ];
}
