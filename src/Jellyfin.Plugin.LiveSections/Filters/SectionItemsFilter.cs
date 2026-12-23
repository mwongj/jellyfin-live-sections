using System.Collections;
using System.Security.Claims;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.LiveSections.Services;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LiveSections.Filters;

/// <summary>Answers "what's in this collection" for section collections. Every other request passes through untouched.</summary>
public sealed class SectionItemsFilter(
    SectionQueryService sections,
    IUserManager users,
    ILogger<SectionItemsFilter> logger) : IAsyncActionFilter
{
    private const string UserIdClaim = "Jellyfin-UserId";
    private const string ApiKeyClaim = "Jellyfin-IsApiKey";
    private const string AdministratorRole = "Administrator";

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (Plugin.Instance?.Configuration is not { } configuration
            || context.ActionDescriptor is not ControllerActionDescriptor { ControllerName: "Items", ActionName: "GetItems" or "GetItemsByUserIdLegacy" }
            || Argument<Guid?>(context, "parentId") is not { } parentId
            || parentId == Guid.Empty
            || Array.Find(configuration.Sections, s => s.CollectionId == parentId) is not { } section
            || !IsPlainListing(context)
            || !TryGetUser(context, out var user))
        {
            await next().ConfigureAwait(false);
            return;
        }

        var startIndex = Argument<int?>(context, "startIndex");
        QueryResult<BaseItemDto> result;
        try
        {
            result = await sections.GetItemsAsync(
                section,
                VisibilitySchedule.ResolveTimeZone(configuration.TimeZoneId),
                user,
                CreateDtoOptions(context),
                startIndex,
                Argument<int?>(context, "limit"),
                context.HttpContext.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Couldn't load section {Name}", section.Name);
            result = new QueryResult<BaseItemDto>(startIndex, 0, []);
        }

        context.Result = new OkObjectResult(result);
    }

    /// <summary>Searches, ID lookups and narrowed queries aren't asking for the row, so Jellyfin answers those.</summary>
    private static bool IsPlainListing(ActionExecutingContext context)
    {
        var types = Argument<BaseItemKind[]>(context, "includeItemTypes") ?? [];
        return string.IsNullOrWhiteSpace(Argument<string>(context, "searchTerm"))
            && IsEmpty(context, "ids")
            && IsEmpty(context, "filters")
            && (types.Length == 0 || types.Any(t => t is BaseItemKind.LiveTvProgram or BaseItemKind.LiveTvChannel or BaseItemKind.Program or BaseItemKind.TvChannel));
    }

    /// <summary>Applies Jellyfin's own rule: only administrators may ask on another user's behalf.</summary>
    private bool TryGetUser(ActionExecutingContext context, out User? user)
    {
        user = null;
        var principal = context.HttpContext.User;
        Guid.TryParse(principal.FindFirstValue(UserIdClaim), out var caller);
        var requested = Argument<Guid?>(context, "userId") is { } id && id != Guid.Empty ? id : caller;
        if (requested != caller && !principal.IsInRole(AdministratorRole))
        {
            return false;
        }

        if (requested == Guid.Empty)
        {
            return bool.TryParse(principal.FindFirstValue(ApiKeyClaim), out var isApiKey) && isApiKey;
        }

        user = users.GetUserById(requested);
        return user is not null;
    }

    private static DtoOptions CreateDtoOptions(ActionExecutingContext context)
    {
        var options = new DtoOptions(false)
        {
            Fields = Argument<ItemFields[]>(context, "fields") ?? [],
            EnableImages = Argument<bool?>(context, "enableImages") ?? true,
            EnableUserData = Argument<bool?>(context, "enableUserData") ?? true
        };
        if (Argument<int?>(context, "imageTypeLimit") is { } imageLimit)
        {
            options.ImageTypeLimit = imageLimit;
        }

        if (Argument<ImageType[]>(context, "enableImageTypes") is { Length: > 0 } imageTypes)
        {
            options.ImageTypes = imageTypes;
        }

        return options;
    }

    private static bool IsEmpty(ActionExecutingContext context, string name) =>
        !context.ActionArguments.TryGetValue(name, out var value) || value is not ICollection { Count: > 0 };

    private static T? Argument<T>(ActionExecutingContext context, string name) =>
        context.ActionArguments.TryGetValue(name, out var value) && value is T typed ? typed : default;
}
