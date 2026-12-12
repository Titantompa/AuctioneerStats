using WoWAHStats.Components.Pages;
using WoWAHStats.Services;

namespace AutoTest;

public class LocalIntervalTests
{
    private static readonly TimeZoneInfo Stockholm = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

    [Fact]
    public void LocalDatesDetermineDayGroupsOnBothSidesOfUtc()
    {
        var saturday = new DateOnly(2025, 1, 11);
        var window = new LocalWindow(saturday, saturday);
        var first = window.Slots(Stockholm, DayMode.Compare).First();
        Assert.Equal(new DateTime(2025, 1, 10, 23, 0, 0, DateTimeKind.Utc), first.Bounds.StartUtc);
        Assert.Equal(new HourGroup(0, DayGroup.Weekend), first.Group);
        var west = window.Slots(TimeZoneInfo.FindSystemTimeZoneById("America/New_York"), DayMode.Compare).Last();
        Assert.Equal(new DateTime(2025, 1, 12, 4, 0, 0, DateTimeKind.Utc), west.Bounds.StartUtc);
        Assert.Equal(saturday, west.Date);
        var nepal = window.Slots(TimeZoneInfo.FindSystemTimeZoneById("Asia/Kathmandu"), DayMode.All);
        Assert.All(nepal, slot => Assert.Equal(15, slot.Bounds.StartUtc.Minute));
    }

    [Theory]
    [InlineData(3, 30, 23, 0)]
    [InlineData(10, 26, 25, 2)]
    public void StockholmTransitionsKeepContiguousUtcSlots(int month, int day, int hours, int twos)
    {
        var date = new DateOnly(2025, month, day);
        var slots = new LocalWindow(date, date).Slots(Stockholm, DayMode.Compare).ToArray();
        Assert.Equal(hours, slots.Length);
        Assert.Equal(TimeSpan.FromHours(hours), slots[^1].Bounds.EndUtc - slots[0].Bounds.StartUtc);
        Assert.Equal(twos, slots.Count(s => s.Group == new HourGroup(2, DayGroup.Weekend)));
        Assert.Equal(slots.Skip(1).Select(s => s.Bounds.StartUtc), slots.SkipLast(1).Select(s => s.Bounds.EndUtc));
    }

    [Fact]
    public void HalfHourTransitionSplitsRepeatedHour()
    {
        var date = new DateOnly(2025, 4, 6);
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Australia/Lord_Howe");
        var repeated = new LocalWindow(date, date).Slots(zone, DayMode.All).Where(s => s.Group.Hour == 1).ToArray();
        Assert.Equal(2, repeated.Length);
        Assert.Equal(repeated[0].Bounds.EndUtc, repeated[1].Bounds.StartUtc);
        Assert.Equal(TimeSpan.FromMinutes(30), repeated[1].Bounds.EndUtc - repeated[1].Bounds.StartUtc);
    }

    [Theory]
    [InlineData("All", 7, 0, 0)]
    [InlineData("Compare", 0, 5, 2)]
    [InlineData("Weekdays", 0, 5, 0)]
    [InlineData("Weekends", 0, 0, 2)]
    public void ModesGroupByLocalHourAcrossDates(string mode, int all, int weekdays, int weekends)
    {
        var week = new LocalWindow(new(2025, 1, 6), new(2025, 1, 12));
        var slots = week.Slots(Stockholm, Enum.Parse<DayMode>(mode)).ToLookup(s => s.Group);
        Assert.Equal(all, slots[new(8, DayGroup.All)].Count());
        Assert.Equal(weekdays, slots[new(8, DayGroup.Weekday)].Count());
        Assert.Equal(weekends, slots[new(8, DayGroup.Weekend)].Count());
        Assert.All(slots.SelectMany(g => g), slot => Assert.Equal((slot.Group.Hour + 23) % 24, slot.Bounds.StartUtc.Hour));
    }
}
