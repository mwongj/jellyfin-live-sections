using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Jellyfin.Plugin.LiveSections.Services;

/// <summary>Edits Moonbase's label answer. The apps draw each entry as a pill over the card.</summary>
public static class LiveBadges
{
    public static void Add(JsonObject answer, string? requestedIds, IReadOnlySet<Guid> live)
    {
        // With no label rules of its own Moonbase answers false, and the apps would stop asking.
        answer["enabled"] = true;

        // The apps keep labels until this changes, so a change in what is live makes them ask again.
        if (live.Count > 0)
        {
            var bytes = live.Order().SelectMany(id => id.ToByteArray()).ToArray();
            answer["version"] = $"{Text(answer, "version")}-{Convert.ToHexStringLower(SHA256.HashData(bytes).AsSpan(0, 8))}";
        }

        if (answer["items"] is not JsonObject items)
        {
            answer["items"] = items = [];
        }

        var defaults = answer["defaults"] as JsonObject;
        foreach (var raw in (requestedIds ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct())
        {
            if (!Guid.TryParse(raw, out var id) || !live.Contains(id))
            {
                continue;
            }

            if (items[raw] is not JsonArray labels)
            {
                items[raw] = labels = [];
            }

            // First, because the apps show only the first few labels of a corner.
            labels.Insert(0, new JsonObject
            {
                ["label"] = "LIVE",
                ["color"] = "#D50000",
                ["textColor"] = "#FFFFFF",
                ["style"] = "solid",
                ["opacity"] = 100,
                ["size"] = Text(defaults, "size") is { Length: > 0 } size ? size : "medium",
                ["corner"] = "topLeft",
                ["shape"] = Text(defaults, "shape") is { Length: > 0 } shape ? shape : "rounded",
                ["icon"] = string.Empty
            });
        }
    }

    private static string? Text(JsonObject? from, string name) =>
        from?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
