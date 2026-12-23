using System.Collections.Concurrent;

namespace Jellyfin.Plugin.LiveSections.Services;

/// <summary>
/// Remembers the last event seen live on each channel. Jellyfin deletes a program at the first guide
/// refresh more than an hour after it ends, which would otherwise drop a long overtime from its row.
/// </summary>
public sealed class EventMemory
{
    private readonly ConcurrentDictionary<Guid, ProgramEntry> _lastLive = new();

    public ProgramEntry? Get(Guid channelId) => _lastLive.GetValueOrDefault(channelId);

    public void Remember(IEnumerable<SectionCard> cards, DateTime nowUtc)
    {
        foreach (var card in cards)
        {
            if (card.State == CardState.Live && card.Program is { Id: not null } program && program.EndUtc > nowUtc)
            {
                _lastLive[card.Channel.Id] = program;
            }
        }
    }

    public void Forget(Func<Guid, bool> channelExists)
    {
        foreach (var id in _lastLive.Keys.Where(id => !channelExists(id)))
        {
            _lastLive.TryRemove(id, out _);
        }
    }
}
