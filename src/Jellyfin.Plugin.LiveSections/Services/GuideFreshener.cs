using System.Globalization;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.LiveTv;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LiveSections.Services;

/// <summary>
/// Makes every guide refresh read the current guide. Jellyfin reloads the playlist each time but reuses its copy
/// of an XMLTV guide for an hour, so a newly published event would have a channel and no program until then.
/// </summary>
public sealed class GuideFreshener(ITaskManager tasks, IConfigurationManager configuration, ILogger<GuideFreshener> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        tasks.TaskExecuting += OnTaskExecuting;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        tasks.TaskExecuting -= OnTaskExecuting;
        return Task.CompletedTask;
    }

    private void OnTaskExecuting(object? sender, Jellyfin.Data.Events.GenericEventArgs<IScheduledTaskWorker> e)
    {
        if (e.Argument.ScheduledTask.Key != "RefreshGuide" || Plugin.Instance?.Configuration.AlwaysDownloadGuide != true)
        {
            return;
        }

        try
        {
            foreach (var provider in configuration.GetConfiguration<LiveTvOptions>("livetv").ListingProviders)
            {
                if (!Guid.TryParseExact(provider.Id, "N", out var id))
                {
                    continue;
                }

                // Aged rather than deleted: Jellyfin falls back to this copy when the download fails.
                var copy = Path.Combine(configuration.CommonApplicationPaths.CachePath, "xmltv", id.ToString("N", CultureInfo.InvariantCulture) + ".xml");
                if (File.Exists(copy))
                {
                    File.SetLastWriteTimeUtc(copy, DateTime.UtcNow.AddDays(-1));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Couldn't expire Jellyfin's copy of the guide, so new events may appear late");
        }
    }
}
