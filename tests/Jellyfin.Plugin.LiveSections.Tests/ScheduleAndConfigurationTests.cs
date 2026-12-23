using System.Globalization;
using Jellyfin.Plugin.LiveSections.Configuration;
using Jellyfin.Plugin.LiveSections.Services;

namespace Jellyfin.Plugin.LiveSections.Tests;

public class ScheduleAndConfigurationTests
{
    private static readonly DayOfWeek[] _weekdays = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];
    private static readonly TimeZoneInfo _newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    private static SectionDefinition Section(params HoursRange[] hours) => new()
    {
        Id = Guid.NewGuid(), Name = "News", Groups = ["News"], Visibility = SectionVisibility.DuringHours, Hours = hours
    };

    private static HoursRange Range(string start, string end, params DayOfWeek[] days) => new() { Start = start, End = end, Days = days };

    private static bool Visible(SectionDefinition section, string utc, TimeZoneInfo? zone = null) =>
        VisibilitySchedule.IsVisible(section, DateTimeOffset.Parse(utc + "Z", CultureInfo.InvariantCulture), zone ?? TimeZoneInfo.Utc);

    [Theory] // 2026-12-23 is a Wednesday, 2026-12-26 a Saturday
    [InlineData("2026-12-23T05:59:59", false)]
    [InlineData("2026-12-23T06:00:00", true)]
    [InlineData("2026-12-23T08:59:59", true)]
    [InlineData("2026-12-23T09:00:00", false)]
    [InlineData("2026-12-23T18:00:00", true)]
    [InlineData("2026-12-26T07:00:00", false)]
    [InlineData("2026-12-26T18:00:00", true)]
    public void Several_ranges_with_their_own_days(string utc, bool expected) =>
        Assert.Equal(expected, Visible(Section(Range("06:00", "09:00", _weekdays), Range("17:00", "19:00", Enum.GetValues<DayOfWeek>())), utc));

    [Theory] // 2026-12-25 is a Friday
    [InlineData("2026-12-25T21:59:00", false)]
    [InlineData("2026-12-25T22:00:00", true)]
    [InlineData("2026-12-26T01:59:00", true)]
    [InlineData("2026-12-26T02:00:00", false)]
    [InlineData("2026-12-25T01:00:00", false)]
    [InlineData("2026-12-26T22:30:00", false)]
    public void Range_past_midnight_belongs_to_its_first_day(string utc, bool expected) =>
        Assert.Equal(expected, Visible(Section(Range("22:00", "02:00", DayOfWeek.Friday)), utc));

    [Fact]
    public void Range_may_end_at_midnight()
    {
        var section = Section(Range("20:00", "00:00", DayOfWeek.Friday));
        Assert.True(Visible(section, "2026-12-25T23:59:59"));
        Assert.False(Visible(section, "2026-12-26T00:00:00"));
    }

    [Theory]
    [InlineData("2026-12-23T11:00:00", true)] // 6 AM in winter
    [InlineData("2026-12-23T10:00:00", false)]
    [InlineData("2026-07-22T10:00:00", true)] // 6 AM in summer
    [InlineData("2026-07-22T13:00:00", false)]
    [InlineData("2026-03-09T10:00:00", true)] // the Monday after clocks go forward
    [InlineData("2026-11-02T10:30:00", false)] // the Monday after clocks go back
    public void Hours_follow_the_chosen_zone_through_daylight_saving(string utc, bool expected) =>
        Assert.Equal(expected, Visible(Section(Range("06:00", "09:00", _weekdays)), utc, _newYork));

    [Fact]
    public void Day_is_read_in_the_chosen_zone() =>
        Assert.True(Visible(Section(Range("20:00", "23:00", DayOfWeek.Friday)), "2026-12-26T02:00:00", _newYork));

    [Fact]
    public void Other_sections_ignore_hours() =>
        Assert.True(Visible(new SectionDefinition { Visibility = SectionVisibility.Always }, "2026-12-23T03:00:00"));

    public static TheoryData<Action<SectionDefinition>> BadSettings => new()
    {
        s => s.Id = Guid.Empty,
        s => s.Name = " ",
        s => s.Groups = [],
        s => s.Groups = [""],
        s => s.StartingSoonMinutes = -1,
        s => s.ExcludeTitlePattern = "(",
        s => s.Hours = [],
        s => s.Hours = [Range("06:00", "09:00")],
        s => s.Hours = [Range("06:00", "06:00", DayOfWeek.Monday)],
        s => s.Hours = [Range("6am", "09:00", DayOfWeek.Monday)]
    };

    [Theory]
    [MemberData(nameof(BadSettings), DisableDiscoveryEnumeration = true)]
    public void Unusable_settings_are_rejected(Action<SectionDefinition> spoil)
    {
        var section = Section(Range("06:00", "09:00", DayOfWeek.Monday));
        ConfigurationRules.Validate(new PluginConfiguration { Sections = [section] });
        spoil(section);
        Assert.Throws<ArgumentException>(() => ConfigurationRules.Validate(new PluginConfiguration { Sections = [section] }));
    }

    [Fact]
    public void Unknown_zone_and_duplicate_ids_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => ConfigurationRules.Validate(new PluginConfiguration { TimeZoneId = "Mars/Base" }));
        var section = Section(Range("06:00", "09:00", DayOfWeek.Monday));
        Assert.Throws<ArgumentException>(() => ConfigurationRules.Validate(new PluginConfiguration { Sections = [section, section] }));
    }

    [Fact]
    public void Collection_ids_come_from_the_server_only()
    {
        var kept = new SectionDefinition { Id = Guid.NewGuid(), CollectionId = Guid.NewGuid() };
        var removed = new SectionDefinition { Id = Guid.NewGuid(), CollectionId = Guid.NewGuid() };
        var waiting = Guid.NewGuid();
        var incoming = new PluginConfiguration
        {
            PendingCollectionDeletes = [Guid.NewGuid()],
            Sections = [new() { Id = kept.Id, CollectionId = Guid.NewGuid() }, new() { Id = Guid.NewGuid(), CollectionId = Guid.NewGuid() }]
        };
        ConfigurationRules.CarryOverServerFields(new PluginConfiguration { Sections = [kept, removed], PendingCollectionDeletes = [waiting] }, incoming);
        Assert.Equal([kept.CollectionId, Guid.Empty], incoming.Sections.Select(s => s.CollectionId));
        Assert.Equal([waiting, removed.CollectionId], incoming.PendingCollectionDeletes);
    }
}
