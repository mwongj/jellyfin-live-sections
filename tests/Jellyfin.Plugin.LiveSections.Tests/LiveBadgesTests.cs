using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.LiveSections.Services;

namespace Jellyfin.Plugin.LiveSections.Tests;

public class LiveBadgesTests
{
    private static readonly Guid _live = Guid.NewGuid();
    private static readonly Guid _other = Guid.NewGuid();

    // The shapes Moonbase 3.2 answers with: without rules, and with a rule that matched.
    private static JsonObject NoRules() => JsonSerializer.SerializeToNode(new { enabled = false, version = "v", defaults = new { style = "glass", opacity = 50, size = "large", shape = "pill" }, items = new Dictionary<string, object>() })!.AsObject();

    private static JsonObject WithRule(Guid id) => JsonSerializer.SerializeToNode(new { enabled = true, version = "v", maxPerCorner = 2, items = new Dictionary<string, object> { [id.ToString("N")] = new[] { new { label = "4K" } } } })!.AsObject();

    private static string[] Labels(JsonObject answer, Guid id) => answer["items"]![id.ToString("N")]?.AsArray().Select(l => (string)l!["label"]!).ToArray() ?? [];

    [Fact]
    public void Only_live_items_are_marked_in_the_admins_size_and_shape()
    {
        var answer = NoRules();
        LiveBadges.Add(answer, $"{_live:N},{_other:N},nonsense", new HashSet<Guid> { _live });
        Assert.True((bool)answer["enabled"]!);
        Assert.Equal(["LIVE"], Labels(answer, _live));
        Assert.Empty(Labels(answer, _other));
        var badge = answer["items"]![_live.ToString("N")]![0]!;
        Assert.Equal(("#D50000", "#FFFFFF", "solid", "large", "pill"), ((string)badge["color"]!, (string)badge["textColor"]!, (string)badge["style"]!, (string)badge["size"]!, (string)badge["shape"]!));
    }

    [Fact]
    public void Other_labels_stay_behind_it()
    {
        var answer = WithRule(_live);
        LiveBadges.Add(answer, _live.ToString("N"), new HashSet<Guid> { _live });
        Assert.Equal(["LIVE", "4K"], Labels(answer, _live));
        answer = WithRule(_other);
        LiveBadges.Add(answer, _other.ToString("N"), new HashSet<Guid> { _live });
        Assert.Equal(["4K"], Labels(answer, _other));
    }

    [Fact]
    public void Version_changes_only_when_what_is_live_changes()
    {
        string Version(params Guid[] live)
        {
            var answer = NoRules();
            LiveBadges.Add(answer, null, live.ToHashSet());
            return (string)answer["version"]!;
        }

        Assert.Equal("v", Version());
        Assert.Equal(Version(_live, _other), Version(_other, _live));
        Assert.Equal(3, new[] { Version(), Version(_live), Version(_live, _other) }.Distinct().Count());
    }
}
