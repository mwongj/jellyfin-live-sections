using System.Collections.Concurrent;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.LiveSections.Configuration;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;

namespace Jellyfin.Plugin.LiveSections.Services;

/// <summary>Turns a section into the items a client sees.</summary>
public sealed class SectionQueryService(
    ILibraryManager library,
    IDtoService dtoService,
    ChannelGroupResolver groups,
    EventMemory memory,
    TimeProvider clock)
{
    private static readonly TimeSpan _cacheTime = TimeSpan.FromSeconds(15);
    private readonly ConcurrentDictionary<SectionDefinition, (DateTimeOffset At, Lazy<Task<IReadOnlyList<SectionCard>>> Cards)> _cache = new(ReferenceEqualityComparer.Instance);

    /// <summary>Gets a page of a section as one user may see it. A null user is an API key, which sees everything.</summary>
    public async Task<QueryResult<BaseItemDto>> GetItemsAsync(
        SectionDefinition section, TimeZoneInfo zone, User? user, DtoOptions options, int? startIndex, int? limit, CancellationToken cancellationToken)
    {
        var visible = await GetVisibleAsync(section, zone, user, cancellationToken).ConfigureAwait(false);
        var page = visible.Skip(startIndex ?? 0);
        if (limit is > 0)
        {
            page = page.Take(limit.Value);
        }

        var items = page.Select(v => ToDto(v.Card, v.Item, options, user)).ToArray();
        return new QueryResult<BaseItemDto>(startIndex, visible.Count, items);
    }

    /// <summary>Gets the items that sections show a user as on now, by the IDs their cards carry.</summary>
    public async Task<IReadOnlySet<Guid>> GetLiveItemIdsAsync(
        IEnumerable<SectionDefinition> all, TimeZoneInfo zone, User user, CancellationToken cancellationToken)
    {
        var ids = new HashSet<Guid>();
        foreach (var section in all.Where(s => s.ShowLiveBadge))
        {
            var visible = await GetVisibleAsync(section, zone, user, cancellationToken).ConfigureAwait(false);
            ids.UnionWith(visible.Where(v => v.Card.State == CardState.Live).Select(v => v.Item.Id));
        }

        return ids;
    }

    /// <summary>Gets a section's cards as one user may see them, each with the item that represents it.</summary>
    private async Task<List<(SectionCard Card, BaseItem Item)>> GetVisibleAsync(
        SectionDefinition section, TimeZoneInfo zone, User? user, CancellationToken cancellationToken)
    {
        if (!section.Enabled
            || (user is not null && !user.HasPermission(PermissionKind.EnableLiveTvAccess))
            || !VisibilitySchedule.IsVisible(section, clock.GetUtcNow(), zone))
        {
            return [];
        }

        var visible = new List<(SectionCard Card, BaseItem Item)>();
        foreach (var card in await GetCardsAsync(section, cancellationToken).ConfigureAwait(false))
        {
            if (library.GetItemById(card.Channel.Id) is not LiveTvChannel channel || (user is not null && !channel.IsVisible(user)))
            {
                continue;
            }

            var program = card.Program?.Id is { } id ? library.GetItemById(id) as LiveTvProgram : null;
            if (program is not null && user is not null && !program.IsVisible(user))
            {
                continue;
            }

            // A program without artwork shows as its channel, which usually has some, under the program's title.
            visible.Add((card, program is not null && HasArtwork(program) ? program : channel));
        }

        return visible;
    }

    /// <summary>Gets a section's cards right now, before hours and user permissions, shared between callers for a few seconds.</summary>
    public async Task<IReadOnlyList<SectionCard>> GetCardsAsync(SectionDefinition section, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        foreach (var stale in _cache.Where(e => now - e.Value.At >= _cacheTime))
        {
            _cache.TryRemove(stale);
        }

        // The load is shared, so one caller hanging up must not cancel it for the others.
        var entry = _cache.GetOrAdd(section, s => (now, new(() => LoadCurrentAsync(s, now.UtcDateTime))));
        try
        {
            return await entry.Cards.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch when (entry.Cards.Value.IsFaulted)
        {
            _cache.TryRemove(new(section, entry));
            throw;
        }
    }

    /// <summary>Gets what a section would show at a given moment, going by the guide alone.</summary>
    public Task<IReadOnlyList<SectionCard>> PreviewAsync(SectionDefinition section, DateTime atUtc, CancellationToken cancellationToken) =>
        LoadAsync(section, atUtc, null, cancellationToken);

    private async Task<IReadOnlyList<SectionCard>> LoadCurrentAsync(SectionDefinition section, DateTime nowUtc)
    {
        var cards = await LoadAsync(section, nowUtc, memory.Get, CancellationToken.None).ConfigureAwait(false);
        if (section.Visibility == SectionVisibility.WhenEventsAir)
        {
            memory.Remember(cards, nowUtc);
            memory.Forget(id => library.GetItemById(id) is not null);
        }

        return cards;
    }

    private async Task<IReadOnlyList<SectionCard>> LoadAsync(
        SectionDefinition section, DateTime nowUtc, Func<Guid, ProgramEntry?>? remembered, CancellationToken cancellationToken)
    {
        var byGroup = await groups.GetGroupsAsync(cancellationToken).ConfigureAwait(false);
        var wanted = section.Groups.SelectMany(g => byGroup[g.Trim()]).ToHashSet(StringComparer.Ordinal);
        if (wanted.Count == 0)
        {
            return [];
        }

        var channels = library.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.LiveTvChannel],
                DtoOptions = DtoOptions.StoredColumnsOnly
            })
            .OfType<LiveTvChannel>()
            .Where(c => c.ExternalId is not null && wanted.Contains(c.ExternalId))
            .Select(c => new ChannelEntry(c.Id, c.Name, c.Number))
            .ToList();
        if (channels.Count == 0)
        {
            return [];
        }

        // Every stored program is read, because "no guide data" and "event ended" both depend on the whole channel.
        var programs = library.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.LiveTvProgram],
                ChannelIds = channels.Select(c => c.Id).ToArray(),
                DtoOptions = DtoOptions.StoredColumnsOnly
            })
            .OfType<LiveTvProgram>()
            .Where(p => p.EndDate.HasValue)
            .Select(p => new ProgramEntry(p.Id, p.ChannelId, p.Name, p.StartDate, p.EndDate!.Value));

        return SectionSelector.Select(section, channels, programs, nowUtc, remembered);
    }

    private static bool HasArtwork(BaseItem item) =>
        item.HasImage(ImageType.Primary, 0) || item.HasImage(ImageType.Thumb, 0) || item.HasImage(ImageType.Backdrop, 0);

    private BaseItemDto ToDto(SectionCard card, BaseItem item, DtoOptions options, User? user)
    {
        var dto = dtoService.GetBaseItemDto(item, options, user);
        if (card.Program is not null)
        {
            dto.Name = card.State == CardState.Upcoming ? $"Upcoming: {card.Program.Title}" : card.Program.Title;
        }

        return dto;
    }
}
