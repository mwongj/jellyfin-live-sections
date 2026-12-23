using System.Text.RegularExpressions;
using Jellyfin.Plugin.LiveSections.Services;

namespace Jellyfin.Plugin.LiveSections.Configuration;

/// <summary>Validates incoming settings and protects the fields only the server may set.</summary>
public static class ConfigurationRules
{
    public const int MaxStartingSoonMinutes = 24 * 60;

    /// <summary>Throws <see cref="ArgumentException"/>, which Jellyfin answers with a 400, when settings are unusable.</summary>
    public static void Validate(PluginConfiguration configuration)
    {
        VisibilitySchedule.ResolveTimeZone(configuration.TimeZoneId);
        if (configuration.Sections.Select(s => s.Id).Distinct().Count() != configuration.Sections.Length)
        {
            throw new ArgumentException("Two sections share the same ID.");
        }

        foreach (var section in configuration.Sections)
        {
            ValidateSection(section);
        }
    }

    public static void ValidateSection(SectionDefinition section)
    {
        if (section.Id == Guid.Empty)
        {
            throw new ArgumentException("A section has no ID.");
        }

        if (string.IsNullOrWhiteSpace(section.Name))
        {
            throw new ArgumentException("Every section needs a name.");
        }

        if (section.Groups.All(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException($"\"{section.Name}\" needs at least one channel group.");
        }

        if (section.StartingSoonMinutes is < 0 or > MaxStartingSoonMinutes)
        {
            throw new ArgumentException($"\"{section.Name}\": starting-soon minutes must be from 0 to {MaxStartingSoonMinutes}.");
        }

        try
        {
            _ = TitleFilter.Create(section.ExcludeTitlePattern);
        }
        catch (RegexParseException ex)
        {
            throw new ArgumentException($"\"{section.Name}\": the title pattern isn't valid. {ex.Message}", ex);
        }

        if (section.Visibility != SectionVisibility.DuringHours)
        {
            return;
        }

        if (section.Hours.Length == 0)
        {
            throw new ArgumentException($"\"{section.Name}\" needs at least one time range.");
        }

        foreach (var range in section.Hours)
        {
            if (!VisibilitySchedule.TryParseTime(range.Start, out var start) || !VisibilitySchedule.TryParseTime(range.End, out var end))
            {
                throw new ArgumentException($"\"{section.Name}\": times must look like 18:30.");
            }

            if (start == end)
            {
                throw new ArgumentException($"\"{section.Name}\": a range can't start and end at the same time. Use Always for all day.");
            }

            if (range.Days.Length == 0)
            {
                throw new ArgumentException($"\"{section.Name}\": every time range needs at least one day.");
            }
        }
    }

    /// <summary>Carries collection IDs over from the saved settings and queues removed sections' collections for deletion.</summary>
    public static void CarryOverServerFields(PluginConfiguration current, PluginConfiguration incoming)
    {
        var known = current.Sections.ToDictionary(s => s.Id, s => s.CollectionId);
        foreach (var section in incoming.Sections)
        {
            section.CollectionId = known.GetValueOrDefault(section.Id);
        }

        var kept = incoming.Sections.Select(s => s.Id).ToHashSet();
        incoming.PendingCollectionDeletes = current.PendingCollectionDeletes
            .Concat(current.Sections.Where(s => !kept.Contains(s.Id) && s.CollectionId != Guid.Empty).Select(s => s.CollectionId))
            .Distinct()
            .ToArray();
    }
}
