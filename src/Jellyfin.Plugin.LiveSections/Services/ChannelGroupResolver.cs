using MediaBrowser.Controller.LiveTv;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LiveSections.Services;

/// <summary>
/// Maps M3U groups to channels. Jellyfin reads group-title but doesn't save it on the channel, so this
/// asks the tuners, whose channel list Jellyfin caches and renews on every guide refresh.
/// </summary>
public sealed class ChannelGroupResolver(ITunerHostManager tuners, ILogger<ChannelGroupResolver> logger)
{
    /// <summary>Gets channel external IDs by group name.</summary>
    public async Task<ILookup<string, string>> GetGroupsAsync(CancellationToken cancellationToken)
    {
        var pairs = new List<(string Group, string ExternalId)>();
        foreach (var tuner in tuners.TunerHosts)
        {
            try
            {
                var channels = await tuner.GetChannels(true, cancellationToken).ConfigureAwait(false);
                pairs.AddRange(channels
                    .Where(c => !string.IsNullOrWhiteSpace(c.ChannelGroup))
                    .Select(c => (c.ChannelGroup.Trim(), c.Id)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Couldn't read the channels of tuner type {Type}", tuner.Type);
            }
        }

        return pairs.Distinct().ToLookup(p => p.Group, p => p.ExternalId, StringComparer.OrdinalIgnoreCase);
    }
}
