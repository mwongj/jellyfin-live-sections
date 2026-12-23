using System.Globalization;
using Jellyfin.Plugin.LiveSections.Configuration;
using Jellyfin.Plugin.LiveSections.Services;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.LiveSections.Api;

public sealed record GroupInfo(string Name, int ChannelCount);

public sealed record ZoneInfo(string Id, string CurrentTime);

public sealed class PreviewRequest
{
    public SectionDefinition Section { get; set; } = new();

    public string TimeZoneId { get; set; } = string.Empty;

    /// <summary>Gets or sets the local time to preview, as yyyy-MM-ddTHH:mm in the chosen zone. Empty means now.</summary>
    public string At { get; set; } = string.Empty;
}

public sealed record PreviewCard(string Title, string Channel, string State, string? Start);

public sealed record PreviewResult(bool InsideHours, string At, IReadOnlyList<PreviewCard> Cards);

[ApiController]
[Route("LiveSections")]
[Authorize(Policy = Policies.RequiresElevation)]
public class LiveSectionsController(ChannelGroupResolver groups, SectionQueryService sections, TimeProvider clock) : ControllerBase
{
    private const string LocalFormat = "yyyy-MM-ddTHH:mm";

    [HttpGet("Groups")]
    public async Task<ActionResult<IEnumerable<GroupInfo>>> GetGroups(CancellationToken cancellationToken)
    {
        var found = await groups.GetGroupsAsync(cancellationToken).ConfigureAwait(false);
        return Ok(found.Select(g => new GroupInfo(g.Key, g.Count())).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Lists time zones with their current time. The first entry is the server's own.</summary>
    [HttpGet("TimeZones")]
    public ActionResult<IEnumerable<ZoneInfo>> GetTimeZones()
    {
        var now = clock.GetUtcNow();
        return Ok(TimeZoneInfo.GetSystemTimeZones()
            .OrderBy(z => z.Id, StringComparer.Ordinal)
            .Prepend(TimeZoneInfo.Local)
            .Select(z => new ZoneInfo(z.Id, TimeZoneInfo.ConvertTime(now, z).ToString("HH:mm", CultureInfo.InvariantCulture))));
    }

    [HttpPost("Preview")]
    public async Task<ActionResult<PreviewResult>> Preview([FromBody] PreviewRequest request, CancellationToken cancellationToken)
    {
        TimeZoneInfo zone;
        try
        {
            ConfigurationRules.ValidateSection(request.Section);
            zone = VisibilitySchedule.ResolveTimeZone(request.TimeZoneId);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }

        var at = clock.GetUtcNow();
        if (!string.IsNullOrEmpty(request.At))
        {
            if (!DateTime.TryParseExact(request.At, LocalFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            {
                return BadRequest("The preview time isn't valid.");
            }

            at = new DateTimeOffset(local, zone.GetUtcOffset(local));
        }

        var cards = await sections.PreviewAsync(request.Section, at.UtcDateTime, cancellationToken).ConfigureAwait(false);
        string Local(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, zone).ToString(LocalFormat, CultureInfo.InvariantCulture);
        return Ok(new PreviewResult(
            VisibilitySchedule.IsVisible(request.Section, at, zone),
            Local(at),
            cards.Select(c => new PreviewCard(
                c.Program?.Title ?? c.Channel.Name,
                c.Channel.Name,
                c.State.ToString(),
                c.Program is null ? null : Local(new DateTimeOffset(DateTime.SpecifyKind(c.Program.StartUtc, DateTimeKind.Utc))))).ToList()));
    }
}
