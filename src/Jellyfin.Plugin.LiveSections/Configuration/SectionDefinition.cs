namespace Jellyfin.Plugin.LiveSections.Configuration;

/// <summary>When a section's row is allowed to show.</summary>
public enum SectionVisibility
{
    /// <summary>Only while an event is live or starting soon.</summary>
    WhenEventsAir,

    /// <summary>All day, showing what is on now on each channel.</summary>
    Always,

    /// <summary>Like <see cref="Always"/>, but only inside the chosen hours.</summary>
    DuringHours
}

/// <summary>What happens when an event runs past its guide end time.</summary>
public enum OverrunMode
{
    /// <summary>Keep the card for as long as the channel exists.</summary>
    KeepUntilChannelRemoved,

    /// <summary>Drop the card at the guide end time.</summary>
    FollowGuide
}

/// <summary>A daily time range. An end at or before the start runs past midnight.</summary>
public class HoursRange
{
    /// <summary>Gets or sets the start, as HH:mm.</summary>
    public string Start { get; set; } = string.Empty;

    /// <summary>Gets or sets the end, as HH:mm.</summary>
    public string End { get; set; } = string.Empty;

    /// <summary>Gets or sets the days the range starts on.</summary>
    public DayOfWeek[] Days { get; set; } = [];
}

/// <summary>One home row.</summary>
public class SectionDefinition
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the M3U group titles the section draws from.</summary>
    public string[] Groups { get; set; } = [];

    public SectionVisibility Visibility { get; set; }

    public int StartingSoonMinutes { get; set; } = 30;

    public OverrunMode Overrun { get; set; }

    public bool IncludeChannelsWithoutGuide { get; set; }

    /// <summary>Gets or sets a value indicating whether Moonfin marks programs that are on now. Needs Moonbase.</summary>
    public bool ShowLiveBadge { get; set; } = true;

    /// <summary>Gets or sets a regular expression for program titles to ignore.</summary>
    public string ExcludeTitlePattern { get; set; } = string.Empty;

    public HoursRange[] Hours { get; set; } = [];

    /// <summary>Gets or sets the backing collection. Owned by the server; values sent by a client are ignored.</summary>
    public Guid CollectionId { get; set; }
}
