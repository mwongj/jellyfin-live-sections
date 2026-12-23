using Jellyfin.Plugin.LiveSections.Configuration;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Plugins;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LiveSections.Services;

/// <summary>Keeps one empty collection per section. Clients pin it as a home row, and the filter supplies its contents.</summary>
public sealed class SectionCollectionManager(
    ICollectionManager collections,
    ILibraryManager library,
    IHostApplicationLifetime lifetime,
    ILogger<SectionCollectionManager> logger) : IHostedService, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenRegistration _started;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationChanged += OnConfigurationChanged;
        }

        _started = lifetime.ApplicationStarted.Register(() => _ = ReconcileAsync());
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationChanged -= OnConfigurationChanged;
        }

        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _started.Dispose();
        _gate.Dispose();
    }

    /// <summary>
    /// The folder name, and so the collection's ID, depends only on the section. That keeps it from landing on
    /// another collection of the same name, and gives a recreated collection its old ID, so pinned rows still work.
    /// </summary>
    private static string InternalName(SectionDefinition section) => $"Live Sections {section.Id:N}";

    private void OnConfigurationChanged(object? sender, BasePluginConfiguration configuration) => _ = ReconcileAsync();

    private async Task ReconcileAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Plugin.Instance is not { } plugin)
            {
                return;
            }

            var configuration = plugin.Configuration;
            foreach (var id in configuration.PendingCollectionDeletes)
            {
                if (library.GetItemById(id) is BoxSet old)
                {
                    library.DeleteItem(old, new DeleteOptions { DeleteFileLocation = true }, true);
                }
            }

            foreach (var section in configuration.Sections)
            {
                section.CollectionId = await EnsureCollectionAsync(section).ConfigureAwait(false);
            }

            configuration.PendingCollectionDeletes = [];

            // A save that arrived meanwhile swapped the configuration and queued its own run, which finishes the job.
            if (ReferenceEquals(configuration, plugin.Configuration))
            {
                plugin.SaveConfiguration();
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't update the section collections");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Guid> EnsureCollectionAsync(SectionDefinition section)
    {
        if (section.CollectionId == Guid.Empty || library.GetItemById(section.CollectionId) is not BoxSet collection)
        {
            collection = await collections.CreateCollectionAsync(new CollectionCreationOptions
            {
                Name = InternalName(section),
                IsLocked = true
            }).ConfigureAwait(false);
            logger.LogInformation("Created the collection for section {Name}", section.Name);
        }

        if (!string.Equals(collection.Name, section.Name, StringComparison.Ordinal))
        {
            collection.Name = section.Name;
            collection.IsLocked = true;
            await collection.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, CancellationToken.None).ConfigureAwait(false);
        }

        return collection.Id;
    }
}
