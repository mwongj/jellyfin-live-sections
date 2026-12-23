using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.LiveSections.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Gets or sets the zone section hours are read in. Empty means the server's own zone.</summary>
    public string TimeZoneId { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether each guide refresh downloads the guide again.</summary>
    public bool AlwaysDownloadGuide { get; set; } = true;

    public SectionDefinition[] Sections { get; set; } = [];

    /// <summary>Gets or sets collections of removed sections that still have to be deleted. Owned by the server.</summary>
    public Guid[] PendingCollectionDeletes { get; set; } = [];
}
