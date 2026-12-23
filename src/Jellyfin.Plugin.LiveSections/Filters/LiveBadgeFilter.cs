using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.LiveSections.Services;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LiveSections.Filters;

/// <summary>
/// Adds a LIVE label to what Moonbase, Moonfin's server plugin, tells the apps to draw on cards. Moonbase's own
/// label rules can't tell what is on now. Without Moonbase there is no such request and this does nothing.
/// </summary>
public sealed class LiveBadgeFilter(SectionQueryService sections, IUserManager users, ILogger<LiveBadgeFilter> logger) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next().ConfigureAwait(false);
        if (context.ActionDescriptor is not ControllerActionDescriptor { ControllerName: "PosterBadges", ActionName: "GetItemBadges" }
            || executed.Result is not OkObjectResult { Value: { } answer } result
            || Plugin.Instance?.Configuration is not { } configuration
            || !configuration.Sections.Any(s => s.Enabled && s.ShowLiveBadge)
            || !Guid.TryParse(context.HttpContext.User.FindFirstValue("Jellyfin-UserId"), out var userId)
            || userId == Guid.Empty
            || users.GetUserById(userId) is not { } user)
        {
            return;
        }

        try
        {
            var live = await sections.GetLiveItemIdsAsync(
                configuration.Sections,
                VisibilitySchedule.ResolveTimeZone(configuration.TimeZoneId),
                user,
                context.HttpContext.RequestAborted).ConfigureAwait(false);
            if (JsonSerializer.SerializeToNode(answer, answer.GetType()) is JsonObject json)
            {
                var ids = context.ActionArguments.TryGetValue("ids", out var value) ? value as string : null;
                LiveBadges.Add(json, ids, live);
                result.Value = json;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Moonbase's own answer still stands.
            logger.LogError(ex, "Couldn't add the live labels");
        }
    }
}
