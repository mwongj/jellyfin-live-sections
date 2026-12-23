using System.Globalization;
using Jellyfin.Plugin.LiveSections.Configuration;

namespace Jellyfin.Plugin.LiveSections.Services;

public enum CardState
{
    Live,
    Upcoming,

    /// <summary>A channel with no guide data.</summary>
    ChannelOnly
}

public sealed record ChannelEntry(Guid Id, string Name, string? Number);

/// <param name="Id">The guide item, or null when Jellyfin has already dropped it.</param>
public sealed record ProgramEntry(Guid? Id, Guid ChannelId, string Title, DateTime StartUtc, DateTime EndUtc);

public sealed record SectionCard(ChannelEntry Channel, ProgramEntry? Program, CardState State);

/// <summary>Picks at most one card per channel. Free of Jellyfin types so it can be tested on its own.</summary>
public static class SectionSelector
{
    /// <param name="remembered">The last event seen live on a channel, for overruns that outlast the guide entry.</param>
    public static IReadOnlyList<SectionCard> Select(
        SectionDefinition section,
        IEnumerable<ChannelEntry> channels,
        IEnumerable<ProgramEntry> programs,
        DateTime nowUtc,
        Func<Guid, ProgramEntry?>? remembered = null)
    {
        var filter = TitleFilter.Create(section.ExcludeTitlePattern);
        var byChannel = programs.ToLookup(p => p.ChannelId);
        var cards = channels
            .DistinctBy(c => c.Id)
            .Select(c => section.Visibility == SectionVisibility.WhenEventsAir
                ? PickEvent(section, c, byChannel[c.Id].ToList(), filter, nowUtc, remembered)
                : PickLinear(section, c, byChannel[c.Id].ToList(), filter, nowUtc))
            .OfType<SectionCard>();

        if (section.Visibility == SectionVisibility.WhenEventsAir)
        {
            cards = cards
                .OrderBy(c => c.State)
                .ThenBy(c => c.Program?.StartUtc ?? DateTime.MaxValue)
                .ThenBy(c => ChannelNumber(c.Channel));
        }
        else
        {
            cards = cards.OrderBy(c => ChannelNumber(c.Channel));
        }

        return ((IOrderedEnumerable<SectionCard>)cards)
            .ThenBy(c => c.Channel.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Channel.Id)
            .ToList();
    }

    private static SectionCard? PickLinear(
        SectionDefinition section, ChannelEntry channel, List<ProgramEntry> programs, TitleFilter filter, DateTime nowUtc)
    {
        var airing = Airing(programs, nowUtc).FirstOrDefault(p => !filter.Excludes(p.Title));
        return airing is not null
            ? new SectionCard(channel, airing, CardState.Live)
            : WithoutGuide(section, channel, programs);
    }

    private static SectionCard? PickEvent(
        SectionDefinition section,
        ChannelEntry channel,
        List<ProgramEntry> programs,
        TitleFilter filter,
        DateTime nowUtc,
        Func<Guid, ProgramEntry?>? remembered)
    {
        var airing = Airing(programs, nowUtc).ToList();
        if (airing.FirstOrDefault(p => !filter.Excludes(p.Title)) is { } live)
        {
            return new SectionCard(channel, live, CardState.Live);
        }

        // Filler airing now is the guide saying the event is over, so only a gap counts as an overrun.
        if (section.Overrun == OverrunMode.KeepUntilChannelRemoved && airing.Count == 0)
        {
            var ended = programs.Where(p => p.EndUtc <= nowUtc).ToList();
            if (remembered?.Invoke(channel.Id) is { } last && last.EndUtc <= nowUtc && programs.All(p => p.Id != last.Id))
            {
                ended.Add(last with { Id = null });
            }

            if (ended.MaxBy(p => p.EndUtc) is { } latest && !filter.Excludes(latest.Title))
            {
                return new SectionCard(channel, latest, CardState.Live);
            }
        }

        var next = programs
            .Where(p => p.StartUtc > nowUtc && p.StartUtc <= nowUtc.AddMinutes(section.StartingSoonMinutes) && !filter.Excludes(p.Title))
            .MinBy(p => p.StartUtc);
        return next is not null
            ? new SectionCard(channel, next, CardState.Upcoming)
            : WithoutGuide(section, channel, programs);
    }

    private static IEnumerable<ProgramEntry> Airing(List<ProgramEntry> programs, DateTime nowUtc) =>
        programs.Where(p => p.StartUtc <= nowUtc && p.EndUtc > nowUtc).OrderByDescending(p => p.StartUtc);

    private static SectionCard? WithoutGuide(SectionDefinition section, ChannelEntry channel, List<ProgramEntry> programs) =>
        programs.Count == 0 && section.IncludeChannelsWithoutGuide
            ? new SectionCard(channel, null, CardState.ChannelOnly)
            : null;

    private static double ChannelNumber(ChannelEntry channel) =>
        double.TryParse(channel.Number, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : double.MaxValue;
}
