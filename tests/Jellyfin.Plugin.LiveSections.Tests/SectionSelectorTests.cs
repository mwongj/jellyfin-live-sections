using Jellyfin.Plugin.LiveSections.Configuration;
using Jellyfin.Plugin.LiveSections.Services;

namespace Jellyfin.Plugin.LiveSections.Tests;

public class SectionSelectorTests
{
    private static readonly DateTime _now = new(2026, 12, 23, 20, 0, 0, DateTimeKind.Utc);
    private static readonly ChannelEntry _one = Channel(1);
    private static readonly ChannelEntry _two = Channel(2);
    private static readonly ChannelEntry _ten = Channel(10);

    private static ChannelEntry Channel(int number) => new(new Guid(number, 0, 0, new byte[8]), $"Channel {number}", number.ToString());

    private static ProgramEntry Program(ChannelEntry channel, string title, int start, int end) =>
        new(Guid.NewGuid(), channel.Id, title, _now.AddMinutes(start), _now.AddMinutes(end));

    private static SectionDefinition Events(OverrunMode overrun = OverrunMode.KeepUntilChannelRemoved, string exclude = "", bool bare = false) => new()
    {
        Visibility = SectionVisibility.WhenEventsAir, StartingSoonMinutes = 30, Overrun = overrun, ExcludeTitlePattern = exclude, IncludeChannelsWithoutGuide = bare
    };

    private static SectionDefinition Linear(string exclude = "", bool bare = true) => new()
    {
        Visibility = SectionVisibility.Always, ExcludeTitlePattern = exclude, IncludeChannelsWithoutGuide = bare
    };

    private static string[] Titles(SectionDefinition section, ChannelEntry[] channels, ProgramEntry[] programs, Func<Guid, ProgramEntry?>? remembered = null) =>
        SectionSelector.Select(section, channels, programs, _now, remembered).Select(c => $"{c.State}:{c.Program?.Title ?? c.Channel.Name}").ToArray();

    [Theory]
    [InlineData(0, 60, "Live:Game")]
    [InlineData(-60, 1, "Live:Game")]
    [InlineData(1, 60, "Upcoming:Game")]
    [InlineData(30, 60, "Upcoming:Game")]
    [InlineData(31, 60, null)]
    public void Event_respects_start_end_and_window(int start, int end, string? expected) =>
        Assert.Equal(expected is null ? [] : [expected], Titles(Events(), [_one], [Program(_one, "Game", start, end)]));

    [Theory]
    [InlineData(OverrunMode.KeepUntilChannelRemoved, true)]
    [InlineData(OverrunMode.FollowGuide, false)]
    public void Overrun_follows_the_mode(OverrunMode mode, bool kept)
    {
        ProgramEntry[] programs = [Program(_one, "Game", -180, 0)];
        Assert.Equal(kept ? ["Live:Game"] : [], Titles(Events(mode), [_one], programs));
        Assert.Empty(Titles(Events(mode), [], programs));
    }

    [Fact]
    public void Remembered_event_outlasts_its_guide_entry()
    {
        var game = Program(_one, "Game", -180, -70);
        Assert.Equal(["Live:Game"], Titles(Events(), [_one], [], _ => game));
        Assert.Empty(Titles(Events(OverrunMode.FollowGuide), [_one], [], _ => game));
        Assert.Null(SectionSelector.Select(Events(), [_one], [], _now, _ => game)[0].Program!.Id);
    }

    [Fact]
    public void Remembered_event_that_was_rescheduled_is_not_live() =>
        Assert.Empty(Titles(Events(), [_one], [], _ => Program(_one, "Game", -10, 60)));

    [Fact]
    public void Back_to_back_events_switch_at_the_boundary() =>
        Assert.Equal(["Live:Second"], Titles(Events(), [_one], [Program(_one, "First", -60, 0), Program(_one, "Second", 0, 60)]));

    [Fact]
    public void Excluded_filler_is_ignored_and_ends_an_overrun()
    {
        var section = Events(exclude: "^(no event|game complete)");
        Assert.Empty(Titles(section, [_one], [Program(_one, "No Event Today", -10, 600)]));
        Assert.Empty(Titles(section, [_one], [Program(_one, "Game", -180, -5), Program(_one, "Game complete", -5, 600)]));
        Assert.Equal(["Upcoming:Game"], Titles(section, [_one], [Program(_one, "No event", -100, 20), Program(_one, "Game", 20, 200)]));
    }

    [Fact]
    public void Channels_without_guide_data_show_only_when_asked()
    {
        Assert.Empty(Titles(Events(), [_one], []));
        Assert.Equal(["ChannelOnly:Channel 1"], Titles(Events(bare: true), [_one], []));
        Assert.Equal(["ChannelOnly:Channel 1"], Titles(Linear(), [_one], []));
        Assert.Empty(Titles(Linear(bare: false), [_one], []));
        Assert.Empty(Titles(Linear(), [_one], [Program(_one, "Tomorrow", 900, 960)]));
    }

    [Fact]
    public void Linear_shows_only_what_is_on_now() =>
        Assert.Equal(["Live:Now"], Titles(Linear(), [_one], [Program(_one, "Before", -60, -30), Program(_one, "Now", -30, 30), Program(_one, "Next", 30, 60)]));

    [Fact]
    public void Events_sort_live_first_then_by_start_then_channel_number() =>
        Assert.Equal(
            ["Live:Early", "Live:Late 2", "Live:Late 10", "Upcoming:Soon"],
            Titles(Events(), [Channel(3), _ten, _two, _one],
            [Program(_one, "Soon", 5, 60), Program(_two, "Late 2", -10, 60), Program(_ten, "Late 10", -10, 60), Program(Channel(3), "Early", -90, 60)]));

    [Fact]
    public void Linear_sorts_by_channel_number_and_drops_duplicates() =>
        Assert.Equal(["Live:A", "Live:B", "Live:C"],
            Titles(Linear(), [_ten, _two, _one, _two], [Program(_one, "A", -5, 60), Program(_two, "B", -50, 60), Program(_ten, "C", -90, 60)]));

    [Fact]
    public void Memory_keeps_only_live_guide_entries_on_existing_channels()
    {
        var memory = new EventMemory();
        var live = Program(_one, "Live", -10, 60);
        memory.Remember(SectionSelector.Select(Events(), [_one, _two], [live, Program(_two, "Soon", 10, 60)], _now), _now);
        Assert.Equal(live, memory.Get(_one.Id));
        Assert.Null(memory.Get(_two.Id));
        memory.Forget(_ => false);
        Assert.Null(memory.Get(_one.Id));
    }
}
