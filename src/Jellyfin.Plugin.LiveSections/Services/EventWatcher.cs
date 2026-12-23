using Jellyfin.Plugin.LiveSections.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LiveSections.Services;

/// <summary>Loads event sections now and then, so an event is remembered even if nobody opened Home during it.</summary>
public sealed class EventWatcher(SectionQueryService sections, ILogger<EventWatcher> logger) : BackgroundService
{
    private static readonly TimeSpan _interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            foreach (var section in Plugin.Instance?.Configuration.Sections ?? [])
            {
                if (!section.Enabled
                    || section.Visibility != SectionVisibility.WhenEventsAir
                    || section.Overrun != OverrunMode.KeepUntilChannelRemoved)
                {
                    continue;
                }

                try
                {
                    await sections.GetCardsAsync(section, stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Couldn't check section {Name}", section.Name);
                }
            }
        }
    }
}
